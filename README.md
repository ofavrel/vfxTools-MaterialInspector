# Material Inspector

A denser, more controllable inspector for **Shader Graph materials**, distributed as a UPM package. Same
design and interaction model as the [VFX Inspector](https://github.com/ofavrel/vfxTools-VfxInspector).

It's a **custom inspector** (`[CustomEditor(typeof(Material))]`, a `MaterialEditor` subclass) that takes over
the property area of Unity's material inspector for materials whose shader is a Shader Graph. The header
(shader popup, Edit…, variant parent) and the preview stay Unity's. Every other material (URP Lit `.shader`,
Particles, TextMesh, custom ShaderLab…) keeps the stock inspector, untouched.

- **Tabs** (horizontally scrollable): **All** (everything stacked + one Favorites group) · **Surface Options** ·
  **Surface Inputs** · **Advanced Options**. A tab with nothing to show is hidden (Surface Options needs
  "Allow Material Override" in the graph's settings).
- **Section rail** (horizontally scrollable): the graph's **blackboard categories** on Surface Inputs (each with
  its accent dot), the option groups on the two options tabs.
- **Subcategories** (one level): name a blackboard category `Category/Sub` (e.g. `Noise/Detail`). Its properties
  belong to `Sub` inside `Category`: a second rail (`All | Sub …`) appears under the category rail when that
  category is selected, and on `All` each subcategory is a collapsible group nested in its category, after the
  category's own properties. Only the first `/` splits (`A/B/C` = subcategory `B/C` of `A`).
- **Search** + **All / ★ Favorites / Modified** chips with counts, on every tab.
- **Rows**: typed controls (slider, int slider, toggle, enum popup, HDR color, Vector2/3/4, texture + Tiling/Offset),
  drag-to-scrub numeric labels, **↺ reset** (to the shader default, or revert a variant override), **★ pin**,
  right-click **Copy / Paste** (Inspector-compatible), the **chain lock** on vectors, mixed values in multi-edit,
  rows locked by a variant's parent greyed out.
- **Category enable gate**: a category containing a toggle named like it (or "Enable X" / "Use X") gets it as a
  master toggle in its header; switching it off greys and collapses the category.
- **Surface / Advanced Options rebuilt natively** (Surface Type, Blending, Render Face, Depth Write/Test, Alpha
  Clipping, Shadows, Queue Control, Render Queue, Sorting Priority, GPU Instancing, motion vectors, Double Sided
  GI, Global Illumination), each change re-validated by URP's own `ValidateMaterial` (keywords, passes, queue).
- **Tear-off**: right-click a tab (or the material's ⋮ ▸ Material Inspector ▸ \<Tab\>) to open it as a dockable
  window.

Favorites and collapsed groups are remembered **per shader** (pin a property once, it's pinned on every material
using that shader).

## Requirements
- Unity **6000.0+**
- `com.unity.shadergraph` (installed automatically as a dependency). The Surface / Advanced Options tabs need a
  URP Shader Graph target; with any other target they are simply hidden.

## Install
**Package Manager ▸ + ▸ Add package from git URL…** and paste:

```
https://github.com/ofavrel/vfxTools-MaterialInspector.git
```

Or add it to `Packages/manifest.json` (pin a tag with `#v0.2.0`):

```json
"com.vfxtools.materialinspector": "https://github.com/ofavrel/vfxTools-MaterialInspector.git#v0.2.0"
```

From a local clone: **Add package from disk…** → this package's `package.json`. To run its EditMode tests, add
`"com.vfxtools.materialinspector"` to the project's `testables`.

## Usage
Select a Shader Graph material. **Tools ▸ Material Inspector ▸ Enabled** switches back to Unity's inspector
everywhere; **Tools ▸ Material Inspector ▸ Diagnose Selection** logs what the inspector reads from the selected
material's shader (categories, rows, reflection bindings).

## Documentation
- 📝 **[Developer notes](Documentation~/MaterialInspector.md)** — architecture, contracts to audit on a Unity /
  Shader Graph / URP upgrade, pitfalls.

## License
MIT — see [LICENSE.md](LICENSE.md).
