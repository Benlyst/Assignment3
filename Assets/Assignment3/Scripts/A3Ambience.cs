using UnityEngine;

namespace A3
{
    // On foot: breeze and birds outside (quiet at night and in the rain) and your own footsteps. The steps used to come from the
    // robot's walking animation, so they went away with it.
    public class A3Ambience : MonoBehaviour
    {
        A3FlightGame game; R44Flight heli; AudioSource air, feet; AudioClip[] steps; Vector3 last; float walked; int previous = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() { var g = FindAnyObjectByType<A3FlightGame>(); if (g && !g.GetComponent<A3Ambience>()) g.gameObject.AddComponent<A3Ambience>(); }

        void Start()
        {
            game = GetComponent<A3FlightGame>(); heli = FindAnyObjectByType<R44Flight>();
            // on a child: the partner's sound button mutes sources next to an engine, not these
            var go = new GameObject("A3 Ambience"); go.transform.SetParent(transform, false);
            air = go.AddComponent<AudioSource>(); air.clip = EngineAudio.Clip("Outdoors"); air.loop = true; air.spatialBlend = 0f; air.volume = 0f; if (air.clip) air.Play();
            feet = go.AddComponent<AudioSource>(); feet.spatialBlend = 0f; feet.playOnAwake = false;
            var walker = game.playerBody ? game.playerBody.GetComponent<StarterAssets.ThirdPersonController>() : null;
            steps = walker ? walker.FootstepAudioClips : null; if (game.playerBody) last = game.playerBody.position;
        }

        void Update()
        {
            bool foot = game.CurrentState == A3FlightGame.State.Walking && !(heli && (heli.Flying || heli.InCutscene));
            float calm = A3Options.weather == WeatherKind.Clear ? 1f : 0.15f; if (A3Options.time == TimeOfDay.Night) calm *= 0.45f;
            air.volume = Mathf.MoveTowards(air.volume, foot ? 0.55f * calm : 0f, 0.5f * Time.deltaTime);
            if (!game.playerBody) return;
            var p = game.playerBody.position; var d = p - last; last = p; d.y = 0f;
            float stride = 0.78f * A3Options.WorldScale;
            if (!foot || steps == null || steps.Length == 0 || d.magnitude > stride) { walked = 0f; return; }      // more than a stride in one frame: moved, not walked
            walked += d.magnitude; if (walked < stride) return; walked = 0f;
            int i = Random.Range(0, steps.Length); if (i == previous) i = (i + 1) % steps.Length; previous = i;
            if (steps[i]) { feet.pitch = Random.Range(0.93f, 1.07f); feet.PlayOneShot(steps[i], 0.5f); }
        }
    }
}
