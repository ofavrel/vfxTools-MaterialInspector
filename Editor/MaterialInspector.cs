// Material Inspector — the UI controller (built into MaterialInspectorEditor's root).
//
// The VFX Inspector's layout applied to Shader Graph materials: search + All/★/Modified chips, a
// horizontally scrollable tab strip (All · Surface Options · Surface Inputs · Advanced Options), a
// per-tab horizontal section rail (the blackboard categories on Surface Inputs), collapsible groups,
// property rows with hover ↺/★ tools, and a "N edited · Reset tab" footer.
//
// This core partial holds lifecycle, Rebuild/PopulateActiveTab/chrome, tabs/rail/chips/footer, the All
// tab, the Favorites group, the write pipeline (Apply) and the change poll. Surface Inputs lives in
// MaterialInspector.Properties.cs, Surface/Advanced Options in MaterialInspector.Options.cs.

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
        private const string UssPath = "Packages/com.vfxtools.materialinspector/Editor/MaterialInspector.uss";
        private const double kPollSeconds = 0.1; // external-change poll (script edits, undo, shader swap)

        // Tab ids (also the SessionState values).
        private const string TabAll = "all", TabSurface = "surface", TabInputs = "inputs", TabAdvanced = "advanced";

        // --- targets ---
        private readonly MaterialInspectorEditor _inspector;
        private Material[] _mats = Array.Empty<Material>();
        private Shader _shader;
        private List<MatParam> _params = new List<MatParam>();

        // --- ui state ---
        private MaterialInspectorState _state;
        private HashSet<string> _favorites = new HashSet<string>();
        private HashSet<string> _collapsed = new HashSet<string>();
        private HashSet<string> _constrained = new HashSet<string>();
        private string _search = "";
        private string _filter = "all";   // all | fav | mod
        private string _tab = TabAll;
        private Dictionary<string, string> _sections = new Dictionary<string, string>(); // per-tab rail section
        private List<TabDef> _tabDefs;

        // --- persistent chrome ---
        private ToolbarSearchField _searchField;
        private VisualElement _chipsHost, _tabsHost, _railContainer, _tabBody;
        private Label _footNote;
        private Button _resetAllBtn;

        // --- change poll ---
        private int[] _dirtyCounts = Array.Empty<int>();
        private Shader[] _shaders = Array.Empty<Shader>();
        private double _lastPoll;

        internal MaterialInspector(MaterialInspectorEditor inspector) { _inspector = inspector; }
        private bool IsSolo => !string.IsNullOrEmpty(_inspector.SoloTab);

        private sealed class TabDef
        {
            public string Id;
            public string Label;
            public int Count = -1;                  // -1 => no badge
            public bool HasRail;
            public Func<List<SectionDef>> Sections; // rail entries beyond "All"
            public Func<string, List<SectionDef>> SubSections; // a section's subcategories (second rail row)
            public Action<VisualElement> Build;
            public Func<(int leaf, int fav, int mod)> ChipCounts;
        }

        private sealed class SectionDef
        {
            public string Id;
            public string Label;
            public Color Dot;
            public bool HasDot;
        }

        // ------------------------------------------------------------------ lifecycle

        public void Enable()
        {
            _lastPoll = EditorApplication.timeSinceStartup;
            Undo.undoRedoPerformed += OnUndoRedo;
            EditorApplication.projectChanged += OnProjectChanged;
            EditorApplication.update += Tick;
        }

        public void Disable()
        {
            Undo.undoRedoPerformed -= OnUndoRedo;
            EditorApplication.projectChanged -= OnProjectChanged;
            EditorApplication.update -= Tick;
        }

        // Fix the edited set (all share one Shader Graph shader — checked by the host) and load the
        // per-shader UI state + the property list.
        public void SetTargets(IEnumerable<Material> materials)
        {
            _mats = materials.Where(m => m != null).ToArray();
            _shader = _mats.Length > 0 ? _mats[0].shader : null;

            string guid = _shader != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(_shader)) : null;
            _state = new MaterialInspectorState(guid);
            _favorites = _state.LoadFavorites();
            _collapsed = _state.LoadCollapsed();
            _constrained = _state.LoadConstrained();
            _search = _state.Search;
            _filter = _state.Filter;
            _tab = IsSolo ? _inspector.SoloTab : _state.Tab;
            _sections = MaterialInspectorState.UnpackSections(_state.Sections);

            LoadParams();
            SnapshotDirty();
        }

        private void LoadParams()
        {
            _params = MaterialPropertyModel.BuildParams(_shader, ShaderGraphMetadataReader.Read(_shader));
            _optionDefs = null; // a re-import may add/remove "Allow Material Override" properties
            BuildCategoryColorMap();
        }

        // A .shadergraph was re-imported: the property set / categories may have changed.
        private void OnProjectChanged()
        {
            if (_mats.Length == 0 || _mats[0] == null) return;
            if (!StillValid()) { RequestEditorRebuild(); return; }
            LoadParams();
            Rebuild();
        }

        private void OnUndoRedo()
        {
            if (_mats.Length == 0 || _mats.Any(m => m == null)) return;
            if (_mats.Any(m => m.shader != _shader)) { OnShaderChanged(); return; }
            SnapshotDirty();
            RefreshAll();
        }

        // ~10 Hz: pick up edits made outside this inspector (scripts, other inspectors, the shader popup
        // in the header) by watching each material's dirty count.
        private void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now - _lastPoll < kPollSeconds) return;
            _lastPoll = now;
            if (_mats.Length == 0) return;

            bool changed = false;
            for (int i = 0; i < _mats.Length; i++)
            {
                var m = _mats[i];
                if (m == null) return; // being destroyed; the host editor goes away too
                if (m.shader != _shaders[i]) { OnShaderChanged(); return; }
                if (EditorUtility.GetDirtyCount(m) != _dirtyCounts[i]) changed = true;
            }
            if (!changed) return;
            SnapshotDirty();
            RefreshAll();
        }

        private void SnapshotDirty()
        {
            _dirtyCounts = _mats.Select(m => m != null ? EditorUtility.GetDirtyCount(m) : 0).ToArray();
            _shaders = _mats.Select(m => m != null ? m.shader : null).ToArray();
        }

        // The shader was swapped (header popup, undo, script): rebuild for the new Shader Graph, or hand
        // the material back to the stock inspector when it no longer qualifies.
        private void OnShaderChanged()
        {
            if (StillValid()) { SetTargets(_mats); Rebuild(); }
            else RequestEditorRebuild();
        }

        private bool StillValid() => MaterialInspectorEditor.Qualifies(_mats);

        private static void RequestEditorRebuild() =>
            EditorApplication.delayCall += () => ActiveEditorTracker.sharedTracker.ForceRebuild();

        // ------------------------------------------------------------------ build

        public void Rebuild()
        {
            var root = _inspector.Root;
            if (root == null) return;
            root.Clear();
            root.AddToClassList("mat-root");

            var uss = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (uss != null && !root.styleSheets.Contains(uss))
                root.styleSheets.Add(uss);

            if (_mats.Length == 0 || _shader == null)
            {
                var ph = new Label("No material to edit.");
                ph.AddToClassList("mat-placeholder");
                root.Add(ph);
                return;
            }

            _tabDefs = BuildTabDefs();
            if (_tabDefs.All(t => t.Id != _tab)) _tab = _tabDefs[0].Id;
            BuildCategoryColorMap();
            root.Add(BuildChrome());

            // Horizontal ScrollView so the tab strip scrolls (wheel/drag) when the Inspector is too narrow.
            var tabsScroll = new ScrollView(ScrollViewMode.Horizontal);
            tabsScroll.AddToClassList("mat-tabs");
            tabsScroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            tabsScroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            AttachHScroll(tabsScroll);
            _tabsHost = tabsScroll;
            root.Add(_tabsHost);

            _railContainer = MakeElement("mat-rail-host");
            root.Add(_railContainer);

            _tabBody = new ScrollView { name = "body" };
            _tabBody.AddToClassList("mat-scroll");
            root.Add(_tabBody);

            root.Add(BuildFooter());
            PopulateActiveTab();
        }

        // The ordered tab set. Options tabs only show when the shader exposes something there (a graph
        // without "Allow Material Override" has no Surface Options rows).
        private List<TabDef> BuildTabDefs()
        {
            var tabs = new List<TabDef>
            {
                new TabDef { Id = TabAll, Label = "All", Build = BuildAllTab, ChipCounts = AllChipCounts },
            };
            if (OptionsAvailable(TabSurface).Any())
                tabs.Add(new TabDef
                {
                    Id = TabSurface, Label = "Surface Options", HasRail = true,
                    Sections = () => OptionSections(TabSurface),
                    Build = body => BuildOptionsTab(body, TabSurface),
                    ChipCounts = () => OptionChipCounts(TabSurface),
                });
            tabs.Add(new TabDef
            {
                Id = TabInputs, Label = "Surface Inputs", Count = _params.Count(p => !p.IsStruct),
                HasRail = true, Sections = PropertySections, SubSections = PropertySubSections,
                Build = body => { AddFavoriteGroup(body, includeProps: true, null); PopulateProperties(body); },
                ChipCounts = PropertyChipCounts,
            });
            if (OptionsAvailable(TabAdvanced).Any())
                tabs.Add(new TabDef
                {
                    Id = TabAdvanced, Label = "Advanced Options", HasRail = true,
                    Sections = () => OptionSections(TabAdvanced),
                    Build = body => BuildOptionsTab(body, TabAdvanced),
                    ChipCounts = () => OptionChipCounts(TabAdvanced),
                });
            return tabs;
        }

        private TabDef ActiveTabDef() => _tabDefs?.FirstOrDefault(t => t.Id == _tab) ?? _tabDefs?[0];

        private (int leaf, int fav, int mod) PropertyChipCounts()
        {
            var leaves = _params.Where(p => !p.IsStruct).ToList();
            return (leaves.Count,
                    leaves.Count(p => IsFav(FavKeyOf(p))),
                    leaves.Count(p => MaterialPropertyModel.IsModifiedAny(_mats, p)));
        }

        private (int leaf, int fav, int mod) AllChipCounts()
        {
            var p = PropertyChipCounts();
            var s = OptionChipCounts(TabSurface);
            var a = OptionChipCounts(TabAdvanced);
            return (p.leaf + s.leaf + a.leaf, p.fav + s.fav + a.fav, p.mod + s.mod + a.mod);
        }

        // Surface Inputs sections = the blackboard categories, in graph order, each with its accent dot.
        private List<SectionDef> PropertySections()
        {
            var cats = new List<string>();
            foreach (var p in _params)
                if (!cats.Contains(p.Category)) cats.Add(p.Category);
            return cats.Select(c => new SectionDef { Id = c, Label = c, Dot = GetCategoryColor(c), HasDot = true }).ToList();
        }

        // Search + chips. Built once per Rebuild; the search field survives PopulateActiveTab (keeps focus).
        private VisualElement BuildChrome()
        {
            var subbar = MakeElement("mat-subbar");

            _searchField = new ToolbarSearchField();
            _searchField.AddToClassList("mat-search");
            _searchField.placeholderText = "Search…";
            _searchField.value = _search;
            _searchField.RegisterValueChangedCallback(e =>
            {
                _search = e.newValue ?? "";
                _state.Search = _search;
                PopulateActiveTab();
            });
            subbar.Add(_searchField);

            _chipsHost = MakeElement("mat-filterchips");
            subbar.Add(_chipsHost);
            return subbar;
        }

        // Repopulate tabs/chips/rail/body for the current tab/filter/search/section, leaving the search
        // field intact.
        private void PopulateActiveTab()
        {
            if (_tabBody == null) return;
            var def = ActiveTabDef();
            if (def == null) return;

            PopulateChips();
            PopulateTabs();

            _railContainer.Clear();
            if (def.HasRail)
            {
                var rail = BuildRail(def);
                _railContainer.Add(rail);
                var subs = CurrentSubSections();
                if (subs.Count > 0)
                {
                    rail.AddToClassList("mat-hrail--has-sub"); // the two rows read as one band
                    _railContainer.Add(BuildSubRail(subs));
                }
            }

            _tabBody.Clear();
            _refreshers.Clear();
            _structHeaders.Clear();
            _optionRows.Clear();
            def.Build(_tabBody);
            _optionsSignature = OptionsVisibilitySignature();

            UpdateFooter();
        }

        private void RebuildBodyOnly() => PopulateActiveTab();

        private void PopulateTabs()
        {
            if (_tabsHost == null) return;
            if (IsSolo) { _tabsHost.style.display = DisplayStyle.None; return; }
            _tabsHost.style.display = DisplayStyle.Flex;
            _tabsHost.Clear();
            foreach (var def in _tabDefs)
                _tabsHost.Add(MakeTab(def.Id, def.Label, def.Count));
        }

        private void PopulateChips()
        {
            if (_chipsHost == null) return;
            _chipsHost.Clear();
            var def = ActiveTabDef();
            var (leaf, fav, mod) = def?.ChipCounts != null ? def.ChipCounts() : (0, 0, 0);
            _chipsHost.Add(MakeChip("all", "All", leaf));
            _chipsHost.Add(MakeChip("fav", "★", fav));
            _chipsHost.Add(MakeChip("mod", "Modified", mod));
        }

        private Button MakeTab(string id, string label, int count)
        {
            // Child Labels (not the Button's own text) so label + badge flow as flex items. ClickEvent so
            // Alt is observable: Alt+click folds/unfolds the whole tab body.
            var tab = new Button();
            tab.AddToClassList("mat-tab");
            tab.tooltip = "Alt+click to expand/collapse all · right-click to open in a new window";
            if (id != TabAll)
                tab.AddManipulator(new ContextualMenuManipulator(evt =>
                    evt.menu.AppendAction("Open in new window", _ => _inspector.OpenSolo(id))));
            tab.RegisterCallback<ClickEvent>(e =>
            {
                if (e.altKey)
                {
                    var keys = TabCollapseKeys(id).ToList();
                    bool collapse = keys.Any(k => !_collapsed.Contains(k));
                    SetCollapsedAll(keys, collapse);
                    _state.SaveCollapsed(_collapsed);
                }
                _tab = id; _state.Tab = id;
                PopulateActiveTab();
            });
            if (_tab == id) tab.AddToClassList("mat-tab--active");
            tab.Add(new Label(label));
            if (count >= 0)
            {
                var badge = new Label(count.ToString());
                badge.AddToClassList("mat-tabcount");
                tab.Add(badge);
            }
            return tab;
        }

        private Button MakeChip(string id, string label, int count)
        {
            var chip = new Button(() => { _filter = id; _state.Filter = id; RebuildBodyOnly(); });
            chip.AddToClassList("mat-fchip");
            if (_filter == id) chip.AddToClassList("mat-fchip--active");
            chip.Add(new Label(label));
            var n = new Label(count.ToString());
            n.AddToClassList("mat-fchip-n");
            chip.Add(n);
            return chip;
        }

        // ------------------------------------------------------------------ rail

        private string CurrentSection()
        {
            var def = ActiveTabDef();
            if (def == null || !def.HasRail) return "all";
            if (!_sections.TryGetValue(_tab, out var s) || string.IsNullOrEmpty(s)) return "all";
            // a section that no longer exists (category renamed in the graph) falls back to All
            return s == "all" || def.Sections().Any(x => x.Id == s) ? s : "all";
        }

        private void SetSection(string id)
        {
            _sections[_tab] = id;
            _state.Sections = MaterialInspectorState.PackSections(_sections);
        }

        // The subcategories of the selected section (empty when none, or on the "All" section).
        private List<SectionDef> CurrentSubSections()
        {
            var def = ActiveTabDef();
            string sec = CurrentSection();
            if (def?.SubSections == null || sec == "all") return new List<SectionDef>();
            return def.SubSections(sec) ?? new List<SectionDef>();
        }

        // The selected subcategory of the selected section, remembered per section under "<tab>/<section>".
        private string CurrentSubSection()
        {
            var subs = CurrentSubSections();
            if (subs.Count == 0) return "all";
            if (!_sections.TryGetValue(_tab + "/" + CurrentSection(), out var s) || string.IsNullOrEmpty(s)) return "all";
            return subs.Any(x => x.Id == s) ? s : "all"; // renamed/removed subcategory → All
        }

        private void SetSubSection(string id)
        {
            _sections[_tab + "/" + CurrentSection()] = id;
            _state.Sections = MaterialInspectorState.PackSections(_sections);
        }

        // The section rail of a tab: "All" + the tab's sections.
        private VisualElement BuildRail(TabDef def)
        {
            string sel = CurrentSection();
            var buttons = new List<(string id, string label, Color dot, bool hasDot)> { ("all", "All", default, false) };
            buttons.AddRange(def.Sections().Select(s => (s.Id, s.Label, s.Dot, s.HasDot)));
            return BuildRailRow(buttons, sel, id => SetSection(id), "mat-hrail");
        }

        // The subcategory rail under the category rail (Surface Inputs, a category that has subcategories
        // selected): "All" + the subcategories, no dots.
        private VisualElement BuildSubRail(List<SectionDef> subs)
        {
            string sel = CurrentSubSection();
            var buttons = new List<(string id, string label, Color dot, bool hasDot)> { ("all", "All", default, false) };
            buttons.AddRange(subs.Select(s => (s.Id, s.Label, default(Color), false)));
            var rail = BuildRailRow(buttons, sel, id => SetSubSection(id), "mat-hrail");
            rail.AddToClassList("mat-hrail--sub");
            return rail;
        }

        private ScrollView BuildRailRow(List<(string id, string label, Color dot, bool hasDot)> buttons,
                                        string selected, Action<string> select, string cls)
        {
            var rail = new ScrollView(ScrollViewMode.Horizontal);
            rail.AddToClassList(cls);
            rail.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            rail.verticalScrollerVisibility = ScrollerVisibility.Hidden;

            Button active = null;
            foreach (var (id, label, dot, hasDot) in buttons)
            {
                var btn = MakeRailButton(id, label, dot, hasDot, selected == id, () => { select(id); PopulateActiveTab(); });
                if (selected == id) active = btn;
                rail.Add(btn);
            }

            AttachHScroll(rail);

            // The rail is rebuilt (offset 0) on every click: scroll the selected section back into view.
            if (active != null)
            {
                EventCallback<GeometryChangedEvent> onGeom = null;
                onGeom = _ => { rail.UnregisterCallback(onGeom); rail.ScrollTo(active); };
                rail.RegisterCallback(onGeom);
            }
            return rail;
        }

        // A horizontal ScrollView scrolls on a vertical (or horizontal) wheel when its content overflows.
        private static void AttachHScroll(ScrollView sv)
        {
            sv.RegisterCallback<WheelEvent>(e =>
            {
                float content = sv.contentContainer.layout.width;
                if (content <= sv.layout.width) return;
                float d = Mathf.Abs(e.delta.x) > Mathf.Abs(e.delta.y) ? e.delta.x : e.delta.y;
                if (Mathf.Approximately(d, 0)) return;
                sv.scrollOffset = new Vector2(sv.scrollOffset.x + d * 18f, sv.scrollOffset.y);
                e.StopPropagation();
            });
        }

        private Button MakeRailButton(string id, string label, Color dot, bool hasDot, bool active, Action onClick)
        {
            var btn = new Button(onClick);
            btn.AddToClassList("mat-hrail-btn");
            if (active) btn.AddToClassList("mat-hrail-btn--active");
            if (hasDot)
            {
                var d = MakeElement("mat-rail-dot");
                d.style.backgroundColor = dot;
                btn.Add(d);
            }
            btn.Add(new Label(label));
            return btn;
        }

        // ------------------------------------------------------------------ All tab

        // Everything stacked: one unified Favorites group, then Surface Options / Surface Inputs / Advanced
        // Options under collapsible top-level headers. No rail (search + chips still filter).
        private void BuildAllTab(VisualElement body)
        {
            AddFavoriteGroup(body, includeProps: true, OptionFavoriteSettings(null));

            if (OptionsAvailable(TabSurface).Any())
                AddAllSection(body, "Surface Options", c => BuildOptionsContent(c, TabSurface, showEmpty: false));
            AddAllSection(body, "Surface Inputs", c => PopulateProperties(c, showEmpty: false));
            if (OptionsAvailable(TabAdvanced).Any())
                AddAllSection(body, "Advanced Options", c => BuildOptionsContent(c, TabAdvanced, showEmpty: false));
        }

        private void AddAllSection(VisualElement body, string heading, Action<VisualElement> buildContent)
        {
            string key = "all:" + heading;
            bool open = !_collapsed.Contains(key);

            var header = MakeElement("mat-allsection-head");
            var twirl = new Label(open ? "▾" : "▸") { pickingMode = PickingMode.Ignore };
            twirl.AddToClassList("mat-allsection-twirl");
            header.Add(twirl);
            var titleLbl = new Label(heading);
            titleLbl.AddToClassList("mat-allsection-title");
            header.Add(titleLbl);
            header.tooltip = "Click to expand/collapse · Alt+click for all nested";
            header.RegisterCallback<ClickEvent>(e =>
            {
                bool collapse = !_collapsed.Contains(key);
                if (collapse) _collapsed.Add(key); else _collapsed.Remove(key);
                if (e.altKey) SetCollapsedAll(AllSectionCollapseKeys(heading), collapse);
                _state.SaveCollapsed(_collapsed);
                RebuildBodyOnly();
            });
            body.Add(header);

            var content = MakeElement("mat-allsection-content");
            content.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            buildContent(content);
            body.Add(content);
        }

        // ------------------------------------------------------------------ groups / collapse

        private void ToggleCollapse(string key)
        {
            if (!_collapsed.Remove(key)) _collapsed.Add(key);
            _state.SaveCollapsed(_collapsed);
            RebuildBodyOnly();
        }

        // The collapsible shell of a `.mat-group` (twirl + title + optional count, and an empty content
        // container), wired to the `_collapsed` key. `forceOpen` (search active) disables the toggle.
        private (VisualElement header, VisualElement content, bool open) AddGroupShell(
            VisualElement host, string key, string heading, int count = -1, bool forceOpen = false)
        {
            bool open = forceOpen || !_collapsed.Contains(key);

            var group = MakeElement("mat-group");
            var header = MakeElement("mat-group-header");
            var twirl = new Label(open ? "▾" : "▸") { pickingMode = PickingMode.Ignore };
            twirl.AddToClassList("mat-group-twirl");
            header.Add(twirl);
            var titleLbl = new Label(heading);
            titleLbl.AddToClassList("mat-group-title");
            header.Add(titleLbl);
            if (count >= 0)
            {
                var countLbl = new Label(count.ToString());
                countLbl.AddToClassList("mat-group-count");
                header.Add(countLbl);
            }
            if (!forceOpen)
            {
                header.tooltip = "Click to expand/collapse";
                header.RegisterCallback<ClickEvent>(_ => ToggleCollapse(key));
            }
            group.Add(header);

            var content = MakeElement("mat-group-content");
            content.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            group.Add(content);
            host.Add(group);
            return (header, content, open);
        }

        private IEnumerable<string> AllSectionCollapseKeys(string heading)
        {
            switch (heading)
            {
                case "Surface Options": return OptionCollapseKeys(TabSurface);
                case "Surface Inputs": return PropertyCollapseKeys();
                case "Advanced Options": return OptionCollapseKeys(TabAdvanced);
                default: return Enumerable.Empty<string>();
            }
        }

        private IEnumerable<string> TabCollapseKeys(string tabId)
        {
            switch (tabId)
            {
                case TabInputs: return PropertyCollapseKeys().Append(FavoritesKey);
                case TabSurface: return OptionCollapseKeys(TabSurface);
                case TabAdvanced: return OptionCollapseKeys(TabAdvanced);
                case TabAll:
                    return new[] { "all:Surface Options", "all:Surface Inputs", "all:Advanced Options", FavoritesKey }
                        .Concat(PropertyCollapseKeys()).Concat(OptionCollapseKeys(TabSurface)).Concat(OptionCollapseKeys(TabAdvanced));
                default: return Enumerable.Empty<string>();
            }
        }

        private void SetCollapsedAll(IEnumerable<string> keys, bool collapse)
        {
            foreach (var k in keys)
                if (collapse) _collapsed.Add(k); else _collapsed.Remove(k);
        }

        // ------------------------------------------------------------------ favorites

        // A favorite-able row from any source (property, option) that knows how to render itself.
        private sealed class Setting
        {
            public Func<VisualElement> BuildRow;
        }

        private const string FavoritesKey = "Favorites";

        // Prepend a "Favorites" group to a tab body — unless the rail, a chip or the search already narrows
        // the list (those isolate favorites themselves).
        private void AddFavoriteGroup(VisualElement body, bool includeProps, List<Setting> extraFavs)
        {
            if (CurrentSection() != "all" || _filter != "all" || !string.IsNullOrEmpty(_search.Trim()))
                return;

            if (includeProps) BuildStructLeavesMap();
            var propDisplay = includeProps ? ComputeFavoriteDisplay() : null;
            int propLeaves = propDisplay?.Count(e => !e.IsStruct) ?? 0;
            int total = propLeaves + (extraFavs?.Count ?? 0);
            if (total == 0) return;

            bool open = !_collapsed.Contains(FavoritesKey);
            var group = MakeElement("mat-group");
            group.AddToClassList("mat-pinned-group");

            var header = MakeElement("mat-group-header");
            var twirl = new Label(open ? "▾" : "▸") { pickingMode = PickingMode.Ignore };
            twirl.AddToClassList("mat-group-twirl");
            header.Add(twirl);
            var star = new Label("★") { pickingMode = PickingMode.Ignore };
            star.AddToClassList("mat-group-star");
            header.Add(star);
            var titleLabel = new Label("Favorites");
            titleLabel.AddToClassList("mat-group-title");
            header.Add(titleLabel);
            var countLabel = new Label(total.ToString());
            countLabel.AddToClassList("mat-group-count");
            header.Add(countLabel);
            header.tooltip = "Click to expand/collapse";
            header.RegisterCallback<ClickEvent>(_ => ToggleCollapse(FavoritesKey));
            group.Add(header);

            var content = MakeElement("mat-group-content");
            content.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            if (propDisplay != null && propDisplay.Count > 0)
                AddDisplayEntries(content, propDisplay, forceOpen: false);
            if (extraFavs != null)
                foreach (var s in extraFavs) content.Add(s.BuildRow());
            group.Add(content);

            body.Add(group);
        }

        // Favorites are namespaced so properties and material settings coexist in one set:
        // "prop:<reference>" (incl. property-backed options such as _Surface), "opt:<id>".
        private static string FavKeyOf(MatParam p) => "prop:" + p.Key;
        private bool IsFav(string key) => _favorites.Contains(key);

        private void ToggleFav(string key)
        {
            if (!_favorites.Remove(key)) _favorites.Add(key);
            _state.SaveFavorites(_favorites);
            RebuildBodyOnly();
        }

        // ------------------------------------------------------------------ footer

        private VisualElement BuildFooter()
        {
            var footer = MakeElement("mat-footer");
            _footNote = new Label();
            _footNote.AddToClassList("mat-foot-note");
            footer.Add(_footNote);

            _resetAllBtn = new Button(ResetActiveTab) { text = "Reset tab" };
            _resetAllBtn.tooltip = "Reset every modified setting on the active tab (a variant reverts its overrides).";
            _resetAllBtn.AddToClassList("mat-btn");
            footer.Add(_resetAllBtn);

            UpdateFooter();
            return footer;
        }

        private int ActiveTabModifiedCount()
        {
            switch (_tab)
            {
                case TabInputs: return PropertyChipCounts().mod;
                case TabSurface: return OptionChipCounts(TabSurface).mod;
                case TabAdvanced: return OptionChipCounts(TabAdvanced).mod;
                default: return AllChipCounts().mod;
            }
        }

        private void ResetActiveTab()
        {
            bool props = _tab == TabInputs || _tab == TabAll;
            bool surface = _tab == TabSurface || _tab == TabAll;
            bool advanced = _tab == TabAdvanced || _tab == TabAll;
            var leaves = props ? _params.Where(p => !p.IsStruct && MaterialPropertyModel.IsModifiedAny(_mats, p)).ToList()
                               : new List<MatParam>();
            var options = new List<OptionDef>();
            if (surface) options.AddRange(OptionsAvailable(TabSurface).Where(IsOptionModified));
            if (advanced) options.AddRange(OptionsAvailable(TabAdvanced).Where(IsOptionModified));
            if (leaves.Count == 0 && options.Count == 0) return;

            Apply("Reset " + TabLabel(_tab), m =>
            {
                foreach (var p in leaves) MaterialPropertyModel.Reset(m, p);
                foreach (var o in options) ResetOption(m, o);
            });
            RebuildBodyOnly();
        }

        private string TabLabel(string id) => _tabDefs?.FirstOrDefault(t => t.Id == id)?.Label ?? id;

        private void UpdateFooter()
        {
            if (_footNote == null || _shader == null) return;
            int mod = ActiveTabModifiedCount();
            string edited = mod > 0 ? $"{mod} edited" : (_mats.Any(m => m.isVariant) ? "No overrides" : "All defaults");
            string extra = _mats.Length > 1 ? $" · {_mats.Length} materials" : "";
            _footNote.text = $"{edited} · {_shader.name}{extra}";
            _resetAllBtn?.SetEnabled(mod > 0);
        }

        // Chips counts + footer, after any value change (cheap: a few material reads per row).
        private void RefreshChrome()
        {
            PopulateChips();
            UpdateFooter();
        }

        // ------------------------------------------------------------------ writes

        // The single write path: undo record → per-material write → property drawers (keywords of
        // [Toggle(KW)] / [KeywordEnum]) → the ShaderGUI's ValidateMaterial (render queue, passes, keywords)
        // → preview refresh. The dirty-count snapshot is retaken so the poll doesn't treat our own edit as
        // an external one.
        private void Apply(string label, Action<Material> write)
        {
            if (_mats.Length == 0) return;
            Undo.RecordObjects(_mats, $"Modify {label} of {Title()}");
            foreach (var m in _mats)
                if (m != null) write(m);
            MaterialEditor.ApplyMaterialPropertyDrawers(_mats);
            MaterialEditorBridge.Validate(_inspector, _mats);
            SnapshotDirty();
        }

        private string Title() => _mats.Length == 1 ? _mats[0].name : $"{_mats.Length} Materials";

        // Re-read every bound control (external change / undo) and the chrome; rebuild the body only if
        // the set of visible options changed (e.g. Surface Type flipped to Transparent by undo).
        private void RefreshAll()
        {
            if (_tabBody == null) return;
            if (OptionsVisibilitySignature() != _optionsSignature) { RebuildBodyOnly(); return; }
            foreach (var list in _refreshers.Values)
                foreach (var refresh in list) refresh();
            RefreshStructHeaders();
            RefreshChrome();
        }

        // ------------------------------------------------------------------ helpers

        private bool SearchMatches(string label, string name = null)
        {
            string q = _search.Trim().ToLowerInvariant();
            return string.IsNullOrEmpty(q)
                   || (label != null && label.ToLowerInvariant().Contains(q))
                   || (name != null && name.ToLowerInvariant().Contains(q));
        }

        private string EmptyMessage()
        {
            if (_filter == "mod") return "Nothing edited yet — every property matches its default.";
            if (_filter == "fav") return "No favorite properties. Hover a row and tap ★ to add one.";
            if (!string.IsNullOrEmpty(_search.Trim())) return $"No properties match “{_search}”.";
            return "This Shader Graph exposes no properties.";
        }

        private static VisualElement MakeElement(string cls)
        {
            var ve = new VisualElement();
            ve.AddToClassList(cls);
            return ve;
        }

        private static Button MakeIconButton(string glyph, string tooltip, Action onClick)
        {
            var b = new Button(onClick) { text = glyph, tooltip = tooltip };
            b.AddToClassList("mat-iconbtn");
            return b;
        }
    }
}
