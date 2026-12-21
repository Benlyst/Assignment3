using System.Collections.Generic;
using UnityEngine;

namespace A3
{
    // Soft cumulus clouds built in chunks around the plane. Each cloud is a cluster of puffs; each puff is a few
    // camera-facing particles with a procedural cloud texture (bright tops, grey bottoms), so they read as real
    // clouds from a distance and fade out smoothly as you fly into them. Cover (0..1) sets how many clusters there
    // are; above ~0.8 a solid overcast deck forms. InsideAmount says how deep the camera is inside a cloud so the
    // weather can white it out.
    public class CloudField : MonoBehaviour
    {
        public Transform focus;
        public Transform viewer;          // camera
        public Material material;         // unused (kept for scenes that assign it); clouds make their own
        public int seed = 4242;
        public float chunkSize = 900f;
        public float radius = 4500f;

        [Header("Set by the weather")]
        [Range(0, 1)] public float cover = 0.3f;
        [Range(0, 1)] public float darkness;
        [Range(0, 1)] public float brightness = 1f;   // 1 = day, low at night
        public float baseHeight = 700f;
        public float thickness = 260f;

        public float InsideAmount { get; private set; }

        struct Puff { public Vector3 c; public Vector3 r; }
        class Chunk { public GameObject go; public List<Puff> puffs; }
        readonly Dictionary<Vector2Int, Chunk> chunks = new Dictionary<Vector2Int, Chunk>();
        readonly List<Vector2Int> queue = new List<Vector2Int>();
        Material mat;
        Texture2D puffTexture;
        float scanTimer, builtCover = -1f, builtBase = -1f;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        LowPolyWorld world;

        void Start()
        {
            world = GetComponentInParent<LowPolyWorld>();
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            mat = new Material(sh ? sh : Shader.Find("Sprites/Default")) { name = "A3 Clouds" };
            if (sh)
            {
                mat.SetFloat("_Surface", 1f); mat.SetFloat("_Blend", 0f);
                mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetFloat("_ZWrite", 0f); mat.SetFloat("_Cull", 0f);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.SetOverrideTag("RenderType", "Transparent");
                // fade puffs out when the camera gets close (flying through a cloud)
                mat.SetFloat("_CameraFadingEnabled", 1f);
                mat.SetFloat("_CameraNearFadeDistance", 25f); mat.SetFloat("_CameraFarFadeDistance", 170f);
                mat.SetVector("_CameraFadeParams", new Vector4(25f, 1f / (170f - 25f), 0f, 0f));
                mat.EnableKeyword("_FADING_ON");
            }
            mat.renderQueue = 3000;
            var tex = puffTexture = MakePuffTexture(256);
            mat.SetTexture("_BaseMap", tex); mat.mainTexture = tex;
        }

        void OnDestroy()
        {
            if (mat) Destroy(mat);
            if (puffTexture) Destroy(puffTexture);
        }

        public void Clear()
        {
            foreach (var c in chunks.Values) if (c.go) Destroy(c.go);
            chunks.Clear();
        }

        void OnDisable() => Clear();

        void Update()
        {
            if (!focus || mat == null) return;
            if (Mathf.Abs(cover - builtCover) > 0.12f || Mathf.Abs(baseHeight - builtBase) > 60f)
            {
                Clear(); builtCover = cover; builtBase = baseHeight;
            }

            // Overall tint: white in fair weather, grey under storms, dark at night, warm with a low sun.
            var sun = RenderSettings.sun;
            Color sunTint = sun ? Color.Lerp(Color.white, sun.color, 0.35f) : Color.white;
            var col = Color.Lerp(new Color(1f, 1f, 1f), new Color(0.42f, 0.44f, 0.48f), darkness) * sunTint * Mathf.Lerp(0.10f, 1f, brightness);
            col.a = 1f;
            mat.SetColor(BaseColorId, col);
            mat.color = col;

            scanTimer -= Time.deltaTime;
            if (scanTimer <= 0f) { scanTimer = 0.5f; Scan(); }
            int n = 0;
            while (queue.Count > 0 && n < 2) { var c = queue[queue.Count - 1]; queue.RemoveAt(queue.Count - 1); Build(c); n++; }

            InsideAmount = viewer ? Inside(viewer.position) : 0f;
        }

        void Scan()
        {
            var p = focus.position;
            if (world && world.isActiveAndEnabled && world.focus == focus)
                p += new Vector3(world.StreamingLead.x, 0f, world.StreamingLead.y);
            int r = Mathf.CeilToInt(radius / chunkSize);
            int cx = Mathf.FloorToInt(p.x / chunkSize), cz = Mathf.FloorToInt(p.z / chunkSize);
            queue.Clear();
            var c2 = new Vector2(p.x, p.z);
            for (int dz = -r; dz <= r; dz++)
                for (int dx = -r; dx <= r; dx++)
                {
                    var c = new Vector2Int(cx + dx, cz + dz);
                    float d = Vector2.Distance(c2, Center(c));
                    if (d < radius && !chunks.ContainsKey(c)) queue.Add(c);
                }
            queue.Sort((a, b) => Vector2.Distance(c2, Center(b)).CompareTo(Vector2.Distance(c2, Center(a))));
            var dead = new List<Vector2Int>();
            foreach (var kv in chunks) if (Vector2.Distance(c2, Center(kv.Key)) > radius + chunkSize * 1.5f) dead.Add(kv.Key);
            foreach (var c in dead) { if (chunks[c].go) Destroy(chunks[c].go); chunks.Remove(c); }
        }

        Vector2 Center(Vector2Int c) => new Vector2((c.x + 0.5f) * chunkSize, (c.y + 0.5f) * chunkSize);

        void Build(Vector2Int c)
        {
            var rng = new System.Random(unchecked(seed * 92821 ^ c.x * 486187739 ^ c.y * 15485863));
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            float cs = chunkSize;
            var origin = new Vector3(c.x * cs, 0f, c.y * cs);
            var puffs = new List<Puff>();
            var parts = new List<ParticleSystem.Particle>();

            void AddParticle(Vector3 pos, float size, float shade, float alpha, float spin)
            {
                var pt = new ParticleSystem.Particle
                {
                    position = pos, startSize = size, rotation = spin,
                    startColor = new Color(shade, shade, shade * 1.02f, alpha),
                    startLifetime = 1e7f, remainingLifetime = 1e7f, velocity = Vector3.zero
                };
                parts.Add(pt);
            }

            // cumulus clusters: a flat-ish base, piled up in the middle
            int clusters = Mathf.RoundToInt(cover * cover * 9f + R(-0.6f, 0.6f));
            for (int k = 0; k < clusters; k++)
            {
                Vector3 cc = origin + new Vector3(R(120, cs - 120), baseHeight + R(0, thickness * 0.4f), R(120, cs - 120));
                float size = R(0.7f, 1.4f) * (0.8f + cover * 0.6f);
                int n = rng.Next(6, 13);
                float top = 0f;
                var local = new List<Puff>();
                for (int i = 0; i < n; i++)
                {
                    float rr = R(45f, 100f) * size;
                    var off = new Vector3(R(-150f, 150f) * size, R(0f, 40f) * size, R(-110f, 110f) * size);
                    off.y += (1f - Mathf.Abs(off.x) / (150f * size)) * 55f * size;       // taller in the middle
                    var pf = new Puff { c = cc + off, r = new Vector3(rr, rr * R(0.6f, 0.85f), rr * R(0.8f, 1.1f)) };
                    local.Add(pf); top = Mathf.Max(top, off.y + pf.r.y);
                }
                foreach (var pf in local)
                {
                    puffs.Add(pf);
                    int m = rng.Next(3, 6);
                    for (int j = 0; j < m; j++)
                    {
                        var jit = new Vector3(R(-0.55f, 0.55f) * pf.r.x, R(-0.35f, 0.5f) * pf.r.y, R(-0.55f, 0.55f) * pf.r.z);
                        var pos = pf.c + jit;
                        float h01 = Mathf.Clamp01((pos.y - cc.y + 10f) / Mathf.Max(top, 1f));   // 0 at the base, 1 at the top
                        float shade = Mathf.Lerp(0.85f, 1.0f, Mathf.SmoothStep(0f, 1f, h01)) * R(0.94f, 1f);
                        AddParticle(pos, pf.r.x * R(2.0f, 2.6f), shade, R(0.7f, 0.92f), R(-12f, 12f));
                    }
                }
                // a few flat, darker puffs to give the cloud a base
                for (int j = 0; j < 3; j++)
                    AddParticle(cc + new Vector3(R(-90f, 90f) * size, R(-8f, 4f), R(-70f, 70f) * size), R(170f, 230f) * size, 0.79f, R(0.35f, 0.5f), R(-6f, 6f));
            }
            if (cover > 0.78f)   // overcast deck
            {
                float k = Mathf.InverseLerp(0.78f, 1f, cover);
                int grid = 6;
                for (int i = 0; i < grid; i++)
                    for (int j = 0; j < grid; j++)
                    {
                        if (rng.NextDouble() > 0.5 + 0.5 * k) continue;
                        float rr = R(140f, 210f);
                        var pc = origin + new Vector3((i + 0.5f) * cs / grid + R(-50, 50), baseHeight + thickness * 0.5f + R(-35, 35), (j + 0.5f) * cs / grid + R(-50, 50));
                        puffs.Add(new Puff { c = pc, r = new Vector3(rr, R(70f, 110f), rr) });
                        AddParticle(pc + Vector3.down * 20f, rr * 2.6f, R(0.62f, 0.72f), R(0.6f, 0.8f), R(0f, 360f));
                        AddParticle(pc + Vector3.up * 30f, rr * 2.2f, R(0.85f, 0.95f), R(0.5f, 0.7f), R(0f, 360f));
                    }
            }

            var ch = new Chunk { puffs = puffs };
            ch.go = new GameObject($"Clouds {c.x},{c.y}");
            ch.go.transform.SetParent(transform, false);
            if (parts.Count > 0)
            {
                var ps = ch.go.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.loop = false; main.playOnAwake = false; main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = parts.Count + 8; main.startLifetime = 1e7f; main.startSpeed = 0f; main.gravityModifier = 0f;
                var em = ps.emission; em.enabled = false;
                var shape = ps.shape; shape.enabled = false;
                var pr = ch.go.GetComponent<ParticleSystemRenderer>();
                pr.renderMode = ParticleSystemRenderMode.Billboard;
                pr.sortMode = ParticleSystemSortMode.Distance;
                pr.minParticleSize = 0f; pr.maxParticleSize = 50f;
                pr.sharedMaterial = mat;
                pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; pr.receiveShadows = false;
                pr.alignment = ParticleSystemRenderSpace.View;
                ps.Play();
                ps.SetParticles(parts.ToArray(), parts.Count);
            }
            chunks[c] = ch;
        }

        // Soft round puff: fractal-noise edge, a touch darker at the bottom (the particles are only slightly rotated).
        static Texture2D MakePuffTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, name = "A3 Cloud Puff" };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float n = 0f, a = 0.5f, f = 3.1f, norm = 0f;
                    for (int o = 0; o < 5; o++) { n += a * Mathf.PerlinNoise(u * f + 11.3f * o, v * f - 7.7f * o); norm += a; a *= 0.5f; f *= 2.1f; }
                    n /= norm;                                                // 0..1, around 0.5
                    float edge = r + (0.5f - n) * 0.55f;                       // ragged, billowy edge
                    float alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.30f, 0.92f, edge));
                    alpha *= Mathf.Lerp(0.75f, 1f, n);
                    // Pack diffuse variation, approximate ambient occlusion and top light into RGB.
                    // Dense interiors receive less skylight. The upper fringe stays bright.
                    float up = Mathf.SmoothStep(0f, 1f, (v + 1f) * 0.5f);
                    float ao = 1f - 0.15f * alpha * (1f - up);
                    float light = Mathf.Lerp(0.90f, 1.08f, up) + 0.09f * (1f - alpha) * up;
                    float lum = Mathf.Lerp(0.90f, 1.06f, n) * light * ao;
                    byte l = (byte)(Mathf.Clamp01(lum) * 255f);
                    px[y * size + x] = new Color32(l, l, (byte)Mathf.Min(255f, l + 16f * (1f - up)), (byte)(alpha * 255f));
                }
            tex.SetPixels32(px); tex.Apply(true, true);
            return tex;
        }

        float Inside(Vector3 pos)
        {
            float best = 0f;
            int cx = Mathf.FloorToInt(pos.x / chunkSize), cz = Mathf.FloorToInt(pos.z / chunkSize);
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!chunks.TryGetValue(new Vector2Int(cx + dx, cz + dz), out var ch)) continue;
                    foreach (var p in ch.puffs)
                    {
                        var d = pos - p.c;
                        float q = Mathf.Sqrt(d.x * d.x / (p.r.x * p.r.x) + d.y * d.y / (p.r.y * p.r.y) + d.z * d.z / (p.r.z * p.r.z));
                        if (q < 1.15f) best = Mathf.Max(best, Mathf.InverseLerp(1.15f, 0.55f, q));
                    }
                }
            return best;
        }
    }
}
