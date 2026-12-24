using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace A3
{
    // Simple, forgiving flight model for the Cessna (keyboard for now, VR controls later).
    // All numbers are in Unity units. The plane is scaled up 2.4x to match the airport,
    // so speeds are 2.4x real metres per second. Wind and turbulence come from the weather.
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(CessnaParts))]
    public class CessnaFlight : MonoBehaviour
    {
        public bool controlEnabled;

        [Header("Engine")]
        public float maxThrust = 9f;           // acceleration at full throttle, standing still
        public float propSpeedLimit = 200f;    // thrust fades to zero at this airspeed
        [Range(0, 1)] public float throttle = 0.75f;

        [Header("Aerodynamics")]
        public float liftK = 0.00216f;         // lift acceleration = liftK * v^2 * CL
        public float cl0 = 0.30f, clPerRad = 5.0f, clMax = 1.5f;
        public float parasiteK = 1.68e-4f;     // drag = parasiteK * v^2 ...
        public float inducedK = 7500f;         // ... + inducedK * (lift/g)^2 / v^2
        public float sideGrip = 0.02f;         // kills sideslip
        public int flapStep;                   // 0..3 (0, 10, 20, 30 degrees)

        [Header("Handling (deg/s)")]
        public float pitchRate = 45f, rollRate = 80f;
        [Header("Rudder (Q / E)")]
        [Tooltip("Yaw rate at full rudder, degrees per second.")] public float rudderRate = 48f;
        [Tooltip("How quickly the pedals reach full deflection (per second).")] public float rudderResponse = 7f;
        [Tooltip("Roll into the turn caused by the rudder (dihedral), degrees per second.")] public float rudderRoll = 14f;
        [Tooltip("Nose-wheel steering turn rate on the ground at full pedal, rad/s.")] public float groundSteer = 0.8f;
        public float response = 4f;            // how quickly the rates are reached
        public float pitchStability = 2f, yawStability = 2.5f;

        [Header("Environment (set by the weather)")]
        public Vector3 wind;
        public float turbulence;

        [Header("Flight feel")]
        [Range(0,1)] public float feelAmount = 1f;
        public Vector2 gustInterval = new Vector2(4f, 12f);
        public Vector2 gustDuration = new Vector2(1f, 2f);
        [Range(0, 5)] public float gustVertical = 2.4f, gustLateral = 3f;
        [Range(0, 6)] public float gustRate = 4f;
        [Range(1.05f, 1.6f)] public float wobbleStallRatio = 1.3f;
        [Range(0.6f, 1.5f)] public float wobbleHz = 1.1f;
        [Range(0, 8)] public float wobbleRate = 5f, buffetRate = 3f;
        [Range(0, 3)] public float wobbleLateral = 1.4f;
        [Min(1f)] public float groundEffectHeight = 11f * 2.4f;
        [Range(0, 0.2f)] public float liftBoost = 0.12f;
        [Range(0, 0.5f)] public float inducedDragReduction = 0.25f;

        float nextGust, gustStart, gustLength;
        Vector2 gustDirection;

        [Header("External input (VR yoke / tests); used instead of the keyboard when enabled")]
        public bool externalInput;
        [Range(-1, 1)] public float extPitch, extRoll, extYaw;
        public bool extBrake;

        [Header("Mouse")]
        public bool mouseYoke = true;          // mouse moves the yoke; hold right mouse to look around instead
        public float mouseSensitivity = 0.0035f;
        Vector2 yoke;                          // x = roll, y = pitch (+ = pulled back)
        public void SetMouseYoke(bool on) { mouseYoke = on; yoke = Vector2.zero; }
        public float PitchInput => pitchIn;
        public float RollInput => rollIn;

        // Read by the HUD / instruments
        public float Airspeed { get; private set; }          // through the air
        public float GroundSpeed { get; private set; }
        public float VerticalSpeed { get; private set; }
        public float AngleOfAttack { get; private set; }
        public float Sideslip { get; private set; }           // radians
        public float HeightAboveGround { get; private set; }
        public bool Grounded => Time.time - lastWheelContact < 0.15f;
        public bool Stalling { get; private set; }
        public bool IsKinematic => rb && rb.isKinematic;
        public bool Braking => brakes;
        public Vector3 Velocity => rb ? rb.linearVelocity : Vector3.zero;
        public Vector3 KinematicVelocity { get; private set; }

        public event System.Action<string> Crashed;

        Rigidbody rb;
        CessnaParts parts;
        float pitchIn, rollIn, yawIn;
        bool brakes;
        float lastWheelContact = -10f;
        Vector3 lastPos;
        float aglTimer;
        readonly HashSet<Collider> wheelColliders = new HashSet<Collider>();
        Collider tailCollider;

        void Awake()
        {
            rb = GetComponent<Rigidbody>();
            parts = GetComponent<CessnaParts>();
            rb.mass = 1100f;
            rb.linearDamping = 0f;
            rb.angularDamping = 1.5f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            BuildColliders();
            lastPos = transform.position;
        }

        // Colliders in model units; the root scale makes them the right size.
        void BuildColliders()
        {
            var old = transform.Find("A3_Colliders");
            if (old) Destroy(old.gameObject);
            var go = new GameObject("A3_Colliders");
            go.transform.SetParent(transform, false);

            void Box(Vector3 c, Vector3 s) { var b = go.AddComponent<BoxCollider>(); b.center = c; b.size = s; }
            Box(new Vector3(0, 1.38f, 1.33f), new Vector3(1.15f, 1.36f, 5.26f));    // cabin + engine (z -1.30..3.96)
            Box(new Vector3(0, 1.50f, -3.41f), new Vector3(0.7f, 0.56f, 4.22f));    // tail cone, raised (z -5.52..-1.30, v12 longer tail)
            tailCollider = go.GetComponents<BoxCollider>()[1];
            Box(new Vector3(0, 2.10f, 0.99f), new Vector3(10.96f, 0.16f, 1.6f));    // wing
            Box(new Vector3(0, 1.47f, -4.45f), new Vector3(3.9f, 0.1f, 1.4f));     // tailplane (v12)
            Box(new Vector3(0, 2.38f, -4.95f), new Vector3(0.16f, 1.5f, 1.5f));    // fin + rudder (v12, taller)

            var tyre = new PhysicsMaterial("A3_Tyre")
            {
                dynamicFriction = 0.02f, staticFriction = 0.02f,
                frictionCombine = PhysicsMaterialCombine.Minimum, bounciness = 0f
            };
            void Wheel(Vector3 c, float r)
            {
                var s = go.AddComponent<SphereCollider>(); s.center = c; s.radius = r; s.sharedMaterial = tyre;
                wheelColliders.Add(s);
            }
            Wheel(new Vector3(-1.03f, 0.22f, 1.25f), 0.22f);
            Wheel(new Vector3(1.03f, 0.22f, 1.25f), 0.22f);
            Wheel(new Vector3(0f, 0.17f, 3.0f), 0.17f);
            SetCenterOfMass();
        }

        // Centre of mass just ahead of the main wheels, like the real aircraft (so it sits on its nose wheel).
        public void SetCenterOfMass()
        {
            Vector3 world = transform.TransformPoint(new Vector3(0f, 1.25f, 1.75f));
            rb.centerOfMass = Quaternion.Inverse(transform.rotation) * (world - transform.position);
        }

        public void SetKinematic(bool k)
        {
            rb.isKinematic = k;
            rb.interpolation = k ? RigidbodyInterpolation.None : RigidbodyInterpolation.Interpolate;
        }

        // Puts the plane somewhere in flight (after the cutscene, on crash, on R).
        public void PlaceInFlight(Vector3 pos, float headingDeg, float speed)
        {
            Place(pos, headingDeg);
            rb.linearVelocity = Quaternion.Euler(0, headingDeg, 0) * Vector3.forward * speed;
            flapStep = 0; parts.flapDegrees = 0f;
            throttle = 0.75f;
            parts.onGround = false;
        }

        // Puts the plane on the ground, standing still, engine at idle.
        public void PlaceOnGround(Vector3 pos, float headingDeg)
        {
            pos.y = A3Options.SurfaceY(pos.x, pos.z, rb, pos.y) + 0.03f;
            Place(pos, headingDeg);
            rb.linearVelocity = Vector3.zero;
            flapStep = 1; parts.flapDegrees = 10f;
            throttle = 0f;
            parts.onGround = true;
            lastWheelContact = Time.time;
        }

        void Place(Vector3 pos, float headingDeg)
        {
            SetKinematic(false);
            var rot = Quaternion.Euler(0, headingDeg, 0);
            rb.position = pos; rb.rotation = rot;
            transform.SetPositionAndRotation(pos, rot);
            rb.angularVelocity = Vector3.zero;
            pitchIn = rollIn = yawIn = 0;
            parts.engineRunning = true; starter = 0f;
            yoke = Vector2.zero;
            lastPos = pos;
        }

        void Update()
        {
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            KinematicVelocity = (transform.position - lastPos) / dt;
            lastPos = transform.position;
            if (rb.isKinematic) { GroundSpeed = new Vector2(KinematicVelocity.x, KinematicVelocity.z).magnitude; }

            aglTimer -= dt;
            if (aglTimer <= 0f)
            {
                aglTimer = 0.1f;
                var p = transform.position;
                HeightAboveGround = Mathf.Max(0f, p.y - A3Options.SurfaceY(p.x, p.z, rb, -1.2f));
            }

            if (!controlEnabled) return;
            var k = Keyboard.current;
            if (k == null) return;

            float tp = Axis(k.sKey.isPressed || k.downArrowKey.isPressed, k.wKey.isPressed || k.upArrowKey.isPressed);
            float tr = Axis(k.dKey.isPressed || k.rightArrowKey.isPressed, k.aKey.isPressed || k.leftArrowKey.isPressed);
            float ty = Axis(k.eKey.isPressed, k.qKey.isPressed);
            brakes = k.bKey.isPressed;

            // Mouse yoke (keyboard keys win while held). Wheel = throttle, middle click = centre yoke.
            var m = Mouse.current;
            if (m != null && mouseYoke && !externalInput)
            {
                bool flyWithMouse = Cursor.lockState == CursorLockMode.Locked && !m.rightButton.isPressed;
                if (flyWithMouse)
                {
                    var d = m.delta.ReadValue() * mouseSensitivity;
                    yoke.x = Mathf.Clamp(yoke.x + d.x, -1f, 1f);
                    yoke.y = Mathf.Clamp(yoke.y - d.y, -1f, 1f);
                }
                yoke.x = Mathf.MoveTowards(yoke.x, 0f, 0.25f * Time.deltaTime);   // ailerons drift back to centre
                if (m.middleButton.wasPressedThisFrame) yoke = Vector2.zero;
                if (tp == 0f) tp = yoke.y; else yoke.y = 0f;
                if (tr == 0f) tr = yoke.x; else yoke.x = 0f;
                float wheel = m.scroll.ReadValue().y;
                if (Mathf.Abs(wheel) > 0.01f) throttle = Mathf.Clamp01(throttle + Mathf.Sign(wheel) * 0.05f);
            }

            if (externalInput) { tp = extPitch; tr = extRoll; ty = extYaw; brakes = extBrake; }
            float rate = mouseYoke ? 8f : 3f;
            pitchIn = Mathf.MoveTowards(pitchIn, tp, rate * Time.deltaTime);
            rollIn = Mathf.MoveTowards(rollIn, tr, (rate + 1f) * Time.deltaTime);
            yawIn = Mathf.MoveTowards(yawIn, ty, (ty == 0f ? rudderResponse * 0.7f : rudderResponse) * Time.deltaTime);

            if (k.leftShiftKey.isPressed || k.equalsKey.isPressed) throttle += 0.5f * Time.deltaTime;
            if (k.leftCtrlKey.isPressed || k.minusKey.isPressed) throttle -= 0.5f * Time.deltaTime;
            throttle = Mathf.Clamp01(throttle);
            if (k.fKey.wasPressedThisFrame) flapStep = Mathf.Min(3, flapStep + 1);
            if (k.vKey.wasPressedThisFrame) flapStep = Mathf.Max(0, flapStep - 1);

            parts.pitch = pitchIn; parts.roll = rollIn; parts.yaw = yawIn;
            parts.throttle = throttle;
            parts.flapDegrees = Mathf.MoveTowards(parts.flapDegrees, flapStep * 10f, 4f * Time.deltaTime);   // electric flaps, ~7 s to full
            if (k.iKey.wasPressedThisFrame) ToggleEngine();
            parts.airspeedMs = Mathf.Max(0f, Airspeed) / A3Options.WorldScale;
            if (starter > 0f)
            {
                // starter motor: jerks the propeller round, then the engine catches
                starter -= Time.deltaTime;
                parts.engineRunning = true;
                parts.rpm01 = 0.05f + 0.018f * Mathf.Sin(Time.time * 26f);
                if (starter <= 0f) parts.rpm01 = 0.12f;
            }
            else if (parts.engineRunning)
            {
                // Idle about 760 rpm. The propeller has inertia: it surges up quickly and sags down over a couple of seconds.
                float rpmTarget = 0.28f + 0.72f * throttle;
                float lag = rpmTarget > parts.rpm01 ? 2.6f : 1.15f;
                parts.rpm01 = Mathf.Lerp(parts.rpm01, rpmTarget, 1f - Mathf.Exp(-lag * Time.deltaTime));
            }
            parts.onGround = Grounded;
        }

        float starter;
        public void ToggleEngine()
        {
            if (parts.engineRunning) { parts.engineRunning = false; starter = 0f; }
            else starter = 1.1f;
            var g = FindAnyObjectByType<A3FlightGame>();
            if (g) g.Banner(parts.engineRunning || starter > 0f ? "Engine start" : "Engine off  -  I to restart", 2.5f);
        }

        static float Axis(bool pos, bool neg) => (pos ? 1f : 0f) - (neg ? 1f : 0f);

        Vector2 Gust(float speed)
        {
            float t = Time.fixedTime;
            if (t >= nextGust)
            {
                if (nextGust > 0f)
                {
                    gustStart = t;
                    gustLength = Mathf.Max(0.2f, Random.Range(gustDuration.x, gustDuration.y));
                    gustDirection = new Vector2(Random.value < 0.5f ? -1f : 1f, Random.value < 0.5f ? -1f : 1f);
                }
                nextGust = t + Mathf.Max(gustLength, Random.Range(gustInterval.x, gustInterval.y));
            }
            if (t >= gustStart + gustLength) return Vector2.zero;
            float phase = (t - gustStart) / gustLength;
            float envelope = Mathf.SmoothStep(0f, 1f, 1f - Mathf.Abs(2f * phase - 1f));
            return gustDirection * (envelope * feelAmount * Mathf.Clamp01(0.08f + turbulence)
                * Mathf.InverseLerp(10f, 70f, speed));
        }

        void FixedUpdate()
        {
            bool feel = controlEnabled && !rb.isKinematic && !Grounded && feelAmount > 0f;
            if (!feel) nextGust = gustLength = 0f;
            if (rb.isKinematic) return;
            float dt = Time.fixedDeltaTime;
            Vector3 vel = rb.linearVelocity;
            GroundSpeed = new Vector2(vel.x, vel.z).magnitude;
            VerticalSpeed = vel.y;

            // Aerodynamics work on the air-relative velocity.
            Vector3 air = vel - wind;
            Vector2 gust = feel ? Gust(air.magnitude) : Vector2.zero;
            air -= Vector3.up * (gust.y * gustVertical) + transform.right * (gust.x * gustLateral);
            Vector3 lv = transform.InverseTransformDirection(air);
            float v = air.magnitude;
            Airspeed = v;
            bool ground = Grounded;

            float alpha = v > 1f ? Mathf.Atan2(-lv.y, lv.z) : 0f;     // + when the nose is above the flight path
            float beta = v > 1f ? Mathf.Atan2(lv.x, lv.z) : 0f;       // + when air comes from the right
            AngleOfAttack = alpha * Mathf.Rad2Deg;
            Sideslip = beta;

            // Lift coefficient with a soft stall past ~16 degrees.
            float flapCl = parts.flapDegrees / 10f * 0.12f;
            float cl = cl0 + flapCl + clPerRad * alpha;
            float stallAlpha = 0.28f;
            Stalling = alpha > stallAlpha && v > 5f && !ground;
            if (alpha > stallAlpha) cl = Mathf.Lerp(clMax + flapCl, 0.5f, Mathf.InverseLerp(stallAlpha, 0.55f, alpha));
            cl = Mathf.Clamp(cl, -1.0f, clMax + flapCl);

            float liftAcc = liftK * v * v * cl;
            float g = Physics.gravity.magnitude;
            // Level-flight stall speed with the current flap setting.
            float stallSpeed = Mathf.Sqrt(g / Mathf.Max(0.0001f, liftK * (clMax + flapCl)));
            float cushion = feel && liftAcc > 0f ? feelAmount
                * Mathf.SmoothStep(1f, 0f, HeightAboveGround / groundEffectHeight)
                * Mathf.InverseLerp(0.7f * stallSpeed, stallSpeed, lv.z) : 0f;
            Vector3 liftDir = v > 1f ? Vector3.Cross(air, transform.right).normalized : transform.up;
            rb.AddForce(liftDir * (liftAcc * (1f + cushion * liftBoost)), ForceMode.Acceleration);

            // Use unboosted lift so the squared term doesn't cancel the drag reduction.
            float flapDrag = 1f + 0.35f * flapStep;
            float induced = inducedK * Mathf.Pow(liftAcc / g, 2f) / Mathf.Max(v * v, 100f);
            float drag = parasiteK * flapDrag * v * v + induced * (1f - cushion * inducedDragReduction);
            if (v > 0.1f) rb.AddForce(-air / v * drag, ForceMode.Acceleration);

            float thrust = (parts.engineRunning && starter <= 0f ? throttle : 0f) * maxThrust * Mathf.Clamp01(1f - Mathf.Max(0f, lv.z) / propSpeedLimit);
            rb.AddForce(transform.forward * thrust, ForceMode.Acceleration);

            // Sideslip grip (the fin in the air; the tyres on the ground)
            Vector3 lvGround = transform.InverseTransformDirection(vel);
            rb.AddForce(-transform.right * lv.x * sideGrip * v, ForceMode.Acceleration);
            if (ground) rb.AddForce(-transform.right * lvGround.x * 6f, ForceMode.Acceleration);

            // Rolling resistance and brakes
            float gs = vel.magnitude;
            if (ground && gs > 0.05f)
            {
                float decel = 0.35f + (brakes ? 9f : 0f);
                rb.AddForce(-vel / gs * Mathf.Min(decel, gs / dt), ForceMode.Acceleration);
            }

            // Turbulence: bumps that grow with airspeed
            if (turbulence > 0.001f && !ground)
            {
                float t = Time.time;
                float sp = Mathf.Clamp01(v / 60f);
                Vector3 bump = new Vector3(Mathf.PerlinNoise(t * 1.3f, 0.1f) - 0.5f, Mathf.PerlinNoise(t * 1.1f, 5.7f) - 0.5f, 0f);
                rb.AddForce(Vector3.up * bump.y * turbulence * 14f * sp + transform.right * bump.x * turbulence * 6f * sp, ForceMode.Acceleration);
                Vector3 tq = new Vector3(Mathf.PerlinNoise(t * 1.9f, 2.2f) - 0.5f, Mathf.PerlinNoise(t * 1.6f, 9.1f) - 0.5f, Mathf.PerlinNoise(t * 2.3f, 4.4f) - 0.5f);
                rb.AddRelativeTorque(tq * turbulence * 1.6f * sp, ForceMode.Acceleration);
            }

            // Rotation: the keys ask for a turn rate, stability keeps the nose on the flight path.
            float eff = Mathf.Clamp01((v - 15f) / 45f);
            float bank = Mathf.Asin(Mathf.Clamp(-transform.right.y, -1f, 1f));
            float loadFactor = 1f / Mathf.Max(Mathf.Cos(bank), 0.45f);
            float trimAlpha = v > 20f ? Mathf.Clamp((g * loadFactor / (liftK * v * v) - cl0 - flapCl) / clPerRad, -0.05f, 0.16f) : 0f;
            float stab = ground ? 0f : (alpha - trimAlpha) * pitchStability;
            Vector3 targetLocal = new Vector3(
                (-pitchIn * pitchRate * Mathf.Deg2Rad + stab) * eff,
                (yawIn * rudderRate * Mathf.Deg2Rad + (ground ? 0f : beta * yawStability * (1f - 0.65f * Mathf.Abs(yawIn)))) * eff,
                (-rollIn * rollRate * Mathf.Deg2Rad - (ground ? 0f : yawIn * rudderRoll * Mathf.Deg2Rad)) * eff);
            if (ground)
            {
                targetLocal.x = Mathf.Min(targetLocal.x, 0.3f);
                float pitchDeg = -Mathf.DeltaAngle(0f, transform.eulerAngles.x);
                if (pitchDeg > 10f) targetLocal.x = Mathf.Max(targetLocal.x, 0f);   // stop before a tail strike
                targetLocal.y += yawIn * groundSteer * Mathf.Clamp01(gs / 4f) * (1f - eff * 0.5f);   // nosewheel steering
                targetLocal.z *= 0.3f;
            }
            // Feed bounded rate offsets through the same damped controller as pilot inputs.
            if (feel)
            {
                targetLocal += new Vector3(-0.6f * gust.y, 0f, -gust.x) * (gustRate * Mathf.Deg2Rad);
                if (GroundSpeed > 5f && v < stallSpeed * wobbleStallRatio)
                {
                    float slow = feelAmount * Mathf.InverseLerp(stallSpeed * wobbleStallRatio, stallSpeed, v)
                        * Mathf.InverseLerp(5f, 20f, GroundSpeed);
                    float t = Time.fixedTime * wobbleHz;
                    float sway = slow * (2f * Mathf.PerlinNoise(t, 3.7f) - 1f);
                    float buffet = slow * Mathf.InverseLerp(0.72f * stallAlpha, stallAlpha, alpha)
                        * (2f * Mathf.PerlinNoise(t * 4f, 8.2f) - 1f);
                    rb.AddForce(transform.right * (sway * wobbleLateral), ForceMode.Acceleration);
                    targetLocal.z -= sway * wobbleRate * Mathf.Deg2Rad * Mathf.InverseLerp(0.7f, 0.35f, Mathf.Abs(bank));
                    targetLocal.x += buffet * buffetRate * Mathf.Deg2Rad;
                }
            }
            Vector3 currentLocal = transform.InverseTransformDirection(rb.angularVelocity);
            Vector3 corr = (targetLocal - currentLocal) * response;
            if (ground && eff < 0.05f) corr.x = corr.z = 0f;   // let the gear sit naturally when slow
            rb.AddRelativeTorque(corr, ForceMode.Acceleration);
        }

        void OnCollisionStay(Collision c) { CheckWheels(c); }

        void OnCollisionEnter(Collision c)
        {
            CheckWheels(c);
            if (!controlEnabled || rb.isKinematic) return;
            float impact = 0f; bool bodyHit = false;
            foreach (var cp in c.contacts)
            {
                float n = Mathf.Abs(Vector3.Dot(c.relativeVelocity, cp.normal));
                impact = Mathf.Max(impact, n);
                if (wheelColliders.Contains(cp.thisCollider)) continue;
                if (cp.thisCollider == tailCollider && n < 10f) continue;   // a tail scrape, not a crash
                bodyHit = true;
            }
            if ((bodyHit && (rb.linearVelocity.magnitude > 12f || impact > 6f)) || impact > 14f)
                Crashed?.Invoke(bodyHit ? "Crashed!" : "Hard landing!");
        }

        void CheckWheels(Collision c)
        {
            foreach (var cp in c.contacts)
                if (wheelColliders.Contains(cp.thisCollider)) { lastWheelContact = Time.time; break; }
        }
    }
}
