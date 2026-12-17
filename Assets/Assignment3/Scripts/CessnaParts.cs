using System.Collections.Generic;
using UnityEngine;

namespace A3
{
    // Moves the Cessna's interactive parts: control surfaces, yokes, throttle, flap lever,
    // pedals, propeller, wheels and doors. Whoever is in charge (the flight model, or the
    // cutscene) writes the public values; this script only shows them.
    public class CessnaParts : MonoBehaviour
    {
        [Header("Inputs (-1..1)")]
        public float pitch;      // +1 = nose up (yoke pulled back)
        public float roll;       // +1 = roll right
        public float yaw;        // +1 = rudder right
        [Header("Controls")]
        [Range(0, 1)] public float throttle;
        [Range(0, 30)] public float flapDegrees;
        [Range(0, 1)] public float rpm01;          // propeller speed 0..1
        public float doorLeftDeg, doorRightDeg;    // 0 = closed
        public bool onGround = true;

        [Header("Travel")]
        public float aileronMax = 20f, elevatorMax = 25f, rudderMax = 25f;
        public float yokeTurnMax = 40f, columnTravel = 0.08f;
        public float pedalSwingDeg = 15f;
        public float propMaxDegPerSec = 2600f;
        public float noseSteerMax = 28f;
        public float fowlerTravel = 0.20f;   // how far the flaps run back at full extension (model metres)

        class Part
        {
            public Transform t;
            public Quaternion rot;
            public Vector3 pos;
            public float sign = 1f;
        }

        readonly Dictionary<string, Part> parts = new Dictionary<string, Part>();
        Vector3 lastPos;
        float propAngle;
        [Header("Propeller look")]
        public float propIdleDegPerSec = 300f;
        public float propDriftDegPerSec = 90f;
        public Vector2 propGhostGap = new Vector2(4f, 14f);
        public Vector4 propGhostAlpha = new Vector4(0.45f, 0.28f, 0.16f, 0.08f);
        [Range(0f, 0.12f)] public float propDiscAlpha = 0.10f;

        readonly Transform[] ghosts = new Transform[4];
        readonly List<(Material mat, Color tint, int index)> ghostMaterials = new();
        Transform propDisc;
        Material discMat;
        Mesh discMesh;

        void Awake()
        {
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t != transform && !parts.ContainsKey(t.name))
                    parts[t.name] = new Part { t = t, rot = t.localRotation, pos = t.localPosition };

            // Which way each hinge axis points decides the sign of "trailing edge up".
            SetSign("Aileron_L", Vector3.right); SetSign("Aileron_R", Vector3.right);
            SetSign("Flap_L", Vector3.right); SetSign("Flap_R", Vector3.right);
            SetSign("Elevator", Vector3.right);
            SetSign("Rudder", Vector3.up);
            BuildFlaps();
            BuildPropEffects();
            lastPos = transform.position;
        }

        // Tilt a part about the aircraft's lateral axis through its own origin (+deg = top moves forward).
        void Swing(string n, float deg)
        {
            var p = P(n); if (p == null) return;
            var axis = p.t.parent ? p.t.parent.InverseTransformDirection(transform.right) : Vector3.right;
            p.t.localRotation = Quaternion.AngleAxis(deg, axis) * p.rot;
        }

        void SetSign(string name, Vector3 planeAxis)
        {
            if (!parts.TryGetValue(name, out var p)) return;
            var hingeInPlane = p.rot * Vector3.right;   // part's local X expressed in plane space (parts are children of the root)
            p.sign = Vector3.Dot(hingeInPlane, planeAxis) >= 0 ? 1f : -1f;
        }

        Part P(string n) => parts.TryGetValue(n, out var p) ? p : null;

        // Trailing edge up by 'deg' for a surface hinged along the wing span.
        void TrailingEdgeUp(string n, float deg)
        {
            var p = P(n); if (p == null) return;
            p.t.localRotation = p.rot * Quaternion.AngleAxis(deg * p.sign, Vector3.right);
        }

        // Cessna Fowler flaps: run back along their tracks and down while tilting, opening a slot behind the wing.
        void Fowler(string n)
        {
            var p = P(n); if (p == null) return;
            float k = flapDegrees / 30f;
            p.t.localPosition = p.pos + new Vector3(0f, -0.07f * k, -fowlerTravel * Mathf.Sqrt(k));
            p.t.localRotation = p.rot * Quaternion.AngleAxis(-flapDegrees * p.sign, Vector3.right);
        }

        void BuildPropEffects()
        {
            var hub = P("Propeller")?.t;
            if (!hub) return;
            var spinner = P("Spinner")?.t;
            var blades = hub.GetComponentsInChildren<MeshRenderer>();
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            float radius = 0f;
            foreach (var blade in blades)
            {
                if (!blade.enabled || (spinner && blade.transform.IsChildOf(spinner))) continue;
                var filter = blade.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh) continue;

                // Measure in hub space so imported mesh scale also applies to the disc.
                var toHub = hub.worldToLocalMatrix * blade.transform.localToWorldMatrix;
                var b = filter.sharedMesh.bounds;
                for (int k = 0; k < 8; k++)
                {
                    var corner = new Vector3((k & 1) == 0 ? b.min.x : b.max.x,
                                             (k & 2) == 0 ? b.min.y : b.max.y,
                                             (k & 4) == 0 ? b.min.z : b.max.z);
                    var v = toHub.MultiplyPoint3x4(corner);
                    radius = Mathf.Max(radius, Mathf.Abs(v.x), Mathf.Abs(v.y));
                }

                for (int i = 0; i < ghosts.Length; i++)
                {
                    if (!ghosts[i])
                    {
                        ghosts[i] = new GameObject($"PropGhost {i + 1}").transform;
                        ghosts[i].SetParent(hub, false);
                        ghosts[i].gameObject.SetActive(false);
                    }
                    var copy = CopyBladePath(blade.transform, hub, ghosts[i]);
                    copy.gameObject.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                    var renderer = copy.gameObject.AddComponent<MeshRenderer>();
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                    var slots = blade.sharedMaterials;
                    for (int j = 0; j < slots.Length; j++)
                    {
                        var source = slots[j];
                        if (!source) continue;
                        var mat = TransparentCopy(source, shader);
                        ghostMaterials.Add((mat, source.color, i));
                        slots[j] = mat;
                    }
                    renderer.sharedMaterials = slots;
                }
            }
            if (radius > 0f && ghostMaterials.Count > 0) BuildPropDisc(hub, radius, shader);
        }

        // Mirror transforms only, including any nested tip meshes.
        static Transform CopyBladePath(Transform source, Transform hub, Transform root)
        {
            if (source == hub)
            {
                root.gameObject.layer = hub.gameObject.layer;
                return root;
            }
            var parent = CopyBladePath(source.parent, hub, root);
            var copy = new GameObject("Blade") { layer = source.gameObject.layer }.transform;
            copy.SetParent(parent, false);
            copy.localPosition = source.localPosition;
            copy.localRotation = source.localRotation;
            copy.localScale = source.localScale;
            return copy;
        }

        static Material TransparentCopy(Material source, Shader shader)
        {
            var m = new Material(source);
            if (shader) m.shader = shader;
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.DisableKeyword("_ALPHATEST_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = 3002;
            return m;
        }

        void BuildPropDisc(Transform hub, float rOut, Shader shader)
        {
            float rIn = rOut * 0.10f;
            const int seg = 64;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                v.Add(d * rIn); uv.Add(new Vector2(i / (float)seg, 0f));
                v.Add(d * rOut); uv.Add(new Vector2(i / (float)seg, 1f));
                if (i < seg) { int k = i * 2; tri.AddRange(new[] { k, k + 1, k + 3, k, k + 3, k + 2 }); }
            }
            var m = new Mesh { name = "PropDisc" };
            m.SetVertices(v); m.SetUVs(0, uv); m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds();

            discMesh = m;
            var go = new GameObject("PropDisc") { layer = hub.gameObject.layer };
            propDisc = go.transform;
            propDisc.SetParent(hub, false);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            discMat = TransparentCopy(ghostMaterials[0].mat, shader);
            discMat.mainTexture = null;
            discMat.SetFloat("_Cull", 0f);
            discMat.renderQueue = 3001;
            mr.sharedMaterial = discMat;
            go.SetActive(false);
        }

        void OnDestroy()
        {
            foreach (var ghost in ghostMaterials) Destroy(ghost.mat);
            if (discMat) Destroy(discMat);
            if (discMesh) Destroy(discMesh);
        }

        // Replace the flat flap plates with a proper wing section (rounded nose, thin trailing edge) and add tracks.
        void BuildFlaps()
        {
            foreach (var n in new[] { "Flap_L", "Flap_R" })
            {
                var p = P(n); if (p == null) continue;
                var mf = p.t.GetComponent<MeshFilter>(); if (!mf || !mf.sharedMesh) continue;
                var b = mf.sharedMesh.bounds;
                mf.sharedMesh = FlapMesh(b.min.x, b.max.x, b.max.z, b.min.z, b.center.y + 0.005f);
                // two tracks hanging under the wing, aft of the flap's leading edge
                var mr = p.t.GetComponent<Renderer>();
                for (int i = 0; i < 2; i++)
                {
                    float x = Mathf.Lerp(b.min.x, b.max.x, i == 0 ? 0.22f : 0.78f);
                    var tr = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    tr.name = n + "_Track" + i;
                    Destroy(tr.GetComponent<Collider>());
                    tr.transform.SetParent(transform, false);
                    tr.transform.localPosition = p.pos + new Vector3(x, -0.07f, -0.16f);
                    tr.transform.localRotation = Quaternion.Euler(10f, 0f, 0f);
                    tr.transform.localScale = new Vector3(0.025f, 0.05f, 0.36f);
                    var r = tr.GetComponent<Renderer>();
                    if (mr) r.sharedMaterial = mr.sharedMaterial;
                    var mpb = new MaterialPropertyBlock();
                    mpb.SetColor("_BaseColor", new Color(0.22f, 0.23f, 0.25f));
                    r.SetPropertyBlock(mpb);
                }
            }
        }

        static Mesh FlapMesh(float x0, float x1, float zLE, float zTE, float yc)
        {
            const int N = 8;
            float c = zLE - zTE;
            var top = new List<Vector2>(); var bot = new List<Vector2>();   // (z, y)
            for (int i = 0; i <= N; i++)
            {
                float u = i / (float)N;
                float t = 0.072f * Mathf.Sqrt(Mathf.Clamp01(1f - u)) * (u < 0.12f ? Mathf.Sqrt(Mathf.Max(u, 0.02f) / 0.12f) : 1f) + 0.004f;
                float camber = 0.014f * Mathf.Sin(Mathf.PI * u);
                float z = zLE - u * c;
                top.Add(new Vector2(z, yc + camber + t * 0.55f));
                bot.Add(new Vector2(z, yc + camber - t * 0.45f));
            }
            var loop = new List<Vector2>(top);
            for (int i = N; i >= 0; i--) loop.Add(bot[i]);
            var v = new List<Vector3>(); var tri = new List<int>();
            var mid = new Vector3((x0 + x1) * 0.5f, yc, zLE - c * 0.45f);
            void Face(Vector3 a, Vector3 b2, Vector3 c2, Vector3 d)
            {
                var nn = Vector3.Cross(b2 - a, c2 - a);
                if (Vector3.Dot(nn, (a + c2) * 0.5f - mid) < 0f) { var tmp = b2; b2 = d; d = tmp; }
                int k = v.Count; v.Add(a); v.Add(b2); v.Add(c2); v.Add(d);
                tri.Add(k); tri.Add(k + 1); tri.Add(k + 2); tri.Add(k); tri.Add(k + 2); tri.Add(k + 3);
            }
            for (int i = 0; i < loop.Count - 1; i++)
            {
                var a = loop[i]; var b = loop[i + 1];
                if ((a - b).sqrMagnitude < 1e-8f) continue;
                Face(new Vector3(x0, a.y, a.x), new Vector3(x1, a.y, a.x), new Vector3(x1, b.y, b.x), new Vector3(x0, b.y, b.x));
            }
            // end caps
            foreach (var x in new[] { x0, x1 })
            {
                int start = v.Count;
                foreach (var q in loop) v.Add(new Vector3(x, q.y, q.x));
                var outward = x < mid.x ? Vector3.left : Vector3.right;
                for (int i = 1; i < loop.Count - 1; i++)
                {
                    int a = start, b = start + i, c3 = start + i + 1;
                    if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c3] - v[a]), outward) < 0f) { var tmp = b; b = c3; c3 = tmp; }
                    tri.Add(a); tri.Add(b); tri.Add(c3);
                }
            }
            var m = new Mesh { name = "Flap_Fowler" };
            m.SetVertices(v); m.SetTriangles(tri, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        void Offset(string n, Vector3 d)
        {
            var p = P(n); if (p == null) return;
            p.t.localPosition = p.pos + d;
        }

        void Spin(string n, Vector3 axis, float deg)
        {
            var p = P(n); if (p == null) return;
            p.t.localRotation = p.rot * Quaternion.AngleAxis(deg, axis);
        }

        public Transform Find(string n) => P(n)?.t;

        // Cockpit toggle switches flip up when on.
        public void SetSwitch(string n, bool on)
        {
            var p = P(n); if (p == null) return;
            p.t.localRotation = p.rot * Quaternion.AngleAxis(on ? -28f : 0f, Vector3.right);
        }

        void LateUpdate()
        {
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);

            // Ailerons: roll right = right aileron up, left aileron down.
            TrailingEdgeUp("Aileron_R", roll * aileronMax);
            TrailingEdgeUp("Aileron_L", -roll * aileronMax);
            // Elevator: nose up = trailing edge up.
            TrailingEdgeUp("Elevator", pitch * elevatorMax);
            // Flaps go down.
            Fowler("Flap_L"); Fowler("Flap_R");

            // Rudder: hinge is (nearly) vertical; rudder right = trailing edge to the right.
            var ru = P("Rudder");
            if (ru != null) ru.t.localRotation = ru.rot * Quaternion.AngleAxis(-yaw * rudderMax * ru.sign, Vector3.right);

            // Yokes: pull back for nose up, turn clockwise for right roll.
            Offset("Yoke_L_Column", new Vector3(0, 0, -pitch * columnTravel));
            Offset("Yoke_R_Column", new Vector3(0, 0, -pitch * columnTravel));
            Spin("Yoke_L", Vector3.forward, -roll * yokeTurnMax);
            Spin("Yoke_R", Vector3.forward, -roll * yokeTurnMax);

            // Throttle knob is pushed in at full power.
            Offset("Throttle", new Vector3(0, 0, -(1f - throttle) * 0.06f));
            // Flap lever moves down its slot.
            Offset("Flap_Lever", new Vector3(0, -(flapDegrees / 30f) * 0.07f, 0));

            // Rudder pedals.
            // Rudder pedals swing on the rudder-bar torque tube: right rudder pushes both right pedals forward.
            float ped = yaw * pedalSwingDeg;
            Swing("Pedal_L_Right", ped); Swing("Pedal_R_Right", ped);
            Swing("Pedal_L_Left", -ped); Swing("Pedal_R_Left", -ped);

            // Idle is 35% RPM. Integrate apparent speed so changing throttle never jumps phase.
            float rpm = Mathf.Clamp01(rpm01);
            float spool = Mathf.Pow(Mathf.Clamp01(rpm / 0.35f), 0.85f);
            float rate = spool * Mathf.SmoothStep(propIdleDegPerSec, propDriftDegPerSec,
                                                  Mathf.InverseLerp(0.35f, 1f, rpm));
            propAngle = (propAngle + rate * dt) % 360f;
            Spin("Propeller", Vector3.forward, propAngle);
            Spin("Spinner", Vector3.forward, propAngle);

            float fade = Mathf.SmoothStep(0f, 1f, rpm / 0.15f);
            float gap = Mathf.Lerp(propGhostGap.x, propGhostGap.y, rpm);
            for (int i = 0; i < ghosts.Length; i++)
            {
                var ghost = ghosts[i];
                if (!ghost) continue;
                if (ghost.gameObject.activeSelf != (fade > 0f)) ghost.gameObject.SetActive(fade > 0f);
                ghost.localRotation = Quaternion.AngleAxis(-(i + 1) * gap, Vector3.forward);
            }
            foreach (var slot in ghostMaterials)
            {
                var tint = slot.tint;
                tint.a = fade * propGhostAlpha[slot.index];
                slot.mat.color = tint;
            }
            if (propDisc)
            {
                float alpha = Mathf.SmoothStep(0f, Mathf.Min(propDiscAlpha, 0.12f), Mathf.InverseLerp(0.45f, 1f, rpm));
                if (propDisc.gameObject.activeSelf != (alpha > 0f)) propDisc.gameObject.SetActive(alpha > 0f);
                discMat.color = new Color(0.06f, 0.06f, 0.07f, alpha);
            }

            // Wheels roll with ground speed.
            var delta = transform.position - lastPos; lastPos = transform.position;
            if (onGround)
            {
                float fwd = Vector3.Dot(delta, transform.forward) / transform.lossyScale.z; // metres of the model
                WheelRoll("Wheel_L", fwd, 0.22f); WheelRoll("Wheel_R", fwd, 0.22f); WheelRoll("Wheel_Nose", fwd, 0.17f);
            }
            // Nose wheel is linked to the rudder pedals: wheel and leg turn together.
            float steer = yaw * noseSteerMax;
            var nl = P("Gear_Leg_Nose");
            if (nl != null) nl.t.localRotation = Quaternion.AngleAxis(steer, Vector3.up) * nl.rot;
            var nw = P("Wheel_Nose");
            if (nw != null)
            {
                wheelAngle.TryGetValue("Wheel_Nose", out var na);
                nw.t.localRotation = Quaternion.AngleAxis(steer, Vector3.up) * nw.rot * Quaternion.AngleAxis(na, Vector3.right);
            }

            // Doors swing outward around their front hinge.
            Spin("Door_L", Vector3.up, doorLeftDeg);
            Spin("Door_R", Vector3.up, -doorRightDeg);
        }

        readonly Dictionary<string, float> wheelAngle = new Dictionary<string, float>();
        void WheelRoll(string n, float dist, float radius)
        {
            wheelAngle.TryGetValue(n, out var a);
            a = (a + dist / radius * Mathf.Rad2Deg) % 360f;
            wheelAngle[n] = a;
            Spin(n, Vector3.right, a);
        }

        // Handle position in world space (used for the "press E" prompt).
        public Vector3 DoorHandleWorld(bool left)
        {
            var h = Find(left ? "Door_L_Handle" : "Door_R_Handle");
            return h ? h.GetComponent<Renderer>() ? h.GetComponent<Renderer>().bounds.center : h.position
                     : transform.TransformPoint(new Vector3(left ? -0.62f : 0.62f, 1.25f, 1.42f));
        }
    }
}
