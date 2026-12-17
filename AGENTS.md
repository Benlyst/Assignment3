# AGENTS.md — Assignment 3 – VR Cessna flight sim (Unity 6.6, URP, Apple Silicon Mac)

Read this first. It is the handoff for Claude Code (orchestrator) and Codex (worker). AGENTS.md has the same content for Codex.

## Rules
- NEVER git commit or push. Adrian does all commits and pushes himself.
- Never edit scripts while Unity is in Play mode (stop Play first, then edit, then let Unity recompile).
- Don't delete project files; move unwanted ones to `../_Removed from Unity project/`.
- Keep changes inside `Assets/Assignment3/` unless a task says otherwise. Namespace `A3`.
- After C# changes, check `Logs/Editor.log` for `error CS` before calling a task done.

## Where things are
- Scene: `Assets/Scenes/A3_FlightTest.unity`. Test tools: Unity menu **Tools > Assignment 3** (Quick Board Plane, Quick Start On Runway, Quick Move Plane Over Countryside, Quick Toggle Cockpit - Chase Camera, Quick Time: Day/Night, Log Performance Stats, Culling Benchmark, Game View: Sharp).
- Scripts: `Assets/Assignment3/Scripts` — A3FlightGame (setup), CessnaFlight (physics, colliders), CessnaParts (control surfaces, propeller, blur), PlaneLights, A3UI + UIKit (HUD, Barlow fonts, glass), LowPolyWorld (procedural terrain, trees, roads, cars, culling), AdaptiveCulling (FYP-style adaptive culling, overlay key `), A3Optimizer, A3GlassBlur.
- Editor tools: `Assets/Assignment3/Editor` (A3Graphics, A3CullingBenchmark, A3GameViewTools).
- Shaders: `Assets/Assignment3/Shaders/A3Terrain*`, `Assets/Assignment3/Resources/A3Shaders/`.
- Plane model: `Assets/Adrian_Single_Models/Cessna_A3/Cessna_172_A3.fbx` (v12 in project). Source .blend files in `../Single Models/`. Plane-local Unity coords = Blender world (x, z, y).
- v13 (bigger propeller 2.09 m, blades 25% wider, yellow 10 cm tips) is ready but NOT yet in the project: copy `../Single Models/Cessna_A3_v13.blend` / the v13 FBX in, then check the prop blur radius in CessnaParts matches.

## To-do, in priority order
1. **Lighting / golden hour / sun** — lower exposure, ACES tonemapping, ~half ambient/sky light, low warm sun with visible disc + glow, bloom (high threshold), horizon haze colour matched to sky (warm toward sun, cool away), colour grading (cool shadows, warm highlights, vignette). Proper dusk/night gradient band. It currently looks washed out and too bright.
2. **Chase camera** — closer (~0.6 wingspan behind tail, ~0.25 above), FOV 65–70, rolls ~70% with bank with lag, aim slightly ahead so the plane sits in lower-middle of frame. Small speed FOV widening, subtle shake in turbulence/runway.
3. **Propeller** — install v13; replace blur trail with "camera" look: drawn blade slows to ~60–120°/s at high RPM (slow drift), plus 3–4 trailing ghost blades (alpha .45/.28/.16/.08, gap 4–14° by RPM), faint disc.
4. **Windows** — dark smoky tint from outside (~75–80% opacity, glossy, fresnel sky reflections); cockpit camera must not render the tinted outer glass (layer + culling mask) so the view out stays clear.
5. **Trees performance** — tree shadows only within ~60–80 m (use LOD1 for shadow), cap LOD0 trees (~120 nearest), billboard/impostor trees beyond ~250 m, cheaper leaves; let AdaptiveCulling cut tree detail/shadows first.
6. **Predictive streaming** — load centre = predicted position ~3 s ahead (follow turn rate), build queue sorted by time-to-arrival, unload behind early.
7. **Horizon** — low-detail terrain ring to 15–20 km with distant mountains, forest areas tinted dark green on terrain, fog/haze matched to sky (removes dark band at the world edge).
8. **Flight feel** — gusts, low-speed wobble, ground-effect float, camera lag.
9. **Roads** — network between towns via pathfinding over heightmap (slope cost, avoid water, short bridges), flatten ground under roads, houses along roads.
10. **Terrain textures** — when Adrian imports Poly Haven/ambientCG sets (grass, dry grass, ploughed field, forest floor, rock cliff, gravel), wire them into A3Terrain + macro colour variation per field.
11. **Grass** — instanced, only within ~120–150 m, only on grass ground, wind sway, thinned by AdaptiveCulling.
12. **VR (the actual assignment)** — world-space HUD on the dashboard, XR ray menu, grab yoke/throttle, cockpit view default, fades not cuts; Quest preset (no SSAO/glass blur, 1 shadow cascade, foveated rendering, simpler terrain shader, merged airport meshes, smaller training-centre textures).
13. **Sound** — partner is making loops (engine idle, high RPM, wind); hook pitch/volume to RPM and airspeed.

## Facts
- Performance on M5 Pro: airport ~296 fps, farmland 180–245, dense forest ~135, drops when low over forest.
- Game view: keep "Low Resolution Aspect Ratios" OFF (Tools > Assignment 3 > Game View: Sharp), otherwise everything looks blurry on Retina.
- Suimono water is Built-in RP only — does not work in URP.
