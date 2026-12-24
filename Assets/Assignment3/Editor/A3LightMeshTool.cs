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
        var heavy = used.Where(k => Tris(k.Key) >= 800 && !k.Key.name.StartsWith("Helipad") && (long)Tris(k.Key) * k.Value.count >= 12000).OrderByDescending(k => (long)Tris(k.Key) * k.Value.count).ToList();

        var list = AssetDatabase.LoadAssetAtPath<A3LightMeshes>(Path);
        if (!list) { list = ScriptableObject.CreateInstance<A3LightMeshes>(); AssetDatabase.CreateAsset(list, Path); }
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(Path)) if (o is Mesh) Object.DestroyImmediate(o, true);
        var entries = new List<A3LightMeshes.Entry>(); long before = 0, near = 0, far = 0;
        foreach (var k in heavy)
        {
            var src = k.Key; int t = Tris(src);
            var e = new A3LightMeshes.Entry { source = src };
            if (k.Value.leaves) { e.near = Cards(src, 2); e.far = Cards(src, 5); }
            else if (src == low) e.far = Rows(src);
            else
            {
                var levels = Levels(src);
                // A level only counts when it still covers the same surface. Things made of many small pieces (lamps, tiles, seats)
                // lose whole pieces when they are simplified too far.
                // It also has to cover it everywhere: the Cessna's body once lost its whole outer skin and still passed on the total,
                // because the lining and the frames inside were complete. See Kept.
                float whole = Area(src); var parts = Parts(src); bool specks = src.name.Contains("Rivet");       // nobody misses a rivet, and there are 49,000 triangles of them
                bool Full(Mesh m, float share, float worst) => Area(m) >= whole * share && Kept(parts, m) >= worst;
                e.near = t <= NearMax ? null : specks ? levels.FirstOrDefault(m => Tris(m) <= NearMax) : src.name.EndsWith("_Lights") ? levels.LastOrDefault(m => Full(m, 0.5f, 0.3f)) ?? levels.FirstOrDefault() : levels.FirstOrDefault(m => Tris(m) <= NearMax && Full(m, 0.85f, 0.7f)) ?? levels.LastOrDefault(m => Full(m, 0.85f, 0.7f));     // none good enough: the full model, up close
                bool within = src.name.StartsWith("Seat_") || src.name.StartsWith("Detail_");       // can't be made out from far away
                e.far = levels.LastOrDefault(m => Full(m, 0.6f, 0.35f)) ?? (k.Value.count > 8 || within ? levels.FirstOrDefault() : null);   // none good enough: full there too
                if (k.Value.count <= 8 && e.near) e.far = e.near;                       // only a few of these: one good version is enough
                foreach (var m in levels) if (m != e.near && m != e.far) Object.DestroyImmediate(m);
            }
            if (!e.far) continue;
            foreach (var m in new[] { e.near, e.far }.Where(m => m).Distinct()) { m.name = src.name + (m == e.far && m != e.near ? " far" : " near"); m.UploadMeshData(false); MeshUtility.SetMeshCompression(m, ModelImporterMeshCompression.Low); AssetDatabase.AddObjectToAsset(m, list); }
            entries.Add(e); before += (long)t * k.Value.count; near += (long)Tris(e.near ? e.near : src) * k.Value.count; far += (long)Tris(e.far) * k.Value.count;
            Debug.Log($"[A3] light mesh {src.name} x{k.Value.count}: {t} > {(e.near ? Tris(e.near) : t)} near, {Tris(e.far)} far, keeps {(k.Value.leaves || src == low ? 1f : Kept(src, e.near ? e.near : src)):F2} / {(k.Value.leaves || src == low ? 1f : Kept(src, e.far)):F2}");
        }
        list.entries = entries.ToArray(); EditorUtility.SetDirty(list); AssetDatabase.SaveAssets();
        return $"{entries.Count} light models, {before / 1000}k triangles become {near / 1000}k near / {far / 1000}k far";
    }

    // The surface sorted by part (material), the side it faces and where it sits along the model.
    static Dictionary<int, float> Parts(Mesh m, Bounds? frame = null)
    {
        var b = frame ?? m.bounds; var v = m.vertices; var d = new Dictionary<int, float>(); var s = b.size; int run = s.x > s.y && s.x > s.z ? 0 : s.y > s.z ? 1 : 2; const int slices = 6, n = 5;
        for (int sub = 0; sub < m.subMeshCount; sub++)
        {
            var t = m.GetTriangles(sub);
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 p = v[t[i]], u = v[t[i + 1]] - p, w = v[t[i + 2]] - p, c = Vector3.Cross(u, w); float a = c.magnitude; if (a <= 0f) continue;
                int side = Mathf.Abs(c.x) > Mathf.Abs(c.y) && Mathf.Abs(c.x) > Mathf.Abs(c.z) ? 0 : Mathf.Abs(c.y) > Mathf.Abs(c.z) ? 1 : 2; side = side * 2 + (c[side] > 0f ? 1 : 0);
                // spread over the slices the triangle reaches into, the simple model has long ones
                int all = n * (n + 1) / 2;
                for (int x = 0; x < n; x++) for (int y = 0; y < n - x; y++)
                {
                    float at = (p + u * ((x + 0.33f) / n) + w * ((y + 0.33f) / n))[run]; int slice = Mathf.Clamp((int)((at - b.min[run]) / Mathf.Max(1e-6f, s[run]) * slices), 0, slices - 1);
                    int key = (sub * 6 + side) * slices + slice; d.TryGetValue(key, out float o); d[key] = o + a / all;
                }
            }
        }
        d[-1] = run; bounds = b; return d;
    }
    static Bounds bounds;
    // The worst share any noticeable piece of the surface keeps in the simple model: 0 = something is gone, 1 = all there.
    public static float Kept(Dictionary<int, float> full, Mesh m)
    {
        var d = Parts(m, bounds); float total = full.Where(k => k.Key >= 0).Sum(k => k.Value), worst = 1f;
        foreach (var k in full) if (k.Key >= 0 && k.Value > total * 0.012f) { d.TryGetValue(k.Key, out float got); worst = Mathf.Min(worst, got / k.Value); }
        return worst;
    }
    public static float Kept(Mesh src, Mesh m) => Kept(Parts(src), m);

    static float Area(Mesh m)
    {
        var v = m.vertices; var t = m.triangles; float a = 0f;
        for (int i = 0; i < t.Length; i += 3) a += Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).magnitude;
        return a;
    }

    // A roof panel from far away: the plate below, with the rows of tiles pressed into its top so the light still catches them.
    static Mesh Rows(Mesh src)
    {
        const int bins = 26;
        var flat = Slab(src); var b = src.bounds; var s = b.size; int thin = s.x < s.y && s.x < s.z ? 0 : s.y < s.z ? 1 : 2; int a0 = (thin + 1) % 3, a1 = (thin + 2) % 3;
        var v = src.vertices; var n = src.normals; if (n.Length != v.Length) return flat;
        // the rows lie across the direction in which the surface goes up and down most
        float g0 = 0f, g1 = 0f; foreach (var q in n) { if (Mathf.Abs(q[thin]) < 0.25f) continue; g0 += Mathf.Abs(q[a0]); g1 += Mathf.Abs(q[a1]); }
        int run = g0 > g1 ? a0 : a1, side = run == a0 ? a1 : a0;
        var mv = new List<Vector3>(flat.vertices); var mn = new List<Vector3>(flat.normals); var mu = new List<Vector2>(flat.uv); var mt = new List<int>(flat.GetTriangles(0));
        foreach (int up in new[] { 1, -1 })
        {
            var h = new float[bins + 1]; var c = new int[bins + 1];
            for (int i = 0; i < v.Length; i++) { if (n[i][thin] * up < 0.3f) continue; int k = Mathf.Clamp(Mathf.RoundToInt((v[i][run] - b.min[run]) / s[run] * bins), 0, bins); h[k] += (v[i][thin] - b.center[thin]) * up; c[k]++; }
            float floor = b.extents[thin] * 0.76f; for (int k = 0; k <= bins; k++) h[k] = c[k] > 0 ? Mathf.Max(floor, h[k] / c[k]) : k > 0 ? h[k - 1] : floor;
            for (int k = 0; k < bins; k++)
            {
                // (the panel is a millimetre thick and scaled up; Unity's own normalized gives zero for something this small)
                Vector3 P(int at, float w) { var p = b.center; p[run] = b.min[run] + s[run] * at / bins; p[side] += w * b.extents[side]; p[thin] += h[at] * up; return p; }
                Vector3 p0 = P(k, -1), p1 = P(k + 1, -1), p2 = P(k + 1, 1), p3 = P(k, 1); var no = Vector3.Cross((p1 - p0) * 1000f, (p3 - p0) * 1000f); no /= Mathf.Max(1e-12f, no.magnitude); bool flip = no[thin] * up < 0f; if (flip) no = -no;
                int o = mv.Count; foreach (var p in new[] { p0, p1, p2, p3 }) { mv.Add(p); mn.Add(no); mu.Add(new Vector2(p[a0], p[a1])); }
                mt.AddRange(flip ? new[] { o, o + 2, o + 1, o, o + 3, o + 2 } : new[] { o, o + 1, o + 2, o, o + 2, o + 3 });
            }
            Debug.Log($"[A3] roof rows {(up > 0 ? "top" : "bottom")}: along {"xyz"[run]} g {g0:0}/{g1:0} heights {h.Min():F3}..{h.Max():F3} of {b.extents[thin]:F3}");
        }
        var m = new Mesh(); m.SetVertices(mv); m.SetNormals(mn); m.SetUVs(0, mu); m.subMeshCount = src.subMeshCount; m.SetTriangles(mt, 0); m.RecalculateBounds(); return m;
    }

    // One flat red plate where the tiles are.
    static Mesh Slab(Mesh src)
    {
        var b = src.bounds; var s = b.size; int thin = s.x < s.y && s.x < s.z ? 0 : s.y < s.z ? 1 : 2;
        var e = b.extents; e[thin] *= 0.75f;                 // between the tops of the tiles and the gaps
        int[,] f = { { 0, 1, 2, 1 }, { 0, 2, 1, -1 }, { 1, 2, 0, 1 }, { 1, 0, 2, -1 }, { 2, 0, 1, 1 }, { 2, 1, 0, -1 } };
        var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
        for (int i = 0; i < 6; i++)
        {
            var o = Vector3.zero; o[f[i, 0]] = f[i, 3]; var u = Vector3.zero; u[f[i, 1]] = 1; var w = Vector3.zero; w[f[i, 2]] = 1; int k = v.Count;
            foreach (var c in new[] { o - u - w, o + u - w, o + u + w, o - u + w }) { v.Add(b.center + Vector3.Scale(c, e)); n.Add(o); }
            bool outward = Vector3.Dot(Vector3.Cross(v[k + 1] - v[k], v[k + 2] - v[k]), o) > 0f;
            t.AddRange(outward ? new[] { k, k + 1, k + 2, k, k + 2, k + 3 } : new[] { k, k + 2, k + 1, k, k + 3, k + 2 });
        }
        var m = new Mesh(); m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, v.Select(p => new Vector2(p[(thin + 1) % 3], p[(thin + 2) % 3])).ToList());
        m.subMeshCount = src.subMeshCount; m.SetTriangles(t, 0); m.RecalculateBounds(); return m;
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
