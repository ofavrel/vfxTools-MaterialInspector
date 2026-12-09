// Material Inspector — reads a Shader Graph's blackboard categories (SerializedObject bridge).
//
// A .shadergraph import produces, next to the Shader, a `ShaderGraphMetadata` ScriptableObject sub-asset
// whose `categoryDatas` list holds the blackboard categories in order, each with its exposed inputs in
// order. URP draws "Surface Inputs" from exactly this list (ShaderGraphPropertyDrawers.DrawShaderGraphGUI).
// ShaderGraphMetadata / MinimalCategoryData / GraphInputData are `internal` to Unity.ShaderGraph.Editor,
// but they're plain serialized fields, so we read them through a SerializedObject — no reflection on
// internal types, no compile-time reference to Shader Graph. Enum fields are read by NAME (not ordinal)
// so a reordered enum in a future package can't silently mistype a property.
//
// ---- package contract (com.unity.shadergraph 17.6.0, Editor/Importers/ShaderGraphMetadata.cs) ----
//   class ShaderGraphMetadata : ScriptableObject { List<MinimalCategoryData> categoryDatas; }
//   class MinimalCategoryData { string categoryName; List<GraphInputData> propertyDatas; }
//   struct GraphInputData { string referenceName; bool isKeyword; PropertyType propertyType;
//                           KeywordType keywordType; bool isCompoundProperty;
//                           List<SubPropertyData> subProperties; string tooltip; }
//   struct SubPropertyData { string referenceName; PropertyType propertyType; }

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MaterialInspector.EditorTools
{
    internal sealed class SgInput
    {
        public string ReferenceName;
        public bool IsKeyword;
        public string PropertyType;   // PropertyType enum name: "Float", "Vector3", "Texture2D", "Boolean" …
        public string KeywordType;    // "Boolean" | "Enum" (keywords only)
        public bool IsCompound;
        public List<(string referenceName, string propertyType)> SubProperties = new List<(string, string)>();
        public string Tooltip;
    }

    internal sealed class SgCategory
    {
        public string Name;           // "" = the graph's default (unnamed) category
        public List<SgInput> Inputs = new List<SgInput>();
    }

    internal static class ShaderGraphMetadataReader
    {
        private const string MetadataTypeName = "ShaderGraphMetadata";

        // The metadata sub-asset of a Shader Graph shader, or null for any other shader. Only .shadergraph
        // paths are scanned (LoadAllAssetsAtPath on a built-in/bundle path would be expensive).
        public static Object GetMetadata(Shader shader)
        {
            if (shader == null) return null;
            string path = AssetDatabase.GetAssetPath(shader);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                return null;
            foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(path))
                if (obj != null && obj.GetType().Name == MetadataTypeName)
                    return obj;
            return null;
        }

        public static bool IsShaderGraph(Shader shader) => GetMetadata(shader) != null;

        // The categories in blackboard order, or null when the shader isn't a Shader Graph (or the
        // metadata layout isn't the expected one).
        public static List<SgCategory> Read(Shader shader)
        {
            var meta = GetMetadata(shader);
            if (meta == null) return null;

            using var so = new SerializedObject(meta);
            var cats = so.FindProperty("categoryDatas");
            if (cats == null || !cats.isArray) return null;

            var result = new List<SgCategory>();
            for (int i = 0; i < cats.arraySize; i++)
            {
                var c = cats.GetArrayElementAtIndex(i);
                var cat = new SgCategory { Name = c.FindPropertyRelative("categoryName")?.stringValue ?? "" };
                var inputs = c.FindPropertyRelative("propertyDatas");
                if (inputs != null && inputs.isArray)
                    for (int j = 0; j < inputs.arraySize; j++)
                        cat.Inputs.Add(ReadInput(inputs.GetArrayElementAtIndex(j)));
                result.Add(cat);
            }
            return result;
        }

        private static SgInput ReadInput(SerializedProperty p)
        {
            var input = new SgInput
            {
                ReferenceName = p.FindPropertyRelative("referenceName")?.stringValue ?? "",
                IsKeyword = p.FindPropertyRelative("isKeyword")?.boolValue ?? false,
                PropertyType = EnumName(p.FindPropertyRelative("propertyType")),
                KeywordType = EnumName(p.FindPropertyRelative("keywordType")),
                IsCompound = p.FindPropertyRelative("isCompoundProperty")?.boolValue ?? false,
                Tooltip = p.FindPropertyRelative("tooltip")?.stringValue ?? "",
            };
            var subs = p.FindPropertyRelative("subProperties");
            if (subs != null && subs.isArray)
                for (int k = 0; k < subs.arraySize; k++)
                {
                    var s = subs.GetArrayElementAtIndex(k);
                    input.SubProperties.Add((s.FindPropertyRelative("referenceName")?.stringValue ?? "",
                                             EnumName(s.FindPropertyRelative("propertyType"))));
                }
            return input;
        }

        private static string EnumName(SerializedProperty p)
        {
            if (p == null) return null;
            if (p.propertyType == SerializedPropertyType.Enum)
            {
                var names = p.enumNames;
                int i = p.enumValueIndex;
                return i >= 0 && i < names.Length ? names[i] : null;
            }
            return null;
        }
    }
}
