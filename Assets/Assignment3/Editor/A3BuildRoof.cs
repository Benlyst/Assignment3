using System.Collections.Generic;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

// The training centre's roof is 530 tile panels of 80,640 triangles, 820 MB in total. A3Optimizer swaps them for a light panel when
// the game starts, but a build would still carry and load the heavy ones. So builds get the light panel straight away.
// Only the copy of the scene inside the build changes, not the project.
class A3BuildRoof : IProcessSceneWithReport
{
    public int callbackOrder => 0;
    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (report == null) return;                       // pressing Play: A3Optimizer does it
        if (report.summary.platform == UnityEditor.BuildTarget.Android) DropGrass(scene);
        var go = Resources.Load<GameObject>("A3Opt/RoofTilePanel_Low"); var low = go ? go.GetComponentInChildren<MeshFilter>().sharedMesh : null; if (!low) return;
        var seen = new HashSet<Vector3Int>(); int n = 0, doubles = 0;
        foreach (var root in scene.GetRootGameObjects())
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh || mf.sharedMesh.vertexCount != 40392 || !mf.name.StartsWith("Roof")) continue;
                var heavy = mf.sharedMesh; mf.sharedMesh = low; n++;
                foreach (var c in mf.GetComponents<MeshCollider>()) if (c.sharedMesh == heavy) c.sharedMesh = low;
                var p = mf.transform.position; var e = mf.transform.eulerAngles;
                if (!seen.Add(new Vector3Int(Mathf.RoundToInt(p.x * 50f), Mathf.RoundToInt(p.y * 50f), Mathf.RoundToInt(p.z * 50f) * 7 + Mathf.RoundToInt(e.x) * 131 + Mathf.RoundToInt(e.y))))
                { var r = mf.GetComponent<Renderer>(); if (r) r.enabled = false; doubles++; }
            }
        Debug.Log($"[A3] build: {n} roof panels swapped for the light one, {doubles} doubles hidden");
    }

    // The Quest never shows the 21,000 tufts of grass on the road's middle strip (A3Quest switches them off), but it still had to
    // load every one of them before the first picture, which can freeze the start. So they stay out of the headset build.
    static void DropGrass(Scene scene)
    {
        var fields = new List<GameObject>(); int tufts = 0;
        foreach (var root in scene.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == "Grass" && t.childCount > 0 && t.parent && t.parent.name.StartsWith("Middle Road Tree")) fields.Add(t.gameObject);
        foreach (var g in fields) if (g) { tufts += g.GetComponentsInChildren<MeshFilter>(true).Length; Object.DestroyImmediate(g); }
        Debug.Log($"[A3] build: {tufts} grass tufts left out of the headset build");
    }
}
