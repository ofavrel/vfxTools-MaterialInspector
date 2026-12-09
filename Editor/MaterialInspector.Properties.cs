// Material Inspector — Surface Inputs tab (partial of MaterialInspector).
//
// The Shader Graph's exposed properties grouped by blackboard category: category groups (accent dot,
// count, optional enable gate hoisted into the header) holding their own rows then one nested group per
// subcategory ("Toto/mask"; a second rail picks one), compound cards (virtual textures), typed controls
// bound to every edited material, per-row ↺ reset / ★ favorite / right-click copy-paste, the
// constrain-proportions lock on vectors, and drag-to-scrub labels. The All tab reuses PopulateProperties.
// Same structure as the VFX Inspector's Properties tab.

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace MaterialInspector.EditorTools
{
    public partial class MaterialInspector
    {
        // property key -> actions re-reading the value into each control showing it (category row,
        // favorites copy …), cleared on every body rebuild.
        private readonly Dictionary<string, List<Action>> _refreshers = new Dictionary<string, List<Action>>();

        private readonly Dictionary<string, Color> _categoryColors = new Dictionary<string, Color>();

        // compound card -> its sub-properties (pin-all / reset-all / modified aggregation)
        private readonly Dictionary<MatParam, List<MatParam>> _structLeaves = new Dictionary<MatParam, List<MatParam>>();

        // compound headers + their leaves, re-bolded live when a child changes
        private readonly List<(VisualElement header, List<MatParam> leaves)> _structHeaders =
            new List<(VisualElement, List<MatParam>)>();

        // ------------------------------------------------------------------ list

        private void PopulateProperties(VisualElement container, bool showEmpty = true)
        {
            if (container == null) return;
            BuildStructLeavesMap();
            bool forceOpen = !string.IsNullOrEmpty(_search.Trim());

            var ordered = new List<string>();
            var byCat = new Dictionary<string, List<MatParam>>();
            foreach (var p in _params)
            {
                if (!byCat.TryGetValue(p.Category, out var list)) { byCat[p.Category] = list = new List<MatParam>(); ordered.Add(p.Category); }
                list.Add(p);
            }

            int shownLeaves = 0;
            foreach (var cat in ordered)
            {
                var all = byCat[cat];
                var own = all.Where(p => p.SubCategory == null).ToList();
                var subNames = all.Where(p => p.SubCategory != null).Select(p => p.SubCategory).Distinct().ToList();
                Color dot = GetCategoryColor(cat);

                // A subcategory picked in the second rail: only its group, titled with its name.
                string selSub = _tab == TabInputs && CurrentSection() == cat ? CurrentSubSection() : "all";
                if (selSub != "all")
                {
                    var subAll = all.Where(p => p.SubCategory == selSub).ToList();
                    var subDisplay = ComputeDisplay(subAll);
                    if (subDisplay.Count == 0) continue;
                    shownLeaves += subDisplay.Count(e => !e.IsStruct);
                    container.Add(BuildGroup(selSub, cat, selSub, dot, subDisplay, null, forceOpen,
                        MaterialPropertyLayout.FindCategoryGate(selSub, subAll), nested: false));
                    continue;
                }

                // The category's own properties, then one nested group per subcategory.
                var ownDisplay = ComputeDisplay(own);
                var subs = new List<SubGroup>();
                foreach (var sub in subNames)
                {
                    var subAll = all.Where(p => p.SubCategory == sub).ToList();
                    var subDisplay = ComputeDisplay(subAll);
                    if (subDisplay.Count > 0) subs.Add(new SubGroup { Name = sub, All = subAll, Display = subDisplay });
                }
                if (ownDisplay.Count == 0 && subs.Count == 0) continue;
                shownLeaves += ownDisplay.Count(e => !e.IsStruct) + subs.Sum(g => g.Display.Count(e => !e.IsStruct));
                // gate detected from the category's FULL own list (not its subcategories'), so it still shows
                // while search hides the bool
                var gate = MaterialPropertyLayout.FindCategoryGate(cat, own);
                container.Add(BuildGroup(cat, cat, null, dot, ownDisplay, subs, forceOpen, gate, nested: false));
            }

            if (shownLeaves == 0 && showEmpty)
            {
                var empty = new Label(EmptyMessage());
                empty.AddToClassList("mat-empty");
                container.Add(empty);
            }
        }

        private bool Visible(MatParam p)
        {
            if (!SearchMatches(p.Label, p.Name)) return false;
            string section = _tab == TabInputs ? CurrentSection() : "all";
            if (section != "all" && p.Category != section) return false;
            string sub = _tab == TabInputs ? CurrentSubSection() : "all";
            if (sub != "all" && p.SubCategory != sub) return false;
            if (_filter == "fav" && !IsFav(FavKeyOf(p))) return false;
            if (_filter == "mod" && !MaterialPropertyModel.IsModifiedAny(_mats, p)) return false;
            return true;
        }

        private void BuildStructLeavesMap()
        {
            _structLeaves.Clear();
            for (int i = 0; i < _params.Count; i++)
            {
                if (!_params[i].IsStruct) continue;
                var leaves = new List<MatParam>();
                for (int j = i + 1; j < _params.Count && _params[j].Depth > _params[i].Depth; j++)
                    if (!_params[j].IsStruct) leaves.Add(_params[j]);
                _structLeaves[_params[i]] = leaves;
            }
        }

        // Visible leaves + every compound that has a visible child (so a child keeps its card).
        private List<MatParam> ComputeDisplay(List<MatParam> entries) =>
            ShowWithParents(entries, p => Visible(p));

        // Favorited leaves + their compound parents, over the whole list (favorites span categories).
        private List<MatParam> ComputeFavoriteDisplay() =>
            ShowWithParents(_params, p => IsFav(FavKeyOf(p)));

        private static List<MatParam> ShowWithParents(List<MatParam> entries, Func<MatParam, bool> leafShown)
        {
            int n = entries.Count;
            var show = new bool[n];
            for (int i = 0; i < n; i++)
                if (!entries[i].IsStruct) show[i] = leafShown(entries[i]);
            for (int i = n - 1; i >= 0; i--)
                if (entries[i].IsStruct)
                    for (int j = i + 1; j < n && entries[j].Depth > entries[i].Depth; j++)
                        if (show[j]) { show[i] = true; break; }
            var list = new List<MatParam>();
            for (int i = 0; i < n; i++) if (show[i]) list.Add(entries[i]);
            return list;
        }

        private IEnumerable<string> PropertyCollapseKeys()
        {
            var seen = new HashSet<string>();
            foreach (var p in _params)
            {
                if (p.IsStruct) yield return StructKey(p);
                if (seen.Add(CategoryKey(p.Category))) yield return CategoryKey(p.Category);
                if (p.SubCategory != null && seen.Add(CategoryKey(p.Category, p.SubCategory)))
                    yield return CategoryKey(p.Category, p.SubCategory);
            }
        }

        // Surface Inputs' second rail: the subcategories of a category, in graph order.
        private List<SectionDef> PropertySubSections(string category) =>
            _params.Where(p => p.Category == category && p.SubCategory != null)
                .Select(p => p.SubCategory).Distinct()
                .Select(sub => new SectionDef { Id = sub, Label = sub }).ToList();

        private static string CategoryKey(string category, string sub = null) =>
            sub == null ? "cat:" + category : "cat:" + category + "/" + sub;

        private sealed class SubGroup
        {
            public string Name;
            public List<MatParam> All;     // every row of the subcategory (gate detection)
            public List<MatParam> Display; // the rows passing search/filters
        }
        private static string StructKey(MatParam p) => "struct:" + p.Name;

        // ------------------------------------------------------------------ category group

        // A collapsible group: a category (its own rows, then a nested group per subcategory) or a
        // subcategory (`sub` set; `nested` = drawn inside its category's group, lighter and without dot).
        private VisualElement BuildGroup(string title, string category, string sub, Color dotColor, List<MatParam> props,
                                         List<SubGroup> subs, bool forceOpen, MatParam gate, bool nested)
        {
            string key = CategoryKey(category, sub);
            bool open = forceOpen || !_collapsed.Contains(key);

            // a gated category hoists its toggle into the header; its own row is dropped from the body
            var entries = gate != null ? props.Where(p => p != gate).ToList() : props;

            var group = MakeElement("mat-group");
            if (nested) group.AddToClassList("mat-group--sub");
            var header = MakeElement("mat-group-header");
            var twirl = new Label(open ? "▾" : "▸") { pickingMode = PickingMode.Ignore };
            twirl.AddToClassList("mat-group-twirl");
            header.Add(twirl);
            if (!nested)
            {
                var dot = MakeElement("mat-dot");
                dot.style.backgroundColor = dotColor;
                header.Add(dot);
            }
            var titleLabel = new Label(title);
            titleLabel.AddToClassList("mat-group-title");
            header.Add(titleLabel);
            BaseField<bool> gateToggle = null;
            if (gate != null)
            {
                gateToggle = Bind(new Toggle(), gate, null, v => MaterialPropertyModel.ToFloat(v) != 0f, v => v ? 1f : 0f);
                gateToggle.AddToClassList("mat-group-enable");
                gateToggle.tooltip = $"Enable “{title}” (drives the “{gate.Label}” property)";
                gateToggle.RegisterCallback<ClickEvent>(e => e.StopPropagation());
                header.Add(gateToggle);
            }
            int leafCount = entries.Count(p => !p.IsStruct)
                            + (subs?.Sum(g => g.Display.Count(p => !p.IsStruct)) ?? 0);
            var count = new Label(leafCount.ToString());
            count.AddToClassList("mat-group-count");
            header.Add(count);

            if (!forceOpen)
            {
                header.tooltip = "Click to expand/collapse · Alt+click for all nested";
                header.RegisterCallback<ClickEvent>(e =>
                {
                    bool collapse = !_collapsed.Contains(key);
                    if (collapse) _collapsed.Add(key); else _collapsed.Remove(key);
                    if (e.altKey) // every struct card inside follows, and a category's nested subgroups too
                    {
                        var inside = _params.Where(x => x.Category == category && (sub == null || x.SubCategory == sub)).ToList();
                        var keys = inside.Where(x => x.IsStruct).Select(StructKey)
                            .Concat(sub == null
                                ? inside.Where(x => x.SubCategory != null).Select(x => CategoryKey(category, x.SubCategory))
                                : Enumerable.Empty<string>());
                        SetCollapsedAll(keys.Distinct().ToList(), collapse);
                    }
                    _state.SaveCollapsed(_collapsed);
                    RebuildBodyOnly();
                });
            }
            group.Add(header);

            var content = MakeElement("mat-group-content");
            content.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            AddDisplayEntries(content, entries, forceOpen);
            if (subs != null)
                foreach (var g in subs)
                    content.Add(BuildGroup(g.Name, category, g.Name, dotColor, g.Display, null, forceOpen,
                        MaterialPropertyLayout.FindCategoryGate(g.Name, g.All), nested: true));
            group.Add(content);

            if (gate != null)
            {
                ApplyCategoryGate(group, content, gate);
                RegisterRefresher(gate.Key, () => ApplyCategoryGate(group, content, gate));
                // switching the feature off collapses it, on re-opens it (the twirl still lets you peek)
                if (!forceOpen)
                    gateToggle.RegisterValueChangedCallback(e =>
                    {
                        if (e.newValue) _collapsed.Remove(key); else _collapsed.Add(key);
                        _state.SaveCollapsed(_collapsed);
                        bool open2 = !_collapsed.Contains(key);
                        content.style.display = open2 ? DisplayStyle.Flex : DisplayStyle.None;
                        twirl.text = open2 ? "▾" : "▸";
                    });
            }
            return group;
        }

        // Grey out a category whose gate is off. Mixed values count as on (nothing greyed when unsure).
        private void ApplyCategoryGate(VisualElement group, VisualElement content, MatParam gate)
        {
            bool off = !MaterialPropertyModel.IsMixed(_mats, gate)
                       && MaterialPropertyModel.ToFloat(MaterialPropertyModel.GetValue(_mats[0], gate)) == 0f;
            content.SetEnabled(!off);
            group.EnableInClassList("mat-group--gated", off);
        }

        // Render the entries, nesting compound children inside their card.
        private void AddDisplayEntries(VisualElement parent, List<MatParam> entries, bool forceOpen)
        {
            var stack = new Stack<(int depth, VisualElement container)>();
            stack.Push((-1, parent));
            foreach (var p in entries)
            {
                while (stack.Count > 1 && stack.Peek().depth >= p.Depth) stack.Pop();
                var container = stack.Peek().container;
                if (p.IsStruct)
                {
                    var content = MakeElement("mat-struct-content");
                    container.Add(BuildStructGroup(p, content, forceOpen));
                    stack.Push((p.Depth, content));
                }
                else container.Add(BuildRow(p));
            }
        }

        // A compound card (e.g. a virtual texture's layers): header with pin-all / reset-all.
        private VisualElement BuildStructGroup(MatParam p, VisualElement content, bool forceOpen)
        {
            var container = MakeElement("mat-struct");
            var leaves = _structLeaves.TryGetValue(p, out var l) ? l : new List<MatParam>();
            bool open = forceOpen || !_collapsed.Contains(StructKey(p));

            var header = MakeElement("mat-row");
            header.AddToClassList("mat-struct-row");
            header.EnableInClassList("mat-row--modified", leaves.Any(c => MaterialPropertyModel.IsModifiedAny(_mats, c)));
            if (leaves.Any(c => IsFav(FavKeyOf(c)))) header.AddToClassList("mat-row--fav");
            _structHeaders.Add((header, leaves));

            var click = MakeElement("mat-struct-click");
            var twirl = new Label(open ? "▾" : "▸") { pickingMode = PickingMode.Ignore };
            twirl.AddToClassList("mat-struct-twirl");
            click.Add(twirl);
            var label = new Label(p.Label) { tooltip = p.Tooltip };
            label.AddToClassList("mat-plabel");
            label.AddToClassList("mat-struct-label");
            click.Add(label);
            click.tooltip = "Click to expand/collapse";
            click.RegisterCallback<ClickEvent>(_ => ToggleCollapse(StructKey(p)));
            header.Add(click);
            header.Add(BuildBulkTools(leaves));

            content.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            container.Add(header);
            container.Add(content);
            return container;
        }

        private VisualElement BuildBulkTools(List<MatParam> leaves)
        {
            var tools = MakeElement("mat-row-tools");
            var resetAll = MakeIconButton("↺", "Reset all components", () =>
            {
                Apply("Reset", m => { foreach (var c in leaves) MaterialPropertyModel.Reset(m, c); });
                RebuildBodyOnly();
            });
            resetAll.AddToClassList("mat-tool-reset");
            tools.Add(resetAll);

            bool allFav = leaves.Count > 0 && leaves.All(c => IsFav(FavKeyOf(c)));
            var starAll = MakeIconButton(allFav ? "★" : "☆", allFav ? "Unpin all components" : "Pin all components", () =>
            {
                foreach (var c in leaves)
                    if (allFav) _favorites.Remove(FavKeyOf(c)); else _favorites.Add(FavKeyOf(c));
                _state.SaveFavorites(_favorites);
                RebuildBodyOnly();
            });
            starAll.AddToClassList("mat-tool-fav");
            tools.Add(starAll);
            return tools;
        }

        private void RefreshStructHeaders()
        {
            foreach (var (header, leaves) in _structHeaders)
                header.EnableInClassList("mat-row--modified", leaves.Any(c => MaterialPropertyModel.IsModifiedAny(_mats, c)));
        }

        // ------------------------------------------------------------------ row

        // Label · (lock gutter) · control · ↺ ★. Also used for the property-backed Surface/Advanced options.
        private VisualElement BuildRow(MatParam p)
        {
            var row = MakeElement("mat-row");
            row.userData = p;
            if (p.Kind == MatParamKind.ScaleOffset) row.AddToClassList("mat-row--sub");
            UpdateRowModifiedClass(row, p);
            if (IsFav(FavKeyOf(p))) row.AddToClassList("mat-row--fav");

            var labelCol = MakeElement("mat-label-col");
            var label = new Label(p.Label) { tooltip = p.Tooltip };
            label.AddToClassList("mat-plabel");
            AddCopyPasteMenu(label, p);
            labelCol.Add(label);
            row.Add(labelCol);

            bool locked = MaterialPropertyModel.IsLocked(_mats, p);
            var lockSlot = MakeElement("mat-row-lock");
            if (locked)
            {
                var l = new Label("🔒") { tooltip = "Locked by a parent material (variant)" };
                l.AddToClassList("mat-lock-ancestor");
                lockSlot.Add(l);
            }
            else if (IsMultiComponent(p))
                lockSlot.Add(BuildConstrainToggle(p));
            row.Add(lockSlot);

            var control = BuildControl(p, row);
            AttachLabelDragger(label, control);
            var controlHost = MakeElement("mat-pcontrol");
            controlHost.Add(control);
            row.Add(controlHost);

            var tools = MakeElement("mat-row-tools");
            var reset = MakeIconButton("↺", _mats.Any(m => m.isVariant) ? "Revert to the parent material" : "Reset to the shader default", () =>
            {
                Apply("Reset " + p.Label, m => MaterialPropertyModel.Reset(m, p));
                RebuildBodyOnly();
            });
            reset.AddToClassList("mat-tool-reset");
            tools.Add(reset);
            var star = MakeIconButton(IsFav(FavKeyOf(p)) ? "★" : "☆", "Pin to favorites", () => ToggleFav(FavKeyOf(p)));
            star.AddToClassList("mat-tool-fav");
            tools.Add(star);
            row.Add(tools);

            if (locked)
            {
                row.AddToClassList("mat-row--locked");
                controlHost.SetEnabled(false);
                reset.SetEnabled(false);
            }
            return row;
        }

        private void UpdateRowModifiedClass(VisualElement row, MatParam p) =>
            row.EnableInClassList("mat-row--modified", MaterialPropertyModel.IsModifiedAny(_mats, p));

        // The typed control of a row, bound to every edited material.
        private VisualElement BuildControl(MatParam p, VisualElement row)
        {
            switch (p.Kind)
            {
                case MatParamKind.Range:
                    return Bind(new Slider(p.Min, p.Max) { showInputField = true }, p, row, MaterialPropertyModel.ToFloat, v => v);
                case MatParamKind.IntRange:
                    return Bind(new SliderInt(Mathf.RoundToInt(p.Min), Mathf.RoundToInt(p.Max)) { showInputField = true },
                                p, row, MaterialPropertyModel.ToInt, v => (float)v);
                case MatParamKind.Int:
                    return Bind(new IntegerField(), p, row, MaterialPropertyModel.ToInt, v => v);
                case MatParamKind.Toggle:
                    return Bind(new Toggle(), p, row, v => MaterialPropertyModel.ToFloat(v) != 0f, v => v ? 1f : 0f);
                case MatParamKind.Enum:
                {
                    var names = p.EnumNames ?? new List<string> { "—" };
                    return Bind(new PopupField<string>(names, 0), p, row,
                        v => names[Mathf.Clamp(EnumIndex(p, MaterialPropertyModel.ToFloat(v)), 0, names.Count - 1)],
                        s => { int i = Mathf.Max(0, names.IndexOf(s)); return p.EnumValues != null && i < p.EnumValues.Count ? p.EnumValues[i] : (float)i; });
                }
                case MatParamKind.Color:
                    return Bind(new ColorField { hdr = p.Hdr, showAlpha = true }, p, row,
                        v => v is Color c ? c : (Color)MaterialPropertyModel.ToVector4(v), v => v);
                case MatParamKind.Vector:
                    switch (p.Dims)
                    {
                        case 2: return Bind(new Vector2Field(), p, row, v => (Vector2)MaterialPropertyModel.ToVector4(v), v => (Vector4)v, MaterialConstrain.Vec2);
                        case 3: return Bind(new Vector3Field(), p, row, v => (Vector3)MaterialPropertyModel.ToVector4(v), v => (Vector4)v, MaterialConstrain.Vec3);
                        default: return Bind(new Vector4Field(), p, row, MaterialPropertyModel.ToVector4, v => v, MaterialConstrain.Vec4);
                    }
                case MatParamKind.Texture:
                    return Bind(new ObjectField { objectType = TextureType(p.TexDim), allowSceneObjects = false }, p, row,
                        v => v as UnityEngine.Object, v => v);
                case MatParamKind.ScaleOffset:
                    return BuildScaleOffsetControl(p, row);
                default:
                    return Bind(new FloatField(), p, row, MaterialPropertyModel.ToFloat, v => v);
            }
        }

        private static int EnumIndex(MatParam p, float value)
        {
            if (p.EnumValues == null || p.EnumValues.Count == 0) return Mathf.RoundToInt(value);
            int best = 0;
            for (int i = 1; i < p.EnumValues.Count; i++)
                if (Mathf.Abs(p.EnumValues[i] - value) < Mathf.Abs(p.EnumValues[best] - value)) best = i;
            return best;
        }

        private static Type TextureType(TextureDimension dim)
        {
            switch (dim)
            {
                case TextureDimension.Tex3D: return typeof(Texture3D);
                case TextureDimension.Cube: return typeof(Cubemap);
                case TextureDimension.Tex2DArray: return typeof(Texture2DArray);
                case TextureDimension.CubeArray: return typeof(CubemapArray);
                default: return typeof(Texture); // Texture2D, RenderTexture, CustomRenderTexture …
            }
        }

        // Tiling / Offset: two inline Vector2 fields (like an inline struct row) bound to one Vector4.
        private VisualElement BuildScaleOffsetControl(MatParam p, VisualElement row)
        {
            var host = new VisualElement { style = { flexDirection = FlexDirection.Row } };
            var tiling = new Vector2Field();
            var offset = new Vector2Field();
            foreach (var (field, caption) in new[] { (tiling, "Tiling"), (offset, "Offset") })
            {
                var comp = MakeElement("mat-vec-comp");
                var cap = new Label(caption);
                cap.AddToClassList("mat-vec-comp-label");
                comp.Add(cap);
                comp.Add(field);
                host.Add(comp);
            }

            void Seed()
            {
                var st = MaterialPropertyModel.ToVector4(MaterialPropertyModel.GetValue(_mats[0], p));
                tiling.SetValueWithoutNotify(new Vector2(st.x, st.y));
                offset.SetValueWithoutNotify(new Vector2(st.z, st.w));
                bool mixed = MaterialPropertyModel.IsMixed(_mats, p);
                tiling.showMixedValue = offset.showMixedValue = mixed;
            }
            void Write()
            {
                var st = new Vector4(tiling.value.x, tiling.value.y, offset.value.x, offset.value.y);
                Apply(p.Label, m => MaterialPropertyModel.SetValue(m, p, st));
                RefreshProperty(p);
            }
            Seed();
            tiling.RegisterValueChangedCallback(_ => Write());
            offset.RegisterValueChangedCallback(_ => Write());
            RegisterRefresher(p.Key, () =>
            {
                if (HasFocusWithin(tiling) || HasFocusWithin(offset)) return;
                Seed();
                if (row != null) UpdateRowModifiedClass(row, p);
            });
            return host;
        }

        // Wire a field to a property: seed it, write edits to every material, and register a refresher so
        // every control showing this property stays in sync. `constrain` scales a vector proportionally when
        // the row's chain lock is on.
        private BaseField<T> Bind<T>(BaseField<T> field, MatParam p, VisualElement row,
                                     Func<object, T> toControl, Func<T, object> toModel,
                                     Func<T, T, T> constrain = null)
        {
            field.SetValueWithoutNotify(toControl(MaterialPropertyModel.GetValue(_mats[0], p)));
            field.showMixedValue = MaterialPropertyModel.IsMixed(_mats, p);
            field.RegisterValueChangedCallback(e =>
            {
                T val = e.newValue;
                if (constrain != null && IsConstrained(p))
                {
                    val = constrain(e.previousValue, e.newValue);
                    field.SetValueWithoutNotify(val);
                }
                object model = toModel(val);
                Apply(p.Label, m => MaterialPropertyModel.SetValue(m, p, model));
                RefreshProperty(p);
            });
            RegisterRefresher(p.Key, () =>
            {
                // never fight an in-progress drag/typing session in this field
                if (HasFocusWithin(field)) return;
                field.SetValueWithoutNotify(toControl(MaterialPropertyModel.GetValue(_mats[0], p)));
                field.showMixedValue = MaterialPropertyModel.IsMixed(_mats, p);
                if (row != null) UpdateRowModifiedClass(row, p);
            });
            return field;
        }

        private static bool HasFocusWithin(VisualElement field)
        {
            var focused = field.panel?.focusController?.focusedElement as VisualElement;
            return focused != null && (focused == field || field.Contains(focused));
        }

        private void RegisterRefresher(string key, Action refresh)
        {
            if (!_refreshers.TryGetValue(key, out var list))
                _refreshers[key] = list = new List<Action>();
            list.Add(refresh);
        }

        // After an edit: re-sync every control bound to this property, struct headers, chips + footer, and
        // rebuild the body when the edit changed which options are visible (e.g. Surface Type → Transparent).
        private void RefreshProperty(MatParam p)
        {
            if (_refreshers.TryGetValue(p.Key, out var list))
                foreach (var refresh in list) refresh();
            RefreshStructHeaders();
            RefreshChrome();
            if (OptionsVisibilitySignature() != _optionsSignature)
                _tabBody?.schedule.Execute(RebuildBodyOnly); // after the change event unwinds
        }

        // Numeric labels are drag-scrub zones, like a native field's label.
        private static void AttachLabelDragger(Label label, VisualElement control)
        {
            switch (control)
            {
                case FloatField f:
                    new FieldMouseDragger<float>(f).SetDragZone(label);
                    label.AddToClassList("mat-plabel--drag");
                    break;
                case IntegerField i:
                    new FieldMouseDragger<int>(i).SetDragZone(label);
                    label.AddToClassList("mat-plabel--drag");
                    break;
            }
        }

        // ---- constrain proportions (the Transform-scale chain lock) ----

        private static bool IsMultiComponent(MatParam p) => p.Kind == MatParamKind.Vector;

        private bool IsConstrained(MatParam p) => _constrained.Contains(p.Key);

        private void ToggleConstrain(MatParam p)
        {
            if (!_constrained.Remove(p.Key)) _constrained.Add(p.Key);
            _state.SaveConstrained(_constrained);
            RebuildBodyOnly();
        }

        private VisualElement BuildConstrainToggle(MatParam p)
        {
            bool on = IsConstrained(p);
            var btn = new Button(() => ToggleConstrain(p)) { tooltip = on ? "Constrain proportions (on)" : "Constrain proportions" };
            btn.AddToClassList("mat-iconbtn");
            btn.AddToClassList("mat-lock");
            if (on) btn.AddToClassList("mat-lock--on");
            var tex = EditorGUIUtility.IconContent(on ? "Linked" : "Unlinked").image as Texture2D;
            if (tex != null)
            {
                var img = new Image { image = tex, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                img.style.width = 16;
                img.style.height = 16;
                btn.Add(img);
            }
            else btn.text = "⛓";
            return btn;
        }

        // ---- copy / paste (round-trips with the stock Inspector via UnityEditor.Clipboard) ----

        private readonly struct ClipBridge
        {
            public readonly string ValueKey, HasKey;
            public readonly Func<object, object> ToClip;   // model value → clipboard value
            public readonly Func<object, object> FromClip; // clipboard value → model value
            public ClipBridge(string valueKey, string hasKey, Func<object, object> toClip, Func<object, object> fromClip)
            { ValueKey = valueKey; HasKey = hasKey; ToClip = toClip; FromClip = fromClip; }
        }

        private static bool ClipFor(MatParam p, out ClipBridge bridge)
        {
            switch (p.Kind)
            {
                case MatParamKind.Float:
                case MatParamKind.Range:
                    bridge = new ClipBridge("floatValue", "hasFloat", v => MaterialPropertyModel.ToFloat(v), v => MaterialPropertyModel.ToFloat(v));
                    return true;
                case MatParamKind.Color:
                    bridge = new ClipBridge("colorValue", "hasColor", v => v is Color c ? c : (Color)MaterialPropertyModel.ToVector4(v), v => v);
                    return true;
                case MatParamKind.Vector when p.Dims == 2:
                    bridge = new ClipBridge("vector2Value", "hasVector2", v => (Vector2)MaterialPropertyModel.ToVector4(v), v => MaterialPropertyModel.ToVector4(v));
                    return true;
                case MatParamKind.Vector when p.Dims == 3:
                    bridge = new ClipBridge("vector3Value", "hasVector3", v => (Vector3)MaterialPropertyModel.ToVector4(v), v => MaterialPropertyModel.ToVector4(v));
                    return true;
                case MatParamKind.Vector:
                case MatParamKind.ScaleOffset:
                    bridge = new ClipBridge("vector4Value", "hasVector4", v => MaterialPropertyModel.ToVector4(v), v => MaterialPropertyModel.ToVector4(v));
                    return true;
                default:
                    bridge = default;
                    return false;
            }
        }

        private void AddCopyPasteMenu(VisualElement target, MatParam p)
        {
            if (!ClipFor(p, out var b)) return;
            target.AddManipulator(new ContextualMenuManipulator(evt =>
            {
                evt.menu.AppendAction("Copy", _ => MaterialClipboard.Set(b.ValueKey, b.ToClip(MaterialPropertyModel.GetValue(_mats[0], p))));
                evt.menu.AppendAction("Paste", _ =>
                    {
                        if (!MaterialClipboard.Has(b.HasKey)) return;
                        var v = b.FromClip(MaterialClipboard.Get(b.ValueKey));
                        Apply("Paste " + p.Label, m => MaterialPropertyModel.SetValue(m, p, v));
                        RefreshProperty(p);
                    },
                    MaterialClipboard.Has(b.HasKey) && !MaterialPropertyModel.IsLocked(_mats, p)
                        ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Disabled);
                evt.menu.AppendSeparator();
                evt.menu.AppendAction("Copy Property Name", _ => EditorGUIUtility.systemCopyBuffer = p.Name);
            }));
        }

        // ---- category accent colors ----

        private void BuildCategoryColorMap()
        {
            _categoryColors.Clear();
            foreach (var kv in MaterialPropertyLayout.AssignCategoryColors(_params.Select(p => p.Category)))
                _categoryColors[kv.Key] = kv.Value;
        }

        private Color GetCategoryColor(string category) =>
            _categoryColors.TryGetValue(category, out var c) ? c : MaterialPropertyLayout.DefaultDotColor;
    }
}
