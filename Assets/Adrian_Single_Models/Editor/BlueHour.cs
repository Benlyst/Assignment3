using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
public static class BlueHour
{
    static Color Hex(string h) { ColorUtility.TryParseHtmlString("#" + h, out var c); return c; }
    [MenuItem("Tools/Night/Blue Hour")]
    static void Run()
    {
        Undo.SetCurrentGroupName("Blue hour"); int grp = Undo.GetCurrentGroup();
        // sun just at the horizon: very soft cool light
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            if (l.type == LightType.Directional && l.enabled)
            { Undo.RecordObject(l.transform, "Sun"); Undo.RecordObject(l, "Sun"); var e = l.transform.eulerAngles; l.transform.rotation = Quaternion.Euler(8f, e.y, 0f); l.color = Hex("8FA6E0"); l.intensity = 0.45f; }
        var sky = RenderSettings.skybox;
        if (sky != null)
        {
            Undo.RecordObject(sky, "Sky");
            if (sky.HasProperty("_Exposure")) sky.SetFloat("_Exposure", 0.55f);
            if (sky.HasProperty("_Tint")) sky.SetColor("_Tint", Hex("6C8AC8"));
            EditorUtility.SetDirty(sky);
        }
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = Hex("6A86C8"); RenderSettings.ambientEquatorColor = Hex("7E8CB8"); RenderSettings.ambientGroundColor = Hex("2C3448");
        RenderSettings.ambientIntensity = 1.15f;
        RenderSettings.reflectionIntensity = 0.6f;
        RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Exponential;
        RenderSettings.fogColor = Hex("4C5E8C"); RenderSettings.fogDensity = 0.0012f;
        var vol = Object.FindObjectsByType<Volume>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).FirstOrDefault(v => v.isGlobal && v.sharedProfile != null);
        if (vol != null)
        {
            var p = vol.sharedProfile;
            if (p.TryGet<ColorAdjustments>(out var ca)) { ca.postExposure.Override(0.7f); ca.contrast.Override(12f); ca.saturation.Override(12f); }
            if (p.TryGet<WhiteBalance>(out var wb)) wb.temperature.Override(-15f);
            if (p.TryGet<Bloom>(out var b)) { b.intensity.Override(1.4f); b.threshold.Override(0.95f); }
            if (p.TryGet<Vignette>(out var v)) v.intensity.Override(0.25f);
            EditorUtility.SetDirty(p);
        }
        // warm lit windows on the buildings (contrast with the blue)
        foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            foreach (var m in r.sharedMaterials)
                if (m != null && (m.name == "Glass" || m.name == "Air Traffic Controller Glass" || m.name == "Tow-CarWindow") && m.HasProperty("_EmissionColor"))
                { Undo.RecordObject(m, "Glow"); m.EnableKeyword("_EMISSION"); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive; m.SetColor("_EmissionColor", Hex("FFC070") * 1.2f); EditorUtility.SetDirty(m); }
        Undo.CollapseUndoOperations(grp);
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        Debug.Log("Blue hour set.");
    }
}
