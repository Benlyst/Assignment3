using System.Collections.Generic;
using System.Reflection;
using A3;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace A3Extras
{
    // Night lighting in one script, following the darkness of the sky:
    // 1. window glass glows, 2. lights are created at the windows so the ground around them is lit,
    // 3. soft moonlight keeps the land visible while flying.
    // Attach to an empty GameObject and list the window materials.
    // Copies of the materials are used, so the original assets are not changed.
    public class NightWindows : MonoBehaviour
    {
        [Header("Glowing glass")]
        [Tooltip("Materials used by the window glass. Everything that uses them will glow.")]
        [SerializeField] private Material[] windowMaterials = new Material[0];
        [SerializeField] private Color glowColor = new Color(1f, 0.78f, 0.45f);
        [Min(0f)] [SerializeField] private float nightBrightness = 2.5f;
        [Min(0f)] [SerializeField] private float duskBrightness = 1.2f;
        [Tooltip("Only used if the darkness of the sky cannot be read from WeatherSystem.")]
        [Min(0.1f)] [SerializeField] private float fadeSeconds = 40f;

        [Header("Light around the windows (created automatically)")]
        [SerializeField] private bool createLights = true;
        [Min(0f)] [SerializeField] private float lightIntensity = 40f;
        [Min(1f)] [SerializeField] private float lightRange = 30f;
        [Tooltip("Windows closer together than this share one light.")]
        [Min(1f)] [SerializeField] private float lightSpacing = 15f;
        [Range(0, 64)] [SerializeField] private int maxLights = 16;

        [Header("Land seen from the plane")]
        [Tooltip("Soft blue light over the whole world at night. 0 = off.")]
        [Min(0f)] [SerializeField] private float moonlight = 0.4f;

        [Header("Darkness of the night")]
        [Tooltip("Makes the whole picture darker at night, the sky too. 0 = off, -1 = half as bright.")]
        [Range(-3f, 0f)] [SerializeField] private float nightExposure = 0f;
        [Tooltip("Darkens only the sky and the haze at the horizon. 0 = off, 1 = black.")]
        [Range(0f, 1f)] [SerializeField] private float skyDarkness = 0.75f;
        [Tooltip("Colour of the night sky instead of the purple glow.")]
        [SerializeField] private Color nightSkyColor = new Color(0.45f, 0.65f, 1f);

        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
        private readonly List<Light> lights = new List<Light>();
        private Light moon;
        private Volume volume;
        private VolumeProfile profile;
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly FieldInfo DayBlend = typeof(WeatherSystem).GetField("dayK", Hidden);
        private static readonly FieldInfo NightBlend = typeof(WeatherSystem).GetField("nightK", Hidden);
        private WeatherSystem weather;
        private readonly Dictionary<int, Tint> skyColors = new Dictionary<int, Tint>();
        private Tint fog = new Tint();
        private Material sky;
        private float amount;   // 0 = day, 0.5 = dusk, 1 = night

        // A colour that WeatherSystem owns: its own value and the darker one written over it.
        private class Tint
        {
            public Color original;
            public Color written;
            public bool active;
        }

        private void Start()
        {
            weather = FindAnyObjectByType<WeatherSystem>();
            CopyMaterials();
            List<Vector3> points = UseCopies();
            if (createLights) CreateLights(points);
            if (nightExposure < 0f) CreateVolume();
            amount = Target();
            Apply();
        }

        private void CopyMaterials()
        {
            foreach (Material m in windowMaterials)
            {
                if (m == null || copies.ContainsKey(m)) continue;
                if (!m.HasProperty(EmissionColor))
                {
                    Debug.LogWarning("NightWindows: " + m.name + " has no emission, so it cannot glow.", this);
                    continue;
                }
                Material copy = new Material(m);
                copy.EnableKeyword("_EMISSION");
                copies.Add(m, copy);
            }
        }

        // Puts the copies on every window and returns the places where a light could go.
        private List<Vector3> UseCopies()
        {
            List<Vector3> points = new List<Vector3>();
            foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !copies.TryGetValue(mats[i], out Material copy)) continue;
                    mats[i] = copy;
                    changed = true;
                }
                if (!changed) continue;
                r.sharedMaterials = mats;

                // Aircraft and other moving objects do not get a fixed light.
                if (r.GetComponentInParent<Rigidbody>() == null) AddPoints(r.bounds, points);
            }
            return points;
        }

        // A long row of windows gets several points along its length.
        private void AddPoints(Bounds b, List<Vector3> points)
        {
            bool alongX = b.size.x >= b.size.z;
            float length = alongX ? b.size.x : b.size.z;
            int count = Mathf.Clamp(Mathf.CeilToInt(length / lightSpacing), 1, 8);
            for (int i = 0; i < count; i++)
            {
                float offset = ((i + 0.5f) / count - 0.5f) * length;
                points.Add(b.center + (alongX ? Vector3.right : Vector3.forward) * offset);
            }
        }

        private void CreateLights(List<Vector3> points)
        {
            foreach (Vector3 p in points)
            {
                if (lights.Count >= maxLights) break;
                bool near = false;
                foreach (Light other in lights)
                    if (Vector3.Distance(other.transform.position, p) < lightSpacing * 0.9f) near = true;
                if (near) continue;

                GameObject go = new GameObject("Window Light " + (lights.Count + 1));
                go.transform.SetParent(transform, true);
                go.transform.position = p;
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = glowColor;
                l.range = lightRange;
                l.shadows = LightShadows.None;
                lights.Add(l);
            }
        }

        private void CreateVolume()
        {
            GameObject go = new GameObject("Night Exposure");
            go.transform.SetParent(transform, false);
            volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 60;
            volume.weight = 0f;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.Add<ColorAdjustments>(false).postExposure.Override(nightExposure);
            volume.sharedProfile = profile;
        }

        // Created after all Start methods, so WeatherSystem does not treat it as a sun.
        private void CreateMoon()
        {
            GameObject go = new GameObject("Moonlight");
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.Euler(60f, 40f, 0f);
            moon = go.AddComponent<Light>();
            moon.type = LightType.Directional;
            moon.color = new Color(0.62f, 0.74f, 1f);
            moon.shadows = LightShadows.None;
            Apply();
        }

        private void Update()
        {
            if (moon == null && moonlight > 0f) CreateMoon();

            if (!TryGetSky(out float next)) next = Mathf.MoveTowards(amount, Target(), Time.deltaTime / fadeSeconds);
            if (Mathf.Approximately(amount, next)) return;
            amount = next;
            Apply();
        }

        // After WeatherSystem has set the sky for this frame.
        private void LateUpdate()
        {
            float night = Mathf.Clamp01(amount * 2f - 1f);
            if (sky != RenderSettings.skybox) RestoreSky();
            if (night <= 0f || skyDarkness <= 0f)
            {
                RestoreSky();
                return;
            }

            if (sky == null)
            {
                sky = RenderSettings.skybox;
                if (sky != null) FindSkyColors();
            }
            if (sky != null)
                foreach (KeyValuePair<int, Tint> pair in skyColors)
                    sky.SetColor(pair.Key, Darken(pair.Value, sky.GetColor(pair.Key), night));
            RenderSettings.fogColor = Darken(fog, RenderSettings.fogColor, night);
        }

        private void FindSkyColors()
        {
            Shader shader = sky.shader;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                if (shader.GetPropertyType(i) != ShaderPropertyType.Color) continue;
                string property = shader.GetPropertyName(i).ToLowerInvariant();
                if (property.Contains("star") || property.Contains("moon")) continue;
                skyColors.Add(shader.GetPropertyNameId(i), new Tint());
            }
        }

        private Color Darken(Tint tint, Color current, float night)
        {
            // Still the value written last frame: keep the known original, so it does not get darker every frame.
            if (!tint.active || !Same(current, tint.written)) tint.original = current;
            Color c = tint.original;
            float brightness = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            Color dark = nightSkyColor * (brightness * (1f - skyDarkness));
            dark.a = c.a;
            tint.written = Color.Lerp(c, dark, night);
            tint.active = true;
            return tint.written;
        }

        private static bool Same(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.001f;
        }

        private void RestoreSky()
        {
            if (sky != null)
                foreach (KeyValuePair<int, Tint> pair in skyColors)
                    if (pair.Value.active && Same(sky.GetColor(pair.Key), pair.Value.written))
                        sky.SetColor(pair.Key, pair.Value.original);
            if (fog.active && Same(RenderSettings.fogColor, fog.written)) RenderSettings.fogColor = fog.original;
            fog.active = false;
            skyColors.Clear();
            sky = null;
        }

        private void OnDisable()
        {
            RestoreSky();
        }

        // How dark the sky really is: 0 = day, 0.5 = dusk, 1 = night. The sky changes slowly,
        // so this is not the same as A3Options.time, which changes at once.
        private bool TryGetSky(out float darkness)
        {
            darkness = 0f;
            if (weather == null || DayBlend == null || NightBlend == null) return false;
            float day = (float)DayBlend.GetValue(weather), night = (float)NightBlend.GetValue(weather);
            darkness = Mathf.Clamp01(0.5f * (1f - day) + 0.5f * night);
            return true;
        }

        private static float Target()
        {
            switch (A3Options.time)
            {
                case TimeOfDay.Night: return 1f;
                case TimeOfDay.Dusk: return 0.5f;
                default: return 0f;
            }
        }

        private void Apply()
        {
            // The windows stay off while the sky is still bright.
            float windows = Mathf.InverseLerp(0.2f, 0.5f, amount);
            float brightness = amount <= 0.5f
                ? Mathf.Lerp(0f, duskBrightness, windows)
                : Mathf.Lerp(duskBrightness, nightBrightness, amount * 2f - 1f);
            foreach (Material copy in copies.Values)
                copy.SetColor(EmissionColor, glowColor * brightness);

            foreach (Light l in lights)
            {
                l.intensity = lightIntensity * amount * windows;
                l.enabled = windows > 0.001f;
            }

            // Moonlight and the darker picture only start after dusk.
            float night = Mathf.Clamp01(amount * 2f - 1f);
            if (volume != null) volume.weight = night;
            if (moon != null)
            {
                moon.intensity = moonlight * night;
                moon.enabled = night > 0.001f;
            }
        }

        private void OnDestroy()
        {
            foreach (Material copy in copies.Values) Destroy(copy);
            if (profile != null) Destroy(profile);
        }
    }
}