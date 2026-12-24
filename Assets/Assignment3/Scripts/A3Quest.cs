using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace A3
{
    // Light settings for the Quest's own chip, which draws every frame twice (one per eye) at 72 Hz: about 14 ms a frame.
    // Only used on the headset itself (or when switched on for testing); PC and Mac keep the full picture.
    // AdaptiveCulling keeps working on top: it lowers detail when frames get slow and raises it again when there is room.
    public class A3Quest : MonoBehaviour
    {
        public static bool On { get; private set; }
        public static bool ForceTest;                          // editor: preview the headset version
        const int MaxLights = 4; const float LightRange = 160f;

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
        readonly List<Renderer> outside = new List<Renderer>();

        public static void Prepare(A3FlightGame game)
        {
            if (On) return; On = true;
            for (int i = 0; i < QualitySettings.names.Length; i++) if (QualitySettings.names[i] == "Quest") QualitySettings.SetQualityLevel(i, true);
            Application.targetFrameRate = 72;
            Shader.EnableKeyword("_A3_LITE");

            var w = game.world;
            if (w)
            {
                w.minView = 900f; w.maxView = 2300f; w.minDetail = 420f; w.maxDetail = 900f;
                w.collisionRadius = 520f; w.realModelRadius = 260f; w.realTreeDensity = 0.40f; w.maxTreeKinds = 3;
                w.maxLod0Trees = 14; w.treeTriangleBudget = 24000; w.treeShadowDistance = 0f; w.modelShadowRange = 60f; w.treeImpostorDistance = 220f; w.detailLodRange = 80f;
                w.maxCars = 10; w.carRadius = 420f; w.buildBudgetMs = 1.6f; w.buildsPerFrame = 1; w.grassBlades = false;
                var sh = Resources.Load<Shader>("A3Shaders/A3WaterLite");
                if (sh && sh.isSupported) w.waterMaterial = new Material(sh) { name = "A3 water (Quest)" };
            }
            var ac = game.GetComponent<AdaptiveCulling>();
            if (ac)
            {
                ac.targetFps = 60f;        // the screen runs at 72: detail comes back while 72 holds and goes at under 60
                ac.quality = 0.5f; ac.worldCullPx = new Vector2(16f, 6f); ac.lod0Px = new Vector2(1100f, 700f);
                ac.shadowRange = new Vector2(0f, 60f); ac.staticCullPx = new Vector2(26f, 11f);
                ac.GpuOcclusion = false;                       // the depth pyramid costs more here than it saves
            }
            if (game.clouds) game.clouds.radius = 2700f;
        }

        public static void Apply(A3FlightGame game, Camera eye)
        {
            Prepare(game);
            var data = eye.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false; data.antialiasing = AntialiasingMode.None; data.requiresDepthTexture = false; data.requiresColorTexture = false;

            // sharp in the middle, coarser at the edge of the lenses where you can't see it
            var screens = new List<UnityEngine.XR.XRDisplaySubsystem>(); SubsystemManager.GetSubsystems(screens);
            foreach (var d in screens) { d.foveatedRenderingLevel = 0.75f; d.foveatedRenderingFlags = UnityEngine.XR.XRDisplaySubsystem.FoveatedRenderingFlags.None; }

            var q = game.gameObject.AddComponent<A3Quest>(); q.eye = eye; q.game = game; q.heli = FindAnyObjectByType<R44Flight>();
            // rivets and seams on the outside skin: thousands of tiny triangles you can't see from the seat
            foreach (var root in new[] { game.plane ? game.plane.transform : null, q.heli ? q.heli.transform : null })
                if (root) foreach (var r in root.GetComponentsInChildren<Renderer>(true)) if (r.name.Contains("Rivet") || r.name.StartsWith("Detail_")) q.outside.Add(r);
            q.LightAirport();
            Debug.Log("[A3] Quest settings on");
        }

        // ------------------------------------------------------------------ the Assignment 2 airport
        class Swap { public MeshFilter mf; public Mesh near, far; public Vector3 c; public float reach; public bool isFar; }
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
                if (!mf.sharedMesh || !map.TryGetValue(mf.sharedMesh, out var e) || mf.GetComponentInParent<Rigidbody>()) continue;
                var r = mf.GetComponent<Renderer>(); if (!r) continue;
                var b = r.bounds; float size = b.extents.magnitude;
                var s = new Swap { mf = mf, near = e.near ? e.near : e.source, far = e.far, c = b.center, reach = size * 2.2f + 14f, isFar = true };
                mf.sharedMesh = s.far; swaps.Add(s);
            }
        }

        void NearAndFar(Vector3 eyePos)
        {
            for (int i = 0, n = Mathf.Min(120, swaps.Count); i < n; i++)
            {
                var s = swaps[swapAt = (swapAt + 1) % swaps.Count]; if (!s.mf) continue;
                float d = Vector3.Distance(s.c, eyePos); bool far = d > s.reach * (s.isFar ? 1f : 1.15f);
                if (far != s.isFar) { s.isFar = far; s.mf.sharedMesh = far ? s.far : s.near; }
            }
        }

        void Update()
        {
            NearAndFar(eye.transform.position);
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
                bool seated = heli && heli.Flying || game.CurrentState != A3FlightGame.State.Walking;
                foreach (var r in outside) if (r) r.enabled = !seated && (r.bounds.center - p).sqrMagnitude < 60f * 60f;
            }
        }
    }
}
