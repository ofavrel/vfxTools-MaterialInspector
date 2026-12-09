// EditMode tests for MaterialPropertyModel on a throwaway material using the fixture shader
// (Fixtures/MaterialInspectorFixture.shader): list building from categories, classification against real
// shader attributes, value read/write, defaults, modified/reset, mixed values. Ignored (not failed) when
// the fixture isn't importable, like the VFX Inspector's fixture-dependent tests.

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace MaterialInspector.EditorTools.Tests
{
    public class MaterialPropertyModelTests
    {
        const string FixturePath = "Packages/com.vfxtools.materialinspector/Tests/Editor/Fixtures/MaterialInspectorFixture.shader";

        Shader _shader;
        readonly List<Material> _mats = new List<Material>();

        [SetUp]
        public void SetUp()
        {
            _shader = AssetDatabase.LoadAssetAtPath<Shader>(FixturePath);
            if (_shader == null) Assert.Ignore($"Fixture shader not found at {FixturePath}.");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var m in _mats) Object.DestroyImmediate(m);
            _mats.Clear();
        }

        Material NewMat()
        {
            var m = new Material(_shader) { hideFlags = HideFlags.HideAndDontSave };
            _mats.Add(m);
            return m;
        }

        static SgInput In(string name, string sgType = null, bool keyword = false) =>
            new SgInput { ReferenceName = name, PropertyType = sgType, IsKeyword = keyword };

        List<MatParam> Params() => MaterialPropertyModel.BuildParams(_shader, new List<SgCategory>
        {
            new SgCategory { Name = "", Inputs = { In("_Amount", "Float"), In("_Blend01", "Float"), In("_Steps", "Float"),
                                                   In("_Count", "Float"), In("_Glow", "Color"), In("_Tint", "Color"),
                                                   In("_Offset3", "Vector3"), In("_Hidden", "Float"), In("_Missing", "Float") } },
            new SgCategory { Name = "Textures", Inputs = { In("_MainTex", "Texture2D"), In("_Mask", "Texture2D"),
                                                           In("_Amount", "Float") /* duplicate: dropped */ } },
            new SgCategory { Name = "FX", Inputs = { In("_FX", keyword: true), In("_UseNoise", "Boolean"),
                                                     In("_Quality", keyword: true), In("_CullMode", "Float"),
                                                     In("_Gradient", "Gradient") } },
        });

        MatParam P(List<MatParam> ps, string key) => ps.Single(p => p.Key == key);

        [Test]
        public void BuildParams_OrderCategoriesAndKinds()
        {
            var ps = Params();
            Assert.That(ps.Select(p => p.Key), Is.EqualTo(new[]
            {
                "_Amount", "_Blend01", "_Steps", "_Count", "_Glow", "_Tint", "_Offset3",
                "_MainTex", "_MainTex_ST", "_Mask",
                "_FX", "_UseNoise", "_Quality", "_CullMode",
            }), "hidden, missing, duplicate and gradient inputs are skipped; a texture with scale/offset gets a sub-row");

            Assert.That(P(ps, "_Amount").Category, Is.EqualTo("General"));
            Assert.That(P(ps, "_Amount").Kind, Is.EqualTo(MatParamKind.Float));
            Assert.That(P(ps, "_Blend01").Kind, Is.EqualTo(MatParamKind.Range));
            Assert.That(P(ps, "_Blend01").Max, Is.EqualTo(2f));
            Assert.That(P(ps, "_Steps").Kind, Is.EqualTo(MatParamKind.IntRange));
            Assert.That(P(ps, "_Count").Kind, Is.EqualTo(MatParamKind.Int));
            Assert.That(P(ps, "_Glow").Hdr, Is.True);
            Assert.That(P(ps, "_Tint").Hdr, Is.False);
            Assert.That(P(ps, "_Offset3").Dims, Is.EqualTo(3));
            Assert.That(P(ps, "_MainTex_ST").Kind, Is.EqualTo(MatParamKind.ScaleOffset));
            Assert.That(P(ps, "_FX").Kind, Is.EqualTo(MatParamKind.Toggle));
            Assert.That(P(ps, "_UseNoise").Kind, Is.EqualTo(MatParamKind.Toggle));
            Assert.That(P(ps, "_Quality").Kind, Is.EqualTo(MatParamKind.Enum));
            Assert.That(P(ps, "_CullMode").EnumValues, Is.EqualTo(new[] { 0f, 1f, 2f }));
        }

        [Test]
        public void BuildParams_SplitsSubCategories()
        {
            var ps = MaterialPropertyModel.BuildParams(_shader, new List<SgCategory>
            {
                new SgCategory { Name = "FX", Inputs = { In("_FX", keyword: true) } },
                new SgCategory { Name = "FX/Glow", Inputs = { In("_Glow", "Color"), In("_MainTex", "Texture2D") } },
                new SgCategory { Name = "Only/Sub", Inputs = { In("_Amount", "Float") } }, // parent exists only through its sub
            });
            Assert.That(P(ps, "_FX").Category, Is.EqualTo("FX"));
            Assert.That(P(ps, "_FX").SubCategory, Is.Null);
            Assert.That(P(ps, "_Glow").Category, Is.EqualTo("FX"));
            Assert.That(P(ps, "_Glow").SubCategory, Is.EqualTo("Glow"));
            Assert.That(P(ps, "_MainTex_ST").SubCategory, Is.EqualTo("Glow"), "the Tiling/Offset sub-row follows its texture");
            Assert.That(P(ps, "_Amount").Category, Is.EqualTo("Only"));
            Assert.That(P(ps, "_Amount").SubCategory, Is.EqualTo("Sub"));
        }

        [Test]
        public void FreshMaterial_IsNotModified()
        {
            var m = NewMat();
            foreach (var p in Params())
                Assert.That(MaterialPropertyModel.IsModified(m, p), Is.False, p.Key);
        }

        [Test]
        public void Set_MarksModified_AndReset_RestoresDefault()
        {
            var m = NewMat();
            var ps = Params();
            var cases = new (string key, object value)[]
            {
                ("_Amount", 3f), ("_Steps", 7f), ("_Count", 9), ("_Glow", new Color(0, 1, 0, 1)),
                ("_Offset3", new Vector4(5, 6, 7, 0)), ("_MainTex", Texture2D.whiteTexture),
                ("_MainTex_ST", new Vector4(2, 2, 0.5f, 0)), ("_FX", 1f), ("_Quality", 2f),
            };
            foreach (var (key, value) in cases)
            {
                var p = P(ps, key);
                MaterialPropertyModel.SetValue(m, p, value);
                Assert.That(MaterialPropertyModel.ValuesEqual(MaterialPropertyModel.GetValue(m, p), value), key + " round-trips");
                Assert.That(MaterialPropertyModel.IsModified(m, p), Is.True, key + " modified");
                MaterialPropertyModel.Reset(m, p);
                Assert.That(MaterialPropertyModel.IsModified(m, p), Is.False, key + " reset");
            }
        }

        [Test]
        public void Defaults_ComeFromTheShader()
        {
            var ps = Params();
            Assert.That(MaterialPropertyModel.GetDefault(_shader, P(ps, "_Amount")), Is.EqualTo(0.5f));
            Assert.That(MaterialPropertyModel.GetDefault(_shader, P(ps, "_Count")), Is.EqualTo(3));
            Assert.That(MaterialPropertyModel.GetDefault(_shader, P(ps, "_Glow")), Is.EqualTo(new Color(2, 1, 0.5f, 1)));
            Assert.That(MaterialPropertyModel.GetDefault(_shader, P(ps, "_MainTex_ST")), Is.EqualTo(new Vector4(1, 1, 0, 0)));
            Assert.That(MaterialPropertyModel.GetDefault(_shader, P(ps, "_MainTex")), Is.Null);
        }

        [Test]
        public void ToggleKeyword_IsSetByPropertyDrawers()
        {
            var m = NewMat();
            var fx = P(Params(), "_FX");
            MaterialPropertyModel.SetValue(m, fx, 1f);
            MaterialEditor.ApplyMaterialPropertyDrawers(m); // what MaterialInspector.Apply does after a write
            Assert.That(m.IsKeywordEnabled("_FX_ON"), Is.True);
            MaterialPropertyModel.SetValue(m, fx, 0f);
            MaterialEditor.ApplyMaterialPropertyDrawers(m);
            Assert.That(m.IsKeywordEnabled("_FX_ON"), Is.False);
        }

        [Test]
        public void Mixed_WhenMaterialsDisagree()
        {
            var a = NewMat();
            var b = NewMat();
            var amount = P(Params(), "_Amount");
            var mats = new[] { a, b };
            Assert.That(MaterialPropertyModel.IsMixed(mats, amount), Is.False);
            MaterialPropertyModel.SetValue(b, amount, 2f);
            Assert.That(MaterialPropertyModel.IsMixed(mats, amount), Is.True);
            Assert.That(MaterialPropertyModel.IsModifiedAny(mats, amount), Is.True);
        }

        [Test]
        public void Variant_ModifiedMeansOverridden_AndResetReverts()
        {
            var parent = NewMat();
            var child = NewMat();
            try { child.parent = parent; }
            catch (System.Exception e) { Assert.Ignore("In-memory material variants unsupported here: " + e.Message); }
            if (!child.isVariant) Assert.Ignore("In-memory material variants unsupported here.");

            var amount = P(Params(), "_Amount");
            MaterialPropertyModel.SetValue(parent, amount, 4f); // inherited, not an override
            Assert.That(MaterialPropertyModel.IsModified(child, amount), Is.False);
            MaterialPropertyModel.SetValue(child, amount, 1f);
            Assert.That(MaterialPropertyModel.IsModified(child, amount), Is.True);
            MaterialPropertyModel.Reset(child, amount);
            Assert.That(MaterialPropertyModel.IsModified(child, amount), Is.False);
            Assert.That(child.GetFloat("_Amount"), Is.EqualTo(4f));
        }
    }
}
