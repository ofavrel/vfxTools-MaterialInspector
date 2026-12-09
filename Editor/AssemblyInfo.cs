// Exposes the tool's `internal` types (MaterialPropertyLayout, MaterialPropertyModel, ShaderGraphMetadataReader,
// MaterialInspectorState, …) to the EditMode test assembly only. No effect on production behavior.

using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("VfxTools.MaterialInspector.Editor.Tests")]
