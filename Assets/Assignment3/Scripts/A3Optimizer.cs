using System.Collections.Generic;
using UnityEngine;

namespace A3
{
    // Runtime clean-up of the heavy Assignment 2 airport scene (nothing is changed on disk):
    //  - the training-centre roof: 530 clay-tile panels of 80,640 triangles each are swapped for a simplified
    //    panel (1,774 triangles, same shape), and panels that sit exactly on top of another one are hidden;
    //  - small props (reeds, posts, chairs, fence bits...) stop casting shadows;
    //  - screen-size culling with CullingGroups: objects are sorted into size bands and each band is hidden beyond the
    //    distance where it would be smaller than AdaptiveCulling.StaticCullPx pixels (recomputed when that threshold,
    //    the field of view or the screen height changes, so it follows the adaptive quality). Unity still frustum-culls
    //    everything and the GPU Resident Drawer adds GPU occlusion culling (Hi-Z) on top.
    public class A3Optimizer : MonoBehaviour
    {
        [Header("Screen-size culling: size bands (units); without AdaptiveCulling the fixed distances are used")]
        public float[] cullSizes = { 0.6f, 1.2f, 2.5f, 5f, 10f };
        public float[] cullDistances = { 90f, 170f, 330f, 650f, 1250f };
        float[] liveDistances; float lastPx = -1f, lastK = -1f, retuneTimer; bool lastOn = true;
        [Tooltip("Objects smaller than this don't cast shadows.")]
        public float shadowMinSize = 3f;

        public int RoofPanelsSwapped { get; private set; }
        public int RoofPanelsHidden { get; private set; }
        public int ShadowsTrimmed { get; private set; }
        public int Culled { get; private set; }
        public int Hidden { get; private set; }

        List<Renderer>[] bands;
        CullingGroup[] groups;
        readonly HashSet<Renderer> roof = new HashSet<Renderer>();
        Camera cam;

        void Start()
        {
            SwapRoof();
            bands = new List<Renderer>[cullSizes.Length];
            for (int i = 0; i < bands.Length; i++) bands[i] = new List<Renderer>();
            var all = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            foreach (var r in all)
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || roof.Contains(r) || Skip(r)) continue;   // the roof is one big surface
                var size = r.bounds.size; float s = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
                if (s < shadowMinSize && r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off)
                { r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; ShadowsTrimmed++; }
                if (r.GetComponent<MonoBehaviour>()) continue;            // something scripts it: leave its visibility alone
                for (int i = 0; i < cullSizes.Length; i++) if (s < cullSizes[i]) { bands[i].Add(r); Culled++; break; }
            }
            groups = new CullingGroup[bands.Length];
            liveDistances = new float[bands.Length];
            for (int i = 0; i < bands.Length; i++) { liveDistances[i] = cullDistances[Mathf.Min(i, cullDistances.Length - 1)]; groups[i] = MakeGroup(bands[i], liveDistances[i]); }
            Debug.Log($"[A3] optimiser: roof panels swapped {RoofPanelsSwapped}, duplicates hidden {RoofPanelsHidden}, shadows off on {ShadowsTrimmed} small objects, {Culled} objects distance-culled by size");
        }

        static bool Skip(Renderer r)
        {
            var t = r.transform;
            while (t.parent) t = t.parent;
            // vehicles move: their parts can't sit in the static culling spheres (the R44's cabin vanished once it left the pad)
            return t.name.StartsWith("Cessna_172_A3") || t.GetComponent<Rigidbody>() || t.GetComponentInChildren<R44Flight>(true) || t.GetComponent<LowPolyWorld>() || t.GetComponent<CloudField>() || t.GetComponent<A3FlightGame>();
        }

        void SwapRoof()
        {
            var go = Resources.Load<GameObject>("A3Opt/RoofTilePanel_Low");
            var mf0 = go ? go.GetComponentInChildren<MeshFilter>() : null;
            if (!mf0 || !mf0.sharedMesh) return;
            var low = mf0.sharedMesh;
            var seen = new HashSet<Vector3Int>();
            foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsSortMode.None))
            {
                var m = mf.sharedMesh;
                if (!m || m.vertexCount != 40392 || !mf.name.StartsWith("Roof")) continue;
                mf.sharedMesh = low; RoofPanelsSwapped++;
                var rr = mf.GetComponent<Renderer>(); if (rr) roof.Add(rr);
                var p = mf.transform.position; var e = mf.transform.eulerAngles;
                var key = new Vector3Int(Mathf.RoundToInt(p.x * 50f), Mathf.RoundToInt(p.y * 50f), Mathf.RoundToInt(p.z * 50f) * 7 + Mathf.RoundToInt(e.x) * 131 + Mathf.RoundToInt(e.y));
                if (!seen.Add(key)) { var r = mf.GetComponent<Renderer>(); if (r) { r.enabled = false; RoofPanelsHidden++; } }
            }
        }

        CullingGroup MakeGroup(List<Renderer> list, float distance)
        {
            if (list.Count == 0) return null;
            var spheres = new BoundingSphere[list.Count];
            for (int i = 0; i < list.Count; i++) { var b = list[i].bounds; spheres[i] = new BoundingSphere(b.center, b.extents.magnitude); }
            var g = new CullingGroup();
            g.SetBoundingSpheres(spheres); g.SetBoundingSphereCount(spheres.Length);
            g.SetBoundingDistances(new[] { distance, float.PositiveInfinity });
            g.onStateChanged = ev => { var r = list[ev.index]; if (r && lastOn) { bool v = ev.currentDistance == 0; if (r.enabled != v) { r.enabled = v; Hidden += v ? -1 : 1; } } };
            return g;
        }

        void LateUpdate()
        {
            var c = Camera.main;
            if (!c) { foreach (var cc in Camera.allCameras) if (cc.isActiveAndEnabled && cc.targetTexture == null) { c = cc; break; } }
            if (!c || groups == null) return;
            bool newCam = c != cam;
            if (newCam)
            {
                cam = c;
                foreach (var g in groups) if (g != null) { g.targetCamera = cam; g.SetDistanceReferencePoint(cam.transform); }
            }
            // follow the adaptive threshold (screen-size culling) a few times a second
            var ac = AdaptiveCulling.Instance;
            bool on = !ac || ac.sizeCulling;
            retuneTimer -= Time.unscaledDeltaTime;
            if (!newCam && on == lastOn && retuneTimer > 0f) { Report(ac); return; }
            retuneTimer = 0.4f;
            float k = cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
            float px = ac ? ac.StaticCullPx : -1f;
            bool retune = ac && (Mathf.Abs(px - lastPx) > lastPx * 0.05f || Mathf.Abs(k - lastK) > lastK * 0.05f);
            if (on != lastOn)
            {
                lastOn = on;
                if (!on) { foreach (var band in bands) foreach (var r in band) if (r) r.enabled = true; Hidden = 0; Report(ac); return; }
                newCam = true;
            }
            if (!on) { Report(ac); return; }
            if (retune)
            {
                lastPx = px; lastK = k;
                for (int i = 0; i < groups.Length; i++)
                {
                    liveDistances[i] = cullSizes[i] * k / Mathf.Max(0.5f, px);          // distance at which the band's biggest object is px pixels
                    groups[i]?.SetBoundingDistances(new[] { liveDistances[i], float.PositiveInfinity });
                }
            }
            if (newCam || retune) { Hidden = 0; for (int i = 0; i < groups.Length; i++) Apply(bands[i], liveDistances[i]); }
            Report(ac);
        }

        void Report(AdaptiveCulling ac)
        {
            if (!ac) return;
            ac.staticManaged = Culled; ac.staticHidden = Hidden;
        }

        void Apply(List<Renderer> list, float d)
        {
            var p = cam.transform.position;
            foreach (var r in list)
            {
                if (!r) continue;
                bool v = (r.bounds.center - p).sqrMagnitude < d * d;
                r.enabled = v; if (!v) Hidden++;
            }
        }

        void OnDestroy()
        {
            if (groups != null) foreach (var g in groups) g?.Dispose();
        }
    }
}
