using UnityEngine;
using UnityEngine.InputSystem;

namespace A3
{
    // Desktop camera for the flight test: pilot's eye (mouse look), chase view, or cinematic (cutscene drives it).
    [RequireComponent(typeof(Camera))]
    public class FlightCamera : MonoBehaviour
    {
        public enum Mode { Cockpit, Chase, Cinematic }
        public Mode mode = Mode.Cockpit;
        public Transform plane;
        [Tooltip("Pilot's eye in the left seat, model units (x right, y up, z forward).")]
        public Vector3 cockpitEye = new Vector3(-0.24f, 1.74f, 1.53f);
        public float cockpitFieldOfView = 74f;
        [Tooltip("Default downward glance in the cockpit (degrees) so the panel and pedals are in view.")]
        public float cockpitPitchDown = 6f;
        public bool allowLook;
        public bool lookNeedsRightMouse;      // true while the mouse is flying the plane
        public float mouseSensitivity = 0.12f;
        [Header("Chase camera")]
        [Min(1f)] public float chaseDistanceM = 10.5f;
        [Min(0f)] public float chaseHeightM = 2.8f;
        public float chasePitchDeg = 4f;
        [Min(0.01f)] public float followLag = 0.32f;
        [Range(0f, 1f)] public float pitchFollow = 0.7f;
        [Range(0f, 1f)] public float bankFollow = 0.70f;
        [Min(0.01f)] public float bankLagSeconds = 0.25f;
        public float baseFov = 66f, speedFovBoost = 4f;
        [Min(0f)] public float engineShakeDegrees = 0.06f, runwayShakeDegrees = 0.15f;
        [HideInInspector] public float shake;     // set by the weather (turbulence)

        [HideInInspector] public float lookYaw, lookPitch;
        // In VR the picture comes from the XR Origin; everything that asks for the flight camera gets that one.
        [System.NonSerialized] public Camera vrCamera;
        Camera own;
        public Camera Cam => vrCamera ? vrCamera : own;

        void Awake() { own = GetComponent<Camera>(); }

        const float Units = A3Options.WorldScale;
        // The aircraft is independently scaled (3.6 in FlightTest, versus 2.4 for the world).
        float AircraftUnits => Mathf.Max(0.01f, Mathf.Abs(plane.lossyScale.x));
        Transform chasePlane;
        CessnaFlight flight;
        Rigidbody planeRb;
        RaycastHit[] hits = new RaycastHit[16];
        bool snapped;
        float zoom = 1f, smoothZoom = 1f, lastOrbitInput, cameraRoll, rollVelocity;
        float headingYaw, headingPitch, yawVelocity, pitchVelocity;
        Vector3 lastCenter, boom, boomVelocity;

        public void SnapChase() { snapped = false; }

        Vector3 ChaseOffset(Vector3 center)
        {
            Vector3 forward = plane.forward;
            float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            if (snapped && Mathf.Abs(forward.y) > 0.999f) yaw = headingYaw;
            float pitch = -Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(pitch, -60f, 60f) * pitchFollow;
            // Back up in narrow windows so the wingtips remain in frame at neutral zoom.
            float framing = Cam.stereoEnabled ? 1f : Mathf.Clamp(1.35f / Cam.aspect, 1f, 2.5f);
            float scale = zoom * framing;
            smoothZoom = snapped ? Mathf.Lerp(smoothZoom, scale, 1f - Mathf.Exp(-9f * Time.deltaTime)) : scale;
            Vector3 target = new Vector3(0f, chaseHeightM, -chaseDistanceM) * (AircraftUnits * smoothZoom);
            if (!snapped)
            {
                headingYaw = yaw;
                headingPitch = pitch;
                boom = target;
                yawVelocity = pitchVelocity = 0f;
                boomVelocity = Vector3.zero;
            }
            else
            {
                headingYaw = Mathf.SmoothDampAngle(headingYaw, yaw, ref yawVelocity, followLag);
                headingPitch = Mathf.SmoothDamp(headingPitch, pitch, ref pitchVelocity, followLag);

                // Spring in the roll-free heading frame. Carry forward travel directly
                // so cruise speed can't stretch the boom by speed * lag.
                Quaternion heading = Quaternion.Euler(pitch, yaw, 0f);
                Vector3 travel = Quaternion.Inverse(heading) * (center - lastCenter);
                travel.z = 0f;
                // Scale both axes together. Otherwise the vertical clamp jumps during a zoom reset.
                if (boom.z < -0.001f) boom *= target.z / boom.z;
                boom -= travel;
                const float maxDrift = 0.75f * Units;
                boom.x = Mathf.Clamp(boom.x, -maxDrift, maxDrift);
                boom.y = Mathf.Clamp(boom.y, target.y - maxDrift, target.y + maxDrift);
                boom = Vector3.SmoothDamp(boom, target, ref boomVelocity, followLag);
            }
            lastCenter = center;

            // Apply mouse orbit after the spring, keeping clear of the vertical poles.
            float elevation = Mathf.Atan2(boom.y, -boom.z) * Mathf.Rad2Deg;
            float tilt = Mathf.Clamp(headingPitch + lookPitch * 0.6f, -75f - elevation, 80f - elevation);
            return Quaternion.Euler(tilt, headingYaw + lookYaw, 0f) * boom;
        }

        Vector3 ClearPath(Vector3 origin, Vector3 target)
        {
            Vector3 delta = target - origin;
            float distance = delta.magnitude;
            if (distance < 0.001f) return origin;
            Vector3 direction = delta / distance;
            // Cover the near plane, including its corners. A full buffer can omit the closest hit.
            int count;
            while ((count = Physics.SphereCastNonAlloc(origin, 0.3f * Units, direction, hits,
                       distance, Physics.AllLayers, QueryTriggerInteraction.Ignore)) == hits.Length)
                System.Array.Resize(ref hits, hits.Length * 2);

            for (int i = 0; i < count; i++)
            {
                var hit = hits[i];
                if ((planeRb && hit.rigidbody == planeRb) || hit.collider.transform.IsChildOf(plane)) continue;
                distance = Mathf.Min(distance, Mathf.Max(0f, hit.distance - 0.05f * Units));
            }
            return origin + direction * distance;
        }

        Vector3 ChasePosition(Vector3 center)
        {
            Vector3 target = center + ChaseOffset(center);
            const float clearance = 1.5f * Units;
            // SurfaceY casts down from y=60. Skip its allocating query above its reach.
            if (target.y < 60f + clearance)
                target.y = Mathf.Max(target.y, A3Options.SurfaceY(target.x, target.z, planeRb) + clearance);

            Vector3 pos = ClearPath(center, target);
            if (pos.y < 60f + clearance && (pos - target).sqrMagnitude > 0.0001f)
            {
                // A shortened boom may now sit over a different patch of terrain.
                float floor = A3Options.SurfaceY(pos.x, pos.z, planeRb) + clearance;
                if (pos.y < floor)
                {
                    pos.y = floor;
                    pos = ClearPath(center, pos);
                }
            }
            return pos;
        }

        void ChaseUpdate()
        {
            if (chasePlane != plane)
            {
                chasePlane = plane;
                planeRb = plane.GetComponent<Rigidbody>();
                flight = plane.GetComponent<CessnaFlight>();
                snapped = false;
            }

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.leftBracketKey.isPressed) zoom = Mathf.Clamp(zoom - Time.deltaTime * 0.8f, 0.82f, 2.2f);
                if (kb.rightBracketKey.isPressed) zoom = Mathf.Clamp(zoom + Time.deltaTime * 0.8f, 0.82f, 2.2f);
                if (kb.backslashKey.wasPressedThisFrame) zoom = 1f;
            }
            // Anchor at cabin height without letting bank swing the pivot sideways.
            Vector3 center = plane.position + Vector3.up * (1.6f * AircraftUnits);
            if ((center - lastCenter).sqrMagnitude > (11f * Units) * (11f * Units)) snapped = false;
            Cam.nearClipPlane = 0.3f;
            float speed = flight ? flight.Airspeed : planeRb ? planeRb.linearVelocity.magnitude : 0f;
            float targetFov = baseFov + speedFovBoost * Mathf.InverseLerp(30f, 120f, speed);
            if (!Cam.stereoEnabled) Cam.fieldOfView = snapped ? Mathf.Lerp(Cam.fieldOfView, targetFov, 1f - Mathf.Exp(-2f * Time.deltaTime)) : targetFov;

            Vector3 pos = ChasePosition(center);
            // A broadside orbit sees bank as pitch. Ease out roll as the view turns sideways.
            float bank = Mathf.Atan2(plane.right.y, plane.up.y) * Mathf.Rad2Deg;
            bank *= Cam.stereoEnabled ? 0f : bankFollow * Mathf.Cos(lookYaw * Mathf.Deg2Rad);
            if (!snapped) { cameraRoll = bank; rollVelocity = 0f; }
            else cameraRoll = Mathf.SmoothDampAngle(cameraRoll, bank, ref rollVelocity, bankLagSeconds);

            // Keep the same lower-middle framing when orbiting or pushed in by a wall.
            float trim = chasePitchDeg - Mathf.Atan2(chaseHeightM, chaseDistanceM) * Mathf.Rad2Deg;
            Vector3 view = center - pos;
            Quaternion aim = view.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(view, Vector3.up)
                : Quaternion.Euler(chasePitchDeg, headingYaw + lookYaw, 0f);
            bool grounded = flight && flight.Grounded;
            float vibration = flight ? engineShakeDegrees * flight.throttle * (grounded ? 1.8f : 1f) : 0f;
            if (grounded) vibration += runwayShakeDegrees * Mathf.InverseLerp(2f, 65f, flight.GroundSpeed);
            transform.SetPositionAndRotation(pos, aim * Quaternion.AngleAxis(cameraRoll, Vector3.forward)
                * Quaternion.Euler(trim, 0f, 0f) * Shake(0.6f, vibration));
            snapped = true;
        }

        Quaternion Shake(float deg, float runway = 0f)
        {
            if (Cam.stereoEnabled || (shake < 0.001f && runway <= 0f)) return Quaternion.identity;
            float t = Time.time * 9f, a = shake * deg + runway;
            return Quaternion.Euler((Mathf.PerlinNoise(t, 0.3f) - 0.5f) * a, (Mathf.PerlinNoise(t, 4.1f) - 0.5f) * a, (Mathf.PerlinNoise(t, 8.7f) - 0.5f) * a);
        }

        void LateUpdate()
        {
            const int glass = 1 << A3Look.GlassLayer;
            int mask = Cam.cullingMask;
            int nextMask = mode == Mode.Cockpit ? mask & ~glass : mask | glass;
            if (mask != nextMask) Cam.cullingMask = nextMask;

            if (!plane) return;
            if (mode != Mode.Chase) snapped = false;
            bool rmb = Mouse.current != null && Mouse.current.rightButton.isPressed;
            bool blocked = lookNeedsRightMouse && !rmb;
            if (!blocked && allowLook && Cursor.lockState == CursorLockMode.Locked && Mouse.current != null)
            {
                var d = Mouse.current.delta.ReadValue() * mouseSensitivity;
                lookYaw = Mathf.Clamp(lookYaw + d.x, -150f, 150f);
                lookPitch = Mathf.Clamp(lookPitch - d.y, -70f, 80f);
                if (Mouse.current.middleButton.wasPressedThisFrame) lookYaw = lookPitch = 0f;
                if (mode == Mode.Chase && d.sqrMagnitude > 0f) lastOrbitInput = Time.time;
            }
            if (mode == Mode.Chase ? Time.time - lastOrbitInput >= 2f : blocked)
            {
                float blend = 1f - Mathf.Exp(-4f * Time.deltaTime);
                lookYaw = Mathf.Lerp(lookYaw, 0f, blend);
                lookPitch = Mathf.Lerp(lookPitch, 0f, blend);
            }

            switch (mode)
            {
                case Mode.Cockpit:
                    Cam.nearClipPlane = 0.15f;
                    if (!Cam.stereoEnabled) Cam.fieldOfView = cockpitFieldOfView;
                    transform.SetPositionAndRotation(plane.TransformPoint(cockpitEye),
                        plane.rotation * Quaternion.Euler(lookPitch + cockpitPitchDown, lookYaw, 0f) * Shake(1.2f));
                    break;
                case Mode.Chase:
                    ChaseUpdate();
                    break;
            }
        }
    }
}
