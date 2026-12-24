using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace A3
{
    // Adaptive hybrid culling: the settings, the frame-time controller and the live overlay.
    //
    // The culling itself runs where the objects live:
    //  - LowPolyWorld (procedural trees, houses, power poles, cars; drawn with GPU instancing, so Unity can't cull them):
    //      hierarchical frustum culling over a 3-level bounding volume hierarchy (chunk -> 4 quadrants -> 16 cells ->
    //      instances), terrain occlusion culling (rays over the height field, amortised over frames and switched off by
    //      itself when it stops paying off), screen-size culling and screen-space LOD (detail chosen by projected size).
    //  - A3Optimizer (the ~25,000 static Assignment 2 airport objects): screen-size culling with CullingGroups, plus
    //      Unity's GPU occlusion culling (Hi-Z depth pyramid) from the GPU Resident Drawer.
    // The controller watches the frame time and turns one "quality" value (0..1) down when frames are slower than the
    // target and slowly back up when there is headroom; every threshold is interpolated from it.
    //
    // Keys: ` overlay, 1 frustum, 2 terrain occlusion, 3 screen-size culling, 4 screen-space LOD, 5 adaptive controller,
    //       6 GPU occlusion, 7 freeze culling (fly away to see what was culled), 8 target fps.
    public class AdaptiveCulling : MonoBehaviour
    {
        public static AdaptiveCulling Instance { get; private set; }

        [Header("Techniques")]
        public bool frustum = true;
        public bool terrainOcclusion = true;
        public bool sizeCulling = true;
        public bool screenSpaceLod = true;
        public bool adaptive = true;
        public bool freeze;

        [Header("Adaptive controller")]
        public float targetFps = 90f;                     // VR headsets want 72-90 Hz
        [Range(0f, 1f)] public float quality = 1f;
        static readonly float[] targets = { 60f, 72f, 90f, 120f, 144f, 240f };

        [Header("Thresholds at quality 0 (x) and quality 1 (y)")]
        public Vector2 worldCullPx = new Vector2(6f, 1.5f);      // models smaller than this on screen are skipped
        public Vector2 lod0Px = new Vector2(420f, 220f);         // detailed LOD only when at least this big
        public Vector2 shadowRange = new Vector2(140f, 300f);    // instanced models cast shadows within this distance
        public Vector2 staticCullPx = new Vector2(8f, 2.5f);     // airport objects smaller than this are hidden

        public float GrassScale => Mathf.InverseLerp(0.4f, 1f, quality);
        public float WorldCullPx => Mathf.Lerp(worldCullPx.x, worldCullPx.y, quality);
        public float Lod0Px => Mathf.Lerp(lod0Px.x, lod0Px.y, quality);
        public float ShadowRange => Mathf.Lerp(shadowRange.x, shadowRange.y, quality / 0.35f);
        // Finish dropping tree shadows before reducing the other models' range.
        internal float treeShadowBase;
        public float TreeShadowRange => quality < 0.4f ? 0f :
            treeShadowBase * Mathf.Lerp(0.4f, 1f, Mathf.InverseLerp(0.4f, 1f, quality));
        public float StaticCullPx => Mathf.Lerp(staticCullPx.x, staticCullPx.y, quality);

        public bool showOverlay;

        // ---- statistics, written by LowPolyWorld and A3Optimizer every frame
        public struct WorldStats
        {
            public int total, frustum, occluded, small, lod0, lod1, impostors, shadowOnly, drawCalls, cellsTested, cellsOccluded, cars, carsCulled;
            public float cpuMs;
        }
        public WorldStats world;
        public bool occlusionSleeping;
        public float occlusionBenefit;                      // share of in-view instances the terrain test removed
        public int staticManaged, staticHidden;

        public float FrameMs => ftEma * 1000f;
        float ftEma = 1f / 60f, adjustTimer;

        // GPU occlusion lives on the URP asset; remember the original and put it back when Play stops
        bool gpuSaved, gpuOriginal;
        static UniversalRenderPipelineAsset Urp => GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        public bool GpuOcclusion
        {
            get { var u = Urp; return u && u.gpuResidentDrawerEnableOcclusionCullingInCameras; }
            set
            {
                var u = Urp; if (!u) return;
                if (!gpuSaved) { gpuSaved = true; gpuOriginal = u.gpuResidentDrawerEnableOcclusionCullingInCameras; }
                if (u.gpuResidentDrawerEnableOcclusionCullingInCameras != value) u.gpuResidentDrawerEnableOcclusionCullingInCameras = value;
            }
        }
        public bool GpuResidentDrawer { get { var u = Urp; return u && u.gpuResidentDrawerMode != GPUResidentDrawerMode.Disabled; } }

        void Awake() { Instance = this; }
        void OnDestroy() { RestoreGpu(); if (Instance == this) Instance = null; }
        void OnApplicationQuit() => RestoreGpu();
        void RestoreGpu() { var u = Urp; if (gpuSaved && u) u.gpuResidentDrawerEnableOcclusionCullingInCameras = gpuOriginal; gpuSaved = false; }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            // one long frame (loading, getting in) is a hiccup, not a slow scene: it may not count for more than two normal ones
            if (dt > 0f && dt < 0.5f) ftEma = Mathf.Lerp(ftEma, A3Quest.On ? Mathf.Min(dt, 2f / Mathf.Max(10f, targetFps)) : dt, 0.08f);

            var k = Keyboard.current;
            if (k != null)
            {
                bool any = true;
                if (k.backquoteKey.wasPressedThisFrame) { showOverlay = !showOverlay; any = false; }
                else if (k.digit1Key.wasPressedThisFrame) frustum = !frustum;
                else if (k.digit2Key.wasPressedThisFrame) terrainOcclusion = !terrainOcclusion;
                else if (k.digit3Key.wasPressedThisFrame) sizeCulling = !sizeCulling;
                else if (k.digit4Key.wasPressedThisFrame) screenSpaceLod = !screenSpaceLod;
                else if (k.digit5Key.wasPressedThisFrame) adaptive = !adaptive;
                else if (k.digit6Key.wasPressedThisFrame) GpuOcclusion = !GpuOcclusion;
                else if (k.digit7Key.wasPressedThisFrame) freeze = !freeze;
                else if (k.digit8Key.wasPressedThisFrame)
                {
                    int i = 0; while (i < targets.Length && targets[i] <= targetFps + 0.5f) i++;
                    targetFps = targets[i % targets.Length];
                }
                else any = false;
                if (any) showOverlay = true;             // a toggle shows the overlay so you can see what changed
            }

            // frame-time controller: drop detail fast when over budget, recover slowly when there is headroom
            if (!adaptive) { quality = 1f; return; }
            adjustTimer -= dt;
            if (adjustTimer > 0f) return;
            adjustTimer = 0.25f;
            float r = ftEma * Mathf.Max(10f, targetFps);   // frame time / budget
            // In a headset a frame that is a little late is shown a whole turn later, so detail must not keep climbing back to
            // the point where it stuttered: when it stays slow for over a second, remember that point and only creep back up over a minute.
            if (A3Quest.On)
            {
                slow = r > 1.06f ? slow + 1 : 0;
                if (slow == 5) ceiling = Mathf.Max(0.3f, quality - 0.05f); else if (slow == 0) ceiling = Mathf.Min(1f, ceiling + 0.003f);
            }
            if (A3Quest.On && slow > 0 && slow < 5) return;                  // wait and see if it stays slow
            if (r > 1.06f) quality -= Mathf.Clamp((r - 1f) * 0.3f, 0.02f, 0.15f);
            else if (r < (A3Quest.On ? 0.93f : 0.85f)) quality += 0.025f;     // the headset waits for its own 72 Hz screen: 0.83 is as fast as it can look
            quality = Mathf.Min(Mathf.Clamp01(quality), ceiling);
        }
        float ceiling = 1f; int slow;

        // ------------------------------------------------------------------ overlay
        GUIStyle style; Texture2D bg;
        void OnGUI()
        {
            if (!showOverlay) return;
            float s = Mathf.Max(0.8f, Screen.height / 1080f);
            if (style == null)
            {
                bg = new Texture2D(1, 1); bg.SetPixel(0, 0, new Color(0.02f, 0.03f, 0.045f, 0.72f)); bg.Apply();
                style = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = false, alignment = TextAnchor.UpperLeft };
                style.normal.textColor = new Color(0.92f, 0.95f, 1f);
            }
            style.fontSize = Mathf.RoundToInt(13 * s);
            style.padding = new RectOffset((int)(12 * s), (int)(12 * s), (int)(10 * s), (int)(10 * s));
            var w = world;
            string On(bool b) => b ? "<color=#7CF29A>ON</color>" : "<color=#FF7A6E>OFF</color>";
            string N(int n) => n.ToString("N0");
            string occ = !terrainOcclusion ? On(false) : occlusionSleeping ? "<color=#E8C46A>paused (no benefit)</color>" : On(true);
            string text =
                $"<b>ADAPTIVE CULLING</b>   <color=#8A97A8>` hides</color>\n" +
                $"frame <b>{FrameMs:0.0} ms</b> ({1000f / Mathf.Max(0.01f, FrameMs):0} fps)   target {targetFps:0} fps <color=#8A97A8>[8]</color>\n" +
                $"[5] adaptive {On(adaptive)}   quality <b>{quality:0.00}</b>\n" +
                $"<color=#8A97A8>— world models (trees, houses, poles) —</color>\n" +
                $"in range {N(w.total)}   cpu {w.cpuMs:0.00} ms   draw calls {w.drawCalls}\n" +
                $"[1] BVH frustum {On(frustum)}   −{N(w.frustum)}\n" +
                $"[2] terrain occlusion {occ}   −{N(w.occluded)}   ({w.cellsOccluded} cells hidden, {w.cellsTested} tested)\n" +
                $"[3] screen size {On(sizeCulling)}   −{N(w.small)}   (< {WorldCullPx:0.0} px)\n" +
                $"[4] screen-space LOD {On(screenSpaceLod)}   LOD0 {N(w.lod0)} · LOD1 {N(w.lod1)} · impostors {N(w.impostors)}   (LOD0 ≥ {Lod0Px:0} px)\n" +
                $"shadow-only {N(w.shadowOnly)}   trees {TreeShadowRange:0} · others {ShadowRange:0}   cars {w.cars} drawn / {w.carsCulled} culled\n" +
                $"<color=#8A97A8>— airport objects (Assignment 2 scene) —</color>\n" +
                $"[3] screen size   hidden {N(staticHidden)} / {N(staticManaged)}   (< {StaticCullPx:0.0} px)\n" +
                $"[6] GPU occlusion (Hi-Z) {On(GpuOcclusion)}   {(GpuResidentDrawer ? "GPU Resident Drawer on" : "<color=#FF7A6E>GPU Resident Drawer off</color>")}\n" +
                $"[7] freeze culling {On(freeze)}";
            var size = style.CalcSize(new GUIContent(text));
            var rect = new Rect(Screen.width - size.x - 16 * s, 70 * s, size.x, size.y);
            GUI.DrawTexture(rect, bg);
            GUI.Label(rect, text, style);
        }
    }
}
