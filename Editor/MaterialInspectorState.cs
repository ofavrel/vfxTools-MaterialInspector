// Material Inspector — persistence of custom UI state (NOT part of the material).
//
// Favorites, collapsed groups and constrained vectors persist across sessions in EditorPrefs, keyed by
// the SHADER's GUID: the properties belong to the shader, so a property pinned on one material is pinned
// on every material using that shader. Tab / filter / rail sections / search are session-only
// (SessionState). The global on/off switch (Tools ▸ Material Inspector ▸ Enabled) lives here too.

using System.Collections.Generic;
using UnityEditor;

namespace MaterialInspector.EditorTools
{
    internal sealed class MaterialInspectorState
    {
        private const string Prefix = "matinsp";

        private readonly string _guid; // shader GUID, or "none"

        public MaterialInspectorState(string shaderGuid)
        {
            _guid = string.IsNullOrEmpty(shaderGuid) ? "none" : shaderGuid;
        }

        // ---- global (EditorPrefs) ----

        // When off, every material shows Unity's stock inspector.
        public static bool Enabled
        {
            get => EditorPrefs.GetBool($"{Prefix}.enabled", true);
            set => EditorPrefs.SetBool($"{Prefix}.enabled", value);
        }

        // ---- persistent (EditorPrefs, per shader) ----

        private string FavKey => $"{Prefix}.{_guid}.favorites";
        private string CollapsedKey => $"{Prefix}.{_guid}.collapsed";
        private string ConstrainedKey => $"{Prefix}.{_guid}.constrained";

        public HashSet<string> LoadFavorites() => LoadSet(FavKey);
        public void SaveFavorites(HashSet<string> set) => SaveSet(FavKey, set);

        public HashSet<string> LoadCollapsed() => LoadSet(CollapsedKey);
        public void SaveCollapsed(HashSet<string> set) => SaveSet(CollapsedKey, set);

        // vector properties whose edits scale proportionally (the chain lock)
        public HashSet<string> LoadConstrained() => LoadSet(ConstrainedKey);
        public void SaveConstrained(HashSet<string> set) => SaveSet(ConstrainedKey, set);

        private static HashSet<string> LoadSet(string key)
        {
            var raw = EditorPrefs.GetString(key, "");
            var set = new HashSet<string>();
            if (!string.IsNullOrEmpty(raw))
                foreach (var s in raw.Split('\n'))
                    if (!string.IsNullOrEmpty(s)) set.Add(s);
            return set;
        }

        private static void SaveSet(string key, HashSet<string> set)
        {
            EditorPrefs.SetString(key, string.Join("\n", set));
        }

        // ---- session-only (SessionState) ----

        public string Tab
        {
            get => SessionState.GetString($"{Prefix}.tab", "all");
            set => SessionState.SetString($"{Prefix}.tab", value);
        }

        public string Filter // "all" | "fav" | "mod"
        {
            get => SessionState.GetString($"{Prefix}.filter", "all");
            set => SessionState.SetString($"{Prefix}.filter", value);
        }

        // Per-tab rail section selection, packed as "tab=section;tab=section".
        public string Sections
        {
            get => SessionState.GetString($"{Prefix}.sections", "");
            set => SessionState.SetString($"{Prefix}.sections", value ?? "");
        }

        public string Search
        {
            get => SessionState.GetString($"{Prefix}.search", "");
            set => SessionState.SetString($"{Prefix}.search", value ?? "");
        }

        // "tab=section;tab=section" ⇄ dictionary (pure; unit-tested).
        public static Dictionary<string, string> UnpackSections(string packed)
        {
            var map = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(packed)) return map;
            foreach (var pair in packed.Split(';'))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                map[pair.Substring(0, eq)] = pair.Substring(eq + 1);
            }
            return map;
        }

        public static string PackSections(Dictionary<string, string> map)
        {
            var parts = new List<string>();
            foreach (var kv in map)
                if (!string.IsNullOrEmpty(kv.Key) && !kv.Key.Contains("=") && !kv.Key.Contains(";")
                    && kv.Value != null && !kv.Value.Contains(";"))
                    parts.Add(kv.Key + "=" + kv.Value);
            return string.Join(";", parts);
        }
    }
}
