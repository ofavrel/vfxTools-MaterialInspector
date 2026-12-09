// EditMode tests for MaterialInspectorState — per-shader set persistence and the rail-section packing.
// Per-shader keys use a throwaway GUID and are deleted in TearDown; SessionState pass-throughs are not
// tested (they'd clobber the live inspector's session state for no real coverage).

using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;

namespace MaterialInspector.EditorTools.Tests
{
    public class MaterialInspectorStateTests
    {
        string _guid;

        [SetUp]
        public void SetUp() => _guid = System.Guid.NewGuid().ToString("N");

        [TearDown]
        public void TearDown()
        {
            EditorPrefs.DeleteKey($"matinsp.{_guid}.favorites");
            EditorPrefs.DeleteKey($"matinsp.{_guid}.collapsed");
            EditorPrefs.DeleteKey($"matinsp.{_guid}.constrained");
        }

        [Test]
        public void Favorites_RoundTrip_PerShader()
        {
            var saved = new HashSet<string> { "prop:_NoiseFreq", "prop:_MainTex_ST", "opt:instancing" };
            new MaterialInspectorState(_guid).SaveFavorites(saved);
            // a second state object on the same shader (= another material using it) sees them
            Assert.That(new MaterialInspectorState(_guid).LoadFavorites(), Is.EquivalentTo(saved));
            // another shader doesn't
            Assert.That(new MaterialInspectorState(System.Guid.NewGuid().ToString("N")).LoadFavorites(), Is.Empty);
        }

        [Test]
        public void Collapsed_RoundTrip_KeysWithColons()
        {
            var saved = new HashSet<string> { "cat:SFX", "struct:_VT", "all:Surface Inputs", "opt:gi", "Favorites" };
            new MaterialInspectorState(_guid).SaveCollapsed(saved);
            Assert.That(new MaterialInspectorState(_guid).LoadCollapsed(), Is.EquivalentTo(saved));
        }

        [Test]
        public void Constrained_EmptySet_RoundTripsToEmpty()
        {
            new MaterialInspectorState(_guid).SaveConstrained(new HashSet<string>());
            Assert.That(new MaterialInspectorState(_guid).LoadConstrained(), Is.Empty);
        }

        [Test]
        public void Sections_PackUnpack_RoundTrip()
        {
            var map = new Dictionary<string, string>
            {
                ["inputs"] = "Noise", ["surface"] = "depth", ["advanced"] = "all",
                ["inputs/Noise"] = "Detail", // subcategory rail, remembered per category
            };
            var back = MaterialInspectorState.UnpackSections(MaterialInspectorState.PackSections(map));
            Assert.That(back, Is.EquivalentTo(map));
        }

        [Test]
        public void Sections_Unpack_IgnoresGarbage()
        {
            var map = MaterialInspectorState.UnpackSections("inputs=SFX;;=x;broken;surface=");
            Assert.That(map["inputs"], Is.EqualTo("SFX"));
            Assert.That(map["surface"], Is.EqualTo(""));
            Assert.That(map.Count, Is.EqualTo(2));
        }
    }
}
