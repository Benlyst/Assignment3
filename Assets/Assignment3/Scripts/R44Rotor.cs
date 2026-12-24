using System.Collections.Generic;
using UnityEngine;

namespace A3
{
    // How one of the R44's rotors looks at any speed.
    //  - Standing or turning slowly: the real blades. They droop at rest and straighten as the speed stiffens them.
    //  - Faster: the blades are swapped for a disc shaded like a photograph with an open shutter (A3/PropExposure):
    //    first a short smear, then a ghosted fan, then a nearly even disc. The hub and pitch links stay solid.
    // The swap happens while the smear is still about one blade wide, so it doesn't show, and the whole run-down reads
    // as one continuous slowing: disc, fan, blur, single blades, stop.
    public sealed class R44Rotor
    {
        const float SwapRpm = 62f;

        readonly Transform root, hub, blades, disc;
        readonly Vector3 axis;                     // rotor shaft, helicopter-local
        readonly Quaternion hubRest, discFrame;
        readonly float radius, direction, fullRpm;
        readonly float evenFrom, evenTo;           // rpm range over which the fan becomes an even disc
        readonly Mesh bladeMesh, discMesh;
        readonly Material mat;
        readonly Vector3[] rest, bent; readonly float[] weight; readonly Vector3 meshUp;
        float angle, tipNow = float.NaN;
        static readonly int ExposureId = Shader.PropertyToID("_Exposure");

        public float DiscOpacity = 0.055f;
        public float Angle => angle;

        public static R44Rotor Create(Transform root, Transform hub, Vector3 axis, float direction, float fullRpm,
                                      float bladeFrom, Vector4 shape, float evenFrom, float evenTo, Color blade, Color tip, Vector3 bands, float glint)
        {
            var mf = hub ? hub.GetComponent<MeshFilter>() : null;
            var shader = Resources.Load<Shader>("A3Shaders/A3PropExposure");
            if (!mf || !mf.sharedMesh || !mf.sharedMesh.isReadable || !shader || !shader.isSupported)
            {
                Debug.LogWarning("[A3] R44 rotor blur needs Read/Write on Helicopter_R44_A3.fbx (Tools > Assignment 3 > Add R44 Helicopter to Scene sets it)");
                return null;
            }
            return new R44Rotor(root, hub, mf, axis.normalized, direction, fullRpm, bladeFrom, shape, evenFrom, evenTo, shader, blade, tip, bands, glint);
        }

        R44Rotor(Transform root, Transform hub, MeshFilter mf, Vector3 axis, float direction, float fullRpm, float bladeFrom, Vector4 shape,
                 float evenFrom, float evenTo, Shader shader, Color blade, Color tip, Vector3 bands, float glint)
        {
            this.root = root; this.hub = hub; this.axis = axis; this.direction = direction; this.fullRpm = fullRpm;
            this.evenFrom = evenFrom; this.evenTo = evenTo;
            hubRest = Quaternion.Inverse(root.rotation) * hub.rotation;

            // Split the imported rotor into hub and blades by distance from the shaft.
            var src = mf.sharedMesh;
            var v = src.vertices;
            var toRoot = root.worldToLocalMatrix * hub.localToWorldMatrix;
            var hubPos = root.InverseTransformPoint(hub.position);
            var r = new float[v.Length]; Vector3 far = Vector3.zero; float best = 0f;
            for (int i = 0; i < v.Length; i++)
            {
                var p = toRoot.MultiplyPoint3x4(v[i]) - hubPos; p -= axis * Vector3.Dot(p, axis);
                r[i] = p.magnitude; if (r[i] > best) { best = r[i]; far = p; }
            }
            radius = best;
            var hubMesh = Object.Instantiate(src); hubMesh.name = src.name + " hub";
            bladeMesh = Object.Instantiate(src); bladeMesh.name = src.name + " blades"; bladeMesh.MarkDynamic();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                var t = src.GetTriangles(s); var a = new List<int>(); var b = new List<int>();
                for (int i = 0; i < t.Length; i += 3)
                {
                    var list = (r[t[i]] + r[t[i + 1]] + r[t[i + 2]]) / 3f > bladeFrom ? b : a;
                    list.Add(t[i]); list.Add(t[i + 1]); list.Add(t[i + 2]);
                }
                hubMesh.SetTriangles(a, s); bladeMesh.SetTriangles(b, s);
            }
            mf.sharedMesh = hubMesh;
            var hr = hub.GetComponent<MeshRenderer>();
            var bg = new GameObject(hub.name + " blades") { layer = hub.gameObject.layer };
            blades = bg.transform; blades.SetParent(hub, false);
            bg.AddComponent<MeshFilter>().sharedMesh = bladeMesh;
            var br = bg.AddComponent<MeshRenderer>(); br.sharedMaterials = hr.sharedMaterials;

            rest = v; bent = (Vector3[])v.Clone(); weight = new float[v.Length];
            for (int i = 0; i < v.Length; i++) { float k = Mathf.InverseLerp(bladeFrom * 0.8f, radius, r[i]); weight[i] = k * k; }
            meshUp = toRoot.inverse.MultiplyVector(axis);          // one model metre along the shaft, in mesh space

            // Disc: x axis on the first blade, y axis on the shaft; the ring trails behind the direction of rotation.
            var x = far.normalized;
            discFrame = Quaternion.LookRotation(Vector3.Cross(x, axis), axis);
            const int seg = 96, rings = 7;
            var dv = new List<Vector3>(); var du = new List<Vector2>(); var dn = new List<Vector3>(); var dt = new List<int>();
            for (int j = 0; j <= rings; j++)
                for (int i = 0; i <= seg; i++)
                {
                    float u = i / (float)seg, w = j / (float)rings, rr = Mathf.Lerp(shape.x, 1f, w);
                    var q = Quaternion.AngleAxis(-direction * (u * 360f - 90f), Vector3.up) * Vector3.right;
                    float bend = Mathf.InverseLerp(shape.x * 0.8f, 1f, rr);
                    dv.Add(new Vector3(q.x * rr, bend * bend, q.z * rr)); du.Add(new Vector2(u, w)); dn.Add(Vector3.up);
                    if (i < seg && j < rings) { int k = j * (seg + 1) + i; dt.AddRange(new[] { k, k + seg + 1, k + 1, k + 1, k + seg + 1, k + seg + 2 }); }
                }
            discMesh = new Mesh { name = hub.name + " disc" };
            discMesh.SetVertices(dv); discMesh.SetUVs(0, du); discMesh.SetNormals(dn); discMesh.SetTriangles(dt, 0);
            discMesh.bounds = new Bounds(Vector3.zero, new Vector3(2f, 2f, 2f));
            var dg = new GameObject(hub.name + " disc") { layer = hub.gameObject.layer };
            disc = dg.transform; disc.SetParent(root, false); disc.localPosition = hubPos;
            dg.AddComponent<MeshFilter>().sharedMesh = discMesh;
            mat = new Material(shader) { name = "R44 rotor exposure" };
            mat.SetVector("_Shape", shape); mat.SetColor("_BladeColor", blade); mat.SetColor("_TipColor", tip);
            mat.SetVector("_Bands", bands); mat.SetFloat("_Glint", glint);
            var dr = dg.AddComponent<MeshRenderer>(); dr.sharedMaterial = mat;
            dr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; dr.receiveShadows = false;
            dg.SetActive(false);
        }

        // speed01: 1 = flight rpm. tipM: height of the blade tips over the hub plane (negative = drooping), model metres.
        // tilt: the disc leaning with the cyclic.
        public void Tick(float speed01, float tipM, Quaternion tilt, float dt)
        {
            float rpm = fullRpm * Mathf.Max(0f, speed01);
            angle = Mathf.Repeat(angle + direction * rpm * 6f * dt, 360f);
            var spin = Quaternion.AngleAxis(angle, axis);
            hub.rotation = root.rotation * tilt * spin * hubRest;

            bool blur = rpm > SwapRpm;
            if (disc.gameObject.activeSelf != blur) { disc.gameObject.SetActive(blur); blades.gameObject.SetActive(!blur); }
            if (blur)
            {
                float even = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(evenFrom, evenTo, rpm));
                // The exposure lasts at least one displayed frame, so the smears of successive frames join up
                // and the rotor can't appear to stand still or turn backwards.
                float sweep = Mathf.Clamp01(rpm * Mathf.Max(1f / 60f, dt) / 30f);
                disc.localRotation = tilt * (even >= 0.999f ? Quaternion.identity : spin) * discFrame;
                disc.localScale = new Vector3(radius, Mathf.Abs(tipM) < 0.001f ? 0.001f : tipM, radius);
                var sun = RenderSettings.sun;
                mat.SetVector(ExposureId, new Vector4(sweep, even, sun ? Mathf.Clamp01(sun.intensity) : 1f, DiscOpacity));
            }
            else if (float.IsNaN(tipNow) || Mathf.Abs(tipNow - tipM) > 0.004f)
            {
                tipNow = tipM;
                for (int i = 0; i < rest.Length; i++) bent[i] = rest[i] + meshUp * (weight[i] * tipM);
                bladeMesh.vertices = bent; bladeMesh.RecalculateBounds();
            }
        }

        public void Release()
        {
            Object.Destroy(bladeMesh); Object.Destroy(discMesh); Object.Destroy(mat);
        }
    }
}
