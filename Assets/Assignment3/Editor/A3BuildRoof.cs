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
}
