// Material Inspector — pure classification/layout logic for the property list.
//
// Stateless decisions extracted from the Surface Inputs tab so they're unit-testable without a window,
// a material or a shader (mirrors VfxPropertyLayout): which control a property gets (from its shader
// property type, its attribute strings and the Shader Graph property type), [Enum]/[KeywordEnum]
// parsing, the category enable gate, and the per-category accent-dot colors.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace MaterialInspector.EditorTools
{
    internal static class MaterialPropertyLayout
    {
        // The display name of Shader Graph's unnamed (default) blackboard category.
        public const string DefaultCategory = "General";

        public static string CategoryName(string sgCategory) =>
            string.IsNullOrEmpty(sgCategory) ? DefaultCategory : sgCategory;

        // One level of subcategory, declared by the blackboard category's name: "Toto/mask" → ("Toto", "mask").
        // Split on the FIRST '/' only ("A/B/C" → ("A", "B/C")); both sides are trimmed and must be non-empty,
        // otherwise the name is a plain category ("Toto/" → "Toto", "/x" stays "/x"). The unnamed category
        // maps to DefaultCategory with no subcategory. `sub` is null when there is none.
        public static (string category, string sub) SplitCategory(string sgCategory)
        {
            if (string.IsNullOrWhiteSpace(sgCategory)) return (DefaultCategory, null);
            int slash = sgCategory.IndexOf('/');
            if (slash >= 0)
            {
                string cat = sgCategory.Substring(0, slash).Trim();
                string sub = sgCategory.Substring(slash + 1).Trim();
                if (cat.Length > 0 && sub.Length > 0) return (cat, sub);
                if (cat.Length > 0) return (cat, null); // "Toto/" → "Toto"
            }
            return (sgCategory.Trim(), null);
        }

        // The control spec of a shader property. `attributes` are the strings returned by
        // Shader.GetPropertyAttributes ("Toggle(_KW_ON)", "Enum(A, 0, B, 1)", "IntRange" …);
        // `sgType` is the Shader Graph PropertyType name ("Vector2", "Boolean" …), null if unknown.
        public struct Spec
        {
            public MatParamKind Kind;
            public int Dims;
            public List<string> EnumNames;
            public List<float> EnumValues;
        }

        public static Spec Classify(ShaderPropertyType type, IReadOnlyList<string> attributes, string sgType)
        {
            var spec = new Spec { Dims = 4 };
            attributes ??= Array.Empty<string>();

            // [Enum]/[KeywordEnum] win over the raw type (they're floats underneath)
            foreach (var a in attributes)
            {
                if (TryParseEnumAttribute(a, out var names, out var values))
                {
                    spec.Kind = MatParamKind.Enum;
                    spec.EnumNames = names;
                    spec.EnumValues = values;
                    return spec;
                }
            }

            switch (type)
            {
                case ShaderPropertyType.Color:
                    spec.Kind = MatParamKind.Color;
                    return spec;
                case ShaderPropertyType.Vector:
                    spec.Kind = MatParamKind.Vector;
                    spec.Dims = sgType == "Vector2" ? 2 : sgType == "Vector3" ? 3 : 4;
                    return spec;
                case ShaderPropertyType.Texture:
                    spec.Kind = MatParamKind.Texture;
                    return spec;
                case ShaderPropertyType.Int:
                    spec.Kind = IsToggle(attributes) || sgType == "Boolean" ? MatParamKind.Toggle : MatParamKind.Int;
                    return spec;
                case ShaderPropertyType.Range:
                    spec.Kind = HasAttribute(attributes, "IntRange") ? MatParamKind.IntRange
                              : IsToggle(attributes) ? MatParamKind.Toggle
                              : MatParamKind.Range;
                    return spec;
                default: // Float
                    spec.Kind = IsToggle(attributes) || sgType == "Boolean" ? MatParamKind.Toggle : MatParamKind.Float;
                    return spec;
            }
        }

        // The drawer name of an attribute string: "Toggle(_KW_ON)" → "Toggle".
        public static string AttributeName(string attribute)
        {
            if (string.IsNullOrEmpty(attribute)) return "";
            int p = attribute.IndexOf('(');
            return (p < 0 ? attribute : attribute.Substring(0, p)).Trim();
        }

        // The comma-separated arguments of an attribute string: "Enum(A, 0, B, 1)" → [A, 0, B, 1].
        public static List<string> AttributeArgs(string attribute)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(attribute)) return list;
            int open = attribute.IndexOf('('), close = attribute.LastIndexOf(')');
            if (open < 0 || close <= open) return list;
            foreach (var s in attribute.Substring(open + 1, close - open - 1).Split(','))
            {
                var t = s.Trim();
                if (t.Length > 0) list.Add(t);
            }
            return list;
        }

        private static readonly string[] s_ToggleDrawers = { "Toggle", "ToggleUI", "ToggleOff", "MaterialToggle", "MaterialToggleUI" };

        public static bool IsToggle(IReadOnlyList<string> attributes) =>
            attributes.Any(a => s_ToggleDrawers.Contains(AttributeName(a)));

        public static bool HasAttribute(IReadOnlyList<string> attributes, string name) =>
            attributes.Any(a => AttributeName(a) == name);

        // [KeywordEnum(A, B, C)] → A/B/C = 0/1/2. [Enum(A, 0, B, 4)] → name/value pairs.
        // [Enum(Some.EnumType)] → the C# enum's names/values (resolved like Unity's MaterialEnumDrawer:
        // the name as given, then under UnityEngine / UnityEngine.Rendering).
        public static bool TryParseEnumAttribute(string attribute, out List<string> names, out List<float> values)
        {
            names = null; values = null;
            string drawer = AttributeName(attribute);
            if (drawer != "Enum" && drawer != "KeywordEnum") return false;
            var args = AttributeArgs(attribute);
            if (args.Count == 0) return false;

            if (drawer == "KeywordEnum")
            {
                names = args;
                values = Enumerable.Range(0, args.Count).Select(i => (float)i).ToList();
                return true;
            }

            if (args.Count >= 2 && args.Count % 2 == 0 && Enumerable.Range(0, args.Count / 2)
                    .All(i => float.TryParse(args[i * 2 + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
            {
                names = new List<string>();
                values = new List<float>();
                for (int i = 0; i < args.Count; i += 2)
                {
                    names.Add(args[i]);
                    values.Add(float.Parse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture));
                }
                return true;
            }

            if (args.Count == 1)
            {
                var t = ResolveEnumType(args[0]);
                if (t == null) return false;
                names = Enum.GetNames(t).ToList();
                values = Enum.GetValues(t).Cast<object>().Select(v => (float)Convert.ToDouble(v)).ToList();
                return true;
            }
            return false;
        }

        private static Type ResolveEnumType(string name)
        {
            var enums = UnityEditor.TypeCache.GetTypesDerivedFrom<Enum>();
            foreach (var candidate in new[] { name, "UnityEngine." + name, "UnityEngine.Rendering." + name })
                foreach (var t in enums)
                    if (t.FullName == candidate) return t;
            return null;
        }

        // A category's enable gate: a top-level Toggle whose label is the category's name, or
        // "Enable <Category>" / "Use <Category>" (case/space/underscore-insensitive). Exact name wins.
        public static MatParam FindCategoryGate(string category, IReadOnlyList<MatParam> props)
        {
            if (category == DefaultCategory || props == null || props.Count == 0) return null;
            int minDepth = props.Min(p => p.Depth);
            string cat = NormGate(category);
            MatParam fallback = null;
            foreach (var p in props)
            {
                if (p.Kind != MatParamKind.Toggle || p.Depth != minDepth) continue;
                string n = NormGate(p.Label);
                if (n == cat) return p;
                if (fallback == null && (n == "enable" + cat || n == "use" + cat)) fallback = p;
            }
            return fallback;
        }

        public static string NormGate(string s) =>
            string.IsNullOrEmpty(s) ? "" : s.Replace(" ", "").Replace("_", "").ToLowerInvariant();

        // ---- category accent dots (same palette as the VFX Inspector) ----

        private static readonly (string key, Color color)[] s_CatPalette =
        {
            ("spawn",   Hex("#c98a3a")),
            ("color",   Hex("#c95a4a")),
            ("light",   Hex("#c95a4a")),
            ("motion",  Hex("#4a8ac9")),
            ("shape",   Hex("#4a8ac9")),
            ("size",    Hex("#7a9a4a")),
            ("life",    Hex("#7a9a4a")),
            ("texture", Hex("#8a6ac9")),
            ("render",  Hex("#8a6ac9")),
        };

        private static readonly Color[] s_Fallback =
        {
            Hex("#c98a3a"), Hex("#c95a4a"), Hex("#4a8ac9"), Hex("#7a9a4a"),
            Hex("#8a6ac9"), Hex("#4aa39a"), Hex("#c08ac9"), Hex("#9a9a4a"),
        };

        public static Color DefaultDotColor => s_Fallback[0];

        // Each distinct category (first-appearance order) gets a keyword color, else the next distinct
        // fallback color. Empty names are skipped (callers map them to DefaultCategory first).
        public static Dictionary<string, Color> AssignCategoryColors(IEnumerable<string> orderedCategories)
        {
            var map = new Dictionary<string, Color>();
            int fallback = 0;
            foreach (var cat in orderedCategories)
            {
                if (string.IsNullOrEmpty(cat) || map.ContainsKey(cat)) continue;
                string lc = cat.ToLowerInvariant();
                Color color = default;
                bool keyed = false;
                foreach (var (key, c) in s_CatPalette)
                    if (lc.Contains(key)) { color = c; keyed = true; break; }
                if (!keyed) color = s_Fallback[fallback++ % s_Fallback.Length];
                map[cat] = color;
            }
            return map;
        }

        public static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out var c);
            return c;
        }
    }
}
