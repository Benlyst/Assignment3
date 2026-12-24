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
    const string Keep = "Assets/Assignment3/Resources/A3Opt/Shader Versions";
    static readonly List<(Shader shader, string[] words, int queue)> made = new List<(Shader, string[], int)>();
    static void Remember()
    {
        made.Clear();
        foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            if (m && m.shader && !EditorUtility.IsPersistent(m) && !m.shader.name.StartsWith("Hidden/") && (m.hideFlags & HideFlags.HideAndDontSave) == 0) made.Add((m.shader, m.shaderKeywords.OrderBy(w => w).ToArray(), m.renderQueue));
    }
    static void Write()
    {
        if (made.Count == 0) return;
        if (!AssetDatabase.IsValidFolder(Keep)) AssetDatabase.CreateFolder(System.IO.Path.GetDirectoryName(Keep), System.IO.Path.GetFileName(Keep));
        var have = new HashSet<string>(); int n = 0;
        string Id(Shader sh, IEnumerable<string> w) => sh.name + "|" + string.Join(" ", w.OrderBy(x => x));
        foreach (var g in AssetDatabase.FindAssets("t:Material", new[] { Keep })) { var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g)); if (m && m.shader) have.Add(Id(m.shader, m.shaderKeywords)); }
        foreach (var (sh, words, queue) in made)
        {
            if (!sh || !have.Add(Id(sh, words))) continue;
            var m = new Material(sh) { shaderKeywords = words, renderQueue = queue };
            AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath($"{Keep}/{System.IO.Path.GetFileName(sh.name)}.mat")); n++;
        }
        made.Clear(); AssetDatabase.SaveAssets(); if (n > 0) Debug.Log($"[A3] {n} new shader versions kept for the build ({have.Count} in all)");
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
        B("m_RequireDepthTexture", false); B("m_RequireOpaqueTexture", false); B("m_SupportsHDR", false); I("m_MSAA", 4); F("m_RenderScale", 0.95f);
        I("m_MainLightShadowmapResolution", 1024); F("m_ShadowDistance", 60f); I("m_ShadowCascadeCount", 1); B("m_SoftShadowsSupported", false);
        I("m_AdditionalLightsPerObjectLimit", 3); B("m_AdditionalLightShadowsSupported", false); B("m_SupportsLightCookies", false); B("m_SupportDataDrivenLensFlare", false); B("m_SupportScreenSpaceLensFlare", false);
        F("m_SmallMeshScreenPercentage", 0.9f); B("m_GPUResidentDrawerEnableOcclusionCullingInCameras", false);
        so.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(urp);

        var qs = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
        var levels = qs.FindProperty("m_QualitySettings"); int at = -1;
        for (int i = 0; i < levels.arraySize; i++) if (levels.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == "Quest") at = i;
        if (at < 0) { at = levels.arraySize; levels.InsertArrayElementAtIndex(at); }
        var q = levels.GetArrayElementAtIndex(at);
        q.FindPropertyRelative("name").stringValue = "Quest"; q.FindPropertyRelative("customRenderPipeline").objectReferenceValue = urp;
        q.FindPropertyRelative("anisotropicTextures").intValue = 1; q.FindPropertyRelative("lodBias").floatValue = 0.35f; q.FindPropertyRelative("vSyncCount").intValue = 0; q.FindPropertyRelative("antiAliasing").intValue = 4;
        var map = qs.FindProperty("m_PerPlatformDefaultQuality"); bool found = false;
        for (int i = 0; i < map.arraySize; i++) { var e = map.GetArrayElementAtIndex(i); if (e.FindPropertyRelative("first").stringValue == "Android") { e.FindPropertyRelative("second").intValue = at; found = true; } }
        if (!found) { map.InsertArrayElementAtIndex(map.arraySize); var e = map.GetArrayElementAtIndex(map.arraySize - 1); e.FindPropertyRelative("first").stringValue = "Android"; e.FindPropertyRelative("second").intValue = at; }
        qs.ApplyModifiedPropertiesWithoutUndo();

        // OpenXR for the headset: only the Quest (not Google's Android XR as well), and a sharper middle than edges
        var xr = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        if (xr)
        {
            foreach (var f in xr.GetFeatures<UnityEngine.XR.OpenXR.Features.OpenXRFeature>())
            {
                string t = f.GetType().Name;
                if (t.StartsWith("AndroidXRSupport") && f.enabled) { f.enabled = false; EditorUtility.SetDirty(f); }
                if ((t == "FoveatedRenderingFeature" || t == "MetaQuestFeature") && !f.enabled) { f.enabled = true; EditorUtility.SetDirty(f); }
            }
            var xs = new SerializedObject(xr); var api = xs.FindProperty("m_foveatedRenderingApi"); if (api != null) api.intValue = 1;      // the one that works with URP
            xs.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(xr);
        }

        var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath && System.IO.File.Exists(s.path)).ToList();
        foreach (var s in scenes) s.enabled = false;
        scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true)); EditorBuildSettings.scenes = scenes.ToArray();
        AssetDatabase.SaveAssets();
        Debug.Log("[A3] " + A3LightMeshTool.Build());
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

    // ------------------------------------------------------------------ scene folders
    // Only loose top-level objects move, and only into empty folders at the origin, so nothing changes place or loses a link.
    static readonly (string folder, string[] starts)[] folders =
    {
        ("--- Terrain and Roads ---", new[] { "Terrain", "Huge Green Ground", "Aircraft Road", "Outside Road", "Road Line", "River Water", "Trees", "Outside Tree", "Office Right Grass", "Pedestrian Walk", "Middle Road Tree" }),
        ("--- Buildings ---", new[] { "Aircraft Training Center", "Mechanic Station", "Building", "Office", "Fire Station", "Security Post", "Door", "Box ", "Chair", "Locker", "Cube", "Fence" }),
        ("--- Runway and Helipads ---", new[] { "Runway_", "Approach_Lights", "Helipad", "Windsock" }),
        ("--- Security and Doors ---", new[] { "Entrance", "Exit", "OfficeDoorTrigger", "Security Traffic", "SA_TrafficBarrier" }),
        ("--- Lights ---", new[] { "Lighting", "Street Light", "Spot Light", "=== NIGHT" }),
        ("--- Parked Vehicles ---", new[] { "Luggage-Car", "Tow", "Office Car", "Shop Car", "Passenger Aircraft", "Cessna_172" }),
        ("--- Game Effects ---", new[] { "Autotime", "NightWindows", "PlaneBoarding", "PlaneSoundButton", "StreetLight", "SetupMenuIcons" }),
    };
    static readonly string[] keep = { "Cessna_172_A3 (Flyable)", "A3 Flight Game", "R44 Helicopter", "NestedParentArmature_Unpack", "MainCamera", "XR Origin" };

    [MenuItem("Tools/Assignment 3/Tidy Scene Hierarchy")]
    public static void Tidy()
    {
        if (Application.isPlaying) { Debug.LogWarning("[A3] stop Play mode first"); return; }
        var scene = EditorSceneManager.GetActiveScene();
        var roots = scene.GetRootGameObjects().ToList(); var byName = new Dictionary<string, Transform>();
        foreach (var r in roots) if (folders.Any(f => f.folder == r.name)) byName[r.name] = r.transform;
        int moved = 0; var left = new List<string>();
        var game = Object.FindAnyObjectByType<A3FlightGame>(FindObjectsInactive.Include);
        foreach (var r in roots)
        {
            if (byName.ContainsValue(r.transform) || keep.Any(k => r.name.StartsWith(k))) continue;
            if (r.name == "A3 Flight Camera")
            {
                // left-overs of running the setup tool more than once: switched off, and nothing uses them
                if (game && game.flightCam && game.flightCam.gameObject != r) { Undo.DestroyObjectImmediate(r); moved++; }
                continue;
            }
            // the longest matching start wins ("StreetLight" the script holder, "Street Light" the lamp post)
            string best = null; int len = 0;
            foreach (var (folder, starts) in folders) foreach (var s in starts) if (s.Length > len && r.name.StartsWith(s, System.StringComparison.Ordinal)) { best = folder; len = s.Length; }
            if (best == null) { left.Add(r.name); continue; }
            if (!byName.TryGetValue(best, out var t)) { var g = new GameObject(best); Undo.RegisterCreatedObjectUndo(g, "Tidy"); byName[best] = t = g.transform; }
            Undo.SetTransformParent(r.transform, t, "Tidy"); moved++;
        }
        // folders first, in the order of the list above
        int k2 = 0; foreach (var r in scene.GetRootGameObjects().Where(o => keep.Any(k => o.name.StartsWith(k))).ToList()) r.transform.SetSiblingIndex(k2++);
        foreach (var (folder, _) in folders) if (byName.TryGetValue(folder, out var t)) t.SetSiblingIndex(k2++);
        // V already raises the flaps, so the engine sound button moves to U
        foreach (var m in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include))
            if (m && m.GetType().Name == "PlaneSoundButton") { var so = new SerializedObject(m); var p = so.FindProperty("key"); if (p != null && p.intValue == (int)UnityEngine.InputSystem.Key.V) { p.intValue = (int)UnityEngine.InputSystem.Key.U; so.ApplyModifiedProperties(); } }
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        Debug.Log($"[A3] tidy: {moved} objects sorted, {scene.rootCount} at the top level now. Not sorted: {(left.Count == 0 ? "none" : string.Join(", ", left))}");
    }
}
