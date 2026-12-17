using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace A3
{
    // Tools > Assignment 3 > Culling Benchmark (Play mode): freezes time where you are, then renders the same view with
    // each culling technique switched off in turn (and everything off / everything on + adaptive), 45 warm-up frames and
    // 150 measured frames per run. Results: Assignment2/_Removed from Unity project/a3_culling_benchmark.csv (one row per
    // run, appended) and a3_culling_benchmark.txt (readable summary of the last benchmark).
    static class A3CullingBenchmark
    {
        class Config { public string name; public Action<AdaptiveCulling> apply; public int warmup = Warmup; }
        class Result
        {
            public string name; public List<float> ms = new List<float>(); public double tris, verts, draws, setpass, shadow;
            public double wTotal, wFrustum, wOccl, wSmall, wLod0, wLod1, wShadowOnly, wDraws, wCpu, sHidden, gpuMs; public int gpuN; public float quality, target;
        }

        static readonly Config[] configs =
        {
            new Config { name = "all on (fixed quality 1)",   apply = a => Set(a, true, true, true, true, false, true) },
            new Config { name = "no BVH frustum culling",     apply = a => Set(a, false, true, true, true, false, true) },
            new Config { name = "no terrain occlusion",       apply = a => Set(a, true, false, true, true, false, true) },
            new Config { name = "no screen-size culling",     apply = a => Set(a, true, true, false, true, false, true) },
            new Config { name = "no screen-space LOD",        apply = a => Set(a, true, true, true, false, false, true) },
            new Config { name = "no GPU occlusion (Hi-Z)",    apply = a => Set(a, true, true, true, true, false, false) },
            new Config { name = "everything off",             apply = a => Set(a, false, false, false, false, false, false) },
            // the controller is given a target 30% above what "all on" reached, so you can see what it gives up to get there
            new Config { name = "all on + adaptive",          apply = a => { Set(a, true, true, true, true, true, true); a.quality = 1f; a.targetFps = AdaptiveTarget(); }, warmup = 500 },
        };

        static void Set(AdaptiveCulling a, bool fr, bool occ, bool size, bool lod, bool adaptive, bool gpu)
        {
            a.frustum = fr; a.terrainOcclusion = occ; a.sizeCulling = size; a.screenSpaceLod = lod; a.adaptive = adaptive; a.freeze = false;
            if (!adaptive) a.quality = 1f;
            a.GpuOcclusion = gpu;
        }

        const int Warmup = 45, Measure = 150;
        static int step, frames, lastFrame;
        static List<Result> results;
        static AdaptiveCulling ac;
        static float savedScale; static bool[] savedFlags; static bool savedGpu; static float savedQuality;
        static string label; static float savedTarget;
        static float AdaptiveTarget() => results != null && results.Count > 0 ? Mathf.Round(1000f / results[0].ms.Average() * 1.3f) : 120f;

        [MenuItem("Tools/Assignment 3/Culling Benchmark (Play mode)")]
        static void Run()
        {
            if (!Application.isPlaying) { Debug.LogWarning("[A3] Press Play first, fly to the view you want to test."); return; }
            ac = UnityEngine.Object.FindFirstObjectByType<AdaptiveCulling>();
            if (!ac) { Debug.LogWarning("[A3] No AdaptiveCulling in the scene."); return; }
            if (results != null) { Debug.LogWarning("[A3] A benchmark is already running."); return; }
            savedFlags = new[] { ac.frustum, ac.terrainOcclusion, ac.sizeCulling, ac.screenSpaceLod, ac.adaptive, ac.freeze };
            savedGpu = ac.GpuOcclusion; savedQuality = ac.quality; savedTarget = ac.targetFps;
            savedScale = Time.timeScale; Time.timeScale = 0f;      // freeze the plane, cars and clouds: same view every run
            var camT = Camera.main ? Camera.main.transform : null;
            label = camT ? $"cam ({camT.position.x:0},{camT.position.y:0},{camT.position.z:0})" : "no camera";
            results = new List<Result>(); step = 0; frames = 0; lastFrame = Time.frameCount;
            configs[0].apply(ac);
            ac.showOverlay = false;
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
            Debug.Log($"[A3] culling benchmark started at {label} ({configs.Length} runs)");
        }

        static void Tick()
        {
            if (!Application.isPlaying || !ac) { Stop(false); return; }
            if (Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            frames++;
            if (frames <= configs[step].warmup) return;
            if (results.Count <= step) results.Add(new Result { name = configs[step].name });
            var r = results[step];
            r.ms.Add(Time.unscaledDeltaTime * 1000f);
            r.tris += Stat("triangles"); r.verts += Stat("vertices"); r.draws += Stat("drawCalls"); r.setpass += Stat("setPassCalls"); r.shadow += Stat("shadowCasters");
            var w = ac.world;
            r.wTotal += w.total; r.wFrustum += w.frustum; r.wOccl += w.occluded; r.wSmall += w.small; r.wLod0 += w.lod0; r.wLod1 += w.lod1;
            r.wShadowOnly += w.shadowOnly; r.wDraws += w.drawCalls; r.wCpu += w.cpuMs; r.sHidden += ac.staticHidden;
            FrameTimingManager.CaptureFrameTimings();
            var ft = new FrameTiming[1];
            if (FrameTimingManager.GetLatestTimings(1, ft) > 0 && ft[0].gpuFrameTime > 0) { r.gpuMs += ft[0].gpuFrameTime; r.gpuN++; }
            if (frames < configs[step].warmup + Measure) return;
            r.quality = ac.quality; r.target = ac.targetFps;
            step++; frames = 0;
            if (step >= configs.Length) { Stop(true); return; }
            configs[step].apply(ac);
        }

        static void Stop(bool write)
        {
            EditorApplication.update -= Tick;
            if (ac)
            {
                ac.frustum = savedFlags[0]; ac.terrainOcclusion = savedFlags[1]; ac.sizeCulling = savedFlags[2]; ac.screenSpaceLod = savedFlags[3];
                ac.adaptive = savedFlags[4]; ac.freeze = savedFlags[5]; ac.GpuOcclusion = savedGpu; ac.quality = savedQuality; ac.targetFps = savedTarget;
            }
            if (Application.isPlaying) Time.timeScale = savedScale;
            if (write && results != null) Write();
            results = null;
        }

        static double Stat(string name)
        {
            var t = typeof(Editor).Assembly.GetType("UnityEditor.UnityStats");
            var p = t?.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
            var v = p?.GetValue(null);
            return v == null ? 0 : Convert.ToDouble(v);
        }

        static void Write()
        {
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../../_Removed from Unity project"));
            string csv = System.IO.Path.Combine(dir, "a3_culling_benchmark.csv");
            bool header = !System.IO.File.Exists(csv);
            var sb = new StringBuilder();
            if (header) sb.AppendLine("time,view,config,frame_ms_avg,frame_ms_p95,fps,gpu_ms,triangles,vertices,draw_calls,setpass,shadow_casters,world_in_range,world_frustum_culled,world_occlusion_culled,world_size_culled,world_lod0,world_lod1,world_shadow_only,world_draw_calls,world_cull_cpu_ms,airport_hidden,quality");
            string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            foreach (var r in results)
            {
                int n = Mathf.Max(1, r.ms.Count);
                var sorted = r.ms.OrderBy(x => x).ToList();
                float avg = r.ms.Average(), p95 = sorted[Mathf.Min(sorted.Count - 1, (int)(sorted.Count * 0.95f))];
                sb.AppendLine(string.Join(",", now, $"\"{label}\"", $"\"{r.name}\"", avg.ToString("0.000"), p95.ToString("0.000"), (1000f / avg).ToString("0.0"),
                    r.gpuN > 0 ? (r.gpuMs / r.gpuN).ToString("0.000") : "", (r.tris / n).ToString("0"), (r.verts / n).ToString("0"), (r.draws / n).ToString("0"),
                    (r.setpass / n).ToString("0"), (r.shadow / n).ToString("0"), (r.wTotal / n).ToString("0"), (r.wFrustum / n).ToString("0"), (r.wOccl / n).ToString("0"),
                    (r.wSmall / n).ToString("0"), (r.wLod0 / n).ToString("0"), (r.wLod1 / n).ToString("0"), (r.wShadowOnly / n).ToString("0"), (r.wDraws / n).ToString("0"),
                    (r.wCpu / n).ToString("0.000"), (r.sHidden / n).ToString("0"), r.quality.ToString("0.00")));
            }
            System.IO.File.AppendAllText(csv, sb.ToString());

            // readable summary: each technique's effect = (run with it off) - (all on)
            var b = results[0]; float bms = b.ms.Average(); double btri = b.tris / b.ms.Count;
            var t = new StringBuilder($"[A3] culling benchmark {now}  {label}\n");
            t.AppendLine($"{"run",-28}{"ms",8}{"fps",8}{"Mtris",8}{"draws",8}{"shadow",8}   vs all-on");
            foreach (var r in results)
            {
                int n = r.ms.Count; float ms = r.ms.Average(); double tri = r.tris / n;
                string delta = r == b ? "" : $"{(ms - bms) / bms * 100f:+0;-0}% time, {(tri - btri) / Math.Max(1, btri) * 100:+0;-0}% tris";
                t.AppendLine($"{r.name,-28}{ms,8:0.00}{1000f / ms,8:0}{tri / 1e6,8:0.00}{r.draws / n,8:0}{r.shadow / n,8:0}   {delta}");
            }
            t.AppendLine($"world models in range {b.wTotal / b.ms.Count:0}: frustum -{b.wFrustum / b.ms.Count:0}, occlusion -{b.wOccl / b.ms.Count:0}, size -{b.wSmall / b.ms.Count:0}, LOD0 {b.wLod0 / b.ms.Count:0}, LOD1 {b.wLod1 / b.ms.Count:0}, shadow-only {b.wShadowOnly / b.ms.Count:0}; airport objects hidden {b.sHidden / b.ms.Count:0}");
            var ar = results[results.Count - 1];
            t.AppendLine($"adaptive run: target {ar.target:0} fps -> reached {1000f / ar.ms.Average():0} fps at quality {ar.quality:0.00}");
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "a3_culling_benchmark.txt"), t.ToString());
            Debug.Log(t.ToString());
        }
    }
}
