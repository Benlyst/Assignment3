using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace A3
{
    // Makes the flight test look better: glossy paint and glass on the Cessnas, a reflection probe that
    // follows the flyable plane (paint and windows reflect the sky and ground), and a clean, punchy
    // post-processing stack (ACES tonemapping, grading, bloom; no film grain or chromatic aberration).
    public class A3Look : MonoBehaviour
    {
        public Transform plane;
        public Camera cam;
        public float paintSmoothness = 0.82f;
        [Tooltip("Paint is drawn this much darker than the model colours: real white paint is never pure white in sunlight.")]
        [Range(0.5f, 1f)] public float whiteShade = 0.84f;
        [Range(0.5f, 1f)] public float colourShade = 0.76f;

        ReflectionProbe probe;
        float probeTimer; int probeId = -1;
        readonly Dictionary<Material, Material> swapped = new Dictionary<Material, Material>();
        internal const int GlassLayer = 30;
        Material whitePaint, unusedSlot;

        void Start()
        {
            BuildPost();
            TunePlanes();
            var world = FindAnyObjectByType<LowPolyWorld>(FindObjectsInactive.Include);
            if (world) world.DressBareTerrains();
            if (plane)
            {
                if (!plane.GetComponent<WingtipVapour>()) plane.gameObject.AddComponent<WingtipVapour>();
                var pg = new GameObject("A3 Reflection Probe");
                pg.transform.SetParent(transform, false);
                pg.transform.position = plane.position + Vector3.up * ProbeHeight;
                probe = pg.AddComponent<ReflectionProbe>();
                probe.mode = ReflectionProbeMode.Realtime;
                probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
                probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
                probe.resolution = 128;
                probe.size = Vector3.one * 60000f;     // everything in view: its edge showed as a line across the water
                probe.importance = 10;
                probe.nearClipPlane = 40f;     // skip the aircraft itself; the ground is always further down than this
                probe.farClipPlane = 3000f;
                probe.hdr = true;
            }
        }

        void Update()
        {
            if (cam && cam.isActiveAndEnabled)
            {
                var d = cam.GetUniversalAdditionalCameraData();
                if (d && !d.renderPostProcessing) d.renderPostProcessing = true;
            }
            aaTimer -= Time.unscaledDeltaTime;
            if (aaTimer <= 0f) { aaTimer = 0.5f; SmoothEdges(); }
            if (probe)
            {
                probeTimer -= Time.deltaTime;
                if (probeTimer <= 0f && (probeId < 0 || probe.IsFinishedRendering(probeId))) { probeTimer = A3Quest.On ? 8f : 3f; PlaceProbe(); probeId = probe.RenderProbe(); }   // every 3 s: re-rendering the world 5x a second was costly
            }
        }

        // Anti-aliasing: 4x MSAA (set in the URP asset) smooths the outlines of meshes, SMAA on top of it catches what MSAA
        // can't see: cut-out leaves, shiny edges and shader detail. TAA is left out on purpose. It can't be combined with
        // MSAA, and it smears spinning rotors and fast scenery. SMAA is skipped in a headset, where MSAA alone is the norm.
        float aaTimer;
        const float ProbeHeight = 45f;
        // Above whoever is looking, so the water reflects the sky and hills over there and not the hangar next to a parked plane.
        void PlaceProbe()
        {
            var c = cam && cam.isActiveAndEnabled ? cam : Camera.main;
            if (c) probe.transform.position = c.transform.position + Vector3.up * ProbeHeight;
        }

        void SmoothEdges()
        {
            foreach (var c in Camera.allCameras)
            {
                if (c.targetTexture || c.cameraType != CameraType.Game) continue;
                var d = c.GetUniversalAdditionalCameraData(); if (!d) continue;
                var want = c.stereoEnabled || A3Quest.On ? AntialiasingMode.None : AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                if (d.antialiasing != want) { d.antialiasing = want; d.antialiasingQuality = AntialiasingQuality.High; }
                c.allowMSAA = true;
            }
        }

        [System.NonSerialized] public VolumeProfile postProfile;
        ColorAdjustments grading;
        WhiteBalance balance;

        float exposure;
        // Headset: colours, contrast and tone as on the computer. The dark corners stay off: they look like
        // dirty lenses.
        internal void QuestPost()
        {
            exposure = 0.42f; grading.saturation.Override(12f); grading.contrast.Override(8f);
            // a soft glow around lamps, lit windows and the sun, blurred at a quarter of the size
            if (postProfile.TryGet<Bloom>(out var b)) { b.intensity.Override(0.4f); b.threshold.Override(1.5f); b.scatter.Override(0.6f); b.highQualityFiltering.Override(false); b.downscale.Override(BloomDownscaleMode.Quarter); b.maxIterations.Override(4); }
            if (postProfile.TryGet<Vignette>(out var v)) v.active = false;
            if (postProfile.TryGet<ChromaticAberration>(out var c)) c.active = false; if (postProfile.TryGet<FilmGrain>(out var g)) g.active = false; if (postProfile.TryGet<PaniniProjection>(out var p)) p.active = false;
        }

        internal void ApplyLighting(float dusk, float night)
        {
            grading.postExposure.value = exposure - 0.35f * (1f - dusk - night) - 0.2f * dusk - 0.1f * night;
            balance.temperature.value = 15f * dusk;
        }

        void BuildPost()
        {
            var go = new GameObject("A3 Post Processing");
            go.transform.SetParent(transform, false);
            var vol = go.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 50;
            var prof = postProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            vol.profile = prof;
            prof.Add<Tonemapping>(false).mode.Override(TonemappingMode.ACES);
            grading = prof.Add<ColorAdjustments>(false);
            grading.postExposure.Override(-0.35f); grading.contrast.Override(12f); grading.saturation.Override(4f);
            balance = prof.Add<WhiteBalance>(false);
            balance.temperature.Override(0f); balance.tint.Override(2f);
            var game = GetComponent<A3FlightGame>();
            if (game && game.weather) game.weather.look = this;
            var smh = prof.Add<ShadowsMidtonesHighlights>(false);
            smh.shadows.Override(new Vector4(0.94f, 0.97f, 1.07f, -0.02f));           // cool, slightly deeper shadows
            smh.highlights.Override(new Vector4(1.05f, 1.0f, 0.94f, 0f));             // warm highlights
            var bl = prof.Add<Bloom>(false);
            bl.intensity.Override(0.5f); bl.threshold.Override(1.6f); bl.scatter.Override(0.65f);
            var vg = prof.Add<Vignette>(false);
            vg.intensity.Override(0.28f); vg.smoothness.Override(0.45f);
            prof.Add<ChromaticAberration>(false).intensity.Override(0f);
            prof.Add<FilmGrain>(false).intensity.Override(0f);
            prof.Add<PaniniProjection>(false).distance.Override(0f);
        }

        // Glossy paint and glass on every Cessna; parts the model left without a material get white paint.
        void TunePlanes()
        {
            foreach (var root in FindObjectsByType<Transform>(FindObjectsInactive.Include))
            {
                if (!root.name.StartsWith("Cessna_172_A3")) continue;
                if (root.parent && root.parent.name.StartsWith("Cessna_172_A3")) continue;
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var mats = r.sharedMaterials;
                    bool changed = false;
                    int glassCount = 0;
                    for (int i = 0; i < mats.Length; i++)
                    {
                        var m = mats[i];
                        if (!m) continue;
                        if (m.name.Replace(" (Instance)", "") == "Material.003") glassCount++;
                        var swap = Swap(m);
                        if (swap != m) { mats[i] = swap; changed = true; }
                    }
                    if (glassCount > 0) SeparateGlass(r, mats, glassCount);
                    if (changed) r.sharedMaterials = mats;
                }
            }
        }

        void SeparateGlass(MeshRenderer source, Material[] mats, int glassCount)
        {
            bool allGlass = glassCount == mats.Length;
            if (allGlass && source.GetComponentsInChildren<Renderer>(true).Length == 1)
            {
                source.gameObject.layer = GlassLayer;
                source.shadowCastingMode = ShadowCastingMode.Off;
                return;
            }

            var filter = source.GetComponent<MeshFilter>();
            if (!filter || !filter.sharedMesh) return;
            var child = new GameObject("A3 Outer Glass") { layer = GlassLayer };
            child.transform.SetParent(source.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var glass = child.AddComponent<MeshRenderer>();
            glass.enabled = source.enabled;
            glass.shadowCastingMode = ShadowCastingMode.Off;
            glass.reflectionProbeUsage = source.reflectionProbeUsage;
            glass.probeAnchor = source.probeAnchor;
            if (allGlass)
            {
                glass.sharedMaterials = mats;
                source.enabled = false;
                return;
            }

            // Preserve FBX submesh indices without requiring Read/Write on the mesh.
            // Null slots can draw pink, so use a material with its passes disabled.
            if (!unusedSlot)
            {
                unusedSlot = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "A3 Empty Slot" };
                var lightMode = new ShaderTagId("LightMode");
                for (int i = 0; i < unusedSlot.passCount; i++)
                {
                    var tag = unusedSlot.shader.FindPassTagValue(i, lightMode);
                    unusedSlot.SetShaderPassEnabled(tag.name, false);
                }
            }
            var outer = new Material[mats.Length];
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] && mats[i].name == "Material.003 (glass)")
                {
                    outer[i] = mats[i];
                    mats[i] = unusedSlot;
                }
                else outer[i] = unusedSlot;
            }
            glass.sharedMaterials = outer;
        }

        Material Swap(Material m)
        {
            if (swapped.TryGetValue(m, out var done)) return done;
            string n = m.name.Replace(" (Instance)", "");
            Material result = m;
            bool isPaint = n == "paint white" || n == "Material" || n == "Material.002" || n == "Material.005" || n == "Material.006";
            bool unpainted = n == "Lit" || n.StartsWith("Default") || n == "No Name";
            if (unpainted)
            {
                if (!whitePaint)
                {
                    whitePaint = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "A3 White Paint" };
                    whitePaint.SetColor("_BaseColor", new Color(0.93f, 0.94f, 0.95f) * whiteShade);
                    whitePaint.SetFloat("_Smoothness", paintSmoothness);
                    whitePaint.SetFloat("_Metallic", 0.05f);
                }
                result = whitePaint;
            }
            else if (isPaint)
            {
                result = new Material(m) { name = n + " (glossy)" };
                if (result.HasProperty("_BaseColor"))
                {
                    var c = result.GetColor("_BaseColor");
                    float sat = Mathf.Max(c.r, Mathf.Max(c.g, c.b)) - Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                    float k = sat < 0.15f ? whiteShade : colourShade;          // whites a little darker, colours deeper
                    result.SetColor("_BaseColor", new Color(c.r * k, c.g * k, c.b * k, c.a));
                }
                result.SetFloat("_Smoothness", paintSmoothness);
                result.SetFloat("_Metallic", 0.05f);
            }
            else if (n == "Material.003")       // window glass
            {
                var shader = Shader.Find("A3/PlaneGlass");
                if (shader && shader.isSupported) result = new Material(shader);
                else
                {
                    result = new Material(m);
                    if (result.HasProperty("_Smoothness")) result.SetFloat("_Smoothness", 0.97f);
                }
                result.name = n + " (glass)";
            }
            swapped[m] = result;
            return result;
        }
    }
}
