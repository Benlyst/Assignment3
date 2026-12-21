using UnityEngine;

namespace A3
{
    // Rotor downwash for the R44: when the disc is within about two rotor diameters of the ground, the wash blows a
    // ring of dust (or water mist), flying grit / droplets and, over water, expanding ripple rings outward from under
    // the helicopter, and flattens the procedural grass (A3Grass reads _A3Downwash / _A3DownwashK).
    // Strength follows rotor RPM, collective and height; it trails behind with forward speed.
    [RequireComponent(typeof(R44Flight))]
    public class R44Downwash : MonoBehaviour
    {
        [Tooltip("Rotor hub height above the skids, model units.")] public float hubHeight = 3.13f;
        [Tooltip("Main rotor radius, model units.")] public float rotorRadius = 5.03f;
        [Range(0, 2)] public float intensity = 1f;

        public enum Surface { Hard, Dirt, Grass, Water }
        public Surface CurrentSurface { get; private set; }
        public float Strength { get; private set; }

        R44Flight heli; Rigidbody rb;
        ParticleSystem dust, grit, ripple;
        Transform rig;
        float R, U;
        static readonly int WashId = Shader.PropertyToID("_A3Downwash");
        static readonly int WashKId = Shader.PropertyToID("_A3DownwashK");

        void Start()
        {
            heli = GetComponent<R44Flight>();
            rb = GetComponent<Rigidbody>();
            R = rotorRadius * transform.lossyScale.x;
            U = A3Options.WorldScale;
            rig = new GameObject("R44 Downwash").transform;          // not parented: the ring stays on the ground
            dust = MakeDust(); grit = MakeGrit(); ripple = MakeRipple();
        }

        void OnDisable() { Shader.SetGlobalFloat(WashKId, 0f); }
        void OnDestroy() { if (rig) Destroy(rig.gameObject); }

        void LateUpdate()
        {
            if (!heli || !rig) return;
            Vector3 hub = transform.TransformPoint(new Vector3(0f, hubHeight, 0f));
            float D = 2f * R;
            float s = 0f; Vector3 point = hub, normal = Vector3.up;
            if (heli.RotorRpm01 > 0.05f && Ground(hub, 2.2f * D, out var hit))
            {
                point = hit.point; normal = hit.normal;
                CurrentSurface = Classify(hit);
                float h = hub.y - hit.point.y;
                float hFac = 1f - Mathf.InverseLerp(0.55f * D, 2.0f * D, h);
                Vector3 v = rb ? rb.linearVelocity : Vector3.zero; v.y = 0f;
                float speedFac = 1f - 0.75f * Mathf.InverseLerp(8f * U, 28f * U, v.magnitude);
                float rpm = heli.RotorRpm01;
                s = rpm * rpm * (0.22f + 0.78f * heli.Collective) * hFac * hFac * speedFac * intensity;
                point -= v * 0.18f;                                    // the wash lands behind when moving
            }
            Strength = s;
            rig.SetPositionAndRotation(point + normal * 0.25f, Quaternion.FromToRotation(Vector3.forward, normal));

            float light = Daylight();
            bool water = CurrentSurface == Surface.Water;
            // dust / mist ring
            {
                Color c; float a, rate;
                switch (CurrentSurface)
                {
                    case Surface.Water: c = new Color(0.93f, 0.96f, 1f); a = 0.50f; rate = 70f; break;
                    case Surface.Dirt:  c = new Color(0.64f, 0.55f, 0.42f); a = 0.55f; rate = 70f; break;
                    case Surface.Grass: c = new Color(0.72f, 0.73f, 0.60f); a = 0.30f; rate = 45f; break;
                    default:            c = new Color(0.80f, 0.79f, 0.76f); a = 0.20f; rate = 35f; break;
                }
                var main = dust.main;
                main.startColor = new Color(c.r * light, c.g * light, c.b * light, a * Mathf.Clamp01(0.35f + s));
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.55f * R * (0.6f + s), 1.25f * R * (0.6f + s));
                var em = dust.emission; em.rateOverTime = s > 0.03f ? rate * s : 0f;
            }
            // grit / grass bits / droplets
            {
                Color c; float rate;
                switch (CurrentSurface)
                {
                    case Surface.Water: c = new Color(0.95f, 0.97f, 1f, 0.85f); rate = 160f; break;
                    case Surface.Dirt:  c = new Color(0.42f, 0.34f, 0.24f, 0.9f); rate = 70f; break;
                    case Surface.Grass: c = new Color(0.36f, 0.48f, 0.20f, 0.9f); rate = 90f; break;
                    default:            c = new Color(0.55f, 0.55f, 0.53f, 0.7f); rate = 20f; break;
                }
                var main = grit.main;
                main.startColor = new Color(c.r * light, c.g * light, c.b * light, c.a);
                main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f * R * s, 2.6f * R * s);
                var em = grit.emission; em.rateOverTime = s > 0.08f ? rate * s : 0f;
            }
            // ripple rings on water
            {
                var main = ripple.main;
                main.startColor = new Color(light, light, light, 0.42f * Mathf.Clamp01(s * 1.5f));
                var em = ripple.emission; em.rateOverTime = water && s > 0.05f ? 3f + 5f * s : 0f;
            }
            // grass flattening (A3Grass)
            Shader.SetGlobalVector(WashId, new Vector4(point.x, point.y, point.z, 1.9f * R));
            Shader.SetGlobalFloat(WashKId, CurrentSurface == Surface.Water ? 0f : Mathf.Clamp01(s * 1.3f));
        }

        bool Ground(Vector3 from, float maxDist, out RaycastHit best)
        {
            best = default; bool found = false; float d = float.MaxValue;
            var hits = Physics.RaycastAll(from, Vector3.down, maxDist, ~0, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                if (h.rigidbody == rb || h.collider.transform.IsChildOf(transform)) continue;
                if (h.distance < d) { d = h.distance; best = h; found = true; }
            }
            return found;
        }

        Surface Classify(RaycastHit hit)
        {
            string n = hit.collider.name.ToLowerInvariant();
            if (n.Contains("water") || n.Contains("river") || n.Contains("lake") || n.Contains("sea") || n.Contains("suimono")) return Surface.Water;
            var world = hit.collider.GetComponentInParent<LowPolyWorld>();
            if (world)
            {
                Vector3 p = hit.point;
                if (world.HeightAt(p.x, p.z) < world.groundY + 0.3f) return Surface.Water;
                return world.GrassAt(p.x, p.z, out _) ? Surface.Grass : Surface.Dirt;
            }
            if (hit.collider is TerrainCollider) return Surface.Grass;
            if (n.Contains("grass") || n.Contains("field") || n.Contains("lawn")) return Surface.Grass;
            if (n.Contains("dirt") || n.Contains("sand") || n.Contains("ground") || n.Contains("terrain")) return Surface.Dirt;
            return Surface.Hard;    // helipad, runway, aprons
        }

        static float Daylight()
        {
            var sun = RenderSettings.sun;
            if (!sun) return 1f;
            float up = Mathf.Clamp01(-sun.transform.forward.y * 2.5f);
            return Mathf.Clamp(0.22f + 0.85f * Mathf.Clamp01(sun.intensity) * up, 0.22f, 1.05f);
        }

        // ------------------------------------------------------------------ particle systems (built in code)
        ParticleSystem NewSystem(string name, Texture2D tex, int max)
        {
            var go = new GameObject(name); go.transform.SetParent(rig, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = max; main.playOnAwake = true; main.loop = true;
            var em = ps.emission; em.rateOverTime = 0f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = ParticleMat(tex);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            r.sortingFudge = 0f;
            return ps;
        }

        ParticleSystem MakeDust()
        {
            var ps = NewSystem("Dust", PuffTexture(), 420);
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.5f, 2.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f * R, 0.65f * R);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = 0.45f * R; sh.radiusThickness = 0.5f; sh.arc = 360f;
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0f, 0f); vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.y = new ParticleSystem.MinMaxCurve(0.4f * U, 2.6f * U);
            var lim = ps.limitVelocityOverLifetime; lim.enabled = true; lim.limit = 2.5f * U; lim.dampen = 0.06f;
            var size = ps.sizeOverLifetime; size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.55f), new Keyframe(1, 2.1f)));
            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.7f, 0.7f);
            var col = ps.colorOverLifetime; col.enabled = true;
            col.color = Fade(0.12f, 0.45f);
            ps.Play();
            return ps;
        }

        ParticleSystem MakeGrit()
        {
            var ps = NewSystem("Grit", DotTexture(), 500);
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 1.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.10f * U, 0.22f * U);
            main.gravityModifier = 0.9f * U;
            var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Circle;
            sh.radius = 0.55f * R; sh.radiusThickness = 0.6f; sh.arc = 360f;
            var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0f, 0f); vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.y = new ParticleSystem.MinMaxCurve(1.5f * U, 5.5f * U);
            var col = ps.colorOverLifetime; col.enabled = true; col.color = Fade(0.05f, 0.6f);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch; r.lengthScale = 2.2f; r.velocityScale = 0.03f;
            ps.Play();
            return ps;
        }

        ParticleSystem MakeRipple()
        {
            var ps = NewSystem("Ripples", RingTexture(), 40);
            var main = ps.main;
            main.startLifetime = 1.6f; main.startSpeed = 0f;
            main.startSize = 0.7f * R;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Circle; sh.radius = 0.15f * R; sh.radiusThickness = 1f;
            var size = ps.sizeOverLifetime; size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0, 0.6f), new Keyframe(1, 4.2f, 2.2f, 2.2f)));
            var col = ps.colorOverLifetime; col.enabled = true; col.color = Fade(0.15f, 0.35f);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            ps.Play();
            return ps;
        }

        static ParticleSystem.MinMaxGradient Fade(float inT, float holdT)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                      new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, inT), new GradientAlphaKey(1, holdT), new GradientAlphaKey(0, 1) });
            return new ParticleSystem.MinMaxGradient(g);
        }

        static Material ParticleMat(Texture2D tex)
        {
            var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Particles/Standard Unlit") ?? Shader.Find("Sprites/Default");
            var m = new Material(sh) { name = "R44 Downwash" };
            m.SetTexture("_BaseMap", tex); m.SetTexture("_MainTex", tex);
            if (m.HasProperty("_Surface"))
            {
                m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            return m;
        }

        // soft, lumpy smoke puff
        static Texture2D PuffTexture()
        {
            const int N = 64;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "WashPuff" };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float n = Mathf.PerlinNoise(x * 0.11f + 3.1f, y * 0.11f + 7.7f) * 0.6f + Mathf.PerlinNoise(x * 0.27f, y * 0.27f + 11f) * 0.4f;
                float a = Mathf.Clamp01(1f - r) ; a = a * a * (3f - 2f * a);
                a *= Mathf.Lerp(0.45f, 1.1f, n);
                byte b = (byte)(255 * Mathf.Lerp(0.86f, 1f, n));
                px[y * N + x] = new Color32(b, b, b, (byte)(255 * Mathf.Clamp01(a)));
            }
            t.SetPixels32(px); t.Apply(true, true); return t;
        }

        static Texture2D DotTexture()
        {
            const int N = 16;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "WashDot" };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                float a = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v)); a = Mathf.Sqrt(a);
                px[y * N + x] = new Color32(255, 255, 255, (byte)(255 * a));
            }
            t.SetPixels32(px); t.Apply(true, true); return t;
        }

        static Texture2D RingTexture()
        {
            const int N = 128;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "WashRing" };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float ring = Mathf.Exp(-Mathf.Pow((r - 0.82f) / 0.07f, 2f)) + 0.45f * Mathf.Exp(-Mathf.Pow((r - 0.62f) / 0.05f, 2f));
                float n = Mathf.PerlinNoise(Mathf.Atan2(v, u) * 3f + 9f, r * 4f);
                px[y * N + x] = new Color32(255, 255, 255, (byte)(255 * Mathf.Clamp01(ring * Mathf.Lerp(0.5f, 1f, n))));
            }
            t.SetPixels32(px); t.Apply(true, true); return t;
        }
    }
}
