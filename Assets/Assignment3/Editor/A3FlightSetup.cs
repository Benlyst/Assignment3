using System.IO;
using A3;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Tools > Assignment 3 > Build Flight Test Scene
// Copies SampleScene to Assets/Scenes/A3_FlightTest.unity (only the first time) and wires up
// the desktop flight test in the copy: flyable Cessna, flight camera, cutscene and generated world.
// Running it again on the test scene just refreshes the setup. SampleScene itself is not changed.
public static class A3FlightSetup
{
    const string SrcScene = "Assets/Scenes/SampleScene.unity";
    const string TestScene = "Assets/Scenes/A3_FlightTest.unity";
    const string GenFolder = "Assets/Assignment3/Generated";
    const float PlaneScale = 2.4f;

    [MenuItem("Tools/Assignment 3/Build Flight Test Scene")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (!File.Exists(TestScene) && !AssetDatabase.CopyAsset(SrcScene, TestScene))
        {
            Debug.LogError("A3: could not copy " + SrcScene);
            return;
        }
        var scene = EditorSceneManager.OpenScene(TestScene, OpenSceneMode.Single);
        SetUpOpenScene();
        EditorSceneManager.SaveScene(scene);
        Debug.Log("A3: flight test scene ready: " + TestScene);
    }

    static void SetUpOpenScene()
    {
        // Remove earlier copies, including inactive ones (the flight camera starts switched off).
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include))
            if (t && t.parent == null && (t.name == "A3 Flight Game" || t.name == "A3 Flight Camera" || t.name == "A3 Runway Beam"))
                Object.DestroyImmediate(t.gameObject);

        var mat = EnsureWorldMaterial();

        // --- The flyable Cessna (the one in the hangar)
        GameObject plane = GameObject.Find("Cessna_172_A3 (Flyable)");
        if (!plane) plane = GameObject.Find("Cessna_172_A3 (2)");
        if (!plane)
            foreach (var r in EditorSceneManager.GetActiveScene().GetRootGameObjects())
                if (r.name.StartsWith("Cessna_172_A3")) { plane = r; break; }
        if (!plane) { Debug.LogError("A3: no Cessna_172_A3 in the scene"); return; }
        plane.name = "Cessna_172_A3 (Flyable)";
        plane.transform.localScale = Vector3.one * PlaneScale;      // uniform, so moving parts don't shear
        var pp = plane.transform.position; pp.y = 0.2f; plane.transform.position = pp;   // hangar floor
        var parts = GetOrAdd<CessnaParts>(plane);
        var oldFlight = plane.GetComponent<CessnaFlight>();
        if (oldFlight) Object.DestroyImmediate(oldFlight);      // re-add so tuning defaults are fresh
        var flight = plane.AddComponent<CessnaFlight>();
        var rb = plane.GetComponent<Rigidbody>(); rb.isKinematic = true;
        GetOrAdd<AudioSource>(plane).playOnAwake = false;
        var engine = GetOrAdd<EngineAudio>(plane); engine.parts = parts;

        // --- Player (Starter Assets third-person character)
        var playerRoot = GameObject.Find("NestedParentArmature_Unpack");
        Transform playerBody = playerRoot ? playerRoot.transform.Find("PlayerArmature") : null;

        // --- Flight camera (copies the look of the existing main camera)
        var camGo = new GameObject("A3 Flight Camera");
        var cam = camGo.AddComponent<Camera>();
        Camera main = null;
        foreach (var c in Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude))
            if (c.CompareTag("MainCamera")) { main = c; break; }
        if (main)
        {
            EditorUtility.CopySerialized(main, cam);
            var srcData = main.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            if (srcData)
            {
                var dstData = GetOrAdd<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>(camGo);
                EditorUtility.CopySerialized(srcData, dstData);
            }
        }
        cam.nearClipPlane = 0.15f; cam.farClipPlane = 5000f; cam.fieldOfView = 70f;
        camGo.AddComponent<AudioListener>();
        var fc = camGo.AddComponent<FlightCamera>();
        fc.plane = plane.transform;
        camGo.SetActive(false);

        // --- Game controller
        var game = new GameObject("A3 Flight Game");
        var g = game.AddComponent<A3FlightGame>();
        var cut = game.AddComponent<TakeoffCutscene>();
        var world = game.AddComponent<LowPolyWorld>();
        world.material = mat;
        world.enabled = false;
        g.plane = flight; g.parts = parts; g.flightCam = fc; g.cutscene = cut; g.world = world;
        g.playerRoot = playerRoot; g.playerBody = playerBody;

        // --- UI, weather, clouds, lights, instruments
        var ui = game.AddComponent<A3UI>(); ui.game = g;
        var weather = game.AddComponent<WeatherSystem>();
        var cloudGo = new GameObject("A3 Clouds"); cloudGo.transform.SetParent(game.transform, false);
        var clouds = cloudGo.AddComponent<CloudField>();
        clouds.material = LitMat("A3_Cloud", Color.white, true, 0f);
        clouds.focus = plane.transform;
        var lights = GetOrAdd<PlaneLights>(plane);
        lights.lampMaterial = LitMat("A3_Lamp", Color.white, true, 0.6f);
        var inst = GetOrAdd<A3Instruments>(plane); inst.flight = flight; inst.parts = parts;
        weather.flight = flight; weather.flightCam = fc; weather.world = world; weather.clouds = clouds;
        weather.rainMaterial = ParticleMat("A3_Rain", new Color(1f, 1f, 1f, 1f), true);
        weather.boltMaterial = UnlitMat("A3_Lightning", new Color(2.6f, 2.8f, 3.4f));
        g.ui = ui; g.weather = weather; g.clouds = clouds; g.lights = lights;
        g.beaconMaterial = ParticleMat("A3_RunwayBeam", new Color(0.35f, 0.85f, 1f, 0.22f), false);

        int added = AddSceneColliders();
        Debug.Log("A3: added " + added + " colliders to runways and buildings");
        EnableAdditionalLights();
        AssetDatabase.SaveAssets();

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        Selection.activeGameObject = game;
    }

    // Runways/aprons get mesh colliders so wheels roll on them; airport buildings become solid.
    static int AddSceneColliders()
    {
        string[] buildingRoots = { "Aircraft Training Center", "Building", "Office", "Fire Station", "Security Post", "Mechanic Station Properties" };
        int n = 0;
        foreach (var mr in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
        {
            var go = mr.gameObject;
            if (go.GetComponent<Collider>()) continue;
            var mf = go.GetComponent<MeshFilter>();
            if (!mf || !mf.sharedMesh) continue;
            string root = go.transform.root.name, name = go.name;
            bool road = (root == "Aircraft Road" && (name == "Aircraft Road" || name.StartsWith("Cube"))) ||
                        (root == "Aircraft Training Center" && (name == "Parking" || name == "Station Floor" || name == "Ground" || name == "Entrance Floor"));
            var b = mr.bounds;
            bool building = System.Array.IndexOf(buildingRoots, root) >= 0 && b.size.y > 2.5f && mf.sharedMesh.vertexCount < 60000;
            if (!road && !building) continue;
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            n++;
        }
        return n;
    }

    // The active URP asset had additional (point/spot) lights switched off; the plane's lights need them.
    static void EnableAdditionalLights()
    {
        var asset = GraphicsSettings.currentRenderPipeline;
        if (!asset) return;
        var so = new SerializedObject(asset);
        var mode = so.FindProperty("m_AdditionalLightsRenderingMode");
        var limit = so.FindProperty("m_AdditionalLightsPerObjectLimit");
        if (mode != null && mode.intValue == 0) mode.intValue = 1;     // per pixel
        if (limit != null && limit.intValue < 8) limit.intValue = 8;
        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(asset);
    }

    static Material SaveMat(string name, Material m)
    {
        string path = GenFolder + "/" + name + ".mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing) { existing.shader = m.shader; existing.CopyPropertiesFromMaterial(m); existing.shaderKeywords = m.shaderKeywords; existing.renderQueue = m.renderQueue; EditorUtility.SetDirty(existing); return existing; }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static Material LitMat(string name, Color c, bool emission, float smooth)
    {
        var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", smooth);
        if (emission) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
        return SaveMat(name, m);
    }

    static Material UnlitMat(string name, Color c)
    {
        var m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        m.SetColor("_BaseColor", c);
        return SaveMat(name, m);
    }

    // Copy of URP's default particle material (alpha blended, uses vertex/particle colour).
    static Material ParticleMat(string name, Color c, bool keepTexture)
    {
        var urp = GraphicsSettings.currentRenderPipeline;
        var src = urp ? urp.defaultParticleMaterial : null;
        var m = src ? new Material(src) : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
        if (!keepTexture && m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", null);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        return SaveMat(name, m);
    }

    static T GetOrAdd<T>(GameObject go) where T : Component
    {
        var c = go.GetComponent<T>();
        return c ? c : go.AddComponent<T>();
    }

    // Palette texture + one URP Lit material for the generated world.
    static Material EnsureWorldMaterial()
    {
        Directory.CreateDirectory(GenFolder);
        string texPath = GenFolder + "/A3_Palette.png", emPath = GenFolder + "/A3_PaletteEmission.png", matPath = GenFolder + "/A3_LowPolyWorld.mat";

        var tex = new Texture2D(A3Palette.Size, A3Palette.Size, TextureFormat.RGBA32, false);
        var em = new Texture2D(A3Palette.Size, A3Palette.Size, TextureFormat.RGBA32, false);
        for (int i = 0; i < A3Palette.Size * A3Palette.Size; i++)
        {
            var c = i < A3Palette.Colors.Length ? A3Palette.Colors[i] : new Color(0.5f, 0.5f, 0.5f);
            tex.SetPixel(i % A3Palette.Size, i / A3Palette.Size, c);
            em.SetPixel(i % A3Palette.Size, i / A3Palette.Size, i == A3Palette.WindowLit ? c : Color.black);
        }
        File.WriteAllBytes(texPath, tex.EncodeToPNG());
        File.WriteAllBytes(emPath, em.EncodeToPNG());
        Object.DestroyImmediate(tex); Object.DestroyImmediate(em);
        foreach (var p in new[] { texPath, emPath })
        {
            AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
            var ti = (TextureImporter)AssetImporter.GetAtPath(p);
            ti.filterMode = FilterMode.Point; ti.mipmapEnabled = false; ti.wrapMode = TextureWrapMode.Clamp;
            ti.textureCompression = TextureImporterCompression.Uncompressed; ti.npotScale = TextureImporterNPOTScale.None;
            ti.SaveAndReimport();
        }

        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (!mat)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, matPath);
        }
        mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
        mat.SetColor("_BaseColor", Color.white);
        mat.SetFloat("_Smoothness", 0.12f);
        mat.SetFloat("_Metallic", 0f);
        mat.SetTexture("_EmissionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(emPath));
        mat.SetColor("_EmissionColor", Color.white * 1.6f);
        mat.EnableKeyword("_EMISSION");
        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();
        return mat;
    }
}
