using System.Collections;
using UnityEditor;
using UnityEngine;

namespace A3
{
    // Repeatable Play mode comparison. Two passes through the same forest after streaming warms up.
    static class A3ForestPass
    {
        [MenuItem("Tools/Assignment 3/Forest visual check (Play mode from walking)")]
        static void Run()
        {
            var game = Object.FindAnyObjectByType<A3FlightGame>();
            if (!Application.isPlaying || !game || game.CurrentState != A3FlightGame.State.Walking || !game.world) return;
            if (!game.world.FindForest(new Vector3(-2600,260,400), out var forest)) return;
            game.BeginBoarding();
            game.StartCoroutine(Measure(game, forest));
        }

        // Inspect generated blades at walking height after the benchmark has paused.
        [MenuItem("Tools/Assignment 3/Inspect meadow (paused forest pass)")]
        static void InspectMeadow()
        {
            var game = Object.FindAnyObjectByType<A3FlightGame>();
            if (!Application.isPlaying || !EditorApplication.isPaused || !game || !game.world ||
                game.CurrentState != A3FlightGame.State.Flying || game.flightCam.Cam.stereoEnabled) return;
            var world = game.world;
            var origin = game.plane.transform.position;
            int best = 0;
            Vector3 eye = default;
            for (int x = -88; x <= 88; x += 8)
            for (int z = -88; z <= 88; z += 8)
            {
                var p = origin + new Vector3(x, 0, z);
                if (!world.GrassAt(p.x,p.z,out float y)) continue;
                int score = 0;
                for (int i = -2; i <= 2; i++)
                for (int j = 1; j <= 6; j++)
                    if (world.GrassAt(p.x + i*3, p.z + j*3, out float h) && Mathf.Abs(h-y) < 2) score++;
                if (score <= best) continue;
                best = score;
                eye = new Vector3(p.x, y + 2.8f, p.z);
            }
            if (best == 0) { Debug.LogWarning("[A3] No nearby grass sample"); return; }
            game.flightCam.mode = FlightCamera.Mode.Cinematic;
            game.flightCam.transform.SetPositionAndRotation(eye, Quaternion.Euler(14, 0, 0));
            Debug.Log($"[A3] Meadow view {eye}, {best}/30 grass samples, scale {AdaptiveCulling.Instance?.GrassScale}");
            EditorApplication.delayCall += () =>
            {
                if (world && Application.isPlaying) Debug.Log($"[A3] Meadow visible tufts {world.VisibleGrassTufts}");
            };
            EditorApplication.Step();
        }

        static IEnumerator Measure(A3FlightGame game, Vector3 forest)
        {
            while (game.CurrentState == A3FlightGame.State.Boarding) yield return null;
            if (game.CurrentState != A3FlightGame.State.Setup) yield break;
            yield return new WaitForSeconds(1f);
            var old = A3Options.takeoff;
            A3Options.takeoff = TakeoffMode.ManualRunway;
            game.StartFlightFromMenu();
            A3Options.takeoff = old;
            while (game.CurrentState == A3FlightGame.State.Respawning) yield return null;
            if (game.CurrentState != A3FlightGame.State.Flying) yield break;
            var cam = game.flightCam;
            cam.mode = FlightCamera.Mode.Chase;
            var start = forest + new Vector3(270, 145, 0);
            var prop = game.parts.Find("Propeller");
            if (prop)
                Debug.Log($"[ForestPass] hub {prop.localPosition} rot {prop.localEulerAngles} mesh {prop.GetComponent<MeshFilter>()?.sharedMesh.bounds} scale {prop.localScale}");
            var samples = new float[4096];
            for (int pass = 0; pass < 3; pass++)
            {
                game.plane.PlaceInFlight(start,270f,90f);
                cam.SnapChase();
                yield return new WaitForSeconds(1f);
                int count = 0, peakTrees = 0, peakTufts = 0;
                double duration = 0;
                while (duration < 4 && count < samples.Length)
                {
                    yield return null;
                    if (game.CurrentState != A3FlightGame.State.Flying) yield break;
                    peakTrees = Mathf.Max(peakTrees, game.world.DetailedTrees);
                    peakTufts = Mathf.Max(peakTufts, game.world.VisibleGrassTufts);
                    samples[count++] = Time.unscaledDeltaTime * 1000;
                    duration += Time.unscaledDeltaTime;
                }
                System.Array.Sort(samples, 0, count);
                Debug.Log($"[ForestPass] pass {pass} (0 warmup) {Screen.width}x{Screen.height} {count/duration:F1} fps, median {samples[count/2]:F2} ms, p95 {samples[count*95/100]:F2} ms, end {game.plane.transform.position}, {game.world.StatInstances} instances, peak {peakTrees} detailed trees, {peakTufts} tufts");
            }
            // Hold an exterior front-quarter view to inspect blade blur and wakes. Resume with Play/Pause.
            cam.lookYaw = 136f;
            cam.lookPitch = -12f;
            yield return new WaitForEndOfFrame();
            EditorApplication.isPaused = true;
        }
    }
}
