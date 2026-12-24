using System.Collections.Generic;
using System.Reflection;
using A3;
using UnityEngine;

namespace A3Extras
{
    // Night lighting for a large number of street lamps, following the darkness of the sky.
    // Every lamp glows and has a soft pool of light on the ground (one mesh for all lamps,
    // so it costs almost nothing). The lamps closest to the camera also get a real light;
    // these few lights move along with the player.
    // Attach to an empty GameObject and list the material of the bulb or lamp glass.
    public class StreetLights : MonoBehaviour
    {
        [Tooltip("Material of the bulb or lamp glass. Everything that uses it will glow.")]
        [SerializeField] private Material[] lampMaterials = new Material[0];
        [SerializeField] private Color lampColor = new Color(1f, 0.82f, 0.55f);
        [Min(0f)] [SerializeField] private float glow = 3f;
        [Min(0.1f)] [SerializeField] private float fadeSeconds = 10f;

        [Header("Pool of light under every lamp")]
        [Range(0f, 1f)] [SerializeField] private float poolStrength = 0.35f;
        [Min(0.5f)] [SerializeField] private float poolRadius = 12f;

        [Header("Real lights near the player")]
        [Range(0, 64)] [SerializeField] private int realLights = 8;
        [Min(0f)] [SerializeField] private float intensity = 300f;
        [Min(1f)] [SerializeField] private float range = 45f;
        [Range(20f, 170f)] [SerializeField] private float coneAngle = 120f;

        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private readonly Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
        private readonly List<Vector3> lamps = new List<Vector3>();
        private readonly List<Light> pool = new List<Light>();
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly FieldInfo DayBlend = typeof(WeatherSystem).GetField("dayK", Hidden);
        private static readonly FieldInfo NightBlend = typeof(WeatherSystem).GetField("nightK", Hidden);
        private WeatherSystem weather;
        private Material poolMaterial;
        private Texture2D poolTexture;
        private Mesh poolMesh;
        private Vector3 eye;
        private float amount;
        private float nextSort;

        private void Start()
        {
            weather = FindAnyObjectByType<WeatherSystem>();
            foreach (Material m in lampMaterials)
            {
                if (m == null || copies.ContainsKey(m) || !m.HasProperty(EmissionColor)) continue;
                Material copy = new Material(m);
                copy.EnableKeyword("_EMISSION");
                copies.Add(m, copy);
            }
            FindLamps();
            if (poolStrength > 0f && lamps.Count > 0) CreatePools();
            Debug.Log("StreetLights: found " + lamps.Count + " lamps.", this);

            for (int i = 0; i < Mathf.Min(realLights, lamps.Count); i++)
            {
                GameObject go = new GameObject("Street Light " + (i + 1));
                go.transform.SetParent(transform, true);
                go.transform.rotation = Quaternion.LookRotation(Vector3.down);
                Light l = go.AddComponent<Light>();
                l.type = LightType.Spot;
                l.color = lampColor;
                l.range = range;
                l.spotAngle = coneAngle;
                l.shadows = LightShadows.None;
                pool.Add(l);
            }
            amount = Target();
            ApplyGlow();
        }

        private void FindLamps()
        {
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

                // The top of the object, so a lamp with its pole also gets its light at the lamp.
                Bounds b = r.bounds;
                lamps.Add(new Vector3(b.center.x, b.max.y, b.center.z));
            }
        }

        private void CreatePools()
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) return;

            // A round spot that fades out towards its edge.
            const int size = 64;
            poolTexture = new Texture2D(size, size, TextureFormat.RGBA32, true);
            poolTexture.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    poolTexture.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            poolTexture.Apply();

            List<Vector3> vertices = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<Color> colors = new List<Color>();
            List<int> triangles = new List<int>();
            foreach (Vector3 lamp in lamps)
            {
                if (!FindGround(lamp, out Vector3 ground)) continue;
                int v = vertices.Count;
                ground.y += 0.1f;
                vertices.Add(ground + new Vector3(-poolRadius, 0f, -poolRadius)); uvs.Add(new Vector2(0f, 0f));
                vertices.Add(ground + new Vector3(-poolRadius, 0f, poolRadius)); uvs.Add(new Vector2(0f, 1f));
                vertices.Add(ground + new Vector3(poolRadius, 0f, poolRadius)); uvs.Add(new Vector2(1f, 1f));
                vertices.Add(ground + new Vector3(poolRadius, 0f, -poolRadius)); uvs.Add(new Vector2(1f, 0f));
                for (int i = 0; i < 4; i++) colors.Add(Color.white);
                triangles.AddRange(new[] { v, v + 1, v + 2, v, v + 2, v + 3 });
            }
            if (vertices.Count == 0) return;

            poolMesh = new Mesh { name = "Street Light Pools" };
            poolMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            poolMesh.SetVertices(vertices);
            poolMesh.SetUVs(0, uvs);
            poolMesh.SetColors(colors);
            poolMesh.SetTriangles(triangles, 0);
            poolMesh.RecalculateBounds();

            poolMaterial = new Material(shader) { mainTexture = poolTexture };
            GameObject go = new GameObject("Street Light Pools");   // at the world origin, vertices are in world space
            go.AddComponent<MeshFilter>().sharedMesh = poolMesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = poolMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        // Highest flat surface that is clearly below the lamp.
        private static bool FindGround(Vector3 lamp, out Vector3 ground)
        {
            ground = lamp;
            float best = float.NegativeInfinity;
            foreach (RaycastHit hit in Physics.RaycastAll(lamp, Vector3.down, 80f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.normal.y < 0.7f || hit.point.y > lamp.y - 3f || hit.point.y <= best) continue;
                best = hit.point.y;
                ground = hit.point;
            }
            return best > float.NegativeInfinity;
        }

        private void Update()
        {
            float next;
            if (TryGetSky(out float sky))   // off by day, 0.6 at dusk, 1 at night
                next = 0.6f * Mathf.InverseLerp(0.2f, 0.5f, sky) + 0.4f * Mathf.InverseLerp(0.5f, 1f, sky);
            else
                next = Mathf.MoveTowards(amount, Target(), Time.deltaTime / fadeSeconds);
            if (!Mathf.Approximately(amount, next))
            {
                amount = next;
                ApplyGlow();
            }
            MoveLights();
        }

        private void MoveLights()
        {
            bool on = amount > 0.001f;
            if (!on || pool.Count == 0)
            {
                foreach (Light l in pool) l.enabled = false;
                return;
            }

            Camera cam = ActiveCamera();
            if (cam == null) return;
            eye = cam.transform.position;
            if (Time.time >= nextSort)
            {
                nextSort = Time.time + 0.25f;
                lamps.Sort((a, b) => (a - eye).sqrMagnitude.CompareTo((b - eye).sqrMagnitude));
            }

            // Lights fade out towards the first lamp without a light, so they do not pop on and off.
            bool all = pool.Count >= lamps.Count;
            float edge = all ? 0f : Vector3.Distance(lamps[pool.Count], eye);
            for (int i = 0; i < pool.Count; i++)
            {
                float k = all ? 1f : Mathf.Clamp01((edge - Vector3.Distance(lamps[i], eye)) / (0.2f * edge + 0.01f));
                pool[i].transform.position = lamps[i];
                pool[i].intensity = intensity * amount * k;
                pool[i].enabled = k > 0.001f;
            }
        }

        private static Camera ActiveCamera()
        {
            Camera best = null;
            foreach (Camera c in Camera.allCameras)
                if (c.targetTexture == null && (best == null || c.depth > best.depth)) best = c;
            return best;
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
                case TimeOfDay.Dusk: return 0.6f;
                default: return 0f;
            }
        }

        private void ApplyGlow()
        {
            foreach (Material copy in copies.Values)
                copy.SetColor(EmissionColor, lampColor * (glow * amount));
            if (poolMaterial != null)
                poolMaterial.color = new Color(lampColor.r, lampColor.g, lampColor.b, poolStrength * amount);
        }

        private void OnDestroy()
        {
            foreach (Material copy in copies.Values) Destroy(copy);
            if (poolMaterial != null) Destroy(poolMaterial);
            if (poolTexture != null) Destroy(poolTexture);
            if (poolMesh != null) Destroy(poolMesh);
        }
    }
}