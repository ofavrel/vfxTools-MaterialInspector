# Material Inspector — developer notes

Ground truth for contributors. Same architecture as the VFX Inspector (one host, one partial-class controller,
pure helpers, bridges); read its `OVERVIEW.md` for the shared patterns (descriptor tables, `TabDef`/`SectionDef`,
refreshers, `PopulateActiveTab`).

## Files

| File | Role |
|---|---|
| `Editor/MaterialInspectorEditor.cs` | Host. `MaterialEditor` subclass, `[CustomEditor(typeof(Material))]`. `CreateInspectorGUI` returns our root only when `Qualifies` (all targets on the same Shader Graph shader) and `MaterialInspectorState.Enabled`; else `null` → inherited IMGUI. Tear-off (pending solo tab), Tools menu. |
| `Editor/MaterialInspector.cs` | Controller core: lifecycle, chrome (search, chips, tabs, rail, footer), All tab, Favorites group, `Apply` (single write path), change poll. |
| `Editor/MaterialInspector.Properties.cs` | Surface Inputs: category groups, gate, compound cards, rows, `Bind<T>`, refreshers, constrain lock, copy/paste. |
| `Editor/MaterialInspector.Options.cs` | Surface / Advanced Options: `OptionDef` descriptor table (property-backed rows + material settings). |
| `Editor/MaterialPropertyModel.cs` | Row list (`BuildParams`) + value get/set/default/modified/reset/mixed/locked per material. |
| `Editor/MaterialPropertyLayout.cs` | Pure: `Classify` (control kind from type + attributes + SG type), enum attribute parsing, gate detection, category colors. |
| `Editor/ShaderGraphMetadataReader.cs` | SerializedObject bridge to the `ShaderGraphMetadata` sub-asset. |
| `Editor/MaterialEditorBridge.cs` | Reflection bridge: get the ShaderGUI (for `ValidateMaterial`). |
| `Editor/MaterialInspectorState.cs` | EditorPrefs (per shader GUID: favorites, collapsed, constrained; global Enabled) + SessionState (tab, filter, sections, search). |
| `Editor/MaterialConstrain.cs`, `MaterialClipboard.cs` | Copies of the VFX Inspector's helpers. |
| `Editor/MaterialInspector.uss` | Copy of `VfxInspector.uss`, `vfx-*` → `mat-*`, VFX-only blocks removed. |

## Data flow

1. `CreateInspectorGUI` → `MaterialInspector.SetTargets` reads the per-shader state and builds `_params`:
   `ShaderGraphMetadataReader.Read(shader)` gives the categories and input order, `MaterialPropertyModel.BuildParams`
   matches each input to the shader's property table (`FindPropertyIndex`, type, flags, attributes, range).
2. `Rebuild` builds the chrome once; `PopulateActiveTab` rebuilds chips/tabs/rail/body on every interaction (the
   search field survives, so typing keeps focus).
3. Edits: control → `Bind<T>` → `Apply(label, write)`:
   `Undo.RecordObjects` → write per material → `MaterialEditor.ApplyMaterialPropertyDrawers` (keywords of
   `[Toggle(KW)]` / `[KeywordEnum]`) → `MaterialEditorBridge.Validate` (ShaderGUI `ValidateMaterial`: render queue,
   passes, surface keywords) → dirty-count snapshot. Then `RefreshProperty` re-syncs other controls of the same
   property (category row ↔ Favorites copy), chips and footer, and rebuilds the body when the set of visible
   options changed (`OptionsVisibilitySignature`, e.g. Surface Type → Transparent reveals Blending Mode).
4. External changes (scripts, undo, other inspectors): `EditorApplication.update` at 10 Hz compares
   `EditorUtility.GetDirtyCount` per material → `RefreshAll` (refreshers skip a focused field). A shader swap
   → `SetTargets` + `Rebuild`, or `ActiveEditorTracker.ForceRebuild` when the material no longer qualifies (the
   IMGUI path does the reverse in `OnInspectorGUI`). `projectChanged` (graph re-imported) re-reads the metadata.

## Subcategories

- Convention: a blackboard category named `Category/Sub` (`MaterialPropertyLayout.SplitCategory`: first `/` only,
  both sides trimmed and non-empty, else a plain category; the unnamed one stays General). `MatParam.Category` =
  the parent, `MatParam.SubCategory` = the sub (null = the category's own rows); compound children and
  Tiling/Offset sub-rows inherit it.
- Rail: `TabDef.SubSections(section)` (Surface Inputs: `PropertySubSections`) feeds a second rail row
  (`mat-hrail--sub`) when the selected section has subcategories. Selection stored in the same `_sections` map
  under `"<tab>/<section>"` (`CurrentSubSection` / `SetSubSection`; a vanished sub falls back to All).
- Display: `PopulateProperties` → one `BuildGroup` per category = own rows + a nested `BuildGroup(nested: true)`
  (`mat-group--sub`, no dot) per subcategory; a selected sub renders alone with the parent's dot. Collapse keys
  `cat:<Category>` and `cat:<Category>/<Sub>`. The category gate is found among its own rows only; a subcategory
  can have its own gate.

## "Modified"

- Ordinary material: value ≠ shader default (`Shader.GetPropertyDefault*Value`; texture default = empty slot;
  Tiling/Offset default = (1,1,0,0)). Material settings: render queue = shader queue, instancing / double-sided GI
  off, Global Illumination = None (EmissiveIsBlack, a `Material`'s own default; most assets keep it).
- Variant: `Material.IsPropertyOverriden`; ↺ = `RevertPropertyOverride`. Tiling/Offset and material settings
  compare to the parent's value. `IsPropertyLockedByAncestor` disables the row.

## Contracts to audit on an upgrade

- **Shader Graph** (`Editor/Importers/ShaderGraphMetadata.cs`): `ShaderGraphMetadata.categoryDatas`,
  `MinimalCategoryData.{categoryName, propertyDatas}`, `GraphInputData.{referenceName, isKeyword, propertyType,
  keywordType, isCompoundProperty, subProperties, tooltip}`. Enums read by name. Canary:
  `ShaderGraphMetadataReaderTests`.
- **URP** (`UniversalProperties.cs`, `BaseShaderGUI.cs`, `ShaderGraphLitGUI.cs`, `UniversalTarget.cs`): option
  property names, labels, enum names/values — see the header of `MaterialInspector.Options.cs`.
- **UnityEditor** (`MaterialEditorBridge.cs`): `MaterialEditor.CreateCustomShaderEditorIfNeeded(Shader)` (private),
  `ShaderUtil.GetCurrentCustomEditor(Shader)`, `ShaderGUIUtility.CreateShaderGUI(string)` (internal). Canary:
  `MaterialEditor_Binds`.

## Pitfalls

- Our UI replaces `MaterialEditor.OnInspectorGUI`, which is where Unity creates the ShaderGUI — hence the bridge.
  Without a ShaderGUI, writes still land but keywords / queue derived by URP go stale (warned once).
- A `VisualElement` not attached to a panel never receives `ChangeEvent`s: to script an edit in a test, call the
  model + `Apply`, not `field.value`.
- `ShaderUtil.HasInstancing` is internal: GPU Instancing shows when the shader declares `INSTANCING_ON`.
- Keep `AppDomain.GetAssemblies()` out (Unity analyzer UAC0005): types come from `typeof(Editor).Assembly` or
  `TypeCache`.
