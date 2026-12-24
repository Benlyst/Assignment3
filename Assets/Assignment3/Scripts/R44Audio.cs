using UnityEngine;

namespace A3
{
    // Sound of the helicopter: the slap of the two big blades (13 a second, follows the rotor speed and gets harder with collective),
    // the engine and tail rotor behind it, and the wind. From outside it fades with distance. It is an EngineAudio, so the
    // engine sound button works for it as well.
    public class R44Audio : EngineAudio
    {
        R44Flight heli; AudioSource rotor, engine, wind;

        protected override void Start()
        {
            heli = GetComponent<R44Flight>(); volume = 0.45f;
            rotor = Loop("R44_Rotor", GetComponent<AudioSource>()); engine = Loop("R44_Engine"); wind = Loop("Wind_Cockpit");
            foreach (var s in new[] { rotor, engine }) { s.rolloffMode = AudioRolloffMode.Linear; s.minDistance = 12f * A3Options.WorldScale; s.maxDistance = 320f * A3Options.WorldScale; }
        }

        protected override void Update()
        {
            if (!heli) return;
            float r = heli.RotorRpm01, v = volume * 2f, inside = heli.Flying && !heli.InCutscene ? 1f : 0f, pull = heli.Collective;
            rotor.spatialBlend = engine.spatialBlend = 1f - inside;
            rotor.pitch = Mathf.Clamp(r, 0.15f, 1.1f);
            rotor.volume = Mathf.InverseLerp(0.06f, 0.75f, r) * Mathf.Lerp(0.6f, 1f, pull) * v;
            engine.pitch = Mathf.Clamp(Mathf.Lerp(0.42f, 1f, r), 0.4f, 1.1f);
            engine.volume = Mathf.MoveTowards(engine.volume, heli.EngineOn && r > 0.01f ? Mathf.Lerp(0.45f, 0.8f, pull) * v : 0f, 1.2f * Time.deltaTime);
            float air = inside * Mathf.InverseLerp(15f, 120f, Mathf.Abs(heli.AirspeedKt));
            wind.volume = Mathf.MoveTowards(wind.volume, Mathf.Pow(air, 1.3f) * 0.8f * v, Time.deltaTime); wind.pitch = Mathf.Lerp(0.8f, 1.3f, air);
        }
    }
}
