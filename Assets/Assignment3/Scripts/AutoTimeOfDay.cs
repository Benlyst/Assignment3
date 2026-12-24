using System.Reflection;
using A3;
using UnityEngine;

namespace A3Extras
{
    // Makes the existing time of day (A3Options.time) change by itself:
    // Day -> Dusk -> Night -> Dawn -> Day ...
    // Attach to an empty GameObject. It does not change any of the existing scripts.
    public class AutoTimeOfDay : MonoBehaviour
    {
        [SerializeField] private WeatherSystem weather;
        [SerializeField] private bool autoTime = true;

        [Header("Length of each part, in real minutes")]
        [Min(0.1f)] [SerializeField] private float dayMinutes = 4f;
        [Min(0.1f)] [SerializeField] private float duskMinutes = 1f;
        [Min(0.1f)] [SerializeField] private float nightMinutes = 4f;
        [Min(0.1f)] [SerializeField] private float dawnMinutes = 1f;

        [Header("How slowly the sky changes")]
        [Tooltip("Real seconds for the sky to blend into the next part.")]
        [Min(0f)] [SerializeField] private float transitionSeconds = 40f;

        // There is no separate dawn in the game, so dawn uses the Dusk look.
        private static readonly TimeOfDay[] Order =
            { TimeOfDay.Day, TimeOfDay.Dusk, TimeOfDay.Night, TimeOfDay.Dusk };

        private const BindingFlags Hidden =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private MethodInfo applyOptions;
        private FieldInfo nightTarget;
        private FieldInfo dayTarget;
        private bool blending;
        private float blendTimer;
        private float blendLength;
        private Vector2 blendFrom;   // x = day, y = night
        private Vector2 blendTo;
        private int phase;
        private float timer;

        private void Start()
        {
            // Found by name because ApplyOptions may not be public in WeatherSystem.
            applyOptions = typeof(WeatherSystem).GetMethod("ApplyOptions",
                Hidden, null, new[] { typeof(bool) }, null);

            if (weather == null || applyOptions == null)
            {
                Debug.LogWarning("AutoTimeOfDay: assign the Weather field, and check that WeatherSystem has ApplyOptions(bool).", this);
                enabled = false;
                return;
            }

            // WeatherSystem moves the sky towards these two values.
            nightTarget = typeof(WeatherSystem).GetField("nightTarget", Hidden);
            dayTarget = typeof(WeatherSystem).GetField("dayTarget", Hidden);
            if (nightTarget == null || dayTarget == null)
                Debug.LogWarning("AutoTimeOfDay: slow sky changes are not available, the normal speed is used.", this);

            StartFrom(A3Options.time);
        }

        private void Update()
        {
            // The player picked another time in the menu: continue from there.
            if (A3Options.time != Order[phase]) StartFrom(A3Options.time);
            if (blending) Blend();
            if (!autoTime) return;

            timer += Time.deltaTime;
            if (timer < Minutes(phase) * 60f) return;

            timer = 0f;
            phase = (phase + 1) % Order.Length;
            A3Options.time = Order[phase];
            ChangeSky();
        }

        private void ChangeSky()
        {
            bool slow = nightTarget != null && dayTarget != null && transitionSeconds > 0f;
            if (slow) blendFrom = ReadTargets();
            applyOptions.Invoke(weather, new object[] { false });

            // Same as A3FlightGame.OnOptionsChanged: tell the plane lights whether it is night.
            A3FlightGame game = weather.GetComponent<A3FlightGame>();
            if (game != null && game.lights != null) game.lights.night = A3Options.time == TimeOfDay.Night;
            if (!slow) return;

            // Move the targets slowly instead of all at once.
            blendTo = ReadTargets();
            blendTimer = 0f;
            blendLength = Mathf.Min(transitionSeconds, Minutes(phase) * 60f);
            blending = true;
            Blend();
        }

        private void Blend()
        {
            blendTimer += Time.deltaTime;
            float t = Mathf.Clamp01(blendTimer / blendLength);
            Vector2 value = Vector2.Lerp(blendFrom, blendTo, t);
            dayTarget.SetValue(weather, value.x);
            nightTarget.SetValue(weather, value.y);
            if (t >= 1f) blending = false;
        }

        private Vector2 ReadTargets()
        {
            return new Vector2((float)dayTarget.GetValue(weather), (float)nightTarget.GetValue(weather));
        }

        private void StartFrom(TimeOfDay time)
        {
            phase = System.Array.IndexOf(Order, time);
            timer = 0f;
            blending = false;
        }

        private float Minutes(int index)
        {
            switch (index)
            {
                case 0: return dayMinutes;
                case 1: return duskMinutes;
                case 2: return nightMinutes;
                default: return dawnMinutes;
            }
        }
    }
}