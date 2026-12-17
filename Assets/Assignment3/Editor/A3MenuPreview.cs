using UnityEditor;
using UnityEngine;

namespace A3.EditorTools
{
    // Opens the flight-test menus straight away in Play mode, to check how they look without boarding.
    public static class A3MenuPreview
    {
        [MenuItem("Tools/Assignment 3/Preview Setup Menu (Play mode)")]
        static void PreviewSetup() => Show(true);

        [MenuItem("Tools/Assignment 3/Preview Pause Menu (Play mode)")]
        static void PreviewPause() => Show(false);

        [MenuItem("Tools/Assignment 3/Close Menu Preview (Play mode)")]
        static void Close()
        {
            var ui = Object.FindFirstObjectByType<A3UI>();
            if (!ui) return;
            ui.ShowSetup(false); ui.ShowPause(false);
        }

        static void Show(bool setup)
        {
            if (!Application.isPlaying) { Debug.LogWarning("[A3] Press Play first, then use the preview."); return; }
            var ui = Object.FindFirstObjectByType<A3UI>();
            if (!ui) { Debug.LogWarning("[A3] No A3UI in the scene."); return; }
            ui.ShowPause(false); ui.ShowSetup(false);
            if (setup) ui.ShowSetup(true); else ui.ShowPause(true);
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        }
    }
}
