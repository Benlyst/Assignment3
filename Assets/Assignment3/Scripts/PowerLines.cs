using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace A3
{
    // High-voltage lines across the countryside: 42 m double-circuit lattice towers about 330 m apart, six conductors and an
    // earth wire. Positions depend only on the seed, so nothing is stored and it reaches as far as you can see.
    // Cost: every tower / cable / light in view goes out in a handful of instanced draw calls.
    //   near        full model (bolts, step irons, insulator discs)           17.7k triangles, one or two towers at a time
    //   mid         members as two plates                                      1.4k
    //   far         one anti-aliased line per member (A3/ThinLine)             0.3k, never thinner than a pixel, no shimmer
    //   cables      camera-facing ribbons, one shared 28-segment mesh for every span
    internal sealed class PowerLines
    {
        const float S = A3Options.WorldScale, Spacing = 800f, Gap = 2900f, First = 1900f, MaxSpan = 1950f;
        const int PerBend = 5;                                   // towers between two bends in the line
        const float Peak = 42.2f, ViewRange = 5200f;
        // where the conductors hang, metres: across, up (measured on the model)
        static readonly Vector2[] Hang = { new Vector2(5.3f, 21.43f), new Vector2(-5.3f, 21.43f), new Vector2(6.6f, 27.43f), new Vector2(-6.6f, 27.43f), new Vector2(5f, 33.43f), new Vector2(-5f, 33.43f) };

        sealed class Tower
        {
            public bool valid; public Vector3 pos; public float yaw; public Matrix4x4 m;
            public Tower next; public float sag; public Vector3 mid; public float reach; public Matrix4x4[] cables; public Matrix4x4[] balls;
            public bool linked;
        }
        sealed class Part { public Mesh mesh; public int sub; public Material mat; public Matrix4x4 local; }

        readonly LowPolyWorld world;
        readonly Vector2 origin, dir, side;
        readonly Dictionary<(int, int), Tower> towers = new Dictionary<(int, int), Tower>();
        readonly List<Part> near = new List<Part>(), mid = new List<Part>();
        readonly Mesh farMesh, cableMesh, ballMesh;
        readonly Material farMat, cableMat, orange, white, red;
        readonly List<Object> owned = new List<Object>();
        readonly List<Matrix4x4> lNear = new List<Matrix4x4>(), lMid = new List<Matrix4x4>(), lFar = new List<Matrix4x4>(), lShadow = new List<Matrix4x4>(),
            lCable = new List<Matrix4x4>(), lOrange = new List<Matrix4x4>(), lWhite = new List<Matrix4x4>(), lRed = new List<Matrix4x4>(), scratch = new List<Matrix4x4>();
        readonly Plane[] planes = new Plane[6];
        readonly List<(float d, Tower t)> close = new List<(float, Tower)>();
        readonly GameObject[] solid = new GameObject[3];
        public readonly bool Ready;
        public int Drawn, Calls;

        public PowerLines(LowPolyWorld world)
        {
            this.world = world;
            origin = world.exclude.center;
            float a = 12f * Mathf.Deg2Rad;                       // nearly parallel to the runways, so no line crosses an approach
            dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a)); side = new Vector2(-dir.y, dir.x);
            var model = Resources.Load<GameObject>("A3Power/Pylon");
            var lines = Resources.Load<TextAsset>("A3Power/Pylon_lines");
            var thin = Resources.Load<Shader>("A3Shaders/A3ThinLine");
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            if (!model || !lines || !thin || !thin.isSupported || !lit) { Debug.LogWarning("[A3] power line assets missing (Resources/A3Power)"); return; }

            Material Lit(string n, Color c, float metal, float smooth, bool twoSided)
            {
                var m = new Material(lit) { name = n, enableInstancing = true };
                m.SetColor("_BaseColor", c); m.SetFloat("_Metallic", metal); m.SetFloat("_Smoothness", smooth);
                if (twoSided) { m.SetFloat("_Cull", 0f); m.doubleSidedGI = true; }
                owned.Add(m); return m;
            }
            var steelCol = new Color(0.60f, 0.62f, 0.63f);
            var mats = new Dictionary<string, Material>
            {
                ["Pylon_Insulator"] = Lit("Pylon insulator", new Color(0.40f, 0.24f, 0.18f), 0f, 0.8f, false), ["Pylon_Concrete"] = Lit("Pylon concrete", new Color(0.62f, 0.61f, 0.58f), 0f, 0.1f, false),
                ["Pylon_Sign"] = Lit("Pylon sign", new Color(0.93f, 0.76f, 0.10f), 0f, 0.4f, true), ["Pylon_Dark"] = Lit("Pylon dark", new Color(0.12f, 0.12f, 0.12f), 0f, 0.4f, true)
            };
            var steel = Lit("Pylon steel", steelCol, 0.35f, 0.42f, false); var plates = Lit("Pylon steel plates", steelCol, 0.35f, 0.42f, true);
            foreach (var r in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mesh = r.GetComponent<MeshFilter>().sharedMesh; bool full = r.name.Contains("LOD0");
                var local = model.transform.worldToLocalMatrix * r.transform.localToWorldMatrix;
                var src = r.sharedMaterials;
                for (int i = 0; i < mesh.subMeshCount; i++)
                {
                    if (mesh.GetIndexCount(i) == 0) continue;
                    string n = src.Length > i && src[i] ? src[i].name : "";
                    if (!mats.TryGetValue(n, out var m)) m = full ? steel : plates;
                    (full ? near : mid).Add(new Part { mesh = mesh, sub = i, mat = m, local = local });
                }
            }

            farMesh = FarMesh(lines.text); cableMesh = CableMesh(); ballMesh = Ball();
            Material Thin(string n, Color c, float scale) { var m = new Material(thin) { name = n, enableInstancing = true }; m.SetColor("_Color", c); m.SetFloat("_RadiusScale", scale); owned.Add(m); return m; }
            farMat = Thin("Pylon far", steelCol, S); cableMat = Thin("Power cable", new Color(0.27f, 0.28f, 0.29f), 1f);
            orange = Lit("Marker orange", new Color(0.95f, 0.33f, 0.04f), 0f, 0.5f, false); white = Lit("Marker white", new Color(0.92f, 0.92f, 0.9f), 0f, 0.5f, false);
            red = Lit("Tower light", Color.black, 0f, 0f, false); red.EnableKeyword("_EMISSION");
            owned.Add(farMesh); owned.Add(cableMesh); owned.Add(ballMesh);
            Ready = near.Count > 0 && mid.Count > 0;
        }

        public void Release()
        {
            foreach (var o in owned) if (o) Object.Destroy(o);
            foreach (var g in solid) if (g) Object.Destroy(g);
        }

        // ------------------------------------------------------------------ layout
        float Rand(int a, int b, int salt)
        {
            uint h = unchecked((uint)(a * 73856093 ^ b * 19349663 ^ salt * 83492791 ^ world.seed * 2654435761u)); h ^= h >> 15; h *= 0x85ebca6bu; h ^= h >> 13; h *= 0xc2b2ae35u; h ^= h >> 16;
            return (h & 0xffffffu) / 16777216f;
        }
        float Base(int k) => k >= 0 ? First + Gap * k : -First - Gap * (-k - 1);
        float Bend(int k, int n) { float r = Rand(k, n, 3); return k == 0 ? r * 620f : k == -1 ? -r * 620f : (r - 0.5f) * 900f; }   // the two lines next to the airport only bend away from it
        Vector2 Raw(int k, float i)
        {
            float n = i / PerBend; int n0 = Mathf.FloorToInt(n);
            float lateral = Base(k) + Mathf.Lerp(Bend(k, n0), Bend(k, n0 + 1), n - n0);
            return origin + dir * ((i + Rand(k, 0, 9)) * Spacing) + side * lateral;
        }

        Tower Get(int k, int i)
        {
            if (towers.TryGetValue((k, i), out var t)) return t;
            towers[(k, i)] = t = new Tower();
            var along = (Raw(k, i + 0.5f) - Raw(k, i - 0.5f)).normalized; var across = new Vector2(-along.y, along.x);
            t.yaw = Mathf.Atan2(along.x, along.y) * Mathf.Rad2Deg;
            float best = 1e9f;
            for (int c = 0; c < 9; c++)                          // look along the line for a flat, dry, open spot
            {
                float shift = ((c + 1) / 2) * 55f * ((c & 1) == 0 ? 1f : -1f);
                var p = Raw(k, i) + along * shift;
                float lo = 1e9f, hi = -1e9f;
                for (int q = 0; q < 5; q++)
                {
                    var f = p + (q == 4 ? Vector2.zero : along * ((q & 1) == 0 ? 9.6f : -9.6f) + across * ((q & 2) == 0 ? 9.6f : -9.6f));
                    float h = world.HeightAt(f.x, f.y); lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h);
                }
                float rel = lo - world.groundY;
                if (rel < 1.2f || rel > 230f || hi - lo > 6f || world.AirportDistance(p.x, p.y) < 700f) continue;
                float cost = Mathf.Abs(shift) * 0.02f + (hi - lo) + (world.IsBuiltUp(p.x, p.y) ? 40f : 0f);
                if (cost >= best) continue;
                best = cost; t.valid = true; t.pos = new Vector3(p.x, lo, p.y);
            }
            if (t.valid) t.m = Matrix4x4.TRS(t.pos, Quaternion.Euler(0f, t.yaw, 0f), Vector3.one * S);
            return t;
        }

        // Strings the cables to the next standing tower (over a river the span may skip one or two).
        void Link(int k, int i, Tower t)
        {
            if (t.linked) return; t.linked = true;
            if (!t.valid) return;
            for (int j = i + 1; j <= i + 3; j++)
            {
                var n = Get(k, j); if (!n.valid) continue;
                float span = Vector3.Distance(t.pos, n.pos);
                if (span > MaxSpan) return;
                float sag = Mathf.Min(span * 0.026f, 26f);
                for (int tries = 0; ; tries++)
                {
                    float clear = 1e9f;
                    for (int s = 1; s < 12; s++)
                    {
                        float f = s / 12f; var p = Vector3.Lerp(t.pos, n.pos, f);
                        clear = Mathf.Min(clear, p.y + Hang[0].y * S - 4f * sag * f * (1f - f) - Mathf.Max(world.groundY, world.HeightAt(p.x, p.z)));
                    }
                    if (clear > 15f) break;
                    if (tries == 2) return;                      // a ridge in the way: the line ends here
                    sag *= 0.55f;
                }
                t.next = n; t.sag = sag; t.mid = (t.pos + n.pos) * 0.5f + Vector3.up * (25f * S); t.reach = span * 0.5f + 60f;
                t.cables = new Matrix4x4[Hang.Length + 1];
                for (int c = 0; c <= Hang.Length; c++)
                {
                    bool earth = c == Hang.Length;
                    var local = earth ? new Vector3(0f, Peak, 0f) : new Vector3(Hang[c].x, Hang[c].y, 0f);
                    t.cables[c] = Span(t.m.MultiplyPoint3x4(local), n.m.MultiplyPoint3x4(local), earth ? sag * 0.8f : sag);
                }
                // aviation marker balls on the earth wire near the airport and over long crossings
                if (world.AirportDistance(t.pos.x, t.pos.z) < 3400f || span > Spacing * 1.35f)
                {
                    int count = Mathf.RoundToInt(span / 130f); t.balls = new Matrix4x4[count];
                    for (int b = 0; b < count; b++)
                    {
                        float f = (b + 1f) / (count + 1f);
                        var p = t.cables[Hang.Length].MultiplyPoint3x4(new Vector3(f, 4f * f * (1f - f), 0f));
                        t.balls[b] = Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * 2.2f);
                    }
                }
                return;
            }
        }

        // Maps the unit cable (x along, y = parabola 0..1) onto a span.
        static Matrix4x4 Span(Vector3 a, Vector3 b, float sag)
        {
            var d = b - a; var w = Vector3.Cross(d, Vector3.up).normalized;
            return new Matrix4x4(new Vector4(d.x, d.y, d.z, 0), new Vector4(0, -sag, 0, 0), new Vector4(w.x, w.y, w.z, 0), new Vector4(a.x, a.y, a.z, 1));
        }

        // Towers and spans that touch a square, for keeping houses, trees and roads clear.
        public struct Clear { public Vector2 a, b; public bool span; }
        public void Around(Vector2 centre, float radius, List<Clear> into)
        {
            if (!Ready) return;
            foreach (var (k, i, t) in Near(centre, radius))
            {
                if (!t.valid) continue;
                Link(k, i, t);
                var a = new Vector2(t.pos.x, t.pos.z);
                into.Add(new Clear { a = a, b = t.next != null ? new Vector2(t.next.pos.x, t.next.pos.z) : a, span = t.next != null });
            }
        }
        public static float Distance(in Clear c, Vector2 p)
        {
            if (!c.span) return Vector2.Distance(p, c.a);
            var d = c.b - c.a; float f = Mathf.Clamp01(Vector2.Dot(p - c.a, d) / d.sqrMagnitude);
            return Vector2.Distance(p, c.a + d * f);
        }

        // Every tower whose own span may come within 'radius' of a point.
        IEnumerable<(int, int, Tower)> Near(Vector2 p, float radius)
        {
            var q = p - origin; float along = Vector2.Dot(q, dir), lat = Vector2.Dot(q, side);
            float slack = radius + 700f;
            for (int k = Mathf.FloorToInt((lat - slack - First) / Gap); k <= Mathf.CeilToInt((lat + slack + First) / Gap); k++)
            {
                if (Mathf.Abs(Base(k) - lat) > slack) continue;
                int i0 = Mathf.FloorToInt((along - radius - MaxSpan) / Spacing) - 1, i1 = Mathf.CeilToInt((along + radius) / Spacing) + 1;
                for (int i = i0; i <= i1; i++) yield return (k, i, Get(k, i));
            }
        }

        // ------------------------------------------------------------------ drawing
        bool Seen(Vector3 c, float r)
        {
            for (int i = 0; i < 6; i++) if (planes[i].GetDistanceToPoint(c) < -r) return false;
            return true;
        }

        public void Draw(Camera cam, Vector3 focus)
        {
            Drawn = Calls = 0;
            if (!Ready || !cam) return;
            if (towers.Count > 4000) towers.Clear();
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            lNear.Clear(); lMid.Clear(); lFar.Clear(); lShadow.Clear(); lCable.Clear(); lOrange.Clear(); lWhite.Clear(); lRed.Clear(); close.Clear();
            var eye = cam.transform.position;
            var ac = AdaptiveCulling.Instance; float quality = ac ? ac.quality : 1f;
            float zoom = Mathf.Tan(30f * Mathf.Deg2Rad) / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float dNear = Mathf.Lerp(150f, 260f, quality) * zoom, dMid = Mathf.Lerp(450f, 760f, quality) * zoom, dShadow = Mathf.Lerp(0f, 420f, quality);
            float range = Mathf.Min(ViewRange, RenderSettings.fog ? RenderSettings.fogEndDistance : ViewRange);
            float night = world.NightBlend;
            foreach (var (k, i, t) in Near(new Vector2(eye.x, eye.z), range))
            {
                if (!t.valid) continue;
                Link(k, i, t);
                var c = t.pos + Vector3.up * (21f * S);
                float d = Vector3.Distance(c, eye);
                if (d < range)
                {
                    if (Seen(c, 56f))
                    {
                        (d < dNear ? lNear : d < dMid ? lMid : lFar).Add(t.m); Drawn++;
                        if (night > 0.02f) lRed.Add(Matrix4x4.TRS(t.m.MultiplyPoint3x4(new Vector3(0, Peak + 0.25f, 0)), Quaternion.identity, Vector3.one * Mathf.Max(1.1f, d * 0.0032f)));
                    }
                    if (d < dShadow + 56f) lShadow.Add(t.m);
                    float gd = Vector2.Distance(new Vector2(t.pos.x, t.pos.z), new Vector2(focus.x, focus.z));
                    if (gd < 600f) close.Add((gd, t));
                }
                if (t.next == null || !Seen(t.mid, t.reach) || Vector3.Distance(t.mid, eye) - t.reach > range) continue;
                foreach (var m in t.cables) lCable.Add(m);
                if (t.balls != null && Vector3.Distance(t.mid, eye) - t.reach < 2600f)
                    for (int b = 0; b < t.balls.Length; b++) ((b & 1) == 0 ? lOrange : lWhite).Add(t.balls[b]);
            }
            var bounds = new Bounds(eye, Vector3.one * range * 2.4f);
            foreach (var p in near) Parts(p, lNear, ShadowCastingMode.Off, bounds);
            foreach (var p in mid) { Parts(p, lMid, ShadowCastingMode.Off, bounds); Parts(p, lShadow, ShadowCastingMode.ShadowsOnly, bounds); }
            Emit(farMesh, 0, farMat, lFar, ShadowCastingMode.Off, bounds);
            Emit(cableMesh, 0, cableMat, lCable, ShadowCastingMode.Off, bounds);
            Emit(ballMesh, 0, orange, lOrange, ShadowCastingMode.Off, bounds);
            Emit(ballMesh, 0, white, lWhite, ShadowCastingMode.Off, bounds);
            if (lRed.Count > 0) { red.SetColor("_EmissionColor", new Color(3.2f, 0.10f, 0.05f) * night); Emit(ballMesh, 0, red, lRed, ShadowCastingMode.Off, bounds); }
            Solids();
        }

        void Parts(Part p, List<Matrix4x4> at, ShadowCastingMode shadow, Bounds b)
        {
            if (at.Count == 0) return;
            scratch.Clear(); foreach (var m in at) scratch.Add(m * p.local);
            Emit(p.mesh, p.sub, p.mat, scratch, shadow, b);
        }
        void Emit(Mesh mesh, int sub, Material mat, List<Matrix4x4> at, ShadowCastingMode shadow, Bounds b)
        {
            if (at.Count == 0) return;
            var rp = new RenderParams(mat) { worldBounds = b, shadowCastingMode = shadow, receiveShadows = shadow == ShadowCastingMode.Off, layer = world.gameObject.layer };
            for (int s = 0; s < at.Count; s += 1023) { Graphics.RenderMeshInstanced(rp, mesh, sub, at, Mathf.Min(1023, at.Count - s), s); Calls++; }
        }

        // You can fly into a tower: three sets of boxes follow the nearest ones.
        void Solids()
        {
            close.Sort((a, b) => a.d.CompareTo(b.d));
            for (int i = 0; i < solid.Length; i++)
            {
                bool on = i < close.Count;
                if (on && !solid[i])
                {
                    var g = solid[i] = new GameObject("Pylon collision") { layer = world.gameObject.layer };
                    g.transform.SetParent(world.transform, false); g.transform.localScale = Vector3.one * S;
                    void Box(Vector3 c, Vector3 s) { var b = g.AddComponent<BoxCollider>(); b.center = c; b.size = s; }
                    Box(new Vector3(0, 5.5f, 0), new Vector3(6.6f, 11f, 6.6f)); Box(new Vector3(0, 16.5f, 0), new Vector3(3.8f, 11f, 3.8f)); Box(new Vector3(0, 31.5f, 0), new Vector3(1.9f, 19f, 1.9f));
                    Box(new Vector3(0, 24.5f, 0), new Vector3(10.4f, 1f, 1.4f)); Box(new Vector3(0, 30.5f, 0), new Vector3(13f, 1f, 1.4f)); Box(new Vector3(0, 36.5f, 0), new Vector3(9.8f, 1f, 1.4f));
                }
                if (!solid[i]) continue;
                if (solid[i].activeSelf != on) solid[i].SetActive(on);
                if (on && solid[i].transform.position != close[i].t.pos) solid[i].transform.SetPositionAndRotation(close[i].t.pos, Quaternion.Euler(0, close[i].t.yaw, 0));
            }
        }

        // ------------------------------------------------------------------ line meshes: position on the centre line, normal = direction, uv = (side, radius)
        static Mesh Ribbon(List<(Vector3 p, Vector3 t, float r)[]> strips, string name)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var u = new List<Vector2>(); var tri = new List<int>();
            foreach (var s in strips)
                for (int i = 0; i < s.Length; i++)
                {
                    int k = v.Count;
                    for (int e = -1; e <= 1; e += 2) { v.Add(s[i].p); n.Add(s[i].t); u.Add(new Vector2(e, s[i].r)); }
                    if (i + 1 < s.Length) tri.AddRange(new[] { k, k + 1, k + 3, k, k + 3, k + 2 });
                }
            var m = new Mesh { name = name };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, u); m.SetTriangles(tri, 0); m.RecalculateBounds(); m.UploadMeshData(true);
            return m;
        }
        static Mesh FarMesh(string text)
        {
            var strips = new List<(Vector3, Vector3, float)[]>(); var c = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var line in text.Split('\n'))
            {
                var f = line.Split(' '); if (f.Length < 7) continue;
                float F(int i) => float.Parse(f[i], c);
                var a = new Vector3(F(0), F(1), F(2)); var b = new Vector3(F(3), F(4), F(5)); var t = (b - a).normalized;
                strips.Add(new[] { (a, t, F(6)), (b, t, F(6)) });
            }
            return Ribbon(strips, "Pylon far");
        }
        static Mesh CableMesh()
        {
            const int seg = 28; var s = new (Vector3, Vector3, float)[seg + 1];
            for (int i = 0; i <= seg; i++) { float f = i / (float)seg; s[i] = (new Vector3(f, 4f * f * (1f - f), 0f), new Vector3(1f, 4f * (1f - 2f * f), 0f), 0.055f); }
            return Ribbon(new List<(Vector3, Vector3, float)[]> { s }, "Power cable");
        }
        static Mesh Ball()
        {
            const int U = 10, W = 6; var v = new List<Vector3>(); var t = new List<int>();
            for (int j = 0; j <= W; j++) for (int i = 0; i <= U; i++)
            {
                float a = i * Mathf.PI * 2f / U, b = j * Mathf.PI / W; v.Add(new Vector3(Mathf.Sin(b) * Mathf.Cos(a), Mathf.Cos(b), Mathf.Sin(b) * Mathf.Sin(a)) * 0.5f);
                if (i < U && j < W) { int k = j * (U + 1) + i; t.AddRange(new[] { k, k + 1, k + U + 2, k, k + U + 2, k + U + 1 }); }
            }
            var m = new Mesh { name = "Marker ball" }; m.SetVertices(v); m.SetNormals(v.ConvertAll(p => p.normalized)); m.SetTriangles(t, 0); m.RecalculateBounds();
            return m;
        }
    }
}
