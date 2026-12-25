using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace A3
{
    // Flyable Robinson R44 Raven II for the desktop flight test.
    // Walk up to it, press E to board, then:
    //   Collective  Shift / Ctrl (hold)      Cyclic  W S A D (or arrows)      Pedals  Q / E
    //   I engine on / off    B rotor brake (engine off)
    //   C camera    R reset to the pad       X get out (on the ground, collective down); the engine is cut and the
    //   rotor keeps turning by itself until drag stops it
    // The model sits on this object with its nose on +Z; physics runs at world scale (2.4 units = 1 m).
    [RequireComponent(typeof(Rigidbody))]
    [DefaultExecutionOrder(200)]   // after FlightCamera, so the cutscene camera wins
    public class R44Flight : MonoBehaviour
    {
        [Header("Scene")]
        public A3FlightGame game;
        public Transform model;                 // the imported FBX (child)
        public float boardDistance = 14f;       // world units from the cabin

        [Header("Feel")]
        [Tooltip("Rotor thrust at full collective and 100% RPM, as a multiple of the weight.")] public float maxThrustG = 1.65f;
        [Tooltip("Max cyclic pitch / bank the stability system lets you hold (deg).")] public float maxPitchDeg = 22f, maxBankDeg = 30f;
        public float attitudeResponse = 2.6f, yawRateDeg = 55f, yawResponse = 3f;
        [Tooltip("Drag per axis (forward, vertical, sideways).")] public Vector3 dragK = new Vector3(0.0005f, 0.06f, 0.035f);
        [Tooltip("Seconds from standing to flight rpm with the engine driving the rotor.")] public float rotorSpoolSeconds = 9f;
        [Tooltip("Rotor run-down with the engine off: bearing friction and air drag (1/s at full rpm).")] public float rotorFriction = 0.012f, rotorDrag = 0.25f;
        [Header("Cockpit view")]
        [Tooltip("Vertical field of view in the cockpit (the Cessna uses 74).")] public float cockpitFovDeg = 70f;
        public float cockpitPitchDeg = 13f;
        [Tooltip("Cabin fill light by day / at night (multiplier).")] public float cabinFillDay = 1.6f, cabinFillNight = 0.55f;
        [Tooltip("Pilot eye in model units (x right, y up, z forward), right seat.")] public Vector3 cockpitEye = new Vector3(0.30f, 1.62f, -0.06f);

        public bool Flying { get; private set; }
        public float Collective { get; private set; }
        public float RotorRpm01 { get; private set; }
        public float AirspeedKt => A3Options.ToKnots(Vector3.Dot(rb.linearVelocity, transform.forward));
        public float AltitudeFt => A3Options.ToFeet(transform.position.y);
        public float VerticalFpm => A3Options.ToFeet(rb.linearVelocity.y) * 60f;
        public bool Grounded { get; private set; }
        public bool InCutscene { get; private set; }
        public float StickX => stickX;
        public float StickY => stickY;
        public float HeightAglM => heightAboveGround / A3Options.WorldScale;
        public Vector3 PadPosition => padPos;

        Rigidbody rb;
        Vector3 padPos; Quaternion padRot;
        float stickX, stickY, pedal, collectiveTarget, engineOn;
        float heightAboveGround = 999f;
        R44Rotor mainDisc, tailDisc; bool rotorBrake;
        public bool EngineOn => engineOn > 0f;
        FlightCamera.Mode prevMode; float prevChase, prevChaseH, prevFov, prevPitch; Vector3 prevEye; Transform prevTarget;
        Light cabinFill, panelFlood;
        GameObject hiddenPlayer;
        readonly System.Collections.Generic.List<Behaviour> switchedOff = new System.Collections.Generic.List<Behaviour>();

        // animated parts (found by name in the FBX)
        Part cyclic, collectivePilot, collectiveCopilot, pedalsPilot, pedalsCopilot;
        Part nAsi, nAlt100, nAlt1000, nVsi, nMap, nTachE, nTachR, aiDisc, hiCard;

        class Part
        {
            public Transform t; public Quaternion baseLocal; public Vector3 pivotLocal;
            public Part(Transform t, Transform root) { this.t = t; baseLocal = Quaternion.Inverse(root.rotation) * t.rotation; }
            // rotate about an axis given in the helicopter's local frame
            public void Set(Transform root, Vector3 axisLocal, float deg)
            {
                if (!t) return;
                t.rotation = root.rotation * Quaternion.AngleAxis(deg, axisLocal) * baseLocal;
            }
        }

        static Transform Find(Transform r, string n)
        {
            foreach (var t in r.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t;
            return null;
        }

        void Awake()
        {
            rb = GetComponent<Rigidbody>();
            rb.useGravity = false;                       // custom gravity in world units
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.maxAngularVelocity = 6f;
            PrepareCabin();
            if (!GetComponent<R44Audio>()) gameObject.AddComponent<R44Audio>();
        }

        // ------------------------------------------------------------------ cabin: glass, eye point, lights, interior paint
        void PrepareCabin()
        {
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                // the canopy must not throw the whole cabin into shadow (the camera hides it in the cockpit anyway)
                if (r.gameObject.layer == A3Look.GlassLayer || r.name == "Windows")
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                else if (IsInterior(r.name))
                {
                    // interior parts only receive light; their shadows just make the bubble cabin murky
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
                    var mats = r.materials;                                   // instances: only this helicopter
                    foreach (var m in mats) TuneInterior(m);
                    r.materials = mats;
                }
            }
            // eye point from the pilot (right) seat, so it stays right if the model changes
            var seat = Find(transform, "Seat_Pilot");
            var sr = seat ? seat.GetComponent<Renderer>() : null;
            var mf = seat ? seat.GetComponent<MeshFilter>() : null;
            if (sr && mf && mf.sharedMesh)
            {
                var b = LocalBounds(mf);
                cockpitEye = new Vector3(b.center.x * 0.92f, b.min.y + 1.10f, b.max.z - 0.24f);
            }
            cabinFill = MakeLight("CabinFill", LightType.Point, new Vector3(0f, 1.74f, 0.40f), Vector3.zero, 2.0f, 1.1f, new Color(1f, 0.96f, 0.90f));
            panelFlood = MakeLight("PanelFlood", LightType.Spot, cockpitEye + new Vector3(-0.30f, 0.12f, 0.05f), new Vector3(36f, 0f, 0f), 1.9f, 1.4f, new Color(1f, 0.93f, 0.84f));
            panelFlood.spotAngle = 95f; panelFlood.innerSpotAngle = 55f;
        }

        static bool IsInterior(string n) =>
            n.StartsWith("Seat_") || n.StartsWith("Cabin_") || n.StartsWith("Console") || n.StartsWith("Instrument") || n.StartsWith("Gauge")
            || n.StartsWith("Needle") || n.StartsWith("Pedals") || n.StartsWith("Collective") || n == "Cyclic" || n == "Door_Trim"
            || n == "AI_Horizon_Disc" || n == "HI_Compass_Card";

        // Brighten the near-black interior plastics a little and take the mirror shine off them.
        static void TuneInterior(Material m)
        {
            if (!m) return;
            string n = m.name.Replace(" (Instance)", "");
            Color c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : Color.white;
            float lum = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
            if (n.StartsWith("Instruments") || n.StartsWith("R44_Instruments") || n.StartsWith("Needle") || n.StartsWith("Symbol") || n.StartsWith("Chrome") || n.StartsWith("Lens")) return;
            if (lum < 0.09f && m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.Lerp(c, new Color(0.115f, 0.118f, 0.125f), 0.75f));
            if (n.StartsWith("Carpet")) m.SetColor("_BaseColor", new Color(0.16f, 0.165f, 0.17f));
            if (n.StartsWith("Leather")) m.SetColor("_BaseColor", new Color(0.70f, 0.64f, 0.55f));
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", Mathf.Min(m.GetFloat("_Smoothness"), n.StartsWith("Leather") ? 0.38f : 0.30f));
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", Mathf.Min(m.GetFloat("_Metallic"), 0.2f));
            if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 0f);
        }

        Bounds LocalBounds(MeshFilter mf)
        {
            var mb = mf.sharedMesh.bounds; var b = new Bounds(); bool first = true;
            for (int i = 0; i < 8; i++)
            {
                var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = transform.InverseTransformPoint(mf.transform.TransformPoint(c));
                if (first) { b = new Bounds(p, Vector3.zero); first = false; } else b.Encapsulate(p);
            }
            return b;
        }

        Light MakeLight(string n, LightType type, Vector3 local, Vector3 euler, float rangeM, float intensity, Color c)
        {
            var go = new GameObject(n); go.transform.SetParent(transform, false);
            go.transform.localPosition = local; go.transform.localRotation = Quaternion.Euler(euler);
            var l = go.AddComponent<Light>();
            l.type = type; l.range = rangeM * transform.lossyScale.x; l.intensity = intensity; l.color = c;
            l.shadows = LightShadows.None; l.renderMode = LightRenderMode.ForcePixel; l.enabled = false;
            return l;
        }

        // cabin lights only for the person sitting inside
        void UpdateCabinLights()
        {
            if (!cabinFill) return;
            bool inside = Flying && !InCutscene && game && game.flightCam && game.flightCam.mode == FlightCamera.Mode.Cockpit;
            cabinFill.enabled = panelFlood.enabled = inside;
            if (!inside) return;
            var sun = RenderSettings.sun;
            float day = sun ? Mathf.Clamp01(sun.intensity / 1.2f) * Mathf.Clamp01(-sun.transform.forward.y * 3f) : 0.5f;
            float k = Mathf.Lerp(cabinFillNight, cabinFillDay, day);
            cabinFill.intensity = 1.1f * k;
            panelFlood.intensity = 1.4f * k;
            cabinFill.color = Color.Lerp(new Color(1f, 0.80f, 0.60f), new Color(1f, 0.96f, 0.90f), day);
            panelFlood.color = cabinFill.color;
        }

        void Start()
        {
            if (!game) game = FindAnyObjectByType<A3FlightGame>();
            if (!model && transform.childCount > 0) model = transform.GetChild(0);
            padPos = transform.position; padRot = transform.rotation;
            Part P(string n) { var t = Find(transform, n); return t ? new Part(t, transform) : null; }
            cyclic = P("Cyclic");
            // Robinson: main rotor counter-clockwise seen from above, 10.06 m across, 0.254 m chord, 400 rpm; tail rotor 2,400 rpm.
            // Shape = inner radius, chord root / tip over radius (in half turns), start of the yellow tip.
            mainDisc = R44Rotor.Create(transform, Find(transform, "Main_Rotor"), Vector3.up, -1f, 400f, 0.60f,
                new Vector4(0.12f, 0.0168f, 0.0161f, 0.94f), 230f, 620f,
                new Color(0.17f, 0.175f, 0.185f), new Color(0.95f, 0.74f, 0.12f), Vector3.zero, 0.5f);
            tailDisc = R44Rotor.Create(transform, Find(transform, "Tail_Rotor"), Vector3.right, -1f, 2400f, 0.135f,
                new Vector4(0.20f, 0.0442f, 0.0415f, 1.1f), 420f, 1300f,
                new Color(0.05f, 0.05f, 0.055f), new Color(0.05f, 0.05f, 0.055f), new Vector3(0.408f, 0.0592f, 1f), 0.25f);
            if (tailDisc != null) tailDisc.DiscOpacity = 0.20f;
            if (mainDisc != null) mainDisc.DiscOpacity = 0.075f;
            collectivePilot = P("Collective_Pilot"); collectiveCopilot = P("Collective_Copilot");
            pedalsPilot = P("Pedals_Pilot"); pedalsCopilot = P("Pedals_Copilot");
            nAsi = P("Needle_Airspeed"); nAlt100 = P("Needle_Altimeter_100"); nAlt1000 = P("Needle_Altimeter_1000");
            nVsi = P("Needle_VSI"); nMap = P("Needle_ManifoldPressure"); nTachE = P("Needle_Tach_Engine"); nTachR = P("Needle_Tach_Rotor");
            aiDisc = P("AI_Horizon_Disc"); hiCard = P("HI_Compass_Card");
            panelNormal = PanelNormal();
            if (!GetComponent<R44Downwash>()) gameObject.AddComponent<R44Downwash>();
            rb.isKinematic = true;   // parked until boarded
        }

        Vector3 panelNormal = new Vector3(0, 0.31f, 0.95f);
        // The needles are single flat faces: their normal points out of the panel towards the pilots.
        Vector3 PanelNormal()
        {
            var n = nAsi != null ? nAsi.t : null;
            var mf = n ? n.GetComponent<MeshFilter>() : null;
            if (!mf || !mf.sharedMesh || mf.sharedMesh.normals.Length == 0) return new Vector3(0, 0.31f, -0.95f);
            var w = transform.InverseTransformDirection(n.TransformDirection(mf.sharedMesh.normals[0])).normalized;
            var toEye = cockpitEye - transform.InverseTransformPoint(n.position);
            return Vector3.Dot(w, toEye) < 0 ? -w : w;      // make it point at the pilot
        }

        void OnDestroy() { mainDisc?.Release(); tailDisc?.Release(); }

        // ------------------------------------------------------------------ boarding
        Vector3 DoorPoint => transform.TransformPoint(new Vector3(0.9f, 0.6f, 0.0f));
        void Update()
        {
            var k = Keyboard.current; if (k == null) return;
            if (!Flying)
            {
                if (!game || game.CurrentState != A3FlightGame.State.Walking || A3Levels.MenuOpen) return;
                if (k.hKey.wasPressedThisFrame) { Board(); return; }      // shortcut: jump straight into the helicopter
                if (!game.playerBody) return;
                var a = game.playerBody.position; var d = DoorPoint; a.y = d.y = 0;
                if (Vector3.Distance(a, d) < boardDistance * Mathf.Max(1f, transform.lossyScale.x / 2.4f))
                {
                    near = true;
                    if (k.eKey.wasPressedThisFrame) Board();
                }
                else near = false;
                return;
            }
            if (InCutscene || returning) return;
            if (k.escapeKey.wasPressedThisFrame) game.SetPaused(!game.Paused);
            if (game.Paused) return;
            if (k.cKey.wasPressedThisFrame && game.flightCam)
            {
                var fc = game.flightCam;
                fc.mode = fc.mode == FlightCamera.Mode.Cockpit ? FlightCamera.Mode.Chase : FlightCamera.Mode.Cockpit;
                fc.lookYaw = fc.lookPitch = 0f; if (fc.mode == FlightCamera.Mode.Chase) fc.SnapChase();
            }
            if (k.rKey.wasPressedThisFrame) ResetToPad();
            if ((k.xKey.wasPressedThisFrame || k.fKey.wasPressedThisFrame) && Grounded && Collective < 0.15f) { GetOut(); return; }
            if (k.iKey.wasPressedThisFrame) SetEngine(!EngineOn);
            rotorBrake = k.bKey.isPressed && !EngineOn;

            // controls: keyboard cyclic returns to centre, collective holds where you leave it
            float tx = (k.dKey.isPressed || k.rightArrowKey.isPressed ? 1 : 0) - (k.aKey.isPressed || k.leftArrowKey.isPressed ? 1 : 0);
            float ty = (k.wKey.isPressed || k.upArrowKey.isPressed ? 1 : 0) - (k.sKey.isPressed || k.downArrowKey.isPressed ? 1 : 0);
            float tp = (k.eKey.isPressed ? 1 : 0) - (k.qKey.isPressed ? 1 : 0);
            if (tx != 0 || ty != 0) testHold = false;
            if (testHold) { tx = testX; ty = testY; }
            if (externalInput) { tx = extStick.x; ty = extStick.y; tp = extPedal; }
            float follow = (externalInput ? 9f : 3f) * Time.deltaTime;
            stickX = Mathf.MoveTowards(stickX, tx, follow);
            stickY = Mathf.MoveTowards(stickY, ty, follow);
            pedal = Mathf.MoveTowards(pedal, tp, 4f * Time.deltaTime);
            if (k.leftShiftKey.isPressed || k.pageUpKey.isPressed) collectiveTarget += 0.35f * Time.deltaTime;
            if (k.leftCtrlKey.isPressed || k.pageDownKey.isPressed) collectiveTarget -= 0.35f * Time.deltaTime;
            collectiveTarget = Mathf.Clamp01(collectiveTarget);
            Collective = Mathf.MoveTowards(Collective, collectiveTarget, 1.2f * Time.deltaTime);
        }
        bool near;
        // VR: a hand on the door gets you in as well
        public Vector3 DoorWorld => DoorPoint;
        public void GetIn() { if (near && !Flying && game && game.CurrentState == A3FlightGame.State.Walking) Board(); }
        // VR: the hands set these instead of the keyboard
        [System.NonSerialized] public bool externalInput; [System.NonSerialized] public Vector2 extStick; [System.NonSerialized] public float extPedal;
        public bool RotorBrake => rotorBrake;
        public float CollectiveTarget { get => collectiveTarget; set => collectiveTarget = Mathf.Clamp01(value); }

        void LateUpdate()
        {
            if (InCutscene) ApplyCutsceneCamera();
            if (!game || !game.ui) { Animate(); return; }
            if (!Flying && near && !A3Levels.MenuOpen && game.CurrentState == A3FlightGame.State.Walking)
            {
                game.ui.SetPrompt("Press  E  to fly the R44 helicopter");
                game.ui.SetHint("");
            }
            else if (Flying)
            {
                game.ui.SetPrompt("");
                bool parked = !InCutscene && Grounded && Collective < 0.15f && !rb.isKinematic;
                game.ui.SetHint(!parked ? "" : EngineOn ? "I  engine off     X  get out" : RotorRpm01 > 0.02f ? "B  rotor brake     I  engine start     X  get out" : "I  engine start     X  get out");
            }
            else if (game.CurrentState == A3FlightGame.State.Walking)
                game.ui.SetHint(A3Levels.MenuOpen || game.NearDoor || A3Doors.Prompt != "" ? "" : A3Levels.Active ? A3VR.On ? "Left stick walk  \u00B7  right stick turn  \u00B7  A or grip: doors, get in" : "" : "Walk to the Cessna, or to the R44 helicopter on the helipad (H jumps straight in)");
            Animate();
            UpdateCabinLights();
        }

        public void SetEngine(bool on)
        {
            engineOn = on ? 1f : 0f;
            if (game && game.ui) game.ui.Banner(on ? "Engine start" : Grounded ? "Engine off  -  hold B for the rotor brake"
                : "Engine off  -  collective down to keep the rotor turning, raise it to flare", 4f);
        }

        void Board() { if (!Flying && !InCutscene) StartCoroutine(A3VR.On ? SitDown() : BoardAndTakeoff()); }

        // VR: no film with a flying camera. You sit down where the helicopter stands and lift off yourself.
        IEnumerator SitDown()
        {
            near = false; game.ui.SetPrompt("");
            yield return game.Fade(1f, 0.5f, Color.black);
            TakeSeat();
            rb.isKinematic = false; rb.interpolation = RigidbodyInterpolation.Interpolate;
            game.ui.ShowHud(true);
            yield return new WaitForSeconds(0.3f);
            yield return game.Fade(0f, 0.6f, Color.black);
            game.ui.Banner("You have control  -  collective Shift / Ctrl, cyclic W S A D, pedals Q / E", 6f);
        }

        void TakeSeat()
        {
            Flying = true; near = false;
            hiddenPlayer = game.playerRoot;
            if (hiddenPlayer) hiddenPlayer.SetActive(false);
            A3UI.EnsureEventSystem();
            var fc = game.flightCam;
            if (fc)
            {
                switchedOff.Clear();
                foreach (var c in FindObjectsByType<Camera>(FindObjectsInactive.Exclude))
                    if (c.enabled && c.gameObject != fc.gameObject) { c.enabled = false; switchedOff.Add(c); }
                foreach (var l in FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude))
                    if (l.enabled && l.gameObject != fc.gameObject) { l.enabled = false; switchedOff.Add(l); }
                fc.gameObject.SetActive(true);
                if (!fc.GetComponent<AudioListener>()) fc.gameObject.AddComponent<AudioListener>(); else fc.GetComponent<AudioListener>().enabled = true;
                prevTarget = fc.plane; prevMode = fc.mode; prevChase = fc.chaseDistanceM; prevChaseH = fc.chaseHeightM;
                prevFov = fc.cockpitFieldOfView; prevPitch = fc.cockpitPitchDown; prevEye = fc.cockpitEye;
                fc.cockpitFieldOfView = cockpitFovDeg; fc.cockpitPitchDown = cockpitPitchDeg;
                fc.plane = transform; fc.mode = FlightCamera.Mode.Cockpit; fc.allowLook = true; fc.lookNeedsRightMouse = false;
                fc.cockpitEye = cockpitEye; fc.chaseDistanceM = 11.5f; fc.chaseHeightM = 2.6f;
                fc.lookYaw = fc.lookPitch = 0f;
                if (game.world) { game.world.focus = transform; game.world.cam = fc.Cam; game.world.enabled = true; }
                if (game.clouds) { game.clouds.focus = transform; game.clouds.viewer = fc.transform; }
            }
            Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
            engineOn = 1f; collectiveTarget = Collective = 0f;
            game.ui.heli = this;
        }

        // ------------------------------------------------------------------ takeoff cutscene
        // Start-up on the pad, lift into a hover, nose over and climb away; then the pilot takes control.
        // Space skips it.
        Vector3 camPos, camLook; float camFov = 50f;
        Vector3 M(float x, float y, float z) => transform.TransformPoint(new Vector3(x, y, z));   // model units

        IEnumerator BoardAndTakeoff()
        {
            InCutscene = true;
            yield return game.Fade(1f, 0.7f, Color.black);
            TakeSeat();
            var fc = game.flightCam;
            if (fc) fc.mode = FlightCamera.Mode.Cinematic;
            game.ui.ShowHud(false);
            game.Letterbox = true;
            rb.isKinematic = true; rb.interpolation = RigidbodyInterpolation.None;
            ResetToPad();
            Vector3 p0 = padPos; Quaternion r0 = padRot;
            Vector3 fwd = r0 * Vector3.forward, up = Vector3.up;
            float U = A3Options.WorldScale;            // world units per metre
            bool skip = false;

            // shot 1: start-up, low three-quarter view from the front
            float rpm0 = RotorRpm01;                    // it may still be running down from the last flight
            float t = 0f;
            SetShot(M(-5.5f, 0.9f, 7.0f), M(0f, 1.4f, 0f), 42f);
            yield return game.Fade(0f, 0.8f, Color.black);
            game.ui.Banner("R44 Raven II", 3f);
            while (t < 5f && !skip)
            {
                t += Time.deltaTime; skip |= Skip();
                RotorRpm01 = Mathf.Lerp(rpm0, 1f, SpinUp(t / 4.6f));
                SetShot(Vector3.Lerp(M(-5.5f, 0.9f, 7.0f), M(-4.2f, 0.8f, 8.2f), t / 5f), M(0f, 1.5f, 0f), 42f);
                yield return null;
            }
            RotorRpm01 = 1f;

            // shot 2: lift into a 3 m hover, side-on from low down
            t = 0f;
            Vector3 c2 = p0 + transform.right * (9f * transform.lossyScale.x) + up * (0.7f * transform.lossyScale.x);
            while (t < 4.5f && !skip)
            {
                t += Time.deltaTime; skip |= Skip();
                float h = Mathf.SmoothStep(0f, 3f * U, t / 4f);
                Collective = Mathf.Lerp(0.2f, 0.62f, t / 2f);
                transform.SetPositionAndRotation(p0 + up * h, r0 * Quaternion.Euler(0, Mathf.Sin(t * 1.3f) * 1.2f, Mathf.Sin(t * 1.7f) * 0.8f));
                SetShot(c2, transform.position + up * (1.4f * transform.lossyScale.x), 38f);
                yield return null;
            }

            // shot 3: nose over, accelerate and climb away past a camera on the ground
            t = 0f;
            Vector3 start = p0 + up * 3f * U;
            Vector3 c3 = start + fwd * (45f * U) - transform.right * (14f * U) + up * (-2f * U);
            c3.y = Mathf.Max(c3.y, A3Options.SurfaceY(c3.x, c3.z, rb, c3.y) + 1.6f * U);
            const float T3 = 7f, vEnd = 28f, climbEnd = 4.5f;   // m/s
            float dist = 0f, alt = 0f;
            while (t < T3 && !skip)
            {
                t += Time.deltaTime; skip |= Skip();
                float k = Mathf.Clamp01(t / T3);
                float v = Mathf.Lerp(0f, vEnd, Mathf.SmoothStep(0f, 1f, k));
                dist += v * Time.deltaTime; alt += Mathf.Lerp(0.5f, climbEnd, k) * Time.deltaTime;
                float pitch = Mathf.Lerp(0f, 9f, Mathf.Clamp01(k * 3f)) * (1f - 0.5f * k);
                transform.SetPositionAndRotation(start + fwd * dist * U + up * alt * U, r0 * Quaternion.Euler(pitch, 0, 0));
                Collective = Mathf.Lerp(0.62f, 0.74f, k);
                float zoom = Mathf.Lerp(40f, 24f, k);
                SetShot(c3, transform.position + up * (1.3f * transform.lossyScale.x), zoom);
                yield return null;
            }
            if (skip)
            {
                yield return game.Fade(1f, 0.25f, Color.black);
                transform.SetPositionAndRotation(start + fwd * 120f * U + up * 25f * U, r0);
                RotorRpm01 = 1f; dist = 120f;
            }

            // hand over
            game.Letterbox = false;
            transform.rotation = Quaternion.Euler(0, r0.eulerAngles.y, 0);
            rb.isKinematic = false; rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.linearVelocity = fwd * vEnd * U * (skip ? 0.8f : 1f) + up * climbEnd * U * 0.5f;
            rb.angularVelocity = Vector3.zero;
            collectiveTarget = Collective = 0.70f; stickX = stickY = pedal = 0f;
            InCutscene = false;
            if (fc) { fc.mode = FlightCamera.Mode.Chase; fc.SnapChase(); }
            game.ui.ShowHud(true);
            if (skip) yield return game.Fade(0f, 0.4f, Color.black);
            game.ui.Banner("You have control  -  collective Shift / Ctrl, cyclic W S A D, pedals Q / E", 5f);
        }

        // clutch slipping, then a steady pull, easing into the governor
        static float SpinUp(float x) { x = Mathf.Clamp01(x); return x * x * (2.2f - 1.2f * x); }
        bool Skip() { var k = Keyboard.current; return k != null && k.spaceKey.wasPressedThisFrame; }
        void SetShot(Vector3 pos, Vector3 look, float fov) { camPos = pos; camLook = look; camFov = fov; }
        void ApplyCutsceneCamera()
        {
            var fc = game ? game.flightCam : null; if (!fc) return;
            fc.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(camLook - camPos, Vector3.up));
            if (fc.Cam) fc.Cam.fieldOfView = camFov;
        }

        // Editor test hooks (Tools > Assignment 3 > R44 ...)
        public void TestBoard(bool spunUp)
        {
            if (!Flying && !InCutscene)
            {
                if (spunUp) { TakeSeat(); rb.isKinematic = false; RotorRpm01 = 1f; game.ui.ShowHud(true); }
                else Board();
            }
        }
        public void TestCollective(float c) { collectiveTarget = Collective = Mathf.Clamp01(c); }
        bool testHold; float testX, testY;
        public void TestStick(float x, float y) { testHold = true; testX = x; testY = y; }
        public void TestChase(bool chase) { if (game && game.flightCam) { game.flightCam.mode = chase ? FlightCamera.Mode.Chase : FlightCamera.Mode.Cockpit; game.flightCam.SnapChase(); } }

        void GetOut()
        {
            Flying = false; engineOn = 0f; rotorBrake = false; rb.isKinematic = true;   // RotorSpeed() lets the rotor run down
            var fc = game.flightCam;
            if (fc)
            {
                fc.plane = prevTarget; fc.mode = prevMode; fc.chaseDistanceM = prevChase; fc.chaseHeightM = prevChaseH;
                fc.cockpitFieldOfView = prevFov; fc.cockpitPitchDown = prevPitch; fc.cockpitEye = prevEye;
                fc.gameObject.SetActive(false);
            }
            game.StepOut(DoorPoint + transform.right * 4f, transform.position + transform.right * 40f, switchedOff, rb);
            game.ui.ShowHud(false); game.ui.heli = null;
            game.ui.SetHint("");
        }

        // Pause menu: back to the airport from wherever you are, sitting in the helicopter or standing next to it.
        // For the start of a level, while the screen is dark: back on the pad, and you out of it.
        public void ToPad() { if (InCutscene) return; bool seated = Flying; ResetToPad(); if (seated) GetOut(); }

        bool returning;
        public void BackToPad(bool stepOut)
        {
            if (game.Paused) game.SetPaused(false);
            if (Flying && !InCutscene && !returning) StartCoroutine(Return(stepOut));
        }
        IEnumerator Return(bool stepOut)
        {
            returning = true;
            yield return game.Fade(1f, 0.5f, Color.black);
            ResetToPad();
            if (stepOut) GetOut(); else if (A3VR.Instance) A3VR.Instance.Settle();
            if (!stepOut && game.flightCam) game.flightCam.SnapChase();
            yield return new WaitForSeconds(0.4f);
            yield return game.Fade(0f, 0.6f, Color.black);
            returning = false;
        }

        void ResetToPad()
        {
            if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.position = padPos; rb.rotation = padRot; transform.SetPositionAndRotation(padPos, padRot);
            collectiveTarget = Collective = 0f; stickX = stickY = pedal = 0f;
        }

        // ------------------------------------------------------------------ physics
        void FixedUpdate()
        {
            float g = 9.81f * A3Options.WorldScale;
            float dt = Time.fixedDeltaTime;
            RotorSpeed(dt);
            if (rb.isKinematic || InCutscene) return;

            // ground / ground-effect height (rotor diameter ~ 10 m)
            var hits = Physics.RaycastAll(transform.position + Vector3.up * 2f, Vector3.down, 400f, ~0, QueryTriggerInteraction.Ignore);
            heightAboveGround = 999f;
            foreach (var h in hits) if (h.rigidbody != rb) heightAboveGround = Mathf.Min(heightAboveGround, h.distance - 2f);
            float hM = heightAboveGround / A3Options.WorldScale;
            Grounded = hM < 0.35f;

            Vector3 vLocal = transform.InverseTransformDirection(rb.linearVelocity);
            float fwdMs = vLocal.z / A3Options.WorldScale;

            // rotor thrust along the mast
            float rpm2 = RotorRpm01 * RotorRpm01;
            float groundEffect = 1f + 0.14f * Mathf.Clamp01(1f - hM / 10f);
            float transLift = 1f + 0.15f * Mathf.InverseLerp(6f, 13f, Mathf.Abs(fwdMs)) - 0.04f * Mathf.InverseLerp(40f, 60f, Mathf.Abs(fwdMs));
            float thrust = Collective * maxThrustG * g * rpm2 * groundEffect * transLift;
            rb.AddForce(transform.up * thrust, ForceMode.Acceleration);
            rb.AddForce(Vector3.down * g, ForceMode.Acceleration);

            // drag per body axis (quadratic), in world units
            var dragL = new Vector3(-dragK.z * vLocal.x * Mathf.Abs(vLocal.x),     // sideways
                                    -dragK.y * vLocal.y * Mathf.Abs(vLocal.y),     // through the disc
                                    -dragK.x * vLocal.z * Mathf.Abs(vLocal.z));    // forward
            rb.AddForce(transform.TransformDirection(dragL), ForceMode.Acceleration);
            if (A3Options.weather != WeatherKind.Clear && !Grounded)
                rb.AddForce(Random.insideUnitSphere * g * 0.05f * (int)A3Options.weather, ForceMode.Acceleration);

            // attitude: the stability system flies the disc to the angle the cyclic asks for
            if (!Grounded || Collective > 0.35f)
            {
                var e = transform.eulerAngles;
                float pitch = Mathf.DeltaAngle(0, e.x), bank = Mathf.DeltaAngle(0, e.z);
                float targetPitch = stickY * maxPitchDeg;           // W = nose down = forward
                float targetBank = -stickX * maxBankDeg;            // D = bank right
                Vector3 wLocal = transform.InverseTransformDirection(rb.angularVelocity);
                float wantPitchRate = (targetPitch - pitch) * attitudeResponse * Mathf.Deg2Rad;
                float wantRollRate = (targetBank - bank) * attitudeResponse * Mathf.Deg2Rad;
                // pedals, plus the turn that comes with a bank at speed
                float coordinated = -bank * 0.012f * Mathf.InverseLerp(10f, 30f, fwdMs);
                float wantYaw = (pedal + coordinated) * yawRateDeg * Mathf.Deg2Rad;
                // the tail weathervanes into the relative wind at speed
                wantYaw += Mathf.Atan2(vLocal.x, Mathf.Max(5f, Mathf.Abs(vLocal.z))) * 0.8f * Mathf.InverseLerp(8f, 25f, fwdMs);
                Vector3 want = new Vector3(wantPitchRate, wantYaw, wantRollRate);
                Vector3 resp = new Vector3(attitudeResponse * 2.5f, yawResponse, attitudeResponse * 2.5f);
                Vector3 dW = Vector3.Scale(want - wLocal, resp) * dt;
                rb.angularVelocity += transform.TransformDirection(dW) * RotorRpm01;
            }
            else
            {
                rb.angularVelocity *= 0.9f;                          // sitting on the skids
                var v = rb.linearVelocity; v.x *= 0.9f; v.z *= 0.9f; rb.linearVelocity = v;
            }
        }

        // Rotor speed. Engine on: the clutch takes up slowly, then the governor holds 100 %. Engine off: air drag (with the
        // square of the speed) bites first and bearing friction finishes it, so the rotor drops quickly to half speed and
        // then takes its time, about 25 s in all. In the air the descent drives it (autorotation) while the collective is low.
        void RotorSpeed(float dt)
        {
            if (InCutscene) return;
            float w = RotorRpm01;
            if (engineOn > 0f)
            {
                float pull = (0.35f + 0.65f * Mathf.Clamp01(w * 4f)) * 1.35f / Mathf.Max(1f, rotorSpoolSeconds);
                w += Mathf.Min(pull, (1f - w) * 1.4f) * dt;
            }
            else
            {
                float pitch = rb.isKinematic ? 0f : Collective;
                float slow = rotorFriction + rotorDrag * w * w * (1f + 1.1f * pitch) + (rotorBrake ? 0.10f : 0f);
                float sink = rb.isKinematic || Grounded ? 0f : Mathf.Max(0f, -rb.linearVelocity.y / A3Options.WorldScale);
                w += (0.040f * sink * Mathf.Clamp01(1.15f - 1.7f * pitch) * Mathf.Clamp01(w * 3f) - slow) * dt;
            }
            RotorRpm01 = Mathf.Clamp(w, 0f, 1.06f);
        }

        // ------------------------------------------------------------------ animation
        void Animate()
        {
            float dt = Time.deltaTime;
            // blades hang at rest, are pulled straight by the spin and cone up with lift
            float w2 = RotorRpm01 * RotorRpm01;
            float tip = Mathf.Lerp(-0.26f, 0.05f, Mathf.Clamp01(w2 * 6f)) + 0.24f * Collective * w2;
            var tilt = Quaternion.Euler(stickY * 5f * RotorRpm01, 0f, -stickX * 5f * RotorRpm01);
            mainDisc?.Tick(RotorRpm01, tip, tilt, dt);
            tailDisc?.Tick(RotorRpm01, 0f, Quaternion.identity, dt);
            // controls in the cockpit move with the inputs
            cyclic?.t.SetPositionAndRotation(cyclic.t.position, transform.rotation * Quaternion.Euler(stickY * 10f, 0, -stickX * 10f) * cyclic.baseLocal);
            collectivePilot?.Set(transform, Vector3.right, -Collective * 14f);
            collectiveCopilot?.Set(transform, Vector3.right, -Collective * 14f);
            pedalsPilot?.Set(transform, Vector3.up, pedal * 10f);
            pedalsCopilot?.Set(transform, Vector3.up, pedal * 10f);
            // instruments (clockwise as seen by the pilot = negative about the panel normal)
            if (!rb) return;
            float kt = Mathf.Max(0f, AirspeedKt), ft = Mathf.Max(0f, AltitudeFt), fpm = rb.isKinematic ? 0f : VerticalFpm;
            Vector3 n = -panelNormal;
            nAsi?.Set(transform, n, Mathf.Min(kt, 150f) / 150f * 320f);
            nAlt100?.Set(transform, n, ft % 1000f / 1000f * 360f);
            nAlt1000?.Set(transform, n, ft % 10000f / 10000f * 360f);
            nVsi?.Set(transform, n, Mathf.Clamp(fpm / 2000f, -1f, 1f) * 172f);
            nMap?.Set(transform, n, Mathf.Lerp(0f, 270f, Mathf.InverseLerp(10f, 35f, 14f + 12f * Collective * RotorRpm01)));
            float tach = RotorRpm01 * 102f / 110f * 300f;
            nTachE?.Set(transform, n, tach);
            nTachR?.Set(transform, n, tach * 0.995f);
            aiDisc?.Set(transform, n, Mathf.DeltaAngle(0, transform.eulerAngles.z));
            hiCard?.Set(transform, n, -transform.eulerAngles.y);
        }
    }
}
