using UnityEngine;
using UnityEngine.Rendering;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace A3
{
    [DisallowMultipleComponent, RequireComponent(typeof(LowPolyWorld))]
    public sealed class GrassField : MonoBehaviour
    {
        [Range(0, 1)] public float density = 0.75f;
        [Range(0, 360)] public float grassRadius = 330f;
        [Range(0.1f, 2)] public float height = 0.7f;
        [Min(1)] public int blocksPerFrame = 6;

        // Keep the two triangle flags alongside the actual generated height grid.
        internal sealed class Surface
        {
            readonly float[,] y;
            readonly byte[,] flags;
            readonly int res;
            readonly float size;
            const int Side = 128;
            readonly ushort[] blocked = new ushort[Side * Side / 16];

            public Surface(float[,] heights, int resolution, float chunkSize)
            {
                y = heights;
                res = resolution;
                size = chunkSize;
                flags = new byte[res, res];
            }

            static bool Plain(int colour, float up) => up >= 0.90631f &&
                (colour == A3Palette.Grass || colour == A3Palette.GrassDark);

            public void Mark(int i, int j, int a, float upA, int b, float upB)
            {
                flags[i,j] = (byte)((Plain(a, upA) ? 1 : 0) | (Plain(b, upB) ? 2 : 0));
            }

            int Bin(float x) => Mathf.Clamp(Mathf.FloorToInt(x * Side / size), 0, Side - 1);

            public void Block(Vector3 p, float radius)
            {
                int right = Bin(p.x + radius), top = Bin(p.z + radius);
                for (int z = Bin(p.z - radius); z <= top; z++)
                for (int x = Bin(p.x - radius); x <= right; x++)
                    blocked[z * (Side / 16) + x / 16] |= (ushort)(1 << (x % 16));
            }

            public bool Sample(Vector3 p, out float h)
            {
                h = 0;
                float u = p.x * res / size, v = p.z * res / size;
                int i = Mathf.Clamp((int)u, 0, res - 1), j = Mathf.Clamp((int)v, 0, res - 1);
                u -= i;
                v -= j;
                if ((flags[i,j] & (u < v ? 1 : 2)) == 0) return false;
                int x = Bin(p.x);
                if ((blocked[Bin(p.z) * (Side / 16) + x / 16] & (1 << (x % 16))) != 0) return false;
                h = y[i,j] * (1 - Mathf.Max(u,v)) + y[i+1,j+1] * Mathf.Min(u,v)
                    + (u < v ? y[i,j+1] * (v-u) : y[i+1,j] * (u-v));
                return true;
            }
        }

        const int Divisions = 6, Capacity = 256;
        sealed class Block
        {
            public readonly Matrix4x4[] matrices = new Matrix4x4[Capacity];
            public Vector2Int key;
            public Surface source;
            public Bounds bounds;
            public int count;
        }

        readonly Plane[] planes = new Plane[6];
        static readonly int WindId = Shader.PropertyToID("_A3Wind");
        static readonly int HeightId = Shader.PropertyToID("_TuftHeight");
        static readonly int RadiusId = Shader.PropertyToID("_GrassRadius");
        LowPolyWorld world;
        WeatherSystem weather;
        A3FlightGame game;
        Material material;
        Mesh mesh;
        Block[] ring;
        Vector2Int[] offsets;
        int width;
        float step, meanSpeed;

        void Start()
        {
            world = GetComponent<LowPolyWorld>();
            weather = FindAnyObjectByType<WeatherSystem>();
            game = FindAnyObjectByType<A3FlightGame>();
            var shader = Resources.Load<Shader>("A3Shaders/A3Grass");
            if (!shader || !shader.isSupported || !SystemInfo.supportsInstancing)
            {
                enabled = false;
                return;
            }
            material = new Material(shader) { enableInstancing = true };
            mesh = MakeClump();
            step = world.chunkSize / Divisions;
            int half = Mathf.CeilToInt(360f / step) + 1;
            width = half * 2 + 1;
            ring = new Block[width * width];
            for (int i = 0; i < ring.Length; i++) ring[i] = new Block();
            offsets = new Vector2Int[ring.Length];
            int k = 0;
            for (int z = -half; z <= half; z++)
            for (int x = -half; x <= half; x++)
                offsets[k++] = new Vector2Int(x,z);
            System.Array.Sort(offsets, (a,b) => a.sqrMagnitude.CompareTo(b.sqrMagnitude));
        }

        static Mesh MakeClump()
        {
            var vertices = new Vector3[12];
            var indices = new int[18];
            for (int i = 0; i < 3; i++)
            {
                var q = Quaternion.Euler(0, 120 * i, 0);
                int v = 4 * i, t = 6 * i;
                vertices[v] = q * new Vector3(-0.13f, 0, 0.04f);
                vertices[v+1] = q * new Vector3(0.13f, 0, 0.04f);
                vertices[v+2] = q * new Vector3(0.045f, 1 - i * 0.1f, 0.24f);
                vertices[v+3] = q * new Vector3(0.012f, 1 - i * 0.1f, 0.24f);
                indices[t] = indices[t+3] = v;
                indices[t+1] = v+1;
                indices[t+2] = indices[t+4] = v+2;
                indices[t+5] = v+3;
            }
            return new Mesh { name = "Grass tuft", vertices = vertices, triangles = indices,
                bounds = new Bounds(Vector3.up, new Vector3(2, 2.2f, 2)) };
        }

        static float Next(ref uint state)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return (state >> 8) * (1f / 16777216f);
        }

        void Build(Block b, Vector2Int key, Surface source)
        {
            b.key = key;
            b.source = source;
            b.count = 0;
            uint seed = unchecked((uint)(key.x * 73856093 ^ key.y * 19349663));
            for (int i = 0; i < Capacity; i++)
            {
                // Odd stride permutes the jittered grid so every density prefix spreads out.
                int cell = (i * 103) & 255;
                float x = (key.x + ((cell & 15) + Next(ref seed)) / 16) * step;
                float z = (key.y + ((cell >> 4) + Next(ref seed)) / 16) * step;
                if (!world.GrassAt(x, z, out float y)) continue;
                var p = new Vector3(x, y - 0.045f, z);
                if (b.count == 0) b.bounds = new Bounds(p, Vector3.zero);
                else b.bounds.Encapsulate(p);
                b.matrices[b.count++] = Matrix4x4.TRS(p, Quaternion.Euler(0, Next(ref seed)*360, 0),
                    Vector3.one * (0.8f + Next(ref seed)*0.45f));
            }
            b.bounds.Expand(new Vector3(3, 6, 3));
        }

        void LateUpdate()
        {
            var wind = weather ? weather.Wind : Vector3.zero;
            float speed = wind.magnitude;
            // WeatherSystem folds gusts into Wind. Estimate the transient above its moving mean.
            meanSpeed += (speed - meanSpeed) * Mathf.Clamp01(Time.deltaTime * 0.5f);
            Shader.SetGlobalVector(WindId, new Vector4(wind.x, 0, wind.z, speed - meanSpeed));
            var cam = world.cam;
            var ac = AdaptiveCulling.Instance;
            float scale = ac ? ac.GrassScale : 1f;
            if (!world.isActiveAndEnabled || !cam || !cam.isActiveAndEnabled || !world.focus ||
                scale <= 0 || density <= 0 || grassRadius <= 0 ||
                (game && game.CurrentState == A3FlightGame.State.Cutscene)) return;
            var f = world.focus.position;
            float altitude = f.y - Mathf.Max(world.groundY, world.HeightAt(f.x, f.z));
            float fade = Mathf.InverseLerp(290, 240, altitude);
            if (fade <= 0) return;

            var pos = cam.transform.position;
            var center = Vector2Int.FloorToInt(new Vector2(pos.x, pos.z) / step);
            float radius = grassRadius * (0.5f + 0.5f * scale);
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            material.SetFloat(HeightId, height * fade);
            material.SetFloat(RadiusId, radius);
            var rp = new RenderParams(material) { camera = cam, layer = 0,
                shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                lightProbeUsage = LightProbeUsage.Off };
            int built = 0;
            long ticks = 0;
            foreach (var offset in offsets)
            {
                var key = center + offset;
                float dx = (key.x + 0.5f) * step - pos.x, dz = (key.y + 0.5f) * step - pos.z;
                float distance = Mathf.Sqrt(dx * dx + dz * dz);
                if (distance >= radius) continue;
                var chunk = Vector2Int.FloorToInt((Vector2)key / Divisions);
                var source = world.GrassSurface(chunk);
                if (source == null) continue;
                int slot = ((key.y % width + width) % width) * width + (key.x % width + width) % width;
                var b = ring[slot];
                if (b.key != key || b.source != source)
                {
                    if (built >= blocksPerFrame || ticks >= Stopwatch.Frequency / 1000) continue;
                    long start = Stopwatch.GetTimestamp();
                    Build(b, key, source);
                    ticks += Stopwatch.GetTimestamp() - start;
                    built++;
                }
                if (b.count == 0 || !GeometryUtility.TestPlanesAABB(planes, b.bounds)) continue;
                float edge = Mathf.Clamp01((radius - distance) / step);
                int count = Mathf.RoundToInt(b.count * Mathf.Clamp01(density) * scale * edge);
                if (count == 0) continue;
                rp.worldBounds = b.bounds;
                Graphics.RenderMeshInstanced(rp, mesh, 0, b.matrices, count);
            }
        }

        void OnDestroy()
        {
            if (mesh) Destroy(mesh);
            if (material) Destroy(material);
        }
    }
}
