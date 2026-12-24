using System.Collections.Generic;
using UnityEngine;

namespace A3
{
    // Endless low-poly countryside around the airport: towns, villages, farmland and forest,
    // built in square chunks around the plane. The higher you fly, the further it reaches.
    // Everything uses one material with a small colour palette texture (one draw call per chunk).
    [DefaultExecutionOrder(10)] // Read this frame's visibility after WeatherSystem.Update.
    public partial class LowPolyWorld : MonoBehaviour
    {
        /// <summary>What the camera can see. In a headset the two eyes together see wider than the flat camera says, so there the view is widened,
        /// or things at the left and right edge would be missing.</summary>
        public static void ViewPlanes(Camera c, Plane[] planes)
        {
            if (c.stereoEnabled) GeometryUtility.CalculateFrustumPlanes(Matrix4x4.Perspective(Mathf.Min(c.fieldOfView * 1.15f, 125f), Mathf.Max(c.aspect * 1.25f, 1.2f), c.nearClipPlane, c.farClipPlane) * c.worldToCameraMatrix, planes);
            else GeometryUtility.CalculateFrustumPlanes(c, planes);
        }

        public Transform focus;
        public Camera cam;
        public Material material;
        [Tooltip("Optional textured ground (A3/Terrain shader); empty = flat palette colours.")]
        public Material terrainMaterial;
        [Tooltip("Optional water material (e.g. ShoreLine); empty = glossy palette blue.")]
        public Material waterMaterial;
        public int seed = 1729;

        [Header("Layout")]
        public float chunkSize = 250f;
        public float groundY = -1.2f;
        [Tooltip("Existing airport scene; nothing is built on top of it.")]
        public Rect exclude = Rect.MinMaxRect(-545f, -615f, 965f, 895f);

        [Header("Distance (world units)")]
        public float minView = 1600f, maxView = 5000f;
        public float minDetail = 900f, maxDetail = 2000f;
        [Min(0f)] public float predictSeconds = 3f;
        public int buildsPerFrame = 4;
        public float collisionRadius = 750f;
        [Tooltip("Solid buildings and the real (3D model) trees only in chunks this close; the cost of the real forest grows with the square of this.")]
        public float realModelRadius = 520f;
        [Range(1f, 1.6f)] public float horizonMountainScale = 1.35f;
        float HorizonRadius => RenderSettings.fogEndDistance;
        HorizonRing horizon;
        [Tooltip("High-voltage lines with lattice towers across the countryside.")] public bool powerLines = true;
        PowerLines power;
        internal float NightBlend => nightBlend;
        internal float AirportDistance(float x, float z) => DistToAirport(x, z);
        internal bool IsBuiltUp(float x, float z) { var b = BiomeOf(ChunkAt(new Vector2(x, z))); return b == Biome.City || b == Biome.Town; }
        readonly List<PowerLines.Clear> clearings = new List<PowerLines.Clear>();
        // distance to the nearest tower and to the nearest cable, from the list gathered for this chunk
        void PowerDistance(Vector2 p, out float tower, out float cable)
        {
            tower = cable = float.PositiveInfinity;
            foreach (var c in clearings)
            {
                tower = Mathf.Min(tower, Mathf.Min(Vector2.Distance(p, c.a), Vector2.Distance(p, c.b)));
                cable = Mathf.Min(cable, PowerLines.Distance(c, p));
            }
        }

        public bool controlFog = true;
        [Tooltip("3D grass near the camera (off on the Quest).")] public bool grassBlades = true;

        Material landMat, waterMat, townLights;
        MeadowRenderer meadow;
        public int VisibleGrassTufts => meadow?.Count ?? 0;
        WeatherSystem meadowWeather;
        Vector2 meadowDrift;
        static readonly int SeaId = Shader.PropertyToID("_A3Sea");
        float seaState = 0.75f;
        static readonly int MeadowScroll = Shader.PropertyToID("_A3MeadowScroll");
        readonly List<Vector3> lightPoints = new List<Vector3>();
        readonly List<(int id, Color day, Color night)> waterColors = new List<(int, Color, Color)>();
        readonly List<(int id, float day, float night)> waterFloats = new List<(int, float, float)>();
        float nightBlend, lightBlend, appliedNight = -1f;

        internal void ApplyLighting(float night, float lights)
        {
            nightBlend = night;
            lightBlend = lights;
        }

        void CacheWater()
        {
            void Tint(string key, Color target)
            {
                int id = Shader.PropertyToID(key);
                if (!waterMat.HasProperty(id)) return;
                Color day = waterMat.GetColor(id);
                target.a = day.a;
                waterColors.Add((id, day, target));
            }
            void Scalar(string key, float target)
            {
                int id = Shader.PropertyToID(key);
                if (waterMat.HasProperty(id)) waterFloats.Add((id, waterMat.GetFloat(id), target));
            }
            var deep = new Color(0.01f, 0.015f, 0.02f);
            Tint("_BaseColor", deep);
            Tint("_DeepColor", deep);
            Tint("_ShallowColor", new Color(0.015f, 0.025f, 0.035f));
            Tint("_HorizonColor", new Color(0.055f, 0.04f, 0.09f));
            Tint("_FoamColor", new Color(0.09f, 0.11f, 0.16f));
            Scalar("_Smoothness", 0.9f);
            Scalar("_ReflectionStrength", 0.16f);
        }


        [Header("Terrain")]
        public float hillHeight = 150f;        // rolling hills (units; 2.4 units = 1 m)
        public float mountainHeight = 430f;    // far from the airport
        public float flatRadius = 1400f;       // land blends to flat this close to the airport

        [Header("Instanced tree prefabs; empty = low-poly cones")]
        public GameObject[] treePrefabs;
        [Tooltip("Real trees are drawn in detail chunks only; far chunks keep the cheap cones.")]
        [Range(0.1f, 1f)] public float realTreeDensity = 0.55f;
        [Range(0.5f, 1f)] public float treeDensityScale = 0.72f;
        public float treeHeightScale = 1.9f;          // generated tree height (units) x this = real tree height
        public float treeNearDistance = 520f;         // (old, unused)
        [Range(0f, 192f)] public float treeShadowDistance = 168f; // 70 m
        [Min(0)] public int maxLod0Trees = 120;
        [Tooltip("Total triangle budget for the nearest leaf meshes. Shadows use opaque proxies.")]
        [Min(0)] public int treeTriangleBudget = 144000;
        int largestTreeTris;
        public int DetailedTrees => nearestCount;
        [Min(0)] public float treeImpostorDistance = 600f;

        [Header("Real models: performance (world units)")]
        [Tooltip("Real trees only in chunks inside the collision radius; further out the cheap low-poly trees are used.")]
        public float detailLodRange = 170f;             // detailed LOD closer than this, lightest LOD beyond
        public float modelShadowRange = 280f;      // non-tree models cast shadows only this close
        public int maxTreeKinds = 14;                 // fewer different tree meshes = far fewer draw calls
        public float buildBudgetMs = 5f;              // chunk building time per frame

        [Header("Real houses (optional); empty = low-poly houses")]
        public GameObject[] housePrefabs;

        [Header("Road dressing: power poles with wires, traffic")]
        public GameObject polePrefab;
        public GameObject[] carPrefabs;
        public float poleSpacing = 100f;              // world units between poles (about 42 m real)
        public int maxCars = 36;
        public float carRadius = 900f;                // cars drive on the country roads within this distance

        class TreePart { public Mesh mesh; public int sub; public Material mat; public Matrix4x4 local; public readonly DrawList[] lists = new DrawList[3]; }
        class TreeKind { public string name; public TreePart impostor; public bool hasViews; public bool conifer; public float height; public Vector2 footprint; public Vector3 offset, bcentre; public float bradius; public List<TreePart>[] lods = { new List<TreePart>(), new List<TreePart>() }; }
        readonly List<TreeKind> houseKinds = new List<TreeKind>();
        bool RealHouses => treesReady && houseKinds.Count > 0;
        readonly List<(Vector3 pos, float w, float d, float yaw)> buildHouses = new List<(Vector3, float, float, float)>();
        // Model instances of one chunk, organised as a small bounding volume hierarchy for culling:
        // chunk bounds -> 4 quadrant bounds -> 16 cell bounds -> instance bounding spheres (bounds refit to the contents).
        class Inst { public Vector3 c; public float r; public TreeKind k; public Matrix4x4[] m0, m1; }
        class Cell { public Bounds b; public int start, count; public bool occluded; public int nextTest; }
        class ModelSet { public Inst[] inst; public readonly Cell[] cells = new Cell[16]; public readonly Bounds[] quad = new Bounds[4]; public readonly int[] quadCount = new int[4]; public Bounds all; }
        readonly List<TreeKind> treeKinds = new List<TreeKind>();
        readonly Dictionary<Material, Material> treeMatCopies = new Dictionary<Material, Material>();
        bool treesReady;
        bool useTreeViews;
        bool RealTrees => treesReady && treeKinds.Count > 0;
        readonly List<(Vector3 pos, float h, bool conifer, float yaw)> buildTrees = new List<(Vector3, float, bool, float)>();

        class Chunk { public MeshFilter lights; public GrassField.Surface grass; public GameObject go; public MeshFilter mf; public int lod = -1; public MeshCollider col; public ModelSet models; public GameObject wires; public float[,] hgt; public int hres; public float hmax; }
        readonly Dictionary<Vector2Int, Chunk> chunks = new Dictionary<Vector2Int, Chunk>();
        readonly List<(Vector2Int c, int lod, float eta, float distance)> queue = new();
        readonly List<Vector2Int> remove = new();
        readonly System.Diagnostics.Stopwatch buildWatch = new();
        Transform trackedFocus;
        Vector2 previousPosition, velocity;
        float previousYaw, turnRate;
        public Vector2 StreamingLead { get; private set; }

        [ContextMenu("Log streaming stats")]
        void LogStreamingStats() => Debug.Log($"[A3] Lead {StreamingLead.magnitude:F0} units, queue {QueueCount}");
        float view, detail, scanTimer;

        public float ViewRadius => view;
        public int ChunkCount => chunks.Count;
        public int QueueCount => queue.Count;

        void OnEnable() => UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += SetDepthRange;

        // Cockpit LateUpdate can reset near clip after the world update.
        void SetDepthRange(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera)
        {
            if (camera != cam) return;
            if (camera.nearClipPlane < 0.3f) camera.nearClipPlane = 0.3f;
            camera.farClipPlane = HorizonRadius * 1.05f;
        }

        void OnDisable()
        {
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= SetDepthRange;
            Shader.SetGlobalVector(SeaId, Vector4.zero);
            horizon?.Release();
            horizon = null;
            power?.Release();
            power = null;
            foreach (var c in chunks.Values) if (c.go) { if (c.lights) Destroy(c.lights.sharedMesh); if (c.col) Destroy(c.col.sharedMesh); Destroy(c.go); }
            chunks.Clear();
            queue.Clear();
            trackedFocus = null;
            StreamingLead = Vector2.zero;
            scanTimer = 0f;
        }

        void Update()
        {
            if (!focus || !material) return;
            if (!landMat)
            {
                meadowWeather = FindAnyObjectByType<WeatherSystem>();
                var template = Resources.Load<Material>("A3Meadow");
                if (grassBlades && template && template.shader.isSupported && SystemInfo.supportsInstancing && !TryGetComponent<GrassField>(out _))
                    meadow = new MeadowRenderer(this, template);
                var palette = A3Palette.MakeTexture();
                landMat = new Material(terrainMaterial ? terrainMaterial : material);
                landMat.SetTexture("_BaseMap", palette);
                landMat.SetFloat("_GroundY", groundY);
                if (waterMaterial) waterMat = new Material(waterMaterial);
                else
                {
                    waterMat = new Material(material);
                    waterMat.SetTexture("_BaseMap", palette);
                    waterMat.SetFloat("_Smoothness", 0.93f);
                    waterMat.SetFloat("_Metallic", 0.1f);
                }
                // longer breakers on the beaches; the fine normal map only adds ripples on top of the real waves
                void Water(string key, float value) { if (waterMat.HasProperty(key)) waterMat.SetFloat(key, value); }
                Water("_ShoreWaveRange", 4.2f); Water("_ShoreWaveWidth", 0.32f); Water("_ShoreWaveSpeed", 0.18f);
                Water("_NormalStrength", 0.32f); Water("_SurfaceFoamAmount", 0.02f);
                CacheWater();
                var shader = Resources.Load<Shader>("A3Shaders/A3NightLights");
                if (shader) townLights = new Material(shader);
            }
            // Sea state follows the wind. The direction stays put: turning it would make every wave on the map jump.
            {
                float wind = meadowWeather ? meadowWeather.Wind.magnitude : 8f;
                float want = Mathf.Lerp(0.75f, 1.8f, Mathf.InverseLerp(6f, 60f, wind));
                seaState = Mathf.Lerp(seaState, want, 1f - Mathf.Exp(-0.4f * Time.deltaTime));
                Shader.SetGlobalVector(SeaId, new Vector4(0.83f, 0.56f, seaState, Time.time));
            }
            if (meadowWeather)
            {
                // Integrate wind so gusts change the travel speed without jumping the mask.
                var wind = meadowWeather.Wind;
                meadowDrift.x = Mathf.Repeat(meadowDrift.x + (wind.x + 0.43f * wind.z) * Time.deltaTime * 0.00036f, 1f);
                meadowDrift.y = Mathf.Repeat(meadowDrift.y + (wind.z - 0.43f * wind.x) * Time.deltaTime * 0.00072f, 1f);
                Shader.SetGlobalVector(MeadowScroll, new Vector4(meadowDrift.x, meadowDrift.y, 0, 0));
            }
            if (townLights) townLights.SetColor("_EmissionColor", new Color(1f, 0.72f, 0.35f) * (3f * lightBlend));
            if (appliedNight != nightBlend)
            {
                foreach (var prop in waterColors) waterMat.SetColor(prop.id, Color.Lerp(prop.day, prop.night, nightBlend));
                foreach (var prop in waterFloats) waterMat.SetFloat(prop.id, Mathf.Lerp(prop.day, prop.night, nightBlend));
                appliedNight = nightBlend;
            }
            Vector3 p = focus.position;
            float alt = Mathf.Max(0f, p.y - groundY);
            // Standalone fallback when there is no WeatherSystem.
            if (controlFog)
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogStartDistance = 1440f;
                RenderSettings.fogEndDistance = 6000f;
            }
            float fogEnd = HorizonRadius;
            view = Mathf.Min(fogEnd, Mathf.Clamp(minView + alt * 6f, minView, maxView));
            detail = Mathf.Clamp(minDetail + alt * 2f, minDetail, maxDetail);
            var center = new Vector2(p.x, p.z);
            TrackFocus(center);
            horizon ??= new HorizonRing(this);
            horizon.Tick(p);

            if (!treesReady) InitTrees();
            StreamRoads(p);
            UpdateTraffic(p);
            DrawTrees(p);
            (power ??= powerLines ? new PowerLines(this) : null)?.Draw(cam ? cam : Camera.main, p);
            meadow?.Draw(cam,p,meadowWeather ? meadowWeather.Wind : Vector3.zero);

            scanTimer -= Time.deltaTime;
            if (scanTimer <= 0f) { scanTimer = 0.25f; Scan(p); }

            int n = 0;
            buildWatch.Restart();
            while (queue.Count > 0 && n < buildsPerFrame && (n == 0 || buildWatch.Elapsed.TotalMilliseconds < buildBudgetMs))
            {
                var q = queue[queue.Count - 1]; queue.RemoveAt(queue.Count - 1);
                // Visibility can shrink between scans when entering a cloud.
                if ((ChunkCenter(q.c) - center).sqrMagnitude > fogEnd * fogEnd) continue;
                double t0 = buildWatch.Elapsed.TotalMilliseconds; Build(q.c, q.lod); n++;
                BuildMs = Mathf.Lerp(BuildMs, (float)(buildWatch.Elapsed.TotalMilliseconds - t0), Built++ == 0 ? 1f : 0.05f); int bl = Mathf.Clamp(q.lod, 0, 2); BuildMsBy[bl] += (float)(buildWatch.Elapsed.TotalMilliseconds - t0); BuildCount[bl]++;
            }
        }

        // A Unity Terrain without any ground texture renders as Unity's grey checkerboard (the hills behind the airport
        // fence). Give those the same ground as the generated world. Play mode only; the scene and terrain asset stay as they are.
        public void DressBareTerrains()
        {
            if (!terrainMaterial) return;
            Material m = null;
            foreach (var t in FindObjectsByType<Terrain>(FindObjectsInactive.Exclude))
            {
                if (!t.terrainData) continue;
                var layers = t.terrainData.terrainLayers; bool textured = false;
                foreach (var l in layers) textured |= l && l.diffuseTexture;
                Debug.Log($"[A3] terrain '{t.name}': {layers.Length} layers, {(textured ? "textured, left alone" : "no textures, using the world's ground")}");
                if (textured) continue;
                if (!m)
                {
                    m = new Material(terrainMaterial) { name = "A3 bare terrain" };
                    m.SetTexture("_BaseMap", A3Palette.MakeTexture());
                    m.SetFloat("_GroundY", groundY);
                    m.SetFloat("_Cell", A3Palette.Grass);
                }
                t.materialTemplate = m;
                t.drawInstanced = false;
                t.basemapDistance = 20000f;
                t.heightmapPixelError = Mathf.Min(t.heightmapPixelError, 3f);
            }
        }

        void TrackFocus(Vector2 position)
        {
            float dt = Time.deltaTime;
            Vector3 forward = focus.forward;
            float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
            Vector2 delta = position - previousPosition;
            if (trackedFocus != focus || delta.sqrMagnitude > chunkSize * chunkSize)
            {
                trackedFocus = focus;
                velocity = Vector2.zero;
                turnRate = scanTimer = 0f;
            }
            else if (dt > 0f)
            {
                // Smooth fixed-step motion across render frames and unwrap yaw at north.
                velocity = Vector2.Lerp(velocity, delta / dt, 1f - Mathf.Exp(-10f * dt));
                float rate = Mathf.DeltaAngle(previousYaw, yaw) / dt;
                turnRate = velocity.sqrMagnitude < 9f ? 0f :
                    Mathf.Lerp(turnRate, rate, 1f - Mathf.Exp(-5f * dt));
            }
            previousPosition = position;
            previousYaw = yaw;

            // Exact circular arc in XZ. Positive Unity yaw turns +Z toward +X.
            float t = Mathf.Max(0f, predictSeconds);
            float w = turnRate * Mathf.Deg2Rad;
            Vector2 lead = velocity * t;
            if (Mathf.Abs(w * t) > 0.001f)
                lead = (velocity * Mathf.Sin(w * t) +
                    new Vector2(velocity.y, -velocity.x) * (1f - Mathf.Cos(w * t))) / w;
            StreamingLead = velocity.sqrMagnitude < 9f ? Vector2.zero : Vector2.ClampMagnitude(lead, view * 0.9f);
        }

        bool BehindCutoff(Vector2 offset, float distance) =>
            velocity.sqrMagnitude >= 9f && distance > view * 0.8f && distance > collisionRadius &&
            Vector2.Dot(offset, velocity) < 0f;

        // how the building of the countryside keeps up (shown on the headset's help card)
        public int Waiting => queue.Count; public float BuildMs { get; private set; } public int Built { get; private set; } internal readonly float[] BuildMsBy = new float[3]; internal readonly int[] BuildCount = new int[3];
        void Scan(Vector3 p)
        {
            var center = new Vector2(p.x, p.z);
            var predicted = center + StreamingLead;
            float fogEnd = HorizonRadius;
            float near = view * 0.6f;
            float speed = Mathf.Max(velocity.magnitude, 8f);
            var current = new Vector2Int(Mathf.FloorToInt(p.x / chunkSize), Mathf.FloorToInt(p.z / chunkSize));
            Vector2 lo = Vector2.Min(center - Vector2.one * near, predicted - Vector2.one * view) / chunkSize;
            Vector2 hi = Vector2.Max(center + Vector2.one * near, predicted + Vector2.one * view) / chunkSize;
            int xmax = Mathf.FloorToInt(hi.x), zmax = Mathf.FloorToInt(hi.y);
            queue.Clear();
            for (int z = Mathf.FloorToInt(lo.y); z <= zmax; z++)
                for (int x = Mathf.FloorToInt(lo.x); x <= xmax; x++)
                {
                    var c = new Vector2Int(x, z);
                    Vector2 point = ChunkCenter(c);
                    float d = Vector2.Distance(center, point);
                    if (d > fogEnd) continue;
                    if (c != current && ((d > near && (point - predicted).sqrMagnitude > view * view) ||
                        BehindCutoff(point - center, d))) continue;
                    int lod = d < Mathf.Min(collisionRadius, realModelRadius) ? 2 : d < detail ? 1 : 0;
                    if (!chunks.TryGetValue(c, out var ch) || ch.lod != lod)
                    {
                        float priorityDistance = c == current ? 0f : d;
                        queue.Add((c, lod, priorityDistance <= collisionRadius ? 0f : d / speed, priorityDistance));
                    }
                }
            // Pop from the end. Break zero-time ties by distance, current cell first.
            queue.Sort((a, b) => a.eta == b.eta ? b.distance.CompareTo(a.distance) : b.eta.CompareTo(a.eta));

            remove.Clear();
            float far = view * 1.15f + chunkSize;
            foreach (var kv in chunks)
            {
                Vector2 point = ChunkCenter(kv.Key);
                float d = Vector2.Distance(center, point);
                if (kv.Key == current || d <= collisionRadius) continue;
                if (BehindCutoff(point - center, d) || (d > far && (point - predicted).sqrMagnitude > far * far))
                    remove.Add(kv.Key);
            }
            foreach (var c in remove)
            {
                var rc = chunks[c];
                if (rc.lights) Destroy(rc.lights.sharedMesh);
                if (rc.wires) Destroy(rc.wires.GetComponent<MeshFilter>().sharedMesh);
                if (rc.col) Destroy(rc.col.sharedMesh);
                if (rc.mf) Destroy(rc.mf.sharedMesh);
                if (rc.go) Destroy(rc.go);
                chunks.Remove(c);
            }
        }

        Vector2 ChunkCenter(Vector2Int c) => new Vector2((c.x + 0.5f) * chunkSize, (c.y + 0.5f) * chunkSize);

        // ------------------------------------------------------------------ building
        enum Biome { Farm, Forest, Village, Town, City, Desert, Swamp }

        struct House { public Vector3 pos; public float w, d, h, roof, yaw; public int wall, roofCol; public bool flat; }
        struct Tree { public Vector3 pos; public float h, r; public int col; public bool dense; }

        void Build(Vector2Int c, int lod)
        {
            if (!chunks.TryGetValue(c, out var ch))
            {
                ch = new Chunk();
                ch.go = new GameObject($"Chunk {c.x},{c.y}");
                ch.go.transform.SetParent(transform, false);
                ch.go.transform.position = new Vector3(c.x * chunkSize, 0f, c.y * chunkSize);
                ch.mf = ch.go.AddComponent<MeshFilter>();
                var mr = ch.go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { landMat, waterMat };
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;   // houses, trees and hills cast shadows
                var bc = ch.go.AddComponent<BoxCollider>();
                bc.center = new Vector3(chunkSize * 0.5f, groundY - 40f, chunkSize * 0.5f);   // safety floor; terrain collision is a mesh
                bc.size = new Vector3(chunkSize, 2f, chunkSize);
                chunks[c] = ch;
            }
            if (ch.mf.sharedMesh) Destroy(ch.mf.sharedMesh);
            lightPoints.Clear();
            buildTrees.Clear(); buildHouses.Clear(); buildPoles.Clear(); buildNature.Clear();
            ch.mf.sharedMesh = MakeMesh(c, lod, out var colMesh, out ch.grass);
            if (ch.lights)
            {
                Destroy(ch.lights.sharedMesh);
                Destroy(ch.lights.gameObject);
                ch.lights = null;
            }
            if (townLights && lightPoints.Count > 0)
            {
                var lights = NightLights.Create(ch.go.transform, NightLights.Quads(lightPoints, 1f), townLights);
                ch.lights = lights.GetComponent<MeshFilter>();
            }
            ch.lod = lod;
            BuildPoles(c, ch, lod);
            BuildNature(c, lod);
            ch.models = buildTrees.Count > 0 || buildHouses.Count > 0 || buildPoles.Count > 0 || buildNature.Count > 0 ? MakeModels(c) : null;
            ch.hgt = lastHgt; ch.hres = lastHres; ch.hmax = lastHmax;            // height field for terrain occlusion
            // Solid houses and trees near the plane (a single collider mesh of boxes per chunk).
            if (ch.col) { Destroy(ch.col.sharedMesh); Destroy(ch.col.gameObject); ch.col = null; }
            if (colMesh != null)
            {
                var cgo = new GameObject("Collision");
                cgo.transform.SetParent(ch.go.transform, false);
                ch.col = cgo.AddComponent<MeshCollider>();
                ch.col.sharedMesh = colMesh;
            }
        }

        // ------------------------------------------------------------------ real trees (GPU instanced)
        void InitTrees()
        {
            treesReady = true;
            if (treeShadowDistance == 800f) treeShadowDistance = 168f; // legacy scene default
            treeKinds.Clear(); houseKinds.Clear(); carKinds.Clear();
            largestTreeTris = 0;
            poleKind = MakeKind(polePrefab);
            InitNature();
            if (carPrefabs != null) foreach (var pf in carPrefabs) { var k = MakeKind(pf); if (k != null) carKinds.Add(k); }
            if (housePrefabs != null) foreach (var pf in housePrefabs) { var k = MakeKind(pf); if (k != null) houseKinds.Add(k); }
            if (treePrefabs != null && System.Array.Exists(treePrefabs, prefab => prefab != null))
            {
                var pfs = new List<GameObject>(); foreach (var pf in treePrefabs) if (pf) pfs.Add(pf);
                int keep = Mathf.Clamp(maxTreeKinds, 1, Mathf.Max(1, pfs.Count));
                for (int i = 0; i < keep; i++)                                           // evenly spread over the list: every species stays
                {
                    var k = MakeKind(pfs[Mathf.Min(pfs.Count - 1, Mathf.FloorToInt((i + 0.5f) * pfs.Count / keep))]);
                    if (k != null) { k.offset.x = k.offset.z = 0f; BuildTreeLods(k); treeKinds.Add(k); }   // trees stand on their trunk
                }
            }
            {
                var sb = new System.Text.StringBuilder("[A3] world models (tris near / far):");
                void Tris(TreeKind k) { if (k == null) return; long a = 0, b = 0; foreach (var t in k.lods[0]) a += t.mesh.GetIndexCount(t.sub) / 3; if (k.hasViews) b = k.impostor.mesh.GetIndexCount(0) / 3; else foreach (var t in k.lods[1]) b += t.mesh.GetIndexCount(t.sub) / 3; sb.Append($" {k.name} {a}/{b};"); }
                foreach (var k in treeKinds) Tris(k); foreach (var k in houseKinds) Tris(k); Tris(poleKind); foreach (var k in carKinds) Tris(k);
                Debug.Log(sb.ToString());
            }
            useTreeViews = treeKinds.Count > 0 && treeKinds.TrueForAll(k => k.hasViews);
            if (treeKinds.Count > 0 || houseKinds.Count > 0 || poleKind != null || natureKinds != null)
            {
                // rebuild detail chunks so they switch from low-poly to real models
                var redo = new List<Vector2Int>();
                foreach (var kv in chunks) if (kv.Value.lod >= 1) redo.Add(kv.Key);
                foreach (var c in redo) chunks[c].lod = -1;
            }
        }

        Material trunkMaterial;
        Texture2D crownMap;

        // Shared by every opaque crown. Bake patches of sunlit foliage and branch pockets
        // once, using the Lit shader's existing base map rather than another pass.
        static Texture2D CrownMap()
        {
            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "A3 leaf clusters", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size, v = y / (float)size;
                float broad = Mathf.PerlinNoise(u * 7f, v * 7f);
                float fine = Mathf.PerlinNoise(u * 24f, v * 24f);
                float light = Mathf.Clamp01(0.6f * broad + 0.4f * fine);
                float value = Mathf.Lerp(0.32f, 1f, Mathf.SmoothStep(0f, 1f, (light - 0.26f) * 2.1f));
                pixels[y * size + x] = new Color(value * (0.8f + 0.2f * fine), value, 0.33f + value * 0.65f);
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        void BuildTreeLods(TreeKind k)
        {
            // Count actual triangles, since individual source prefabs vary considerably.
            int tris = 0;
            foreach (var part in k.lods[0]) tris += (int)part.mesh.GetIndexCount(part.sub) / 3;
            largestTreeTris = Mathf.Max(largestTreeTris, tris);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            Material Opaque(Color color)
            {
                var mat = new Material(shader) { enableInstancing = true, color = color };
                mat.SetFloat("_Smoothness", 0.08f);
                return mat;
            }
            if (!trunkMaterial) trunkMaterial = Opaque(new Color(0.27f, 0.19f, 0.12f));
            var green = k.conifer ? new Color(0.15f, 0.29f, 0.18f) :
                k.name.Contains("Birch") ? new Color(0.37f, 0.5f, 0.19f) : new Color(0.27f, 0.42f, 0.15f);
            if (!crownMap) crownMap = CrownMap();
            var leaves = Opaque(green * 1.25f);
            leaves.SetTexture("_BaseMap", crownMap);
            var far = k.lods[1];
            far.Clear();
            far.Add(TreeBlob(k, trunkMaterial, 5, 0f, 0.28f, 0.65f, 0.09f));
            float bottom = k.conifer ? 0.09f : 0.3f;
            float widest = k.conifer ? 0.21f : 0.61f;
            far.Add(TreeBlob(k, leaves, 9, bottom, widest, 1f, 1f));
            var card = Resources.Load<Material>("A3Trees/" + k.name);
            k.hasViews = card && card.enableInstancing && card.shader.isSupported;
            k.impostor = k.hasViews ? TreeViews(k, card) : TreeBlob(k, leaves, 4, bottom, widest, 1f, 1f);
        }

        // Fixed planes avoid billboard rotation in stereo. Each pair of triangles
        // samples the matching orthographic projection from the editor bake.
        static TreePart TreeViews(TreeKind k, Material material)
        {
            var vertices = new Vector3[12];
            var uv = new Vector2[12];
            var indices = new int[18];
            void Quad(int view, Vector3 center, Vector3 right, Vector3 up)
            {
                int v = view * 4, t = view * 6;
                vertices[v] = center - right - up;
                vertices[v + 1] = center + right - up;
                vertices[v + 2] = center + right + up;
                vertices[v + 3] = center - right + up;
                uv[v] = new Vector2(view % 2, view / 2) * 0.5f;
                uv[v + 1] = uv[v] + Vector2.right * 0.5f;
                uv[v + 2] = uv[v] + Vector2.one * 0.5f;
                uv[v + 3] = uv[v] + Vector2.up * 0.5f;
                indices[t] = indices[t + 3] = v;
                indices[t + 1] = v + 1;
                indices[t + 2] = indices[t + 4] = v + 2;
                indices[t + 5] = v + 3;
            }
            // Match the three percent border in TreeBake.shader.
            Vector3 x = Vector3.right * (k.footprint.x / 1.94f);
            Vector3 y = Vector3.up * (k.height / 1.94f);
            Vector3 z = Vector3.forward * (k.footprint.y / 1.94f);
            Quad(0, k.bcentre, x, y);
            Quad(1, k.bcentre, z, y);
            Quad(2, k.bcentre + y * 0.3f, x, z);
            var mesh = new Mesh { name = k.name + " views", vertices = vertices, uv = uv, triangles = indices };
            return new TreePart { mesh = mesh, mat = material, local = Matrix4x4.identity };
        }

        // A ring between two poles in prefab space. The distant crown costs eight triangles.
        static TreePart TreeBlob(TreeKind k, Material mat, int sides, float low, float mid, float high, float width)
        {
            var v = new Vector3[sides + 2];
            var indices = new int[sides * 6];
            Vector3 origin = k.bcentre - Vector3.up * (0.5f * k.height);
            v[sides] = origin + Vector3.up * (high * k.height);
            v[sides + 1] = origin + Vector3.up * (low * k.height);
            for (int i = 0; i < sides; i++)
            {
                float angle = i * 2f * Mathf.PI / sides;
                v[i] = origin + new Vector3(Mathf.Cos(angle) * k.footprint.x * width * 0.5f,
                    mid * k.height, Mathf.Sin(angle) * k.footprint.y * width * 0.5f);
                int j = i * 6, next = (i + 1) % sides;
                indices[j] = sides; indices[j + 1] = next; indices[j + 2] = i;
                indices[j + 3] = sides + 1; indices[j + 4] = i; indices[j + 5] = next;
            }
            var mesh = new Mesh { name = k.name + " blob" };
            if (width == 1f)
            {
                // Break the regular diamond silhouette without increasing the LOD budget.
                var uv = new Vector2[v.Length];
                float phase = k.height * 1.37f + k.footprint.x;
                for (int i = 0; i < sides; i++)
                {
                    float a = i * 2f * Mathf.PI / sides;
                    float lobe = Mathf.Sin(3f * a + phase);
                    var point = v[i] - origin;
                    point.x *= 1f + 0.12f * lobe;
                    point.z *= 1f + 0.12f * lobe;
                    point.y += k.height * 0.055f * Mathf.Cos(2f * a + phase);
                    v[i] = origin + point;
                    uv[i] = new Vector2(0.5f + 0.48f * Mathf.Cos(a), 0.5f + 0.48f * Mathf.Sin(a));
                }
                v[sides].x += k.footprint.x * 0.08f * Mathf.Sin(phase);
                uv[sides] = new Vector2(0.5f, 0.5f);
                uv[sides + 1] = new Vector2(0.4f, 0.6f);
                mesh.vertices = v;
                mesh.uv = uv;
            }
            else mesh.vertices = v;
            mesh.triangles = indices;
            mesh.RecalculateNormals();
            if (width == 1f)
            {
                // A canopy scatters skylight through gaps even on the shaded side.
                var normals = mesh.normals;
                for (int i = 0; i < sides; i++)
                    normals[i] = (normals[i] + Vector3.up * 0.52f).normalized;
                mesh.normals = normals;
            }
            return new TreePart { mesh = mesh, mat = mat, local = Matrix4x4.identity };
        }

        void OnDestroy()
        {
            meadow?.Release();
            foreach (var k in treeKinds)
            {
                foreach (var part in k.lods[1]) Destroy(part.mesh);
                Destroy(k.impostor.mesh);
                Destroy(k.lods[1][1].mat); // Generated crown material. Card materials are assets.
            }
            if (townLights) Destroy(townLights);
            if (trunkMaterial) Destroy(trunkMaterial);
            if (crownMap) Destroy(crownMap);
        }

        TreeKind MakeKind(GameObject pf)
        {
            {
                if (!pf) return null;
                var lg = pf.GetComponentInChildren<LODGroup>();
                Renderer[] near, far;
                if (lg && lg.lodCount > 0)
                {
                    var L = lg.GetLODs();
                    near = L[Mathf.Min(1, L.Length - 1)].renderers;
                    far = L[L.Length - 1].renderers;
                }
                else near = far = pf.GetComponentsInChildren<Renderer>();
                var k = new TreeKind { name = pf.name, conifer = pf.name.ToLower().Contains("spruce") };
                AddParts(pf.transform, near, k.lods[0]);
                AddParts(pf.transform, far, k.lods[1]);
                if (k.lods[0].Count == 0) return null;
                return MeasureKind(k);
            }
        }

        static TreeKind MeasureKind(TreeKind k)
        {
            {
                bool any = false; var b = new Bounds();
                foreach (var part in k.lods[0])
                {
                    var mb = part.mesh.bounds;
                    for (int i = 0; i < 8; i++)
                    {
                        var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                        var w = part.local.MultiplyPoint3x4(c);
                        if (!any) { b = new Bounds(w, Vector3.zero); any = true; } else b.Encapsulate(w);
                    }
                }
                k.height = b.size.y; k.footprint = new Vector2(b.size.x, b.size.z);
                k.offset = new Vector3(-b.center.x, -b.min.y, -b.center.z);
                k.bcentre = b.center; k.bradius = b.extents.magnitude;
                return k.height > 0.01f ? k : null;
            }
        }

        void AddParts(Transform root, Renderer[] rs, List<TreePart> into)
        {
            foreach (var r in rs)
            {
                if (!r) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (!mf || !mf.sharedMesh) continue;
                var local = root.worldToLocalMatrix * r.transform.localToWorldMatrix;
                var mats = r.sharedMaterials;
                for (int s = 0; s < mf.sharedMesh.subMeshCount; s++)
                {
                    var m = mats.Length > 0 ? mats[Mathf.Min(s, mats.Length - 1)] : null;
                    if (!m) continue;
                    if (!treeMatCopies.TryGetValue(m, out var copy)) { copy = new Material(m) { enableInstancing = true }; treeMatCopies[m] = copy; }
                    into.Add(new TreePart { mesh = mf.sharedMesh, sub = s, mat = copy, local = local });
                }
            }
        }

        float[,] lastHgt; int lastHres; float lastHmax;

        ModelSet MakeModels(Vector2Int c)
        {
            var conifers = treeKinds.FindAll(k => k.conifer); var broad = treeKinds.FindAll(k => !k.conifer);
            if (conifers.Count == 0) conifers = treeKinds; if (broad.Count == 0) broad = treeKinds;
            if (treeKinds.Count == 0) buildTrees.Clear();
            var perKind = new Dictionary<TreeKind, List<Matrix4x4>>();
            foreach (var t in buildTrees)
            {
                var list = t.conifer ? conifers : broad;
                int pick = Mathf.Abs(Mathf.FloorToInt(t.pos.x * 0.137f + t.pos.z * 0.311f)) % list.Count;
                // The second model is leafless. Scatter it sparsely among the full crowns.
                if (useTreeViews && list.Count == 3 && list[pick].name == "URP_Tree_2" && t.yaw > 40f)
                    pick = (pick + (t.yaw < 200f ? 1 : 2)) % list.Count;
                var k = list[pick];
                float scale = t.h * treeHeightScale / k.height;
                var m = Matrix4x4.TRS(t.pos + Vector3.down * 0.4f, Quaternion.Euler(0f, t.yaw, 0f), Vector3.one * scale) * Matrix4x4.Translate(k.offset);
                if (!perKind.TryGetValue(k, out var ml)) perKind[k] = ml = new List<Matrix4x4>();
                ml.Add(m);
            }
            foreach (var hs in buildHouses)
            {
                var k = houseKinds[Mathf.Abs(Mathf.FloorToInt(hs.pos.x * 0.173f + hs.pos.z * 0.291f)) % houseKinds.Count];
                float scale = Mathf.Min(hs.w / Mathf.Max(k.footprint.x, 0.01f), hs.d / Mathf.Max(k.footprint.y, 0.01f)) * 1.05f;
                var m = Matrix4x4.TRS(hs.pos + Vector3.down * 0.2f, Quaternion.Euler(0f, hs.yaw, 0f), Vector3.one * scale) * Matrix4x4.Translate(k.offset);
                if (!perKind.TryGetValue(k, out var ml)) perKind[k] = ml = new List<Matrix4x4>();
                ml.Add(m);
            }
            if (poleKind != null && buildPoles.Count > 0) perKind[poleKind] = new List<Matrix4x4>(buildPoles);
            foreach (var (kind, m) in buildNature)
            {
                if (!perKind.TryGetValue(natureKinds[kind], out var ml)) perKind[natureKinds[kind]] = ml = new List<Matrix4x4>();
                ml.Add(m);
            }
            // one instance per model, with its bounding sphere and the part matrices of both LODs
            var insts = new List<Inst>();
            foreach (var kv in perKind)
                foreach (var m in kv.Value)
                {
                    var k = kv.Key;
                    var it = new Inst { k = k, c = m.MultiplyPoint3x4(k.bcentre), r = k.bradius * ((Vector3)m.GetColumn(0)).magnitude };
                    if (k.hasViews)
                    {
                        // One root matrix covers the cards and both shadow proxies.
                        // Only shortlisted trees need the full mesh transforms.
                        it.m1 = new[] { m };
                    }
                    else
                    {
                        it.m0 = new Matrix4x4[k.lods[0].Count]; for (int i = 0; i < it.m0.Length; i++) it.m0[i] = m * k.lods[0][i].local;
                        it.m1 = new Matrix4x4[k.lods[1].Count]; for (int i = 0; i < it.m1.Length; i++) it.m1[i] = m * k.lods[1][i].local;
                    }
                    insts.Add(it);
                }
            // bucket into a 4 x 4 grid of cells, then refit cell, quadrant and chunk bounds
            float cs = chunkSize, ox = c.x * cs, oz = c.y * cs, cw = cs / 4f;
            int CellOf(Inst it) => Mathf.Clamp(Mathf.FloorToInt((it.c.z - oz) / cw), 0, 3) * 4 + Mathf.Clamp(Mathf.FloorToInt((it.c.x - ox) / cw), 0, 3);
            var counts = new int[16];
            foreach (var it in insts) counts[CellOf(it)]++;
            var ms = new ModelSet { inst = new Inst[insts.Count] };
            int start = 0;
            for (int i = 0; i < 16; i++) { ms.cells[i] = new Cell { start = start, count = 0 }; start += counts[i]; }
            foreach (var it in insts)
            {
                var cell = ms.cells[CellOf(it)];
                var ib = new Bounds(it.c, Vector3.one * (2f * it.r));
                if (cell.count == 0) cell.b = ib; else cell.b.Encapsulate(ib);
                ms.inst[cell.start + cell.count++] = it;
            }
            bool any = false;
            for (int i = 0; i < 16; i++)
            {
                var cell = ms.cells[i]; if (cell.count == 0) continue;
                int q = (i / 8) * 2 + (i % 4) / 2;                 // cell row 0-1 / col 0-1 -> quadrant
                if (ms.quadCount[q] == 0) ms.quad[q] = cell.b; else ms.quad[q].Encapsulate(cell.b);
                ms.quadCount[q] += cell.count;
                if (!any) { ms.all = cell.b; any = true; } else ms.all.Encapsulate(cell.b);
            }
            return ms;
        }

        public int StatCalls, StatInstances, StatChunksWithModels;
        class DrawList { public Mesh mesh; public int sub; public Material mat; public int mode; public readonly List<Matrix4x4> m = new List<Matrix4x4>(); }
        readonly List<DrawList> liveLists = new List<DrawList>();
        static UnityEngine.Rendering.ShadowCastingMode ShadowMode(int mode) => mode == 2 ? UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly : mode == 1 ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        readonly Plane[] frustum = new Plane[6];

        DrawList ListFor(TreePart part, int mode)
        {
            var dl = part.lists[mode];
            if (dl == null) { dl = part.lists[mode] = new DrawList { mesh = part.mesh, sub = part.sub, mat = part.mat, mode = mode }; liveLists.Add(dl); }
            return dl;
        }

        // ---- culling helpers
        const int Out = 0, Partial = 1, In = 2;
        int Classify(in Bounds b)                                    // box against the 6 frustum planes
        {
            bool partial = false; Vector3 c = b.center, e = b.extents;
            for (int i = 0; i < 6; i++)
            {
                var n = frustum[i].normal;
                float r = e.x * Mathf.Abs(n.x) + e.y * Mathf.Abs(n.y) + e.z * Mathf.Abs(n.z);
                float d = n.x * c.x + n.y * c.y + n.z * c.z + frustum[i].distance;
                if (d + r < 0f) return Out;
                if (d - r < 0f) partial = true;
            }
            return partial ? Partial : In;
        }
        bool SphereIn(Vector3 c, float r)
        {
            for (int i = 0; i < 6; i++) { var n = frustum[i].normal; if (n.x * c.x + n.y * c.y + n.z * c.z + frustum[i].distance < -r) return false; }
            return true;
        }

        // Terrain occlusion: a cell is hidden when the lines from the camera to its top centre and its 4 top corners all
        // pass below the ground (sampled from the chunks' cached height grids every 12 units).
        Chunk hcChunk; Vector2Int hcKey = new Vector2Int(int.MinValue, 0);
        bool GroundAbove(float x, float z, float y)
        {
            float cs = chunkSize; int cx = Mathf.FloorToInt(x / cs), cz = Mathf.FloorToInt(z / cs);
            if (cx != hcKey.x || cz != hcKey.y) { hcKey = new Vector2Int(cx, cz); chunks.TryGetValue(hcKey, out hcChunk); }
            if (hcChunk == null || hcChunk.hgt == null || y >= hcChunk.hmax) return false;
            int res = hcChunk.hres; float fx = (x - cx * cs) / cs * res, fz = (z - cz * cs) / cs * res;
            int ix = Mathf.Min((int)fx, res - 1), iz = Mathf.Min((int)fz, res - 1); fx -= ix; fz -= iz;
            var g = hcChunk.hgt;
            float h = Mathf.Lerp(Mathf.Lerp(g[ix, iz], g[ix + 1, iz], fx), Mathf.Lerp(g[ix, iz + 1], g[ix + 1, iz + 1], fx), fz);
            return h > y + 0.5f;
        }
        bool RayBlocked(Vector3 eye, Vector3 p)
        {
            float dx = eye.x - p.x, dz = eye.z - p.z, len = Mathf.Sqrt(dx * dx + dz * dz);
            if (len < 40f) return false;
            int n = Mathf.CeilToInt(len / 12f);
            for (int i = 1; i < n; i++)
            {
                float t = (float)i / n;
                if (GroundAbove(p.x + dx * t, p.z + dz * t, p.y + (eye.y - p.y) * t)) return true;
            }
            return false;
        }
        bool CellOccluded(in Bounds b, Vector3 eye)
        {
            float y = b.max.y;
            if (!RayBlocked(eye, new Vector3(b.center.x, y, b.center.z))) return false;
            if (!RayBlocked(eye, new Vector3(b.min.x, y, b.min.z))) return false;
            if (!RayBlocked(eye, new Vector3(b.max.x, y, b.max.z))) return false;
            if (!RayBlocked(eye, new Vector3(b.min.x, y, b.max.z))) return false;
            return RayBlocked(eye, new Vector3(b.max.x, y, b.min.z));
        }

        int cullFrame, occlWindow, occlEligible, occlHits, occlSleepUntil;
        const int OcclTestsPerFrame = 40;
        Vector3 cullEye; float cullK = 1000f;

        // Hierarchical culling of every model instance (trees, houses, poles, cars), then one instanced draw call per
        // mesh/material/shadow-mode for all chunks together.
        void DrawTrees(Vector3 p)
        {
            var ac = AdaptiveCulling.Instance;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var c = cam ? cam : Camera.main;
            bool freeze = ac && ac.freeze;
            if (!freeze)
            {
                if (c)
                {
                    // a headset sees further to the sides than the one flat camera Unity describes here
                    ViewPlanes(c, frustum);
                    cullEye = c.transform.position;
                    cullK = c.pixelHeight / (2f * Mathf.Tan(c.fieldOfView * 0.5f * Mathf.Deg2Rad));   // pixels per unit at distance 1
                }
                else cullEye = p;
                float fogEnd = RenderSettings.fog && RenderSettings.fogMode == FogMode.Linear
                    ? RenderSettings.fogEndDistance : float.PositiveInfinity;
                Collect(ac, c != null, fogEnd);
            }
            // draw (when frozen, the last frame's lists are drawn again, so you can fly away and look at the result)
            StatCalls = 0; StatInstances = 0;
            var wb = new Bounds(cullEye, new Vector3(6000f, 6000f, 6000f));
            foreach (var dl in liveLists)
            {
                if (dl.m.Count == 0) continue;
                var rp = new RenderParams(dl.mat) { worldBounds = wb, shadowCastingMode = ShadowMode(dl.mode), receiveShadows = true, layer = gameObject.layer };
                for (int start = 0; start < dl.m.Count; start += 1023)
                {
                    int n = Mathf.Min(1023, dl.m.Count - start);
                    Graphics.RenderMeshInstanced(rp, dl.mesh, dl.sub, dl.m, n, start);
                    StatCalls++; StatInstances += n;
                }
            }
            if (ac) { ac.world.drawCalls = StatCalls; if (!freeze) ac.world.cpuMs = (float)sw.Elapsed.TotalMilliseconds; }
        }

        void Submit(Inst it, int lod, int mode)
        {
            var parts = it.k.lods[lod];
            if (it.k.hasViews)
            {
                var root = it.m1[0];
                foreach (var part in parts) ListFor(part, mode).m.Add(lod == 0 ? root * part.local : root);
                return;
            }
            var mats = lod == 0 ? it.m0 : it.m1;
            for (int j = 0; j < parts.Count; j++) ListFor(parts[j], mode).m.Add(mats[j]);
        }

        // Bounded max-heap. Immediately send rejected or displaced candidates to LOD1.
        struct Candidate { public Inst tree; public float distance; }
        Candidate[] nearest = new Candidate[120];
        int nearestLimit;
        int nearestCount;

        Inst RankTree(Inst tree, float distance)
        {
            int i;
            Inst rejected = null;
            if (nearestCount < nearestLimit)
            {
                i = nearestCount++;
                while (i > 0)
                {
                    int parent = (i - 1) / 2;
                    if (nearest[parent].distance >= distance) break;
                    nearest[i] = nearest[parent];
                    i = parent;
                }
            }
            else
            {
                if (nearestCount == 0 || distance >= nearest[0].distance) return tree;
                rejected = nearest[0].tree;
                i = 0;
                while (2 * i + 1 < nearestCount)
                {
                    int child = 2 * i + 1;
                    if (child + 1 < nearestCount && nearest[child + 1].distance > nearest[child].distance) child++;
                    if (nearest[child].distance <= distance) break;
                    nearest[i] = nearest[child];
                    i = child;
                }
            }
            nearest[i] = new Candidate { tree = tree, distance = distance };
            return rejected;
        }

        void Collect(AdaptiveCulling ac, bool haveCam, float fogEnd)
        {
            foreach (var dl in liveLists) dl.m.Clear();
            cullFrame++;
            bool useFrustum = haveCam && (!ac || ac.frustum);
            bool sizeCull = ac && ac.sizeCulling, screenLod = ac && ac.screenSpaceLod;
            bool occl = ac && ac.terrainOcclusion && cullFrame >= occlSleepUntil;
            float cullPx = ac ? ac.WorldCullPx : 0f, lodPx = ac ? ac.Lod0Px : 220f, shR = ac ? ac.ShadowRange : modelShadowRange;
            treeShadowDistance = Mathf.Clamp(treeShadowDistance, 0f, 192f);
            if (ac) ac.treeShadowBase = treeShadowDistance;
            float treeRange = ac ? ac.TreeShadowRange : treeShadowDistance;
            float maxRange = Mathf.Max(shR, treeRange);
            float shR2 = maxRange * maxRange;
            int limit = Mathf.Max(0, maxLod0Trees);
            // Small URP meshes can retain foliage at smaller screen sizes. Keep this
            // independent of house/vehicle LOD and reduce detail as frame pressure rises.
            float quality = ac ? ac.quality : 1f;
            float treePx = largestTreeTris <= 2100 ? Mathf.Min(lodPx, Mathf.Lerp(164f, 54f, quality)) : lodPx;
            if (largestTreeTris > 0)
            {
                int budget = Mathf.RoundToInt(treeTriangleBudget * Mathf.Lerp(0.25f, 1f, quality));
                limit = Mathf.Min(limit, budget / largestTreeTris);
            }
            if (nearest.Length < limit) nearest = new Candidate[limit];
            nearestLimit = limit;
            nearestCount = 0;
            float nearOccl2 = 150f * 150f;
            var st = new AdaptiveCulling.WorldStats();
            int tests = 0;
            Vector3 eye = cullEye;

            foreach (var kv in chunks)
            {
                var ch = kv.Value; var ms = ch.models;
                if (ms == null || ch.lod < 1 || ms.inst.Length == 0) continue;
                st.total += ms.inst.Length;
                int mAll = useFrustum ? Classify(ms.all) : In;
                bool shAll = ms.all.SqrDistance(eye) < shR2;
                if (mAll == Out && !shAll) { st.frustum += ms.inst.Length; continue; }
                for (int q = 0; q < 4; q++)
                {
                    if (ms.quadCount[q] == 0) continue;
                    int mq = mAll == Partial ? Classify(ms.quad[q]) : mAll;
                    bool shq = shAll && ms.quad[q].SqrDistance(eye) < shR2;
                    if (mq == Out && !shq) { st.frustum += ms.quadCount[q]; continue; }
                    int r0 = (q / 2) * 2, c0 = (q % 2) * 2;
                    for (int ci = 0; ci < 4; ci++)
                    {
                        var cell = ms.cells[(r0 + ci / 2) * 4 + c0 + ci % 2];
                        if (cell.count == 0) continue;
                        int mc = mq == Partial ? Classify(cell.b) : mq;
                        float cd2 = cell.b.SqrDistance(eye);
                        bool shc = shq && cd2 < shR2;
                        if (mc == Out && !shc) { st.frustum += cell.count; continue; }
                        if (mc != Out && occl && cd2 > nearOccl2)
                        {
                            if (cullFrame >= cell.nextTest && tests < OcclTestsPerFrame)
                            {
                                tests++;
                                cell.occluded = CellOccluded(cell.b, eye);
                                cell.nextTest = cullFrame + (cell.occluded ? 2 : 10) + (cell.start & 3);   // hidden cells are re-checked sooner
                            }
                            occlEligible += cell.count;
                            if (cell.occluded) { st.occluded += cell.count; st.cellsOccluded++; occlHits += cell.count; continue; }
                        }
                        for (int i = cell.start, end = cell.start + cell.count; i < end; i++)
                        {
                            var it = ms.inst[i];
                            bool vis = mc != Out && (mc == In || SphereIn(it.c, it.r));
                            float d = Mathf.Sqrt((it.c - eye).sqrMagnitude);
                            bool tree = it.k.impostor != null;
                            if (tree && d > fogEnd) continue;
                            bool sh = tree ? d < treeRange && d < treeImpostorDistance : d - it.r < shR;
                            if (!vis && !sh) { st.frustum++; continue; }
                            float px = 2f * it.r * cullK / Mathf.Max(d, 0.01f);       // projected diameter in pixels
                            if (sizeCull && px < cullPx) { st.small++; continue; }
                            int lod = screenLod ? (px >= lodPx ? 0 : 1) : (d < detailLodRange ? 0 : 1);
                            if (tree)
                            {
                                if (sh) Submit(it, 1, 2); // shadow pass always uses the opaque LOD1
                                if (!vis) { st.shadowOnly++; continue; }
                                if (d >= treeImpostorDistance)
                                {
                                    // Both generated LOD1 parts use the prefab root transform.
                                    ListFor(it.k.impostor, 0).m.Add(it.m1[0]);
                                    st.impostors++;
                                    continue;
                                }
                                if (screenLod ? px >= treePx : lod == 0) it = RankTree(it, d);
                                if (it != null)
                                {
                                    if (it.k.hasViews) ListFor(it.k.impostor, 0).m.Add(it.m1[0]);
                                    else Submit(it, 1, 0);
                                    st.lod1++;
                                }
                                continue;
                            }
                            if (!vis) st.shadowOnly++; else if (lod == 0) st.lod0++; else st.lod1++;
                            Submit(it, lod, vis ? (sh ? 1 : 0) : 2);
                        }
                    }
                }
            }
            for (int i = 0; i < nearestCount; i++) Submit(nearest[i].tree, 0, 0);
            st.lod0 += nearestCount;
            st.cellsTested = tests;
            CollectCars(ref st, useFrustum, sizeCull, cullPx, shR);

            // Adaptive part of the occlusion stage: measure what it removes; if it removes almost nothing for a while
            // (e.g. flying high over flat land) the tests are paused for 3 seconds, then tried again.
            if (ac && ac.terrainOcclusion)
            {
                if (cullFrame >= occlSleepUntil && ++occlWindow >= 60)
                {
                    ac.occlusionBenefit = occlEligible > 0 ? (float)occlHits / occlEligible : 0f;
                    if (ac.occlusionBenefit < 0.02f) { occlSleepUntil = cullFrame + 180; foreach (var kv in chunks) if (kv.Value.models != null) foreach (var cl in kv.Value.models.cells) if (cl != null) cl.occluded = false; }
                    occlWindow = occlEligible = occlHits = 0;
                }
                ac.occlusionSleeping = cullFrame < occlSleepUntil;
            }
            if (ac) { float cpu = ac.world.cpuMs; int dc = ac.world.drawCalls; ac.world = st; ac.world.cpuMs = cpu; ac.world.drawCalls = dc; }
        }

        // ------------------------------------------------------------------ power poles and wires
        TreeKind poleKind;
        readonly List<Matrix4x4> buildPoles = new List<Matrix4x4>();
        Material wireMat;

        bool TouchesAirport(Vector2Int c)
        {
            float cs = chunkSize, wx = c.x * cs, wz = c.y * cs;
            return Excluded(wx, wz, 0) || Excluded(wx + cs, wz, 0) || Excluded(wx, wz + cs, 0) || Excluded(wx + cs, wz + cs, 0) || exclude.Overlaps(new Rect(wx, wz, cs, cs));
        }

        const int townCell = 8, links = 3;
        const float roadW = 11f, roadLift = 0.4f, roadBudgetMs = 1.5f;
        Vector2Int ChunkAt(Vector2 p) => Vector2Int.FloorToInt(p / chunkSize);
        static Vector2 Left(Vector2 t) => new Vector2(-t.y, t.x);
        static Vector3 XZ(Vector2 p, float y = 0) => new Vector3(p.x, y, p.y);

        class Route
        {
            public List<Vector2> points = new List<Vector2>();
            public List<float> height = new List<float>(), length = new List<float>();
            public HashSet<Vector2Int> bins = new HashSet<Vector2Int>();
            public float End => length[length.Count - 1];
            public Vector2 Sample(float u, out Vector2 t, out float y, out float grade)
            {
                int i = length.BinarySearch(u);
                i = Mathf.Clamp(i < 0 ? ~i : i, 1, length.Count - 1);
                float span = length[i] - length[i - 1], f = (u - length[i - 1]) / span;
                t = (points[i] - points[i - 1]).normalized;
                grade = (height[i] - height[i - 1]) / span;
                y = Mathf.Lerp(height[i - 1], height[i], f);
                return Vector2.Lerp(points[i - 1], points[i], f);
            }
        }

        readonly Dictionary<Vector2Int, Vector2Int?> nodes = new();
        readonly Dictionary<(Vector2Int a, Vector2Int b), Route> routes = new();
        readonly Dictionary<Vector2Int, List<(Route path, int i)>> roadBins = new();
        readonly System.Diagnostics.Stopwatch roadWatch = new();
        IEnumerator<int> roadWork;
        Vector2Int roadCenter;
        int roadRange;

        void StreamRoads(Vector3 p)
        {
            var center = Vector2Int.FloorToInt(new Vector2(p.x, p.z) / (townCell * chunkSize));
            int range = Mathf.CeilToInt(view / (townCell * chunkSize)) + 4;
            if (center != roadCenter || range > roadRange || range < roadRange - 1)
            {
                roadCenter = center;
                roadRange = range;
                roadWork = PlanRoads(center, range).GetEnumerator();
            }
            if (roadWork == null) return;
            roadWatch.Restart();
            do
            {
                if (!roadWork.MoveNext()) { roadWork = null; break; }
                if (roadWork.Current == 1) break;
            } while (roadWatch.Elapsed.TotalMilliseconds < roadBudgetMs);
        }

        static int CompareNode(Vector2Int a, Vector2Int b) =>
            a.x == b.x ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x);

        // Only completed edges are published. The planner can be abandoned on a teleport.
        IEnumerable<int> PlanRoads(Vector2Int center, int range)
        {
            bool Far(Vector2Int c) => Mathf.Max(Mathf.Abs(c.x - center.x), Mathf.Abs(c.y - center.y)) > range + 3;
            if (biomeCache.Count > 32768) biomeCache.Clear();
            foreach (var key in new List<Vector2Int>(nodes.Keys))
                if (Far(key)) nodes.Remove(key);
            foreach (var key in new List<(Vector2Int a, Vector2Int b)>(routes.Keys))
            {
                if (!Far(Vector2Int.FloorToInt((Vector2)key.a / townCell))) continue;
                var old = routes[key];
                if (old != null)
                    foreach (var bin in old.bins)
                    {
                        var list = roadBins[bin];
                        list.RemoveAll(s => s.path == old);
                        if (list.Count == 0) roadBins.Remove(bin);
                    }
                routes.Remove(key);
                yield return 0;
            }
            for (int r = 0; r <= range; r++)
            for (int x = -r; x <= r; x++)
            for (int z = -r; z <= r; z++)
            {
                if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) != r) continue;
                var cell = center + new Vector2Int(x, z);
                var nearby = new List<Vector2Int>();
                for (int i = -2; i <= 2; i++)
                for (int j = -2; j <= 2; j++)
                {
                    var k = cell + new Vector2Int(i, j);
                    if (!nodes.TryGetValue(k, out var node))
                    {
                        var rng = new System.Random(unchecked(seed ^ k.x * 73856093 ^ k.y * 19349663));
                        var target = new Vector2Int(rng.Next(townCell), rng.Next(townCell));
                        int best = int.MaxValue;
                        for (int u = 0; u < townCell; u++)
                        for (int v = 0; v < townCell; v++)
                        {
                            var offset = new Vector2Int(u, v);
                            int d = (offset - target).sqrMagnitude;
                            if (d >= best) continue;
                            yield return 0;
                            var c = k * townCell + offset;
                            var b = BiomeOf(c);
                            if ((b != Biome.Village && b != Biome.Town && b != Biome.City) || TouchesAirport(c)) continue;
                            var mid = ChunkCenter(c);
                            if (Excluded(mid.x, mid.y, chunkSize + roadW) || IsWater(mid.x, mid.y)) continue;
                            best = d;
                            node = c;
                        }
                        nodes[k] = node;
                    }
                    if (node.HasValue && k != cell) nearby.Add(node.Value);
                }
                yield return 0;
                if (!nodes[cell].HasValue) continue;
                var a = nodes[cell].Value;
                nearby.Sort((b, c) => {
                    int cmp = (b - a).sqrMagnitude.CompareTo((c - a).sqrMagnitude);
                    return cmp == 0 ? CompareNode(b, c) : cmp;
                });
                for (int n = 0; n < Mathf.Min(links, nearby.Count); n++)
                {
                    var b = nearby[n];
                    var key = CompareNode(a, b) < 0 ? (a, b) : (b, a);
                    if (routes.ContainsKey(key)) continue;
                    foreach (int step in FindRoute(key.Item1, key.Item2)) yield return step;
                    if (!routes.ContainsKey(key)) routes[key] = null;
                    yield return 1;
                }
            }
        }

        readonly List<PowerLines.Clear> roadClear = new List<PowerLines.Clear>();
        // Roads swing gently round a tower that stands in their way.
        Vector2 AroundPylons(Vector2 p, Vector2 t)
        {
            roadClear.Clear();
            (power ??= new PowerLines(this)).Around(p, 90f, roadClear);
            foreach (var c in roadClear)
            {
                var d = p - c.a; float along = Vector2.Dot(d, t), lateral = Vector2.Dot(d, Left(t));
                const float keep = 27f;
                if (Mathf.Abs(along) > 90f || Mathf.Abs(lateral) >= keep) continue;
                p += Left(t) * ((lateral >= 0f ? keep - lateral : -keep - lateral) * Mathf.Exp(-along * along / 1100f));
            }
            return p;
        }

        IEnumerable<int> FindRoute(Vector2Int a, Vector2Int b)
        {
            float step = chunkSize * 0.5f;
            var start = a * 2 + Vector2Int.one;
            var goal = b * 2 + Vector2Int.one;
            var lo = Vector2Int.Min(start, goal) - Vector2Int.one * 6;
            var hi = Vector2Int.Max(start, goal) + Vector2Int.one * 6;
            var heights = new Dictionary<Vector2Int, float>();
            float H(Vector2Int q)
            {
                if (!heights.TryGetValue(q, out float h))
                    heights[q] = h = HeightAt(q.x * step, q.y * step);
                return h;
            }
            var open = new SortedSet<(float f, int id, int x, int z)>();
            var cost = new Dictionary<Vector2Int, float> { [start] = 0 };
            var parent = new Dictionary<Vector2Int, Vector2Int>();
            var closed = new HashSet<Vector2Int>();
            int id = 0;
            open.Add((0, id++, start.x, start.y));
            while (open.Count > 0)
            {
                yield return 0;
                var item = open.Min;
                open.Remove(item);
                var q = new Vector2Int(item.x, item.z);
                if (!closed.Add(q)) continue;
                if (q == goal) break;
                for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (dx == 0 && dz == 0) continue;
                    var dir = new Vector2Int(dx, dz);
                    // Jump straight to the opposite bank. Water is never an expansion point.
                    for (int k = 1; k <= 5; k++)
                    {
                        var next = q + dir * k;
                        if (next.x < lo.x || next.y < lo.y || next.x > hi.x || next.y > hi.y) break;
                        var p = (Vector2)next * step;
                        if (Excluded(p.x, p.y, chunkSize + roadW)) break;
                        if (H(next) < groundY + 0.3f) continue;
                        if (closed.Contains(next)) break;
                        float d = dir.magnitude * k * step;
                        float slope = (H(next) - H(q)) / d;
                        var mid = p - (Vector2)dir * (d * 0.5f / dir.magnitude);
                        bool wet = k > 1 || IsWater(mid.x, mid.y);
                        Climate(p.x, p.y, out _, out float boggy);
                        float g = cost[q] + d * (1 + 75 * slope * slope + (wet ? 7 : 0) + 5 * boggy);
                        if (cost.TryGetValue(next, out float prev) && g >= prev) break;
                        cost[next] = g;
                        parent[next] = q;
                        open.Add((g + (next - goal).magnitude * step, id++, next.x, next.y));
                        break;
                    }
                }
            }
            if (!parent.ContainsKey(goal)) yield break;
            var line = new List<Vector2>();
            for (var q = goal; ; q = parent[q])
            {
                line.Add((Vector2)q * step);
                if (q == start) break;
            }
            line.Reverse();
            for (int pass = 0; pass < 2; pass++)
            {
                var smooth = new List<Vector2> { line[0] };
                for (int i = 1; i < line.Count; i++)
                {
                    smooth.Add(Vector2.Lerp(line[i-1], line[i], 0.25f));
                    smooth.Add(Vector2.Lerp(line[i-1], line[i], 0.75f));
                }
                smooth.Add(line[line.Count-1]);
                line = smooth;
                yield return 0;
            }

            var path = new Route();
            float u = 0, wetRun = 0;
            for (int i = 1; i < line.Count; i++)
            {
                int count = Mathf.CeilToInt(Vector2.Distance(line[i-1], line[i]) / 8f);
                for (int j = i == 1 ? 0 : 1; j <= count; j++)
                {
                    yield return 0;
                    var p = Vector2.Lerp(line[i-1], line[i], (float)j / count);
                    if (powerLines) p = AroundPylons(p, (line[i] - line[i-1]).normalized);
                    if (TouchesAirport(ChunkAt(p))) yield break;
                    float ds = path.points.Count == 0 ? 0 : Vector2.Distance(path.points[path.points.Count-1], p);
                    float h = HeightAt(p.x, p.y);
                    bool water = h < groundY + 0.3f;
                    wetRun = water ? wetRun + ds : 0;
                    if (wetRun > 4 * step) yield break;
                    path.points.Add(p);
                    path.length.Add(u += ds);
                    path.height.Add(Mathf.Max(h, groundY + (water ? deckClear : 0.6f)) + roadLift);
                }
            }
            // Propagate deck approaches along the curve in both directions.
            for (int pass = 0; pass < 2; pass++)
            for (int j = 1; j < path.points.Count; j++)
            {
                int i = pass == 0 ? j : path.points.Count - 1 - j;
                int prev = pass == 0 ? i - 1 : i + 1;
                float ramp = Mathf.Min(groundY + deckClear + roadLift, path.height[prev]);
                path.height[i] = Mathf.Max(path.height[i], ramp - rampSlope * Mathf.Abs(path.length[i] - path.length[prev]));
            }
            var index = new Dictionary<Vector2Int, List<int>>();
            for (int i = 1; i < path.points.Count; i++)
            {
                yield return 0;
                var mid = (path.points[i-1] + path.points[i]) * 0.5f;
                var min = ChunkAt(mid - Vector2.one * 85);
                var max = ChunkAt(mid + Vector2.one * 85);
                for (int x = min.x; x <= max.x; x++)
                for (int z = min.y; z <= max.y; z++)
                {
                    var c = new Vector2Int(x, z);
                    if (!index.TryGetValue(c, out var ids)) index[c] = ids = new();
                    ids.Add(i);
                }
            }
            routes[(a,b)] = path;
            foreach (var pair in index)
            {
                path.bins.Add(pair.Key);
                if (!roadBins.TryGetValue(pair.Key, out var list)) roadBins[pair.Key] = list = new();
                foreach (int i in pair.Value) list.Add((path, i));
                if (chunks.TryGetValue(pair.Key, out var ch)) ch.lod = -1;
            }
        }

        bool NearestRoad(Vector2 p, out float dist, out Vector2 tangent, out float y, float radius = 80f)
        {
            return ProjectRoad(p, radius, out dist, out tangent, out y, out _);
        }

        bool ProjectRoad(Vector2 p, float radius, out float dist, out Vector2 tangent, out float y, out Vector2 foot)
        {
            foot = default;
            float best = radius * radius;
            tangent = Vector2.zero;
            y = 0;
            dist = float.PositiveInfinity;
            if (!roadBins.TryGetValue(ChunkAt(p), out var list)) return false;
            foreach (var (path, i) in list)
            {
                var a = path.points[i-1];
                var delta = p - a;
                if (Mathf.Abs(delta.x) > radius + 8 || Mathf.Abs(delta.y) > radius + 8) continue;
                var v = path.points[i] - a;
                float f = Mathf.Clamp01(Vector2.Dot(delta, v) / v.sqrMagnitude);
                float d = (delta - v * f).sqrMagnitude;
                if (d > best) continue;
                float h = Mathf.Lerp(path.height[i-1], path.height[i], f);
                var t = v.normalized;
                if (d == best && (h < y || (h == y && (t.x < tangent.x || (t.x == tangent.x && t.y <= tangent.y))))) continue;
                best = d;
                y = h;
                tangent = t;
                foot = a + v * f;
            }
            if (tangent == Vector2.zero) return false;
            dist = Mathf.Sqrt(best);
            return true;
        }

        float RoadGround(float x, float z)
        {
            float h = HeightAt(x, z);
            const float reach = roadW * 0.9f;
            if (h < groundY + 0.3f || !NearestRoad(new Vector2(x,z), out float d, out _, out float y, reach)) return h;
            if (y - h > 1.6f && y <= groundY + deckClear + roadLift) return h;
            return Mathf.Lerp(y - roadLift, h, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(roadW * 0.5f, reach, d)));
        }

        void BesideRoad(float wx, float wz, ref Vector3 local, ref float yaw)
        {
            var origin = new Vector2(wx, wz);
            var p = origin + new Vector2(local.x, local.z);
            if (!ProjectRoad(p, 80, out _, out var t, out _, out var foot)) return;
            var normal = Left(t);
            if (Vector2.Dot(normal, foot - p) < 0) normal = -normal;
            var q = foot - normal * Mathf.Lerp(22, 35, Mathf.Repeat(local.x * 0.13f, 1)) - origin;
            if (q.x < 16 || q.y < 16 || q.x > chunkSize - 16 || q.y > chunkSize - 16) return;
            local = XZ(q);
            yaw = Mathf.Atan2(normal.x, normal.y) * Mathf.Rad2Deg;
        }

        bool PoleAt(Route path, float u, out Vector3 basePos, out Vector2 t)
        {
            basePos = default;
            var mid = path.Sample(u, out t, out float y, out _);
            var p = mid + Left(t) * 9.5f;
            var c = ChunkAt(p);
            if (u >= path.End || TouchesAirport(c) || BiomeOf(c) == Biome.City || Excluded(p.x,p.y,10)) return false;
            float h = RoadGround(p.x,p.y);
            if (h < groundY + 0.5f || y - HeightAt(mid.x,mid.y) >= 1.6f || IsWater(p.x,p.y)) return false;
            if (OnRoad(c, XZ(p - (Vector2)c * chunkSize), 7)) return false;
            basePos = XZ(p, h - 0.3f);
            return true;
        }

        void PoleFrame(Vector2 t, out Quaternion rot, out Vector3 acrossW, out Vector3 alongW)
        {
            acrossW = XZ(Left(t));
            alongW = XZ(t);
            rot = Quaternion.LookRotation(poleKind.footprint.x > poleKind.footprint.y ? alongW : acrossW);
        }


        // The 4 insulator tops (measured on the model: 97.8 % of the height, 84 % out along the cross-arm, two arms).
        void PoleAttach(Vector3 basePos, Vector3 acrossW, Vector3 alongW, Vector3[] into)
        {
            float s = A3Options.WorldScale, H = poleKind.height * s, half = Mathf.Max(poleKind.footprint.x, poleKind.footprint.y) * 0.5f * s;
            int i = 0;
            for (int a = -1; a <= 1; a += 2)
                for (int b = -1; b <= 1; b += 2)
                    into[i++] = basePos + Vector3.up * (0.978f * H) + acrossW * (a * 0.84f * half) + alongW * (b * 0.025f * H);
        }

        void BuildPoles(Vector2Int c, Chunk ch, int lod)
        {
            if (ch.wires) { Destroy(ch.wires.GetComponent<MeshFilter>().sharedMesh); Destroy(ch.wires); ch.wires = null; }
            if (poleKind == null || lod < 1 || TouchesAirport(c)) return;
            float cs = chunkSize, s = A3Options.WorldScale;
            var verts = lod == 2 ? new List<Vector3>() : null; var norms = lod == 2 ? new List<Vector3>() : null; var tris = lod == 2 ? new List<int>() : null;
            var origin = new Vector3(c.x * cs, 0f, c.y * cs);
            Vector3[] a4 = new Vector3[4], b4 = new Vector3[4];
            if (!roadBins.TryGetValue(c, out var list)) return;
            float spacing = Mathf.Max(10, poleSpacing);
            foreach (var (path, i) in list)
            {
                float first = 37 + Mathf.Ceil((path.length[i-1] - 37) / spacing) * spacing;
                for (float u = first; u < path.length[i]; u += spacing)
                {
                    if (!PoleAt(path, u, out var bp, out var t) || ChunkAt(new Vector2(bp.x,bp.z)) != c) continue;
                    PoleFrame(t, out var rot, out var acrossW, out var alongW);
                    buildPoles.Add(Matrix4x4.TRS(bp, rot, Vector3.one * s) * Matrix4x4.Translate(poleKind.offset));
                    if (verts == null || !PoleAt(path, u + spacing, out var bq, out var next)) continue;
                    PoleFrame(next, out _, out var acrossNext, out var alongNext);
                    PoleAttach(bp, acrossW, alongW, a4); PoleAttach(bq, acrossNext, alongNext, b4);
                    for (int w = 0; w < 4; w++) Wire(a4[w] - origin, b4[w] - origin, verts, norms, tris);
                }
            }
            if (verts == null || verts.Count == 0) return;
            if (!wireMat)
            {
                wireMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Power wire", enableInstancing = true };
                wireMat.SetColor("_BaseColor", new Color(0.045f, 0.045f, 0.05f)); wireMat.SetFloat("_Smoothness", 0.35f);
            }
            var mesh = new Mesh { name = "Wires" };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetTriangles(tris, 0); mesh.RecalculateBounds();
            ch.wires = new GameObject("Wires");
            ch.wires.transform.SetParent(ch.go.transform, false);
            ch.wires.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = ch.wires.AddComponent<MeshRenderer>();
            mr.sharedMaterial = wireMat; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // A sagging wire: a thin 3-sided tube along a parabola.
        static void Wire(Vector3 a, Vector3 b, List<Vector3> v, List<Vector3> n, List<int> t)
        {
            const int segs = 10; const float r = 0.085f;
            float sag = Vector3.Distance(a, b) * 0.022f;
            var dir = (b - a).normalized; var n1 = Vector3.Cross(dir, Vector3.up).normalized; var n2 = Vector3.Cross(n1, dir);
            int start = v.Count;
            for (int i = 0; i <= segs; i++)
            {
                float f = i / (float)segs;
                var p = Vector3.Lerp(a, b, f) + Vector3.down * (4f * sag * f * (1f - f));
                for (int j = 0; j < 3; j++)
                {
                    float ang = j * 2.0944f; var o = n1 * Mathf.Cos(ang) + n2 * Mathf.Sin(ang);
                    v.Add(p + o * r); n.Add(o);
                }
            }
            for (int i = 0; i < segs; i++)
                for (int j = 0; j < 3; j++)
                {
                    int a0 = start + i * 3 + j, a1 = start + i * 3 + (j + 1) % 3, b0 = a0 + 3, b1 = a1 + 3;
                    t.Add(a0); t.Add(b0); t.Add(b1); t.Add(a0); t.Add(b1); t.Add(a1);
                }
        }

        // ------------------------------------------------------------------ traffic
        class Car { public Route path; public int dir, kind; public float u, speed, cruise; public Vector3 pos; public Quaternion rot; }
        readonly List<Car> cars = new List<Car>();
        readonly List<TreeKind> carKinds = new List<TreeKind>();
        public int StatCars;

        public int CarCount => cars.Count;
        // Test helper: centre of the nearest block of forest (3x3 forest chunks) to a point.
        public bool FindForest(Vector3 from, out Vector3 at)
        {
            at = from; float best = float.MaxValue; int cx = Mathf.FloorToInt(from.x / chunkSize), cz = Mathf.FloorToInt(from.z / chunkSize);
            for (int dz = -24; dz <= 24; dz++)
                for (int dx = -24; dx <= 24; dx++)
                {
                    var c = new Vector2Int(cx + dx, cz + dz);
                    bool all = true;
                    for (int j = -1; j <= 1 && all; j++) for (int i = -1; i <= 1 && all; i++) all = BiomeOf(c + new Vector2Int(i, j)) == Biome.Forest && !TouchesAirport(c + new Vector2Int(i, j));
                    if (!all) continue;
                    var cc = ChunkCenter(c); float d = (cc - new Vector2(from.x, from.z)).sqrMagnitude;
                    if (HeightAt(cc.x, cc.y) < groundY + 4f || DistToAirport(cc.x, cc.y) < 1800f) continue;   // real woodland, not flat land by the airport
                    if (d < best) { best = d; at = new Vector3(cc.x, HeightAt(cc.x, cc.y), cc.y); }
                }
            return best < float.MaxValue;
        }
        public bool NearestCar(Vector3 from, out Vector3 pos, out Quaternion rot)
        {
            pos = Vector3.zero; rot = Quaternion.identity; float best = float.MaxValue;
            foreach (var car in cars) { float d = (car.pos - from).sqrMagnitude; if (d < best) { best = d; pos = car.pos; rot = car.rot; } }
            return best < float.MaxValue;
        }

        void TrySpawnCar(Vector3 p, bool anywhere)
        {
            var center = new Vector2(p.x, p.z);
            var c = ChunkAt(center + Random.insideUnitCircle * carRadius);
            if (!roadBins.TryGetValue(c, out var list) || list.Count == 0) return;
            var (path, i) = list[Random.Range(0, list.Count)];
            float u = path.length[i];
            float d = Vector2.Distance(center, path.points[i]);
            if (d > carRadius || (!anywhere && d < 350) || !chunks.TryGetValue(ChunkAt(path.points[i]), out var ch) || ch.lod < 0) return;
            foreach (var car in cars) if (car.path == path && Mathf.Abs(car.u - u) < 25) return;
            int k = Random.Range(0, carKinds.Count);
            if (carKinds[k].name.Contains("Police") && Random.value > 0.25f) k = (k + 1) % carKinds.Count;
            float v = Random.Range(12f, 21f) * A3Options.WorldScale;
            cars.Add(new Car { path = path, u = u, dir = Random.value < 0.5f ? 1 : -1, speed = v, cruise = v, kind = k });
        }

        void UpdateTraffic(Vector3 p)
        {
            if (carKinds.Count == 0) return;
            bool start = Time.timeSinceLevelLoad < 6f;
            for (int i = 0; i < (start ? 12 : 3) && cars.Count < maxCars; i++) TrySpawnCar(p, start);
            float dt = Time.deltaTime;
            for (int i = cars.Count - 1; i >= 0; i--)
            {
                var car = cars[i];
                if (car.dir > 0 ? car.u > car.path.End - 10 : car.u < 10) car.dir = -car.dir;
                // follow the car in front instead of driving through it
                float gap = float.MaxValue, aheadSpeed = car.cruise;
                foreach (var o in cars)
                {
                    if (o == car || o.path != car.path || o.dir != car.dir) continue;
                    float g = (o.u - car.u) * car.dir;
                    if (g > 0f && g < gap) { gap = g; aheadSpeed = o.speed; }
                }
                float want = gap < 22f ? Mathf.Min(aheadSpeed, car.cruise) * Mathf.Clamp01((gap - 12f) / 10f) : gap < 60f ? Mathf.Min(car.cruise, aheadSpeed + 6f) : car.cruise;
                car.speed = Mathf.MoveTowards(car.speed, want, 25f * dt);
                car.u = Mathf.Clamp(car.u + car.dir * car.speed * dt, 0, car.path.End);
                var point = car.path.Sample(car.u, out var t, out float y, out float grade);
                var pos = XZ(point + Left(t) * (2.7f * car.dir), y + 0.05f);
                float dx = pos.x - p.x, dz = pos.z - p.z, d2 = dx * dx + dz * dz;
                if (d2 > carRadius * carRadius * 1.6f) { cars.RemoveAt(i); continue; }
                car.pos = pos;
                car.rot = Quaternion.LookRotation(XZ(t, grade) * car.dir);
            }
        }

        // Cars go through the same culling as the other models (they have a single LOD).
        void CollectCars(ref AdaptiveCulling.WorldStats st, bool useFrustum, bool sizeCull, float cullPx, float shR)
        {
            StatCars = 0;
            float s = A3Options.WorldScale;
            foreach (var car in cars)
            {
                var kind = carKinds[car.kind];
                float r = kind.bradius * s;
                var centre = car.pos + car.rot * (kind.bcentre + kind.offset) * s;
                float d = Vector3.Distance(centre, cullEye);
                bool vis = !useFrustum || SphereIn(centre, r), sh = d - r < shR;
                if ((!vis && !sh) || (sizeCull && 2f * r * cullK / Mathf.Max(d, 0.01f) < cullPx)) { st.carsCulled++; continue; }
                st.cars++; StatCars++;
                int mode = vis ? (sh ? 1 : 0) : 2;
                var m = Matrix4x4.TRS(car.pos, car.rot, Vector3.one * s) * Matrix4x4.Translate(kind.offset);
                foreach (var part in kind.lods[0]) ListFor(part, mode).m.Add(m * part.local);
            }
        }

        readonly Dictionary<Vector2Int, Biome> biomeCache = new Dictionary<Vector2Int, Biome>();
        Biome BiomeOf(Vector2Int c)
        {
            if (biomeCache.TryGetValue(c, out var cached)) return cached;
            float town = Mathf.PerlinNoise(c.x * 0.11f + seed * 0.013f, c.y * 0.11f + 37.1f);
            float wood = Mathf.PerlinNoise(c.x * 0.17f + 91.3f, c.y * 0.17f + seed * 0.007f);
            Biome b;
            if (town > 0.74f) b = Biome.City;
            else if (town > 0.63f) b = Biome.Town;
            else if (town > 0.55f) b = Biome.Village;
            else if (wood < 0.36f) b = Biome.Forest;
            else b = Biome.Farm;
            // Towns and villages need flat, dry land; farms don't climb mountains.
            Terrain9(c, out float minH, out float maxH, out int wet);
            float rel = maxH - groundY, span = maxH - minH;
            if ((b == Biome.City || b == Biome.Town || b == Biome.Village) && (wet > 1 || span > 28f || rel > 90f))
                b = rel > 60f || span > 40f ? Biome.Forest : Biome.Farm;
            if (b == Biome.Farm && (rel > 140f || span > 70f)) b = Biome.Forest;
            if (b == Biome.Farm || b == Biome.Forest)
            {
                var mid = ChunkCenter(c);
                Climate(mid.x, mid.y, out float desert, out float swamp);
                if (desert > 0.5f) b = Biome.Desert; else if (swamp > 0.5f && rel < 60f) b = Biome.Swamp;
            }
            biomeCache[c] = b;
            return b;
        }

        // Height range and number of wet points over a 3 x 3 grid inside a chunk.
        void Terrain9(Vector2Int c, out float minH, out float maxH, out int wet)
        {
            minH = float.MaxValue; maxH = float.MinValue; wet = 0;
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    float h = HeightAt((c.x + 0.15f + 0.35f * i) * chunkSize, (c.y + 0.15f + 0.35f * j) * chunkSize);
                    minH = Mathf.Min(minH, h); maxH = Mathf.Max(maxH, h);
                    if (h < groundY + 0.5f) wet++;
                }
        }

        bool Excluded(float x, float z, float margin = 25f) =>
            x > exclude.xMin - margin && x < exclude.xMax + margin && z > exclude.yMin - margin && z < exclude.yMax + margin;

        // ------------------------------------------------------------------ terrain height
        float DistToAirport(float x, float z)
        {
            float dx = Mathf.Max(exclude.xMin - x, 0f, x - exclude.xMax), dz = Mathf.Max(exclude.yMin - z, 0f, z - exclude.yMax);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        static float Fbm(float x, float z)
        {
            float a = 0.5f, f = 1f, sum = 0f, norm = 0f;
            for (int i = 0; i < 4; i++) { sum += a * Mathf.PerlinNoise(x * f + 17.3f * i, z * f - 9.1f * i); norm += a; a *= 0.5f; f *= 2.03f; }
            return sum / norm;
        }

        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }

        // River and lake masks (0..1), shared by the height and the water.
        void WaterMasks(float x, float z, out float river, out float valley, out float lake)
        {
            float d = DistToAirport(x, z);
            float near = Smooth(250f, 900f, d);
            float rv = Mathf.Abs(Mathf.PerlinNoise(x * 0.00042f + 5.2f + seed * 0.001f, z * 0.00042f + 9.7f) - 0.5f);
            river = Smooth(0.024f, 0.009f, rv) * near;
            valley = Smooth(0.07f, 0.012f, rv) * near;
            lake = Smooth(0.30f, 0.22f, Mathf.PerlinNoise(x * 0.0005f + 33.3f, z * 0.0005f + 71.1f)) * near;
        }

        // Ground height (world y) at world x, z. Flat by the airport, hills further out, mountains far away.
        public float HeightAt(float x, float z) => SampleHeight(x, z, 1f);

        float SampleHeight(float x, float z, float peakScale)
        {
            float d = DistToAirport(x, z);
            float fade = Smooth(150f, flatRadius, d);
            if (fade <= 0f) return groundY;
            float town = Mathf.PerlinNoise(x / chunkSize * 0.11f + seed * 0.013f, z / chunkSize * 0.11f + 37.1f);
            float flatTown = 1f - Smooth(0.5f, 0.6f, town) * 0.85f;                       // towns sit on gentle ground
            float hills = Mathf.Max((Fbm(x * 0.0009f, z * 0.0009f) - 0.36f) * hillHeight, 1.5f) * flatTown;
            float mMask = Smooth(3500f, 6500f, d) * Smooth(0.48f, 0.72f, Mathf.PerlinNoise(x * 0.00018f + 11f, z * 0.00018f + 7f));
            float ridge = 1f - Mathf.Abs(Fbm(x * 0.0011f + 3f, z * 0.0011f - 5f) * 2f - 1f);
            float h = hills + ridge * ridge * mountainHeight * peakScale * mMask;
            if (mMask > 0.02f)
            {
                // gullies and spurs, stronger towards the ridge lines
                float spur = 1f - Mathf.Abs(Mathf.PerlinNoise(x * 0.0043f + 51f, z * 0.0043f + 23f) * 2f - 1f);
                float gully = 1f - Mathf.Abs(Mathf.PerlinNoise(x * 0.0097f + 7f, z * 0.0097f + 91f) * 2f - 1f);
                h += ((spur - 0.62f) * 62f + (gully - 0.62f) * 24f) * mMask * ridge;
            }
            h = BiomeHeight(h, x, z, d, town, mMask);
            WaterMasks(x, z, out float river, out float valley, out float lake);
            h *= Mathf.Lerp(1f, 0.25f, valley);
            h = Mathf.Lerp(h, -6f, river);
            h = Mathf.Lerp(h, -9f, lake);
            return groundY + h * fade;
        }

        int GroundColour(int baseCol, float h, float slopeY)
        {
            float rel = h - groundY;
            if (rel > 380f) return A3Palette.Snow;
            if (rel > 240f || slopeY < 0.72f) return A3Palette.Rock;
            if (rel < 1.2f && rel > -20f) return A3Palette.Sand;
            return baseCol;
        }

        bool PixelGround => terrainMaterial;      // A3/Terrain picks rock, snow and beaches per pixel

        internal GrassField.Surface GrassSurface(Vector2Int c) =>
            chunks.TryGetValue(c, out var ch) && ch.lod >= 1 ? ch.grass : null;

        // Tufts thin out one by one where green runs into dry grass or soil.
        bool TuftGrows(float x, float z)
        {
            if (!PixelGround) return true;
            float roll = Mathf.Abs(Mathf.Sin(x * 12.9898f + z * 78.233f) * 43758.5453f) % 1f;
            return roll < Smooth(0.15f, 0.95f, MixAt(x, z).Green);
        }

        public bool GrassAt(float x, float z, out float groundY)
        {
            groundY = 0;
            var c = ChunkAt(new Vector2(x, z));
            var surface = GrassSurface(c);
            var p = new Vector3(x - c.x * chunkSize, 0, z - c.y * chunkSize);
            return surface != null && !Excluded(x, z) && surface.Sample(p, out groundY)
                && groundY >= this.groundY + 1.2f && !OnRoad(c, p) && !IsWater(x, z) && TuftGrows(x, z);
        }

        // Ground under a vertex: tint (alpha = share of woodland) and the shares of desert and swamp. See LowPolyBiomes.cs.
        struct GroundMix { public Color32 colour; public float desert, swamp; public float Green => (1f - Smooth(0.03f, 0.45f, desert)) * (1f - 0.4f * swamp); }
        // uv.x >= 10 tells the shader "natural ground, mixed": x - 10 = share of desert, y = share of swamp.
        static Vector2 MixUV(in GroundMix m) => new Vector2(10f + m.desert, m.swamp);

        Mesh MakeMesh(Vector2Int c, int lod, out Mesh collision, out GrassField.Surface grass)
        {
            collision = null;
            bool solid = lod == 2;
            if (solid) lod = 1;
            var rng = new System.Random(unchecked(seed * 73856093 ^ c.x * 19349663 ^ c.y * 83492791));
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            int Ri(int a, int b) => rng.Next(a, b);

            float cs = chunkSize, y0 = groundY;
            float wx = c.x * cs, wz = c.y * cs;                       // world origin of this chunk
            var biome = BiomeOf(c);
            var mb = new MeshBuilder();
            bool touchesAirport = Excluded(wx, wz, 0) || Excluded(wx + cs, wz, 0) || Excluded(wx, wz + cs, 0) || Excluded(wx + cs, wz + cs, 0)
                                  || (exclude.Overlaps(new Rect(wx, wz, cs, cs)));


            // --- Ground: low-poly terrain grid, coloured by fields / slope / height, plus water
            bool nearRoad = roadBins.TryGetValue(c, out var segments);
            // Mark only terrain tiles that could contain a road vertex. The extra
            // four units cover half the longest sampled strip, including across seams.
            const int tiles = 8;
            ulong mask = 0;
            if (nearRoad)
            {
                float scale = tiles / cs;
                var origin = new Vector2(wx, wz);
                const float pad = roadW * 0.9f + 4.1f;
                foreach (var (path, i) in segments)
                {
                    var mid = (path.points[i-1] + path.points[i]) * 0.5f - origin;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((mid.x - pad) * scale));
                    int z0 = Mathf.Max(0, Mathf.FloorToInt((mid.y - pad) * scale));
                    int x1 = Mathf.Min(7, Mathf.FloorToInt((mid.x + pad) * scale));
                    int z1 = Mathf.Min(7, Mathf.FloorToInt((mid.y + pad) * scale));
                    for (int x = x0; x <= x1; x++)
                    for (int z = z0; z <= z1; z++)
                        mask |= 1UL << (x * tiles + z);
                }
            }
            // Hills and mountains keep a finer grid at every distance: their outline is what you see from far away.
            float relief = lod == 1 ? 0f : HeightAt(wx + cs * 0.5f, wz + cs * 0.5f) - groundY;
            int res = mask != 0 ? 32 : lod == 1 || relief > 45f ? 16 : 8;
            float cell = cs / res;
            var hgt = new float[res + 1, res + 1];
            grass = lod == 1 && biome != Biome.Town && biome != Biome.City
                ? new GrassField.Surface(hgt, res, cs) : null;
            lastHgt = hgt; lastHres = res;
            for (int i = 0; i <= res; i++)
                for (int j = 0; j <= res; j++)
                {
                    int tile = Mathf.Min(7, i * tiles / res) * tiles + Mathf.Min(7, j * tiles / res);
                    float x = wx + i * cell, z = wz + j * cell;
                    float h = (mask & (1UL << tile)) != 0 ? RoadGround(x, z) : HeightAt(x, z);
                    hgt[i, j] = h - (touchesAirport ? 0.3f : 0f);
                }
            // Smooth normals from the height field, with one extra ring of samples so neighbouring chunks match.
            var nrm = new Vector3[res + 1, res + 1];
            {
                float H(int i, int j) => i >= 0 && j >= 0 && i <= res && j <= res ? hgt[i, j] : HeightAt(wx + i * cell, wz + j * cell) - (touchesAirport ? 0.3f : 0f);
                for (int i = 0; i <= res; i++)
                    for (int j = 0; j <= res; j++)
                        nrm[i, j] = new Vector3(H(i - 1, j) - H(i + 1, j), 2f * cell, H(i, j - 1) - H(i, j + 1)).normalized;
            }
            var mix = PixelGround ? new GroundMix[res + 1, res + 1] : null;
            if (mix != null)
                for (int i = 0; i <= res; i++)
                    for (int j = 0; j <= res; j++) mix[i, j] = MixAt(wx + i * cell, wz + j * cell);
            lastHmax = float.MinValue; foreach (var hv in hgt) lastHmax = Mathf.Max(lastHmax, hv);
            int fnx = 1, fnz = 1; int[] fieldCols = null; int[] fieldPick = null;
            if (biome == Biome.Farm)
            {
                fnx = Ri(2, 4); fnz = Ri(2, 4);
                fieldCols = new[] { A3Palette.FieldYellow, A3Palette.FieldBrown, A3Palette.FieldGreen, A3Palette.FieldOlive, A3Palette.Grass };
                fieldPick = new int[fnx * fnz];
                for (int k = 0; k < fieldPick.Length; k++) fieldPick[k] = fieldCols[Ri(0, fieldCols.Length)];
            }
            int baseGround = biome == Biome.Forest ? A3Palette.GrassDark : A3Palette.Grass;
            bool anyWater = false;
            var cbTerrain = solid ? new MeshBuilder() : null;
            for (int i = 0; i < res; i++)
                for (int j = 0; j < res; j++)
                {
                    Vector3 p00 = new Vector3(i * cell, hgt[i, j], j * cell), p10 = new Vector3((i + 1) * cell, hgt[i + 1, j], j * cell);
                    Vector3 p01 = new Vector3(i * cell, hgt[i, j + 1], (j + 1) * cell), p11 = new Vector3((i + 1) * cell, hgt[i + 1, j + 1], (j + 1) * cell);
                    int col = baseGround;
                    if (fieldPick != null)
                    {
                        int fi = Mathf.Min(fnx - 1, (int)((i + 0.5f) / res * fnx)), fj = Mathf.Min(fnz - 1, (int)((j + 0.5f) / res * fnz));
                        col = fieldPick[fi * fnz + fj];
                    }
                    if (Mathf.Min(Mathf.Min(p00.y, p10.y), Mathf.Min(p01.y, p11.y)) < groundY - 0.5f) anyWater = true;
                    var n1 = Vector3.Cross(p01 - p00, p11 - p00).normalized;
                    var n2 = Vector3.Cross(p11 - p00, p10 - p00).normalized;
                    int first = GroundColour(col, (p00.y + p01.y + p11.y) / 3f, n1.y);
                    int second = GroundColour(col, (p00.y + p11.y + p10.y) / 3f, n2.y);
                    // Tufts may grow wherever some of the mix is green (GrassAt thins them out towards the other fields).
                    if (PixelGround && grass != null)
                    {
                        float green = Mathf.Max(Mathf.Max(mix[i, j].Green, mix[i + 1, j].Green), Mathf.Max(mix[i, j + 1].Green, mix[i + 1, j + 1].Green));
                        int Tuft(int face) => face == A3Palette.Rock || face == A3Palette.Snow || face == A3Palette.Sand ? face :
                            green > 0.12f ? A3Palette.Grass : A3Palette.FieldBrown;
                        grass.Mark(i, j, Tuft(first), n1.y, Tuft(second), n2.y);
                    }
                    else grass?.Mark(i, j, first == A3Palette.FieldGreen ? A3Palette.Grass : first, n1.y,
                        second == A3Palette.FieldGreen ? A3Palette.Grass : second, n2.y);
                    if (PixelGround)
                        mb.GroundCell(p00, p01, p11, p10, nrm[i, j], nrm[i, j + 1], nrm[i + 1, j + 1], nrm[i + 1, j], mix[i, j], mix[i, j + 1], mix[i + 1, j + 1], mix[i + 1, j]);
                    else
                    {
                        mb.GroundTri(p00, p01, p11, nrm[i, j], nrm[i, j + 1], nrm[i + 1, j + 1], first);
                        mb.GroundTri(p00, p11, p10, nrm[i, j], nrm[i + 1, j + 1], nrm[i + 1, j], second);
                    }
                    if (cbTerrain != null && (i % 2 == 0) && (j % 2 == 0))
                    {
                        int i2 = Mathf.Min(i + 2, res), j2 = Mathf.Min(j + 2, res);
                        var q00 = new Vector3(i * cell, hgt[i, j], j * cell); var q10 = new Vector3(i2 * cell, hgt[i2, j], j * cell);
                        var q01 = new Vector3(i * cell, hgt[i, j2], j2 * cell); var q11 = new Vector3(i2 * cell, hgt[i2, j2], j2 * cell);
                        cbTerrain.Tri(q00, q01, q11, 0, Vector3.up); cbTerrain.Tri(q00, q11, q10, 0, Vector3.up);
                    }
                }
            // Skirts hide the hairline gaps between chunks of different resolution.
            if (lod == 0 && lastHmax - groundY > 20f)
            {
                var drop = Vector3.down * 14f;
                for (int k = 0; k < res; k++)
                {
                    Edge(0, k, 0, k + 1); Edge(res, k + 1, res, k); Edge(k + 1, 0, k, 0); Edge(k, res, k + 1, res);
                }
                void Edge(int ai, int aj, int bi, int bj)
                {
                    var a = new Vector3(ai * cell, hgt[ai, aj], aj * cell); var b = new Vector3(bi * cell, hgt[bi, bj], bj * cell);
                    var outN = Vector3.Cross(b - a, Vector3.up);
                    if (Vector3.Dot(outN, (a + b) * 0.5f - new Vector3(cs * 0.5f, a.y, cs * 0.5f)) < 0f) outN = -outN;
                    mb.GroundQuad(a, b, b + drop, a + drop, nrm[ai, aj], nrm[bi, bj], baseGround, outN);
                    if (mix != null) mb.TagGround(4, mix[ai, aj]);
                }
            }
            MeshBuilder water = null;
            if (anyWater && !touchesAirport)
            {
                water = new MeshBuilder();
                // A grid, so the waves have something to bend: fine near the player, coarse where they are drawn by the shader only.
                // uv.x carries the water depth, so waves die out on the beach.
                int wr = lod >= 1 ? 32 : 8;
                Climate(wx, wz, out _, out float s00); Climate(wx + cs, wz, out _, out float s10); Climate(wx, wz + cs, out _, out float s01); Climate(wx + cs, wz + cs, out _, out float s11);
                float Murk(int i, int j) => Mathf.Lerp(Mathf.Lerp(s00, s10, i / (float)wr), Mathf.Lerp(s01, s11, i / (float)wr), j / (float)wr);
                float ws = cs / wr;
                float Depth(int i, int j)
                {
                    float u = i * res / (float)wr, w = j * res / (float)wr;
                    int a = Mathf.Min((int)u, res - 1), b = Mathf.Min((int)w, res - 1); u -= a; w -= b;
                    return groundY - Mathf.Lerp(Mathf.Lerp(hgt[a, b], hgt[a + 1, b], u), Mathf.Lerp(hgt[a, b + 1], hgt[a + 1, b + 1], u), w);
                }
                for (int i = 0; i < wr; i++)
                    for (int j = 0; j < wr; j++)
                    {
                        float d00 = Depth(i, j), d10 = Depth(i + 1, j), d01 = Depth(i, j + 1), d11 = Depth(i + 1, j + 1);
                        if (Mathf.Max(Mathf.Max(d00, d10), Mathf.Max(d01, d11)) < -3f) continue;       // dry land
                        water.WaterCell(i * ws, j * ws, ws, groundY, d00, d01, d11, d10, Murk(i, j), Murk(i, j + 1), Murk(i + 1, j + 1), Murk(i + 1, j));
                    }
            }

            var houses = new List<House>();
            var trees = new List<Tree>();

            // Each short strip belongs to its midpoint chunk, including both shared end sections.
            if (!touchesAirport)
            {
                const float streetW = 8f;
                if (nearRoad)
                    foreach (var (path, i) in segments)
                        if (ChunkAt((path.points[i-1] + path.points[i]) * 0.5f) == c)
                            RoadSegment(mb, cbTerrain, new Vector2(wx,wz), path, i);

                if (biome == Biome.Town || biome == Biome.City)
                {
                    float block = cs / 4f;
                    for (int i = 0; i < 4; i++)
                    {
                        float m = block * i + block * 0.5f;
                        Road(mb, wx, wz, true, m, streetW, 0.30f, cbTerrain);
                        Road(mb, wx, wz, false, m, streetW, 0.33f, cbTerrain);
                    }
                    // houses / blocks between the streets
                    for (int i = 0; i < 4; i++)
                        for (int j = 0; j < 4; j++)
                        {
                            float bx0 = block * i + block * 0.5f + streetW / 2 + 2f, bz0 = block * j + block * 0.5f + streetW / 2 + 2f;
                            float bsz = block - streetW - 4f;
                            if (bx0 + bsz > cs || bz0 + bsz > cs) continue;      // the last row/column belongs to the next chunk
                            if (biome == Biome.City && rng.NextDouble() < 0.7)
                            {
                                houses.Add(new House
                                {
                                    pos = new Vector3(bx0 + bsz / 2, y0, bz0 + bsz / 2), w = bsz * R(0.55f, 0.85f), d = bsz * R(0.45f, 0.8f),
                                    h = R(20f, 55f), yaw = 0, wall = A3Palette.Apartment, roofCol = A3Palette.RoofGrey, flat = true
                                });
                                if (rng.NextDouble() < 0.5) trees.Add(new Tree { pos = new Vector3(bx0 + 3, y0, bz0 + 3), h = R(9, 13), r = R(3, 4), col = A3Palette.Leaf });
                            }
                            else
                            {
                                // 2 x 2 houses per block
                                for (int a = 0; a < 2; a++)
                                    for (int b = 0; b < 2; b++)
                                    {
                                        if (rng.NextDouble() < 0.12) { trees.Add(new Tree { pos = new Vector3(bx0 + bsz * (a + 0.5f) / 2, y0, bz0 + bsz * (b + 0.5f) / 2), h = R(10, 16), r = R(3.5f, 5f), col = Ri(0, 2) == 0 ? A3Palette.Leaf : A3Palette.Leaf2 }); continue; }
                                        float lx = bx0 + bsz * (a + 0.5f) / 2, lz = bz0 + bsz * (b + 0.5f) / 2;
                                        houses.Add(RandomHouse(new Vector3(lx, y0, lz), Ri(0, 2) * 90f, R, Ri, bsz / 2 - 3f));
                                    }
                            }
                        }
                }
            }

            // --- Villages, farms and forest
            if (biome == Biome.Village)
            {
                int n = Ri(10, 22);
                for (int i = 0; i < n; i++)
                {
                    Vector3 pnt = new Vector3(R(15, cs - 15), y0, R(15, cs - 15));
                    float yaw = R(0, 360);
                    if (i < 5 && !touchesAirport) BesideRoad(wx, wz, ref pnt, ref yaw);
                    houses.Add(RandomHouse(pnt, yaw, R, Ri, 16f));
                }
                for (int i = 0; i < 10; i++) trees.Add(RandomTree(R, Ri, cs, y0));
            }
            else if (biome == Biome.Farm)
            {
                if (rng.NextDouble() < 0.55)
                {
                    Vector3 fp = new Vector3(R(30, cs - 30), y0, R(30, cs - 30));
                    float yaw = R(0, 360);
                    if (!touchesAirport) BesideRoad(wx, wz, ref fp, ref yaw);
                    houses.Add(RandomHouse(fp, yaw, R, Ri, 15f));
                    var barn = new House { pos = fp + Quaternion.Euler(0, yaw, 0) * new Vector3(26, 0, 4), w = R(18, 26), d = R(12, 16), h = R(8, 11), roof = R(5, 7), yaw = yaw, wall = A3Palette.RoofRed, roofCol = A3Palette.RoofGrey };
                    houses.Add(barn);
                    for (int i = 0; i < 4; i++) trees.Add(new Tree { pos = fp + new Vector3(R(-30, 30), 0, R(-30, 30)), h = R(11, 17), r = R(4, 6), col = A3Palette.Leaf2 });
                }
                // a tree line along one field edge
                if (rng.NextDouble() < 0.35)
                {
                    bool alongX = rng.NextDouble() < 0.5; float off = R(20, cs - 20);
                    for (float u = 8; u < cs - 8; u += R(12, 20))
                        trees.Add(new Tree { pos = alongX ? new Vector3(u, y0, off) : new Vector3(off, y0, u), h = R(10, 15), r = R(3.5f, 5f), col = A3Palette.Leaf });
                }
            }
            // Woods thin out over their edge instead of stopping at a chunk border.
            float woodMax = 0f;
            if (biome == Biome.Farm) for (int i = 0; i < 9; i++) woodMax = Mathf.Max(woodMax, WoodShare(wx + (i % 3) * 0.5f * cs, wz + (i / 3) * 0.5f * cs));
            bool highWood = biome == Biome.Forest && HeightAt(wx + cs * 0.5f, wz + cs * 0.5f) - groundY > 80f;
            if (biome == Biome.Forest || woodMax > 0.02f)
            {
                // dense woods with clearings: many trees, kept only where the forest noise says "wood"
                int n = lod == 1 ? Ri(280, 340) : Ri(110, 150);
                for (int i = 0; i < n; i++)
                {
                    var t = RandomTree(R, Ri, cs, y0);
                    float fx = wx + t.pos.x, fz = wz + t.pos.z;
                    if (Mathf.PerlinNoise(fx * 0.0075f + 3.1f, fz * 0.0075f + 7.7f) < 0.33f) continue;
                    if (!highWood && WoodShare(fx, fz) < Mathf.Abs(Mathf.Sin(fx * 12.9898f + fz * 78.233f) * 43758.5453f) % 1f) continue;
                    t.dense = true; trees.Add(t);
                }
            }

            // --- Emit buildings and trees (skip anything inside the airport area, on a road or under a power line)
            clearings.Clear();
            if (powerLines) (power ??= new PowerLines(this)).Around(new Vector2(wx + cs * 0.5f, wz + cs * 0.5f), cs * 0.75f, clearings);
            var cb = solid ? new MeshBuilder() : null;
            for (int k = 0; k < houses.Count; k++)
            {
                var hs = houses[k];
                if (Excluded(wx + hs.pos.x, wz + hs.pos.z)) continue;
                float clearance = 9f + Mathf.Max(hs.w, hs.d) * 0.7f;
                if (hs.flat ? NearestRoad(new Vector2(wx + hs.pos.x, wz + hs.pos.z), out _, out _, out _, clearance)
                            : !touchesAirport && OnRoad(c, hs.pos, clearance)) continue;
                if (clearings.Count > 0)
                {
                    PowerDistance(new Vector2(wx + hs.pos.x, wz + hs.pos.z), out float tower, out float cable);
                    float half = Mathf.Max(hs.w, hs.d) * 0.6f;
                    if (tower < 22f + half || cable < 16f + half) continue;
                }
                if (!PlaceOnGround(wx, wz, ref hs.pos, 2.5f)) continue;
                grass?.Block(hs.pos, clearance - 7f);
                if (biome == Biome.Village || biome == Biome.Town || biome == Biome.City)
                {
                    // Stable across LOD changes, independent of the generation RNG.
                    uint hash = unchecked((uint)(c.x * 73856093 ^ c.y * 19349663 ^ k * 83492791 ^ seed));
                    hash = unchecked((hash ^ (hash >> 16)) * 0x7feb352du);
                    if ((hash ^ (hash >> 15)) % 100u < 35u)
                        lightPoints.Add(hs.pos + Quaternion.Euler(0, hs.yaw, 0) * new Vector3(0, 3f, hs.d * 0.55f + 0.7f));
                }
                if (RealHouses && lod >= 1 && !hs.flat)
                    buildHouses.Add((new Vector3(wx + hs.pos.x, hs.pos.y, wz + hs.pos.z), hs.w, hs.d, hs.yaw));
                else mb.AddHouse(hs, lod);
                cb?.Box(hs.pos, hs.w, hs.d, hs.pos.y - 1f, hs.pos.y + hs.h + (hs.flat ? 0f : hs.roof * 0.7f), Quaternion.Euler(0, hs.yaw, 0), 0, 0, true);
            }
            int validTrees = 0;
            for (int k = 0; k < trees.Count; k++)
            {
                var t = trees[k];
                if (Excluded(wx + t.pos.x, wz + t.pos.z)) continue;
                if (!PlaceOnGround(wx, wz, ref t.pos, 4f)) continue;
                if (clearings.Count > 0)
                {
                    // a cut through the woods, with a slightly uneven edge
                    PowerDistance(new Vector2(wx + t.pos.x, wz + t.pos.z), out _, out float cable);
                    if (cable < 25f + 6f * Mathf.PerlinNoise((wx + t.pos.x) * 0.05f, (wz + t.pos.z) * 0.05f)) continue;
                }
                // ragged tree line below the snow
                if (t.pos.y - groundY > 215f + 60f * Mathf.PerlinNoise((wx + t.pos.x) * 0.02f, (wz + t.pos.z) * 0.02f)) continue;
                if (!touchesAirport && OnRoad(c, t.pos)) continue;
                if (!TreeGrows(wx + t.pos.x, wz + t.pos.z, Mathf.Abs(Mathf.Sin((wx + t.pos.x) * 39.346f + (wz + t.pos.z) * 11.135f) * 24634.63f) % 1f)) continue;
                trees[validTrees++] = t;
            }
            trees.RemoveRange(validTrees, trees.Count - validTrees);
            if (biome == Biome.Forest && treeDensityScale < 1f)
                ThinForest(trees, c, lod);
            foreach (var t in trees)
            {
                grass?.Block(t.pos, t.r * 0.8f);
                if (RealTrees && (solid || (useTreeViews && lod == 1)))
                {
                    float hsh = Mathf.Abs(Mathf.Sin((wx + t.pos.x) * 12.9898f + (wz + t.pos.z) * 78.233f) * 43758.5453f) % 1f;
                    if (solid && !t.dense && hsh > realTreeDensity) continue;          // open land: real trees are fuller, fewer of them
                    buildTrees.Add((new Vector3(wx + t.pos.x, t.pos.y, wz + t.pos.z), t.h, t.col == A3Palette.Leaf2, hsh * 3600f % 360f));
                }
                else mb.AddTree(t, lod);
                cb?.Box(t.pos, t.r * 1.1f, t.r * 1.1f, t.pos.y - 1f, t.pos.y + t.h * 0.9f, Quaternion.identity, 0, 0, true);
            }
            if (cb != null) { cb.Append(cbTerrain); if (cb.Count > 0) collision = cb.ToMesh("Collision"); }

            return mb.ToMesh($"Chunk {c.x},{c.y} L{lod}", water);
        }

        // A road strip across the chunk that follows the ground. Where it crosses water it ramps up onto a
        // bridge (concrete deck, railings, pillars). Heights depend only on world position, so roads and
        // bridges join up across chunks.
        const float deckClear = 6f, rampSlope = 0.12f, rampReach = 56f, pillarStep = 32f;

        bool IsWater(float x, float z) => HeightAt(x, z) < groundY + 0.3f;

        float RoadY(float x, float z, bool alongX, float lift)
        {
            float y = Mathf.Max(HeightAt(x, z), groundY + 0.6f) + lift;
            for (float s = -rampReach; s <= rampReach + 0.01f; s += 8f)
            {
                float sx = alongX ? x + s : x, sz = alongX ? z : z + s;
                if (IsWater(sx, sz)) y = Mathf.Max(y, groundY + deckClear + lift - rampSlope * Mathf.Abs(s));
            }
            return y;
        }

        void Road(MeshBuilder mb, float wx, float wz, bool alongX, float off, float width, float lift, MeshBuilder col)
        {
            var origin = new Vector2(wx, wz);
            var t = alongX ? Vector2.right : Vector2.up;
            var side = alongX ? Vector2.up : Vector2.right;
            var a = origin + side * off;
            float y = RoadY(a.x, a.y, alongX, lift);
            for (int i = 0; i < 16; i++)
            {
                var b = origin + side * off + t * (chunkSize * (i + 1) / 16);
                float end = RoadY(b.x, b.y, alongX, lift);
                RoadSegment(mb, col, origin, a, b, side, side, y, end, width, Vector2.Dot(a,t), false);
                if (alongX && i % 4 == 2)
                    lightPoints.Add(new Vector3(b.x - wx, end + 4f, off + width * 0.5f));
                a = b;
                y = end;
            }
        }

        void RoadSegment(MeshBuilder mb, MeshBuilder col, Vector2 origin, Route path, int i)
        {
            var pts = path.points;
            var t = (pts[i] - pts[i-1]).normalized;
            Vector2 Side(int j)
            {
                if (j == 0 || j == pts.Count - 1) return Left(t);
                var before = (pts[j] - pts[j-1]).normalized;
                var after = (pts[j+1] - pts[j]).normalized;
                var bisector = (before + after).normalized;
                return Left(bisector) / Mathf.Max(0.6f, Vector2.Dot(before, bisector));
            }
            RoadSegment(mb, col, origin, pts[i-1], pts[i], Side(i-1), Side(i),
                path.height[i-1], path.height[i], roadW, path.length[i-1], true);
        }

        void RoadSegment(MeshBuilder mb, MeshBuilder col, Vector2 origin, Vector2 a, Vector2 b,
            Vector2 sideA, Vector2 sideB, float y0, float y1, float width, float start, bool country)
        {
            float hw = width / 2, u0 = 0, u1 = Vector2.Distance(a,b);
            Vector3 L(float u, float y, float v) =>
                XZ(Vector2.Lerp(a + sideA * v, b + sideB * v, u / u1) - origin, y);
            var across = XZ((sideA + sideB).normalized);
            float W(float u) => start + u;
            float Ground(float u)
            {
                var p = Vector2.Lerp(a,b,u/u1);
                return HeightAt(p.x,p.y);
            }
            if (country) col?.Quad(L(0,y0,-hw), L(0,y0,hw), L(u1,y1,hw), L(u1,y1,-hw), 0, Vector3.up);
            mb.Quad(L(u0, y0, -hw), L(u0, y0, hw), L(u1, y1, hw), L(u1, y1, -hw), A3Palette.Asphalt, Vector3.up);

            // dashed centre line on country roads (distance along the route)
            if (country && u1 > 2 && Mathf.Repeat(start, 24) < 12)
            {
                float d0 = u0 + 1f, d1 = u1 - 1f, l = 0.18f;
                float e0 = Mathf.Lerp(y0, y1, (d0 - u0) / (u1 - u0)) + 0.04f, e1 = Mathf.Lerp(y0, y1, (d1 - u0) / (u1 - u0)) + 0.04f;
                mb.Quad(L(d0, e0, -l), L(d0, e0, l), L(d1, e1, l), L(d1, e1, -l), A3Palette.RoadLine, Vector3.up);
            }

            // bridge structure where the road is well above the ground / water
            float um = (u0 + u1) * 0.5f, ym = (y0 + y1) * 0.5f;
            float below = Mathf.Max(Ground(um), groundY);
            if (ym - below < 1.6f) return;
            const float slab = 1.1f, rail = 1.1f;
            foreach (float sgn in new[] { -1f, 1f })
            {
                float v = sgn * hw;
                var outN = across * sgn;
                mb.Quad(L(u0, y0, v), L(u1, y1, v), L(u1, y1 - slab, v), L(u0, y0 - slab, v), A3Palette.Concrete, outN);          // deck edge
                mb.Quad(L(u0, y0 + rail, v), L(u1, y1 + rail, v), L(u1, y1, v), L(u0, y0, v), A3Palette.WallWhite, outN);       // railing, outside
                float vi = v - sgn * 0.25f;
                mb.Quad(L(u0, y0 + rail, vi), L(u1, y1 + rail, vi), L(u1, y1, vi), L(u0, y0, vi), A3Palette.WallWhite, -outN);  // railing, inside
                mb.Quad(L(u0, y0 + rail, v), L(u1, y1 + rail, v), L(u1, y1 + rail, vi), L(u0, y0 + rail, vi), A3Palette.WallWhite, Vector3.up);
            }
            mb.Quad(L(u0, y0 - slab, -hw), L(u0, y0 - slab, hw), L(u1, y1 - slab, hw), L(u1, y1 - slab, -hw), A3Palette.Concrete, Vector3.down);

            // pillars at fixed world spacing
            float first = Mathf.Ceil(W(u0) / pillarStep) * pillarStep;
            for (float wp = first; wp < W(u1); wp += pillarStep)
            {
                float u = wp - start;
                float yd = Mathf.Lerp(y0, y1, (u - u0) / (u1 - u0)) - slab;
                float foot = Mathf.Min(Ground(u), groundY) - 2f;
                if (yd - Mathf.Max(Ground(u), groundY) < 1.5f) continue;
                var c = L(u, 0f, 0f);
                var rot = Quaternion.LookRotation(XZ(b - a));
                mb.Box(c, width * 0.75f, 2.4f, foot, yd, rot, A3Palette.Concrete, A3Palette.Concrete, false);
                col?.Box(c, width * 0.75f, 2.4f, foot, yd, rot, A3Palette.Concrete, A3Palette.Concrete, false);
            }
        }

        // Drops a point onto the terrain; false if it would sit in water or on a steep slope.
        bool PlaceOnGround(float wx, float wz, ref Vector3 p, float maxStep)
        {
            float x = wx + p.x, z = wz + p.z;
            float h = HeightAt(x, z);
            if (h < groundY + 1.2f && DistToAirport(x, z) > 300f) return false;
            float dh = Mathf.Max(Mathf.Abs(HeightAt(x + 5f, z) - h), Mathf.Abs(HeightAt(x, z + 5f) - h));
            if (dh > maxStep) return false;
            p.y = h;
            return true;
        }

        bool OnRoad(Vector2Int c, Vector3 p, float half = 9f)
        {
            float cs = chunkSize;
            if (NearestRoad(new Vector2(c.x * cs + p.x, c.y * cs + p.z), out _, out _, out _, half)) return true;
            if (BiomeOf(c) == Biome.Town || BiomeOf(c) == Biome.City)
            {
                float block = cs / 4f;
                for (int i = 0; i < 4; i++)
                {
                    float m = block * i + block * 0.5f;
                    if (Mathf.Abs(p.x - m) < half * 0.8f || Mathf.Abs(p.z - m) < half * 0.8f) return true;
                }
            }
            return false;
        }


        static readonly int[] WallCols = { A3Palette.WallWhite, A3Palette.WallCream, A3Palette.WallPeach, A3Palette.WallBlue, A3Palette.WallYellow, A3Palette.WallWhite };
        static readonly int[] RoofCols = { A3Palette.RoofRed, A3Palette.RoofRed, A3Palette.RoofGrey, A3Palette.RoofBrown, A3Palette.RoofBlue };

        static House RandomHouse(Vector3 p, float yaw, System.Func<float, float, float> R, System.Func<int, int, int> Ri, float maxHalf)
        {
            float w = Mathf.Min(R(12f, 18f), maxHalf * 2f), d = Mathf.Min(R(10f, 14f), maxHalf * 2f);
            return new House
            {
                pos = p, w = w, d = d, h = R(6.5f, 9.5f) * (Ri(0, 5) == 0 ? 1.6f : 1f), roof = R(3.5f, 5.5f), yaw = yaw,
                wall = WallCols[Ri(0, WallCols.Length)], roofCol = RoofCols[Ri(0, RoofCols.Length)]
            };
        }

        void ThinForest(List<Tree> trees, Vector2Int chunk, int lod)
        {
            int target = Mathf.RoundToInt(trees.Count * (1f - treeDensityScale));
            if (target <= 0) return;

            // Far chunks sample fewer trees. Scale the neighbourhood to their wider spacing.
            float radius = lod == 1 ? 24f : 36f;
            var counts = new int[trees.Count];
            for (int i = 0; i < trees.Count; i++)
            {
                Vector3 a = trees[i].pos;
                for (int j = 0; j < i; j++)
                {
                    Vector3 b = trees[j].pos;
                    float dx = a.x - b.x, dz = a.z - b.z;
                    if (dx * dx + dz * dz > radius * radius) continue;
                    counts[i]++;
                    counts[j]++;
                }
            }

            // Weighted sampling without replacement. Smaller keys are removed first.
            var ranked = new List<(float key, int index)>(trees.Count);
            for (int i = 0; i < trees.Count; i++)
            {
                Vector3 p = trees[i].pos;
                if (counts[i] <= 3 || p.x < 12f || p.z < 12f ||
                    p.x > chunkSize - 12f || p.z > chunkSize - 12f) continue;
                int x = Mathf.RoundToInt(p.x * 100f), z = Mathf.RoundToInt(p.z * 100f);
                uint hash = unchecked((uint)(seed ^ chunk.x * 73856093 ^ chunk.y * 19349663 ^ x * 83492791 ^ z * 486187739));
                hash = unchecked((hash ^ (hash >> 16)) * 0x85ebca6bu);
                hash ^= hash >> 13;
                float roll = ((hash & 0xffffffu) + 1f) / 16777216f;
                ranked.Add((-Mathf.Log(roll) / (counts[i] - 3), i));
            }
            ranked.Sort();
            for (int i = 0; i < Mathf.Min(target, ranked.Count); i++)
                counts[ranked[i].index] = -1;
            int kept = 0;
            for (int i = 0; i < trees.Count; i++)
                if (counts[i] >= 0) trees[kept++] = trees[i];
            trees.RemoveRange(kept, trees.Count - kept);
        }

        static Tree RandomTree(System.Func<float, float, float> R, System.Func<int, int, int> Ri, float cs, float y0) =>
            new Tree { pos = new Vector3(R(4, cs - 4), y0, R(4, cs - 4)), h = R(11, 20), r = R(3.5f, 6f), col = Ri(0, 3) == 0 ? A3Palette.Leaf2 : A3Palette.Leaf };

        // ------------------------------------------------------------------ mesh helper
        // The land beyond the streamed chunks: one ring mesh around the player with the same height function and the
        // same ground shader (smooth normals, per-pixel rock and snow), so mountains look finished before their chunks load.
        sealed class HorizonRing
        {
            const int Sectors = 288, Bands = 56, Rows = Bands + 1;
            const float Snap = 250f;
            readonly LowPolyWorld world;
            readonly Mesh mesh = new Mesh { name = "Horizon", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            readonly Vector3[] pos = new Vector3[Rows * Sectors];
            readonly float[] rel = new float[Rows * Sectors];
            readonly GroundMix[] mix = new GroundMix[Rows * Sectors];
            readonly Color32[] outC = new Color32[Bands * Sectors * 4];
            readonly Vector3[] outV = new Vector3[Bands * Sectors * 4], outN = new Vector3[Bands * Sectors * 4];
            readonly Vector2[] outU = new Vector2[Bands * Sectors * 4], outU2 = new Vector2[Bands * Sectors * 4];
            readonly Vector3[] nrm = new Vector3[Rows * Sectors];
            bool indexed;
            readonly Material surface;
            readonly Transform root;
            Vector3 center;
            float inner, outer, scale, uploadedRadius;
            int row = Rows;

            public HorizonRing(LowPolyWorld owner)
            {
                world = owner;
                var go = new GameObject("Horizon", typeof(MeshFilter), typeof(MeshRenderer));
                root = go.transform;
                root.SetParent(owner.transform, false);
                go.GetComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.GetComponent<MeshRenderer>();
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                surface = new Material(owner.landMat);
                surface.SetFloat("_Horizon", 1f);
                renderer.sharedMaterial = surface;
                mesh.MarkDynamic();
            }

            public void Release()
            {
                Destroy(root.gameObject);
                Destroy(mesh);
                Destroy(surface);
            }

            public void Tick(Vector3 focus)
            {
                surface.SetColor("_WaterFar", Color.Lerp(new Color(0.09f, 0.21f, 0.28f), new Color(0.012f, 0.018f, 0.035f), world.nightBlend));
                // Track continuous visibility changes without resampling every altitude change.
                float radius = world.HorizonRadius;
                if (uploadedRadius > 0f) FitRadius(radius);
                if (row >= Rows)
                {
                    var snapped = new Vector3(Mathf.Round(focus.x / Snap) * Snap, 0f, Mathf.Round(focus.z / Snap) * Snap);
                    // Scan guarantees only 0.6 view behind a turn. Reserve half-diagonals
                    // for both the snapped origin and the chunk-centre distance test.
                    float start = Mathf.Max(100f, Mathf.Floor((0.6f * world.view - 0.71f * (Snap + world.chunkSize)) / Snap) * Snap);
                    if (center == snapped && inner == start && Mathf.Abs(outer - radius) < radius * 0.01f &&
                        scale == world.horizonMountainScale) return;
                    center = snapped;
                    inner = start;
                    outer = radius;
                    scale = world.horizonMountainScale;
                    row = 0;
                }

                // Keep the last complete mesh in place while sampling. The very first one is built at once.
                double deadline = Time.realtimeSinceStartupAsDouble + (uploadedRadius > 0f ? 0.0015 : 0.25);
                while (row < Rows)
                {
                    SampleRow(row++);
                    if (row < Rows && Time.realtimeSinceStartupAsDouble >= deadline) return;
                }
                Upload();
                root.position = center;
                uploadedRadius = outer;
                FitRadius(radius);
            }

            void FitRadius(float radius)
            {
                float ratio = radius / uploadedRadius;
                root.localScale = new Vector3(ratio, 1f, ratio);
            }

            void SampleRow(int index)
            {
                float radius = inner * Mathf.Pow(outer / inner, index / (float)Bands);
                float boost = outer > world.maxView ? Mathf.Lerp(1f, scale, Smooth(world.maxView, outer, radius)) : 1f;
                float sink = 8f * (1f - Smooth(inner, world.maxView, radius));
                for (int i = 0; i < Sectors; i++)
                {
                    float a = i * (2f * Mathf.PI / Sectors);
                    float x = radius * Mathf.Cos(a), z = radius * Mathf.Sin(a);
                    float h = world.SampleHeight(center.x + x, center.z + z, boost);
                    int k = index * Sectors + i;
                    pos[k] = new Vector3(x, Mathf.Max(h, world.groundY) - sink, z);
                    rel[k] = h - world.groundY;
                    mix[k] = world.MixAt(x + center.x, z + center.z);
                }
            }

            void Upload()
            {
                for (int r = 0; r < Rows; r++)
                    for (int i = 0; i < Sectors; i++)
                    {
                        int i0 = (i + Sectors - 1) % Sectors, i1 = (i + 1) % Sectors, r0 = Mathf.Max(0, r - 1), r1 = Mathf.Min(Bands, r + 1);
                        var n = Vector3.Cross(pos[r * Sectors + i1] - pos[r * Sectors + i0], pos[r1 * Sectors + i] - pos[r0 * Sectors + i]);
                        nrm[r * Sectors + i] = (n.y < 0f ? -n : n).normalized;
                    }
                int v = 0;
                for (int r = 0; r < Bands; r++)
                    for (int i = 0; i < Sectors; i++)
                    {
                        int j = (i + 1) % Sectors;
                        int a = r * Sectors + i, b = r * Sectors + j, c = a + Sectors, d = b + Sectors;
                        Put(v++, a); Put(v++, b); Put(v++, d); Put(v++, c);
                    }
                mesh.SetVertices(outV); mesh.SetNormals(outN); mesh.SetUVs(0, outU); mesh.SetUVs(1, outU2); mesh.SetColors(outC);
                if (!indexed)
                {
                    indexed = true;
                    var t = new int[Bands * Sectors * 6];
                    bool up = Vector3.Cross(outV[1] - outV[0], outV[2] - outV[0]).y > 0f;
                    for (int q = 0, k = 0; q < Bands * Sectors; q++)
                    {
                        int o = q * 4;
                        t[k++] = o; t[k++] = o + (up ? 1 : 2); t[k++] = o + (up ? 2 : 1);
                        t[k++] = o; t[k++] = o + (up ? 2 : 3); t[k++] = o + (up ? 3 : 2);
                    }
                    mesh.SetTriangles(t, 0, false);
                }
                mesh.RecalculateBounds();
                void Put(int o, int k) { outV[o] = pos[k]; outN[o] = nrm[k]; outU[o] = MixUV(mix[k]); outC[o] = mix[k].colour; outU2[o] = new Vector2(rel[k], 0f); }
            }
        }

        class MeshBuilder
        {
            readonly List<Vector3> v = new List<Vector3>(4096);
            readonly List<Vector3> n = new List<Vector3>(4096);
            readonly List<Vector2> uv = new List<Vector2>(4096);
            readonly List<int> t = new List<int>(8192);

            // Adds a quad; flips the winding so the face points along 'outward'.
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int col, Vector3 outward)
            {
                var nn = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(nn, outward) < 0f) { var tmp = b; b = d; d = tmp; nn = -nn; }
                nn.Normalize();
                int i = v.Count; var u = A3Palette.UV(col);
                v.Add(a); v.Add(b); v.Add(c); v.Add(d);
                for (int k = 0; k < 4; k++) { n.Add(nn); uv.Add(u); }
                t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }

            // Terrain triangle seen from above, with its own vertex normals (smooth shading).
            public void GroundTri(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, int col)
            {
                if (Vector3.Cross(b - a, c - a).y < 0f) { (b, c) = (c, b); (nb, nc) = (nc, nb); }
                int i = v.Count; var u = A3Palette.UV(col);
                v.Add(a); v.Add(b); v.Add(c); n.Add(na); n.Add(nb); n.Add(nc);
                uv.Add(u); uv.Add(u); uv.Add(u);
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
            }

            readonly List<Color32> tint = new List<Color32>(4096);      // ground vertices only; they come first in the mesh

            // One terrain cell, corners in order around it, every corner with its own mix.
            public void GroundCell(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd,
                                   in GroundMix ma, in GroundMix mb, in GroundMix mc, in GroundMix md)
            {
                int i = v.Count;
                v.Add(a); v.Add(b); v.Add(c); v.Add(d); n.Add(na); n.Add(nb); n.Add(nc); n.Add(nd);
                uv.Add(MixUV(ma)); uv.Add(MixUV(mb)); uv.Add(MixUV(mc)); uv.Add(MixUV(md));
                tint.Add(ma.colour); tint.Add(mb.colour); tint.Add(mc.colour); tint.Add(md.colour);
                t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }

            // Marks the last 'count' vertices as mixed ground.
            public void TagGround(int count, in GroundMix m)
            {
                for (int k = v.Count - count; k < v.Count; k++) uv[k] = MixUV(m);
                while (tint.Count < v.Count) tint.Add(m.colour);
            }

            public void WaterCell(float x, float z, float s, float y, float d00, float d01, float d11, float d10, float m00, float m01, float m11, float m10)
            {
                int i = v.Count;
                v.Add(new Vector3(x, y, z)); v.Add(new Vector3(x, y, z + s)); v.Add(new Vector3(x + s, y, z + s)); v.Add(new Vector3(x + s, y, z));
                for (int k = 0; k < 4; k++) n.Add(Vector3.up);
                uv.Add(new Vector2(d00, m00)); uv.Add(new Vector2(d01, m01)); uv.Add(new Vector2(d11, m11)); uv.Add(new Vector2(d10, m10));
                t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }

            public void GroundQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 nab, Vector3 nbc, int col, Vector3 outward)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), outward) < 0f) { (a, b) = (b, a); (c, d) = (d, c); (nab, nbc) = (nbc, nab); }
                int i = v.Count; var u = A3Palette.UV(col);
                v.Add(a); v.Add(b); v.Add(c); v.Add(d); n.Add(nab); n.Add(nbc); n.Add(nbc); n.Add(nab);
                for (int k = 0; k < 4; k++) uv.Add(u);
                t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }

            public void Tri(Vector3 a, Vector3 b, Vector3 c, int col, Vector3 outward)
            {
                var nn = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(nn, outward) < 0f) { var tmp = b; b = c; c = tmp; nn = -nn; }
                nn.Normalize();
                int i = v.Count; var u = A3Palette.UV(col);
                v.Add(a); v.Add(b); v.Add(c);
                for (int k = 0; k < 3; k++) { n.Add(nn); uv.Add(u); }
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
            }

            public void Ground(float x0, float x1, float z0, float z1, float y, int col) =>
                Quad(new Vector3(x0, y, z0), new Vector3(x0, y, z1), new Vector3(x1, y, z1), new Vector3(x1, y, z0), col, Vector3.up);

            public void Box(Vector3 basePos, float w, float d, float y0, float y1, Quaternion q, int wall, int top, bool withTop)
            {
                float hx = w / 2, hz = d / 2;
                var b0 = new Vector3(basePos.x, 0f, basePos.z);   // y values are absolute
                Vector3 P(float sx, float y, float sz) => b0 + q * new Vector3(sx * hx, 0, sz * hz) + Vector3.up * y;
                Quad(P(-1, y0, 1), P(-1, y1, 1), P(1, y1, 1), P(1, y0, 1), wall, q * Vector3.forward);
                Quad(P(-1, y0, -1), P(-1, y1, -1), P(1, y1, -1), P(1, y0, -1), wall, q * Vector3.back);
                Quad(P(1, y0, -1), P(1, y1, -1), P(1, y1, 1), P(1, y0, 1), wall, q * Vector3.right);
                Quad(P(-1, y0, -1), P(-1, y1, -1), P(-1, y1, 1), P(-1, y0, 1), wall, q * Vector3.left);
                if (withTop) Quad(P(-1, y1, -1), P(-1, y1, 1), P(1, y1, 1), P(1, y1, -1), top, Vector3.up);
            }

            public void AddHouse(House h, int lod)
            {
                var q = Quaternion.Euler(0, h.yaw, 0);
                float baseY = h.pos.y - 0.5f;   // sink a little so slopes never show a gap
                float top = h.pos.y + h.h;
                if (h.flat || lod == 0)
                {
                    Box(h.pos, h.w, h.d, baseY, top, q, h.wall, h.roofCol, true);
                    if (h.flat && lod == 1) Windows(h, q, top);
                    return;
                }
                Box(h.pos, h.w, h.d, baseY, top, q, h.wall, h.roofCol, false);
                // gable roof, ridge along local X, small overhang
                float o = 0.8f, hx = h.w / 2 + o, hz = h.d / 2 + o;
                var b0 = new Vector3(h.pos.x, 0f, h.pos.z);
                Vector3 E(float sx, float sz) => b0 + q * new Vector3(sx * hx, 0, sz * hz) + Vector3.up * (top - 0.3f);
                Vector3 Rg(float sx) => b0 + q * new Vector3(sx * hx, 0, 0) + Vector3.up * (top + h.roof);
                Quad(E(-1, 1), Rg(-1), Rg(1), E(1, 1), h.roofCol, q * new Vector3(0, 1, 1));
                Quad(E(-1, -1), Rg(-1), Rg(1), E(1, -1), h.roofCol, q * new Vector3(0, 1, -1));
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    float gx = sx * h.w / 2;
                    Vector3 a = b0 + q * new Vector3(gx, 0, -h.d / 2) + Vector3.up * top;
                    Vector3 b = b0 + q * new Vector3(gx, 0, h.d / 2) + Vector3.up * top;
                    Vector3 cpk = b0 + q * new Vector3(gx, 0, 0) + Vector3.up * (top + h.roof * (h.d / 2) / hz);
                    Tri(a, cpk, b, h.wall, q * new Vector3(sx, 0, 0));
                }
                // a door and two windows on the front
                Vector3 f = q * Vector3.forward * (h.d / 2 + 0.06f);
                Vector3 r = q * Vector3.right;
                Panel(h.pos + f, r, 0f, 1.6f, 0f, 3.2f, A3Palette.RoofBrown, q * Vector3.forward);
                Panel(h.pos + f, r, -h.w * 0.3f, 1.5f, 3.2f, 5.4f, A3Palette.WindowLit, q * Vector3.forward);
                Panel(h.pos + f, r, h.w * 0.3f, 1.5f, 3.2f, 5.4f, A3Palette.Window, q * Vector3.forward);
            }

            void Windows(House h, Quaternion q, float top)
            {
                float floor = 4f;
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 f = q * Vector3.forward * (side * (h.d / 2 + 0.06f));
                    Vector3 r = q * Vector3.right;
                    int cols = Mathf.Max(2, Mathf.FloorToInt(h.w / 7f));
                    for (float y = 3f; y < h.h - 2f; y += floor)
                        for (int c = 0; c < cols; c++)
                        {
                            float x = -h.w / 2 + (c + 0.5f) * h.w / cols;
                            int col = ((int)(y * 7 + c * 13 + h.pos.x) % 3 == 0) ? A3Palette.WindowLit : A3Palette.Window;
                            Panel(h.pos + f, r, x, 1.3f, y, y + 2f, col, q * Vector3.forward * side);
                        }
                }
            }

            // Flat rectangle on a wall: centre offset 'x' along 'right', half width 'hw', from y0 to y1 above the base.
            void Panel(Vector3 wallCenter, Vector3 right, float x, float hw, float y0, float y1, int col, Vector3 outward)
            {
                Vector3 c = wallCenter + right * x;
                Quad(c - right * hw + Vector3.up * y0, c - right * hw + Vector3.up * y1, c + right * hw + Vector3.up * y1, c + right * hw + Vector3.up * y0, col, outward);
            }

            public void AddTree(Tree tr, int lod)
            {
                int sides = lod == 1 ? 6 : 4;
                float trunkH = tr.h * 0.3f;
                if (lod == 1) Box(tr.pos, 0.9f, 0.9f, tr.pos.y - 0.3f, tr.pos.y + trunkH + 0.5f, Quaternion.identity, A3Palette.Trunk, A3Palette.Trunk, false);
                // The merged distant forest keeps the same palette and triangle count.
                float lean = (Mathf.Repeat(tr.pos.x * 0.37f + tr.pos.z * 0.53f, 1f) - 0.5f) * tr.r;
                Vector3 apex = tr.pos + new Vector3(lean * 0.48f, tr.h, lean * 0.24f);
                float by = tr.pos.y + trunkH;
                for (int i = 0; i < sides; i++)
                {
                    float a0 = i * Mathf.PI * 2f / sides, a1 = (i + 1) * Mathf.PI * 2f / sides;
                    Vector3 p0 = tr.pos + new Vector3(Mathf.Cos(a0) * tr.r, 0, Mathf.Sin(a0) * tr.r); p0.y = by;
                    Vector3 p1 = tr.pos + new Vector3(Mathf.Cos(a1) * tr.r, 0, Mathf.Sin(a1) * tr.r); p1.y = by;
                    Vector3 mid = (p0 + p1) * 0.5f - tr.pos; mid.y = 0;
                    Tri(p0, apex, p1, tr.col, mid.normalized + Vector3.up * 0.3f);
                    // Lift the normals toward the sunlit crown, retaining dark lower branches.
                    n[n.Count - 2] = Vector3.up;
                    if (lod == 1) Tri(p0, p1, new Vector3(tr.pos.x, by, tr.pos.z), tr.col, Vector3.down);
                }
            }

            public int Count => v.Count;

            public void Append(MeshBuilder o)
            {
                if (o == null) return;
                int b = v.Count;
                v.AddRange(o.v); n.AddRange(o.n); uv.AddRange(o.uv);
                foreach (var i in o.t) t.Add(i + b);
            }

            // Optional second builder becomes submesh 1 (water material).
            public Mesh ToMesh(string name, MeshBuilder second = null)
            {
                var m = new Mesh { name = name };
                int total = v.Count + (second != null ? second.v.Count : 0);
                if (total > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                var allV = new List<Vector3>(v); var allN = new List<Vector3>(n); var allUv = new List<Vector2>(uv);
                if (second != null) { allV.AddRange(second.v); allN.AddRange(second.n); allUv.AddRange(second.uv); }
                m.SetVertices(allV); m.SetNormals(allN); m.SetUVs(0, allUv);
                if (tint.Count > 0)
                {
                    var cols = new List<Color32>(allV.Count); cols.AddRange(tint);
                    while (cols.Count < allV.Count) cols.Add(new Color32(255, 255, 255, 255));
                    m.SetColors(cols);
                }
                m.subMeshCount = 2;
                m.SetTriangles(t, 0);
                var t2 = new List<int>();
                if (second != null) foreach (var i in second.t) t2.Add(i + v.Count);
                m.SetTriangles(t2, 1);
                m.RecalculateBounds();
                return m;
            }
        }
    }
}
