using System.Collections.Generic;
using System.Linq;
using A3;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

// Tools > Assignment 3 > VR ...
//   Test Without a Headset   next Play starts in VR with Unity's XR Interaction Simulator (mouse and keyboard act as headset and hands)
//   Preview Quest 3 Graphics  next Play uses the headset's light settings, on this computer
//   Set Up Quest 3 Build      makes the "Quest" quality level and puts the flight scene in the build
// Tools > Assignment 3 > Tidy Scene Hierarchy   sorts the loose objects of the flight scene into folders
[InitializeOnLoad]
public static class A3VRSetup
{
    const string TestKey = "A3.VRTest", QuestKey = "A3.QuestTest";
    const string TestMenu = "Tools/Assignment 3/VR/Test Without a Headset", QuestMenu = "Tools/Assignment 3/VR/Preview Quest 3 Graphics";
    const string Simulator = "Assets/Samples/XR Interaction Toolkit/3.6.1/XR Interaction Simulator/XR Interaction Simulator.prefab";
    const string ScenePath = "Assets/Scenes/A3_FlightTest.unity";

    static A3VRSetup() { EditorApplication.playModeStateChanged += OnPlay; }

    // Materials made by scripts while playing (clouds, rain, glow, glass...) are unknown to the build, which would leave their shader
    // versions out. Playing once with "Preview Quest 3 Graphics" on writes small stand-ins that keep them in.
    // They live inside one asset: loose .mat files are "repaired" by URP on import, which wiped the very keywords they were for.
    const string Keep = "Assets/Assignment3/Resources/A3Opt/ShaderVersions.asset";
    static readonly List<(Shader shader, string[] words, int queue, bool batched)> made = new List<(Shader, string[], int, bool)>();
    static void Remember()
    {
        made.Clear();
        var shown = new HashSet<Material>(); foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include)) foreach (var m in r.sharedMaterials) if (m) shown.Add(m);
        foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            if (m && m.shader && (!EditorUtility.IsPersistent(m) || shown.Contains(m)) && !m.shader.name.StartsWith("Hidden/") && (m.hideFlags & HideFlags.HideAndDontSave) == 0) made.Add((m.shader, m.shaderKeywords.OrderBy(w => w).ToArray(), m.renderQueue, m.enableInstancing));
    }
    static void Write()
    {
        if (made.Count == 0) return;
        var list = AssetDatabase.LoadAssetAtPath<A3ShaderVersions>(Keep);
        if (!list) { list = ScriptableObject.CreateInstance<A3ShaderVersions>(); AssetDatabase.CreateAsset(list, Keep); }
        var all = list.keep.Where(m => m && m.shader).ToList(); var have = new HashSet<string>(); int n = 0;
        // "batched" matters as well: things drawn many at a time (trees, power lines) need their own version of the shader
        string Id(Shader sh, IEnumerable<string> w, bool batched) => sh.name + "|" + string.Join(" ", w.OrderBy(x => x)) + (batched ? "|batched" : "");
        foreach (var m in all) have.Add(Id(m.shader, m.shaderKeywords, m.enableInstancing));
        foreach (var (sh, words, queue, batched) in made)
        {
            if (!sh || !have.Add(Id(sh, words, batched))) continue;
            var m = new Material(sh) { name = System.IO.Path.GetFileName(sh.name) + " " + all.Count, shaderKeywords = words, renderQueue = queue, enableInstancing = batched };
            AssetDatabase.AddObjectToAsset(m, list); all.Add(m); n++;
        }
        made.Clear(); if (n == 0) return;
        list.keep = all.ToArray(); EditorUtility.SetDirty(list); AssetDatabase.SaveAssets(); Debug.Log($"[A3] {n} new shader versions kept for the build ({all.Count} in all)");
    }

    static void OnPlay(PlayModeStateChange s)
    {
        if (s == PlayModeStateChange.ExitingPlayMode && A3Quest.On) Remember();
        if (s == PlayModeStateChange.EnteredEditMode) Write();
        if (s != PlayModeStateChange.EnteredPlayMode) return;
        if (!EditorPrefs.GetBool(TestKey) || SessionState.GetBool("A3.NoSimulator", false)) return;
        var sim = AssetDatabase.LoadAssetAtPath<GameObject>(Simulator);
        if (sim) Object.Instantiate(sim).name = sim.name; else Debug.LogWarning("[A3] XR Interaction Simulator not found: " + Simulator);
    }

    [MenuItem(TestMenu)] static void Test() => EditorPrefs.SetBool(TestKey, !EditorPrefs.GetBool(TestKey));
    [MenuItem(TestMenu, true)] static bool TestTick() { Menu.SetChecked(TestMenu, EditorPrefs.GetBool(TestKey)); return true; }
    [MenuItem(QuestMenu)] static void Quest() => EditorPrefs.SetBool(QuestKey, !EditorPrefs.GetBool(QuestKey));
    [MenuItem(QuestMenu, true)] static bool QuestTick() { Menu.SetChecked(QuestMenu, EditorPrefs.GetBool(QuestKey)); return true; }

    // ------------------------------------------------------------------ Quest build settings
    [MenuItem("Tools/Assignment 3/VR/Set Up Quest 3 Build")]
    public static void SetUpQuest()
    {
        const string dir = "Assets/Settings/Project Configuration/", from = dir + "Performance URP Config.asset", to = dir + "Quest URP Config.asset", rend = dir + "Quest Renderer.asset";
        var source = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(from);
        if (!source) { Debug.LogError("[A3] missing " + from); return; }
        if (!AssetDatabase.LoadAssetAtPath<Object>(to)) AssetDatabase.CopyAsset(from, to);
        var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(to); var so = new SerializedObject(urp);
        // its own renderer, without ambient occlusion and other full-screen effects
        var list = so.FindProperty("m_RendererDataList");
        var old = new SerializedObject(source).FindProperty("m_RendererDataList").GetArrayElementAtIndex(0).objectReferenceValue;
        if (!AssetDatabase.LoadAssetAtPath<Object>(rend)) AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(old), rend);
        var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rend);
        if (data)
        {
            foreach (var f in data.rendererFeatures) if (f) { f.SetActive(false); EditorUtility.SetDirty(f); }
            data.renderingMode = RenderingMode.ForwardPlus;            // needed by the GPU Resident Drawer
            EditorUtility.SetDirty(data);
            list.arraySize = 1; list.GetArrayElementAtIndex(0).objectReferenceValue = data;
        }
        void I(string n, int v) { var p = so.FindProperty(n); if (p != null) p.intValue = v; else Debug.LogWarning("[A3] no " + n); }
        void B(string n, bool v) { var p = so.FindProperty(n); if (p != null) p.boolValue = v; else Debug.LogWarning("[A3] no " + n); }
        void F(string n, float v) { var p = so.FindProperty(n); if (p != null) p.floatValue = v; else Debug.LogWarning("[A3] no " + n); }
        B("m_RequireDepthTexture", false); B("m_RequireOpaqueTexture", false); B("m_SupportsHDR", true); B("m_AllowPostProcessAlphaOutput", false);      // or clouds get square edges on the headset
         I("m_HDRColorBufferPrecision", 0); I("m_MSAA", 4); F("m_RenderScale", 1.3f);
        I("m_MainLightShadowmapResolution", 4096); F("m_ShadowDistance", 340f); I("m_ShadowCascadeCount", 3); { var c3 = so.FindProperty("m_Cascade3Split"); if (c3 != null) c3.vector2Value = new Vector2(0.07f, 0.28f); } B("m_SoftShadowsSupported", true); I("m_SoftShadowQuality", 2);
        I("m_AdditionalLightsPerObjectLimit", 8); B("m_AdditionalLightShadowsSupported", false); B("m_SupportsLightCookies", false); B("m_SupportDataDrivenLensFlare", false); B("m_SupportScreenSpaceLensFlare", false);
        F("m_SmallMeshScreenPercentage", 0.35f); B("m_GPUResidentDrawerEnableOcclusionCullingInCameras", false);
        so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(urp);

        var qs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
        var levels = qs.FindProperty("m_QualitySettings"); int at = -1;
        for (int i = 0; i < levels.arraySize; i++) if (levels.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == "Quest") at = i;
        if (at < 0) { at = levels.arraySize; levels.InsertArrayElementAtIndex(at); }
        var q = levels.GetArrayElementAtIndex(at);
        q.FindPropertyRelative("name").stringValue = "Quest"; q.FindPropertyRelative("customRenderPipeline").objectReferenceValue = urp;
        q.FindPropertyRelative("anisotropicTextures").intValue = 2; q.FindPropertyRelative("lodBias").floatValue = 0.9f; q.FindPropertyRelative("vSyncCount").intValue = 0; q.FindPropertyRelative("antiAliasing").intValue = 4;
        var map = qs.FindProperty("m_PerPlatformDefaultQuality"); bool found = false;
        for (int i = 0; i < map.arraySize; i++) { var e = map.GetArrayElementAtIndex(i); if (e.FindPropertyRelative("first").stringValue == "Android") { e.FindPropertyRelative("second").intValue = at; found = true; } }
        if (!found) { map.InsertArrayElementAtIndex(map.arraySize); var e = map.GetArrayElementAtIndex(map.arraySize - 1); e.FindPropertyRelative("first").stringValue = "Android"; e.FindPropertyRelative("second").intValue = at; }
        qs.ApplyModifiedPropertiesWithoutUndo();

        // The weather uses linear haze, switched on by script. Unity's automatic setting looks at the saved scene, finds another kind
        // there and leaves the linear one out of the build: ground and trees then lose their haze and the colour of the sky on the headset.
        var gs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
        gs.FindProperty("m_FogStripping").intValue = 1; gs.FindProperty("m_FogKeepLinear").boolValue = true; gs.FindProperty("m_FogKeepExp").boolValue = true; gs.FindProperty("m_FogKeepExp2").boolValue = false;
        gs.ApplyModifiedPropertiesWithoutUndo();

        // OpenXR for the headset: only the Quest (not Google's Android XR as well), and a sharper middle than edges
        var xr = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        if (xr)
        {
            foreach (var f in xr.GetFeatures<UnityEngine.XR.OpenXR.Features.OpenXRFeature>())
            {
                string t = f.GetType().Name;
                if (t.StartsWith("AndroidXRSupport") && f.enabled) { f.enabled = false; EditorUtility.SetDirty(f); }
                if ((t == "FoveatedRenderingFeature" || t == "MetaQuestFeature" || t == "XrPerformanceSettingsFeature") && !f.enabled) { f.enabled = true; EditorUtility.SetDirty(f); }
            }
            var xs = new SerializedObject(xr); var api = xs.FindProperty("m_foveatedRenderingApi"); if (api != null) api.intValue = 1;      // the one that works with URP
            xs.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(xr);
        }

        var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath && System.IO.File.Exists(s.path)).ToList();
        foreach (var s in scenes) s.enabled = false;
        scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true)); EditorBuildSettings.scenes = scenes.ToArray();
        AssetDatabase.SaveAssets();
        Debug.Log("[A3] " + A3LightMeshTool.Build());
        A3ClearNoseTool.Make();          // uses the light models that were just made
        Debug.Log("[A3] Quest build ready: quality level 'Quest' is the Android default, " + ScenePath + " is the first scene");
    }

    // Plug the headset in first (developer mode on, "Allow USB debugging" accepted inside the headset).
    [MenuItem("Tools/Assignment 3/VR/Build and Run on Quest 3")]
    static void BuildAndRun()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
        { EditorUtility.DisplayDialog("Android module missing", "Unity Hub > Installs > the gear on this version > Add modules > Android Build Support (with OpenJDK and Android SDK & NDK Tools).", "OK"); return; }
        SetUpQuest();
        EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
        System.IO.Directory.CreateDirectory("Builds");
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { ScenePath }, target = BuildTarget.Android, targetGroup = BuildTargetGroup.Android, locationPathName = "Builds/FlightSim.apk", options = BuildOptions.AutoRunPlayer | BuildOptions.CompressWithLz4 });
        Debug.Log($"[A3] Quest build {report.summary.result}: {report.summary.totalSize / 1048576} MB, {report.summary.totalErrors} errors, Builds/FlightSim.apk");
    }
}
