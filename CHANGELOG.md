# Changelog

All notable changes to this package are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.2.0] - 2026-11-26
### Added
- **Subcategories**, one level, declared by the blackboard category's name `Category/Sub` (split on the first
  `/`). Surface Inputs shows a second rail (`All | Sub …`) under the category rail when the selected category
  has subcategories (selection remembered per category); on `All`, each subcategory is a collapsible group
  nested in its category, after the category's own properties, with its own optional enable gate. A category
  that only exists through `Category/Sub` still gets its rail entry.

## [0.1.0] - 2026-11-25
### Added
- Custom inspector for **Shader Graph materials** (`MaterialEditor` subclass, wins over Unity's own) with the
  VFX Inspector's design: All / Surface Options / Surface Inputs / Advanced Options tabs, blackboard-category
  rail, search, All / ★ / Modified chips, per-row reset / favorite / copy-paste, constrain lock, category enable
  gate, footer with "Reset tab".
- Surface / Advanced Options rebuilt as native rows, validated through URP's `ShaderGUI.ValidateMaterial`.
- Material variants: Modified = overridden, ↺ = revert override, rows locked by an ancestor disabled.
- Per-tab dockable popups, **Tools ▸ Material Inspector ▸ Enabled / Diagnose Selection**.
- EditMode tests (layout, state, property model on a fixture shader, Shader Graph metadata + reflection canary).
