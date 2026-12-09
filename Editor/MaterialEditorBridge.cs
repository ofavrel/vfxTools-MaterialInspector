// Material Inspector — reflection bridge to MaterialEditor / ShaderGUI internals.
//
// After a write the material's render state must be re-derived (keywords, passes, render queue, blend
// factors …). URP does that in its ShaderGUI's ValidateMaterial (ShaderGraphLitGUI / ShaderGraphUnlitGUI
// → UpdateMaterial). MaterialEditor only creates that ShaderGUI from OnInspectorGUI, which never runs when
// our UI Toolkit inspector replaces it, so we create it ourselves through the private
// CreateCustomShaderEditorIfNeeded. Every binding failure degrades to "skip ValidateMaterial" with a
// one-time warning; Tools ▸ Material Inspector ▸ Diagnose Selection reports the binding state.
//
// ---- Unity contract (UnityEditor.CoreModule, verified against 6000.6.4f1) — audit on upgrade ----
//   MaterialEditor.customShaderGUI                          public ShaderGUI { get; }
//   MaterialEditor.CreateCustomShaderEditorIfNeeded(Shader) private instance (creates m_CustomShaderGUI)
//   ShaderUtil.GetCurrentCustomEditor(Shader)               internal static string (fallback: GUI name)
//   ShaderGUIUtility.CreateShaderGUI(string)                internal static ShaderGUI (fallback: create)

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace MaterialInspector.EditorTools
{
    internal static class MaterialEditorBridge
    {
        private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        private static readonly MethodInfo s_CreateCustomShaderEditor =
            typeof(MaterialEditor).GetMethods(Any).FirstOrDefault(m =>
                m.Name == "CreateCustomShaderEditorIfNeeded" && !m.IsStatic &&
                m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(Shader));

        private static readonly MethodInfo s_GetCurrentCustomEditor =
            typeof(ShaderUtil).GetMethods(Any).FirstOrDefault(m =>
                m.Name == "GetCurrentCustomEditor" && m.IsStatic &&
                m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(Shader) &&
                m.ReturnType == typeof(string));

        private static readonly MethodInfo s_CreateShaderGUI =
            typeof(Editor).Assembly.GetType("UnityEditor.ShaderGUIUtility")?.GetMethods(Any).FirstOrDefault(m =>
                m.Name == "CreateShaderGUI" && m.IsStatic &&
                m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(string));

        private static bool s_Warned;

        // ShaderGUIs created by the fallback path, per editor (MaterialEditor won't own them).
        private static readonly Dictionary<MaterialEditor, (Shader shader, ShaderGUI gui)> s_Fallback =
            new Dictionary<MaterialEditor, (Shader, ShaderGUI)>();

        // The ShaderGUI that owns `shader`'s material setup (null for shaders without a custom editor).
        public static ShaderGUI GetShaderGUI(MaterialEditor editor, Shader shader)
        {
            if (editor == null || shader == null) return null;
            if (editor.customShaderGUI == null && s_CreateCustomShaderEditor != null)
            {
                try { s_CreateCustomShaderEditor.Invoke(editor, new object[] { shader }); }
                catch (Exception e) { WarnOnce($"CreateCustomShaderEditorIfNeeded failed: {e.GetBaseException().Message}"); }
            }
            if (editor.customShaderGUI != null) return editor.customShaderGUI;

            if (s_Fallback.TryGetValue(editor, out var cached) && cached.shader == shader) return cached.gui;
            ShaderGUI gui = null;
            try
            {
                var name = s_GetCurrentCustomEditor?.Invoke(null, new object[] { shader }) as string;
                if (!string.IsNullOrEmpty(name))
                    gui = s_CreateShaderGUI?.Invoke(null, new object[] { name }) as ShaderGUI;
            }
            catch (Exception e) { WarnOnce($"ShaderGUI fallback failed: {e.GetBaseException().Message}"); }
            s_Fallback[editor] = (shader, gui);
            return gui;
        }

        // Re-derive render state after a write: ValidateMaterial on every target + refresh the preview.
        public static void Validate(MaterialEditor editor, IReadOnlyList<Material> mats)
        {
            if (mats == null || mats.Count == 0) return;
            var gui = GetShaderGUI(editor, mats[0].shader);
            // a shader without a custom editor has nothing to validate; one WITH an editor we couldn't create
            // means keywords/queue may go stale, so say so once
            if (gui == null && HasCustomEditor(mats[0].shader))
                WarnOnce($"No ShaderGUI for '{mats[0].shader.name}': render state (keywords, queue) not re-validated.");
            foreach (var m in mats)
            {
                if (m == null) continue;
                if (gui != null)
                {
                    try { gui.ValidateMaterial(m); }
                    catch (Exception e) { Debug.LogException(e); }
                }
                EditorUtility.SetDirty(m);
            }
            editor?.PropertiesChanged();
        }

        public static void Forget(MaterialEditor editor) => s_Fallback.Remove(editor);

        private static bool HasCustomEditor(Shader shader)
        {
            try { return !string.IsNullOrEmpty(s_GetCurrentCustomEditor?.Invoke(null, new object[] { shader }) as string); }
            catch { return true; }
        }

        private static void WarnOnce(string msg)
        {
            if (s_Warned) return;
            s_Warned = true;
            Debug.LogWarning($"[Material Inspector] {msg} (Unity {Application.unityVersion}; bridge authored against 6000.6.4f1)");
        }

        public static string DescribeBindingState() =>
            $"CreateCustomShaderEditorIfNeeded={(s_CreateCustomShaderEditor != null)}, " +
            $"ShaderUtil.GetCurrentCustomEditor={(s_GetCurrentCustomEditor != null)}, " +
            $"ShaderGUIUtility.CreateShaderGUI={(s_CreateShaderGUI != null)}, " +
            $"Clipboard={MaterialClipboard.IsBound}";

        public static string CurrentCustomEditorName(Shader shader)
        {
            try { return s_GetCurrentCustomEditor?.Invoke(null, new object[] { shader }) as string; }
            catch { return null; }
        }
    }
}
