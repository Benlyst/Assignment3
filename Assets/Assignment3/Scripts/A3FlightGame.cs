using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace A3
{
    // Desktop flight test: walk to the Cessna, press E at the door, board, pick runway / takeoff /
    // weather / time in the setup menu, then either watch the takeoff cutscene or fly it yourself.
    public class A3FlightGame : MonoBehaviour
    {
        [Header("Scene references")]
        public CessnaFlight plane;
        public CessnaParts parts;
        public FlightCamera flightCam;
        public TakeoffCutscene cutscene;
        public LowPolyWorld world;
        public A3UI ui;
        public WeatherSystem weather;
        public CloudField clouds;
        public PlaneLights lights;
        public GameObject playerRoot;          // third-person player (disabled after boarding)
        public Transform playerBody;           // the walking character
        public Material beaconMaterial;        // runway beam

        [Header("Look")]
        [Tooltip("Size of the flyable Cessna (the airport is built 2.4x real size).")]
        public float aircraftScale = 3.6f;
        [Tooltip("Park the flyable Cessna outside on the apron (it's too big for the hangar at this size).")]
        public bool parkOutside = true;

        [Header("Boarding")]
        public float interactDistance = 9f;
        public float doorOpenAngle = 70f;

        public enum State { Walking, Boarding, Setup, Cutscene, Flying, Respawning }
        public State CurrentState { get; private set; }
        public bool Paused { get; private set; }

        public bool Letterbox { get; set; }
        float letterboxK, fadeAlpha;
        Color fadeColor = Color.black;
        bool nearDoor;
        Vector3 hangarPos; float hangarHeading;
        Transform beam;
        readonly List<Behaviour> disabledOnBoard = new List<Behaviour>();

        void Start()
        {
            CurrentState = State.Walking;
            if (flightCam) flightCam.gameObject.SetActive(false);
            // Keep exactly one audio listener while walking: the one on the camera that is actually rendering.
            var mainCam = Camera.main;
            AudioListener keep = mainCam ? mainCam.GetComponent<AudioListener>() : null;
            foreach (var l in FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude))
            {
                if (!l.enabled) continue;
                if (!keep) { keep = l; continue; }
                if (l != keep) l.enabled = false;
            }
            if (plane)
            {
                plane.transform.localScale = Vector3.one * aircraftScale;
                plane.SetCenterOfMass();
                if (parkOutside)
                {
                    var spot = FindParkingSpot(plane.transform.position, plane.transform.eulerAngles.y);
                    spot.y = A3Options.SurfaceY(spot.x, spot.z, plane.GetComponent<Rigidbody>(), plane.transform.position.y) + 0.03f;
                    plane.transform.position = spot;
                }
                if (!GetComponent<AdaptiveCulling>()) gameObject.AddComponent<AdaptiveCulling>();
                if (!GetComponent<A3GlassBlur>()) gameObject.AddComponent<A3GlassBlur>();
                if (!GetComponent<A3Optimizer>()) gameObject.AddComponent<A3Optimizer>();
                var look = GetComponent<A3Look>() ? GetComponent<A3Look>() : gameObject.AddComponent<A3Look>();
                look.plane = plane.transform; look.cam = flightCam ? flightCam.GetComponent<Camera>() : null;
                plane.SetKinematic(true); plane.controlEnabled = false; plane.Crashed += OnCrashed;
                hangarPos = plane.transform.position; hangarHeading = plane.transform.eulerAngles.y;
            }
            if (world) { world.enabled = false; world.controlFog = weather == null; }
            if (clouds) { clouds.focus = plane ? plane.transform : null; }
            if (ui) ui.game = this;
            if (lights) lights.night = A3Options.time == TimeOfDay.Night;
            if (!playerBody && playerRoot) playerBody = playerRoot.transform;
            if (weather) weather.AutoChanged += w => { if (CurrentState == State.Flying) ui.Banner("Weather changing: " + A3Options.WeatherNames[(int)w], 3f); };
            BuildRunwayBeam();
        }

        // Walks out of the hangar door along the plane's heading until there is a clear stretch of apron big enough
        // for the wings plus room to roll forward, and parks the plane in the middle of it.
        Vector3 FindParkingSpot(Vector3 from, float heading)
        {
            var rot = Quaternion.Euler(0, heading, 0); var fwd = rot * Vector3.forward;
            var rb = plane.GetComponent<Rigidbody>();
            float sc = plane.transform.lossyScale.x;
            var half = new Vector3(6.4f * sc, 1.75f * sc, 6.1f * sc);   // v12: taller fin, longer tail      // half wingspan, half height, half length (+ margin)
            int clear = 0;
            for (float d = 0f; d <= 220f; d += 4f)
            {
                var p = from + fwd * d;
                bool hit = false;
                foreach (var col in Physics.OverlapBox(p + Vector3.up * (half.y + 0.7f), half, rot, ~0, QueryTriggerInteraction.Ignore))
                    if (col.attachedRigidbody != rb && !col.transform.IsChildOf(plane.transform)) { hit = true; break; }
                if (hit) { clear = 0; continue; }
                if (++clear >= 5) return from + fwd * (d - 8f);                // 20 m of clear apron: park in the middle
            }
            return from + fwd * (14f * sc);
        }

        void Update()
        {
            var k = Keyboard.current;
            switch (CurrentState)
            {
                case State.Walking:
                    nearDoor = false;
                    if (playerBody && parts)
                    {
                        var hnd = parts.DoorHandleWorld(true);
                        var a = playerBody.position; a.y = 0; hnd.y = 0;
                        nearDoor = Vector3.Distance(a, hnd) < interactDistance;
                    }
                    ui.SetPrompt(nearDoor ? "Press  E  to open the door" : "");
                    ui.SetHint(nearDoor ? "" : "Flight test: walk to the left door of the Cessna on the apron");
                    if (k != null && k.eKey.wasPressedThisFrame && (nearDoor || !playerBody)) BeginBoarding();
                    break;

                case State.Flying:
                    if (k == null) break;
                    if (k.escapeKey.wasPressedThisFrame) SetPaused(!Paused);
                    if (Paused) break;
                    if (k.cKey.wasPressedThisFrame)
                    {
                        flightCam.mode = flightCam.mode == FlightCamera.Mode.Cockpit ? FlightCamera.Mode.Chase : FlightCamera.Mode.Cockpit;
                        flightCam.lookYaw = flightCam.lookPitch = 0f;
                        if (flightCam.mode == FlightCamera.Mode.Chase) flightCam.SnapChase();
                    }
                    if (k.mKey.wasPressedThisFrame)
                    {
                        plane.SetMouseYoke(!plane.mouseYoke);
                        ui.Banner(plane.mouseYoke ? "Mouse yoke on (hold right mouse to look)" : "Keyboard flying (mouse looks around)", 2f);
                    }
                    flightCam.lookNeedsRightMouse = plane.mouseYoke;
                    if (k.rKey.wasPressedThisFrame) ResetInAir();
                    if (k.hKey.wasPressedThisFrame) ui.ToggleHelp();
                    if (k.tabKey.wasPressedThisFrame)
                    {
                        A3Options.autoWeather = false;
                        A3Options.weather = (WeatherKind)(((int)A3Options.weather + 1) % 4);
                        OnOptionsChanged();
                        ui.Banner("Weather: " + A3Options.WeatherNames[(int)A3Options.weather], 2f);
                    }
                    if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame) LockCursor(true);
                    break;
            }
            letterboxK = Mathf.MoveTowards(letterboxK, Letterbox ? 1f : 0f, Time.deltaTime * 1.5f);
            ui.SetLetterbox(letterboxK);
            UpdateBeam();
        }

        static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        // Same as pressing E at the door (used by tests, and later by the VR door handle).
        public void BeginBoarding()
        {
            if (CurrentState == State.Walking) StartCoroutine(Board());
        }

        IEnumerator Board()
        {
            CurrentState = State.Boarding;
            nearDoor = false; ui.SetPrompt(""); ui.SetHint("");

            var boarding = FindAnyObjectByType<A3Extras.PlaneBoarding>();
        if (boarding) yield return boarding.Play(this);
        else
        {
            yield return Animate(1.1f, x => parts.doorLeftDeg = Mathf.SmoothStep(0, doorOpenAngle, x));
            yield return new WaitForSeconds(0.3f);
        }
            yield return Fade(1f, 0.8f, Color.black);

            if (playerRoot) playerRoot.SetActive(false);
            A3UI.EnsureEventSystem();   // the Starter Assets EventSystem lives inside the player we just switched off
            foreach (var c in FindObjectsByType<Camera>(FindObjectsInactive.Exclude))
                if (c.enabled && c.gameObject != flightCam.gameObject) { c.enabled = false; disabledOnBoard.Add(c); }
            foreach (var l in FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude))
                if (l.enabled && l.gameObject != flightCam.gameObject) { l.enabled = false; disabledOnBoard.Add(l); }
            flightCam.gameObject.SetActive(true);
            var ears = flightCam.GetComponents<AudioListener>();          // exactly one listener while flying
            for (int i = 1; i < ears.Length; i++) ears[i].enabled = false;
            if (ears.Length == 0) flightCam.gameObject.AddComponent<AudioListener>();
            else ears[0].enabled = true;
            flightCam.plane = plane.transform;
            flightCam.mode = FlightCamera.Mode.Cockpit;
            flightCam.lookYaw = flightCam.lookPitch = 0f;
            parts.doorLeftDeg = 0f;
            parts.rpm01 = 0f;

            if (world) { world.focus = plane.transform; world.cam = flightCam.Cam; world.enabled = true; }
            if (clouds) { clouds.focus = plane.transform; clouds.viewer = flightCam.transform; }
            if (weather) weather.flightCam = flightCam;

            CurrentState = State.Setup;
            LockCursor(false);
            ui.ShowSetup(true);
            yield return Fade(0f, 0.8f, Color.black);
        }

        // ---------------------------------------------------------------- menu callbacks
        public void OnOptionsChanged()
        {
            if (weather) weather.ApplyOptions();
            if (lights) lights.night = A3Options.time == TimeOfDay.Night;
        }

        public void StartFlightFromMenu()
        {
            if (CurrentState != State.Setup) return;
            ui.ShowSetup(false);
            LockCursor(true);
            StartCoroutine(Depart());
        }

        IEnumerator Depart()
        {
            var rw = A3Options.Runway;
            switch (A3Options.takeoff)
            {
                case TakeoffMode.Cinematic:
                    CurrentState = State.Cutscene;
                    cutscene.SetRunway(rw);
                    yield return cutscene.Play(this);
                    BeginFlying("You have control");
                    break;

                case TakeoffMode.ManualRunway:
                    CurrentState = State.Respawning;
                    yield return Fade(1f, 0.6f, Color.black);
                    plane.PlaceOnGround(rw.start, rw.heading);
                    parts.rpm01 = 0.35f;
                    yield return new WaitForSeconds(0.3f);
                    yield return Fade(0f, 0.8f, Color.black);
                    BeginFlying($"Runway {rw.name}: full throttle (Shift), pull up (S) at 50 kt");
                    break;

                case TakeoffMode.ManualHangar:
                    plane.PlaceOnGround(hangarPos, hangarHeading);
                    parts.rpm01 = 0.35f;
                    BeginFlying($"Taxi to runway {rw.name}: throttle (Shift), steer (Q / E), brake (B)");
                    break;
            }
        }

        void BeginFlying(string message)
        {
            CurrentState = State.Flying;
            flightCam.allowLook = true;
            plane.controlEnabled = true;
            if (lights) lights.controlsEnabled = true;
            ui.ShowHud(true);
            ui.Banner(message, 5f);
            LockCursor(true);
        }

        public void SetPaused(bool p)
        {
            if (CurrentState != State.Flying && p) return;
            Paused = p;
            Time.timeScale = p ? 0f : 1f;
            AudioListener.pause = p;
            ui.ShowPause(p);
            LockCursor(!p);
        }

        public void ResetInAir()
        {
            if (Paused) SetPaused(false);
            if (CurrentState == State.Flying) StartCoroutine(Respawn("Reset", false));
        }

        public void RestartOnRunway()
        {
            if (Paused) SetPaused(false);
            if (CurrentState == State.Flying) StartCoroutine(Respawn("Runway " + A3Options.Runway.name, true));
        }

        public void GoToApproach()
        {
            if (Paused) SetPaused(false);
            if (CurrentState != State.Flying) return;
            StartCoroutine(Approach());
        }

        public void ReplayCutscene()
        {
            if (Paused) SetPaused(false);
            if (CurrentState != State.Flying) return;
            StartCoroutine(Replay());
        }

        IEnumerator Replay()
        {
            CurrentState = State.Cutscene;
            plane.controlEnabled = false;
            ui.ShowHud(false);
            yield return Fade(1f, 0.5f, Color.black);
            plane.SetKinematic(true);
            plane.transform.SetPositionAndRotation(hangarPos, Quaternion.Euler(0, hangarHeading, 0));
            yield return Fade(0f, 0.5f, Color.black);
            cutscene.SetRunway(A3Options.Runway);
            yield return cutscene.Play(this);
            BeginFlying("You have control");
        }

        IEnumerator Approach()
        {
            CurrentState = State.Respawning;
            plane.controlEnabled = false;
            yield return Fade(1f, 0.5f, Color.black);
            var rw = A3Options.Runway;
            var p = rw.start - rw.Forward * 1900f;
            p.y = rw.start.y + 230f;
            plane.PlaceInFlight(p, rw.heading, 75f);
            plane.throttle = 0.4f; plane.flapStep = 1;
            yield return new WaitForSeconds(0.3f);
            yield return Fade(0f, 0.7f, Color.black);
            BeginFlying($"Final approach, runway {rw.name}: flaps (F), slow to 65 kt, aim at the beam");
        }

        void OnCrashed(string why)
        {
            if (CurrentState == State.Flying) StartCoroutine(Respawn(why, false));
        }

        IEnumerator Respawn(string why, bool onRunway)
        {
            CurrentState = State.Respawning;
            plane.controlEnabled = false;
            ui.Banner(why, 2.5f);
            yield return Fade(1f, 0.6f, Color.black);
            if (onRunway)
            {
                plane.PlaceOnGround(A3Options.Runway.start, A3Options.Runway.heading);
                parts.rpm01 = 0.35f;
            }
            else
            {
                var p = plane.transform.position;
                float heading = plane.transform.eulerAngles.y;
                p.y = Mathf.Max(cutscene.cruiseAltitude, (world ? world.HeightAt(p.x, p.z) : 0f) + 250f);   // clear of hills
                plane.PlaceInFlight(p, heading, cutscene.cruiseSpeed);
            }
            yield return new WaitForSeconds(0.3f);
            yield return Fade(0f, 0.8f, Color.black);
            plane.controlEnabled = true;
            CurrentState = State.Flying;
        }

        // ---------------------------------------------------------------- helpers
        public IEnumerator Fade(float target, float duration, Color color)
        {
            fadeColor = color;
            float start = fadeAlpha, t = 0f;
            while (t < duration)
            {
                t += Time.unscaledDeltaTime;
                fadeAlpha = Mathf.Lerp(start, target, Mathf.Clamp01(t / duration));
                ui.SetFade(fadeAlpha, fadeColor);
                yield return null;
            }
            fadeAlpha = target;
            ui.SetFade(fadeAlpha, fadeColor);
        }

        static IEnumerator Animate(float duration, System.Action<float> f)
        {
            float t = 0f;
            while (t < duration) { t += Time.deltaTime; f(Mathf.Clamp01(t / duration)); yield return null; }
        }

        public void Caption(string text) { ui.SetCaption(text); }
        public void Banner(string text, float seconds) { ui.Banner(text, seconds); }

        // A tall light beam over the selected runway threshold, so you can find the airport from far away.
        void BuildRunwayBeam()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "A3 Runway Beam";
            Destroy(go.GetComponent<Collider>());
            go.transform.localScale = new Vector3(5f, 300f, 5f);
            var r = go.GetComponent<Renderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (beaconMaterial) r.sharedMaterial = beaconMaterial;
            beam = go.transform;
            go.SetActive(false);
        }

        void UpdateBeam()
        {
            if (!beam) return;
            bool show = CurrentState == State.Flying && plane && !plane.Grounded &&
                        Vector3.Distance(plane.transform.position, A3Options.Runway.start) > 500f;
            if (beam.gameObject.activeSelf != show) beam.gameObject.SetActive(show);
            if (show) beam.position = A3Options.Runway.start + Vector3.up * 300f;
        }
    }
}
