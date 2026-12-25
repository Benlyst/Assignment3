using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace A3
{
    // The two training levels: 1 the Cessna 172, 2 the R44 helicopter. Each one is a short list of steps with the next step on the
    // screen, and ends with a "level complete" page. Flying itself is not touched: this only watches what the aircraft do.
    // The pages are in A3UILevels.
    [DefaultExecutionOrder(-40)]
    public class A3Levels : MonoBehaviour
    {
        public class Step
        {
            public string name, vr, pc; public System.Func<A3Levels, bool> done;
            public Step(string n, string v, string p, System.Func<A3Levels, bool> d) { name = n; vr = v; pc = p; done = d; }
        }
        public class Level { public string title, aircraft, picture, about; public Step[] steps; public bool completed; public float seconds; }

        public static A3Levels Instance { get; private set; }
        public static bool MenuOpen { get; private set; }          // the level menu or the "complete" page
        public static bool Active => Instance && Instance.current >= 0;
        public int Current => current; public int StepIndex => step;
        public Level[] levels; public int chosen;

        A3FlightGame game; CessnaFlight plane; R44Flight heli; AudioSource beep;
        int current = -1, step; float began, doneAt; bool busy;
        const float M = A3Options.WorldScale;                       // world units in a metre
        public static bool VR => A3VR.On || Application.platform == RuntimePlatform.Android;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)] static void ResetStatics() { Instance = null; MenuOpen = false; }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() { var g = FindAnyObjectByType<A3FlightGame>(); if (g && !g.GetComponent<A3Levels>()) g.gameObject.AddComponent<A3Levels>(); }

        void Awake()
        {
            Instance = this; game = GetComponent<A3FlightGame>(); plane = game.plane; heli = FindAnyObjectByType<R44Flight>();
            levels = new[]
            {
                new Level { title = "Level 1", aircraft = "Cessna 172", picture = "level_cessna", about = "Take off, climb and land on the runway", steps = new[]
                {
                    new Step("Get in", "Walk to the Cessna. Grab the door handle, or press A", "Walk to the Cessna and press E at the left door", l => l.Seated),
                    new Step("Take off", "Push the throttle all the way in, pull the yoke back at 50 kt", "Full throttle (Shift), pull up (S) at 50 kt", l => l.Flying && !l.plane.Grounded && l.plane.HeightAboveGround > 4f * M),
                    new Step("Climb to 300 ft", "Keep climbing to 300 ft", "Keep climbing to 300 ft", l => l.Flying && A3Options.ToFeet(l.plane.transform.position.y - A3Options.Runway.start.y) > 300f),
                    new Step("Land on a runway", "Turn back and land. Too far away? Menu button, then Final approach", "Turn back and land. Too far away? Esc, then Final approach", l => l.Flying && l.plane.Grounded && l.OnRunway),
                    new Step("Stop", "Throttle back and hold the left trigger until you stop", "Throttle down (Ctrl) and hold B until you stop", l => l.Flying && l.plane.Grounded && l.plane.GroundSpeed < 4f)
                } },
                new Level { title = "Level 2", aircraft = "R44 Helicopter", picture = "level_r44", about = "Lift off, fly out and land on the helipad", steps = new[]
                {
                    new Step("Get in", "Walk to the helicopter. Grab the door, or press A", "Walk to the helicopter and press E", l => l.InHeli),
                    new Step("Lift off", "Wait for 100% rotor, then raise the collective slowly with your left hand", "Wait for 100% rotor, then raise the collective (Shift)", l => l.InHeli && l.heli.HeightAglM > 3f),
                    new Step("Fly 150 m out", "Push the cyclic gently forward and fly 150 m away from the helipad", "Push the cyclic forward (W) and fly 150 m away from the helipad", l => l.InHeli && l.FromPad > 150f),
                    new Step("Fly back", "Turn with the left stick and follow the marker back to the helipad", "Turn (Q / E) and follow the marker back to the helipad", l => l.InHeli && l.FromPad < 40f),
                    new Step("Land on the helipad", "Slow down over the pad and lower the collective until you are down", "Slow down over the pad and lower the collective (Ctrl)", l => l.InHeli && l.heli.Grounded && l.heli.Collective < 0.15f && l.FromPad < 10f)
                } }
            };
        }

        IEnumerator Start()
        {
            var go = new GameObject("A3 Level Sounds"); go.transform.SetParent(transform, false);
            beep = go.AddComponent<AudioSource>(); beep.spatialBlend = 0f; beep.playOnAwake = false; beep.ignoreListenerPause = true;
            yield return null; yield return null;
            OpenMenu();
        }

        bool InHeli => heli && heli.Flying && !heli.InCutscene;
        bool Flying => game.CurrentState == A3FlightGame.State.Flying;
        bool Seated => game.CurrentState == A3FlightGame.State.Setup || game.CurrentState == A3FlightGame.State.Cutscene || Flying;
        float FromPad { get { var d = heli.transform.position - heli.PadPosition; d.y = 0f; return d.magnitude / M; } }
        bool OnRunway
        {
            get
            {
                foreach (var r in A3Options.Runways)
                {
                    var d = plane.transform.position - r.start; float along = Vector3.Dot(d, r.Forward), side = Vector3.Dot(d, Quaternion.Euler(0f, 90f, 0f) * r.Forward);
                    if (along > -40f && along < r.length + 40f && Mathf.Abs(side) < 30f) return true;
                }
                return false;
            }
        }

        // ------------------------------------------------------------------ playing
        void Update()
        {
            // on foot the menu button opens and closes the level menu (in an aircraft it is the pause menu)
            var k = UnityEngine.InputSystem.Keyboard.current;
            if (k != null && k.escapeKey.wasPressedThisFrame && !busy && game.CurrentState == A3FlightGame.State.Walking && !(heli && (heli.Flying || heli.InCutscene)))
            { if (!MenuOpen) OpenMenu(); else if (Active) KeepFlying(); }
            bool show = Active && !MenuOpen && !game.Paused && !busy && doneAt == 0f && game.CurrentState != A3FlightGame.State.Setup
                        && game.CurrentState != A3FlightGame.State.Boarding && game.CurrentState != A3FlightGame.State.Cutscene && !(heli && heli.InCutscene);
            if (!Active || busy || MenuOpen || game.Paused) { game.ui.ShowGoal(null, null); return; }
            var l = levels[current];
            if (doneAt > 0f) { game.ui.ShowGoal(null, null); if (Time.time > doneAt) { doneAt = 0f; Open(true); } return; }
            if (l.steps[step].done(this))
            {
                step++;
                if (step >= l.steps.Length)
                {
                    l.completed = true; l.seconds = Time.time - began; doneAt = Time.time + 1.8f;
                    game.ui.Banner(l.title + " complete", 1.8f); Beep(true); return;
                }
                Beep(false);
            }
            var s = l.steps[step];
            if (show) game.ui.ShowGoal($"{l.title.ToUpper()}  \u00B7  STEP {step + 1} OF {l.steps.Length}  \u00B7  {s.name.ToUpper()}", VR ? s.vr : s.pc);
            else game.ui.ShowGoal(null, null);
        }

        void Beep(bool finished)
        {
            var c = finished ? EngineAudio.Own("Airport_Chime") : null; if (!c) c = EngineAudio.Clip("UI_Click");
            if (c) beep.PlayOneShot(c, 0.7f);
        }

        // ------------------------------------------------------------------ the pages
        public void OpenMenu() => Open(false);
        void Open(bool complete)
        {
            if (MenuOpen || busy) return;
            if (game.Paused) game.SetPaused(false);
            MenuOpen = true; if (!complete) chosen = Mathf.Max(0, current);
            game.HoldForMenu(true); game.ui.ShowLevels(!complete, complete);
        }
        void Close() { game.ui.ShowLevels(false, false); MenuOpen = false; game.HoldForMenu(false); }

        // Back to flying without choosing anything; from the very first menu this starts the chosen level.
        public void KeepFlying() { if (!Active) { StartLevel(chosen); return; } Close(); if (levels[current].completed) current = -1; }
        public void ToLevelMenu() { game.ui.ShowLevels(true, false); }
        public void StartNext() => StartLevel((Mathf.Max(0, current) + 1) % levels.Length);
        public void StartLevel(int n) { if (!busy) StartCoroutine(Begin(n)); }

        IEnumerator Begin(int n)
        {
            busy = true; chosen = n; Close();
            yield return game.Fade(1f, 0.45f, Color.black);
            // both aircraft back where they belong, you next to the one for this level
            if (heli) heli.ToPad();
            game.ParkAtStart();
            yield return null;
            Vector3 door, side; Rigidbody rb;
            if (n == 1 && heli) { door = heli.DoorWorld; side = heli.transform.right * 13f; rb = heli.GetComponent<Rigidbody>(); }
            else { door = game.parts.DoorHandleWorld(true); side = -plane.transform.right * 14f - plane.transform.forward * 3f; rb = plane.GetComponent<Rigidbody>(); }
            game.PlaceWalker(door + side, door, rb);
            if (A3VR.Instance && A3VR.On) A3VR.Instance.FaceBody();
            current = n; step = 0; doneAt = 0f; began = Time.time;
            yield return new WaitForSeconds(0.25f);
            busy = false;
            yield return game.Fade(0f, 0.6f, Color.black);
            game.ui.Banner(levels[n].title + "\n" + levels[n].aircraft, 2.5f);
        }
    }
}
