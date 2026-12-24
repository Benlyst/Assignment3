using System.Collections.Generic;
using UnityEngine;

namespace A3
{
    // Looks after the sound on the headset. The game can be playing every sound correctly and still be silent there, because the
    // connection between Unity and the headset's speakers did not open. This checks that connection, opens it again with other
    // settings when it is dead, and tells on the help card (right stick click) what it found.
    // Opening the card also plays two beeps: the first (low) comes from the game, the second (high) straight from the headset.
    //   both heard: sound works    only the high one: the game's sound is not getting out    none: headset volume
    public class A3Sound : MonoBehaviour
    {
        public static A3Sound Instance { get; private set; }
        public string Status { get; private set; } = "";

        A3FlightGame game; AudioSource beep; double dspLast; float nextCheck, level; int tries, players = -1, volume = -1; bool dead, warned;
        readonly float[] buffer = new float[1024];
        readonly List<AudioSource> loops = new List<AudioSource>();
        // sample rate (0 = the headset's own), buffer size, speakers
        static readonly (int rate, int buffer, AudioSpeakerMode mode)[] settings =
        { (48000, 1024, AudioSpeakerMode.Stereo), (48000, 512, AudioSpeakerMode.Stereo), (0, 2048, AudioSpeakerMode.Stereo), (48000, 1024, AudioSpeakerMode.Mono) };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() { var g = FindAnyObjectByType<A3FlightGame>(); if (g && !g.GetComponent<A3Sound>()) g.gameObject.AddComponent<A3Sound>(); }

        void Awake() { Instance = this; }
        void OnEnable() => AudioSettings.OnAudioConfigurationChanged += Changed;
        void OnDisable() => AudioSettings.OnAudioConfigurationChanged -= Changed;

        void Start()
        {
            game = GetComponent<A3FlightGame>();
            var go = new GameObject("A3 Sound Test"); go.transform.SetParent(transform, false);
            beep = go.AddComponent<AudioSource>(); beep.playOnAwake = false; beep.spatialBlend = 0f; beep.priority = 0; beep.ignoreListenerPause = true;
            var d = new float[12000]; for (int i = 0; i < d.Length; i++) d[i] = Mathf.Sin(i * 2f * Mathf.PI * 600f / 48000f) * 0.6f * Mathf.Clamp01(Mathf.Min(i, d.Length - i) / 600f);
            var c = AudioClip.Create("Beep", d.Length, 1, 48000, false); c.SetData(d, 0); beep.clip = c;
            AudioListener.pause = false; AudioListener.volume = 1f;
            dspLast = AudioSettings.dspTime; nextCheck = Time.unscaledTime + 3f;
        }

        void Update()
        {
            if (!A3VR.On || Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 2.5f;
            if (!game.Paused && AudioListener.pause) AudioListener.pause = false;

            double dsp = AudioSettings.dspTime; bool stuck = dsp - dspLast < 0.01; dspLast = dsp;
            AudioListener.GetOutputData(buffer, 0); float sum = 0f; foreach (var x in buffer) sum += x * x; level = Mathf.Sqrt(sum / buffer.Length);
            AskHeadset();
            dead = stuck || players == 0;
            if (!dead) { loops.Clear(); foreach (var s in FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude)) if (s.loop && s.isPlaying) loops.Add(s); }
            else if (tries < settings.Length) Reopen(settings[tries++]);

            var a = AudioSettings.GetConfiguration();
            Status = $"<b>Sound</b>   {(dead ? "NOT CONNECTED" : "connected")}{(tries > 0 ? $" (try {tries})" : "")}{(volume >= 0 ? $"   volume {volume}%" : "")}   level {level * 100f:0}\nbeeps: low = game, high = headset";
            if (volume == 0 && !warned) { warned = true; game.ui.Banner("The headset's volume is at 0. Press volume up on the headset.", 8f); }
            Debug.Log($"[A3] sound: dead {dead} stuck {stuck} players {players} volume {volume} level {level:F4} rate {a.sampleRate} buffer {a.dspBufferSize} mode {a.speakerMode} tries {tries}");
        }

        void Reopen((int rate, int buffer, AudioSpeakerMode mode) s)
        {
            var c = AudioSettings.GetConfiguration(); c.sampleRate = s.rate; c.dspBufferSize = s.buffer; c.speakerMode = s.mode;
            if (loops.Count == 0) foreach (var x in FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude)) if (x.loop && x.clip) loops.Add(x);
            bool ok = AudioSettings.Reset(c); dspLast = AudioSettings.dspTime;
            Debug.Log($"[A3] sound: opened again with {s.rate} Hz, buffer {s.buffer}, {s.mode}: {ok}");
        }

        // Also happens when headphones are plugged in: Unity stops everything that was playing.
        void Changed(bool device) { foreach (var s in loops) if (s && s.isActiveAndEnabled && !s.isPlaying) s.Play(); }

        public void Test()
        {
            nextCheck = 0f; if (beep) beep.Play();
            Invoke(nameof(HeadsetBeep), 0.9f);
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaObject manager, tone;
        void AskHeadset()
        {
            try
            {
                if (manager == null) manager = UnityEngine.Android.AndroidApplication.currentActivity.Call<AndroidJavaObject>("getSystemService", "audio");
                const int music = 3;
                volume = manager.Call<bool>("isStreamMute", music) ? 0 : Mathf.RoundToInt(100f * manager.Call<int>("getStreamVolume", music) / Mathf.Max(1, manager.Call<int>("getStreamMaxVolume", music)));
                using (var list = manager.Call<AndroidJavaObject>("getActivePlaybackConfigurations")) players = list.Call<int>("size");
            }
            catch (System.Exception e) { players = -1; Debug.LogWarning("[A3] sound: " + e.Message); }
        }
        void HeadsetBeep()
        {
            try { if (tone == null) tone = new AndroidJavaObject("android.media.ToneGenerator", 3, 80); tone.Call<bool>("startTone", 8, 250); }      // stream music, DTMF 8
            catch (System.Exception e) { Debug.LogWarning("[A3] sound: " + e.Message); }
        }
        void OnDestroy() { if (tone != null) { tone.Call("release"); tone.Dispose(); } manager?.Dispose(); }
#else
        void AskHeadset() { }
        void HeadsetBeep() { }
#endif
    }
}
