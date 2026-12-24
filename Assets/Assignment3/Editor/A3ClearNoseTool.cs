using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using A3;

// Cuts the part of the Cessna's nose out that stands in the pilot's line of sight (see A3ClearNose).
public static class A3ClearNoseTool
{
    const string Model = "Assets/Adrian_Single_Models/Cessna_A3/Cessna_172_A3.fbx", Path = "Assets/Assignment3/Resources/A3Opt/ClearNose.asset";
    static readonly string[] names = { "Fuselage", "Fuselage_InnerShell", "Cabin_Top", "Cabin_Top_InnerShell", "Detail_Seams", "Detail_Rivets", "Detail_Exterior" };
    static readonly Vector3 eye = new Vector3(-0.24f, 1.74f, 1.53f);        // FlightCamera.cockpitEye
    const float From = 2.5f, Slope = 0.19f;                                 // from the lower edge of the windshield forward, above a line that falls 19 cm per metre
    static float Above(Vector3 p) => p.y - (eye.y - Slope * (p.z - eye.z));

    struct V
    {
        public Vector3 p, n; public Vector2 uv; public Vector4 t; public Color c;
        public static V Mix(V a, V b, float k) => new V { p = Vector3.Lerp(a.p, b.p, k), n = Vector3.Lerp(a.n, b.n, k).normalized, uv = Vector2.Lerp(a.uv, b.uv, k), t = Vector4.Lerp(a.t, b.t, k), c = Color.Lerp(a.c, b.c, k) };
    }
    // the piece of a polygon where side(p) >= 0
    static List<V> Clip(List<V> poly, System.Func<Vector3, float> side)
    {
        var o = new List<V>();
        for (int i = 0; i < poly.Count; i++)
        {
            V a = poly[i], b = poly[(i + 1) % poly.Count]; float x = side(a.p), y = side(b.p);
            if (x >= 0f) o.Add(a);
            if (x >= 0f != y >= 0f) o.Add(V.Mix(a, b, x / (x - y)));
        }
        return o;
    }

    [MenuItem("Tools/Assignment 3/Cessna: Clear Nose (after changing the model)")]
    public static void Make()
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(Model); if (!root) { Debug.LogError("[A3] missing " + Model); return; }
        var quest = AssetDatabase.LoadAssetAtPath<A3LightMeshes>("Assets/Assignment3/Resources/A3Opt/QuestMeshes.asset");
        var list = AssetDatabase.LoadAssetAtPath<A3ClearNoseMeshes>(Path);
        if (!list) { list = ScriptableObject.CreateInstance<A3ClearNoseMeshes>(); AssetDatabase.CreateAsset(list, Path); }
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(Path)) if (o is Mesh) Object.DestroyImmediate(o, true);
        var parts = new List<A3ClearNoseMeshes.Part>(); var edge = new List<Vector3>(); var pane = new List<Vector3>(); string log = "";
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!names.Contains(mf.name) || !mf.sharedMesh) continue;
            var rel = root.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix; var mats = mf.GetComponent<MeshRenderer>().sharedMaterials;
            var todo = new List<Mesh> { mf.sharedMesh };
            if (quest) foreach (var e in quest.entries) if (e.source == mf.sharedMesh && e.near) todo.Add(e.near);      // the headset flies with lighter rivets
            foreach (var full in todo.Distinct())
            {
                var cut = Cut(full, rel, mats, mf.name == "Fuselage" && full == mf.sharedMesh, edge, pane, out int gone); if (gone == 0) continue;
                cut.name = full.name + " clear nose"; AssetDatabase.AddObjectToAsset(cut, list); parts.Add(new A3ClearNoseMeshes.Part { full = full, cut = cut }); log += $" {full.name} -{gone}";
            }
        }
        list.parts = parts.ToArray();
        list.pane = new Mesh { name = "Nose pane" }; list.pane.SetVertices(pane); list.pane.SetColors(Enumerable.Repeat(Color.white, pane.Count).ToList()); list.pane.SetTriangles(Enumerable.Range(0, pane.Count).ToList(), 0); list.pane.RecalculateBounds(); AssetDatabase.AddObjectToAsset(list.pane, list);
        list.deck = Deck(edge); AssetDatabase.AddObjectToAsset(list.deck, list);
        EditorUtility.SetDirty(list); AssetDatabase.SaveAssets(); Debug.Log($"[A3] clear nose: {parts.Count} parts,{log}, pane {pane.Count / 3} triangles");
    }

    static Mesh Cut(Mesh m, Matrix4x4 rel, Material[] mats, bool hull, List<Vector3> edge, List<Vector3> pane, out int gone)
    {
        gone = 0; var vs = m.vertices; var ns = m.normals; var us = m.uv; var ts = m.tangents; var cs = m.colors; int n = vs.Length;
        var ov = new List<Vector3>(vs); var on = new List<Vector3>(ns); var ou = new List<Vector2>(us); var ot = new List<Vector4>(ts); var oc = new List<Color>(cs); var tris = new List<int>[m.subMeshCount];
        V At(int i) => new V { p = vs[i], n = ns.Length == n ? ns[i] : Vector3.up, uv = us.Length == n ? us[i] : Vector2.zero, t = ts.Length == n ? ts[i] : new Vector4(1, 0, 0, 1), c = cs.Length == n ? cs[i] : Color.white };
        float Front(Vector3 p) => rel.MultiplyPoint3x4(p).z - From; float Up(Vector3 p) => Above(rel.MultiplyPoint3x4(p));
        for (int s = 0; s < m.subMeshCount; s++)
        {
            var t = m.GetTriangles(s); var o = tris[s] = new List<int>(); string mat = s < mats.Length && mats[s] ? mats[s].name : "";
            void Keep(List<V> poly)
            {
                if (poly.Count < 3) return; int b = ov.Count;
                foreach (var v in poly) { ov.Add(v.p); if (ns.Length == n) on.Add(v.n); if (us.Length == n) ou.Add(v.uv); if (ts.Length == n) ot.Add(v.t); if (cs.Length == n) oc.Add(v.c); }
                for (int i = 2; i < poly.Count; i++) { o.Add(b); o.Add(b + i - 1); o.Add(b + i); }
            }
            for (int i = 0; i < t.Length; i += 3)
            {
                var poly = new List<V> { At(t[i]), At(t[i + 1]), At(t[i + 2]) };
                var inside = mat.StartsWith("Material.003") ? new List<V>() : Clip(Clip(poly, Front), Up);
                if (inside.Count < 3) { o.Add(t[i]); o.Add(t[i + 1]); o.Add(t[i + 2]); continue; }
                gone++;
                Keep(Clip(poly, p => -Front(p))); Keep(Clip(Clip(poly, Front), p => -Up(p)));
                if (!hull) continue;
                foreach (var v in inside) if (Mathf.Abs(Up(v.p)) < 1e-4f) edge.Add(rel.MultiplyPoint3x4(v.p));
                if (mat.StartsWith("paint white")) for (int k = 2; k < inside.Count; k++) { pane.Add(rel.MultiplyPoint3x4(inside[0].p)); pane.Add(rel.MultiplyPoint3x4(inside[k - 1].p)); pane.Add(rel.MultiplyPoint3x4(inside[k].p)); }
            }
        }
        var r = new Mesh { indexFormat = ov.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
        r.SetVertices(ov); if (on.Count == ov.Count) r.SetNormals(on); if (ou.Count == ov.Count) r.SetUVs(0, ou); if (ot.Count == ov.Count) r.SetTangents(ot); if (oc.Count == ov.Count) r.SetColors(oc);
        r.subMeshCount = m.subMeshCount; for (int s = 0; s < tris.Length; s++) r.SetTriangles(tris[s], s); r.bounds = m.bounds; r.Optimize(); return r;
    }

    // A dark cover over the open nose, just under the line of sight: you only see it when you lift your head.
    static Mesh Deck(List<Vector3> edge)
    {
        const float step = 0.08f; var v = new List<Vector3>(); var t = new List<int>();
        float end = edge.Count > 0 ? edge.Max(p => p.z) : From, wide = 0.5f;
        for (float z = From; z < end + step; z += step)
        {
            var near = edge.Where(p => Mathf.Abs(p.z - z) < step).ToList(); if (near.Count > 0) wide = near.Max(p => Mathf.Abs(p.x));
            float zz = Mathf.Min(z, end), y = eye.y - Slope * (zz - eye.z) - 0.004f; v.Add(new Vector3(-wide, y, zz)); v.Add(new Vector3(wide, y, zz));
            int k = v.Count; if (k >= 4) t.AddRange(new[] { k - 4, k - 2, k - 3, k - 3, k - 2, k - 1 });
        }
        var m = new Mesh { name = "Nose deck" }; m.SetVertices(v); m.SetNormals(Enumerable.Repeat(Vector3.up, v.Count).ToList()); m.SetUVs(0, v.Select(p => new Vector2(p.x, p.z)).ToList()); m.SetTriangles(t, 0); m.RecalculateBounds(); return m;
    }
}
