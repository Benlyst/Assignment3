using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace A3
{
    // The small sounds: menu buttons, switches, flap motor, wheels on the ground, brakes, crash, helicopter touchdown and its
    // low rotor horn. Everything is watched from here, so the aircraft scripts don't have to know about it.
    public class A3Cues : MonoBehaviour
    {
        static A3Cues me;
        A3FlightGame game; R44Flight heli; AudioSource shots, ui, flaps, roll, brake, horn;
        // only there when you add the files: R44_Start, Rotor_Brake, Tower_Radio, Airport_Chime
        AudioSource rotorBrake, tower; AudioClip start44, chime; bool engine44, wasFar;
        AudioClip hover, click, knob, crash, touch; float flapWas, nextScan; int lightsWas = -1; bool pausedWas, heliDown = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() { var g = FindAnyObjectByType<A3FlightGame>(); if (g && !g.GetComponent<A3Cues>()) g.gameObject.AddComponent<A3Cues>(); }

        AudioSource Source(Transform t, string loop = null, bool own = false)
        {
            var s = t.gameObject.AddComponent<AudioSource>(); s.playOnAwake = false; s.spatialBlend = 0f; s.dopplerLevel = 0f; s.priority = 40;
            if (loop != null) { s.clip = own ? EngineAudio.Own(loop) : EngineAudio.Clip(loop); s.loop = true; s.volume = 0f; if (s.clip) s.Play(); }
            return s;
        }

        void Start()
        {
            me = this; game = GetComponent<A3FlightGame>(); heli = FindAnyObjectByType<R44Flight>();
            var t = new GameObject("A3 Cues").transform; t.SetParent(transform, false);
            shots = Source(t); ui = Source(t); ui.ignoreListenerPause = true; ui.priority = 10;
            flaps = Source(t, "Flap_Motor"); roll = Source(t, "Ground_Roll"); brake = Source(t, "Brake"); horn = Source(t, "Low_Rotor");
            hover = EngineAudio.Clip("UI_Hover"); click = EngineAudio.Clip("UI_Click"); knob = EngineAudio.Clip("Switch"); crash = EngineAudio.Clip("Crash"); touch = EngineAudio.Clip("Touchdown");
            rotorBrake = Source(t, "Rotor_Brake", true); tower = Source(t, "Tower_Radio", true); start44 = EngineAudio.Own("R44_Start"); chime = EngineAudio.Own("Airport_Chime");
            if (game.plane) game.plane.Crashed += Crashed;
        }
        void OnDestroy() { if (game && game.plane) game.plane.Crashed -= Crashed; if (me == this) me = null; }
        void Crashed(string why) { if (game.CurrentState == A3FlightGame.State.Flying && crash) shots.PlayOneShot(crash, 0.9f); }

        public static void Hover() { if (me && me.hover) me.ui.PlayOneShot(me.hover, 0.5f); }
        public static void Click() { if (me && me.click) me.ui.PlayOneShot(me.click, 0.75f); }

        static void To(AudioSource s, float volume, float perSecond) => s.volume = Mathf.MoveTowards(s.volume, volume, perSecond * Time.deltaTime);

        void Update()
        {
            bool menu = game.CurrentState == A3FlightGame.State.Setup || game.Paused;
            if (game.Paused != pausedWas) { pausedWas = game.Paused; if (pausedWas) Click(); nextScan = 0f; }
            if (Time.unscaledTime > nextScan)
            {
                nextScan = Time.unscaledTime + (menu ? 0.4f : 2f);
                foreach (var b in FindObjectsByType<Button>(FindObjectsInactive.Exclude)) if (!b.GetComponent<A3ButtonSound>()) b.gameObject.AddComponent<A3ButtonSound>();
            }

            var p = game.plane; bool flying = p && game.CurrentState == A3FlightGame.State.Flying && !p.IsKinematic && !(heli && heli.Flying);
            float now = game.parts ? game.parts.flapDegrees : 0f;
            To(flaps, flying && Mathf.Abs(now - flapWas) > 0.0001f && Time.deltaTime > 0f ? 0.5f : 0f, 5f); flapWas = now;
            float kt = flying && p.Grounded ? Mathf.Abs(A3Options.ToKnots(p.GroundSpeed)) : 0f, fast = Mathf.InverseLerp(2f, 60f, kt);
            To(roll, kt > 1f ? Mathf.Lerp(0.12f, 0.8f, fast) : 0f, 4f); roll.pitch = Mathf.Lerp(0.6f, 1.4f, fast);
            To(brake, flying && p.Braking && kt > 3f ? Mathf.Lerp(0.15f, 0.4f, fast) : 0f, 4f); brake.pitch = Mathf.Lerp(0.8f, 1.1f, fast);

            var l = game.lights; int lights = l ? (l.landing ? 1 : 0) | (l.nav ? 2 : 0) | (l.strobe ? 4 : 0) | (l.beacon ? 8 : 0) : 0;
            if (flying && lightsWas >= 0 && lights != lightsWas && knob) shots.PlayOneShot(knob, 0.7f); lightsWas = flying ? lights : -1;

            bool up = heli && heli.Flying && !heli.InCutscene;
            To(horn, up && !heli.Grounded && heli.RotorRpm01 < 0.9f ? 0.45f : 0f, 8f);
            if (up && heli.Grounded && !heliDown && touch) shots.PlayOneShot(touch, 0.7f); heliDown = !up || heli.Grounded;

            bool on = up && heli.EngineOn; if (on && !engine44 && heli.RotorRpm01 < 0.3f && start44) shots.PlayOneShot(start44, 0.8f); engine44 = on;
            To(rotorBrake, up && heli.RotorBrake && heli.RotorRpm01 > 0.02f ? 0.5f : 0f, 4f);
            // the airport: radio within 4 km, a chime when you come back to it from further than 2 km
            var craft = up ? heli.transform : flying ? p.transform : null;
            float km = craft ? Vector3.Distance(craft.position, A3Options.Runway.start) / A3Options.WorldScale / 1000f : 99f;
            To(tower, km < 4f ? 0.22f : 0f, 0.3f);
            if (!craft) wasFar = false; else if (km > 2f) wasFar = true; else if (wasFar && km < 0.9f) { wasFar = false; if (chime) ui.PlayOneShot(chime, 0.6f); }
        }
    }

    // Added to every menu button by itself.
    public class A3ButtonSound : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler
    {
        public void OnPointerEnter(PointerEventData e) => A3Cues.Hover();
        public void OnPointerClick(PointerEventData e) => A3Cues.Click();
    }
}
