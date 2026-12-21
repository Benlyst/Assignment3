using System.IO;
using UnityEditor;
using UnityEngine;

namespace A3
{
    // Each tree fits in one 512px atlas. Two vertical sections and one overhead
    // section preserve the crown when looking straight down from the cockpit.
    static class TreeBake
    {
        const int Tile = 256;
        const string Output = "Assets/Partner/Resources/A3Trees/";

        [MenuItem("Tools/Assignment 3/Bake URP tree views")]
        static void Bake()
        {
            if (Application.isPlaying) return;
            Directory.CreateDirectory(Output);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Partner/Editor/TreeBake.shader");
            if (!shader || !shader.isSupported) throw new System.InvalidOperationException("Missing tree bake shader");
            var cardShader = AssetDatabase.LoadAssetAtPath<Shader>(Output + "TreeCard.shader");
            if (!cardShader || !cardShader.isSupported) throw new System.InvalidOperationException("Missing tree card shader");
            var mat = new Material(shader);
            var rt = RenderTexture.GetTemporary(Tile, Tile, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var atlas = new Texture2D(Tile * 2, Tile * 2, TextureFormat.RGBA32, false);
            atlas.SetPixels32(new Color32[atlas.width * atlas.height]);
            var old = RenderTexture.active;
            bool oldSrgb = GL.sRGBWrite;
            try
            {
                for (int n = 1; n <= 3; n++)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Partner/URPTrees/Prefabs/URP_Tree_{n}.prefab");
                    var mesh = prefab.GetComponent<MeshFilter>().sharedMesh;
                    var mats = prefab.GetComponent<MeshRenderer>().sharedMaterials;
                    mat.SetVector("_Centre", mesh.bounds.center);
                    mat.SetVector("_Size", mesh.bounds.size);
                    for (int view = 0; view < 3; view++)
                    {
                        RenderTexture.active = rt;
                        GL.sRGBWrite = true;
                        GL.Clear(true, true, Color.clear);
                        mat.SetFloat("_ViewIndex", view);
                        for (int sub = 0; sub < mesh.subMeshCount; sub++)
                        {
                            mat.SetTexture("_BaseMap", mats[sub].GetTexture("_BaseMap"));
                            mat.SetPass(0);
                            Graphics.DrawMeshNow(mesh, Matrix4x4.identity, sub);
                        }
                        atlas.ReadPixels(new Rect(0, 0, Tile, Tile), (view % 2) * Tile, (view / 2) * Tile, false);
                    }
                    RenderTexture.active = old;
                    GL.sRGBWrite = oldSrgb;
                    string path = Output + prefab.name + ".png";
                    File.WriteAllBytes(path, atlas.EncodeToPNG());
                    AssetDatabase.ImportAsset(path);
                    var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                    imp.alphaIsTransparency = true;
                    imp.mipmapEnabled = true;
                    imp.mipMapsPreserveCoverage = true;
                    imp.alphaTestReferenceValue = 0.4f;
                    imp.wrapMode = TextureWrapMode.Clamp;
                    imp.filterMode = FilterMode.Trilinear;
                    imp.SaveAndReimport();
                    // Serialize instancing on the material so player builds retain the variant.
                    string materialPath = Output + prefab.name + ".mat";
                    var card = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
                    if (!card)
                    {
                        card = new Material(cardShader);
                        AssetDatabase.CreateAsset(card, materialPath);
                    }
                    card.enableInstancing = true;
                    card.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(path));
                    EditorUtility.SetDirty(card);
                    AssetDatabase.SaveAssetIfDirty(card);
                    Debug.Log($"[A3] Baked {path}");
                }
            }
            finally
            {
                RenderTexture.active = old;
                GL.sRGBWrite = oldSrgb;
                RenderTexture.ReleaseTemporary(rt);
                Object.DestroyImmediate(mat);
                Object.DestroyImmediate(atlas);
            }
        }
    }
}
