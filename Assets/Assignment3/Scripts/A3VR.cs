using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace A3
{
    // VR mode. Starts by itself when a headset is running; the desktop version is untouched otherwise.
    //
    // Camera: the scene's XR Origin. It sits on the pilot's seat and is scaled like the aircraft, so one real metre is one
    //   metre in the cockpit. The view is never moved, shaken or animated by the game (that is what makes people sick):
    //   no cutscenes, no chase camera, only the aircraft itself moves.
    // Hands: hold GRIP on a control and move your hand. Only the movement counts from the moment you grab ("soft lock"):
    //   the control never jumps to your hand, and the hand may drift to a comfortable place.
    //     Cessna  yoke (one or two hands), throttle, flap lever, door handle
    //     R44     cyclic (right hand), collective (left hand)
    // Thumbsticks do the same job without grabbing: right = roll / pitch, left = pedals / power.
    // Buttons: A use, get out    B re-centre the seat    X flaps down, R44 engine    Y flaps up, R44 rotor brake (hold)
    //          left trigger brakes    right trigger select in menus    menu button pause
    //          left stick click Cessna engine    right stick click show / hide the controls card
    //          right trigger held + B: view from outside and back. On two buttons, so nobody ends up there by accident.
    // The outside view stays level and only turns slowly behind the aircraft; it never rolls or shakes.
    // On foot: left stick walks, right stick turns in steps of 30 degrees. A or grip at a door: open it, or get into the aircraft.
    [DefaultExecutionOrder(300)]       // after the aircraft and the desktop camera have moved
    public class A3VR : MonoBehaviour
    {
        public static bool On { get; private set; }
        public static bool ForceTest;                    // editor: act as if a headset was there (see A3VRSetup)
        public static A3VR Instance { get; private set; }
        public static Transform Eye => On && Instance && Instance.eye ? Instance.eye.transform : null;

        [Header("Hand travel for full deflection (real metres)")]
        public float yokePush = 0.13f;
        public float yokeTurnDeg = 42f, throttleTravel = 0.11f, flapNotch = 0.035f;
        public float cyclicTravel = 0.11f, collectiveTravel = 0.22f;
        [Tooltip("1 = straight line, higher = finer near the middle.")] public float curve = 1.45f;
        [Header("On foot")]
        public float walkSpeed = 2.2f;
        public float snapTurnDeg = 30f;

        A3FlightGame game; CessnaFlight plane; R44Flight heli;
        XROrigin origin; Camera eye;
        VrKeys keys;
        Renderer fade; Material fadeMat;
        readonly Hand left = new Hand { node = UnityEngine.XR.XRNode.LeftHand }, right = new Hand { node = UnityEngine.XR.XRNode.RightHand };

        class Hand
        {
            public UnityEngine.XR.XRNode node; public Transform t;
            public InputAction grip, trigger, stick, a, b, menu, click;
            public A3Extras.SwingDoor door, nearDoor; public float doorFrom; public Vector3 doorHand;      // a door of a building
            public Grab held, near; public Vector3 p0; public Vector2 v0; public bool gripping;
            public Vector2 Stick { get { var s = stick.ReadValue<Vector2>(); return new Vector2(Dead(s.x), Dead(s.y)); } }
            static float Dead(float x) => Mathf.Abs(x) < 0.14f ? 0f : Mathf.Sign(x) * Mathf.InverseLerp(0.14f, 0.95f, Mathf.Abs(x));
            public void Buzz(float strength, float seconds)
            {
                var d = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(node);
                if (d.isValid) d.SendHapticImpulse(0, strength, seconds);
            }
        }
        // Something in the cockpit a hand can hold. Positions are in the aircraft's own metres.
        class Grab
        {
            public string name; public Func<Vector3> at; public float reach; public Func<Vector2> value;
            public Action<Vector2> set; public Func<Vector3, Vector2> travel; public bool springs; public Transform dot;
            public Action onGrab;
        }
        readonly List<Grab> grabs = new List<Grab>();
        Transform craft;                                  // aircraft the controls belong to
        Vector2 yoke, cyclic;                             // x right, y: yoke pulled back / cyclic pushed forward

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)] static void ResetStatics()
        {
            On = false; Instance = null; ForceTest = false;
#if UNITY_EDITOR
            ForceTest = UnityEditor.EditorPrefs.GetBool("A3.VRTest");
#endif
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var g = FindAnyObjectByType<A3FlightGame>();
            if (!g) return;
            if (!g.GetComponent<A3VR>()) g.gameObject.AddComponent<A3VR>();
            if (A3Quest.Wanted) A3Quest.Prepare(g);        // before the countryside starts to build
        }

        IEnumerator Start()
        {
            Instance = this;
            while (!On)
            {
                yield return new WaitForSecondsRealtime(0.4f);
                if (ForceTest || UnityEngine.XR.XRSettings.isDeviceActive) Enter();
            }
            yield return new WaitForSecondsRealtime(0.6f);     // the headset reports its first real position a moment later
            Recentre();
        }

        void OnDestroy() { if (Instance == this) { On = false; Instance = null; } foreach (var h in new[] { left, right }) foreach (var a in Actions(h)) a?.Dispose(); }
        static InputAction[] Actions(Hand h) => new[] { h.grip, h.trigger, h.stick, h.a, h.b, h.menu, h.click };

        // ------------------------------------------------------------------ switching on
        void Enter()
        {
            game = GetComponent<A3FlightGame>(); plane = game.plane; heli = FindAnyObjectByType<R44Flight>();
            origin = FindAnyObjectByType<XROrigin>(FindObjectsInactive.Include);
            if (!origin || !origin.Camera) { Debug.LogError("[A3] VR: the scene needs an XR Origin (GameObject > XR > XR Origin)"); enabled = false; return; }
            On = true;
            EventModules();                                   // before the rig wakes up and its controllers look for one
            origin.transform.SetParent(null, true);
            origin.gameObject.SetActive(true);
            eye = origin.Camera;
            var offset = origin.CameraFloorOffsetObject ? origin.CameraFloorOffsetObject.transform : null;
            if (offset) offset.localPosition = new Vector3(0f, offset.localPosition.y, 0f);
            // the game moves the rig itself; the toolkit's own walking and teleporting would fight with it
            foreach (var t in origin.GetComponentsInChildren<Transform>(true)) if (t.name == "Locomotion") t.gameObject.SetActive(false);
            foreach (var cc in origin.GetComponentsInChildren<CharacterController>(true)) cc.enabled = false;

            var own = game.flightCam.GetComponent<Camera>();
            eye.cullingMask = own.cullingMask | 1 << A3Look.GlassLayer; eye.clearFlags = own.clearFlags; eye.backgroundColor = own.backgroundColor;
            eye.nearClipPlane = 0.15f; eye.depth = 100;
            var data = eye.GetUniversalAdditionalCameraData(); data.renderPostProcessing = true; data.renderShadows = true;
            game.flightCam.vrCamera = eye; own.enabled = false;
            var look = GetComponent<A3Look>(); if (look) look.cam = eye;
            var blur = GetComponent<A3GlassBlur>(); if (blur) blur.enabled = false;       // it blurs one flat screen, not two eyes

            keys = gameObject.AddComponent<VrKeys>();
            Bind(left, "LeftHand", "Left Controller"); Bind(right, "RightHand", "Right Controller");

            // his boarding film moves the camera around: in VR you simply get in
            foreach (var m in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude))
            {
                string n = m.GetType().Name;
                if (n == "PlaneBoarding") m.gameObject.SetActive(false);
                else if (n == "SetupMenuIcons") { icons = m; m.enabled = false; }
                else if (n == "PlaneSoundButton") soundButton = m;
            }
            MakeFade();
            PrepareUi();
            if (A3Quest.Wanted) A3Quest.Apply(game, eye);
            Debug.Log("[A3] VR mode on");
        }

        void Bind(Hand h, string side, string controller)
        {
            InputAction A(string usage, InputActionType type) { var a = new InputAction(side + usage, type, $"<XRController>{{{side}}}/{{{usage}}}"); a.Enable(); return a; }
            h.grip = A("Grip", InputActionType.Value); h.trigger = A("Trigger", InputActionType.Value); h.stick = A("Primary2DAxis", InputActionType.Value);
            h.a = A("PrimaryButton", InputActionType.Button); h.b = A("SecondaryButton", InputActionType.Button);
            h.menu = A("MenuButton", InputActionType.Button); h.click = A("Primary2DAxisClick", InputActionType.Button);
            foreach (var t in origin.GetComponentsInChildren<Transform>(true)) if (t.name == controller) h.t = t;
        }

        // ------------------------------------------------------------------ every frame
        void Update()
        {
            if (!On) return;
            bool flyingHeli = heli && heli.Flying, flying = !flyingHeli && game.CurrentState == A3FlightGame.State.Flying;
            // pause and menus work everywhere
            if (left.menu.WasPressedThisFrame() || right.menu.WasPressedThisFrame()) keys.Tap(Key.Escape);
            if (right.b.WasPressedThisFrame())
            {
                bool inCraft = flying || flyingHeli && !heli.InCutscene;
                if (inCraft && !game.Paused && right.trigger.ReadValue<float>() > 0.5f) SetOutside(!Outside); else Recentre();
            }
            if (right.click.WasPressedThisFrame()) { game.ui.ToggleHelp(); if (game.ui.HelpShown && A3Sound.Instance) A3Sound.Instance.Test(); }

            var want = flyingHeli ? heli.transform : InPlane ? plane.transform : null;
            if (want != craft) { craft = want; BuildGrabs(); }
            if (game.Paused) return;

            if (craft && !Outside && (flying || flyingHeli)) { Holding(left); Holding(right); } else { left.held = right.held = left.near = right.near = null; }
            Springs();

            Vector2 l = left.Stick, r = right.held != null && right.held.springs ? Vector2.zero : right.Stick;
            if (flying)
            {
                plane.externalInput = true;
                plane.extRoll = Mathf.Clamp(Shape(yoke.x) + r.x, -1f, 1f);
                plane.extPitch = Mathf.Clamp(Shape(yoke.y) - r.y, -1f, 1f);
                plane.extYaw = l.x;
                plane.extBrake = left.trigger.ReadValue<float>() > 0.35f;
                if (Mathf.Abs(l.y) > 0.3f) plane.throttle = Mathf.Clamp01(plane.throttle + l.y * 0.45f * Time.deltaTime);
                if (left.a.WasPressedThisFrame()) keys.Tap(Key.F);
                if (left.b.WasPressedThisFrame()) keys.Tap(Key.V);
                if (left.click.WasPressedThisFrame()) keys.Tap(Key.I);
                if (right.a.WasPressedThisFrame()) keys.Tap(Key.X);
                if (plane.Stalling && Time.time > nextBuzz) { nextBuzz = Time.time + 0.12f; left.Buzz(0.35f, 0.08f); right.Buzz(0.35f, 0.08f); }
            }
            else if (flyingHeli)
            {
                heli.externalInput = true;
                heli.extStick = new Vector2(Mathf.Clamp(Shape(cyclic.x) + r.x, -1f, 1f), Mathf.Clamp(Shape(cyclic.y) + r.y, -1f, 1f));
                heli.extPedal = l.x;
                if (Mathf.Abs(l.y) > 0.3f) heli.CollectiveTarget += l.y * 0.35f * Time.deltaTime;
                if (left.a.WasPressedThisFrame()) keys.Tap(Key.I);
                keys.Hold(Key.B, left.b.IsPressed());
                if (right.a.WasPressedThisFrame()) keys.Tap(Key.X);
            }
            bool foot = !flying && !flyingHeli && game.CurrentState == A3FlightGame.State.Walking;
            if (foot) OnFoot(l, right.Stick); else { inWall = false; if (left.door || right.door || left.nearDoor || right.nearDoor) DropDoors(); }
        }
        float nextBuzz;
        float Shape(float v) => Mathf.Sign(v) * Mathf.Pow(Mathf.Clamp01(Mathf.Abs(v)), curve);
        bool InPlane => !(heli && heli.Flying) && game.CurrentState != A3FlightGame.State.Walking && game.CurrentState != A3FlightGame.State.Boarding;

        // ------------------------------------------------------------------ holding the controls
        // Hand position in the aircraft's own metres. Worked out from where the hand is on the rig, not in the world: the aircraft
        // has already moved this frame and the rig hasn't yet, which at 100 knots would be half a metre.
        Vector3 InCraft(Vector3 world) => EyePoint + Quaternion.Euler(0f, -yaw0, 0f) * (origin.transform.InverseTransformPoint(world) - head0);
        public Vector3 CraftToRig(Vector3 p) => head0 + Quaternion.Euler(0f, yaw0, 0f) * (p - EyePoint);
        Vector3 EyePoint => heli && heli.Flying ? heli.cockpitEye : game.flightCam.cockpitEye;

        void BuildGrabs()
        {
            foreach (var g in grabs) if (g.dot) Destroy(g.dot.gameObject);
            grabs.Clear(); left.held = right.held = left.near = right.near = null; yoke = cyclic = Vector2.zero;
            if (!craft) return;
            if (craft == plane.transform)
            {
                var p = game.parts;
                var hub = Point(p.Find("Yoke_L"), null);
                if (hub != null) grabs.Add(new Grab
                {
                    name = "Yoke", at = hub, reach = 0.25f, springs = true, value = () => yoke, set = v => yoke = v, travel = d => new Vector2(0f, -d.z / yokePush)
                });
                Add("Throttle", Point(p.Find("Throttle"), null), 0.12f, () => new Vector2(plane.throttle, 0f), v => plane.throttle = Mathf.Clamp01(v.x), d => new Vector2(d.z / throttleTravel, 0f));
                Add("Flaps", Point(p.Find("Flap_Lever"), null), 0.09f, () => new Vector2(plane.flapStep, 0f), v =>
                {
                    int s = Mathf.Clamp(Mathf.RoundToInt(v.x), 0, 3);
                    if (s != plane.flapStep) { plane.flapStep = s; foreach (var h in new[] { left, right }) if (h.held != null && h.held.name == "Flaps") h.Buzz(0.5f, 0.03f); }
                }, d => new Vector2(-d.y / flapNotch, 0f));
                var handle = p.Find("Door_L_Handle");
                if (handle) grabs.Add(new Grab { name = "Door", at = Point(handle, null), reach = 0.14f, value = () => Vector2.zero, set = v => { }, travel = d => Vector2.zero, onGrab = () => keys.Tap(Key.X) });
            }
            else
            {
                Transform F(string n) { foreach (var t in craft.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t; return null; }
                var grip = Point(F("Cyclic"), v => v.x * 1.0f + v.y * 0.25f);                 // the pilot's end of the T-bar
                if (grip != null) grabs.Add(new Grab { name = "Cyclic", at = grip, reach = 0.17f, springs = true, value = () => cyclic, set = v => cyclic = v, travel = d => new Vector2(d.x / cyclicTravel, d.z / cyclicTravel) });
                Add("Collective", Point(F("Collective_Pilot"), v => v.z + v.y * 0.5f), 0.17f, () => new Vector2(heli.CollectiveTarget, 0f), v => heli.CollectiveTarget = v.x, d => new Vector2(d.y / collectiveTravel, 0f));
            }
            foreach (var g in grabs) g.dot = Dot();
        }
        void Add(string n, Func<Vector3> at, float reach, Func<Vector2> value, Action<Vector2> set, Func<Vector3, Vector2> travel)
        { if (at != null) grabs.Add(new Grab { name = n, at = at, reach = reach, value = value, set = set, travel = travel }); }

        // A point that moves with a part: its centre, or the end furthest along 'far' (in aircraft directions).
        Func<Vector3> Point(Transform part, Func<Vector3, float> far)
        {
            var mf = part ? part.GetComponent<MeshFilter>() : null;
            if (!mf || !mf.sharedMesh) return null;
            var local = mf.sharedMesh.bounds.center;
            if (far != null && mf.sharedMesh.isReadable)
            {
                var vs = mf.sharedMesh.vertices; float best = float.MinValue;
                float Score(Vector3 v) => far(craft.InverseTransformVector(part.TransformVector(v)));
                foreach (var v in vs) best = Mathf.Max(best, Score(v));
                Vector3 sum = Vector3.zero; int n = 0;
                foreach (var v in vs) if (Score(v) > best - 0.05f) { sum += v; n++; }
                local = sum / Mathf.Max(1, n);
            }
            return () => craft.InverseTransformPoint(part.TransformPoint(local));
        }

        void Holding(Hand h)
        {
            if (!h.t) return;
            float g = h.grip.ReadValue<float>();
            bool was = h.gripping; h.gripping = was ? g > 0.35f : g > 0.6f;
            var p = InCraft(h.t.position);
            if (h.held == null)
            {
                Grab best = null; float d = float.MaxValue;
                foreach (var c in grabs) { float k = Vector3.Distance(p, c.at()) / c.reach; if (k < 1f && k < d) { d = k; best = c; } }
                if (best != h.near) { h.near = best; if (best != null) h.Buzz(0.12f, 0.02f); }
                if (best != null && h.gripping && !was)
                {
                    h.held = best; h.p0 = p; h.v0 = best.value(); h.Buzz(0.55f, 0.05f);
                    best.onGrab?.Invoke();
                    // the other hand starts again from here, so adding a second hand doesn't make the yoke jump
                    var o = h == left ? right : left; if (o.held == best && o.t) { o.p0 = InCraft(o.t.position); o.v0 = best.value(); }
                }
            }
            else if (!h.gripping)
            {
                var was2 = h.held; h.held = null; h.Buzz(0.25f, 0.03f);
                var o = h == left ? right : left; if (o.held == was2 && o.t) { o.p0 = InCraft(o.t.position); o.v0 = was2.value(); }
            }
            if (h.held == null) return;
            var other = h == left ? right : left;
            var v = Want(h, p);
            if (other.held == h.held && other.t) v = (v + Want(other, InCraft(other.t.position))) * 0.5f;
            if (h.held.springs) v = new Vector2(Mathf.Clamp(v.x, -1f, 1f), Mathf.Clamp(v.y, -1f, 1f));
            h.held.set(v);
        }

        Vector2 Want(Hand h, Vector3 p)
        {
            var d = p - h.p0; var v = h.v0 + h.held.travel(d);
            if (h.held.name == "Yoke")
            {
                // turning it like a wheel: the angle of the hand around the hub, or simply sideways when it was taken near the middle
                var c = h.held.at(); Vector2 r0 = h.p0 - c, r = p - c;
                v.x = r0.magnitude > 0.07f && r.magnitude > 0.03f ? h.v0.x - Vector2.SignedAngle(r0, r) / yokeTurnDeg : h.v0.x + d.x / 0.12f;
            }
            return v;
        }

        // Let go and the yoke / cyclic returns to the middle by itself, quickly but not in one jump.
        void Springs()
        {
            bool Held(string n) => left.held != null && left.held.name == n || right.held != null && right.held.name == n;
            if (!Held("Yoke")) yoke = Vector2.MoveTowards(yoke, Vector2.zero, 3f * Time.deltaTime);
            if (!Held("Cyclic")) cyclic = Vector2.MoveTowards(cyclic, Vector2.zero, 3f * Time.deltaTime);
            foreach (var g in grabs)
            {
                if (!g.dot) continue;
                bool held = left.held == g || right.held == g, near = left.near == g || right.near == g;
                g.dot.gameObject.SetActive(near && !held);
                if (near) { g.dot.position = craft.TransformPoint(g.at()); g.dot.localScale = Vector3.one * (0.018f * craft.lossyScale.x); }
            }
        }
        Material dotMat;
        Transform Dot()
        {
            var s = GameObject.CreatePrimitive(PrimitiveType.Sphere); s.name = "A3 grab point"; Destroy(s.GetComponent<Collider>());
            if (!dotMat) dotMat = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.36f, 0.84f, 1f, 0.85f), renderQueue = 4000 };
            var r = s.GetComponent<Renderer>(); r.sharedMaterial = dotMat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            s.SetActive(false); return s.transform;
        }

        // ------------------------------------------------------------------ on foot
        CharacterController body; float footYaw, fall; bool turned; float footScale = 2.4f;
        readonly List<Renderer> hidden = new List<Renderer>();
        void OnFoot(Vector2 move, Vector2 turn)
        {
            if (!game.playerBody) return;
            if (!body)
            {
                body = game.playerBody.GetComponent<CharacterController>();
                if (body) footScale = Mathf.Clamp(body.height * Mathf.Abs(body.transform.lossyScale.y) / 1.8f, 0.5f, 6f);
                foreach (var r in game.playerBody.GetComponentsInChildren<Renderer>()) if (r.enabled) { r.enabled = false; hidden.Add(r); }     // you would look into your own head
            }
            // the third-person controls would walk and turn the character as well
            foreach (var m in game.playerBody.GetComponents<MonoBehaviour>()) if (m.enabled) m.enabled = false;
            FollowHead();
            if (Mathf.Abs(turn.x) < 0.3f) turned = false;
            else if (!turned && Mathf.Abs(turn.x) > 0.6f) { turned = true; footYaw += Mathf.Sign(turn.x) * snapTurnDeg; }
            if (body && body.enabled)
            {
                var dir = Quaternion.Euler(0f, eye.transform.eulerAngles.y, 0f) * new Vector3(move.x, 0f, move.y);
                fall = body.isGrounded ? -2f : fall - 9.81f * footScale * Time.deltaTime;
                float speed = walkSpeed * footScale * (left.click.IsPressed() ? 2f : 1f);
                body.Move((dir * speed + Vector3.up * fall) * Time.deltaTime);
            }
            if (right.a.WasPressedThisFrame()) keys.Tap(Key.E, Key.O);                       // doors use O, aircraft use E
            foreach (var h in new[] { left, right })
            {
                if (!h.t) continue;
                bool was = h.gripping; h.gripping = h.grip.ReadValue<float>() > (was ? 0.35f : 0.6f);
                Doors(h, was);
                if (h.door) continue;
                if (h.gripping && !was && heli)
                {
                    var gap = heli.DoorWorld - h.t.position; gap.y = 0f;
                    if (gap.magnitude < 0.6f * footScale) { h.Buzz(0.5f, 0.05f); heli.GetIn(); }
                }
                if (h.gripping && !was && game.parts && Vector3.Distance(h.t.position, game.parts.DoorHandleWorld(true)) < 0.45f * footScale) { h.Buzz(0.5f, 0.05f); game.BeginBoarding(); }
            }
        }

        // Doors of buildings: take the handle and swing the door yourself.
        Transform doorDot;
        void Doors(Hand h, bool was)
        {
            var ds = A3Doors.Instance ? A3Doors.Instance.doors : null; if (ds == null) return;
            var at = h.t.position;
            if (h.door)
            {
                var d = h.door; Vector3 a = h.doorHand - d.Hinge, b = at - d.Hinge; a.y = b.y = 0f;
                if (!h.gripping || Vector3.Distance(at, d.HandlePoint) > 1f * footScale) { d.LetGo(); h.door = null; h.Buzz(0.25f, 0.03f); return; }
                d.Hold(h.doorFrom + Vector3.SignedAngle(a, b, Vector3.up) / d.OpenAngle);
                return;
            }
            A3Extras.SwingDoor best = null; float reach = 0.28f * footScale;
            foreach (var d in ds) if (d) { float k = Vector3.Distance(at, d.HandlePoint); if (k < reach) { reach = k; best = d; } }
            if (best != h.nearDoor) { h.nearDoor = best; if (best) h.Buzz(0.12f, 0.02f); }
            if (best && h.gripping && !was && left.door != best && right.door != best)
            {
                h.door = best; h.doorFrom = best.Progress; h.doorHand = at; best.Hold(best.Progress); h.Buzz(0.55f, 0.05f);
            }
            var show = left.door ? null : right.door ? null : left.nearDoor ? left.nearDoor : right.nearDoor;
            if (show && !doorDot) doorDot = Dot();
            if (doorDot) { doorDot.gameObject.SetActive(show); if (show) { doorDot.position = show.HandlePoint; doorDot.localScale = Vector3.one * (0.03f * footScale); } }
        }
        void DropDoors()
        {
            foreach (var h in new[] { left, right }) { if (h.door) h.door.LetGo(); h.door = h.nearDoor = null; }
            if (doorDot) doorDot.gameObject.SetActive(false);
        }

        // Real steps move the character too, so walls and doors work for them. Where a wall stops the character and you put your
        // head through it anyway, the view goes dark instead of showing the inside of the wall.
        float wall; bool inWall;
        void FollowHead()
        {
            inWall = false;
            if (!body || !body.enabled) return;
            var off = eye.transform.position - body.transform.position; off.y = 0f;
            if (off.magnitude > 2f * footScale) return;
            if (off.magnitude > 0.05f * footScale)
            {
                var was = body.transform.position; body.Move(off); var m = body.transform.position - was; m.y = 0f;
                m = Quaternion.Inverse(Quaternion.Euler(0f, footYaw - yaw0, 0f)) * m / footScale; head0 += new Vector3(m.x, 0f, m.z);
                off = eye.transform.position - body.transform.position; off.y = 0f;
            }
            if (off.magnitude < 0.12f * footScale) return;
            var head = eye.transform.position; var from = new Vector3(body.transform.position.x, head.y, body.transform.position.z);
            inWall = Physics.Linecast(from, head + off.normalized * (0.08f * footScale), out var hit, ~0, QueryTriggerInteraction.Ignore) && !hit.transform.IsChildOf(body.transform);
        }

        // ------------------------------------------------------------------ the view from outside
        public bool Outside { get; private set; }
        float outYaw, outTurn, outLift, blink; Transform outOf; readonly RaycastHit[] below = new RaycastHit[8];
        public void SetOutside(bool on)
        {
            if (Outside == on) return;
            Outside = on; outOf = null; blink = 1f;               // a short dark moment instead of a camera flying backwards
            left.Buzz(0.3f, 0.04f); right.Buzz(0.3f, 0.04f); Recentre();
        }
        // The aircraft was put somewhere else: look straight ahead again, without swinging around to the new direction.
        public void Settle() { outOf = null; Recentre(); }
        // The character was put somewhere else on foot: look the way it stands.
        public void FaceBody() { Recentre(); if (game.playerBody) footYaw = game.playerBody.eulerAngles.y; panelFollow = true; panelYaw = footYaw; }
        // The spot behind and above the aircraft where your head goes, and the direction of the horizon there.
        Vector3 OutsideSpot(Transform seat, float s, bool isHeli, out Quaternion level)
        {
            var f = seat.forward; f.y = 0f; float want = f.sqrMagnitude > 0.02f ? Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg : outYaw;
            if (outOf != seat) { outOf = seat; outYaw = want; outTurn = outLift = 0f; }
            outYaw = Mathf.SmoothDampAngle(outYaw, want, ref outTurn, 0.7f, 60f);
            level = Quaternion.Euler(0f, outYaw, 0f);
            var p = seat.position + level * new Vector3(0f, isHeli ? 4.2f : 4.4f, isHeli ? -14f : -13f) * s;
            // not inside a hill
            float ground = float.MinValue; int n = Physics.RaycastNonAlloc(p + Vector3.up * 40f * s, Vector3.down, below, 80f * s, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!below[i].transform.IsChildOf(seat)) ground = Mathf.Max(ground, below[i].point.y);
            float lift = Mathf.Max(0f, ground + 1.8f * s - p.y); outLift = Mathf.Lerp(outLift, lift, 1f - Mathf.Exp(-(lift > outLift ? 8f : 1.5f) * Time.deltaTime));
            return p + Vector3.up * outLift;
        }

        // ------------------------------------------------------------------ where the head is
        Vector3 head0 = new Vector3(0f, 1.36f, 0f), headLast; float yaw0; Transform seatedIn; bool wasSeated;
        // Wherever you look and sit right now becomes "straight ahead, eyes at the pilot's eye point".
        public void Recentre()
        {
            if (!On) return;
            var t = origin.transform;
            head0 = t.InverseTransformPoint(eye.transform.position);
            var f = Quaternion.Inverse(t.rotation) * eye.transform.forward; f.y = 0f;
            if (f.sqrMagnitude > 0.01f) yaw0 = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        void LateUpdate()
        {
            if (!On) return;
            // exactly one picture: other scripts switch cameras on and off when you get in and out
            foreach (var c in Camera.allCameras) if (c != eye && !c.targetTexture && c.cameraType == CameraType.Game) c.enabled = false;
            if (!eye.enabled) eye.enabled = true;
            if (Time.unscaledTime > nextEars)
            {
                nextEars = Time.unscaledTime + 1f;
                var ears = eye.GetComponent<AudioListener>(); if (!ears) ears = eye.gameObject.AddComponent<AudioListener>();
                foreach (var a in FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude)) a.enabled = a == ears;
            }
            // the headset was put on, or found its place in the room: sit down again properly
            var here = origin.transform.InverseTransformPoint(eye.transform.position);
            if ((here - headLast).sqrMagnitude > 0.5f) Recentre();
            headLast = here;
            bool seatedHeli = heli && heli.Flying, seated = seatedHeli || InPlane;
            var seat = seatedHeli ? heli.transform : seated ? plane.transform : null;
            if (seat != seatedIn || seated != wasSeated) { Recentre(); if (!seated && game.playerBody) footYaw = game.playerBody.eulerAngles.y; seatedIn = seat; wasSeated = seated; }

            var t = origin.transform;
            if (Outside && (!seated || !seatedHeli && game.CurrentState != A3FlightGame.State.Flying || seatedHeli && heli.InCutscene)) SetOutside(false);
            blink = Mathf.MoveTowards(blink, 0f, Time.unscaledDeltaTime / 0.35f);
            if (seated && Outside)
            {
                if (game.flightCam.mode != FlightCamera.Mode.Chase) { game.flightCam.mode = FlightCamera.Mode.Chase; game.flightCam.SnapChase(); }
                eye.cullingMask |= 1 << A3Look.GlassLayer;
                float s = Mathf.Abs(seat.lossyScale.x);
                var spot = OutsideSpot(seat, s, seatedHeli, out var level);
                var rot = level * Quaternion.Euler(0f, -yaw0, 0f);
                t.localScale = Vector3.one * s;
                t.SetPositionAndRotation(spot - rot * (head0 * s), rot);
            }
            else if (seated)
            {
                if (game.flightCam.mode != FlightCamera.Mode.Cockpit) game.flightCam.mode = FlightCamera.Mode.Cockpit;
                float s = Mathf.Abs(seat.lossyScale.x);
                var rot = seat.rotation * Quaternion.Euler(0f, -yaw0, 0f);
                t.localScale = Vector3.one * s;
                t.SetPositionAndRotation(seat.TransformPoint(seatedHeli ? heli.cockpitEye : game.flightCam.cockpitEye) - rot * (head0 * s), rot);
            }
            else if (game.playerBody)
            {
                eye.cullingMask |= 1 << A3Look.GlassLayer;
                var rot = Quaternion.Euler(0f, footYaw - yaw0, 0f);
                t.localScale = Vector3.one * footScale;
                t.SetPositionAndRotation(game.playerBody.position - rot * (new Vector3(head0.x, 0f, head0.z) * footScale), rot);
            }
            if (game.world && game.world.enabled) game.world.cam = eye;
            if (game.clouds) game.clouds.viewer = eye.transform;

            wall = Mathf.MoveTowards(wall, inWall ? 1f : 0f, Time.unscaledDeltaTime / 0.12f);
            float dark = Mathf.Max(game.ui.FadeAmount, Mathf.Clamp01(blink * 1.6f), wall);
            fade.enabled = dark > 0.004f; if (fade.enabled) fadeMat.color = new Color(0f, 0f, 0f, dark);
            PlaceUi(seat);
        }
        float nextEars;

        void MakeFade()
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad); q.name = "A3 VR fade"; Destroy(q.GetComponent<Collider>());
            q.transform.SetParent(eye.transform, false); q.transform.localPosition = new Vector3(0f, 0f, 0.22f); q.transform.localScale = Vector3.one * 3f;
            fadeMat = new Material(Shader.Find("Sprites/Default")) { renderQueue = 4500 };
            fade = q.GetComponent<Renderer>(); fade.sharedMaterial = fadeMat; fade.enabled = false; fade.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ------------------------------------------------------------------ menus and texts: one panel floating in front of you
        MonoBehaviour icons, soundButton; Canvas canvas; float nextIcons; float panelYaw;
        public const string Help = "<b>GRIP</b>   hold the yoke, throttle,\n      flap lever, cyclic, collective\n<b>Right stick</b>   roll / pitch\n<b>Left stick</b>   pedals / power\n<b>Left trigger</b>   brakes\n<b>A</b>   get out (stopped)\n<b>B</b>   re-centre the seat\n<b>R. trigger + B</b>   outside view\n<b>X / Y</b>   flaps down / up\n      R44: engine / rotor brake\n<b>Left stick click</b>   engine\n<b>Menu</b>   pause\n<b>Right stick click</b>\n      hide this card";
        void PrepareUi()
        {
            canvas = game.ui.Canvas;
            var scaler = canvas.GetComponent<CanvasScaler>(); if (scaler) scaler.enabled = false;
            canvas.renderMode = RenderMode.WorldSpace; canvas.worldCamera = eye;
            var rt = (RectTransform)canvas.transform; rt.pivot = new Vector2(0.5f, 0.5f); rt.sizeDelta = new Vector2(1920f, 1080f);
            canvas.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
            canvas.gameObject.AddComponent<RectMask2D>();                 // the title bar runs past the edges on a wide monitor
            game.ui.SetHelp(Help); game.ui.BiggerMenuText();
            if (soundButton)
            {
                var c = soundButton.GetComponentInChildren<Canvas>(true);
                if (c)
                {
                    var cs = c.GetComponent<CanvasScaler>(); if (cs) cs.enabled = false;
                    c.transform.SetParent(canvas.transform, false);
                    var r = (RectTransform)c.transform; r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero; r.localScale = Vector3.one; r.localRotation = Quaternion.identity;
                    c.overrideSorting = true; c.sortingOrder = 60;
                    c.gameObject.AddComponent<TrackedDeviceGraphicRaycaster>();
                }
            }
            KeepOnTop();
        }

        // The controller rays press buttons through the toolkit's input module, and they sign up with it once. So VR has one
        // event system of its own that stays, instead of the character's (which goes away whenever you sit in an aircraft).
        static EventSystem events;
        public static void EventModules()
        {
            foreach (var e in FindObjectsByType<EventSystem>(FindObjectsInactive.Include))
            {
                if (e == events) continue;
                e.enabled = false;
                foreach (var m in e.GetComponents<XRUIInputModule>()) DestroyImmediate(m);       // or the controllers would sign up there
            }
            if (events) { events.enabled = true; return; }
            var go = new GameObject("A3 VR Events"); events = go.AddComponent<EventSystem>(); go.AddComponent<XRUIInputModule>();
        }

        void PlaceUi(Transform seat)
        {
            bool menu = game.CurrentState == A3FlightGame.State.Setup || game.Paused;
            var c = canvas.transform; float s, wide = menu ? 2.05f : seat ? 1.85f : 2.3f;      // width in metres; close enough to read the small print
            game.ui.ShowStick(!Outside);
            if (seat && Outside)
            {
                s = Mathf.Abs(seat.lossyScale.x); var level = Quaternion.Euler(0f, outYaw, 0f);
                var head = origin.transform.TransformPoint(head0);
                c.SetPositionAndRotation(head + level * new Vector3(0f, menu ? 0f : 0.32f, menu ? 1.1f : 1.45f) * s, level);
            }
            else if (seat)
            {
                s = Mathf.Abs(seat.lossyScale.x);
                var p = (seat == plane.transform ? game.flightCam.cockpitEye : heli.cockpitEye) + (menu ? new Vector3(0f, 0.02f, 1.1f) : new Vector3(0f, 0.23f, 1.4f));
                c.SetPositionAndRotation(seat.TransformPoint(p), seat.rotation);
            }
            else
            {
                // on foot it stays where it is until you have turned well away from it
                s = footScale; float y = eye.transform.eulerAngles.y;
                if (Mathf.Abs(Mathf.DeltaAngle(panelYaw, y)) > 40f) panelFollow = true;
                if (panelFollow) { panelYaw = Mathf.LerpAngle(panelYaw, y, 1f - Mathf.Exp(-6f * Time.unscaledDeltaTime)); if (Mathf.Abs(Mathf.DeltaAngle(panelYaw, y)) < 3f) panelFollow = false; }
                var rot = Quaternion.Euler(0f, panelYaw, 0f);
                c.SetPositionAndRotation(eye.transform.position + rot * new Vector3(0f, 0f, menu ? 1.1f : 1.4f) * s, rot);
            }
            c.localScale = Vector3.one * (wide / 1920f * s);
            if (menu && Time.unscaledTime > nextIcons) { nextIcons = Time.unscaledTime + 0.25f; Icons(); KeepOnTop(); }
        }
        bool panelFollow = true;

        // The menu icons measure the cards in screen pixels, so give them the panel at pixel size for a moment.
        void Icons()
        {
            if (!icons) return;
            var t = canvas.transform; var p = t.position; var r = t.rotation; var s = t.localScale;
            t.SetPositionAndRotation(Vector3.zero, Quaternion.identity); t.localScale = Vector3.one;
            Canvas.ForceUpdateCanvases();
            icons.SendMessage("Refresh", SendMessageOptions.DontRequireReceiver);
            if (game.Paused) icons.SendMessage("AddButtonIcons", SendMessageOptions.DontRequireReceiver);
            t.SetPositionAndRotation(p, r); t.localScale = s;
        }

        // Drawn over the cockpit, otherwise the instrument panel would cut the menu in half.
        readonly Dictionary<Material, Material> onTop = new Dictionary<Material, Material>();
        readonly HashSet<Graphic> done = new HashSet<Graphic>();
        void KeepOnTop()
        {
            foreach (var g in canvas.GetComponentsInChildren<Graphic>(true))
            {
                if (!done.Add(g)) continue;
                var text = g as TMP_Text; var src = text ? text.fontSharedMaterial : g.material; if (!src) continue;
                if (!onTop.TryGetValue(src, out var m))
                {
                    m = new Material(src) { name = src.name + " (on top)" };
                    m.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
                    onTop[src] = m; onTop[m] = m;
                }
                if (text) text.fontSharedMaterial = m; else g.material = m;
            }
        }

        // The texts of the desktop game, with the controller's buttons in them.
        static readonly (string, string)[] words =
        {
            ("Press  E  to open the door", "Grab the door handle, or press A"), ("Press  O  to open the door", "Grab the handle and push or pull, or press A"), ("Press  O  to close the door", "Press A to close the door"), ("Press  E  to fly the R44 helicopter", "Grab the door, or press A, to fly the R44 helicopter"), ("Press  E ", "Press  A "), ("(H jumps straight in)", "\nLeft stick walk  \u00B7  right stick turn  \u00B7  A or grip: doors, get in"), ("press X to get out", "press A to get out"), ("then X to get out", "then A to get out"),
            ("X  get out", "A  get out"), ("Esc  ·  resume", "Menu button  ·  resume"), ("Hold B to brake", "Left trigger to brake"), ("hold B to brake", "left trigger to brake"), ("hold B for the rotor brake", "hold Y for the rotor brake"), ("I  engine", "X  engine"), ("B  rotor brake", "Y  rotor brake"),
            ("full throttle (Shift), pull up (S) at 50 kt", "push the throttle in, pull back at 50 kt"), ("throttle (Shift), steer (Q / E), brake (B)", "throttle, left stick steers, left trigger brakes"),
            ("collective Shift / Ctrl, cyclic W S A D, pedals Q / E", "right hand on the cyclic, left hand on the collective"), ("throttle down (Ctrl)", "throttle back"), ("flaps (F)", "flaps (X)"), ("I to restart", "press the left stick to restart")
        };
        public static string Say(string s)
        {
            if (!On || string.IsNullOrEmpty(s)) return s;
            foreach (var (a, b) in words) s = s.Replace(a, b);
            return s;
        }
    }

    // A keyboard that only exists inside the game. The controllers type on it, so everything that listens to a key
    // (doors, getting out, flaps, menus) works in the headset too, also on the Quest where there is no keyboard.
    [DefaultExecutionOrder(-1000)]
    public class VrKeys : MonoBehaviour
    {
        Keyboard board; readonly HashSet<Key> held = new HashSet<Key>(); readonly Dictionary<Key, int> tapped = new Dictionary<Key, int>(); bool dirty;
        void OnEnable() { board = InputSystem.AddDevice<Keyboard>("A3 VR keys"); board.MakeCurrent(); }
        void OnDisable() { if (board != null) InputSystem.RemoveDevice(board); }
        public void Tap(params Key[] ks) { foreach (var k in ks) tapped[k] = Time.frameCount + 2; dirty = true; }
        public void Hold(Key k, bool on) { if (on ? held.Add(k) : held.Remove(k)) dirty = true; }
        void Update()
        {
            board.MakeCurrent();
            List<Key> old = null; foreach (var kv in tapped) if (Time.frameCount >= kv.Value) (old ??= new List<Key>()).Add(kv.Key);
            if (old != null) { foreach (var k in old) tapped.Remove(k); dirty = true; }
            if (!dirty) return; dirty = false;
            var s = new KeyboardState(); foreach (var k in held) s.Set(k, true); foreach (var k in tapped.Keys) s.Set(k, true);
            InputState.Change(board, s);         // straight in, not as an event: events are dropped while Unity's window isn't in front
        }
    }
}
