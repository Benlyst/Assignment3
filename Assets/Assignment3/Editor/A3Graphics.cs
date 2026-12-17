using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace A3.EditorTools
{
    // Graphics quality for the flight test (URP has no real-time ray tracing; this adds the closest URP features:
    // screen-space ambient occlusion for contact shadows in corners and under objects, and high-quality soft sun shadows).
    public static class A3Graphics
    {
        [MenuItem("Tools/Assignment 3/Graphics: Ambient Occlusion + High Quality Shadows")]
        public static void Apply()
        {
            var asset = QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
            if (!asset) asset = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            if (!asset) { Debug.LogWarning("[A3] No URP asset is active."); return; }

            var aso = new SerializedObject(asset);
            int idx = aso.FindProperty("m_DefaultRendererIndex").intValue;
            var data = aso.FindProperty("m_RendererDataList").GetArrayElementAtIndex(idx).objectReferenceValue as ScriptableRendererData;
            if (!data) { Debug.LogWarning("[A3] No renderer data on " + asset.name); return; }

            // --- SSAO renderer feature
            var ssaoType = typeof(UniversalRenderPipelineAsset).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion");
            if (ssaoType == null) { Debug.LogWarning("[A3] This URP version has no ScreenSpaceAmbientOcclusion feature."); return; }
            var feature = data.rendererFeatures.FirstOrDefault(f => f && f.GetType() == ssaoType);
            if (!feature)
            {
                feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(ssaoType);
                feature.name = "ScreenSpaceAmbientOcclusion";
                AssetDatabase.AddObjectToAsset(feature, data);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out string _, out long localId);
                var dso = new SerializedObject(data);
                var feats = dso.FindProperty("m_RendererFeatures");
                var map = dso.FindProperty("m_RendererFeatureMap");
                feats.arraySize++; feats.GetArrayElementAtIndex(feats.arraySize - 1).objectReferenceValue = feature;
                map.arraySize++; map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
                dso.ApplyModifiedProperties();
            }
            feature.SetActive(true);

            var fso = new SerializedObject(feature);
            var log = new StringBuilder("[A3] SSAO settings: ");
            Set(fso, "m_Settings.Intensity", 1.7f, log);
            Set(fso, "m_Settings.DirectLightingStrength", 0.35f, log);
            Set(fso, "m_Settings.Radius", 0.7f, log);
            Set(fso, "m_Settings.Falloff", 150f, log);
            SetBool(fso, "m_Settings.Downsample", false, log);
            SetBool(fso, "m_Settings.AfterOpaque", false, log);
            SetEnumIndex(fso, "m_Settings.Samples", 0, log);          // High
            SetEnumIndex(fso, "m_Settings.BlurQuality", 0, log);      // High
            fso.ApplyModifiedProperties();
            EditorUtility.SetDirty(feature); EditorUtility.SetDirty(data);

            // --- sun shadows: high-quality soft shadows, 4 cascades, 650 m, 4K map
            asset.shadowDistance = 650f;
            asset.shadowCascadeCount = 4;
            aso.Update();
            var sq = aso.FindProperty("m_SoftShadowQuality"); if (sq != null) sq.intValue = 3;   // High
            var ss = aso.FindProperty("m_SoftShadowsSupported"); if (ss != null) ss.boolValue = true;
            var res = aso.FindProperty("m_MainLightShadowmapResolution"); if (res != null) res.intValue = 4096;
            var hdr = aso.FindProperty("m_SupportsHDR"); if (hdr != null) hdr.boolValue = true;
            aso.ApplyModifiedProperties();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            Debug.Log(log + $"\n[A3] Renderer '{data.name}' on '{asset.name}': SSAO on, soft shadows High, {asset.shadowCascadeCount} cascades, {asset.shadowDistance} m.");
        }

        static void Set(SerializedObject so, string path, float v, StringBuilder log)
        {
            var p = so.FindProperty(path);
            if (p == null) { log.Append(path + "=missing  "); return; }
            if (p.propertyType == SerializedPropertyType.Float) p.floatValue = v; else if (p.propertyType == SerializedPropertyType.Integer) p.intValue = (int)v;
            log.Append(path.Replace("m_Settings.", "") + "=" + v + "  ");
        }
        static void SetBool(SerializedObject so, string path, bool v, StringBuilder log)
        {
            var p = so.FindProperty(path);
            if (p == null) { log.Append(path + "=missing  "); return; }
            p.boolValue = v; log.Append(path.Replace("m_Settings.", "") + "=" + v + "  ");
        }
        static void SetEnumIndex(SerializedObject so, string path, int v, StringBuilder log)
        {
            var p = so.FindProperty(path);
            if (p == null) { log.Append(path + "=missing  "); return; }
            if (p.propertyType == SerializedPropertyType.Enum) p.enumValueIndex = v; else p.intValue = v;
            log.Append(path.Replace("m_Settings.", "") + "=" + v + "  ");
        }

        [MenuItem("Tools/Assignment 3/Graphics: Write Lighting Diagnostics")]
        static void Diagnostics()
        {
            var sb = new StringBuilder();
            var urp = QualitySettings.renderPipeline as UniversalRenderPipelineAsset ?? GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            sb.AppendLine($"quality level {QualitySettings.GetQualityLevel()} '{QualitySettings.names[QualitySettings.GetQualityLevel()]}', urp {(urp ? urp.name : "none")}, current {(GraphicsSettings.currentRenderPipeline ? GraphicsSettings.currentRenderPipeline.name : "none")}");
            if (urp) sb.AppendLine($"shadowDistance {urp.shadowDistance} cascades {urp.shadowCascadeCount} mainShadows {urp.supportsMainLightShadows} res {urp.mainLightShadowmapResolution} softShadows {urp.supportsSoftShadows}");
            sb.AppendLine($"RenderSettings.sun {(RenderSettings.sun ? RenderSettings.sun.name : "none")} ambientMode {RenderSettings.ambientMode} ambientIntensity {RenderSettings.ambientIntensity}");
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (l.type == LightType.Directional)
                {
                    sb.AppendLine($"dir light '{l.name}' enabled {l.isActiveAndEnabled} intensity {l.intensity} shadows {l.shadows} strength {l.shadowStrength} rot {l.transform.eulerAngles} cullingMask {l.cullingMask} renderMode {l.renderMode}");
                    var bo = l.bakingOutput;
                    sb.AppendLine($"   bakeType {l.lightmapBakeType} bakingOutput isBaked {bo.isBaked} type {bo.lightmapBakeType} mixed {bo.mixedLightingMode} occlusionMask {bo.occlusionMaskChannel} shadowmaskMode {QualitySettings.shadowmaskMode} nearPlane {l.shadowNearPlane} bias {l.shadowBias}/{l.shadowNormalBias} layerShadowCull {l.layerShadowCullDistances?.Length}");
                    var ad = l.GetComponent<UniversalAdditionalLightData>();
                    if (ad) sb.AppendLine($"   URP light data: usePipelineSettings {ad.usePipelineSettings} renderingLayers {ad.renderingLayers} shadowRenderingLayers {ad.shadowRenderingLayers} customShadowLayers {ad.customShadowLayers} softShadowQuality {ad.softShadowQuality}");
                    else sb.AppendLine("   no UniversalAdditionalLightData");
                }
            foreach (var c in Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                var d = c.GetUniversalAdditionalCameraData();
                sb.AppendLine($"camera '{c.name}' enabled {c.isActiveAndEnabled} far {c.farClipPlane} renderShadows {(d ? d.renderShadows : false)} post {(d ? d.renderPostProcessing : false)} renderer {(d ? d.scriptableRenderer?.ToString() : "")}");
            }
            var plane = GameObject.Find("Cessna_172_A3 (Flyable)");
            if (plane)
            {
                int on = 0, off = 0;
                uint layers = 0; bool isStatic = plane.isStatic; int lm = -1;
                foreach (var r in plane.GetComponentsInChildren<Renderer>()) { if (r.shadowCastingMode == ShadowCastingMode.Off) off++; else on++; layers |= r.renderingLayerMask; lm = r.lightmapIndex; }
                sb.AppendLine($"plane renderers casting {on} not casting {off} renderingLayers {layers} static {isStatic} lightmapIndex {lm} pos {plane.transform.position} layer {plane.layer}");
            }
            var shaders = new System.Collections.Generic.Dictionary<string, int>();
            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!r.name.ToLower().Contains("runway") && !r.name.ToLower().Contains("road") && !r.name.ToLower().Contains("ground") && !r.name.ToLower().Contains("grass")) continue;
                foreach (var m in r.sharedMaterials)
                {
                    if (!m) continue;
                    string key = $"{m.shader.name} | receive {r.receiveShadows} | kw RECEIVE_SHADOWS_OFF {m.IsKeywordEnabled("_RECEIVE_SHADOWS_OFF")} | mat {m.name}";
                    shaders[key] = shaders.TryGetValue(key, out var n) ? n + 1 : 1;
                }
            }
            foreach (var kv in shaders.OrderByDescending(k => k.Value).Take(25)) sb.AppendLine($"ground {kv.Value}x  {kv.Key}");
            var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../../_Removed from Unity project/a3_lighting_diag.txt"));
            System.IO.File.WriteAllText(path, sb.ToString());
            Debug.Log("[A3] Lighting diagnostics written to " + path);
        }

        [MenuItem("Tools/Assignment 3/World: Use Realistic Trees")]
        static void UseRealisticTrees()
        {
            if (Application.isPlaying) { Debug.LogWarning("[A3] Stop Play mode first."); return; }
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Realistic Tree/Prefabs/URP" });
            var prefabs = guids.Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g)))
                               .Where(g => g && !g.name.Contains("Group") && !g.name.Contains("Great"))
                               .OrderBy(g => g.name).ToArray();
            var world = Object.FindFirstObjectByType<LowPolyWorld>(FindObjectsInactive.Include);
            if (!world) { Debug.LogWarning("[A3] No LowPolyWorld in the open scene."); return; }
            var so = new SerializedObject(world);
            var arr = so.FindProperty("treePrefabs");
            arr.arraySize = prefabs.Length;
            for (int i = 0; i < prefabs.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = prefabs[i];
            so.ApplyModifiedProperties();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world.gameObject.scene);
            Debug.Log($"[A3] LowPolyWorld now uses {prefabs.Length} Realistic Tree prefabs: {string.Join(", ", prefabs.Select(p => p.name))}. Scene saved.");
        }


        [MenuItem("Tools/Assignment 3/World: Use House Prefabs")]
        static void UseHouses()
        {
            if (Application.isPlaying) { Debug.LogWarning("[A3] Stop Play mode first."); return; }
            string[] words = { "house", "home", "cottage", "villa", "cabin", "bungalow", "terrace" };
            var prefabs = AssetDatabase.FindAssets("t:Prefab").Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !p.Contains("/Assignment3/") && words.Any(w => System.IO.Path.GetFileNameWithoutExtension(p).ToLower().Contains(w)))
                .Select(p => AssetDatabase.LoadAssetAtPath<GameObject>(p)).Where(g => g && g.GetComponentInChildren<MeshRenderer>()).ToArray();
            var world = Object.FindFirstObjectByType<LowPolyWorld>(FindObjectsInactive.Include);
            if (!world) { Debug.LogWarning("[A3] No LowPolyWorld in the open scene."); return; }
            if (prefabs.Length == 0) { Debug.LogWarning("[A3] No house prefabs found (looked for prefab names with house/home/cottage/villa/cabin). Import the house, make a prefab, then run this again."); return; }
            // Asset Store packs made for the built-in pipeline use the Standard shader (pink in URP): switch to URP Lit.
            var lit = Shader.Find("Universal Render Pipeline/Lit"); int converted = 0;
            foreach (var pf in prefabs)
                foreach (var r in pf.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials)
                    {
                        if (!m || !lit || m.shader == lit || m.shader.name.StartsWith("Universal Render Pipeline")) continue;
                        var tex = m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                        var col = m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
                        var bump = m.HasProperty("_BumpMap") ? m.GetTexture("_BumpMap") : null;
                        float gloss = m.HasProperty("_Glossiness") ? m.GetFloat("_Glossiness") : 0.2f;
                        m.shader = lit;
                        m.SetTexture("_BaseMap", tex); m.SetColor("_BaseColor", col);
                        if (bump) { m.SetTexture("_BumpMap", bump); m.EnableKeyword("_NORMALMAP"); }
                        m.SetFloat("_Smoothness", Mathf.Min(gloss, 0.35f)); m.SetFloat("_Metallic", 0f);
                        EditorUtility.SetDirty(m); converted++;
                    }
            if (converted > 0) AssetDatabase.SaveAssets();
            var so = new SerializedObject(world);
            var arr = so.FindProperty("housePrefabs");
            arr.arraySize = prefabs.Length;
            for (int i = 0; i < prefabs.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = prefabs[i];
            so.ApplyModifiedProperties();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world.gameObject.scene);
            Debug.Log($"[A3] LowPolyWorld now uses {prefabs.Length} house prefabs ({converted} materials switched to URP Lit): {string.Join(", ", prefabs.Select(p => p.name))}. Scene saved.");
        }

        [MenuItem("Tools/Assignment 3/World: Use Power Poles and Cars")]
        static void UsePolesAndCars()
        {
            if (Application.isPlaying) { Debug.LogWarning("[A3] Stop Play mode first."); return; }
            var world = Object.FindFirstObjectByType<LowPolyWorld>(FindObjectsInactive.Include);
            if (!world) { Debug.LogWarning("[A3] No LowPolyWorld in the open scene."); return; }
            var sb = new StringBuilder("[A3] road dressing\n");
            // pole: the pack ships an HDRP material (pink in URP) -> URP Lit with the same textures
            var pole = AssetDatabase.FindAssets("Eletric_pole t:Prefab").Select(AssetDatabase.GUIDToAssetPath).Select(p => AssetDatabase.LoadAssetAtPath<GameObject>(p)).FirstOrDefault(g => g);
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            if (pole)
            {
                string tdir = "Assets/Polyzero/ElectricCables/Demo/Textures/";
                var mask = AssetImporter.GetAtPath(tdir + "Electric_pole_MaskMap.png") as TextureImporter;
                if (mask && mask.sRGBTexture) { mask.sRGBTexture = false; mask.SaveAndReimport(); }        // mask data is linear
                var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(tdir + "Electric_pole_BaseMap.png");
                var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(tdir + "Electric_pole_Normal.png");
                var maskTex = AssetDatabase.LoadAssetAtPath<Texture2D>(tdir + "Electric_pole_MaskMap.png");
                foreach (var r in pole.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials)
                    {
                        if (!m || m.shader == lit) continue;
                        m.shader = lit;
                        m.SetTexture("_BaseMap", baseMap); m.SetColor("_BaseColor", Color.white);
                        if (normal) { m.SetTexture("_BumpMap", normal); m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); }
                        if (maskTex)
                        {
                            m.SetTexture("_MetallicGlossMap", maskTex); m.EnableKeyword("_METALLICSPECGLOSSMAP");   // R metal, A smooth
                            m.SetTexture("_OcclusionMap", maskTex); m.EnableKeyword("_OCCLUSIONMAP");               // G = AO
                        }
                        m.SetFloat("_Smoothness", 0.8f); m.SetFloat("_Metallic", 0f);
                        m.enableInstancing = true;
                        EditorUtility.SetDirty(m); sb.AppendLine(" pole material -> URP Lit: " + m.name);
                    }
                AssetDatabase.SaveAssets();
            }
            else sb.AppendLine(" (no Eletric_pole prefab found)");
            string[] skip = { "air plane", "turret", "military", "monster" };
            var carList = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Awbmecreations" }).Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => !skip.Any(w => System.IO.Path.GetFileNameWithoutExtension(p).ToLower().Contains(w)))
                .Select(p => AssetDatabase.LoadAssetAtPath<GameObject>(p)).Where(g => g && g.GetComponentInChildren<MeshRenderer>()).ToArray();
            var so = new SerializedObject(world);
            so.FindProperty("polePrefab").objectReferenceValue = pole;
            var arr = so.FindProperty("carPrefabs");
            arr.arraySize = carList.Length;
            for (int i = 0; i < carList.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = carList[i];
            so.ApplyModifiedProperties();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world.gameObject.scene);
            sb.AppendLine($" pole: {(pole ? pole.name : "none")}, cars: {string.Join(", ", carList.Select(c => c.name))}. Scene saved.");
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "../../_Removed from Unity project/a3_road.txt"), sb.ToString());
            Debug.Log(sb.ToString());
        }

        [MenuItem("Tools/Assignment 3/World: Use Terrain Textures and Water")]
        static void UseTerrainTextures()
        {
            if (Application.isPlaying) { Debug.LogWarning("[A3] Stop Play mode first."); return; }
            var world = Object.FindFirstObjectByType<LowPolyWorld>(FindObjectsInactive.Include);
            if (!world) { Debug.LogWarning("[A3] No LowPolyWorld in the open scene."); return; }
            var sb = new StringBuilder("[A3] terrain + water\n");
            const string mv = "Assets/MicroVerse-Extras/Terrain Textures/Textures/", ot = "Assets/ObjectiveEnvironment_Assets/Realistic Terrain Textures Lite/Textures/";
            var layers = new (string prop, string albedo, string normal)[]
            {
                ("_Grass", mv + "Grass 04/Grass 04_BaseColor.png", mv + "Grass 04/Grass 04_Normal.png"),
                ("_Dry", mv + "Grass 05/Grass 05_BaseColor.png", mv + "Grass 05/Grass 05_Normal.png"),
                ("_Soil", ot + "Ground003.tif", ot + "Ground003_N.png"),
                ("_Rock", ot + "GroundPatchCracked01.tif", ot + "GroundPatchCracked01_N.png"),
                ("_Sand", mv + "Sand 01/Sand 01_BaseColor.png", mv + "Sand 01/Sand 01_Normal.png"),
                ("_Snow", mv + "Snow 01/Snow 01_BaseColor.png", mv + "Snow 01/Snow 01_Normal.png"),
                ("_Asphalt", mv + "Asphalt 02/Asphalt 02_BaseColor.png", mv + "Asphalt 02/Asphalt 02_Normal.png"),
            };
            var shader = Shader.Find("A3/Terrain");
            if (!shader) { Debug.LogWarning("[A3] Shader A3/Terrain not found (compile error?)."); return; }
            System.IO.Directory.CreateDirectory("Assets/Assignment3/Materials");
            const string matPath = "Assets/Assignment3/Materials/A3_Terrain.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (!mat) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, matPath); }
            mat.shader = shader;
            foreach (var (prop, albedo, normal) in layers)
            {
                var a = AssetDatabase.LoadAssetAtPath<Texture2D>(albedo);
                var n = AssetDatabase.LoadAssetAtPath<Texture2D>(normal);
                if (n && AssetImporter.GetAtPath(normal) is TextureImporter ti && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); n = AssetDatabase.LoadAssetAtPath<Texture2D>(normal); }
                if (AssetImporter.GetAtPath(albedo) is TextureImporter ai && ai.maxTextureSize > 2048) { ai.maxTextureSize = 2048; ai.SaveAndReimport(); a = AssetDatabase.LoadAssetAtPath<Texture2D>(albedo); }
                mat.SetTexture(prop + "Tex", a); mat.SetTexture(prop + "Nrm", n);
                var mean = a ? MeanColour(a) : Color.gray;
                mat.SetColor(prop + "Mean", mean);
                sb.AppendLine($" {prop}: {(a ? a.name : "MISSING " + albedo)} / {(n ? n.name : "no normal")}  mean {mean}");
            }
            EditorUtility.SetDirty(mat);

            // water: copy of ShoreLine's lake preset, tuned to this world (2.4 units = 1 m), flat (the chunk water is one quad)
            Material water = null;
            var lake = AssetDatabase.LoadAssetAtPath<Material>("Assets/HardArtcore/ShoreLine/Materials/Presets/Water_Lake.mat");
            if (lake)
            {
                const string wPath = "Assets/Assignment3/Materials/A3_Water.mat";
                water = AssetDatabase.LoadAssetAtPath<Material>(wPath);
                if (!water) { water = new Material(lake); AssetDatabase.CreateAsset(water, wPath); }
                else water.CopyPropertiesFromMaterial(lake);
                water.SetFloat("_WavesEnabled", 0f); water.DisableKeyword("_HAW_WAVES");
                water.SetFloat("_RefractionEnabled", 0f); water.DisableKeyword("_HAW_REFRACTION");
                water.SetFloat("_DepthDistance", 7f);
                water.SetFloat("_NormalTiling", 0.06f);
                water.SetFloat("_FoamTiling", 0.17f);
                water.SetFloat("_IntersectionFoamWidth", 1.2f);
                water.SetFloat("_ShoreWaveRange", 2.4f);
                water.SetFloat("_ReflectionsEnabled", 1f); water.EnableKeyword("_HAW_REFLECTIONS");
                EditorUtility.SetDirty(water);
                sb.AppendLine(" water: A3_Water (from ShoreLine Water_Lake, waves + refraction off)");
            }
            else sb.AppendLine(" (ShoreLine Water_Lake.mat not found)");

            // the water's depth colour and shore foam read the camera depth texture
            var urp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp)
            {
                var so = new SerializedObject(urp);
                var d = so.FindProperty("m_RequireDepthTexture"); if (d != null) d.boolValue = true;
                var ms = so.FindProperty("m_MSAA"); if (ms != null) ms.intValue = 4;              // sharper edges again
                so.ApplyModifiedProperties(); EditorUtility.SetDirty(urp);
                var rdField = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (rdField?.GetValue(urp) is ScriptableRendererData[] list)
                    foreach (var rd in list)
                    {
                        if (!rd) continue;
                        foreach (var f in rd.rendererFeatures)
                        {
                            if (!f || f.GetType().Name != "ScreenSpaceAmbientOcclusion") continue;
                            var fo = new SerializedObject(f);
                            var ds = fo.FindProperty("m_Settings.Downsample"); if (ds != null) ds.boolValue = false;     // half-res AO made the cockpit blotchy
                            var bq = fo.FindProperty("m_Settings.BlurQuality"); if (bq != null) bq.intValue = 0;
                            fo.ApplyModifiedProperties(); EditorUtility.SetDirty(f);
                            sb.AppendLine(" SSAO back to full resolution, high blur; MSAA 4");
                        }
                    }
            }

            var wso = new SerializedObject(world);
            wso.FindProperty("terrainMaterial").objectReferenceValue = mat;
            if (water) wso.FindProperty("waterMaterial").objectReferenceValue = water;
            wso.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world.gameObject.scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world.gameObject.scene);
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "../../_Removed from Unity project/a3_terrain.txt"), sb.ToString());
            Debug.Log(sb.ToString());
        }

        static Color MeanColour(Texture2D t)
        {
            var rt = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var big = RenderTexture.GetTemporary(512, 512, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(t, big); Graphics.Blit(big, rt);
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var r = new Texture2D(64, 64, TextureFormat.RGBA32, false, false);
            r.ReadPixels(new Rect(0, 0, 64, 64), 0, 0); r.Apply();
            RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt); RenderTexture.ReleaseTemporary(big);
            Color sum = Color.black; foreach (var c in r.GetPixels()) sum += c;
            Object.DestroyImmediate(r);
            var m = sum / 4096f; m.a = 1f; return m;
        }

        // ---- quick test helpers
        [MenuItem("Tools/Assignment 3/Quick Board Plane (Play mode)")]
        static void QuickBoard()
        {
            if (!Application.isPlaying) { Debug.LogWarning("[A3] Press Play first."); return; }
            var g = Object.FindFirstObjectByType<A3FlightGame>();
            if (g) g.BeginBoarding();
        }

        [MenuItem("Tools/Assignment 3/Quick Toggle Cockpit - Chase Camera (Play mode)")]
        static void QuickCamera()
        {
            if (!Application.isPlaying) return;
            var cam = Object.FindFirstObjectByType<FlightCamera>();
            if (!cam) return;
            cam.mode = cam.mode == FlightCamera.Mode.Cockpit ? FlightCamera.Mode.Chase : FlightCamera.Mode.Cockpit;
            cam.lookYaw = cam.lookPitch = 0f;
            if (cam.mode == FlightCamera.Mode.Chase) cam.SnapChase();
        }

        [MenuItem("Tools/Assignment 3/Quick Start On Runway (Play mode, after boarding)")]
        static void QuickStart()
        {
            if (!Application.isPlaying) { Debug.LogWarning("[A3] Press Play first."); return; }
            var g = Object.FindFirstObjectByType<A3FlightGame>();
            if (!g) return;
            A3Options.takeoff = TakeoffMode.ManualRunway;
            g.StartFlightFromMenu();
        }

        [MenuItem("Tools/Assignment 3/Quick Start Cinematic Takeoff (Play mode, after boarding)")]
        static void QuickCinematic()
        {
            if (!Application.isPlaying) { Debug.LogWarning("[A3] Press Play first."); return; }
            var g = Object.FindFirstObjectByType<A3FlightGame>();
            if (!g) return;
            A3Options.takeoff = TakeoffMode.Cinematic;
            g.StartFlightFromMenu();
        }

        [MenuItem("Tools/Assignment 3/Quick Move Plane Over Countryside (Play mode, flying)")]
        static void QuickCountryside()
        {
            if (!Application.isPlaying) return;
            var f = Object.FindFirstObjectByType<CessnaFlight>();
            if (!f) return;
            var rb = f.GetComponent<Rigidbody>();
            var pos = new Vector3(-2600f, 260f, 400f);
            var w = Object.FindFirstObjectByType<LowPolyWorld>();
            if (w && w.FindForest(pos, out var forest)) { pos = forest + new Vector3(500f, 260f, 0f); Debug.Log($"[A3] forest near {forest}"); }   // fly towards a forest (worst case)
            var rot = Quaternion.Euler(0f, 270f, 0f);
            f.transform.SetPositionAndRotation(pos, rot);
            if (rb) { rb.position = pos; rb.rotation = rot; rb.linearVelocity = rot * Vector3.forward * 90f; rb.angularVelocity = Vector3.zero; }
            f.throttle = 0.8f;
        }

        [MenuItem("Tools/Assignment 3/Scene View: Look At Nearest Car (Play mode)")]
        static void LookAtCar()
        {
            if (!Application.isPlaying) return;
            var w = Object.FindFirstObjectByType<LowPolyWorld>();
            var sv = SceneView.lastActiveSceneView;
            if (!w || !sv) return;
            var from = Camera.main ? Camera.main.transform.position : Vector3.zero;
            if (!w.NearestCar(from, out var pos, out var rot)) { Debug.Log("[A3] no cars yet"); return; }
            sv.LookAt(pos + Vector3.up * 3f, rot * Quaternion.Euler(14f, 150f, 0f), 34f);
            sv.Repaint();
            Debug.Log($"[A3] looking at a car at {pos} ({w.CarCount} cars)");
        }

        [MenuItem("Tools/Assignment 3/Quick Move Plane Low Over Traffic (Play mode, flying)")]
        static void QuickTraffic()
        {
            if (!Application.isPlaying) return;
            var w = Object.FindFirstObjectByType<LowPolyWorld>();
            var f = Object.FindFirstObjectByType<CessnaFlight>();
            if (!w || !f || !w.NearestCar(f.transform.position, out var pos, out var rot)) { Debug.Log("[A3] no cars yet"); return; }
            var fwd = rot * Vector3.forward; fwd.y = 0f; fwd.Normalize();
            var p = pos - fwd * 260f + Vector3.up * 70f + Vector3.Cross(Vector3.up, fwd) * -30f;
            var r = Quaternion.LookRotation(fwd);
            var rb = f.GetComponent<Rigidbody>();
            f.transform.SetPositionAndRotation(p, r);
            if (rb) { rb.position = p; rb.rotation = r; rb.linearVelocity = fwd * 80f; rb.angularVelocity = Vector3.zero; }
            Debug.Log($"[A3] plane moved behind a car at {pos}");
        }

        [MenuItem("Tools/Assignment 3/Scene View: Look At Training Centre Roof")]
        static void LookAtRoof()
        {
            var sv = SceneView.lastActiveSceneView;
            if (!sv) return;
            sv.LookAt(new Vector3(381f, 19f, -1f), Quaternion.Euler(28f, 210f, 0f), 95f);
            sv.Repaint();
        }

        [MenuItem("Tools/Assignment 3/Quick Throttle Full (Play mode)")]
        static void QuickFull() { var f = Object.FindFirstObjectByType<CessnaFlight>(); if (f) f.throttle = 1f; }

        [MenuItem("Tools/Assignment 3/Quick Throttle Idle (Play mode)")]
        static void QuickIdle() { var f = Object.FindFirstObjectByType<CessnaFlight>(); if (f) f.throttle = 0f; }

        [MenuItem("Tools/Assignment 3/Scene View: Look At Propeller (Play mode)")]
        static void SceneProp() { ScenePoint("Propeller", new Vector3(0.55f, 0.18f, 1f), 3.2f); }

        [MenuItem("Tools/Assignment 3/Scene View: Look At Pedals (Play mode)")]
        static void ScenePedals() { ScenePoint("Rudder_Bars", new Vector3(0.25f, 0.55f, -1f), 0.55f); }

        [MenuItem("Tools/Assignment 3/Scene View: Look At Left Wingtip (Play mode)")]
        static void SceneWingtip() { ScenePoint("Nav_L", new Vector3(-0.6f, 0.35f, 1f), 1.2f); }

        [MenuItem("Tools/Assignment 3/Scene View: Look At Tail (Play mode)")]
        static void SceneTail() { ScenePoint("Beacon", new Vector3(0.7f, 0.3f, -1f), 2.2f); }

        static void ScenePoint(string part, Vector3 dirLocal, float size)
        {
            var f = Object.FindFirstObjectByType<CessnaFlight>(); var sv = SceneView.lastActiveSceneView;
            if (!f || !sv) return;
            Transform t = null;
            foreach (var c in f.GetComponentsInChildren<Transform>(true)) if (c.name == part) { t = c; break; }
            if (!t) return;
            var dir = f.transform.TransformDirection(dirLocal.normalized);
            sv.LookAt(t.position, Quaternion.LookRotation(-dir, f.transform.up), size * f.transform.lossyScale.x, false, false);
            sv.Repaint();
        }

        [MenuItem("Tools/Assignment 3/Quick Time: Day (Play mode)")]
        static void QuickDay() { A3Options.time = TimeOfDay.Day; var g = Object.FindFirstObjectByType<A3FlightGame>(); if (g) g.OnOptionsChanged(); }

        [MenuItem("Tools/Assignment 3/Quick Time: Night (Play mode)")]
        static void QuickNight() { A3Options.time = TimeOfDay.Night; var g = Object.FindFirstObjectByType<A3FlightGame>(); if (g) g.OnOptionsChanged(); }

        [MenuItem("Tools/Assignment 3/Scene View: Overview From Above (Play mode)")]
        static void SceneOverview()
        {
            var f = Object.FindFirstObjectByType<CessnaFlight>(); var sv = SceneView.lastActiveSceneView;
            if (!f || !sv) return;
            var fwd = Vector3.ProjectOnPlane(f.transform.forward, Vector3.up).normalized;
            sv.LookAt(f.transform.position + fwd * 1500f, Quaternion.LookRotation(fwd * 1.0f + Vector3.down * 0.55f, Vector3.up), 1800f, false, false);
            sv.Repaint();
        }

        [MenuItem("Tools/Assignment 3/Log Performance Stats (Play mode)")]
        static void LogPerf()
        {
            var sb = new StringBuilder("[A3] performance " + System.DateTime.Now.ToString("HH:mm:ss") + "\n");
            sb.AppendLine($" fps ~{1f / Mathf.Max(Time.smoothDeltaTime, 1e-4f):0.0}");
            // UnityStats members differ between Unity versions: read whatever this version has.
            var st = new StringBuilder(" stats:");
            foreach (var pr in typeof(UnityStats).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
            {
                try { var v = pr.GetValue(null); if (v is int || v is float || v is long) st.Append($" {pr.Name}={v}"); } catch { }
            }
            sb.AppendLine(st.ToString());
            sb.AppendLine($" screen {Screen.width}x{Screen.height}  vSync {QualitySettings.vSyncCount}  targetFps {Application.targetFrameRate}  quality {QualitySettings.names[QualitySettings.GetQualityLevel()]}");
            var lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
            int dir = 0, point = 0, spot = 0, shadowed = 0, enabledL = 0;
            foreach (var l in lights) { if (!l.isActiveAndEnabled) continue; enabledL++; if (l.type == LightType.Directional) dir++; else if (l.type == LightType.Point) point++; else if (l.type == LightType.Spot) spot++; if (l.shadows != LightShadows.None) shadowed++; }
            sb.AppendLine($" lights enabled {enabledL} (dir {dir}, point {point}, spot {spot}, with shadows {shadowed})");
            var rends = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None);
            int on = 0, shadowOn = 0, isStatic = 0, withLod = 0;
            foreach (var r in rends) { if (!r.enabled || !r.gameObject.activeInHierarchy) continue; on++; if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off) shadowOn++; if (r.gameObject.isStatic) isStatic++; }
            withLod = Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None).Length;
            sb.AppendLine($" mesh renderers active {on} (cast shadows {shadowOn}, static {isStatic}), LOD groups {withLod}");
            sb.AppendLine($" particle systems {Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None).Length}, reflection probes {Object.FindObjectsByType<ReflectionProbe>(FindObjectsSortMode.None).Length}, cameras {Camera.allCamerasCount}");
            var w = Object.FindFirstObjectByType<LowPolyWorld>();
            if (w) sb.AppendLine($" world chunks {w.ChunkCount} queue {w.QueueCount} view {w.ViewRadius:0}  instanced calls {w.StatCalls} instances {w.StatInstances}");
            var cam = Camera.main; if (cam) sb.AppendLine($" main cam {cam.name} far {cam.farClipPlane:0} msaa {cam.allowMSAA} hdr {cam.allowHDR}");
            var urp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp) sb.AppendLine($" urp {urp.name} msaa {urp.msaaSampleCount} renderScale {urp.renderScale} shadowDist {urp.shadowDistance} cascades {urp.shadowCascadeCount} mainShadowRes {urp.mainLightShadowmapResolution} hdr {urp.supportsHDR} gpuDrawer {urp.gpuResidentDrawerMode}");
            Debug.Log(sb.ToString());
            System.IO.File.AppendAllText(System.IO.Path.Combine(Application.dataPath, "../../_Removed from Unity project/a3_perf.txt"), sb.ToString() + "\n");
        }

        [MenuItem("Tools/Assignment 3/Log Scene Heavy Meshes")]
        static void LogHeavy()
        {
            var byMesh = new Dictionary<Mesh, (int count, long tris, int shadow, string path)>();
            var byRoot = new Dictionary<string, (int count, long tris)>();
            foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                var mf = r.GetComponent<MeshFilter>(); if (!mf || !mf.sharedMesh) continue;
                var m = mf.sharedMesh; long tris = 0;
                for (int i = 0; i < m.subMeshCount; i++) tris += m.GetIndexCount(i) / 3;
                var lg = r.GetComponentInParent<LODGroup>();
                if (lg) { var lods = lg.GetLODs(); bool inLod0 = lods.Length > 0 && System.Array.IndexOf(lods[0].renderers, r) >= 0; if (!inLod0) continue; }
                byMesh.TryGetValue(m, out var e);
                byMesh[m] = (e.count + 1, e.tris + tris, e.shadow + (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.Off ? 1 : 0), AssetDatabase.GetAssetPath(m));
                var root = r.transform; while (root.parent) root = root.parent;
                byRoot.TryGetValue(root.name, out var q); byRoot[root.name] = (q.count + 1, q.tris + tris);
            }
            var sb = new StringBuilder("[A3] heaviest meshes in the open scene (LOD0 only)\n");
            foreach (var kv in byMesh.OrderByDescending(k => k.Value.tris).Take(40))
                sb.AppendLine($" {kv.Value.tris / 1000,7}k tris  x{kv.Value.count,5}  shadow {kv.Value.shadow,5}  {kv.Key.name}  ({kv.Value.path})");
            sb.AppendLine(" by root object:");
            foreach (var kv in byRoot.OrderByDescending(k => k.Value.tris).Take(30))
                sb.AppendLine($" {kv.Value.tris / 1000,7}k tris  {kv.Value.count,6} renderers  {kv.Key}");
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "../../_Removed from Unity project/a3_heavy.txt"), sb.ToString());
            Debug.Log(sb.ToString());
        }

        [MenuItem("Tools/Assignment 3/Log Training Center Parts")]
        static void LogTC()
        {
            var root = GameObject.Find("Aircraft Training Center");
            if (!root) { Debug.LogWarning("no Aircraft Training Center"); return; }
            var groups = new Dictionary<string, (int n, long tris, Bounds b, int verts)>();
            var sb = new StringBuilder("[A3] Aircraft Training Center parts\n");
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = r.GetComponent<MeshFilter>(); if (!mf || !mf.sharedMesh) continue;
                var m = mf.sharedMesh; long tris = 0; for (int i = 0; i < m.subMeshCount; i++) tris += m.GetIndexCount(i) / 3;
                string key = System.Text.RegularExpressions.Regex.Replace(r.name, @"[\.\d_ ]+$", "");
                groups.TryGetValue(key, out var g);
                var b = g.n == 0 ? r.bounds : g.b; if (g.n > 0) b.Encapsulate(r.bounds);
                groups[key] = (g.n + 1, g.tris + tris, b, m.vertexCount);
            }
            foreach (var kv in groups.OrderByDescending(k => k.Value.tris).Take(25))
                sb.AppendLine($" {kv.Value.tris / 1000,8}k tris  x{kv.Value.n,4}  {kv.Key}  area {kv.Value.b.size}  centre {kv.Value.b.center}");
            int k = 0;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                if (r.name.StartsWith("Roof") && k++ < 12)
                    sb.AppendLine($"   {r.name} parent {r.transform.parent.name} bounds {r.bounds.size} at {r.bounds.center} verts {r.GetComponent<MeshFilter>().sharedMesh.vertexCount} mats {r.sharedMaterials.Length} ({(r.sharedMaterial ? r.sharedMaterial.name : "-")})");
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "../../_Removed from Unity project/a3_tc.txt"), sb.ToString());
        }

        [MenuItem("Tools/Assignment 3/Export Roof Piece (analysis)")]
        static void ExportRoof()
        {
            var root = GameObject.Find("Aircraft Training Center"); if (!root) return;
            var sig = new Dictionary<string, int>(); Mesh first = null; var sb = new StringBuilder();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var m = mf.sharedMesh; if (!m || !mf.name.StartsWith("Roof") || m.vertexCount < 20000) continue;
                var b = m.bounds;
                string key = $"{m.vertexCount}|{b.center.x:0.00},{b.center.y:0.00},{b.center.z:0.00}|{b.size.x:0.00},{b.size.y:0.00},{b.size.z:0.00}|rot {mf.transform.rotation.eulerAngles.x:0},{mf.transform.rotation.eulerAngles.y:0},{mf.transform.rotation.eulerAngles.z:0}|scale {mf.transform.lossyScale.x:0.00}";
                sig.TryGetValue(key, out int n); sig[key] = n + 1;
                if (!first) first = m;
            }
            sb.AppendLine("[A3] roof piece signatures (vertexCount | local bounds centre | size | world rot | scale): count");
            foreach (var kv in sig.OrderByDescending(k => k.Value)) sb.AppendLine($" {kv.Value,4}  {kv.Key}");
            if (first)
            {
                // read through a readable copy (imported meshes are not readable)
                var path = AssetDatabase.GetAssetPath(first);
                var v = first.vertices; var nrm = first.normals; var uv = first.uv; var t = first.triangles;
                var o = new StringBuilder();
                foreach (var p in v) o.AppendLine($"v {-p.x:0.#####} {p.y:0.#####} {p.z:0.#####}");
                foreach (var p in nrm) o.AppendLine($"vn {-p.x:0.####} {p.y:0.####} {p.z:0.####}");
                bool hasUv = uv != null && uv.Length == v.Length;
                if (hasUv) foreach (var p in uv) o.AppendLine($"vt {p.x:0.#####} {p.y:0.#####}");
                for (int i = 0; i < t.Length; i += 3)
                {
                    int a = t[i] + 1, b2 = t[i + 2] + 1, c = t[i + 1] + 1;   // flip winding with the mirrored x
                    o.AppendLine(hasUv ? $"f {a}/{a}/{a} {b2}/{b2}/{b2} {c}/{c}/{c}" : $"f {a}//{a} {b2}//{b2} {c}//{c}");
                }
                System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "../../_Removed from Unity project/roof_piece.obj"), o.ToString());
                sb.AppendLine($" exported {first.name} ({v.Length} verts, {t.Length / 3} tris, uv {hasUv}, subMeshes {first.subMeshCount}) from {path}");
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "../../_Removed from Unity project/a3_roof.txt"), sb.ToString());
        }

        [MenuItem("Tools/Assignment 3/Graphics: Optimise Rendering (GPU Resident Drawer + occlusion)")]
        static void OptimiseRendering()
        {
            var sb = new StringBuilder("[A3] rendering optimisation\n");
            var urp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (!urp) { Debug.LogWarning("[A3] no URP asset active"); return; }
            var so = new SerializedObject(urp);
            void SetI(SerializedObject o, string n, int v) { var p = o.FindProperty(n); if (p != null) { sb.AppendLine($" {o.targetObject.name}.{n}: {p.intValue} -> {v}"); p.intValue = v; } else sb.AppendLine($" (no {n})"); }
            void SetF(SerializedObject o, string n, float v) { var p = o.FindProperty(n); if (p != null) { sb.AppendLine($" {o.targetObject.name}.{n}: {p.floatValue} -> {v}"); p.floatValue = v; } else sb.AppendLine($" (no {n})"); }
            void SetB(SerializedObject o, string n, bool v) { var p = o.FindProperty(n); if (p != null) { sb.AppendLine($" {o.targetObject.name}.{n}: {p.boolValue} -> {v}"); p.boolValue = v; } else sb.AppendLine($" (no {n})"); }
            SetI(so, "m_GPUResidentDrawerMode", 1);                       // Instanced Drawing (BatchRendererGroup)
            SetB(so, "m_GPUResidentDrawerEnableOcclusionCullingInCameras", true);
            SetF(so, "m_SmallMeshScreenPercentage", 0.35f);                // GPU-side culling of tiny far meshes
            SetF(so, "m_ShadowDistance", 450f);
            SetI(so, "m_ShadowCascadeCount", 3);
            var c3 = so.FindProperty("m_Cascade3Split"); if (c3 != null) c3.vector2Value = new Vector2(0.06f, 0.24f);
            SetI(so, "m_SoftShadowQuality", 2);                            // medium
            SetI(so, "m_MSAA", 2);
            SetI(so, "m_MainLightShadowmapResolution", 4096);
            so.ApplyModifiedProperties();
            // Forward+ is required by the GPU Resident Drawer (and handles many lights better)
            var rdField = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var list = rdField != null ? rdField.GetValue(urp) as ScriptableRendererData[] : null;
            if (list != null)
                foreach (var rd in list)
                {
                    if (!rd) continue;
                    var ro = new SerializedObject(rd);
                    SetI(ro, "m_RenderingMode", 2);
                    // SSAO: half resolution, medium samples and blur
                    foreach (var f in rd.rendererFeatures)
                    {
                        if (!f || f.GetType().Name != "ScreenSpaceAmbientOcclusion") continue;
                        var fo = new SerializedObject(f);
                        SetB(fo, "m_Settings.Downsample", true);
                        SetI(fo, "m_Settings.Samples", 1);
                        SetI(fo, "m_Settings.BlurQuality", 1);
                        fo.ApplyModifiedProperties();
                    }
                    ro.ApplyModifiedProperties();
                    EditorUtility.SetDirty(rd);
                }
            // keep the BatchRendererGroup shader variants the GPU Resident Drawer needs
            var gs = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (gs.Length > 0) { var go = new SerializedObject(gs[0]); SetI(go, "m_BrgStripping", 2); go.ApplyModifiedProperties(); }
            EditorUtility.SetDirty(urp);
            AssetDatabase.SaveAssets();
            System.IO.File.WriteAllText(System.IO.Path.Combine(Application.dataPath, "../../_Removed from Unity project/a3_rendering_opt.txt"), sb.ToString());
            Debug.Log(sb.ToString());
        }
    }
}
