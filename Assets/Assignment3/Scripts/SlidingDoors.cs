using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace A3Extras
{
    // Two door panels that slide apart at the same time, like a shop entrance.
    // Attach to an empty GameObject between the panels, together with a Box Collider
    // (Is Trigger) that covers the area in front of and behind the door.
    // The panels do not need to be children of this object.
    [RequireComponent(typeof(Collider))]
    public class SlidingDoors : MonoBehaviour
    {
        [Tooltip("Everything that moves with the left panel (frame and glass).")]
        [SerializeField] private Transform[] leftPanel = new Transform[0];
        [Tooltip("Everything that moves with the right panel (frame and glass).")]
        [SerializeField] private Transform[] rightPanel = new Transform[0];
        [Tooltip("Tick this if the doors are open in the scene. They close when the game starts.")]
        [SerializeField] private bool modelIsOpen = true;
        [Tooltip("How far each panel moves. 0 = calculated automatically.")]
        [Min(0f)] [SerializeField] private float slideDistance = 0f;
        [Min(0.1f)] [SerializeField] private float secondsToOpen = 1.2f;

        [Header("Optional")]
        [Tooltip("Off = opens automatically. On = press O while near the door.")]
        [SerializeField] private bool pressOToOpen = false;
        [SerializeField] private AudioSource doorSound;

        private Vector3[] leftStart;
        private Vector3[] rightStart;
        private Vector3 direction;   // from the left panel to the right panel
        private float distance;
        private int playersInside;
        private bool open;
        private float progress;      // 0 = closed, 1 = open

        private void Start()
        {
            if (!TryGetBounds(leftPanel, out Bounds left) || !TryGetBounds(rightPanel, out Bounds right))
            {
                Debug.LogWarning("SlidingDoors: assign objects with a mesh to Left Panel and Right Panel.", this);
                enabled = false;
                return;
            }

            // Slide exactly along the wall, also when one panel stands a little in front of the other.
            Vector3 between = right.center - left.center;
            bool alongX = Mathf.Abs(between.x) >= Mathf.Abs(between.z);
            direction = alongX ? Vector3.right * Mathf.Sign(between.x) : Vector3.forward * Mathf.Sign(between.z);
            float centers = alongX ? Mathf.Abs(between.x) : Mathf.Abs(between.z);
            float halfLeft = alongX ? left.extents.x : left.extents.z;
            float halfRight = alongX ? right.extents.x : right.extents.z;

            distance = slideDistance;
            if (distance <= 0f)
                distance = modelIsOpen ? (centers - halfLeft - halfRight) / 2f : Mathf.Min(halfLeft, halfRight) * 1.8f;
            if (distance <= 0f)
            {
                Debug.LogWarning("SlidingDoors: there is no gap between the panels. Untick Model Is Open or enter a Slide Distance.", this);
                enabled = false;
                return;
            }

            leftStart = Positions(leftPanel);
            rightStart = Positions(rightPanel);
            Apply();
        }

        private static bool TryGetBounds(Transform[] parts, out Bounds bounds)
        {
            bounds = new Bounds();
            bool found = false;
            foreach (Transform part in parts)
            {
                if (part == null) continue;
                foreach (Renderer r in part.GetComponentsInChildren<Renderer>())
                {
                    if (found) bounds.Encapsulate(r.bounds);
                    else bounds = r.bounds;
                    found = true;
                }
            }
            return found;
        }

        private static Vector3[] Positions(Transform[] parts)
        {
            Vector3[] result = new Vector3[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] != null) result[i] = parts[i].position;
            return result;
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
            if (playersInside == 0 && !pressOToOpen) SetOpen(false);
        }

        public void SetOpen(bool value)
        {
            if (open == value) return;
            open = value;
            if (doorSound != null) doorSound.Play();
        }

        private void Update()
        {
            if (pressOToOpen && playersInside > 0 && PressedO()) SetOpen(!open);

            float target = open ? 1f : 0f;
            if (Mathf.Approximately(progress, target)) return;
            progress = Mathf.MoveTowards(progress, target, Time.deltaTime / secondsToOpen);
            Apply();
        }

        private void Apply()
        {
            // Outward movement compared to the position in the scene.
            float amount = Mathf.SmoothStep(0f, 1f, progress) - (modelIsOpen ? 1f : 0f);
            Vector3 offset = direction * (distance * amount);
            for (int i = 0; i < leftPanel.Length; i++)
                if (leftPanel[i] != null) leftPanel[i].position = leftStart[i] - offset;
            for (int i = 0; i < rightPanel.Length; i++)
                if (rightPanel[i] != null) rightPanel[i].position = rightStart[i] + offset;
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