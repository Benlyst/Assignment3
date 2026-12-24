using System.Collections.Generic;
using UnityEngine;

namespace A3
{
    // The climate of the generated world: green meadow, woodland, swamp and sandy desert.
    // Everything here depends only on the world position, so the ground colour, the shape of the land, the trees and the
    // far horizon always agree, and one biome runs into the next over a few hundred metres:
    //   meadow -> dry steppe -> sand,   meadow -> wet dark ground with pools,   meadow -> scattered trees -> closed wood.
    // Around the airport it is always meadow.
    public partial class LowPolyWorld
    {
        const float DesertScale = 0.00021f, SwampScale = 0.00025f;
        static float P(float x, float z) => Mathf.PerlinNoise(x, z);

        float TownNoise(float x, float z) => P(x / chunkSize * 0.11f + seed * 0.013f, z / chunkSize * 0.11f + 37.1f);

        // Shares of desert and swamp (0..1). d = distance to the airport, town = TownNoise there (towns are never in a swamp).
        void Climate(float x, float z, float d, float town, out float desert, out float swamp)
        {
            desert = swamp = 0f;
            float away = Smooth(700f, 1500f, d);
            if (away <= 0f) return;
            float dn = P(x * DesertScale + 71.3f + seed * 0.0021f, z * DesertScale + 19.9f);
            float sn = P(x * SwampScale + 7.7f, z * SwampScale + 143.1f + seed * 0.0017f);
            if (dn < 0.47f && sn < 0.47f) return;
            float ragged = (P(x * 0.0026f + 3.3f, z * 0.0026f + 8.1f) - 0.5f) * 0.10f + (P(x * 0.0105f + 41f, z * 0.0105f + 63f) - 0.5f) * 0.04f;
            desert = Smooth(0.555f, 0.665f, dn + ragged) * away;
            swamp = Smooth(0.565f, 0.645f, sn - ragged) * away * (1f - desert) * (1f - Smooth(0.47f, 0.55f, town));
        }
        void Climate(float x, float z, out float desert, out float swamp) => Climate(x, z, DistToAirport(x, z), TownNoise(x, z), out desert, out swamp);

        // Share of closed woodland; the same noise that makes a chunk a forest, but without its square edges.
        float WoodShare(float x, float z)
        {
            float w = P((x / chunkSize - 0.5f) * 0.17f + 91.3f, (z / chunkSize - 0.5f) * 0.17f + seed * 0.007f);
            if (w > 0.48f) return 0f;
            return 1f - Smooth(0.335f, 0.405f, w + (P(x * 0.0085f + 3.1f, z * 0.0085f + 7.7f) - 0.5f) * 0.11f);
        }

        // Swamps are low, almost flat and full of pools; the desert has long wind-blown dunes.
        float BiomeHeight(float h, float x, float z, float d, float town, float mountain)
        {
            Climate(x, z, d, town, out float desert, out float swamp);
            swamp *= 1f - mountain;
            if (swamp > 0f)
            {
                float pool = P(x * 0.0098f + 17f, z * 0.0098f + 5f) * 0.68f + P(x * 0.027f + 2f, z * 0.027f + 77f) * 0.32f;
                h = Mathf.Lerp(h, Mathf.Lerp(-2.8f, 3.6f, Smooth(0.33f, 0.56f, pool)), swamp);
            }
            if (desert > 0f)
            {
                float u = x * 0.87f + z * 0.49f, v = z * 0.87f - x * 0.49f;
                u += (P(x * 0.0021f + 9f, z * 0.0021f + 31f) - 0.5f) * 260f;                    // the crests wander
                float crest = 1f - Mathf.Abs(P(u * 0.0062f + 5f, v * 0.0017f + 27f) * 2f - 1f);
                float small = 1f - Mathf.Abs(P(u * 0.019f + 15f, v * 0.0058f + 2f) * 2f - 1f);
                h += (crest * crest * 15f + small * small * 2.6f - 4f) * desert * (1f - mountain) * (1f - Smooth(0.46f, 0.54f, town)) * Smooth(1.5f, 9f, h);
            }
            return h;
        }

        static readonly Color SteppeColour = new Color(0.66f, 0.60f, 0.34f), SandColour = new Color(0.86f, 0.71f, 0.47f), SwampColour = new Color(0.37f, 0.44f, 0.23f),
            MeadowLight = new Color(0.50f, 0.65f, 0.30f), MeadowOlive = new Color(0.50f, 0.58f, 0.31f);

        // Ground at a point: colour (alpha = share of woodland) and the shares of desert and swamp.
        GroundMix MixAt(float x, float z)
        {
            Climate(x, z, out float desert, out float swamp);
            float wood = desert < 0.98f ? WoodShare(x, z) * (1f - desert) * (1f - 0.6f * swamp) : 0f;
            // a meadow is not one green: broad lighter and drier swathes
            var c = Color.Lerp(A3Palette.Colors[A3Palette.Grass], MeadowLight, Smooth(0.30f, 0.70f, P(x * 0.0047f + 13f, z * 0.0047f + 57f)));
            c = Color.Lerp(c, MeadowOlive, 0.7f * Smooth(0.50f, 0.78f, P(x * 0.0019f + 71f, z * 0.0019f + 29f)));
            c = Color.Lerp(c, A3Palette.Colors[A3Palette.GrassDark], wood);
            if (desert > 0f) c = Color.Lerp(Color.Lerp(c, SteppeColour, Smooth(0.02f, 0.42f, desert)), SandColour, Smooth(0.38f, 0.85f, desert));
            if (swamp > 0f) c = Color.Lerp(c, SwampColour, swamp * 0.92f);
            c.a = wood;
            return new GroundMix { colour = c, desert = desert, swamp = swamp };
        }

        // ------------------------------------------------------------------ cacti, boulders, dry shrubs, dead trees, reeds
        const int CactusA = 0, CactusB = 1, RockA = 2, RockB = 3, RockC = 4, DeadA = 5, DeadB = 6, Reeds = 7, Shrub = 8;
        static readonly string[] NatureNames = { "CactusA", "CactusB", "RockA", "RockB", "RockC", "DeadTreeA", "DeadTreeB", "Reeds", "Shrub" };
        TreeKind[] natureKinds;
        readonly List<Material> natureMats = new List<Material>();
        readonly List<(int kind, Matrix4x4 m)> buildNature = new List<(int, Matrix4x4)>();

        void InitNature()
        {
            natureKinds = null;
            foreach (var m in natureMats) if (m) Destroy(m);
            natureMats.Clear();
            var model = Resources.Load<GameObject>("A3Nature/Nature");
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            if (!model || !lit) { Debug.LogWarning("[A3] Resources/A3Nature/Nature.fbx missing: desert and swamp stay bare"); return; }
            Material Lit(Color c, float smooth)
            {
                var m = new Material(lit) { enableInstancing = true };
                m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", smooth); m.SetFloat("_Metallic", 0f);
                natureMats.Add(m); return m;
            }
            var mats = new Dictionary<string, Material>
            {
                ["Nat_Cactus"] = Lit(new Color(0.44f, 0.57f, 0.33f), 0.25f), ["Nat_Rock"] = Lit(new Color(0.86f, 0.66f, 0.48f), 0.12f), ["Nat_Bark"] = Lit(new Color(0.54f, 0.48f, 0.41f), 0.15f),
                ["Nat_Moss"] = Lit(new Color(0.44f, 0.49f, 0.32f), 0.05f), ["Nat_Reed"] = Lit(new Color(0.50f, 0.55f, 0.28f), 0.15f), ["Nat_Cattail"] = Lit(new Color(0.36f, 0.22f, 0.13f), 0.1f),
                ["Nat_Shrub"] = Lit(new Color(0.62f, 0.56f, 0.36f), 0.05f), ["Nat_Flower"] = Lit(new Color(0.96f, 0.91f, 0.80f), 0.2f)
            };
            if (landMat && landMat.HasProperty("_RockTex") && landMat.GetTexture("_RockTex"))
            {
                var r = mats["Nat_Rock"]; r.SetTexture("_BaseMap", landMat.GetTexture("_RockTex")); r.SetColor("_BaseColor", new Color(1.35f, 1.02f, 0.74f));
                if (landMat.GetTexture("_RockNrm")) { r.SetTexture("_BumpMap", landMat.GetTexture("_RockNrm")); r.EnableKeyword("_NORMALMAP"); }
            }
            var kinds = new TreeKind[NatureNames.Length];
            var parts = model.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < kinds.Length; i++)
            {
                var k = new TreeKind { name = NatureNames[i] };
                foreach (var r in parts)
                {
                    int lod = r.name == k.name + "_LOD0" ? 0 : r.name == k.name + "_LOD1" ? 1 : -1;
                    if (lod < 0) continue;
                    var mesh = r.GetComponent<MeshFilter>().sharedMesh; var src = r.sharedMaterials;
                    // the axis conversion of the import, without the place the part has in the file
                    var local = model.transform.worldToLocalMatrix * r.transform.localToWorldMatrix; local.SetColumn(3, new Vector4(0, 0, 0, 1));
                    for (int s = 0; s < mesh.subMeshCount; s++)
                        if (mesh.GetIndexCount(s) > 0 && s < src.Length && src[s] && mats.TryGetValue(src[s].name, out var mat))
                            k.lods[lod].Add(new TreePart { mesh = mesh, sub = s, mat = mat, local = local });
                }
                if (k.lods[0].Count == 0 || k.lods[1].Count == 0) { Debug.LogWarning("[A3] no model for " + k.name); return; }
                MeasureKind(k); k.offset = Vector3.zero;                    // they stand on their own origin
                kinds[i] = k;
            }
            natureKinds = kinds;
        }

        void BuildNature(Vector2Int c, int lod)
        {
            buildNature.Clear();
            if (natureKinds == null || lod < 1) return;
            float cs = chunkSize, wx = c.x * cs, wz = c.y * cs, dMax = 0f, sMax = 0f;
            for (int i = 0; i < 5; i++)
            {
                Climate(wx + (i == 4 ? 0.5f : i & 1) * cs, wz + (i == 4 ? 0.5f : i >> 1) * cs, out float de, out float sw);
                dMax = Mathf.Max(dMax, de); sMax = Mathf.Max(sMax, sw);
            }
            if (dMax < 0.05f && sMax < 0.05f) return;
            var rng = new System.Random(unchecked(seed * 9176 ^ c.x * 73856093 ^ c.y * 19349663));
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            bool nearAirport = TouchesAirport(c);
            void Try(int kind, float x, float z, float size, float sink, float clear)
            {
                float yaw = R(0f, 360f), tilt = R(-1f, 1f);
                if (nearAirport && Excluded(x, z)) return;
                var local = new Vector3(x - wx, 0f, z - wz);
                if (local.x < 0f || local.z < 0f || local.x > cs || local.z > cs || (!nearAirport && OnRoad(c, local, clear))) return;
                float y = HeightAt(x, z), rel = y - groundY;
                if (kind == Reeds ? rel < -1.1f || rel > 1.3f : kind == DeadA || kind == DeadB ? rel < -1.7f : rel < 1.4f) return;
                bool rock = kind >= RockA && kind <= RockC;
                var q = Quaternion.Euler(rock ? tilt * 14f : tilt * 4f, yaw, rock ? tilt * 9f : 0f);
                buildNature.Add((kind, Matrix4x4.TRS(new Vector3(x, y - sink * size, z), q, Vector3.one * size)));
            }
            const float S = A3Options.WorldScale;
            if (dMax >= 0.05f)
                for (int i = 0; i < 74; i++)
                {
                    float x = wx + R(0f, cs), z = wz + R(0f, cs), what = R(0f, 1f), size = R(0f, 1f), roll = R(0f, 1f);
                    Climate(x, z, out float de, out _);
                    if (roll > de) continue;
                    bool stand = P(x * 0.008f + 21f, z * 0.008f + 47f) > 0.52f;                 // cacti stand in groups, open sand between them
                    if (what < 0.52f) Try(Shrub, x, z, S * Mathf.Lerp(0.8f, 1.7f, size), 0.02f, 3f);
                    else if (what < 0.80f) { if (stand) Try(size < 0.55f ? CactusA : CactusB, x, z, S * Mathf.Lerp(0.75f, 1.15f, roll / Mathf.Max(de, 0.01f)), 0.02f, 5f); }
                    else if (what < 0.95f) Try(what < 0.88f ? RockA : RockB, x, z, S * Mathf.Lerp(0.35f, 1.5f, size * size), 0.16f, 6f);
                    else Try(RockC, x, z, S * Mathf.Lerp(1.2f, 4.2f, size * size), 0.14f, 16f);
                }
            if (sMax >= 0.05f)
                for (int i = 0; i < 120; i++)
                {
                    float x = wx + R(0f, cs), z = wz + R(0f, cs), what = R(0f, 1f), size = R(0f, 1f), roll = R(0f, 1f);
                    Climate(x, z, out _, out float sw);
                    if (roll > sw) continue;
                    if (what < 0.16f) Try(what < 0.09f ? DeadA : DeadB, x, z, S * Mathf.Lerp(0.8f, 1.35f, size), 0.03f, 6f);
                    else Try(Reeds, x, z, S * Mathf.Lerp(0.7f, 1.25f, size), 0.02f, 3f);
                }
        }

        // Fewer trees where it is sandy or wet; 'roll' is a fixed random number per tree.
        bool TreeGrows(float x, float z, float roll)
        {
            Climate(x, z, out float desert, out float swamp);
            return roll >= Mathf.Max(Smooth(0.05f, 0.55f, desert), swamp * 0.72f);
        }
    }
}
