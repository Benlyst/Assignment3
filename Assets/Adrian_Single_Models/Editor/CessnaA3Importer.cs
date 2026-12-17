using UnityEngine;
using UnityEditor;
using UnityEngine.Rendering;

// Import settings for the Assignment 3 Cessna (Assets/Adrian_Single_Models/Cessna_A3/).
// Runs automatically whenever the FBX is imported or re-imported.
public class CessnaA3Importer : AssetPostprocessor
{
    bool IsCessna => assetPath.Replace('\\', '/').Contains("/Cessna_A3/");

    void OnPreprocessModel()
    {
        if (!IsCessna) return;
        var mi = (ModelImporter)assetImporter;
        mi.globalScale = 1f;
        mi.useFileScale = true;          // Blender exported in metres -> 1 unit = 1 m
        mi.bakeAxisConversion = true;    // turn Blender Z-up into Unity Y-up on every object (no -90 rotations)
        mi.importCameras = false;
        mi.importLights = false;
        mi.importAnimation = false;
        mi.importBlendShapes = false;
        mi.importNormals = ModelImporterNormals.Import;
        mi.addCollider = false;          // add simple colliders per interactive part instead
        mi.isReadable = false;
        mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
    }

    // Hinged control surfaces keep their rotation: their local X axis is the hinge line.
    static readonly string[] KeepRotation = { "Aileron_L", "Aileron_R", "Rudder" };

    // Bake any leftover node rotation (the 180 deg the FBX axis conversion leaves) into the mesh,
    // so every part has rotation (0,0,0): local X = right wing, Y = up, Z = nose.
    void OnPostprocessModel(GameObject root)
    {
        if (!IsCessna) return;
        root.transform.localRotation = Quaternion.identity;
        foreach (Transform t in root.transform) Bake(t);
    }

    static void Bake(Transform t)
    {
        var q = t.localRotation;
        bool keep = System.Array.IndexOf(KeepRotation, t.name) >= 0;
        if (!keep && Quaternion.Angle(q, Quaternion.identity) > 0.01f)
        {
            var mf = t.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                var mesh = mf.sharedMesh;
                var v = mesh.vertices; var n = mesh.normals; var tg = mesh.tangents;
                for (int i = 0; i < v.Length; i++) v[i] = q * v[i];
                for (int i = 0; i < n.Length; i++) n[i] = q * n[i];
                for (int i = 0; i < tg.Length; i++) { var w = q * new Vector3(tg[i].x, tg[i].y, tg[i].z); tg[i] = new Vector4(w.x, w.y, w.z, tg[i].w); }
                mesh.vertices = v; if (n.Length > 0) mesh.normals = n; if (tg.Length > 0) mesh.tangents = tg;
                mesh.RecalculateBounds();
            }
            foreach (Transform c in t) { c.localPosition = q * c.localPosition; c.localRotation = q * c.localRotation; }
            t.localRotation = Quaternion.identity;
        }
        foreach (Transform c in t) Bake(c);
    }

    void OnPostprocessMaterial(Material m)
    {
        if (!IsCessna) return;
        var lit = Shader.Find("Universal Render Pipeline/Lit");
        if (lit != null && m.shader != lit) { var c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.color; m.shader = lit; m.SetColor("_BaseColor", c); }

        string n = m.name;
        if (n == "Material.003")                       // window glass
        {
            var c = m.GetColor("_BaseColor"); c.a = 0.3f; m.SetColor("_BaseColor", c);
            m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            m.SetFloat("_Smoothness", 0.95f);
        }
        if (n == "Avionics_Screen" || n == "GPS_Screen" || n == "Radio_LCD")   // glowing screens
        {
            var c = m.GetColor("_BaseColor");
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", c * 6f);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        if (n == "Switch_Metal" || n == "Yoke_Logo") { m.SetFloat("_Metallic", 1f); m.SetFloat("_Smoothness", 0.8f); }
    }
}
