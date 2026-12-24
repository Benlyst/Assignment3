using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace A3
{
    // Settings for the Quest's own chip, which draws every frame twice (one per eye). The game runs at a steady 36 frames a second,
    // half of the screen's 72, so there are 28 ms for each: twice as much detail as at 72. The headset itself still follows your
    // head 72 times a second.
    // Only used on the headset itself (or when switched on for testing); PC and Mac keep the full picture.
    // AdaptiveCulling keeps working on top: it lowers detail when frames get slow and raises it again when there is room.
    public class A3Quest : MonoBehaviour
    {
        public static bool On { get; private set; }
        public static bool ForceTest;                          // editor: preview the headset version
        const int MaxLights = 14; const float LightRange = 340f; public const float Fps = 36f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)] static void ResetStatics()
        {
            On = ForceTest = false; Shader.DisableKeyword("_A3_LITE");
#if UNITY_EDITOR
            ForceTest = UnityEditor.EditorPrefs.GetBool("A3.QuestTest");
#endif
        }
        public static bool Wanted => Application.platform == RuntimePlatform.Android || ForceTest;

        Camera eye; A3FlightGame game; R44Flight heli;
        readonly List<Light> lights = new List<Light>(); readonly Dictionary<Light, int> masks = new Dictionary<Light, int>(); float nextLights, nextScan;
        readonly List<Renderer> outside = new List<Renderer>(); int frames; float nextFps, lastFps;

        public static void Prepare(A3FlightGame game)
        {
            if (On) return; On = true;
            for (int i = 0; i < QualitySettings.names.Length; i++) if (QualitySettings.names[i] == "Quest") QualitySettings.SetQualityLevel(i, true);
            Application.targetFrameRate = Application.platform == RuntimePlatform.Android ? 72 : 36;      // on the headset A3Pace keeps the beat
            game.gameObject.AddComponent<A3Pace>();
            QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable; Texture.SetGlobalAnisotropicFilteringLimits(6, 8);     // ground and runway stay sharp at a flat angle
            Shader.EnableKeyword("_A3_LITE");

            var w = game.world;
            if (w)
            {
                w.minView = 1400f; w.maxView = 4200f; w.minDetail = 750f; w.maxDetail = 1700f;
                w.collisionRadius = 560f; w.realModelRadius = 480f; w.realTreeDensity = 0.55f; w.maxTreeKinds = 6;
                w.maxLod0Trees = 80; w.treeTriangleBudget = 120000; w.treeShadowDistance = 150f; w.modelShadowRange = 230f; w.treeImpostorDistance = 520f; w.detailLodRange = 160f;
                w.maxCars = 28; w.carRadius = 600f; w.buildBudgetMs = 1.8f; w.buildsPerFrame = 1;
                var sh = Resources.Load<Shader>("A3Shaders/A3WaterLite");
                var ripples = w.waterMaterial && w.waterMaterial.HasProperty("_NormalMap") ? w.waterMaterial.GetTexture("_NormalMap") : null;
                if (sh && sh.isSupported) { w.waterMaterial = new Material(sh) { name = "A3 water (Quest)" }; if (ripples) w.waterMaterial.SetTexture("_NormalMap", ripples); }
            }
            // The game adds this one itself, but only after this point. Without the lines below it aims for 90 fps, which the headset
            // can never show, and takes away all detail.
            var ac = game.GetComponent<AdaptiveCulling>(); if (!ac) ac = game.gameObject.AddComponent<AdaptiveCulling>();
            if (ac)
            {
                ac.targetFps = 33f;        // detail comes back while 36 holds and goes when it drops under 31
                ac.quality = 0.7f; ac.worldCullPx = new Vector2(12f, 2f); ac.lod0Px = new Vector2(900f, 300f);
                ac.shadowRange = new Vector2(30f, 230f); ac.staticCullPx = new Vector2(20f, 3.5f);
                ac.GpuOcclusion = false;                       // the depth pyramid costs more here than it saves
            }
            if (game.clouds) game.clouds.radius = 3300f;
        }

        public static void Apply(A3FlightGame game, Camera eye)
        {
            Prepare(game);
            var data = eye.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true; data.antialiasing = AntialiasingMode.None; data.requiresDepthTexture = false; data.requiresColorTexture = false;

            // sharp in the middle, coarser at the edge of the lenses where you can't see it
            var screens = new List<UnityEngine.XR.XRDisplaySubsystem>(); SubsystemManager.GetSubsystems(screens);
            foreach (var d in screens) { d.foveatedRenderingLevel = 0.5f; d.foveatedRenderingFlags = UnityEngine.XR.XRDisplaySubsystem.FoveatedRenderingFlags.None; }
            Power();

            var q = game.gameObject.AddComponent<A3Quest>(); q.eye = eye; q.game = game; q.heli = FindAnyObjectByType<R44Flight>();
            var look = game.GetComponent<A3Look>(); if (look && look.postProfile) look.QuestPost();
            // rivets and seams: the Cessna keeps them (you see the wings and nose from the seat), with lighter rivets; the R44's
            // are only behind and above you, so they show from outside
            foreach (var root in new[] { q.heli ? q.heli.transform : null })
                if (root) foreach (var r in root.GetComponentsInChildren<Renderer>(true)) if (r.name.Contains("Rivet") || r.name.StartsWith("Detail_")) q.outside.Add(r);
            q.LightAirport();
            Debug.Log("[A3] Quest settings on");
        }

        // ------------------------------------------------------------------ the Assignment 2 airport
        class Swap { public MeshFilter mf; public Mesh near, far; public Vector3 c; public float reach; public bool isFar, roof; }
        readonly List<Swap> swaps = new List<Swap>(); int swapAt;
        void LightAirport()
        {
            // 21,000 separate tufts of knee-high grass on the road's middle strip
            int tufts = 0;
            foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude))
                if (t && t.name == "Grass" && t.childCount > 0 && t.parent && t.parent.name.StartsWith("Middle Road Tree")) { tufts += t.childCount; t.gameObject.SetActive(false); }
            var list = Resources.Load<A3LightMeshes>("A3Opt/QuestMeshes"); if (!list) { Debug.LogWarning("[A3] run Tools > Assignment 3 > VR > Set Up Quest 3 Build"); return; }
            var map = new Dictionary<Mesh, A3LightMeshes.Entry>(); foreach (var e in list.entries) if (e.source && e.far) map[e.source] = e;
            foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude))
            {
                if (!mf.sharedMesh || !map.TryGetValue(mf.sharedMesh, out var e)) continue;
                if (mf.GetComponentInParent<Rigidbody>()) { if (mf.name.Contains("Rivet") && e.near) mf.sharedMesh = e.near; continue; }      // the aircraft you fly keep their full models
                var r = mf.GetComponent<Renderer>(); if (!r) continue;
                var b = r.bounds; float size = b.extents.magnitude;
                var s = new Swap { mf = mf, near = e.near ? e.near : e.source, far = e.far, c = b.center, reach = size * 5f + 45f, isFar = true, roof = mf.name.StartsWith("Roof") };
                if (s.roof) s.reach = size * 5f + 18f;            // hundreds of tile panels, and you mostly see them from below or from afar
                mf.sharedMesh = s.far; swaps.Add(s);
            }
        }

        void NearAndFar(Vector3 eyePos)
        {
            for (int i = 0, n = Mathf.Min(120, swaps.Count); i < n; i++)
            {
                var s = swaps[swapAt = (swapAt + 1) % swaps.Count]; if (!s.mf) continue;
                float d = Vector3.Distance(s.c, eyePos); bool far = d > s.reach * (s.isFar ? 1f : 1.15f) || s.roof && A3Doors.Indoors;      // indoors you see the ceiling, not the tiles on top of it
                if (far != s.isFar) { s.isFar = far; s.mf.sharedMesh = far ? s.far : s.near; }
            }
        }

        // Asks the headset for its full speed; without it the chip may clock down in the middle of a flight.
        static void Power()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                bool cpu = UnityEngine.XR.OpenXR.Features.Extensions.PerformanceSettings.XrPerformanceSettingsFeature.SetPerformanceLevelHint(UnityEngine.XR.OpenXR.Features.Extensions.PerformanceSettings.PerformanceDomain.Cpu, UnityEngine.XR.OpenXR.Features.Extensions.PerformanceSettings.PerformanceLevelHint.SustainedHigh);
                bool gpu = UnityEngine.XR.OpenXR.Features.Extensions.PerformanceSettings.XrPerformanceSettingsFeature.SetPerformanceLevelHint(UnityEngine.XR.OpenXR.Features.Extensions.PerformanceSettings.PerformanceDomain.Gpu, UnityEngine.XR.OpenXR.Features.Extensions.PerformanceSettings.PerformanceLevelHint.SustainedHigh);
                Debug.Log($"[A3] full speed: cpu {cpu} gpu {gpu}");
            }
            catch (System.Exception e) { Debug.LogWarning("[A3] full speed: " + e.Message); }
#endif
        }

        // When the headset can't keep up although the scenery is already at its simplest, the picture itself is too big: one step
        // less sharp. Twice at most, because each step costs a short hiccup.
        float low; int steps;
        // Menus have small print up to their edges: draw the whole picture sharp while one is open.
        bool menuWas; readonly List<UnityEngine.XR.XRDisplaySubsystem> displays = new List<UnityEngine.XR.XRDisplaySubsystem>();
        void Edges()
        {
            bool menu = game.Paused || game.CurrentState == A3FlightGame.State.Setup; if (menu == menuWas) return; menuWas = menu;
            SubsystemManager.GetSubsystems(displays); foreach (var d in displays) d.foveatedRenderingLevel = menu ? 0f : 0.5f;
        }

        void Sharpness()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            var ac = AdaptiveCulling.Instance; if (!ac || steps >= 2) return;
            low = ac.quality < 0.12f ? low + Time.unscaledDeltaTime : 0f; if (low < 6f) return;
            low = 0f; steps++; float want = steps == 1 ? 1.1f : 0.95f;
            if (UniversalRenderPipeline.asset) UniversalRenderPipeline.asset.renderScale = want; Debug.Log("[A3] picture size " + want);
#endif
        }

        void Update()
        {
            Sharpness(); Edges();
            NearAndFar(eye.transform.position);
            // the card on the right stick click also tells how it runs
            frames++; float now = Time.unscaledTime;
            if (now > nextFps) { float fps = frames / Mathf.Max(0.01f, now - lastFps); frames = 0; lastFps = now; nextFps = now + 1f; var ac = AdaptiveCulling.Instance; game.ui.SetHelp(A3VR.Help + $"\n<b>{fps:0} fps</b>   detail {(ac ? ac.quality * 100f : 100f):0}%\n" + (A3Sound.Instance ? A3Sound.Instance.Status : "")); }
            // The airport has dozens of lamps. The closest few keep shining, the rest only look lit (their bulbs still glow).
            if (Time.unscaledTime > nextScan)
            {
                nextScan = Time.unscaledTime + 4f; lights.Clear();
                foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Exclude)) if (l.type != LightType.Directional) { lights.Add(l); l.shadows = LightShadows.None; }
            }
            if (Time.unscaledTime > nextLights)
            {
                nextLights = Time.unscaledTime + 0.35f;
                var p = eye.transform.position; float D(Light l) => l ? (l.transform.position - p).sqrMagnitude : float.MaxValue;
                lights.Sort((a, b) => D(a).CompareTo(D(b)));
                int n = 0;
                foreach (var l in lights)
                {
                    if (!l) continue;
                    if (!masks.TryGetValue(l, out int m)) masks[l] = m = l.cullingMask;
                    bool keep = l.enabled && n < MaxLights && D(l) < LightRange * LightRange; if (keep) n++;
                    int want = keep ? m : 0; if (l.cullingMask != want) l.cullingMask = want;
                }
                bool seated = (heli && heli.Flying || game.CurrentState != A3FlightGame.State.Walking) && !(A3VR.Instance && A3VR.Instance.Outside);
                foreach (var r in outside) if (r) r.enabled = !seated && (r.bounds.center - p).sqrMagnitude < 60f * 60f;
            }
        }
    }

    // Keeps the beat at 36: a frame that is ready early waits, so the headset always shows each picture exactly twice. Without it
    // the speed would jump between 72 and 36 all the time, which looks worse than a steady 36.
    [DefaultExecutionOrder(-32000)]
    public class A3Pace : MonoBehaviour
    {
        double last;
        void Update()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            // a little under 28 ms on purpose: the headset rounds up to its next screen refresh by itself
            double due = last + 0.021;
            while (Time.realtimeSinceStartupAsDouble < due - 0.0012) System.Threading.Thread.Sleep(1);
            last = Time.realtimeSinceStartupAsDouble;
#endif
        }
    }
}
