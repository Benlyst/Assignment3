using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace A3
{
    // Aircraft lighting: red/green/white nav lights, double-flash strobes, red beacon,
    // landing + taxi lights and a dim cockpit flood light at night. Keys L, N, K, J toggle;
    // the matching cockpit switches flip with them.
    public class PlaneLights : MonoBehaviour
    {
        public Material lampMaterial;
        public bool landing = true, nav = true, strobe = true, beacon = true;
        public bool controlsEnabled;
        public bool night;
        [Tooltip("Emission strength of a lit lens (HDR). Bloom turns this into the glow around it.")]
        public float lampGlow = 6f;

        WeatherSystem weather;
        Mesh glowQuad;
        Material glowMaterial;
        Texture2D falloff;
        class Lamp { public Renderer r, glow; public Light l; public Color c; public float baseIntensity; }
        readonly List<Lamp> navLamps = new List<Lamp>(), strobeLamps = new List<Lamp>(), beaconLamps = new List<Lamp>();
        Light landingLight, taxiLight, cockpitLight, panelLight;
        Renderer landingLens, taxiLens;
        CessnaParts parts;
        MaterialPropertyBlock mpb;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), EmissionId = Shader.PropertyToID("_EmissionColor");

        void Start()
        {
            parts = GetComponent<CessnaParts>();
            mpb = new MaterialPropertyBlock();
            if (!lampMaterial)
            {
                lampMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                lampMaterial.EnableKeyword("_EMISSION");
                lampMaterial.SetFloat("_Smoothness", 0.92f);
            }

            var red = new Color(1f, 0.08f, 0.05f); var green = new Color(0.1f, 1f, 0.3f); var white = new Color(1f, 0.97f, 0.92f);
            // Lenses sit exactly on the light units of the model (plane-local = Blender (x, z, y)), shaped like
            // the model's lens so the glow reads as part of the wingtip / fin / cowling, not a floating ball.
            navLamps.Add(MakeLamp("Nav_L", new Vector3(-6.089f, 2.102f, 1.551f), red, 18f, 2.5f, new Vector3(0.074f, 0.080f, 0.090f)));
            navLamps.Add(MakeLamp("Nav_R", new Vector3(6.089f, 2.102f, 1.551f), green, 18f, 2.5f, new Vector3(0.074f, 0.080f, 0.090f)));
            navLamps.Add(MakeLamp("Nav_Tail", new Vector3(0f, 1.546f, -5.540f), white, 14f, 2f, new Vector3(0.050f, 0.050f, 0.040f)));
            strobeLamps.Add(MakeLamp("Strobe_L", new Vector3(-6.091f, 2.100f, 1.200f), white, 40f, 25f, new Vector3(0.050f, 0.046f, 0.110f)));
            strobeLamps.Add(MakeLamp("Strobe_R", new Vector3(6.091f, 2.100f, 1.200f), white, 40f, 25f, new Vector3(0.050f, 0.046f, 0.110f)));
            beaconLamps.Add(MakeLamp("Beacon", new Vector3(0f, 3.172f, -5.250f), red, 30f, 12f, new Vector3(0.070f, 0.058f, 0.070f)));

            weather = FindAnyObjectByType<WeatherSystem>();
            BuildGlows();

            // Landing and taxi lights in the front of the cowling (the two lenses on the model).
            landingLight = MakeSpot("LandingLight", new Vector3(-0.085f, 0.979f, 3.86f), new Vector3(5f, 0f, 0f), 34f, 1100f, 40000f);
            landingLens = MakeLamp("LandingLens", new Vector3(-0.085f, 0.979f, 3.829f), white, 0f, 0f, new Vector3(0.094f, 0.054f, 0.082f)).r;
            taxiLight = MakeSpot("TaxiLight", new Vector3(0.085f, 0.979f, 3.86f), new Vector3(9f, 0f, 0f), 70f, 300f, 6000f);
            taxiLens = MakeLamp("TaxiLens", new Vector3(0.085f, 0.979f, 3.829f), white, 0f, 0f, new Vector3(0.094f, 0.054f, 0.082f)).r;

            // Night cabin lighting: a dome spot from the ceiling aimed down at the panel, yokes and pedals (short range and a
            // cone pointing down, so it doesn't spill onto the wings and cowling outside), plus a faint glow behind the glare
            // shield edge that lights the panel face like real post lights.
            var cl = new GameObject("CockpitFlood"); cl.transform.SetParent(transform, false);
            cl.transform.localPosition = new Vector3(0f, 1.88f, 2.00f);
            cl.transform.localRotation = Quaternion.Euler(75f, 0f, 0f);
            cockpitLight = cl.AddComponent<Light>();
            cockpitLight.type = LightType.Spot; cockpitLight.spotAngle = 100f; cockpitLight.innerSpotAngle = 50f;
            cockpitLight.range = 4.0f; cockpitLight.intensity = 3.0f;
            cockpitLight.color = new Color(1f, 0.80f, 0.60f); cockpitLight.shadows = LightShadows.None;
            var pl = new GameObject("PanelLight"); pl.transform.SetParent(cl.transform.parent, false);
            pl.transform.localPosition = new Vector3(0f, 1.45f, 2.22f);
            pl.transform.localRotation = Quaternion.Euler(12f, 0f, 0f);
            panelLight = pl.AddComponent<Light>();
            panelLight.type = LightType.Spot; panelLight.spotAngle = 150f; panelLight.innerSpotAngle = 90f;
            panelLight.range = 2.4f; panelLight.intensity = 1.0f;
            panelLight.color = new Color(1f, 0.72f, 0.52f); panelLight.shadows = LightShadows.None;
        }

        void BuildGlows()
        {
            var shader = Resources.Load<Shader>("A3Shaders/A3NightLights");
            if (!shader) return;
            const int size = 64;
            falloff = new Texture2D(size, size, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float radius = new Vector2(x + 0.5f - size / 2, y + 0.5f - size / 2).magnitude * (2f / size);
                    falloff.SetPixel(x, y, Color.white * Mathf.Pow(Mathf.Clamp01(1f - radius), 4f));
                }
            falloff.Apply(false, true);
            glowMaterial = new Material(shader);
            glowMaterial.SetTexture("_MainTex", falloff);
            glowMaterial.SetFloat("_Size", 1.2f * 2.4f);
            glowMaterial.SetFloat("_DistanceScale", 1f);
            glowQuad = NightLights.Quads(new[] { Vector3.zero }, 6f);
            void Attach(Lamp lamp)
            {
                lamp.glow = NightLights.Create(transform, glowQuad, glowMaterial);
                lamp.glow.transform.localPosition = lamp.r.transform.localPosition;
                lamp.glow.enabled = false;
            }
            foreach (var lamp in navLamps) Attach(lamp);
            foreach (var lamp in beaconLamps) Attach(lamp);
        }

        void OnDestroy()
        {
            if (glowQuad) Destroy(glowQuad);
            if (glowMaterial) Destroy(glowMaterial);
            if (falloff) Destroy(falloff);
        }

        Lamp MakeLamp(string name, Vector3 local, Color c, float range, float intensity, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localPosition = local;
            go.transform.localScale = size * 1.08f;               // just over the model's lens so it covers it
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = lampMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Light l = null;
            if (range > 0f)
            {
                var lg = new GameObject(name + "_Light"); lg.transform.SetParent(go.transform, false);
                l = lg.AddComponent<Light>();
                l.type = LightType.Point; l.color = c; l.range = range; l.intensity = intensity; l.shadows = LightShadows.None;
            }
            var lamp = new Lamp { r = r, l = l, c = c, baseIntensity = intensity };
            SetLamp(lamp, 0f);
            return lamp;
        }

        Light MakeSpot(string name, Vector3 local, Vector3 euler, float angle, float range, float intensity)
        {
            var go = new GameObject(name); go.transform.SetParent(transform, false);
            go.transform.localPosition = local; go.transform.localRotation = Quaternion.Euler(euler);
            var l = go.AddComponent<Light>();
            l.type = LightType.Spot; l.spotAngle = angle; l.innerSpotAngle = angle * 0.6f; l.range = range; l.intensity = intensity;
            l.color = new Color(1f, 0.95f, 0.85f); l.shadows = LightShadows.None;
            return l;
        }

        void SetLamp(Lamp lamp, float k)
        {
            mpb.SetColor(BaseColorId, Color.Lerp(lamp.c * 0.35f + new Color(0.05f, 0.05f, 0.05f), lamp.c, k));
            mpb.SetColor(EmissionId, lamp.c * (k * lampGlow));
            lamp.r.SetPropertyBlock(mpb);
            if (lamp.glow)
            {
                float amount = k * (night ? 1f : (weather ? weather.LightBlend : 0f));
                lamp.glow.enabled = amount > 0.001f;
                if (lamp.glow.enabled)
                {
                    mpb.SetColor(EmissionId, lamp.c * (amount * lampGlow * 0.45f));
                    lamp.glow.SetPropertyBlock(mpb);
                }
            }
            if (lamp.l) { lamp.l.enabled = k > 0.01f; lamp.l.intensity = lamp.baseIntensity * k; }
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (controlsEnabled && kb != null)
            {
                if (kb.lKey.wasPressedThisFrame) landing = !landing;
                if (kb.nKey.wasPressedThisFrame) nav = !nav;
                if (kb.kKey.wasPressedThisFrame) strobe = !strobe;
                if (kb.jKey.wasPressedThisFrame) beacon = !beacon;
            }

            float t = Time.time;
            foreach (var l in navLamps) SetLamp(l, nav ? 1f : 0f);
            float sp = t % 1.3f;                                       // double flash
            bool flash = strobe && (sp < 0.05f || (sp > 0.16f && sp < 0.21f));
            foreach (var l in strobeLamps) SetLamp(l, flash ? 1f : 0f);
            float bp = t % 1.1f;
            float bk = beacon ? Mathf.Clamp01(1f - Mathf.Abs(bp - 0.12f) / 0.12f) : 0f;
            foreach (var l in beaconLamps) SetLamp(l, bk);

            // Full strength at night only. In sunlight a landing lamp hardly shows on the ground.
            float dark = night ? 1f : (weather ? weather.LightBlend : 1f);
            landingLight.enabled = landing && dark > 0.02f; taxiLight.enabled = landingLight.enabled;
            landingLight.intensity = 40000f * dark; taxiLight.intensity = 6000f * dark;
            mpb.SetColor(BaseColorId, landing ? Color.white : new Color(0.55f, 0.56f, 0.58f));
            mpb.SetColor(EmissionId, landing ? Color.white * lampGlow * 1.5f : Color.black);
            landingLens.SetPropertyBlock(mpb); taxiLens.SetPropertyBlock(mpb);
            cockpitLight.enabled = night; panelLight.enabled = night;

            if (parts)
            {
                parts.SetSwitch("Switch_Landing", landing);
                parts.SetSwitch("Switch_Nav", nav);
                parts.SetSwitch("Switch_Strobe", strobe);
                parts.SetSwitch("Switch_Beacon", beacon);
                parts.SetSwitch("Switch_Master", true);
                parts.SetSwitch("Switch_Avionics", true);
            }
        }
    }

    internal static class NightLights
    {
        // Each vertex stores the light centre. The shader expands the corners in view space.
        internal static Mesh Quads(IList<Vector3> points, float diameter)
        {
            var vertices = new Vector3[points.Count * 4];
            var uv = new Vector2[vertices.Length];
            var indices = new int[points.Count * 6];
            for (int i = 0; i < points.Count; i++)
            {
                int v = i * 4, t = i * 6;
                for (int j = 0; j < 4; j++) vertices[v + j] = points[i];
                uv[v] = Vector2.zero; uv[v + 1] = Vector2.right;
                uv[v + 2] = Vector2.one; uv[v + 3] = Vector2.up;
                indices[t] = v; indices[t + 1] = v + 1; indices[t + 2] = v + 2;
                indices[t + 3] = v; indices[t + 4] = v + 2; indices[t + 5] = v + 3;
            }
            var mesh = new Mesh { name = "Night lights", vertices = vertices, uv = uv, triangles = indices };
            var bounds = mesh.bounds;
            bounds.Expand(diameter * 1.5f);
            mesh.bounds = bounds;
            return mesh;
        }

        internal static MeshRenderer Create(Transform parent, Mesh mesh, Material material)
        {
            var go = new GameObject("Night lights");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return renderer;
        }
    }
}
