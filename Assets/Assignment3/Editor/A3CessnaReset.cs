using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace A3.EditorTools
{
    // Clears scene-level material overrides on the Cessna_172_A3 instances in the open scene,
    // so they use the model's own livery (paint, stripes, registration). Other overrides
    // (position, scale, name, added components) are kept.
    public static class A3CessnaReset
    {
        [MenuItem("Tools/Assignment 3/Reset Cessna Materials (open scene)")]
        public static void ResetMaterials()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("Stop Play mode first."); return; }
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (active.name != "A3_FlightTest") { Debug.LogWarning("Open A3_FlightTest first (this only resets the flight test scene)."); return; }
            int roots = 0, removed = 0;
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!t.name.StartsWith("Cessna_172_A3")) continue;
                if (!PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject)) continue;
                var mods = PrefabUtility.GetPropertyModifications(t.gameObject);
                if (mods == null) continue;
                var keep = mods.Where(m => !m.propertyPath.StartsWith("m_Materials")).ToArray();
                removed += mods.Length - keep.Length;
                if (keep.Length != mods.Length) PrefabUtility.SetPropertyModifications(t.gameObject, keep);
                roots++;
            }
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[A3] Reset Cessna materials: {roots} plane(s), {removed} material override(s) removed. Scene saved.");
        }
    }
}
