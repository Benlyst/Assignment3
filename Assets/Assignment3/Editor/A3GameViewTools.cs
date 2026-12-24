using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace A3.EditorTools
{
    // The Game view on a Retina Mac renders at half resolution while "Low Resolution Aspect Ratios" is on, then
    // stretches the picture 2x. Everything (HUD text, cockpit instruments) looks soft. This turns it off and
    // zooms the view to 1x so one game pixel is one screen pixel.
    public static class A3GameViewTools
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [MenuItem("Tools/Assignment 3/Game View: Sharp (full Retina resolution)")]
        public static void Sharp() { EditorPrefs.SetBool(FastKey, false); Apply(false); }

        [MenuItem("Tools/Assignment 3/Game View: Fast (half resolution)")]
        public static void Fast() { EditorPrefs.SetBool(FastKey, true); Apply(true); }

        // Unity remembers the half-resolution switch per window layout and brings it back with a layout reset,
        // so check it every time Play starts.
        const string FastKey = "A3.GameView.Fast";
        [InitializeOnLoadMethod]
        static void Watch() => EditorApplication.playModeStateChanged += s =>
        {
            if (s == PlayModeStateChange.EnteredPlayMode && !EditorPrefs.GetBool(FastKey, false)) Apply(false);
        };

        // Sharper textures at grazing angles and full-detail models further out, for the quality level in use.
        [MenuItem("Tools/Assignment 3/Graphics: Sharp Textures and Models")]
        public static void SharpAssets()
        {
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
            QualitySettings.lodBias = Mathf.Max(QualitySettings.lodBias, 1.5f);
            QualitySettings.globalTextureMipmapLimit = 0;
            AssetDatabase.SaveAssets();
            Debug.Log($"[A3] {QualitySettings.names[QualitySettings.GetQualityLevel()]}: anisotropic {QualitySettings.anisotropicFiltering}, lodBias {QualitySettings.lodBias}");
        }

        static void Apply(bool lowRes)
        {
            var t = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if (t == null) { Debug.LogWarning("[A3] GameView type not found"); return; }
            int n = 0;
            foreach (var o in Resources.FindObjectsOfTypeAll(t))
            {
                var w = (EditorWindow)o;
                var p = t.GetProperty("lowResolutionForAspectRatios", Any);
                if (p != null && p.CanWrite) p.SetValue(w, lowRes);
                var min = t.GetProperty("minScale", Any);
                var snap = t.GetMethod("SnapZoom", Any, null, new[] { typeof(float) }, null);
                if (min != null && snap != null) snap.Invoke(w, new object[] { (float)min.GetValue(w) });
                w.Repaint(); n++;
                Debug.Log($"[A3] Game view: low resolution = {(p != null ? p.GetValue(w) : "?")}, scale snapped to {(min != null ? min.GetValue(w) : "?")}");
            }
            if (n == 0) Debug.LogWarning("[A3] No Game view open");
        }
    }
}
