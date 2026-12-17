using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace A3
{
    // Short scripted takeoff: engine start in the hangar, line up, takeoff roll and climb-out
    // from several camera angles, then a fade to cruise altitude where the player takes over.
    public class TakeoffCutscene : MonoBehaviour
    {
        [Header("Runway (world)")]
        public Vector3 runwayStart = new Vector3(455f, 0.18f, 147.4f);
        public float runwayHeading = 270f;      // degrees, 270 = towards -X
        public float runwayLength = 540f;

        [Header("Takeoff")]
        public float rollAccel = 6f;            // units/s^2
        public float rotateSpeed = 58f;
        public float climbSpeed = 78f;
        public float climbAngle = 9f;

        [Header("Hand-over")]
        public float cruiseAltitude = 420f;
        public float cruiseSpeed = 92f;

        public bool Running { get; private set; }

        A3FlightGame game;
        CessnaFlight flight;
        CessnaParts parts;
        FlightCamera cam;
        bool skip;

        // Takeoff state
        float s, h, v, pitchDeg, gammaDeg, airborneTime;
        bool airborne;
        Vector3 fwd, right;
        Quaternion head;

        public void SetRunway(RunwayInfo r)
        {
            runwayStart = r.start;
            runwayStart.y = A3Options.SurfaceY(r.start.x, r.start.z, null, r.start.y);
            runwayHeading = r.heading;
            runwayLength = r.length;
            runwayName = r.name;
        }

        string runwayName = "27L";

        public IEnumerator Play(A3FlightGame g)
        {
            game = g; flight = g.plane; parts = g.parts; cam = g.flightCam;
            Running = true; skip = false;
            var t = flight.transform;
            flight.controlEnabled = false;
            flight.SetKinematic(true);
            game.Letterbox = true;
            parts.flapDegrees = 10f; parts.onGround = true;

            // 1. Engine start in the hangar (cockpit view).
            cam.mode = FlightCamera.Mode.Cockpit; cam.allowLook = false; cam.lookYaw = cam.lookPitch = 0;
            game.Caption("Engine start");
            yield return Run(3.0f, k =>
            {
                parts.rpm01 = Mathf.SmoothStep(0f, 0.35f, k);
                parts.throttle = Mathf.Lerp(0f, 0.2f, k);
            });

            // 2. Taxi out of the hangar.
            Vector3 p0 = t.position; float d = 0f, tv = 0f;
            game.Caption("Taxi to runway " + runwayName);
            yield return Run(3.0f, k =>
            {
                tv = Mathf.Lerp(0f, 7f, k);
                d += tv * Time.deltaTime;
                t.position = p0 + t.forward * d;
                parts.throttle = 0.3f; parts.rpm01 = 0.45f;
            });
            if (!skip) yield return game.Fade(1f, 0.7f, Color.black);

            // 3. Lined up on the runway.
            head = Quaternion.Euler(0, runwayHeading, 0);
            fwd = head * Vector3.forward; right = head * Vector3.right;
            s = h = v = pitchDeg = gammaDeg = airborneTime = 0f; airborne = false;
            ApplyPose();
            game.Caption("Runway " + runwayName + ", cleared for takeoff");
            if (!skip) yield return game.Fade(0f, 0.7f, Color.black);
            yield return Run(2.5f, k =>
            {
                parts.throttle = Mathf.SmoothStep(0.3f, 1f, k);
                parts.rpm01 = Mathf.SmoothStep(0.45f, 1f, k);
            });

            // 4. Side shot: low camera next to the runway, panning as the plane rushes past.
            cam.mode = FlightCamera.Mode.Cinematic;
            Vector3 sideCam = runwayStart + fwd * 150f - right * 26f + Vector3.up * 2.5f;
            cam.transform.position = sideCam;
            cam.Cam.fieldOfView = 45f;
            yield return RunUntil(() => s > 190f, 9f, () =>
            {
                Step(Time.deltaTime);
                AimAt(flight.transform.position + Vector3.up * 3f, 6f);
            });

            // 5. Chase from behind-left: rotation and lift-off.
            cam.Cam.fieldOfView = 60f;
            Vector3 chaseVel = Vector3.zero;
            cam.transform.position = ChasePoint(new Vector3(-16f, 10f, -44f));
            yield return RunUntil(() => airborne && airborneTime > 2.5f, 12f, () =>
            {
                Step(Time.deltaTime);
                cam.transform.position = Vector3.SmoothDamp(cam.transform.position, ChasePoint(new Vector3(-16f, 10f, -44f)), ref chaseVel, 0.04f);
                AimAt(flight.transform.position + fwd * 14f, 20f);
            });

            // 6. Wide shot from the ground past the runway end: the plane climbs over the camera.
            Vector3 endCam = runwayStart + fwd * (runwayLength + 90f) + right * 40f + Vector3.up * 3f;
            cam.transform.position = endCam;
            cam.Cam.fieldOfView = 50f;
            AimAt(flight.transform.position, 1000f);
            float camS = runwayLength + 90f;
            yield return RunUntil(() => s > camS + 140f, 9f, () =>
            {
                Step(Time.deltaTime);
                AimAt(flight.transform.position, 5f);
            });

            // 7. High chase, looking over the plane at the land ahead.
            cam.Cam.fieldOfView = 62f;
            cam.transform.position = ChasePoint(new Vector3(28f, 14f, -40f));
            chaseVel = Vector3.zero;
            yield return Run(4.5f, k =>
            {
                Step(Time.deltaTime);
                parts.flapDegrees = Mathf.MoveTowards(parts.flapDegrees, 0f, 6f * Time.deltaTime);
                cam.transform.position = Vector3.SmoothDamp(cam.transform.position, ChasePoint(new Vector3(28f, 14f, -40f)), ref chaseVel, 0.05f);
                AimAt(flight.transform.position + fwd * 120f, 4f);
            });

            // 8. Fade out, continue at cruise altitude, hand over.
            yield return game.Fade(1f, skip ? 0.3f : 1.0f, new Color(0.85f, 0.88f, 0.92f));
            Vector3 cruisePos = flight.transform.position;
            if (cruisePos.y < 50f) cruisePos = runwayStart + fwd * (runwayLength + 900f);   // skipped early
            cruisePos += fwd * 250f;
            cruisePos.y = cruiseAltitude;
            flight.PlaceInFlight(cruisePos, runwayHeading, cruiseSpeed);
            parts.flapDegrees = 0f; parts.onGround = false;
            parts.throttle = flight.throttle; parts.rpm01 = 0.35f + 0.65f * flight.throttle;
            cam.Cam.fieldOfView = 70f;
            cam.mode = FlightCamera.Mode.Cockpit; cam.lookYaw = cam.lookPitch = 0f;
            game.Letterbox = false;
            game.Caption(null);
            yield return new WaitForSeconds(0.4f);   // let the world catch up under the fade
            yield return game.Fade(0f, 1.2f, new Color(0.85f, 0.88f, 0.92f));
            Running = false;
        }

        void Update()
        {
            if (Running && Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame) skip = true;
        }

        // Kinematic takeoff path.
        void Step(float dt)
        {
            if (!airborne)
            {
                v += rollAccel * dt;
                if (v > rotateSpeed) pitchDeg = Mathf.MoveTowards(pitchDeg, climbAngle + 1f, 6f * dt);
                parts.pitch = v > rotateSpeed ? 0.6f : 0f;
                if (pitchDeg > 6f) airborne = true;
            }
            else
            {
                airborneTime += dt;
                v = Mathf.MoveTowards(v, climbSpeed, 2.5f * dt);
                gammaDeg = Mathf.MoveTowards(gammaDeg, climbAngle, 3f * dt);
                pitchDeg = Mathf.MoveTowards(pitchDeg, gammaDeg + 2f, 2f * dt);
                parts.pitch = Mathf.MoveTowards(parts.pitch, 0.15f, dt);
                parts.onGround = false;
            }
            float gr = gammaDeg * Mathf.Deg2Rad;
            s += v * Mathf.Cos(gr) * dt;
            h += v * Mathf.Sin(gr) * dt;
            ApplyPose();
        }

        void ApplyPose()
        {
            var t = flight.transform;
            t.SetPositionAndRotation(runwayStart + fwd * s + Vector3.up * h, head * Quaternion.Euler(-pitchDeg, 0, 0));
        }

        Vector3 ChasePoint(Vector3 offset) => flight.transform.position + head * offset;

        void AimAt(Vector3 target, float sharpness)
        {
            var want = Quaternion.LookRotation(target - cam.transform.position, Vector3.up);
            cam.transform.rotation = Quaternion.Slerp(cam.transform.rotation, want, 1f - Mathf.Exp(-sharpness * Time.deltaTime));
        }

        IEnumerator Run(float duration, Action<float> body)
        {
            float t = 0f;
            while (t < duration && !skip)
            {
                t += Time.deltaTime;
                body(Mathf.Clamp01(t / duration));
                yield return null;
            }
        }

        IEnumerator RunUntil(Func<bool> done, float maxTime, Action body)
        {
            float t = 0f;
            while (!done() && t < maxTime && !skip)
            {
                t += Time.deltaTime;
                body();
                yield return null;
            }
        }
    }
}
