using System.Collections.Generic;
using System.Linq;
using A3;
using UnityEditor;
using UnityEngine;

// Builds Resources/A3Opt/QuestMeshes.asset: for every heavy mesh in the open scene a "near" copy (6,000 triangles at most) and a
// "far" copy (a few hundred). Unity's own simplifier does solid things; leaves get fewer but bigger leaf cards, because
// simplifying a leaf card only makes it disappear.
static class A3LightMeshTool
{
    const string Path = "Assets/Assignment3/Resources/A3Opt/QuestMeshes.asset";
    const int NearMax = 6000;

    public static string Build()
    {
        var used = new Dictionary<Mesh, (int count, bool leaves)>();
        void Add(Mesh m, bool leaves) { if (!m) return; used.TryGetValue(m, out var v); used[m] = (v.count + 1, v.leaves | leaves); }
        var roof = Resources.Load<GameObject>("A3Opt/RoofTilePanel_Low"); var low = roof ? roof.GetComponentInChildren<MeshFilter>().sharedMesh : null;
        foreach (var mf in Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude))
        {
            var r = mf.GetComponent<MeshRenderer>(); var m = mf.sharedMesh;
            if (!r || !r.enabled || !m || mf.GetComponentInParent<LODGroup>() || mf.GetComponentInParent<CessnaFlight>() || mf.GetComponentInParent<R44Flight>()) continue;
            if (m.vertexCount == 40392 && mf.name.StartsWith("Roof")) m = low;             // A3Optimizer swaps these when the game starts
            var mat = r.sharedMaterial;
            Add(m, mat && mat.HasProperty("_AlphaClip") && mat.GetFloat("_AlphaClip") > 0.5f && mf.name.ToLower().Contains("leaf"));
        }
        var heavy = used.Where(k => Tris(k.Key) >= 800 && (long)Tris(k.Key) * k.Value.count >= 12000).OrderByDescending(k => (long)Tris(k.Key) * k.Value.count).ToList();

        var list = AssetDatabase.LoadAssetAtPath<A3LightMeshes>(Path);
        if (!list) { list = ScriptableObject.CreateInstance<A3LightMeshes>(); AssetDatabase.CreateAsset(list, Path); }
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(Path)) if (o is Mesh) Object.DestroyImmediate(o, true);
        var entries = new List<A3LightMeshes.Entry>(); long before = 0, near = 0, far = 0;
        foreach (var k in heavy)
        {
            var src = k.Key; int t = Tris(src);
            var e = new A3LightMeshes.Entry { source = src };
            if (k.Value.leaves) { e.near = Cards(src, 3); e.far = Cards(src, 14); }
            else
            {
                var levels = Levels(src);
                e.near = t <= NearMax ? null : levels.FirstOrDefault(m => Tris(m) <= NearMax) ?? levels.LastOrDefault();
                int want = Mathf.Clamp(t / 12, 60, 700);
                e.far = levels.FirstOrDefault(m => Tris(m) <= want) ?? levels.LastOrDefault();
                foreach (var m in levels) if (m != e.near && m != e.far) Object.DestroyImmediate(m);
            }
            if (!e.far) continue;
            foreach (var m in new[] { e.near, e.far }.Where(m => m).Distinct()) { m.name = src.name + (m == e.far ? " far" : " near"); m.UploadMeshData(false); MeshUtility.SetMeshCompression(m, ModelImporterMeshCompression.Low); AssetDatabase.AddObjectToAsset(m, list); }
            entries.Add(e); before += (long)t * k.Value.count; near += (long)Tris(e.near ? e.near : src) * k.Value.count; far += (long)Tris(e.far) * k.Value.count;
            Debug.Log($"[A3] light mesh {src.name} x{k.Value.count}: {t} > {(e.near ? Tris(e.near) : t)} near, {Tris(e.far)} far");
        }
        list.entries = entries.ToArray(); EditorUtility.SetDirty(list); AssetDatabase.SaveAssets();
        return $"{entries.Count} light models, {before / 1000}k triangles become {near / 1000}k near / {far / 1000}k far";
    }

    static int Tris(Mesh m) { long n = 0; for (int i = 0; i < m.subMeshCount; i++) n += m.GetIndexCount(i) / 3; return (int)n; }

    static List<Mesh> Levels(Mesh src)
    {
        var copy = Object.Instantiate(src); MeshLodUtility.GenerateMeshLods(copy, 12);
        var result = new List<Mesh>(); int all = copy.lodCount; var idx = copy.triangles == null ? null : new List<int>();
        for (int l = 1; l < all; l++)
        {
            var subs = new List<int[]>();
            for (int s = 0; s < copy.subMeshCount; s++)
            {
                var lods = copy.GetLods(s); var r = lods[Mathf.Min(l, lods.Length - 1)];
                using var data = Mesh.AcquireReadOnlyMeshData(copy); var md = data[0]; int start = md.GetSubMesh(s).indexStart, baseV = md.GetSubMesh(s).baseVertex; var ids = new int[r.indexCount];
                if (md.indexFormat == UnityEngine.Rendering.IndexFormat.UInt16) { var a = md.GetIndexData<ushort>(); for (int i = 0; i < ids.Length; i++) ids[i] = a[(int)r.indexStart + i] + baseV; }
                else { var a = md.GetIndexData<uint>(); for (int i = 0; i < ids.Length; i++) ids[i] = (int)a[(int)r.indexStart + i] + baseV; }
                subs.Add(ids);
            }
            var m = Compact(src, subs, null); if (Tris(m) > 0) result.Add(m);
        }
        Object.DestroyImmediate(copy); return result;
    }

    // keep only the vertices that are still used
    static Mesh Compact(Mesh src, List<int[]> subs, System.Func<int, Vector3, Vector3> move)
    {
        var map = new Dictionary<int, int>(); var keep = new List<int>();
        var tris = subs.Select(s => s.Select(i => { if (!map.TryGetValue(i, out int j)) { map[i] = j = keep.Count; keep.Add(i); } return j; }).ToArray()).ToList();
        T[] Pick<T>(T[] a) => a == null || a.Length == 0 ? null : keep.Select(i => a[i]).ToArray();
        var m = new Mesh { indexFormat = keep.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
        var v = src.vertices; m.vertices = keep.Select(i => move == null ? v[i] : move(i, v[i])).ToArray();
        m.normals = Pick(src.normals); m.uv = Pick(src.uv); var tan = Pick(src.tangents); if (tan != null) m.tangents = tan; var col = Pick(src.colors32); if (col != null) m.colors32 = col;
        m.subMeshCount = tris.Count; for (int i = 0; i < tris.Count; i++) m.SetTriangles(tris[i], i);
        m.RecalculateBounds(); return m;
    }

    // every n-th leaf card, each one bigger so the crown stays full
    static Mesh Cards(Mesh src, int n)
    {
        var v = src.vertices; var root = Enumerable.Range(0, v.Length).ToArray();
        int Find(int a) { while (root[a] != a) a = root[a] = root[root[a]]; return a; }
        var seen = new Dictionary<Vector3, int>();
        for (int i = 0; i < v.Length; i++) if (seen.TryGetValue(v[i], out int j)) root[Find(i)] = Find(j); else seen[v[i]] = i;
        for (int s = 0; s < src.subMeshCount; s++) { var t = src.GetTriangles(s); for (int i = 0; i < t.Length; i += 3) { root[Find(t[i])] = Find(t[i + 1]); root[Find(t[i + 1])] = Find(t[i + 2]); } }
        var cards = Enumerable.Range(0, v.Length).GroupBy(Find).ToDictionary(g => g.Key, g => (c: g.Aggregate(Vector3.zero, (a, i) => a + v[i]) / g.Count(), k: 0));
        int nr = 0; var kept = new HashSet<int>(); foreach (var c in cards.Keys) if (nr++ % n == 0) kept.Add(c);
        float grow = Mathf.Min(Mathf.Sqrt(n), 2.6f) * 0.95f;
        var subs = new List<int[]>();
        for (int s = 0; s < src.subMeshCount; s++) { var t = src.GetTriangles(s); var o = new List<int>(); for (int i = 0; i < t.Length; i += 3) if (kept.Contains(Find(t[i]))) { o.Add(t[i]); o.Add(t[i + 1]); o.Add(t[i + 2]); } subs.Add(o.ToArray()); }
        return Compact(src, subs, (i, p) => { var c = cards[Find(i)].c; return c + (p - c) * grow; });
    }
}
