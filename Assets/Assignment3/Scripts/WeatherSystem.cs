using System.Collections.Generic;
using UnityEngine;

namespace A3
{
    // Weather and time of day: clear, rain, thunderstorm and hurricane.
    // Drives wind + turbulence on the plane, rain particles, lightning and thunder, cloud cover,
    // fog, sun/ambient/skybox brightness and a synthesised rain/wind/thunder soundscape.
    public class WeatherSystem : MonoBehaviour
    {
        public CessnaFlight flight;
        public FlightCamera flightCam;
        public LowPolyWorld world;
        public CloudField clouds;
        public Material rainMaterial;
        public Material boltMaterial;

        [Header("Clear-weather visibility (metres)")]
        [Min(0f)] public float fogStartM = 600f;
        [Min(1f)] public float fogEndM = 2500f;
        const float UnitsPerMetre = 2.4f;

        [System.Serializable]
        public struct Preset
        {
            public float rain, wind, gust, turbulence, lightningMin, lightningMax, fog, sun, cover, dark, cloudBase;
        }

        // wind and gusts in world units/s (2.4 units = 1 m)
        static readonly Preset[] Presets =
        {
            new Preset { rain = 0f,   wind = 6f,  gust = 3f,  turbulence = 0.05f, lightningMin = 0,  lightningMax = 0,  fog = 1.0f, sun = 1.0f,  cover = 0.30f, dark = 0.0f,  cloudBase = 760f },
            new Preset { rain = 0.6f, wind = 16f, gust = 8f,  turbulence = 0.3f,  lightningMin = 0,  lightningMax = 0,  fog = 2.0f, sun = 0.55f, cover = 0.82f, dark = 0.45f, cloudBase = 620f },
            new Preset { rain = 1.0f, wind = 28f, gust = 16f, turbulence = 0.75f, lightningMin = 3, lightningMax = 9,  fog = 2.8f, sun = 0.35f, cover = 0.97f, dark = 0.72f, cloudBase = 560f },
            new Preset { rain = 1.0f, wind = 62f, gust = 30f, turbulence = 1.5f,  lightningMin = 2, lightningMax = 6,  fog = 4.0f, sun = 0.22f, cover = 1.00f, dark = 0.85f, cloudBase = 480f },
        };

        public Vector3 Wind { get; private set; }
        public event System.Action<WeatherKind> AutoChanged;

        [Header("Auto weather")]
        public Vector2 autoInterval = new Vector2(90f, 180f);   // seconds between changes
        float nextAuto;
        public float Turbulence => cur.turbulence;

        Preset cur, target;
        float windDirDeg = 250f;      // wind comes FROM this heading
        float nightK, nightTarget, dayK, dayTarget;
        internal A3Look look;
        Material daySky;
        Texture2D cirrus;
        int mainSun;
        readonly List<Quaternion> sunRot = new List<Quaternion>();
        float flash;
        float nextLightning = 5f;

        // lighting baseline
        readonly List<Light> suns = new List<Light>();
        readonly List<float> sunBase = new List<float>();
        float ambBase, reflBase;
        Material sky, originalSky;
        internal float LightBlend => Mathf.Max(0.6f * Mathf.Clamp01(1f - dayK - nightK), nightK);
        float giTimer;

        // rain
        ParticleSystem rain;
        ParticleSystem.EmissionModule rainEmission;
        ParticleSystem.VelocityOverLifetimeModule rainVel;
        ParticleSystem.ShapeModule rainShape;

        // audio
        volatile float aRain, aWind, aGust;
        readonly object thunderLock = new object();
        readonly List<(double start, float amp)> thunders = new List<(double, float)>();
        double audioTime;
        float sampleRate;
        uint noise = 987654321u;
        float lpRain, lpWind1, lpWind2, lpThunder1, lpThunder2;

        void Start()
        {
            if (world) world.controlFog = false;
            foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Exclude))
                if (l.type == LightType.Directional) { suns.Add(l); sunBase.Add(l.intensity); sunRot.Add(l.transform.rotation); }
            mainSun = suns.IndexOf(RenderSettings.sun);
            if (mainSun < 0) for (int i = 0; i < suns.Count; i++) if (mainSun < 0 || sunBase[i] > sunBase[mainSun]) mainSun = i;
            for (int i = 0; i < suns.Count; i++)
                suns[i].shadows = i == mainSun ? LightShadows.Soft : LightShadows.None;   // URP only uses the main light's shadows
            if (mainSun >= 0)
            {
                suns[mainSun].shadowStrength = 0.92f;
                // The scene's sun had URP "custom shadow layers" on, limited to a layer nothing is on, so it cast no shadows.
                var ad = suns[mainSun].GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalLightData>();
                if (ad) { ad.customShadowLayers = false; ad.usePipelineSettings = true; }
                suns[mainSun].shadowNearPlane = 0.2f;
                suns[mainSun].shadowBias = 0.6f; suns[mainSun].shadowNormalBias = 0.6f;
                RenderSettings.sun = suns[mainSun];
            }
            var gradient = Resources.Load<Shader>("A3Shaders/A3SkyGradient");
            if (gradient && gradient.isSupported)
            {
                sky = new Material(gradient);
                cirrus = MakeCirrus();
                sky.SetTexture("_Cirrus", cirrus);
            }
            var procedural = sky ? null : Shader.Find("Skybox/Procedural");
            if (procedural)
            {
                daySky = new Material(procedural);
                daySky.SetFloat("_SunDisk", 2f);
                daySky.EnableKeyword("_SUNDISK_HIGH_QUALITY");
                daySky.SetFloat("_SunSize", 0.06f);
                daySky.SetFloat("_SunSizeConvergence", 5f);
                daySky.SetFloat("_AtmosphereThickness", 1.0f); daySky.SetColor("_SkyTint", new Color(0.5f, 0.5f, 0.5f));
                daySky.SetFloat("_Exposure", 0.9f);
            }
            ambBase = RenderSettings.ambientIntensity;
            reflBase = RenderSettings.reflectionIntensity;
            originalSky = RenderSettings.skybox;

            windDirDeg = Random.Range(200f, 300f);
            if (A3Options.autoWeather) A3Options.weather = Random.value < 0.7f ? WeatherKind.Clear : WeatherKind.Rain;
            nextAuto = Time.time + Random.Range(autoInterval.x, autoInterval.y);
            ApplyOptions(true);
            BuildRain();
            BuildAudio();
        }

        // Blend opposite samples into a periodic tile once. One mipmapped lookup per sky pixel.
        static Texture2D MakeCirrus()
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "A3 Cirrus", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size, v = (float)y / size;
                float a = Mathf.SmoothStep(0f, 1f, u), b = Mathf.SmoothStep(0f, 1f, v);
                float density = 0f;
                for (int f = 4; f <= 32; f *= 2)
                {
                    float px = u * f + 37f, py = v * f + 63f;
                    float lo = Mathf.Lerp(Mathf.PerlinNoise(px, py), Mathf.PerlinNoise(px - f, py), a);
                    float hi = Mathf.Lerp(Mathf.PerlinNoise(px, py - f), Mathf.PerlinNoise(px - f, py - f), a);
                    density += Mathf.Lerp(lo, hi, b) * (4f / f);
                }
                byte value = (byte)(255f * Mathf.InverseLerp(0.89f, 1.36f, density));
                pixels[y * size + x] = new Color32(value, value, value, 255);
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        void OnDestroy()
        {
            if (RenderSettings.skybox == sky || RenderSettings.skybox == daySky) RenderSettings.skybox = originalSky;
            if (sky) Destroy(sky);
            if (cirrus) Destroy(cirrus);
            if (daySky) Destroy(daySky);
        }

        public void ApplyOptions(bool instant = false)
        {
            target = Presets[(int)A3Options.weather];
            nightTarget = A3Options.time == TimeOfDay.Night ? 1f : 0f;
            dayTarget = A3Options.time == TimeOfDay.Day ? 1f : 0f;
            if (instant) { cur = target; nightK = nightTarget; dayK = dayTarget; }
            nextLightning = Time.time + Random.Range(2f, 5f);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (A3Options.autoWeather && Time.time > nextAuto) StepAutoWeather();
            float k = 1f - Mathf.Exp(-0.6f * dt);     // ~5 s transitions
            cur = Lerp(cur, target, k);
            nightK = Mathf.Lerp(nightK, nightTarget, k);
            dayK = Mathf.Lerp(dayK, dayTarget, k);

            // ---- wind (slowly veering, gusting; a hurricane swirls)
            float t = Time.time;
            windDirDeg += (Mathf.PerlinNoise(t * 0.02f, 3.3f) - 0.5f) * dt * (2f + cur.turbulence * 12f);
            float gust = (Mathf.PerlinNoise(t * 0.35f, 7.1f) * 2f - 1f) * cur.gust + (Mathf.PerlinNoise(t * 1.7f, 1.3f) - 0.5f) * cur.gust * 0.5f;
            float speed = Mathf.Max(0f, cur.wind + gust);
            var toward = Quaternion.Euler(0, windDirDeg + 180f, 0) * Vector3.forward;
            Wind = toward * speed;
            if (flight)
            {
                flight.wind = Wind;
                flight.turbulence = cur.turbulence * (1f + (clouds ? clouds.InsideAmount : 0f));
            }
            if (flightCam) flightCam.shake = cur.turbulence * Mathf.Clamp01(flight ? flight.Airspeed / 60f : 0f) * (1f + (clouds ? clouds.InsideAmount * 1.5f : 0f));

            float duskK = Mathf.Clamp01(1f - dayK - nightK);
            // ---- clouds
            if (clouds)
            {
                clouds.cover = cur.cover;
                clouds.darkness = Mathf.Clamp01(cur.dark + nightK * 0.35f);
                clouds.brightness = dayK + 0.78f * duskK + 0.12f * nightK;
                clouds.baseHeight = cur.cloudBase;
                if (world) clouds.radius = Mathf.Max(3000f, world.ViewRadius + 500f);
            }

            // ---- lighting
            flash = Mathf.MoveTowards(flash, 0f, dt * 6f);
            if (world) world.ApplyLighting(nightK, LightBlend);
            if (look) look.ApplyLighting(duskK, nightK);

            var solarRot = Quaternion.Euler(Mathf.Lerp(9f, 32f, dayK), Mathf.Lerp(250f, 140f, dayK), 0f);
            var solarColor = Color.Lerp(new Color(1f, 0.94f, 0.85f), new Color(1f, 0.62f, 0.32f), duskK);
            for (int i = 0; i < suns.Count; i++)
            {
                if (!suns[i]) continue;
                float intensity = i == mainSun ? 1.22f * dayK + 1.08f * duskK : 0f;
                suns[i].intensity = (intensity + (i == mainSun ? 0.055f * nightK : 0f)) * cur.sun + flash * 2.5f;
                suns[i].transform.rotation = Quaternion.Slerp(solarRot, sunRot[i], nightK);
                suns[i].color = Color.Lerp(solarColor, new Color(0.46f, 0.60f, 1f), nightK);
            }

            float ambK = Mathf.Lerp(1f, 0.45f, 1f - cur.sun);
            Color Ambient(Color day, Color dusk, Color night) =>
                (day * dayK + dusk * duskK) * ambK + night * nightK;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientIntensity = Mathf.Lerp(1f, ambBase * 0.25f, nightK) + flash * 0.8f;
            RenderSettings.ambientSkyColor = Ambient(new Color(0.40f, 0.47f, 0.57f), new Color(0.20f, 0.18f, 0.27f), new Color(0.05f, 0.07f, 0.14f)) + Color.white * flash * 0.5f;
            RenderSettings.ambientEquatorColor = Ambient(new Color(0.36f, 0.37f, 0.37f), new Color(0.22f, 0.16f, 0.15f), new Color(0.019f, 0.021f, 0.043f));
            RenderSettings.ambientGroundColor = Ambient(new Color(0.21f, 0.195f, 0.16f), new Color(0.13f, 0.09f, 0.065f), new Color(0.006f, 0.008f, 0.014f));
            RenderSettings.reflectionIntensity = 0.6f * dayK + 0.35f * duskK + reflBase * 0.15f * nightK;
            var want = sky ? sky : (daySky ? daySky : originalSky);
            if (RenderSettings.skybox != want) RenderSettings.skybox = want;
            if (want == daySky && daySky)
            {
                float exposure = 0.9f * dayK + 0.65f * duskK + 0.18f * nightK;
                var tint = Color.Lerp(Color.gray, new Color(0.60f, 0.48f, 0.42f), duskK);
                daySky.SetFloat("_Exposure", exposure * Mathf.Lerp(1f, 0.35f, cur.dark) + flash * 1.5f);
                daySky.SetColor("_SkyTint", Color.Lerp(tint, new Color(0.33f, 0.34f, 0.36f), cur.dark));
                daySky.SetFloat("_AtmosphereThickness", Mathf.Lerp(1f + 0.6f * duskK, 2.4f, cur.dark));
            }
            // ---- fog (visibility) and cloud white-out
            float inside = clouds ? clouds.InsideAmount : 0f;
            var observer = world && world.focus ? world.focus : (flightCam ? flightCam.transform : transform);
            float altitudeM = (observer.position.y - (world ? world.groundY : 0f)) / UnitsPerMetre;
            float visibility = Mathf.SmoothStep(1f, 1.6f, altitudeM / 1500f) / cur.fog;
            float endM = Mathf.Max(700f, fogEndM * visibility);
            float startM = Mathf.Clamp(fogStartM * visibility, 150f, endM - 1f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = Mathf.Lerp(startM, 0f, inside) * UnitsPerMetre;
            RenderSettings.fogEndDistance = Mathf.Lerp(endM, 120f, inside) * UnitsPerMetre;
            var stormFog = new Color(0.27f, 0.29f, 0.32f);
            var horizon = new Color(0.73f, 0.81f, 0.91f) * dayK
                        + new Color(0.60f, 0.62f, 0.74f) * duskK + new Color(0.15f, 0.10f, 0.21f) * nightK;
            var fogC = Color.Lerp(horizon, stormFog * Mathf.Lerp(1f, 0.25f, nightK), cur.dark);
            fogC = Color.Lerp(fogC, Color.Lerp(new Color(0.75f, 0.77f, 0.8f), new Color(0.3f, 0.31f, 0.34f), Mathf.Clamp01(cur.dark + nightK * 0.5f)), inside);
            fogC += Color.white * flash * 0.3f;
            fogC.a = 1f;
            RenderSettings.fogColor = fogC;
            if (sky && want == sky)
            {
                Color SkyColor(Color day, Color dusk, Color night) =>
                    Color.Lerp(day * dayK + dusk * duskK + night * nightK, fogC, Mathf.Max(inside, cur.dark));
                sky.SetColor("_TopColor", SkyColor(new Color(0.15f, 0.29f, 0.56f), new Color(0.08f, 0.13f, 0.31f), new Color(0.035f, 0.05f, 0.15f)));
                sky.SetColor("_MidColor", SkyColor(new Color(0.46f, 0.62f, 0.83f), new Color(0.32f, 0.40f, 0.65f), new Color(0.19f, 0.17f, 0.36f)));
                sky.SetColor("_HorizonColor", fogC);
                // the terrain fades into the sky behind it (A3/Terrain)
                Vector4 skyMid = sky.GetColor("_MidColor").linear; skyMid.w = 1f;
                Shader.SetGlobalVector("_A3SkyMid", skyMid);
                Shader.SetGlobalVector("_A3SkyTop", sky.GetColor("_TopColor").linear);
                float clear = (1f - cur.dark) * (1f - inside);
                sky.SetFloat("_StarAmount", 0.36f * nightK * clear);
                sky.SetVector("_Weather", new Vector4(duskK, nightK, clear, cur.dark));
                // Keep the twilight band at sunset while the directional light becomes moonlight.
                Vector3 dir = -(solarRot * Vector3.forward);
                sky.SetVector("_Sun", new Vector4(dir.x, dir.y, dir.z,
                    mainSun >= 0 && suns[mainSun] ? clear * clear * (dayK + duskK) : 0f));
            }
            giTimer -= dt;
            if (giTimer <= 0f) { giTimer = 0.5f; DynamicGI.UpdateEnvironment(); }
            if (daySky && want == daySky)
            {
                Vector4 delta = daySky.GetColor("_GroundColor") - fogC;
                if (delta.sqrMagnitude > 0.000016f) daySky.SetColor("_GroundColor", fogC);
            }

            // ---- lightning
            if (cur.lightningMax > 0.1f && target.lightningMax > 0.1f && Time.time > nextLightning)
            {
                Strike();
                nextLightning = Time.time + Random.Range(target.lightningMin, target.lightningMax);
            }

            UpdateRain();

            aRain = cur.rain;
            aWind = Mathf.Clamp01((cur.wind + Mathf.Abs(gust)) / 70f);
            aGust = Mathf.Clamp01(Mathf.Abs(gust) / 30f);
        }

        // Auto weather drifts one step at a time; storms are rarer and don't last.
        void StepAutoWeather()
        {
            nextAuto = Time.time + Random.Range(autoInterval.x, autoInterval.y);
            int w = (int)A3Options.weather;
            float r = Random.value;
            int next = w switch
            {
                0 => r < 0.6f ? 0 : 1,
                1 => r < 0.4f ? 0 : r < 0.75f ? 1 : 2,
                2 => r < 0.45f ? 1 : r < 0.85f ? 2 : 3,
                _ => r < 0.7f ? 2 : 3,
            };
            if (next == w) return;
            A3Options.weather = (WeatherKind)next;
            ApplyOptions();
            AutoChanged?.Invoke(A3Options.weather);
        }

        static Preset Lerp(Preset a, Preset b, float k) => new Preset
        {
            rain = Mathf.Lerp(a.rain, b.rain, k), wind = Mathf.Lerp(a.wind, b.wind, k), gust = Mathf.Lerp(a.gust, b.gust, k),
            turbulence = Mathf.Lerp(a.turbulence, b.turbulence, k), lightningMin = b.lightningMin, lightningMax = Mathf.Lerp(a.lightningMax, b.lightningMax, k),
            fog = Mathf.Lerp(a.fog, b.fog, k), sun = Mathf.Lerp(a.sun, b.sun, k), cover = Mathf.Lerp(a.cover, b.cover, k),
            dark = Mathf.Lerp(a.dark, b.dark, k), cloudBase = Mathf.Lerp(a.cloudBase, b.cloudBase, k)
        };

        // ------------------------------------------------------------------ rain
        void BuildRain()
        {
            var go = new GameObject("Rain");
            go.transform.SetParent(transform, false);
            rain = go.AddComponent<ParticleSystem>();
            rain.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = rain.main;
            main.loop = true; main.playOnAwake = true;
            main.startLifetime = 0.9f; main.startSpeed = 0f; main.startSize = 0.07f;
            main.maxParticles = 25000;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.startColor = new Color(0.78f, 0.84f, 0.95f, 0.45f);
            main.gravityModifier = 0f;
            rainEmission = rain.emission; rainEmission.rateOverTime = 0f;
            rainShape = rain.shape; rainShape.shapeType = ParticleSystemShapeType.Box; rainShape.scale = new Vector3(110f, 2f, 110f);
            rainVel = rain.velocityOverLifetime; rainVel.enabled = true; rainVel.space = ParticleSystemSimulationSpace.World;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.035f; r.lengthScale = 1f;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            if (rainMaterial) r.sharedMaterial = rainMaterial;
            else r.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));

            // Kill drops inside the cabin so it never rains in the cockpit.
            if (flight)
            {
                var trig = rain.trigger; trig.enabled = true;
                trig.inside = ParticleSystemOverlapAction.Kill; trig.outside = ParticleSystemOverlapAction.Ignore; trig.enter = ParticleSystemOverlapAction.Kill;
                int i = 0;
                foreach (var c in flight.GetComponentsInChildren<BoxCollider>())
                    trig.SetCollider(i++, c);
            }
            rain.Play();
        }

        void UpdateRain()
        {
            var cam = flightCam && flightCam.isActiveAndEnabled ? flightCam.transform : (Camera.main ? Camera.main.transform : null);
            if (!rain || !cam) return;
            Vector3 planeVel = flight && !flight.IsKinematic ? flight.Velocity : (flight ? flight.KinematicVelocity : Vector3.zero);
            Vector3 rel = Wind + Vector3.down * 70f - planeVel;          // airflow as seen from the plane
            rain.transform.position = cam.position;
            rain.transform.rotation = Quaternion.identity;
            rainShape.position = -rel * 0.42f + Vector3.up * 2f;          // spawn upstream so drops pass the camera
            rainVel.x = new ParticleSystem.MinMaxCurve(rel.x);
            rainVel.y = new ParticleSystem.MinMaxCurve(rel.y);
            rainVel.z = new ParticleSystem.MinMaxCurve(rel.z);
            // No rain above the cloud deck.
            float above = clouds ? Mathf.InverseLerp(clouds.baseHeight + clouds.thickness * 0.6f, clouds.baseHeight + clouds.thickness + 120f, cam.position.y) : 0f;
            rainEmission.rateOverTime = cur.rain * 16000f * (1f - above);
        }

        // ------------------------------------------------------------------ lightning
        void Strike()
        {
            var center = flight ? flight.transform.position : Vector3.zero;
            float ang = Random.Range(0f, Mathf.PI * 2f), dist = Random.Range(350f, 1800f);
            float gx = center.x + Mathf.Cos(ang) * dist, gz = center.z + Mathf.Sin(ang) * dist;
            var ground = new Vector3(gx, world ? world.HeightAt(gx, gz) : 0f, gz);
            var top = ground + new Vector3(Random.Range(-80f, 80f), (clouds ? clouds.baseHeight : 600f) + 60f - ground.y, Random.Range(-80f, 80f));
            StartCoroutine(Bolt(top, ground));
            float delay = dist / 823f;        // speed of sound in world units (343 m/s x 2.4)
            float amp = Mathf.Lerp(1f, 0.35f, Mathf.InverseLerp(350f, 1800f, dist));
            lock (thunderLock) thunders.Add((audioTime + delay, amp));
        }

        System.Collections.IEnumerator Bolt(Vector3 top, Vector3 ground)
        {
            var go = new GameObject("Lightning");
            var lines = new List<LineRenderer>();
            lines.Add(MakeBoltLine(go.transform, top, ground, 14, 1.0f));
            for (int b = 0; b < 3; b++)
            {
                float f = Random.Range(0.2f, 0.6f);
                var from = Vector3.Lerp(top, ground, f) + new Vector3(Random.Range(-30f, 30f), 0, Random.Range(-30f, 30f));
                var to = from + new Vector3(Random.Range(-120f, 120f), -Random.Range(80f, 220f), Random.Range(-120f, 120f));
                lines.Add(MakeBoltLine(go.transform, from, to, 6, 0.5f));
            }
            float[] pattern = { 1f, 0.15f, 0.9f, 0.1f, 0.6f, 0f };
            foreach (var p in pattern)
            {
                flash = Mathf.Max(flash, p);
                foreach (var l in lines) l.enabled = p > 0.2f;
                yield return new WaitForSeconds(0.06f);
            }
            Destroy(go);
        }

        LineRenderer MakeBoltLine(Transform parent, Vector3 a, Vector3 b, int segs, float widthK)
        {
            var lgo = new GameObject("Bolt"); lgo.transform.SetParent(parent, false);
            var lr = lgo.AddComponent<LineRenderer>();
            lr.positionCount = segs + 1;
            for (int i = 0; i <= segs; i++)
            {
                var p = Vector3.Lerp(a, b, i / (float)segs);
                if (i > 0 && i < segs) p += new Vector3(Random.Range(-25f, 25f), Random.Range(-8f, 8f), Random.Range(-25f, 25f));
                lr.SetPosition(i, p);
            }
            lr.widthMultiplier = 5f * widthK;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (boltMaterial) lr.sharedMaterial = boltMaterial;
            else lr.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = lr.endColor = new Color(0.85f, 0.9f, 1f);
            return lr;
        }

        // ------------------------------------------------------------------ audio
        void BuildAudio()
        {
            sampleRate = AudioSettings.outputSampleRate;
            var src = gameObject.AddComponent<AudioSource>();
            src.clip = AudioClip.Create("A3_WeatherSilence", (int)sampleRate, 1, (int)sampleRate, false);
            src.loop = true; src.spatialBlend = 0f; src.volume = 1f; src.playOnAwake = false;
            src.Play();
        }

        float Noise()
        {
            noise ^= noise << 13; noise ^= noise >> 17; noise ^= noise << 5;
            return (noise / 4294967295f) * 2f - 1f;
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            float r = aRain, w = aWind, g = aGust;
            double sr = sampleRate > 0 ? sampleRate : 48000;
            (double start, float amp)[] th;
            lock (thunderLock) { th = thunders.ToArray(); thunders.RemoveAll(x => audioTime - x.start > 6.0); }
            for (int i = 0; i < data.Length; i += channels)
            {
                audioTime += 1.0 / sr;
                float n = Noise();
                lpRain += (n - lpRain) * 0.55f;                          // bright hiss
                float rainS = (n - lpRain * 0.6f) * r * 0.16f;
                lpWind1 += (n - lpWind1) * (0.01f + 0.03f * g);          // low howl
                lpWind2 += (lpWind1 - lpWind2) * 0.05f;
                float windS = lpWind2 * w * 2.2f;
                float thS = 0f;
                foreach (var (start, amp) in th)
                {
                    double age = audioTime - start;
                    if (age < 0 || age > 6) continue;
                    float env = (float)(age < 0.05 ? age / 0.05 : System.Math.Exp(-(age - 0.05) * 0.9));
                    thS += env * amp;
                }
                lpThunder1 += (n - lpThunder1) * 0.02f;
                lpThunder2 += (lpThunder1 - lpThunder2) * 0.04f;
                float thunder = lpThunder2 * thS * 9f;
                float o = Mathf.Clamp(rainS + windS + thunder, -1f, 1f);
                for (int c = 0; c < channels; c++) data[i + c] = o;
            }
        }
    }
}
