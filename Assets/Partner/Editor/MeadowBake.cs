using System.IO;
using UnityEngine;
using UnityEditor;

namespace A3
{
    // Extract two compact groups of blades from the terrain sample atlas.
    // Only the baked strip and its instanced material are needed in the player.
    static class MeadowBake
    {
        const string Source = "Assets/TerrainSampleAssets/Textures/Details/Grass_A_BaseColor.tif";
        const string Output = "Assets/Partner/Resources/A3Meadow";

        [MenuItem("Tools/Assignment 3/Bake meadow grass")]
        static void Bake()
        {
            if (Application.isPlaying) return;
            var source = AssetDatabase.LoadAssetAtPath<Texture2D>(Source);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Assignment3/Resources/A3Shaders/A3Grass.shader");
            if (!source || !shader) throw new System.InvalidOperationException("Missing meadow texture or shader");
            var rt = RenderTexture.GetTemporary(256, 256, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var strip = new Texture2D(512, 256, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            bool srgb = GL.sRGBWrite;
            try
            {
                GL.sRGBWrite = true;
                // Rects are specified in pixels in a 640 x 640 preview, origin at bottom left.
                void Tile(int x, int y, int w, int h, int dest)
                {
                    Graphics.Blit(source, rt, new Vector2(w,h) / 640f, new Vector2(x,y) / 640f);
                    RenderTexture.active = rt;
                    strip.ReadPixels(new Rect(0, 0, 256, 256), dest, 0, false);
                }
                Tile(2, 1, 198, 190, 0);
                Tile(334, 265, 138, 164, 256);
                File.WriteAllBytes(Output + ".png", strip.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                GL.sRGBWrite = srgb;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(strip);
            }
            AssetDatabase.ImportAsset(Output + ".png");
            var importer = (TextureImporter)AssetImporter.GetAtPath(Output + ".png");
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true;
            importer.mipMapsPreserveCoverage = true;
            importer.alphaTestReferenceValue = 0.42f;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.SaveAndReimport();
            var mat = AssetDatabase.LoadAssetAtPath<Material>(Output + ".mat");
            if (!mat)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, Output + ".mat");
            }
            mat.enableInstancing = true;
            mat.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Output + ".png");
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssetIfDirty(mat);
            Debug.Log("[A3] Meadow grass baked");
        }
    }
}
