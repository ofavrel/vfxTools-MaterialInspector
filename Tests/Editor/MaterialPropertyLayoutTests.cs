// EditMode tests for MaterialPropertyLayout — the pure classification logic (no material, no window).

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.Rendering;

namespace MaterialInspector.EditorTools.Tests
{
    public class MaterialPropertyLayoutTests
    {
        static MatParamKind Kind(ShaderPropertyType t, string sgType = null, params string[] attrs) =>
            MaterialPropertyLayout.Classify(t, attrs, sgType).Kind;

        [Test]
        public void Classify_RawTypes()
        {
            Assert.That(Kind(ShaderPropertyType.Float), Is.EqualTo(MatParamKind.Float));
            Assert.That(Kind(ShaderPropertyType.Range), Is.EqualTo(MatParamKind.Range));
            Assert.That(Kind(ShaderPropertyType.Int), Is.EqualTo(MatParamKind.Int));
            Assert.That(Kind(ShaderPropertyType.Color), Is.EqualTo(MatParamKind.Color));
            Assert.That(Kind(ShaderPropertyType.Texture), Is.EqualTo(MatParamKind.Texture));
            Assert.That(Kind(ShaderPropertyType.Vector), Is.EqualTo(MatParamKind.Vector));
        }

        [Test]
        public void Classify_Attributes()
        {
            Assert.That(Kind(ShaderPropertyType.Range, null, "IntRange"), Is.EqualTo(MatParamKind.IntRange));
            Assert.That(Kind(ShaderPropertyType.Float, null, "Toggle(_FX_ON)"), Is.EqualTo(MatParamKind.Toggle));
            Assert.That(Kind(ShaderPropertyType.Float, null, "ToggleUI"), Is.EqualTo(MatParamKind.Toggle));
            Assert.That(Kind(ShaderPropertyType.Float, null, "MaterialToggle"), Is.EqualTo(MatParamKind.Toggle));
            Assert.That(Kind(ShaderPropertyType.Float, null, "KeywordEnum(A, B)"), Is.EqualTo(MatParamKind.Enum));
            // a Shader Graph Boolean is a Float with [ToggleUI]; the SG type alone also makes it a toggle
            Assert.That(Kind(ShaderPropertyType.Float, "Boolean"), Is.EqualTo(MatParamKind.Toggle));
            // unrelated attributes don't change the kind
            Assert.That(Kind(ShaderPropertyType.Float, null, "Header(Foo)", "Space"), Is.EqualTo(MatParamKind.Float));
        }

        [Test]
        public void Classify_VectorDims_FromShaderGraphType()
        {
            Assert.That(MaterialPropertyLayout.Classify(ShaderPropertyType.Vector, null, "Vector2").Dims, Is.EqualTo(2));
            Assert.That(MaterialPropertyLayout.Classify(ShaderPropertyType.Vector, null, "Vector3").Dims, Is.EqualTo(3));
            Assert.That(MaterialPropertyLayout.Classify(ShaderPropertyType.Vector, null, "Vector4").Dims, Is.EqualTo(4));
            Assert.That(MaterialPropertyLayout.Classify(ShaderPropertyType.Vector, null, null).Dims, Is.EqualTo(4));
        }

        [Test]
        public void EnumAttribute_KeywordEnum_IndexesNames()
        {
            Assert.That(MaterialPropertyLayout.TryParseEnumAttribute("KeywordEnum(Low, Mid, High)", out var n, out var v));
            Assert.That(n, Is.EqualTo(new[] { "Low", "Mid", "High" }));
            Assert.That(v, Is.EqualTo(new[] { 0f, 1f, 2f }));
        }

        [Test]
        public void EnumAttribute_NameValuePairs()
        {
            Assert.That(MaterialPropertyLayout.TryParseEnumAttribute("Enum(Off, 0, Front, 1, Back, 2.5)", out var n, out var v));
            Assert.That(n, Is.EqualTo(new[] { "Off", "Front", "Back" }));
            Assert.That(v, Is.EqualTo(new[] { 0f, 1f, 2.5f }));
        }

        [Test]
        public void EnumAttribute_CSharpEnumType()
        {
            Assert.That(MaterialPropertyLayout.TryParseEnumAttribute("Enum(CullMode)", out var n, out var v)); // UnityEngine.Rendering.CullMode
            Assert.That(n, Does.Contain("Back"));
            Assert.That(v[n.IndexOf("Back")], Is.EqualTo((float)CullMode.Back));
        }

        [Test]
        public void EnumAttribute_RejectsOthers()
        {
            Assert.That(MaterialPropertyLayout.TryParseEnumAttribute("Toggle(_X)", out _, out _), Is.False);
            Assert.That(MaterialPropertyLayout.TryParseEnumAttribute("Enum(NoSuchEnumType)", out _, out _), Is.False);
            Assert.That(MaterialPropertyLayout.TryParseEnumAttribute("Enum()", out _, out _), Is.False);
        }

        static MatParam Toggle(string label, int depth = 0) => new MatParam { Name = "_" + label, Label = label, Kind = MatParamKind.Toggle, Depth = depth };

        [Test]
        public void Gate_ExactNameWins_OverEnablePrefix()
        {
            var exact = Toggle("Glitch");
            var props = new List<MatParam> { Toggle("Enable Glitch"), exact, new MatParam { Label = "Amount", Kind = MatParamKind.Float } };
            Assert.That(MaterialPropertyLayout.FindCategoryGate("Glitch", props), Is.SameAs(exact));
        }

        [Test]
        public void Gate_EnableOrUsePrefix_IsFallback()
        {
            var use = Toggle("Use_Noise");
            Assert.That(MaterialPropertyLayout.FindCategoryGate("Noise", new List<MatParam> { use }), Is.SameAs(use));
        }

        [Test]
        public void Gate_None_ForDefaultCategory_OrNonToggle()
        {
            Assert.That(MaterialPropertyLayout.FindCategoryGate(MaterialPropertyLayout.DefaultCategory,
                new List<MatParam> { Toggle("General") }), Is.Null);
            Assert.That(MaterialPropertyLayout.FindCategoryGate("Mask",
                new List<MatParam> { new MatParam { Label = "Mask", Kind = MatParamKind.Float } }), Is.Null);
        }

        [Test]
        public void CategoryColors_DistinctInOrder_AndKeyworded()
        {
            var map = MaterialPropertyLayout.AssignCategoryColors(new[] { "General", "SFX", "Mask", "Noise", "Color Grading" });
            Assert.That(map.Count, Is.EqualTo(5));
            Assert.That(map.Values.Take(4).Distinct().Count(), Is.EqualTo(4));
            Assert.That(map["Color Grading"], Is.EqualTo(MaterialPropertyLayout.Hex("#c95a4a"))); // "color" keyword
        }

        [Test]
        public void SplitCategory_OneLevelOnFirstSlash()
        {
            Assert.That(MaterialPropertyLayout.SplitCategory("Toto/mask"), Is.EqualTo(("Toto", "mask")));
            Assert.That(MaterialPropertyLayout.SplitCategory(" Edge Mask / Core "), Is.EqualTo(("Edge Mask", "Core")));
            Assert.That(MaterialPropertyLayout.SplitCategory("A/B/C"), Is.EqualTo(("A", "B/C")), "one level: the rest is the sub name");
        }

        [Test]
        public void SplitCategory_NoSplitCases()
        {
            Assert.That(MaterialPropertyLayout.SplitCategory("SFX"), Is.EqualTo(("SFX", (string)null)));
            Assert.That(MaterialPropertyLayout.SplitCategory("Toto/"), Is.EqualTo(("Toto", (string)null)));
            Assert.That(MaterialPropertyLayout.SplitCategory("/x"), Is.EqualTo(("/x", (string)null)));
            Assert.That(MaterialPropertyLayout.SplitCategory(""), Is.EqualTo(("General", (string)null)));
            Assert.That(MaterialPropertyLayout.SplitCategory(null), Is.EqualTo(("General", (string)null)));
        }

        [Test]
        public void CategoryName_MapsUnnamedToGeneral()
        {
            Assert.That(MaterialPropertyLayout.CategoryName(""), Is.EqualTo("General"));
            Assert.That(MaterialPropertyLayout.CategoryName(null), Is.EqualTo("General"));
            Assert.That(MaterialPropertyLayout.CategoryName("SFX"), Is.EqualTo("SFX"));
        }
    }
}
