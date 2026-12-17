# A3 progress notes (orchestrator log)
NOTE: Unity had not recompiled when these were written (Assembly-CSharp.dll older than edits, no new compile in Logs/Editor.log), so `error CS` checks are inconclusive. Stop Play, refocus Unity, then check the Console.

## 1. Lighting (done)
Changed: WeatherSystem.cs (duskK, golden-hour sun, Procedural skybox for Day/Dusk, sky-matched fog, lower ambient), A3Look.cs (lower exposure, bloom threshold 1.6, vignette, per-time exposure/WB).
Test: Tools > Assignment 3 > Quick Time Day/Night and Dusk in options; check less washed-out look, visible sun disc, fog colour = horizon colour.

## 2. Chase camera (done)
Changed: FlightCamera.cs (closer chase 0.6/0.25 wingspan, FOV 67 +6 with speed, 70% lagged bank roll, look-ahead aim, runway shake).
Test: Tools > Assignment 3 > Quick Toggle Cockpit - Chase Camera; bank hard, take off, fly in rain. Tunables: behindTail, chaseHeight, aimAhead, bankFollow, bankLagSeconds.

## 3. Propeller (done; v13 model installed)
Changed: CessnaParts.cs (slow-drift blade 300->90 deg/s, 4 trailing ghost blades alpha .45/.28/.16/.08, gap 4-14 deg, faint disc); Cessna_172_A3.fbx overwritten with v13 (old v12 backed up in ../_Removed from Unity project/).
Test: start engine, throttle idle -> full; check prop size/yellow tips, ghost look from chase and cockpit. Tunables: propIdleDegPerSec, propDriftDegPerSec, propGhostGap, propGhostAlpha, propDiscAlpha. Unity must reimport the FBX.

## 4. Windows (done)
Changed: A3Look.cs, FlightCamera.cs, new Resources/A3Shaders/A3PlaneGlass.shader (smoky 78% glass, fresnel reflections, layer 30, hidden from cockpit camera).
Test: chase view shows dark reflective glass; cockpit view is clear. Check the shader compiles (Console), glass tunables _Tint/_GlossPower/_Glint.

## 5. Trees performance (done, untested)
Changed: LowPolyWorld.cs, AdaptiveCulling.cs (tree shadows <=70 m via LOD1, max 120 LOD0 trees, impostor crowns beyond 250 m, opaque cheap LOD1 leaves, adaptive cuts tree shadows first, overlay shows impostors).
Test: fly over dense forest, press ` for the overlay; compare fps before/after. Tunables: treeShadowDistance, maxLod0Trees, treeImpostorDistance.

## 6. Predictive streaming (done, untested)
Changed: LowPolyWorld.cs (+ small CloudField.cs/AdaptiveCulling.cs): load centre predicted 3 s ahead along the turn arc, queue sorted by time-to-arrival, early unload behind the plane.
Test: fly fast straight and in tight turns at low altitude; watch for terrain popping ahead and holes under the plane. Tunable: predictSeconds.

## 7. Horizon (done, untested)
Changed: LowPolyWorld.cs (20 km low-detail horizon ring with distant mountains, far clip raised, forest tint), WeatherSystem.cs (haze/fog matched), small CloudField.cs edit.
Test: fly high and look at the horizon: no dark band, mountains fade into haze; check fps. Tunables: horizonRadiusKm, horizonMountainScale.

## 8. Flight feel (done, untested)
Changed: CessnaFlight.cs (random gusts, low-speed wobble/buffet, ground-effect float), FlightCamera.cs (0.1 s chase position lag).
Test: fly in clear + rain weather, slow flight near stall, landing flare. Master switch feelAmount (0 = off); gustRate, wobbleRate, buffetRate.

## 9. Roads (done, untested, large change)
Changed: LowPolyWorld.cs (A* road network between settlements over the heightmap, short bridges, ground flattened under roads, poles/cars/wires follow roads, roadside houses; town street grids and airport exclusion kept).
Test: fly over countryside, look for road continuity between towns, floating/buried road, cars on roads, pole placement, hitching when roads first compute. Highest-risk change: if broken, revert LowPolyWorld.cs from git (roads) - but tasks 5/6/7 also touch that file.

## 10. Terrain textures - SKIPPED
Needs you to import Poly Haven/ambientCG texture sets first (grass, dry grass, ploughed field, forest floor, rock cliff, gravel). A3Terrain.shader already has layer slots (_GrassTex etc.).

## 11. Grass (done, untested)
Changed: new GrassField.cs + Resources/A3Shaders/A3Grass.shader (instanced clumps with wind sway within ~330 units/137 m), LowPolyWorld.cs (GrassAt hook), AdaptiveCulling.cs (grass thinned first, off at quality < 0.4).
Test: fly low over farmland/grass, check grass only on grass ground, wind sway, fps. Tunables: density, grassRadius, height, blocksPerFrame.

## 12. VR - SKIPPED
Needs a headset / XR setup and your decisions (Quest preset, XR ray menu, yoke grabbing).

## 13. Sound - SKIPPED
Waiting for your partner's engine/wind loops; EngineAudio.cs and WeatherSystem synth audio remain as they are.

## IMPORTANT - compile status
Unity did not recompile during this session (Library/ScriptAssemblies/Assembly-CSharp.dll is still the 14 Dec 20:58 build; Editor.log had no new compile). Codex said "compilation passed" but it could not run Unity, so ALL changes (tasks 1-9, 11) are only statically reviewed. Stop Play mode / refocus Unity, then check the Console for errors first.

## A. GTA chase camera (done, replaces task 2 tuning)
Changed: FlightCamera.cs (11 m behind, 5.5 m up, 22 deg pitch, FOV 62 +5, 95% bank roll, spring follow 0.32 s, throttle/turbulence shake, ground raycast, orbit auto-return 2 s).
Test: Chase view in turns/takeoff; tune chaseDistanceM, chaseHeightM, chasePitchDeg, followLag, bankFollow.

## B. GTA SA distance fog (done)
Changed: WeatherSystem.cs, LowPolyWorld.cs (linear fog 600 m -> 2500 m, scales with altitude, closer in rain/storm/cloud; fog colour = horizon; skybox ground colour = fog; far clip = fog end x1.05; horizon ring/chunk radius follow fog).
Test: clear day, rain, storm, inside clouds, high altitude; look for any horizon line. Tunables: WeatherSystem.fogStartM / fogEndM.

## C. Trees (done)
Changed: LowPolyWorld.cs (treeDensityScale 0.72 with cluster-aware thinning keeping forest edges, trees culled beyond fog end, tree shadows clamped <= 80 m; original models kept).
Test: forest density/edges look, fps over dense forest. Tunable: treeDensityScale, treeShadowDistance.

## D. Dusk/night look (done)
Changed: WeatherSystem.cs, A3Look.cs, LowPolyWorld.cs, PlaneLights.cs; new shaders A3SkyGradient, A3NightLights (sky gradient + stars, fog = horizon band, dark ground/water at night, warm emissive town dots + street lights, plane sky fill + nav/beacon glow).
Test: Tools > Assignment 3 > Quick Time: Night and Dusk; fly over a town; check beacon glow from chase camera. Tunables: _HorizonBand, _StarAmount.
