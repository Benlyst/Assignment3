using A3;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Tools > Assignment 3 > Add R44 Helicopter to Scene
// Puts the flyable R44 (Helicopter_R44_A3.fbx) into the open scene: on a helipad if the scene has one,
// otherwise on the apron next to the Cessna. Running it again replaces the old copy.
public static class A3HeliSetup
{
    const string ModelPath = "Assets/Adrian_Single_Models/Helicopter_R44_A3/Helicopter_R44_A3.fbx";
    const string GlassMatPath = "Assets/Assignment3/Materials/R44_Glass.mat";
    const string InstMatPath = "Assets/Assignment3/Materials/R44_Instruments.mat";
    const string AtlasPath = "Assets/Adrian_Single_Models/Helicopter_R44_A3/R44_instruments_atlas.png";
    const string RootName = "R44 Helicopter";
    const float HeliScale = 3.0f;          // world is 2.4x real size; the Cessna is shown at 3.6x
    const int GlassLayer = 30;             // same layer A3Look uses for the Cessna's windows

    [MenuItem("Tools/Assignment 3/Add R44 Helicopter to Scene")]
    public static void Add()
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (!src) { Debug.LogError("A3: model not found at " + ModelPath); return; }
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include))
            if (t && t.parent == null && t.name == RootName) Object.DestroyImmediate(t.gameObject);

        var root = new GameObject(RootName);
        var model = (GameObject)PrefabUtility.InstantiatePrefab(src);
        model.transform.SetParent(root.transform, false);

        // nose on +Z, skids on y = 0
        var fus = Local(root.transform, model.transform, "Fuselage");
        var tail = Local(root.transform, model.transform, "Tail_Boom");
        var dir = fus.center - tail.center; dir.y = 0;
        if (dir.sqrMagnitude > 1e-4f)
            model.transform.localRotation = Quaternion.FromToRotation(dir.normalized, Vector3.forward) * model.transform.localRotation;
        var skids = Local(root.transform, model.transform, "Skids");
        var mastC = Local(root.transform, model.transform, "Main_Rotor").center;
        model.transform.localPosition -= new Vector3(mastC.x, skids.min.y, 0f);

        // colliders (model units; the root scale makes them world size)
        fus = Local(root.transform, model.transform, "Fuselage");
        skids = Local(root.transform, model.transform, "Skids");
        tail = Local(root.transform, model.transform, "Tail_Boom");
        Box(root, fus.center, fus.size * 0.96f);
        for (int s = -1; s <= 1; s += 2)
            Box(root, new Vector3(s * (skids.extents.x - 0.06f), skids.min.y + 0.06f, skids.center.z), new Vector3(0.12f, 0.12f, skids.size.z));
        Box(root, tail.center, new Vector3(0.3f, 0.3f, tail.size.z));

        // tinted, see-through windows (hidden from inside like the Cessna's, so the view stays clear)
        var win = Find(model.transform, "Windows");
        if (win)
        {
            win.gameObject.layer = GlassLayer;
            var r = win.GetComponent<Renderer>();
            if (r) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (r) { var m = GlassMat(); var mats = r.sharedMaterials; for (int i = 0; i < mats.Length; i++) mats[i] = m; r.sharedMaterials = mats; }
        }

        // instrument faces: lit atlas texture with a little glow so the gauges read at dusk/night
        var inst = InstrumentsMat();
        if (inst)
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials; bool ch = false;
                for (int i = 0; i < mats.Length; i++) if (mats[i] && mats[i].name.StartsWith("Instruments")) { mats[i] = inst; ch = true; }
                if (ch) r.sharedMaterials = mats;
            }

        // paint: black & yellow livery texture, solid paints and the rivet / bolt metal
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.sharedMaterials; bool ch = false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (!mats[i]) continue;
                var pm = PaintMat(mats[i].name);
                if (pm) { mats[i] = pm; ch = true; }
            }
            if (ch) r.sharedMaterials = mats;
        }

        var rb = root.AddComponent<Rigidbody>();
        rb.mass = 1100f; rb.isKinematic = true;
        var heli = root.AddComponent<R44Flight>();
        heli.game = Object.FindAnyObjectByType<A3FlightGame>();
        heli.model = model.transform;
        root.transform.localScale = Vector3.one * HeliScale;

        // where to park it
        Vector3 pos; float heading = 0f;
        var pad = FindHelipad();
        if (pad)
        {
            var b = WorldBounds(pad); pos = new Vector3(b.center.x, b.max.y + 0.05f, b.center.z);
            heading = pad.transform.eulerAngles.y;
        }
        else if (heli.game && heli.game.plane)
        {
            var p = heli.game.plane.transform; heading = p.eulerAngles.y;
            pos = p.position + p.right * 75f - p.forward * 10f;
            pos.y = A3Options.SurfaceY(pos.x, pos.z, null, p.position.y) + 0.05f;
        }
        else pos = Vector3.zero;
        root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0, heading, 0));

        Selection.activeGameObject = root;
        EditorSceneManager.MarkSceneDirty(root.scene);
        EditorSceneManager.SaveScene(root.scene);
        Debug.Log($"A3: R44 helicopter added at {pos} ({(pad ? "helipad " + pad.name : "apron next to the Cessna")}). Walk up to it and press E.");
    }

    static R44Flight Heli() => Object.FindAnyObjectByType<R44Flight>();
    [MenuItem("Tools/Assignment 3/R44 Test - Board and Spin Up (Play mode)")] static void TB() { if (Application.isPlaying && Heli()) Heli().TestBoard(true); }
    [MenuItem("Tools/Assignment 3/R44 Test - Takeoff Cutscene (Play mode)")] static void TCut() { if (Application.isPlaying && Heli()) Heli().TestBoard(false); }
    [MenuItem("Tools/Assignment 3/R44 Test - Hover Collective (Play mode)")] static void TH() { if (Application.isPlaying && Heli()) Heli().TestCollective(0.64f); }
    [MenuItem("Tools/Assignment 3/R44 Test - Climb (Play mode)")] static void TC() { if (Application.isPlaying && Heli()) Heli().TestCollective(0.8f); }
    [MenuItem("Tools/Assignment 3/R44 Test - Forward (Play mode)")] static void TF() { if (Application.isPlaying && Heli()) Heli().TestStick(0f, 0.8f); }
    [MenuItem("Tools/Assignment 3/R44 Test - Chase Camera (Play mode)")] static void TCh() { if (Application.isPlaying && Heli()) Heli().TestChase(true); }
    [MenuItem("Tools/Assignment 3/R44 Test - Cockpit Camera (Play mode)")] static void TCo() { if (Application.isPlaying && Heli()) Heli().TestChase(false); }

    static GameObject FindHelipad()
    {
        GameObject best = null; float bestArea = 0f;
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude))
        {
            if (!t.name.ToLower().Contains("helipad") || t.name == RootName) continue;
            if (t.GetComponentsInChildren<Renderer>().Length == 0) continue;
            var b = WorldBounds(t.gameObject); float area = b.size.x * b.size.z;
            if (area > bestArea) { bestArea = area; best = t.gameObject; }
        }
        return best;
    }

    static Bounds WorldBounds(GameObject g)
    {
        var rs = g.GetComponentsInChildren<Renderer>(); var b = rs.Length > 0 ? rs[0].bounds : new Bounds(g.transform.position, Vector3.zero);
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    static Transform Find(Transform r, string n)
    {
        foreach (var t in r.GetComponentsInChildren<Transform>(true)) if (t.name == n) return t;
        return null;
    }

    // bounds of a named part in the root's local space
    static Bounds Local(Transform root, Transform model, string part)
    {
        var t = Find(model, part); var mf = t ? t.GetComponent<MeshFilter>() : null;
        if (!mf || !mf.sharedMesh) return new Bounds(Vector3.zero, Vector3.one);
        var mb = mf.sharedMesh.bounds; bool first = true; var b = new Bounds();
        for (int i = 0; i < 8; i++)
        {
            var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            var p = root.InverseTransformPoint(t.TransformPoint(c));
            if (first) { b = new Bounds(p, Vector3.zero); first = false; } else b.Encapsulate(p);
        }
        return b;
    }

    static void Box(GameObject g, Vector3 c, Vector3 s) { var bc = g.AddComponent<BoxCollider>(); bc.center = c; bc.size = s; }

    static Material InstrumentsMat()
    {
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
        if (!tex) { Debug.LogWarning("A3: instrument atlas missing at " + AtlasPath); return null; }
        var m = AssetDatabase.LoadAssetAtPath<Material>(InstMatPath);
        bool create = !m;
        if (create) m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "R44_Instruments" };
        m.SetTexture("_BaseMap", tex); m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_Smoothness", 0.55f); m.SetFloat("_Metallic", 0f);
        m.SetTexture("_EmissionMap", tex); m.SetColor("_EmissionColor", new Color(0.35f, 0.35f, 0.35f));
        m.EnableKeyword("_EMISSION"); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        if (create) { System.IO.Directory.CreateDirectory("Assets/Assignment3/Materials"); AssetDatabase.CreateAsset(m, InstMatPath); }
        else EditorUtility.SetDirty(m);
        return m;
    }

    const string LiveryPath = "Assets/Adrian_Single_Models/Helicopter_R44_A3/R44_livery.png";
    static Material PaintMat(string fbxName)
    {
        string n = fbxName.Replace(" (Instance)", "");
        Color c; float smooth, metal = 0f; Texture2D tex = null;
        switch (n)
        {
            case "Livery":
                var ti = AssetImporter.GetAtPath(LiveryPath) as TextureImporter;
                if (ti && ti.maxTextureSize < 4096) { ti.maxTextureSize = 4096; ti.sRGBTexture = true; ti.SaveAndReimport(); }
                tex = AssetDatabase.LoadAssetAtPath<Texture2D>(LiveryPath);
                if (!tex) { Debug.LogWarning("A3: livery texture missing at " + LiveryPath); return null; }
                c = Color.white; smooth = 0.80f; break;
            case "Paint_Yellow": c = new Color(0.98f, 0.81f, 0.07f); smooth = 0.80f; break;   // sRGB, matches the livery yellow
            case "Paint_Black": c = new Color(0.035f, 0.035f, 0.04f); smooth = 0.84f; break;
            case "Fastener": c = new Color(0.62f, 0.62f, 0.64f); smooth = 0.62f; metal = 0.85f; break;
            default: return null;
        }
        string path = "Assets/Assignment3/Materials/R44_" + n + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool create = !m;
        if (create) m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "R44_" + n };
        m.SetColor("_BaseColor", c); m.SetTexture("_BaseMap", tex);
        m.SetFloat("_Smoothness", smooth); m.SetFloat("_Metallic", metal);
        if (create) { System.IO.Directory.CreateDirectory("Assets/Assignment3/Materials"); AssetDatabase.CreateAsset(m, path); }
        else EditorUtility.SetDirty(m);
        return m;
    }

    static Material GlassMat()
    {
        var m = AssetDatabase.LoadAssetAtPath<Material>(GlassMatPath);
        if (m) return m;
        m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "R44_Glass" };
        m.SetFloat("_Surface", 1f); m.SetFloat("_Blend", 0f); m.SetFloat("_ZWrite", 0f);
        m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        m.SetFloat("_Smoothness", 0.93f); m.SetFloat("_Cull", 0f);
        m.SetColor("_BaseColor", new Color(0.10f, 0.14f, 0.18f, 0.32f));
        m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); m.renderQueue = 3000;
        System.IO.Directory.CreateDirectory("Assets/Assignment3/Materials");
        AssetDatabase.CreateAsset(m, GlassMatPath);
        return m;
    }
}
