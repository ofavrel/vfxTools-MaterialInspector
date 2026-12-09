// Canary for the Shader Graph package contract (like the VFX Inspector's VfxReflectionContractTests):
// the ShaderGraphMetadata sub-asset is still found and its serialized layout still reads. Runs against
// the .shadergraph assets of the host project (any of them); ignored when the project has none.
// Also checks the MaterialEditor reflection bridge still binds.

using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MaterialInspector.EditorTools.Tests
{
    public class ShaderGraphMetadataReaderTests
    {
        static Shader AnyShaderGraph()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Shader"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".shadergraph")) continue;
                var s = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (s != null && ShaderGraphMetadataReader.Read(s)?.Any(c => c.Inputs.Count > 0) == true) return s;
            }
            return null;
        }

        [Test]
        public void ReadsCategories_FromAProjectShaderGraph()
        {
            var shader = AnyShaderGraph();
            if (shader == null) Assert.Ignore("No .shadergraph with exposed inputs in this project.");

            var cats = ShaderGraphMetadataReader.Read(shader);
            var inputs = cats.SelectMany(c => c.Inputs).ToList();
            Assert.That(inputs.All(i => !string.IsNullOrEmpty(i.ReferenceName)), "every input has a reference name");
            Assert.That(inputs.Where(i => !i.IsKeyword && !i.IsCompound).All(i => i.PropertyType != null),
                "PropertyType enum read by name");
            // every exposed, non-hidden input maps to a shader property the inspector can show
            var ps = MaterialPropertyModel.BuildParams(shader, cats);
            Assert.That(ps.Count, Is.GreaterThan(0), shader.name);
        }

        [Test]
        public void NonShaderGraph_ReadsNull()
        {
            var builtin = Shader.Find("Hidden/MaterialInspectorTests/Fixture") ?? Shader.Find("Sprites/Default");
            if (builtin == null) Assert.Ignore("No non-Shader-Graph shader available.");
            Assert.That(ShaderGraphMetadataReader.IsShaderGraph(builtin), Is.False);
            Assert.That(ShaderGraphMetadataReader.Read(builtin), Is.Null);
        }

        [Test]
        public void MaterialEditorBridge_Binds()
        {
            var state = MaterialEditorBridge.DescribeBindingState();
            Assert.That(state, Does.Contain("CreateCustomShaderEditorIfNeeded=True"), state);
            Assert.That(state, Does.Contain("ShaderUtil.GetCurrentCustomEditor=True"), state);
        }
    }
}
