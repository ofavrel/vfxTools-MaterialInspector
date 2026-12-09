// Material Inspector — the property list + value read/write/default/modified/reset across materials.
//
// The material-side twin of VfxPropertySheet. Values are read and written per material through the
// Material API (GetFloat/SetFloat …), one write per edited target, like the VFX Inspector's per-instance
// SetValueAll: multi-edit stays index-safe and needs no shared SerializedObject. The caller wraps writes
// with Undo + MaterialEditor.ApplyMaterialPropertyDrawers (keywords of [Toggle(KW)] / [KeywordEnum]) +
// the ShaderGUI's ValidateMaterial (see MaterialInspector.Apply).
//
// "Modified" (marker, filter chip, reset):
//   - ordinary material: the value differs from the shader's default;
//   - material variant: the property is overridden from the parent (Material.IsPropertyOverriden);
//     reset reverts the override. The Tiling/Offset sub-row compares to the parent's value.

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace MaterialInspector.EditorTools
{
    internal static class MaterialPropertyModel
    {
        // Shader Graph types the material inspector never exposes (URP doesn't either).
        private static readonly HashSet<string> s_HiddenSgTypes = new HashSet<string>
        {
            "Gradient", "Matrix2", "Matrix3", "Matrix4", "SamplerState", "PropertyConnectionState", "External",
        };

        // ------------------------------------------------------------------ list

        // The flattened row list in blackboard order: every exposed input of every category (Category +
        // SubCategory split from the blackboard name), compound
        // inputs as a Compound card followed by their sub-properties (Depth 1), and a Tiling/Offset sub-row
        // after each texture that has a scale/offset. Hidden ([HideInInspector], [PerRendererData]) and
        // unexposable inputs are skipped, as are duplicates (an input listed in two categories).
        public static List<MatParam> BuildParams(Shader shader, List<SgCategory> categories)
        {
            var list = new List<MatParam>();
            if (shader == null || categories == null) return list;
            var seen = new HashSet<string>();

            foreach (var cat in categories)
            {
                // "Toto/mask" → category "Toto", subcategory "mask" (one level; see SplitCategory)
                var (catName, subName) = MaterialPropertyLayout.SplitCategory(cat.Name);
                int first = list.Count;
                foreach (var input in cat.Inputs)
                {
                    if (input.IsCompound)
                    {
                        var children = new List<MatParam>();
                        foreach (var (refName, sgType) in input.SubProperties)
                            AddLeaf(children, shader, refName, sgType, catName, 1, "", false, seen);
                        if (children.Count == 0) continue;
                        list.Add(new MatParam
                        {
                            Name = input.ReferenceName, Label = input.ReferenceName, Category = catName,
                            Kind = MatParamKind.Compound, Tooltip = input.Tooltip,
                        });
                        list.AddRange(children);
                        continue;
                    }
                    if (!input.IsKeyword && input.PropertyType != null && s_HiddenSgTypes.Contains(input.PropertyType))
                        continue;
                    AddLeaf(list, shader, input.ReferenceName, input.IsKeyword ? null : input.PropertyType,
                            catName, 0, input.Tooltip, input.IsKeyword, seen);
                }
                // every row added for this blackboard category (compound children and Tiling/Offset sub-rows
                // included) belongs to its subcategory
                for (int i = first; i < list.Count; i++) list[i].SubCategory = subName;
            }
            return list;
        }

        private static void AddLeaf(List<MatParam> list, Shader shader, string refName, string sgType,
                                    string category, int depth, string tooltip, bool isKeyword, HashSet<string> seen)
        {
            if (string.IsNullOrEmpty(refName) || !seen.Add(refName)) return;
            int idx = shader.FindPropertyIndex(refName);
            if (idx < 0) return;
            var flags = shader.GetPropertyFlags(idx);
            if ((flags & (ShaderPropertyFlags.HideInInspector | ShaderPropertyFlags.PerRendererData)) != 0) return;

            var type = shader.GetPropertyType(idx);
            var spec = MaterialPropertyLayout.Classify(type, shader.GetPropertyAttributes(idx), sgType);
            var p = new MatParam
            {
                Name = refName,
                Label = shader.GetPropertyDescription(idx),
                Tooltip = string.IsNullOrEmpty(tooltip) ? refName : $"{refName}\n{tooltip}",
                Category = category,
                Kind = spec.Kind,
                Depth = depth,
                ShaderIndex = idx,
                Dims = spec.Dims,
                EnumNames = spec.EnumNames,
                EnumValues = spec.EnumValues,
                Hdr = (flags & ShaderPropertyFlags.HDR) != 0,
                IsKeyword = isKeyword,
            };
            if (string.IsNullOrEmpty(p.Label)) p.Label = refName;
            if (type == ShaderPropertyType.Range)
            {
                var r = shader.GetPropertyRangeLimits(idx);
                p.Min = r.x; p.Max = r.y;
            }
            if (type == ShaderPropertyType.Texture)
                p.TexDim = shader.GetPropertyTextureDimension(idx);
            list.Add(p);

            if (type == ShaderPropertyType.Texture && (flags & ShaderPropertyFlags.NoScaleOffset) == 0)
                list.Add(new MatParam
                {
                    Name = refName, Label = "Tiling / Offset", Tooltip = $"{refName}_ST (tiling xy, offset zw)",
                    Category = category, Kind = MatParamKind.ScaleOffset, Depth = depth, ShaderIndex = idx,
                });
        }

        // ------------------------------------------------------------------ values

        // Boxed value of a row on one material: float (Float/Range/IntRange/Toggle/Enum), int (Int),
        // Color, Vector4 (Vector, ScaleOffset), Texture. Null for a Compound card or a missing property.
        public static object GetValue(Material m, MatParam p)
        {
            if (m == null || p.IsStruct || !m.HasProperty(p.Name)) return null;
            switch (p.Kind)
            {
                case MatParamKind.Int:
                    return m.GetInteger(p.Name);
                case MatParamKind.Toggle:
                case MatParamKind.Enum:
                    return IsIntProperty(m.shader, p) ? m.GetInteger(p.Name) : m.GetFloat(p.Name);
                case MatParamKind.Color: return m.GetColor(p.Name);
                case MatParamKind.Vector: return m.GetVector(p.Name);
                case MatParamKind.Texture: return m.GetTexture(p.Name);
                case MatParamKind.ScaleOffset:
                {
                    var s = m.GetTextureScale(p.Name);
                    var o = m.GetTextureOffset(p.Name);
                    return new Vector4(s.x, s.y, o.x, o.y);
                }
                default: return m.GetFloat(p.Name);
            }
        }

        public static void SetValue(Material m, MatParam p, object v)
        {
            if (m == null || p.IsStruct || !m.HasProperty(p.Name)) return;
            switch (p.Kind)
            {
                case MatParamKind.Int:
                    m.SetInteger(p.Name, ToInt(v));
                    break;
                case MatParamKind.Toggle:
                case MatParamKind.Enum:
                    if (IsIntProperty(m.shader, p)) m.SetInteger(p.Name, ToInt(v));
                    else m.SetFloat(p.Name, ToFloat(v));
                    break;
                case MatParamKind.Color:
                    m.SetColor(p.Name, v is Color c ? c : v is Vector4 c4 ? (Color)c4 : Color.white);
                    break;
                case MatParamKind.Vector:
                    m.SetVector(p.Name, ToVector4(v));
                    break;
                case MatParamKind.Texture:
                    m.SetTexture(p.Name, v as Texture);
                    break;
                case MatParamKind.ScaleOffset:
                {
                    var st = ToVector4(v);
                    m.SetTextureScale(p.Name, new Vector2(st.x, st.y));
                    m.SetTextureOffset(p.Name, new Vector2(st.z, st.w));
                    break;
                }
                default:
                    m.SetFloat(p.Name, ToFloat(v));
                    break;
            }
        }

        // The shader's default value for a row (what a fresh material gets).
        public static object GetDefault(Shader s, MatParam p)
        {
            if (s == null || p.IsStruct) return null;
            int idx = s.FindPropertyIndex(p.Name);
            if (idx < 0) return null;
            switch (p.Kind)
            {
                case MatParamKind.ScaleOffset: return new Vector4(1, 1, 0, 0);
                case MatParamKind.Texture: return null; // the default texture name resolves at runtime; the slot is empty
                case MatParamKind.Color: return (Color)s.GetPropertyDefaultVectorValue(idx);
                case MatParamKind.Vector: return s.GetPropertyDefaultVectorValue(idx);
            }
            if (s.GetPropertyType(idx) == ShaderPropertyType.Int)
                return s.GetPropertyDefaultIntValue(idx);
            return s.GetPropertyDefaultFloatValue(idx);
        }

        public static bool IsModified(Material m, MatParam p)
        {
            if (m == null || p.IsStruct || !m.HasProperty(p.Name)) return false;
            if (m.isVariant)
            {
                if (p.Kind == MatParamKind.ScaleOffset)
                    return m.parent != null && !ValuesEqual(GetValue(m, p), GetValue(m.parent, p));
                return m.IsPropertyOverriden(p.Name);
            }
            return !ValuesEqual(GetValue(m, p), GetDefault(m.shader, p));
        }

        public static bool IsModifiedAny(IReadOnlyList<Material> mats, MatParam p) => mats.Any(m => IsModified(m, p));

        public static void Reset(Material m, MatParam p)
        {
            if (m == null || p.IsStruct || !m.HasProperty(p.Name)) return;
            if (m.isVariant)
            {
                if (p.Kind == MatParamKind.ScaleOffset)
                {
                    if (m.parent != null) SetValue(m, p, GetValue(m.parent, p));
                }
                else if (m.IsPropertyOverriden(p.Name)) m.RevertPropertyOverride(p.Name);
                return;
            }
            SetValue(m, p, GetDefault(m.shader, p));
        }

        // Do the edited materials disagree on this row's value?
        public static bool IsMixed(IReadOnlyList<Material> mats, MatParam p)
        {
            if (mats == null || mats.Count < 2) return false;
            var first = GetValue(mats[0], p);
            for (int i = 1; i < mats.Count; i++)
                if (!ValuesEqual(first, GetValue(mats[i], p))) return true;
            return false;
        }

        // A variant can't edit a property its parent (or an ancestor) locked.
        public static bool IsLocked(IReadOnlyList<Material> mats, MatParam p) =>
            !p.IsStruct && mats.Any(m => m != null && m.isVariant && m.HasProperty(p.Name) && m.IsPropertyLockedByAncestor(p.Name));

        // ------------------------------------------------------------------ helpers

        private static bool IsIntProperty(Shader s, MatParam p)
        {
            if (s == null) return false;
            int idx = s.FindPropertyIndex(p.Name);
            return idx >= 0 && s.GetPropertyType(idx) == ShaderPropertyType.Int;
        }

        public static bool ValuesEqual(object a, object b)
        {
            const float eps = 1e-5f;
            if (a == null || b == null)
            {
                // a Texture slot: null and a destroyed/missing texture both count as empty
                bool aEmpty = a == null || (a is UnityEngine.Object ao && ao == null);
                bool bEmpty = b == null || (b is UnityEngine.Object bo && bo == null);
                return aEmpty && bEmpty;
            }
            switch (a)
            {
                case float f: return Mathf.Abs(f - ToFloat(b)) <= eps;
                case int i: return Mathf.Abs(i - ToFloat(b)) <= eps;
                case Color c: return ((Vector4)c - ToVector4(b)).sqrMagnitude <= eps * eps;
                case Vector4 v: return (v - ToVector4(b)).sqrMagnitude <= eps * eps;
                default: return Equals(a, b);
            }
        }

        public static float ToFloat(object o) => o switch
        {
            null => 0f,
            bool b => b ? 1f : 0f,
            _ => Convert.ToSingle(o),
        };

        public static int ToInt(object o) => o switch
        {
            null => 0,
            bool b => b ? 1 : 0,
            float f => Mathf.RoundToInt(f),
            _ => (int)Convert.ToInt64(o),
        };

        public static Vector4 ToVector4(object o) => o switch
        {
            Vector4 v => v,
            Color c => c,
            Vector3 v3 => v3,
            Vector2 v2 => v2,
            _ => Vector4.zero,
        };
    }
}
