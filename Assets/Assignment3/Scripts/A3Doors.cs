using System.Collections.Generic;
using A3Extras;
using UnityEngine;

namespace A3
{
    // Going inside the training centre. The doors themselves are the partner's (SwingDoor, SlidingDoors); this adds what was missing
    // around them: a text that says which button, more room to stand in front of a door, a floor that carries you, no getting stuck
    // on a moving door, and some light in the rooms. Opening by hand in VR is in A3VR.
    [DefaultExecutionOrder(-50)]
    public class A3Doors : MonoBehaviour
    {
        public static A3Doors Instance { get; private set; }
        public static string Prompt { get; private set; } = "";       // shown by A3FlightGame while walking
        public readonly List<SwingDoor> doors = new List<SwingDoor>();
        readonly Dictionary<SwingDoor, Collider[]> solid = new Dictionary<SwingDoor, Collider[]>();
        readonly HashSet<SwingDoor> passing = new HashSet<SwingDoor>();
        readonly List<Light> bounce = new List<Light>();
        A3FlightGame game; CharacterController body; Bounds inside; bool hasInside, quick, simple; float lod;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)] static void ResetStatics() { Instance = null; Prompt = ""; Indoors = false; SwingDoor.Chosen = null; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() { var g = FindAnyObjectByType<A3FlightGame>(); if (g && !g.GetComponent<A3Doors>()) g.gameObject.AddComponent<A3Doors>(); }

        void Start()
        {
            Instance = this; game = GetComponent<A3FlightGame>();
            foreach (var d in FindObjectsByType<SwingDoor>(FindObjectsInactive.Exclude))
            {
                doors.Add(d);
                var all = new List<Collider>(); bool first = true; var leaf = new Bounds();
                foreach (var p in d.Parts)
                {
                    if (!p) continue;
                    foreach (var c in p.GetComponentsInChildren<Collider>()) all.Add(c);
                    foreach (var r in p.GetComponentsInChildren<Renderer>()) { if (first) leaf = r.bounds; else leaf.Encapsulate(r.bounds); first = false; }
                }
                solid[d] = all.ToArray();
                // you had to stand with your nose on the door before it noticed you: now 1.5 m away is enough, on both sides
                var box = d.GetComponent<BoxCollider>();
                if (box && !first) { var s = box.size; if (leaf.extents.x < leaf.extents.z) s.x = Mathf.Max(s.x, 8f); else s.z = Mathf.Max(s.z, 8f); box.size = s; }
            }
            var house = GameObject.Find("Aircraft Training Center");
            if (!house) return;
            foreach (var r in house.GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.name.Contains("Floor")) continue;
                if (!hasInside) { inside = r.bounds; hasInside = true; } else inside.Encapsulate(r.bounds);
                if (!r.GetComponent<Collider>()) r.gameObject.AddComponent<BoxCollider>();         // you stood a little inside the floor
            }
            if (!hasInside) return;
            inside.max += Vector3.up * 12f;
            // no bright spot of those room lights in the windows
            var dull = new Dictionary<Material, Material>();
            foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
            {
                if (!inside.Intersects(r.bounds) || r.GetComponentInParent<Rigidbody>()) continue;
                var ms = r.sharedMaterials; bool any = false;
                for (int i = 0; i < ms.Length; i++)
                {
                    var m = ms[i]; if (!m || !m.HasProperty("_SpecularHighlights") || !m.HasProperty("_Surface") || m.GetFloat("_Surface") < 0.5f) continue;
                    if (!dull.TryGetValue(m, out var d)) { d = new Material(m) { name = m.name + " (indoors)" }; d.SetFloat("_SpecularHighlights", 0f); d.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); dull[m] = d; }
                    ms[i] = d; any = true;
                }
                if (any) r.sharedMaterials = ms;
            }
            // Daylight that comes in and bounces around. Real-time lights don't bounce, so the rooms were nearly black.
            foreach (var r in house.GetComponentsInChildren<MeshRenderer>())
            {
                if (r.name != "Office Middle Floor" && r.name != "Office Left Floor" && r.name != "Office Right Floor") continue;
                for (int i = 0; i < 2; i++)
                {
                    var b = r.bounds; var go = new GameObject("A3 room light"); go.transform.SetParent(transform, false);
                    go.transform.position = new Vector3(b.center.x, b.max.y + 5.5f, Mathf.Lerp(b.min.z, b.max.z, i == 0 ? 0.27f : 0.73f));
                    var l = go.AddComponent<Light>(); l.type = LightType.Point; l.range = 20f; l.intensity = 0f; l.shadows = LightShadows.None; l.color = new Color(1f, 0.95f, 0.88f); l.enabled = false;
                    bounce.Add(l);
                }
            }
        }

        bool Walking => game.CurrentState == A3FlightGame.State.Walking && game.playerBody;

        void Update()
        {
            Prompt = ""; SwingDoor.Chosen = null;
            if (!Walking) { Lights(false); Outdoors(false); return; }
            if (!body) body = game.playerBody.GetComponent<CharacterController>();
            if (A3VR.On && !quick) { quick = true; foreach (var d in doors) d.SetSeconds(2f); }      // as long as its sound; five seconds is an age with a headset on

            var eye = A3VR.Eye ? A3VR.Eye : Camera.main ? Camera.main.transform : game.playerBody;
            float best = float.MaxValue; bool seen = false;
            foreach (var d in doors)
            {
                if (!d || !d.PlayerNear || !d.UsesKey) continue;
                var to = d.HandlePoint - eye.position; to.y = 0f; var f = eye.forward; f.y = 0f;
                float angle = Vector3.Angle(f, to), score = angle + to.magnitude * 4f;
                if (score < best) { best = score; SwingDoor.Chosen = d; seen = angle < 80f; }
            }
            if (SwingDoor.Chosen && seen && !SwingDoor.Chosen.InHand) Prompt = SwingDoor.Chosen.IsOpen ? "Press  O  to close the door" : "Press  O  to open the door";
            foreach (var d in doors) Pass(d);
            Lights(hasInside && inside.SqrDistance(game.playerBody.position) < 14f * 14f);
            Outdoors(hasInside && inside.Contains(game.playerBody.position + Vector3.up * 2f));
        }

        // Quest: the airport behind the walls is still drawn. While you are indoors its trees may be simple ones; through the dark
        // windows you can't tell, and it takes millions of triangles off the headset.
        public static bool Indoors { get; private set; }
        void Outdoors(bool hidden)
        {
            Indoors = hidden;
            if (!A3Quest.On || hidden == simple) return;
            simple = hidden; if (hidden) { lod = QualitySettings.lodBias; QualitySettings.lodBias = lod * 0.3f; } else QualitySettings.lodBias = lod;
        }
        void OnDisable() { Outdoors(false); }

        // An open or moving door doesn't push you or hold you in a corner.
        void Pass(SwingDoor d)
        {
            if (!d || !body || !body.enabled) return;
            bool ajar = d.Progress > 0.02f;
            if (!ajar && !passing.Contains(d)) return;
            if (!ajar) foreach (var c in solid[d]) if (c && !c.isTrigger && c.bounds.Intersects(body.bounds)) { ajar = true; break; }     // shut, but you are still standing in it
            foreach (var c in solid[d]) if (c && !c.isTrigger) Physics.IgnoreCollision(body, c, ajar);
            if (ajar) passing.Add(d); else passing.Remove(d);
        }

        void Lights(bool on)
        {
            float day = A3Options.time == TimeOfDay.Day ? 1f : A3Options.time == TimeOfDay.Dusk ? 0.8f : 0.6f;      // after dark: the room's own lamps
            if (A3Options.weather != WeatherKind.Clear && A3Options.time == TimeOfDay.Day) day *= 0.75f;
            foreach (var l in bounce)
            {
                float want = on ? 22f * day : 0f;
                l.intensity = Mathf.MoveTowards(l.intensity, want, 30f * Time.deltaTime);
                bool lit = l.intensity > 0.01f; if (l.enabled != lit) l.enabled = lit;
            }
        }
    }
}
