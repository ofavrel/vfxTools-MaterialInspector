// Material Inspector — custom Inspector host for Material.
//
// Subclasses MaterialEditor so everything Unity draws around the properties stays untouched: the header
// (shader popup, Edit…, variant parent field), the preview, the foldout of materials listed under a
// GameObject. A [CustomEditor] from a non-Unity assembly takes precedence over UnityEditor's own
// [CustomEditor(typeof(Material))] (the same trick the VFX Inspector uses for VisualEffect).
//
// CreateInspectorGUI returns the UI Toolkit inspector only when every target uses the same Shader Graph
// shader and Tools ▸ Material Inspector ▸ Enabled is on; otherwise it returns null and the inherited IMGUI
// OnInspectorGUI (the stock inspector, incl. URP Lit's ShaderGUI) runs unchanged. A shader swap in either
// direction rebuilds the Inspector so the right path takes over.
//
// Per-tab popups (tear-off): right-click a tab, or the material's context menu ▸ Material Inspector ▸ <Tab>,
// opens Unity's dockable PropertyEditor pinned to that tab (handed over through a static "pending solo
// tab" consumed in OnEnable, exactly like the VFX Inspector).

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace MaterialInspector.EditorTools
{
    [CustomEditor(typeof(Material))]
    [CanEditMultipleObjects]
    public sealed class MaterialInspectorEditor : MaterialEditor
    {
        private MaterialInspector _ctrl;
        private VisualElement _root;
        private string _soloTab;
        private bool _custom;            // this editor is showing the UI Toolkit inspector
        private bool _rebuildRequested;  // IMGUI fallback asked for a rebuild after a shader swap

        internal VisualElement Root => _root;
        internal string SoloTab => _soloTab;
        internal void OpenSolo(string tabId) => OpenTabPopup(target, tabId);

        public override void OnEnable()
        {
            base.OnEnable();
            _soloTab = s_pendingSoloTab;
            s_pendingSoloTab = null;
        }

        public override void OnDisable()
        {
            _ctrl?.Disable();
            _ctrl = null;
            MaterialEditorBridge.Forget(this);
            base.OnDisable();
        }

        public override VisualElement CreateInspectorGUI()
        {
            _ctrl?.Disable();
            _ctrl = null;
            var mats = Targets();
            _custom = MaterialInspectorState.Enabled && Qualifies(mats);
            if (!_custom) return null; // stock IMGUI inspector

            _root = new VisualElement();
            _ctrl = new MaterialInspector(this);
            _ctrl.Enable();
            _ctrl.SetTargets(mats);
            _ctrl.Rebuild();
            return _root;
        }

        // Only reached on the stock (IMGUI) path. If the shader became a Shader Graph (header popup),
        // rebuild the Inspector once so CreateInspectorGUI can take over.
        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            if (_custom || _rebuildRequested || !MaterialInspectorState.Enabled) return;
            if (Event.current.type == EventType.Layout && Qualifies(Targets()))
            {
                _rebuildRequested = true;
                EditorApplication.delayCall += () => ActiveEditorTracker.sharedTracker.ForceRebuild();
            }
        }

        private Material[] Targets() => targets.OfType<Material>().ToArray();

        // Every target is a material on the same Shader Graph shader.
        internal static bool Qualifies(IReadOnlyList<Material> mats)
        {
            if (mats == null || mats.Count == 0 || mats.Any(m => m == null)) return false;
            var shader = mats[0].shader;
            if (shader == null || mats.Any(m => m.shader != shader)) return false;
            return ShaderGraphMetadataReader.IsShaderGraph(shader);
        }

        // ---- per-tab dockable popups ------------------------------------------------------------------

        private static string s_pendingSoloTab;

        [MenuItem("CONTEXT/Material/Material Inspector/Surface Options")] private static void OpenSurface(MenuCommand c) => OpenTabPopup(c?.context, "surface");
        [MenuItem("CONTEXT/Material/Material Inspector/Surface Inputs")] private static void OpenInputs(MenuCommand c) => OpenTabPopup(c?.context, "inputs");
        [MenuItem("CONTEXT/Material/Material Inspector/Advanced Options")] private static void OpenAdvanced(MenuCommand c) => OpenTabPopup(c?.context, "advanced");

        [MenuItem("CONTEXT/Material/Material Inspector/Surface Options", true)]
        [MenuItem("CONTEXT/Material/Material Inspector/Surface Inputs", true)]
        [MenuItem("CONTEXT/Material/Material Inspector/Advanced Options", true)]
        private static bool CanOpenTab(MenuCommand c) =>
            MaterialInspectorState.Enabled && c?.context is Material m && Qualifies(new[] { m });

        private static void OpenTabPopup(Object obj, string tab)
        {
            if (obj == null) return;
            s_pendingSoloTab = tab;
            EditorUtility.OpenPropertyEditor(obj);
        }

        // ---- global switch + diagnostics --------------------------------------------------------------

        private const string EnabledMenu = "Tools/Material Inspector/Enabled";

        [MenuItem(EnabledMenu, priority = 0)]
        private static void ToggleEnabled()
        {
            MaterialInspectorState.Enabled = !MaterialInspectorState.Enabled;
            ActiveEditorTracker.sharedTracker.ForceRebuild();
        }

        [MenuItem(EnabledMenu, true)]
        private static bool ToggleEnabledValidate()
        {
            Menu.SetChecked(EnabledMenu, MaterialInspectorState.Enabled);
            return true;
        }

        // Logs what the inspector reads from the selected material's shader.
        [MenuItem("Tools/Material Inspector/Diagnose Selection", priority = 20)]
        private static void Diagnose()
        {
            var mat = Selection.activeObject as Material;
            if (mat == null && Selection.activeGameObject != null)
                mat = Selection.activeGameObject.GetComponent<Renderer>()?.sharedMaterial;
            var shader = mat != null ? mat.shader : Selection.activeObject as Shader;

            Debug.Log($"[Material Inspector] Diagnose — material={(mat != null ? mat.name : "null")}, " +
                      $"shader={(shader != null ? shader.name : "null")}, path={(shader != null ? AssetDatabase.GetAssetPath(shader) : "")}, " +
                      $"enabled={MaterialInspectorState.Enabled}, variant={(mat != null && mat.isVariant)}");
            Debug.Log($"[Material Inspector] Binding: {MaterialEditorBridge.DescribeBindingState()}; " +
                      $"custom editor='{(shader != null ? MaterialEditorBridge.CurrentCustomEditorName(shader) : null)}'");
            if (shader == null) return;

            var cats = ShaderGraphMetadataReader.Read(shader);
            if (cats == null)
            {
                Debug.Log("[Material Inspector] Not a Shader Graph (no ShaderGraphMetadata sub-asset): the stock inspector is used.");
                return;
            }
            foreach (var c in cats)
                Debug.Log($"[Material Inspector] Category '{MaterialPropertyLayout.CategoryName(c.Name)}': " +
                          string.Join(", ", c.Inputs.Select(i => $"{i.ReferenceName}[{(i.IsKeyword ? "kw:" + i.KeywordType : i.PropertyType)}{(i.IsCompound ? ",compound" : "")}]")));
            var ps = MaterialPropertyModel.BuildParams(shader, cats);
            Debug.Log($"[Material Inspector] {ps.Count} row(s): {string.Join(", ", ps)}");
        }
    }
}
