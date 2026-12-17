using UnityEngine;

namespace A3
{
    // Synthesised piston-engine drone that follows the propeller speed (no audio file needed).
    [RequireComponent(typeof(AudioSource))]
    public class EngineAudio : MonoBehaviour
    {
        public CessnaParts parts;
        [Range(0, 1)] public float volume = 0.45f;

        volatile float rpm, gain;
        double phase, phase2;
        float sampleRate, lp, lp2;
        uint noiseState = 22222u;

        void Start()
        {
            if (!parts) parts = GetComponentInParent<CessnaParts>();
            sampleRate = AudioSettings.outputSampleRate;
            var src = GetComponent<AudioSource>();
            src.clip = AudioClip.Create("A3_EngineSilence", (int)sampleRate, 1, (int)sampleRate, false);
            src.loop = true; src.playOnAwake = false; src.spatialBlend = 0f; src.volume = 1f;
            src.Play();
        }

        void Update()
        {
            float r = parts ? parts.rpm01 : 0f;
            rpm = r;
            gain = (r > 0.01f ? Mathf.Lerp(0.25f, 1f, r) : 0f) * volume;
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            float r = rpm, g = gain;
            double f = 22.0 + 70.0 * r;     // firing frequency (Hz)
            double sr = sampleRate > 0 ? sampleRate : 48000;
            for (int i = 0; i < data.Length; i += channels)
            {
                phase += f / sr; if (phase > 1.0) phase -= 1.0;
                phase2 += f * 0.5 / sr; if (phase2 > 1.0) phase2 -= 1.0;
                float pulse = phase < 0.22 ? 1f : -0.28f;
                float saw = (float)(phase2 * 2.0 - 1.0);
                noiseState ^= noiseState << 13; noiseState ^= noiseState >> 17; noiseState ^= noiseState << 5;
                float noise = (noiseState / 4294967295f) * 2f - 1f;
                float s = pulse * 0.55f + saw * 0.25f + noise * (0.15f + 0.35f * r);
                lp += (s - lp) * 0.18f;
                lp2 += (lp - lp2) * 0.35f;
                float o = lp2 * g * 0.6f;
                for (int c = 0; c < channels; c++) data[i + c] = o;
            }
        }
    }
}
