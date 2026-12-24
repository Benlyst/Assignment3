using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace A3
{
    // The terrain supplies its real triangle heights and exclusion mask via GrassAt.
    // Only the visible blocks close to the camera need instance buffers.
    internal sealed class MeadowRenderer
    {
        const int Divisions = 6, Side = 16, Capacity = Side * Side;
        const int Batch = 1023;
        static int MaxTufts => A3Quest.On ? 5600 : 8192;            // less grass on the headset
        static float Radius => A3Quest.On ? 240f : 300f;
        readonly LowPolyWorld world;
        readonly Material material;
        readonly Mesh mesh;
        readonly float step;
        readonly int width;
        readonly Block[] cache;
        readonly Vector2Int[] offsets;
        readonly Plane[] planes = new Plane[6];
        readonly List<Matrix4x4> visible = new List<Matrix4x4>(MaxTufts);
        static readonly int Wind = Shader.PropertyToID("_A3Wind");
        static readonly int Range = Shader.PropertyToID("_GrassRadius");
        static readonly int Height = Shader.PropertyToID("_TuftHeight");

        sealed class Block
        {
            public Vector2Int key;
            public GrassField.Surface source;
            public Bounds bounds;
            public int count;
            public readonly Matrix4x4[] data = new Matrix4x4[Capacity];
        }

        public int Count => visible.Count;

        public MeadowRenderer(LowPolyWorld world, Material template)
        {
            this.world = world;
            material = new Material(template) { enableInstancing = true };
            mesh = MakeTuft();
            step = world.chunkSize / Divisions;
            int half = Mathf.CeilToInt(Radius / step) + 1;
            width = half * 2 + 1;
            cache = new Block[width * width];
            offsets = new Vector2Int[cache.Length];
            int k = 0;
            for (int z = -half; z <= half; z++)
            for (int x = -half; x <= half; x++) offsets[k++] = new Vector2Int(x,z);
            System.Array.Sort(offsets, (a,b) => a.sqrMagnitude.CompareTo(b.sqrMagnitude));
        }

        static Mesh MakeTuft()
        {
            var v = new Vector3[12];
            var uv = new Vector2[12];
            var t = new int[18];
            for (int i = 0; i < 3; i++)
            {
                int a = i * 4, b = i * 6;
                var q = Quaternion.Euler(0,120*i,0);
                float w = i == 1 ? 0.69f : 0.96f;
                v[a] = q * new Vector3(-w,-0.18f,0.26f);
                v[a+1] = q * new Vector3(w,-0.18f,0.26f);
                v[a+2] = q * new Vector3(w,1-i*0.09f,0.48f);
                v[a+3] = q * new Vector3(-w,1-i*0.09f,0.48f);
                float left = i == 1 ? 0.505f : 0.005f;
                uv[a] = new Vector2(left,0.01f);
                uv[a+1] = new Vector2(left+0.49f,0.01f);
                uv[a+2] = new Vector2(left+0.49f,0.99f);
                uv[a+3] = new Vector2(left,0.99f);
                t[b] = t[b+3] = a;
                t[b+1] = a+1;
                t[b+2] = t[b+4] = a+2;
                t[b+5] = a+3;
            }
            return new Mesh { name = "Meadow tuft", vertices = v, uv = uv, triangles = t,
                bounds = new Bounds(Vector3.up, Vector3.one * 3.5f) };
        }

        static float Random01(ref uint state)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return (state >> 8) / 16777216f;
        }

        void Fill(Block block, Vector2Int key, GrassField.Surface source)
        {
            block.key = key;
            block.source = source;
            block.count = 0;
            uint seed = unchecked((uint)(key.x * 73856093 ^ key.y * 19349663 ^ world.seed));
            for (int i = 0; i < Capacity; i++)
            {
                // Stable shuffled grid. Lower quality uses a prefix of the same positions.
                int cell = i * 103 % Capacity;
                float x = (key.x + (cell % Side + Random01(ref seed)) / Side) * step;
                float z = (key.y + (cell / Side + Random01(ref seed)) / Side) * step;
                if (!world.GrassAt(x,z,out float y)) continue;
                var p = new Vector3(x,y,z);
                if (block.count == 0) block.bounds = new Bounds(p,Vector3.zero);
                else block.bounds.Encapsulate(p);
                block.data[block.count++] = Matrix4x4.TRS(p, Quaternion.Euler(0,360f*Random01(ref seed),0),
                    Vector3.one * (0.8f + 0.46f*Random01(ref seed)));
            }
            block.bounds.Expand(5f);
        }

        public void Draw(Camera cam, Vector3 focus, Vector3 wind)
        {
            visible.Clear();
            var ac = AdaptiveCulling.Instance;
            float quality = ac ? ac.GrassScale : 1f;
            if (!cam || !cam.isActiveAndEnabled || quality <= 0) return;
            float above = focus.y - Mathf.Max(world.groundY, world.HeightAt(focus.x,focus.z));
            float fade = Mathf.InverseLerp(290,220,above);
            if (fade <= 0) return;

            var eye = cam.transform.position;
            var center = Vector2Int.FloorToInt(new Vector2(eye.x,eye.z) / step);
            float radius = Radius * Mathf.Lerp(0.5f,1f,quality);
            A3.LowPolyWorld.ViewPlanes(cam, planes);
            long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 1500;
            int built = 0;
            foreach (var offset in offsets)
            {
                var key = center + offset;
                float x = (key.x+0.5f)*step, z = (key.y+0.5f)*step;
                float d = Mathf.Sqrt((x-eye.x)*(x-eye.x) + (z-eye.z)*(z-eye.z));
                if (d > radius + step * 0.7f) continue;
                var source = world.GrassSurface(Vector2Int.FloorToInt((Vector2)key / Divisions));
                if (source == null) continue;
                int slot = ((key.y%width+width)%width)*width + (key.x%width+width)%width;
                var block = cache[slot];
                if (block == null || block.key != key || block.source != source)
                {
                    if (built >= 4 || Stopwatch.GetTimestamp() >= deadline) continue;
                    if (block == null) cache[slot] = block = new Block();
                    Fill(block,key,source);
                    built++;
                }
                if (block.count == 0 || !GeometryUtility.TestPlanesAABB(planes,block.bounds)) continue;
                float density = quality * Mathf.Lerp(1f,0.24f,Mathf.InverseLerp(radius*0.32f,radius,d));
                int n = Mathf.Min(MaxTufts-visible.Count, Mathf.RoundToInt(block.count*density));
                for (int i = 0; i < n; i++) visible.Add(block.data[i]);
                if (visible.Count == MaxTufts) break;
            }
            if (visible.Count == 0) return;
            material.SetVector(Wind,wind);
            material.SetFloat(Height,1.45f * fade);
            material.SetFloat(Range,radius);
            var rp = new RenderParams(material) { layer = world.gameObject.layer,
                worldBounds = new Bounds(eye,Vector3.one * (radius*2+800)),
                shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            for (int i = 0; i < visible.Count; i += Batch)
                Graphics.RenderMeshInstanced(rp,mesh,0,visible,Mathf.Min(Batch,visible.Count-i),i);
        }

        public void Release()
        {
            Object.Destroy(mesh);
            Object.Destroy(material);
        }
    }
}
