// Material Inspector — Surface Options / Advanced Options tabs (partial of MaterialInspector).
//
// URP's ShaderGraphLitGUI / ShaderGraphUnlitGUI draw these two foldouts in IMGUI; here they're rebuilt as
// a descriptor table (OptionDef, like the VFX Inspector's RField/PField rows) so every row gets the same
// ★ favorite / Modified marker / ↺ reset as a property. Two kinds of rows:
//   - property-backed (_Surface, _Cull, _QueueOffset …): a MatParam rendered through BuildRow, present only
//     when the graph exposes it ("Allow Material Override" on);
//   - material settings (render queue, GPU instancing, double-sided GI, lightmap emission): get/set lambdas.
// Every write goes through Apply → the ShaderGUI's ValidateMaterial, which re-derives keywords, passes,
// blend factors and the render queue exactly as the stock inspector does.
//
// ---- URP contract (com.unity.render-pipelines.universal 17.6.0) — audit on upgrade ----
//   Editor/ShaderGraph/UniversalProperties.cs   property names (_Surface, _Blend, _ZWriteControl …)
//   Editor/ShaderGUI/BaseShaderGUI.cs           DrawSurfaceOptions / DrawAdvancedOptions, labels, enums
//                                               (SurfaceType, BlendMode, RenderFace, QueueControl),
//                                               queueOffsetRange = 50
//   Editor/ShaderGUI/ShaderGraphLitGUI.cs       workflow mode, render queue / double-sided GI / lightmap
//   Editor/ShaderGraph/Targets/UniversalTarget.cs  ZWriteControl, ZTestMode (Disabled skipped in the UI)

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace MaterialInspector.EditorTools
{
    public partial class MaterialInspector
    {
        private sealed class OptionDef
        {
            public string Id;
            public string Label;
            public string Tab;     // TabSurface | TabAdvanced
            public string Group;   // rail section id
            public Func<Material, bool> Visible; // evaluated on the first edited material

            // property-backed row (null for a material setting)
            public MatParam Param;

            // material setting
            public Func<Material, object> Get;
            public Action<Material, object> Set;
            public Func<Material, object> Default;           // for a non-variant material
            public Func<OptionDef, VisualElement> Control;   // builds the bound control

            public string FavKey => Param != null ? FavKeyOf(Param) : "opt:" + Id;
        }

        private static readonly (string tab, string id, string label)[] s_OptionGroups =
        {
            (TabSurface, "surface", "Surface"),
            (TabSurface, "depth", "Depth & Clipping"),
            (TabSurface, "shadows", "Shadows"),
            (TabAdvanced, "rendering", "Rendering"),
            (TabAdvanced, "gi", "Global Illumination"),
        };

        // option rows on screen (modified-marker refresh)
        private readonly List<(VisualElement row, OptionDef option)> _optionRows = new List<(VisualElement, OptionDef)>();
        private string _optionsSignature = "";

        // ------------------------------------------------------------------ descriptor table

        private List<OptionDef> _optionDefs;
        private Shader _optionDefsShader;

        private List<OptionDef> OptionDefs()
        {
            if (_optionDefs != null && _optionDefsShader == _shader) return _optionDefs;
            _optionDefsShader = _shader;
            _optionDefs = BuildOptionDefs();
            return _optionDefs;
        }

        private List<OptionDef> BuildOptionDefs()
        {
            var list = new List<OptionDef>();
            if (_shader == null) return list;

            float F(Material m, string prop) => m.HasProperty(prop) ? m.GetFloat(prop) : 0f;
            bool Transparent(Material m) => F(m, "_Surface") == 1f;

            // ---- Surface Options ----
            AddProp(list, "workflow", TabSurface, "surface", "_WorkflowMode", "Workflow Mode",
                MatParamKind.Enum, new[] { "Specular", "Metallic" }, new[] { 0f, 1f });
            AddProp(list, "surface", TabSurface, "surface", "_Surface", "Surface Type",
                MatParamKind.Enum, new[] { "Opaque", "Transparent" }, new[] { 0f, 1f });
            AddProp(list, "blend", TabSurface, "surface", "_Blend", "Blending Mode",
                MatParamKind.Enum, new[] { "Alpha", "Premultiply", "Additive", "Multiply" }, new[] { 0f, 1f, 2f, 3f },
                visible: Transparent);
            AddProp(list, "preserveSpecular", TabSurface, "surface", "_BlendModePreserveSpecular", "Preserve Specular Lighting",
                MatParamKind.Toggle, visible: m => Transparent(m) && F(m, "_Blend") != 1f && F(m, "_Blend") != 3f);
            AddProp(list, "renderFace", TabSurface, "surface", "_Cull", "Render Face",
                MatParamKind.Enum, new[] { "Front", "Back", "Both" }, new[] { 2f, 1f, 0f });

            AddProp(list, "zwrite", TabSurface, "depth", "_ZWriteControl", "Depth Write",
                MatParamKind.Enum, new[] { "Auto", "ForceEnabled", "ForceDisabled" }, new[] { 0f, 1f, 2f });
            AddProp(list, "ztest", TabSurface, "depth", "_ZTest", "Depth Test",
                MatParamKind.Enum, new[] { "Never", "Less", "Equal", "LEqual", "Greater", "NotEqual", "GEqual", "Always" },
                new[] { 1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f });
            AddProp(list, "alphaClip", TabSurface, "depth", "_AlphaClip", "Alpha Clipping", MatParamKind.Toggle);
            AddProp(list, "cutoff", TabSurface, "depth", "_Cutoff", "Threshold", MatParamKind.Range,
                visible: m => F(m, "_AlphaClip") == 1f, min: 0f, max: 1f);

            AddProp(list, "castShadows", TabSurface, "shadows", "_CastShadows", "Cast Shadows", MatParamKind.Toggle);
            AddProp(list, "receiveShadows", TabSurface, "shadows", "_ReceiveShadows", "Receive Shadows", MatParamKind.Toggle);

            // ---- Advanced Options ----
            bool HasQueueControl(Material m) => m.HasProperty("_QueueControl");
            bool AutoQueue(Material m) => !HasQueueControl(m) || F(m, "_QueueControl") == 0f;

            AddProp(list, "queueControl", TabAdvanced, "rendering", "_QueueControl", "Queue Control",
                MatParamKind.Enum, new[] { "Auto", "UserOverride" }, new[] { 0f, 1f });
            list.Add(new OptionDef
            {
                Id = "renderQueue", Label = "Render Queue", Tab = TabAdvanced, Group = "rendering",
                // URP: only under Queue Control = User Override (on Auto, ValidateMaterial recomputes the
                // queue). A graph without _QueueControl shows it only when no ShaderGUI owns the queue.
                Visible = m => HasQueueControl(m)
                    ? !AutoQueue(m)
                    : string.IsNullOrEmpty(MaterialEditorBridge.CurrentCustomEditorName(m.shader)),
                Get = m => m.renderQueue,
                Set = (m, v) => m.renderQueue = MaterialPropertyModel.ToInt(v),
                Default = m => m.shader != null ? m.shader.renderQueue : 2000,
                Control = o => BindSetting(new IntegerField(), o, MaterialPropertyModel.ToInt, v => v),
            });
            AddProp(list, "sortingPriority", TabAdvanced, "rendering", "_QueueOffset", "Sorting Priority",
                MatParamKind.IntRange, visible: AutoQueue, min: -50f, max: 50f);
            list.Add(new OptionDef
            {
                Id = "instancing", Label = "Enable GPU Instancing", Tab = TabAdvanced, Group = "rendering",
                // ShaderUtil.HasInstancing is internal: `#pragma multi_compile_instancing` declares INSTANCING_ON
                Visible = m => m.shader != null && m.shader.keywordSpace.keywordNames.Contains("INSTANCING_ON"),
                Get = m => m.enableInstancing,
                Set = (m, v) => m.enableInstancing = v is bool b && b,
                Default = _ => false,
                Control = o => BindSetting(new Toggle(), o, v => v is bool b && b, v => v),
            });
            AddProp(list, "alembicMotion", TabAdvanced, "rendering", "_AddPrecomputedVelocity", "Alembic Motion Vectors", MatParamKind.Toggle);
            AddProp(list, "xrMotion", TabAdvanced, "rendering", "_XRMotionVectorsPass", "XR Motion Vectors", MatParamKind.Toggle);

            list.Add(new OptionDef
            {
                Id = "doubleSidedGI", Label = "Double Sided Global Illumination", Tab = TabAdvanced, Group = "gi",
                Visible = _ => true,
                Get = m => m.doubleSidedGI,
                Set = (m, v) => m.doubleSidedGI = v is bool b && b,
                Default = _ => false,
                Control = o => BindSetting(new Toggle(), o, v => v is bool b && b, v => v),
            });
            var giNames = new List<string> { "None", "Realtime", "Baked" };
            list.Add(new OptionDef
            {
                // URP shows it for Lit graphs only (those with a Meta pass)
                Id = "lightmapEmission", Label = "Global Illumination", Tab = TabAdvanced, Group = "gi",
                Visible = m => m.FindPass("Meta") >= 0 || m.FindPass("META") >= 0,
                Get = m => GiIndex(m.globalIlluminationFlags),
                Set = (m, v) => m.globalIlluminationFlags = WithGi(m.globalIlluminationFlags, MaterialPropertyModel.ToInt(v)),
                // None (EmissiveIsBlack): a Material's own default. URP sets Baked only on materials it
                // creates itself, so most existing assets keep None and must not all read as "edited".
                Default = _ => 0,
                Control = o => BindSetting(new PopupField<string>(giNames, 0), o,
                    v => giNames[Mathf.Clamp(MaterialPropertyModel.ToInt(v), 0, giNames.Count - 1)], s => Mathf.Max(0, giNames.IndexOf(s))),
            });

            return list;
        }

        // A property-backed option, added only when the shader declares the property.
        private void AddProp(List<OptionDef> list, string id, string tab, string group, string prop, string label,
                             MatParamKind kind, string[] names = null, float[] values = null,
                             Func<Material, bool> visible = null, float min = 0f, float max = 1f)
        {
            int idx = _shader.FindPropertyIndex(prop);
            if (idx < 0) return;
            if (kind == MatParamKind.Range && _shader.GetPropertyType(idx) == UnityEngine.Rendering.ShaderPropertyType.Range)
            {
                var r = _shader.GetPropertyRangeLimits(idx);
                min = r.x; max = r.y;
            }
            var param = new MatParam
            {
                Name = prop, Label = label, Tooltip = prop, Category = label, Kind = kind, ShaderIndex = idx,
                Min = min, Max = max, EnumNames = names?.ToList(), EnumValues = values?.ToList(),
            };
            list.Add(new OptionDef
            {
                Id = id, Label = label, Tab = tab, Group = group, Param = param,
                Visible = m => m.HasProperty(prop) && (visible == null || visible(m)),
            });
        }

        private const MaterialGlobalIlluminationFlags GiMask =
            MaterialGlobalIlluminationFlags.RealtimeEmissive | MaterialGlobalIlluminationFlags.BakedEmissive |
            MaterialGlobalIlluminationFlags.EmissiveIsBlack;

        private static int GiIndex(MaterialGlobalIlluminationFlags f) =>
            (f & MaterialGlobalIlluminationFlags.RealtimeEmissive) != 0 ? 1
            : (f & MaterialGlobalIlluminationFlags.BakedEmissive) != 0 ? 2 : 0;

        private static MaterialGlobalIlluminationFlags WithGi(MaterialGlobalIlluminationFlags f, int index)
        {
            var g = index == 1 ? MaterialGlobalIlluminationFlags.RealtimeEmissive
                  : index == 2 ? MaterialGlobalIlluminationFlags.BakedEmissive
                  : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            return (f & ~GiMask) | g;
        }

        // ------------------------------------------------------------------ queries

        // Options of a tab that exist and are visible for the current values (of the first material).
        private IEnumerable<OptionDef> OptionsAvailable(string tab)
        {
            if (_mats.Length == 0 || _mats[0] == null) return Enumerable.Empty<OptionDef>();
            var m = _mats[0];
            return OptionDefs().Where(o => o.Tab == tab && SafeVisible(o, m));
        }

        private static bool SafeVisible(OptionDef o, Material m)
        {
            try { return o.Visible(m); }
            catch { return false; }
        }

        // Which options are visible right now — a change means the body must be rebuilt (rows appear or vanish).
        private string OptionsVisibilitySignature() =>
            string.Join(",", OptionsAvailable(TabSurface).Concat(OptionsAvailable(TabAdvanced)).Select(o => o.Id));

        private bool IsOptionModified(OptionDef o)
        {
            if (o.Param != null) return MaterialPropertyModel.IsModifiedAny(_mats, o.Param);
            return _mats.Any(m => m != null && !MaterialPropertyModel.ValuesEqual(o.Get(m), SettingBaseline(m, o)));
        }

        // A variant compares a material setting to its parent's; anything else to the default.
        private static object SettingBaseline(Material m, OptionDef o) =>
            m.isVariant && m.parent != null ? o.Get(m.parent) : o.Default(m);

        private void ResetOption(Material m, OptionDef o)
        {
            if (o.Param != null) MaterialPropertyModel.Reset(m, o.Param);
            else o.Set(m, SettingBaseline(m, o));
        }

        private (int leaf, int fav, int mod) OptionChipCounts(string tab)
        {
            var opts = OptionsAvailable(tab).ToList();
            return (opts.Count, opts.Count(o => IsFav(o.FavKey)), opts.Count(IsOptionModified));
        }

        private List<SectionDef> OptionSections(string tab)
        {
            var avail = OptionsAvailable(tab).ToList();
            return s_OptionGroups.Where(g => g.tab == tab && avail.Any(o => o.Group == g.id))
                .Select(g => new SectionDef { Id = g.id, Label = g.label }).ToList();
        }

        private IEnumerable<string> OptionCollapseKeys(string tab) =>
            s_OptionGroups.Where(g => g.tab == tab).Select(g => "opt:" + g.id);

        // Favorited options (both tabs when `tab` is null) as Settings for a Favorites group.
        private List<Setting> OptionFavoriteSettings(string tab)
        {
            var list = new List<Setting>();
            foreach (var o in OptionsAvailable(TabSurface).Concat(OptionsAvailable(TabAdvanced)))
                if ((tab == null || o.Tab == tab) && IsFav(o.FavKey))
                {
                    var opt = o;
                    list.Add(new Setting { BuildRow = () => BuildOptionRow(opt) });
                }
            return list;
        }

        // ------------------------------------------------------------------ build

        private void BuildOptionsTab(VisualElement body, string tab)
        {
            AddFavoriteGroup(body, includeProps: false, OptionFavoriteSettings(tab));
            BuildOptionsContent(body, tab, showEmpty: true);
        }

        // The option groups of a tab (filtered by the rail section — only on the tab itself —, search and
        // chips), each a collapsible group like a category.
        private void BuildOptionsContent(VisualElement host, string tab, bool showEmpty)
        {
            string section = _tab == tab ? CurrentSection() : "all";
            bool forceOpen = !string.IsNullOrEmpty(_search.Trim());
            bool Show(OptionDef o) =>
                (section == "all" || o.Group == section)
                && SearchMatches(o.Label, o.Param?.Name)
                && (_filter != "fav" || IsFav(o.FavKey))
                && (_filter != "mod" || IsOptionModified(o));

            var opts = OptionsAvailable(tab).Where(Show).ToList();
            int shown = 0;
            foreach (var (gTab, gId, gLabel) in s_OptionGroups)
            {
                if (gTab != tab) continue;
                var rows = opts.Where(o => o.Group == gId).ToList();
                if (rows.Count == 0) continue;
                var (_, content, _) = AddGroupShell(host, "opt:" + gId, gLabel, rows.Count, forceOpen);
                foreach (var o in rows) content.Add(BuildOptionRow(o));
                shown += rows.Count;
            }

            if (shown == 0 && showEmpty)
            {
                var empty = new Label(
                    !string.IsNullOrEmpty(_search.Trim()) ? $"No options match “{_search}”."
                    : _filter == "fav" ? "No favorite options."
                    : _filter == "mod" ? "No modified options."
                    : "No options exposed (enable “Allow Material Override” in the graph's settings).");
                empty.AddToClassList("mat-empty");
                host.Add(empty);
            }
        }

        private VisualElement BuildOptionRow(OptionDef o)
        {
            if (o.Param != null) return BuildRow(o.Param);

            var row = MakeElement("mat-row");
            row.EnableInClassList("mat-row--modified", IsOptionModified(o));
            if (IsFav(o.FavKey)) row.AddToClassList("mat-row--fav");

            var labelCol = MakeElement("mat-label-col");
            var label = new Label(o.Label) { tooltip = o.Label };
            label.AddToClassList("mat-plabel");
            labelCol.Add(label);
            row.Add(labelCol);
            row.Add(MakeElement("mat-row-lock"));

            var control = o.Control(o);
            AttachLabelDragger(label, control);
            var controlHost = MakeElement("mat-pcontrol");
            controlHost.Add(control);
            row.Add(controlHost);

            var tools = MakeElement("mat-row-tools");
            var reset = MakeIconButton("↺", "Reset to default", () =>
            {
                Apply("Reset " + o.Label, m => ResetOption(m, o));
                RebuildBodyOnly();
            });
            reset.AddToClassList("mat-tool-reset");
            tools.Add(reset);
            var star = MakeIconButton(IsFav(o.FavKey) ? "★" : "☆", "Pin to favorites", () => ToggleFav(o.FavKey));
            star.AddToClassList("mat-tool-fav");
            tools.Add(star);
            row.Add(tools);

            _optionRows.Add((row, o));
            return row;
        }

        // Bind a material-setting control: seed from the first material (mixed when they differ), write to all.
        private BaseField<T> BindSetting<T>(BaseField<T> field, OptionDef o, Func<object, T> toControl, Func<T, object> toModel)
        {
            void Seed()
            {
                field.SetValueWithoutNotify(toControl(o.Get(_mats[0])));
                var first = o.Get(_mats[0]);
                field.showMixedValue = _mats.Skip(1).Any(m => !MaterialPropertyModel.ValuesEqual(first, o.Get(m)));
            }
            Seed();
            field.RegisterValueChangedCallback(e =>
            {
                object v = toModel(e.newValue);
                Apply(o.Label, m => o.Set(m, v));
                RefreshOptionRows();
                RefreshChrome();
                if (OptionsVisibilitySignature() != _optionsSignature)
                    _tabBody?.schedule.Execute(RebuildBodyOnly);
            });
            RegisterRefresher("opt:" + o.Id, () =>
            {
                if (HasFocusWithin(field)) return;
                Seed();
                RefreshOptionRows();
            });
            return field;
        }

        private void RefreshOptionRows()
        {
            foreach (var (row, o) in _optionRows)
                row.EnableInClassList("mat-row--modified", IsOptionModified(o));
        }
    }
}
