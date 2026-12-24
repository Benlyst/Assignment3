using System.Collections;
using System.Collections.Generic;
using A3;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace A3Extras
{
    // Boarding animation made in code, no animation clips needed:
    // walk to the door -> open it -> climb in -> sit down -> pull the door shut.
    // A3FlightGame.Board() waits for Play() and then continues with its own fade and menu.
    // Attach to an empty GameObject.
    public class PlaneBoarding : MonoBehaviour
    {
        [Tooltip("Empty child of the flyable Cessna, on top of the pilot seat. Empty = estimated.")]
        [SerializeField] private Transform seatPoint;
        [Tooltip("Show the boarding from a separate camera behind the left wing.")]
        [SerializeField] private bool useBoardingCamera = true;

        [Header("Seconds")]
        [Min(0.1f)] [SerializeField] private float openSeconds = 1.2f;
        [Min(0.1f)] [SerializeField] private float climbSeconds = 2.2f;
        [Min(0.1f)] [SerializeField] private float closeSeconds = 1.1f;

        [Header("Optional sounds")]
        [SerializeField] private AudioSource openSound;
        [SerializeField] private AudioSource closeSound;

        private A3FlightGame game;
        private Transform body;
        private Transform plane;
        private Animator animator;
        private bool posing;
        private float size = 1f;       // 1 = a normal person, the airport is built larger
        private float hand;            // 0..1, left hand on the door handle
        private float sit;             // 0..1, sitting pose
        private float step;            // 0..1, right leg lifted
        private float bend;            // degrees, upper body forward
        private float lean;            // degrees, upper body to the left

        public IEnumerator Play(A3FlightGame flightGame)
        {
            game = flightGame;
            body = game.playerBody;
            plane = game.plane.transform;
            animator = body != null ? body.GetComponentInChildren<Animator>() : null;

            if (animator == null || !animator.isHuman)
            {
                Debug.LogWarning("PlaneBoarding: the player needs a Humanoid Animator. Only the door is animated.", this);
                yield return MoveDoor(0f, game.doorOpenAngle, openSeconds, openSound);
                yield return MoveDoor(game.doorOpenAngle, 0f, closeSeconds, closeSound);
                yield break;
            }

            TakeControl();
            hand = sit = step = bend = lean = 0f;
            posing = true;

            // 1. Stand next to the handle, behind the arc of the opening door.
            Vector3 handle = game.parts.DoorHandleWorld(true);
            Vector3 stand = handle - plane.right * (0.75f * size) - plane.forward * (0.25f * size);
            stand.y = Ground(stand);

            // Coming from the other side the player would walk through the cabin, so cut instead.
            bool otherSide = Vector3.Dot(body.position - handle, plane.right) > 0f;
            if (otherSide)
            {
                yield return game.Fade(1f, 0.3f, Color.black);
                body.position = stand - plane.right * (1.5f * size);
            }
            if (useBoardingCamera) CreateCamera(handle);
            game.Letterbox = true;
            if (otherSide) yield return game.Fade(0f, 0.3f, Color.black);
            yield return WalkTo(stand);
            yield return Turn(Flat(plane.right), 0.3f);

            // 2. Take the handle and open the door.
            yield return Run(0.4f, t => hand = t);
            yield return Run(openSeconds, t =>
            {
                if (t < 0.05f) PlayOnce(openSound);
                game.parts.doorLeftDeg = game.doorOpenAngle * t;
                hand = 1f - Mathf.InverseLerp(0.6f, 1f, t);
            });

            // 3. Climb in, turn to the front and sit down.
            Vector3 hips = animator.GetBoneTransform(HumanBodyBones.Hips).position;
            Vector3 hipsLocal = Quaternion.Inverse(body.rotation) * (hips - body.position);
            Quaternion fromRotation = body.rotation;
            Quaternion toRotation = plane.rotation;
            Vector3 from = body.position;
            Vector3 to = Seat(handle) - toRotation * hipsLocal;
            Vector3 middle = new Vector3(handle.x, Mathf.Max(from.y, to.y) + 0.15f * size, handle.z);
            yield return Run(climbSeconds, t =>
            {
                body.position = Vector3.Lerp(Vector3.Lerp(from, middle, t), Vector3.Lerp(middle, to, t), t);
                body.rotation = Quaternion.Slerp(fromRotation, toRotation, Mathf.InverseLerp(0.4f, 0.95f, t));
                step = Mathf.Sin(Mathf.Clamp01(t / 0.6f) * Mathf.PI);
                bend = 35f * Mathf.Sin(t * Mathf.PI);
                sit = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 1f, t));
            });

            // 4. Reach out and pull the door shut.
            yield return Run(0.45f, t => { hand = t; lean = 18f * t; });
            yield return Run(closeSeconds, t =>
            {
                game.parts.doorLeftDeg = game.doorOpenAngle * (1f - t);
                lean = 18f * (1f - t);
            });
            game.parts.doorLeftDeg = 0f;
            PlayOnce(closeSound);
            yield return Run(0.4f, t => hand = 1f - t);
            yield return new WaitForSeconds(0.3f);
            game.Letterbox = false;
            // Keep posing: A3FlightGame fades to black and then switches the player off.
        }

        private void TakeControl()
        {
            // The player is switched off after boarding, so these stay off.
            foreach (MonoBehaviour m in body.GetComponents<MonoBehaviour>()) m.enabled = false;
            CharacterController cc = body.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;

            Transform head = animator.GetBoneTransform(HumanBodyBones.Head);
            size = Mathf.Max(0.1f, (head.position.y - body.position.y) / 1.55f);
            SetFloat("MotionSpeed", 1f);
            SetFloat("Speed", 0f);
        }

        private Vector3 Seat(Vector3 closedHandle)
        {
            if (seatPoint != null) return seatPoint.position + plane.up * (0.1f * size);
            float s = plane.lossyScale.x;
            return closedHandle + plane.right * (0.3f * s) + plane.forward * (0.3f * s) - plane.up * (0.1f * s);
        }

        private float Ground(Vector3 p)
        {
            return A3Options.SurfaceY(p.x, p.z, game.plane.GetComponent<Rigidbody>(), body.position.y);
        }

        private IEnumerator WalkTo(Vector3 target)
        {
            float speed = 2f * size;
            float timeLeft = 8f;
            SetFloat("Speed", 2f);
            while (timeLeft > 0f)
            {
                timeLeft -= Time.deltaTime;
                Vector3 way = Flat(target - body.position);
                if (way.magnitude < 0.05f * size) break;
                Vector3 p = body.position + Vector3.ClampMagnitude(way, speed * Time.deltaTime);
                p.y = Mathf.MoveTowards(body.position.y, target.y, speed * Time.deltaTime);
                body.position = p;
                body.rotation = Quaternion.RotateTowards(body.rotation, Quaternion.LookRotation(way), 360f * Time.deltaTime);
                yield return null;
            }
            SetFloat("Speed", 0f);
        }

        private IEnumerator Turn(Vector3 direction, float seconds)
        {
            Quaternion from = body.rotation, to = Quaternion.LookRotation(direction);
            yield return Run(seconds, t => body.rotation = Quaternion.Slerp(from, to, t));
        }

        private IEnumerator MoveDoor(float from, float to, float seconds, AudioSource sound)
        {
            PlayOnce(sound);
            yield return Run(seconds, t => game.parts.doorLeftDeg = Mathf.Lerp(from, to, t));
        }

        // Calls f with a smooth 0..1 value.
        private static IEnumerator Run(float seconds, System.Action<float> f)
        {
            for (float t = 0f; t < seconds; t += Time.deltaTime)
            {
                f(Mathf.SmoothStep(0f, 1f, t / seconds));
                yield return null;
            }
            f(1f);
        }

        private void CreateCamera(Vector3 handle)
        {
            Camera main = Camera.main;
            if (main == null) return;
            GameObject go = new GameObject("Boarding Camera");
            Camera cam = go.AddComponent<Camera>();
            cam.CopyFrom(main);
            cam.depth = main.depth + 10f;
            cam.fieldOfView = 50f;
            cam.GetUniversalAdditionalCameraData().renderPostProcessing =
                main.GetUniversalAdditionalCameraData().renderPostProcessing;

            Vector3 position = handle - plane.right * (3.2f * size) - plane.forward * (2.6f * size);
            position.y = Ground(position) + 1.7f * size;
            go.transform.position = position;
            go.transform.LookAt(handle + plane.forward * (0.3f * size));
        }

        // ---------------------------------------------------------------- pose
        // Runs after the Animator, so it changes the idle pose of this frame.
        private void LateUpdate()
        {
            if (!posing || animator == null || !animator.gameObject.activeInHierarchy) return;
            Vector3 forward = body.forward, up = body.up, right = body.right;

            Transform spine = Bone(HumanBodyBones.Spine);
            if (spine != null)
                spine.rotation = Quaternion.AngleAxis(bend, right) * Quaternion.AngleAxis(lean, forward) * spine.rotation;

            Vector3 thigh = forward + up * 0.05f, shin = forward * 0.35f - up;
            Leg(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, thigh, shin, sit);
            Leg(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, thigh, shin, Mathf.Max(sit, step));

            Vector3 upperArm = forward * 0.5f - up;
            Leg(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, upperArm, forward, sit);
            Leg(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, upperArm, forward, sit);

            if (hand > 0f) ReachWithLeftHand(game.parts.DoorHandleWorld(true), -up - right * 0.3f, hand);
        }

        private Transform Bone(HumanBodyBones b)
        {
            return animator.GetBoneTransform(b);
        }

        // Points a limb (leg or arm) in two given directions.
        private void Leg(HumanBodyBones a, HumanBodyBones b, HumanBodyBones c, Vector3 first, Vector3 second, float weight)
        {
            if (weight <= 0f) return;
            Aim(Bone(a), Bone(b), first, weight);
            Aim(Bone(b), Bone(c), second, weight);
        }

        private static void Aim(Transform bone, Transform child, Vector3 direction, float weight)
        {
            if (bone == null || child == null) return;
            Quaternion turn = Quaternion.FromToRotation(child.position - bone.position, direction);
            bone.rotation = Quaternion.Slerp(Quaternion.identity, turn, weight) * bone.rotation;
        }

        private void ReachWithLeftHand(Vector3 target, Vector3 elbowSide, float weight)
        {
            Transform upper = Bone(HumanBodyBones.LeftUpperArm);
            Transform lower = Bone(HumanBodyBones.LeftLowerArm);
            Transform palm = Bone(HumanBodyBones.LeftHand);
            if (upper == null || lower == null || palm == null) return;

            float a = Vector3.Distance(upper.position, lower.position);
            float b = Vector3.Distance(lower.position, palm.position);
            Vector3 way = target - upper.position;
            float d = Mathf.Clamp(way.magnitude, Mathf.Abs(a - b) + 0.001f, (a + b) * 0.999f);
            Vector3 dir = way.normalized;
            Vector3 side = Vector3.ProjectOnPlane(elbowSide, dir).normalized;

            // Triangle shoulder - elbow - hand.
            float along = (a * a + d * d - b * b) / (2f * d);
            float across = Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
            Vector3 elbow = upper.position + dir * along + side * across;
            Vector3 end = upper.position + dir * d;
            Aim(upper, lower, elbow - upper.position, weight);
            Aim(lower, palm, end - lower.position, weight);
        }

        private void SetFloat(string parameter, float value)
        {
            foreach (AnimatorControllerParameter p in animator.parameters)
                if (p.name == parameter && p.type == AnimatorControllerParameterType.Float)
                    animator.SetFloat(parameter, value);
        }

        private static void PlayOnce(AudioSource source)
        {
            if (source != null && !source.isPlaying) source.Play();
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }
    }
}