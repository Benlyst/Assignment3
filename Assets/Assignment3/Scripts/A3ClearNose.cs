using System.Collections.Generic;
using UnityEngine;

namespace A3
{
    // From the pilot's seat you look over the gauges, under the lower edge of the windshield, straight at the inside of the solid
    // nose cover. It sits at eye height and hides the runway on landing. In the cockpit view that part of the nose is left out
    // and a faint pane shows where it is; from outside the aircraft is complete.
    // The cut models are made by Tools > Assignment 3 > Cessna: Clear Nose (needed again only when the Cessna model changes).
    [DefaultExecutionOrder(320)]     // after the camera (and the headset) chose the view
    public class A3ClearNose : MonoBehaviour
    {
        A3FlightGame game; A3ClearNoseMeshes data; bool clear, ready;
        readonly List<(MeshFilter f, Mesh full, Mesh cut)> parts = new List<(MeshFilter, Mesh, Mesh)>(); GameObject extra;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() { var g = FindAnyObjectByType<A3FlightGame>(); if (g && g.plane && !g.GetComponent<A3ClearNose>()) g.gameObject.AddComponent<A3ClearNose>(); }

        void Start() { game = GetComponent<A3FlightGame>(); data = Resources.Load<A3ClearNoseMeshes>("A3Opt/ClearNose"); if (!data) enabled = false; }

        void LateUpdate()
        {
            var fc = game.flightCam;
            bool want = fc && fc.isActiveAndEnabled && fc.mode == FlightCamera.Mode.Cockpit && fc.plane == game.plane.transform;
            if (want == clear) return; clear = want;
            if (!ready) Prepare();
            foreach (var p in parts) if (p.f) p.f.sharedMesh = clear ? p.cut : p.full;
            extra.SetActive(clear);
        }

        // Only now, when the look and headset settings have put their own models and paint on the aircraft.
        void Prepare()
        {
            ready = true; var map = new Dictionary<Mesh, Mesh>(); foreach (var p in data.parts) if (p.full && p.cut) map[p.full] = p.cut;
            Material dark = null;
            foreach (var f in game.plane.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!f.sharedMesh || f.name == "A3 Outer Glass" || !map.TryGetValue(f.sharedMesh, out var cut)) continue;
                parts.Add((f, f.sharedMesh, cut));
                if (f.name == "Fuselage") foreach (var m in f.GetComponent<Renderer>().sharedMaterials) if (m && m.name.StartsWith("Cockpit_Dark")) dark = m;
            }
            extra = new GameObject("A3 Clear Nose"); extra.transform.SetParent(game.plane.transform, false);
            void Add(string n, Mesh m, Material mat)
            {
                if (!m || !mat) return;
                var g = new GameObject(n); g.transform.SetParent(extra.transform, false); g.AddComponent<MeshFilter>().sharedMesh = m;
                var r = g.AddComponent<MeshRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            Add("Deck", data.deck, dark);
            Add("Pane", data.pane, new Material(Shader.Find("Sprites/Default")) { name = "A3 nose pane", color = new Color(0.75f, 0.85f, 0.95f, 0.05f), renderQueue = 2990 });
        }
    }
}
