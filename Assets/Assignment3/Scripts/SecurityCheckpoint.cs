using System.Collections;
using UnityEngine;
using UnityEngine.Events;

namespace A3Extras
{
    // Attach to an empty GameObject with a Box Collider (Is Trigger) in front of the barrier.
    [RequireComponent(typeof(Collider))]
    public class SecurityCheckpoint : MonoBehaviour
    {
        [Tooltip("Pivot point of the barrier (empty GameObject at the end of the barrier).")]
        [SerializeField] private Transform barrierPivot;
        [SerializeField] private Vector3 openRotation = new Vector3(0f, 0f, 80f);
        [Min(0f)] [SerializeField] private float scanSeconds = 2f;
        [Min(0.1f)] [SerializeField] private float secondsToOpen = 1.5f;

        [Header("Optional")]
        [SerializeField] private GameObject redLight;
        [SerializeField] private GameObject greenLight;
        [SerializeField] private AudioSource scanSound;
        [SerializeField] private AudioSource approvedSound;
        [SerializeField] private UnityEvent onApproved;

        private Quaternion closed;
        private Quaternion opened;
        private Coroutine scan;
        private int playersInside;
        private bool approved;

        private void Awake()
        {
            if (barrierPivot != null)
            {
                closed = barrierPivot.localRotation;
                opened = closed * Quaternion.Euler(openRotation);
            }
            SetApproved(false);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!PlayerCheck.IsPlayer(other)) return;
            playersInside++;
            if (!approved && scan == null) scan = StartCoroutine(Scan());
        }

        private void OnTriggerExit(Collider other)
        {
            if (!PlayerCheck.IsPlayer(other)) return;
            playersInside = Mathf.Max(0, playersInside - 1);
            if (playersInside > 0) return;

            if (scan != null) StopCoroutine(scan);
            scan = null;
            SetApproved(false);
        }

        private IEnumerator Scan()
        {
            if (scanSound != null) scanSound.Play();
            yield return new WaitForSeconds(scanSeconds);
            scan = null;
            SetApproved(true);
            if (approvedSound != null) approvedSound.Play();
            onApproved?.Invoke();
        }

        private void SetApproved(bool value)
        {
            approved = value;
            if (redLight != null) redLight.SetActive(!value);
            if (greenLight != null) greenLight.SetActive(value);
        }

        private void Update()
        {
            if (barrierPivot == null) return;
            float speed = Quaternion.Angle(closed, opened) / secondsToOpen;
            barrierPivot.localRotation = Quaternion.RotateTowards(
                barrierPivot.localRotation, approved ? opened : closed, speed * Time.deltaTime);
        }
    }
}