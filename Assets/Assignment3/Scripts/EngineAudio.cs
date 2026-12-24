using UnityEngine;

namespace A3
{
    // Sound of the Cessna: engine at idle and at power (cross-faded, pitch follows the propeller), air rushing past the cabin,
    // starter motor, stall horn and the chirp of the tyres on landing. Recordings live in Resources/A3Audio. They are real sound
    // files on purpose: sound calculated live in OnAudioFilterRead stayed silent on the Quest.
    [RequireComponent(typeof(AudioSource))]
    public class EngineAudio : MonoBehaviour
    {
        public CessnaParts parts;
        [Range(0, 1)] public float volume = 0.45f;

        AudioSource idle, power, wind, horn, shots;
        CessnaFlight plane; AudioClip chirp, starter;
        bool wasDown = true, wasRunning; float air;

        // Your own recordings: a file with the right name in Assets/Assignment3/Resources/My Sounds replaces the built-in one.
        public static AudioClip Own(string name) => Resources.Load<AudioClip>("My Sounds/" + name);

        public static AudioClip Clip(string name)
        {
            var c = Own(name); if (!c) c = Resources.Load<AudioClip>("A3Audio/" + name);
            if (!c) Debug.LogWarning("[A3] missing sound: A3Audio/" + name);
            return c;
        }

        protected AudioSource Loop(string clip, AudioSource use = null)
        {
            var s = use ? use : gameObject.AddComponent<AudioSource>();
            s.clip = Clip(clip); s.loop = true; s.playOnAwake = false; s.volume = 0f; s.spatialBlend = 0f; s.dopplerLevel = 0f; s.priority = 20;
            if (s.clip) { s.time = Random.value * s.clip.length * 0.9f; s.Play(); }
            return s;
        }

        protected virtual void Start()
        {
            if (!parts) parts = GetComponentInParent<CessnaParts>();
            plane = GetComponentInParent<CessnaFlight>();
            idle = Loop("Cessna_Idle", GetComponent<AudioSource>()); power = Loop("Cessna_Power"); wind = Loop("Wind_Cockpit"); horn = Loop("Stall_Horn");
            shots = gameObject.AddComponent<AudioSource>(); shots.playOnAwake = false; shots.spatialBlend = 0f;
            chirp = Clip("Tyre_Chirp"); starter = Clip("Starter");
        }

        protected virtual void Update()
        {
            float r = parts ? parts.rpm01 : 0f, rpm = r * 2700f, v = volume * 2f, load = plane ? plane.throttle : r;
            float high = Mathf.InverseLerp(1050f, 1750f, rpm), on = Mathf.InverseLerp(60f, 420f, rpm);
            idle.pitch = Mathf.Clamp(rpm / 900f, 0.45f, 1.9f);
            idle.volume = on * Mathf.Sqrt(1f - high) * 0.75f * v;
            power.pitch = Mathf.Clamp(rpm / 2400f, 0.5f, 1.2f);
            power.volume = on * Mathf.Sqrt(high) * Mathf.Lerp(0.55f, 1f, load) * v;

            bool flying = plane && plane.controlEnabled;
            float kt = flying ? Mathf.Abs(A3Options.ToKnots(plane.Airspeed)) : 0f;
            air = Mathf.MoveTowards(air, Mathf.InverseLerp(25f, 150f, kt), Time.deltaTime);
            wind.volume = Mathf.Pow(air, 1.4f) * 0.95f * v; wind.pitch = Mathf.Lerp(0.75f, 1.35f, air);
            horn.volume = Mathf.MoveTowards(horn.volume, flying && plane.Stalling && Time.timeScale > 0f ? 0.45f * v : 0f, 4f * Time.deltaTime);

            if (!plane) return;
            bool down = plane.Grounded, running = parts && parts.engineRunning;
            if (flying && down && !wasDown && kt > 28f && chirp) shots.PlayOneShot(chirp, 0.7f * v);
            if (flying && running && !wasRunning && r < 0.2f && starter) shots.PlayOneShot(starter, 0.8f * v);
            wasDown = down; wasRunning = running;
        }
    }
}
