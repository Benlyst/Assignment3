using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace A3Extras
{
    // Attach to an empty GameObject placed exactly at the door hinge, together with
    // a Box Collider (Is Trigger) that covers both sides of the door.
    // The door does not need to be a child of this object.
    [RequireComponent(typeof(Collider))]
    public class SwingDoor : MonoBehaviour
    {
        [Tooltip("The door itself. Do not put the handle here.")]
        [SerializeField] private Transform[] parts = new Transform[0];
        [Tooltip("Use a negative value to swing the other way.")]
        [SerializeField] private float openAngle = 90f;
        [Tooltip("Tick this if the door is already open in the scene.")]
        [SerializeField] private bool modelIsOpen;
        [Min(0.1f)] [SerializeField] private float secondsToOpen = 1f;

        [Header("Handle")]
        [Tooltip("The door handle(s). They turn down first, then the door swings.")]
        [SerializeField] private Transform[] handles = new Transform[0];
        [Tooltip("Use a negative value if the handle turns up instead of down.")]
        [SerializeField] private float handleAngle = 50f;
        [Min(0.05f)] [SerializeField] private float handleSeconds = 0.5f;
        [Tooltip("Optional: empty GameObject where the handle joins the door. Empty = estimated.")]
        [SerializeField] private Transform handlePivot;

        [Header("Optional")]
        [Tooltip("On = press O while near the door. Off = opens automatically.")]
        [SerializeField] private bool pressOToOpen = true;
        [Tooltip("Off = the door stays open until O is pressed again.")]
        [SerializeField] private bool closeWhenPlayerLeaves = false;
        [SerializeField] private AudioSource handleSound;
        [SerializeField] private AudioSource doorSound;

        private Pose[] partStart;
        private Pose[] handleStart;
        private Vector3 hinge;
        private Vector3 handleCenter;
        private Vector3 handleAxis;
        private int playersInside;
        private bool open;
        private bool handleTurned = true;
        private float handleProgress;
        private float progress;
        private float restAt = 1f;     // how far open it stays, less than 1 after letting go of it by hand
        private bool held;
        private float heldAt;

        // Used by A3Doors and A3VR (prompt on the screen, opening the door by hand in VR).
        public static SwingDoor Chosen;     // with two doors side by side, only this one listens to O
        public bool PlayerNear => playersInside > 0;
        public bool UsesKey => pressOToOpen;
        public bool InHand => held;
        public bool IsOpen => open;
        public float Progress => progress;
        public float OpenAngle => openAngle;
        public Vector3 Hinge => hinge;
        public Transform[] Parts => parts;
        public Vector3 HandlePoint
        {
            get
            {
                foreach (Transform h in handles)
                {
                    Renderer r = h != null ? h.GetComponentInChildren<Renderer>() : null;
                    if (r != null) return r.bounds.center;
                }
                return hinge;
            }
        }
        public void SetSeconds(float seconds) { secondsToOpen = Mathf.Max(0.1f, seconds); }

        // The hand has the handle: 0 = shut, 1 = fully open.
        public void Hold(float amount)
        {
            if (!held && progress <= 0f && doorSound != null) doorSound.Play();
            held = true;
            handleTurned = true;
            heldAt = Mathf.Clamp01(amount);
        }

        // Stays where you let go of it, or falls shut when it was almost closed.
        public void LetGo()
        {
            if (!held) return;
            held = false;
            open = progress > 0.12f;
            restAt = open ? progress : 1f;
        }

        private void Start()
        {
            hinge = transform.position;
            partStart = SavePoses(parts);
            handleStart = SavePoses(handles);
            FindHandleCenter();
            Apply();
        }

        private static Pose[] SavePoses(Transform[] list)
        {
            Pose[] poses = new Pose[list.Length];
            for (int i = 0; i < list.Length; i++)
                if (list[i] != null) poses[i] = new Pose(list[i].position, list[i].rotation);
            return poses;
        }

        private void FindHandleCenter()
        {
            Renderer handleRenderer = null;
            foreach (Transform h in handles)
                if (h != null && handleRenderer == null) handleRenderer = h.GetComponentInChildren<Renderer>();
            if (handlePivot == null && handleRenderer == null) return;

            handleCenter = handlePivot != null ? handlePivot.position : handleRenderer.bounds.center;
            Vector3 alongDoor = Vector3.ProjectOnPlane(handleCenter - hinge, Vector3.up).normalized;

            // Without a pivot, use the end of the handle that is farthest from the hinge.
            if (handlePivot == null)
            {
                Vector3 e = handleRenderer.bounds.extents;
                handleCenter += alongDoor * Mathf.Max(e.x, e.z);
            }
            handleAxis = Vector3.Cross(Vector3.up, alongDoor);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!PlayerCheck.IsPlayer(other)) return;
            playersInside++;
            if (!pressOToOpen) SetOpen(true);
        }

        private void OnTriggerExit(Collider other)
        {
            if (!PlayerCheck.IsPlayer(other)) return;
            playersInside = Mathf.Max(0, playersInside - 1);
            if (playersInside == 0 && (closeWhenPlayerLeaves || !pressOToOpen)) SetOpen(false);
        }

        public void SetOpen(bool value)
        {
            if (open == value) return;
            open = value;
            restAt = 1f;

            // Skip the handle step if the door is already moving.
            bool moving = progress > 0f && progress < 1f;
            handleTurned = moving || handles.Length == 0;
            AudioSource sound = handleTurned ? doorSound : handleSound;
            if (sound != null) sound.Play();
        }

        private void Update()
        {
            if (held)
            {
                handleProgress = Mathf.MoveTowards(handleProgress, 1f, Time.deltaTime / handleSeconds);
                progress = Mathf.MoveTowards(progress, heldAt, 3f * Time.deltaTime);
                Apply();
                return;
            }

            if (pressOToOpen && playersInside > 0 && (Chosen == null || Chosen == this) && PressedO()) SetOpen(!open);

            if (!handleTurned)
            {
                // Step 1: the handle goes down while the door stays still.
                handleProgress = Mathf.MoveTowards(handleProgress, 1f, Time.deltaTime / handleSeconds);
                if (handleProgress >= 1f)
                {
                    handleTurned = true;
                    if (doorSound != null) doorSound.Play();
                }
                Apply();
                return;
            }

            // Step 2: the door swings. The handle stays down for the first part of
            // opening, or until the door is shut, and then goes back up.
            float target = open ? restAt : 0f;
            if (Mathf.Approximately(progress, target) && handleProgress <= 0f) return;
            bool releaseHandle = open ? progress >= Mathf.Min(0.4f, restAt) : progress <= 0f;
            if (releaseHandle)
                handleProgress = Mathf.MoveTowards(handleProgress, 0f, Time.deltaTime / handleSeconds);
            progress = Mathf.MoveTowards(progress, target, Time.deltaTime / secondsToOpen);
            Apply();
        }

        private void Apply()
        {
            float angle = openAngle * Mathf.SmoothStep(0f, 1f, progress);
            if (modelIsOpen) angle -= openAngle;
            Quaternion swing = Quaternion.AngleAxis(angle, Vector3.up);

            for (int i = 0; i < parts.Length; i++)
                if (parts[i] != null)
                    parts[i].SetPositionAndRotation(
                        hinge + swing * (partStart[i].position - hinge),
                        swing * partStart[i].rotation);

            Quaternion turn = Quaternion.AngleAxis(
                -handleAngle * Mathf.SmoothStep(0f, 1f, handleProgress), handleAxis);
            for (int i = 0; i < handles.Length; i++)
            {
                if (handles[i] == null) continue;
                Vector3 position = handleCenter + turn * (handleStart[i].position - handleCenter);
                handles[i].SetPositionAndRotation(
                    hinge + swing * (position - hinge),
                    swing * turn * handleStart[i].rotation);
            }
        }

        private static bool PressedO()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.oKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.O);
#endif
        }
    }
}