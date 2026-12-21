# Flight sky and weather

Changed outside Assets/Partner/

- `Assets/Assignment3/Scripts/WeatherSystem.cs` blends day, dusk, night and storm colours, sets the sun angle and creates a repeating 128 px cirrus map.
- `Assets/Assignment3/Resources/A3Shaders/A3SkyGradient.shader` blends into fog at the horizon, with a warm solar halo, twilight band, filtered sun disc and drifting cirrus.
- `Assets/Assignment3/Scripts/CloudField.cs` packs approximate ambient occlusion and diffuse lighting into the existing mipmapped puff texture.
- `Assets/Assignment3/Scripts/FlightCamera.cs` updates chase framing, zoom smoothing, bank response and stereo safeguards with permission.
- `Assets/Partner.meta` is Unity's metadata for this new folder.

## Chase framing for Adrian

The scene file is unchanged. For the rear view in IMG_5469 and IMG_5478–5479, the desktop defaults are chaseDistanceM 10.5, chaseHeightM 2.8, chasePitchDeg 4 and baseFov 66. The boom and pivot use the actual aircraft scale. At 16:9 with an 11 m span, this should put the aircraft near 64% down the screen at roughly 44% of frame width. Use the existing orbit for the rear-quarter and side views in IMG_5467–5468. Stereo cameras skip scripted FOV, bank roll and shake. This does not implement an XR rig.

## VR checks

Both URP profiles specify 4x MSAA. The Android Preset renderer lists active full-resolution SSAO. Check the renderer actually used on device and profile it over trees before adding effects. No AA passes or scene lightmaps were added. Moving clouds use texture-space shading. Test clear day, dusk looking toward and away from the sun, night, storm and cloud entry.

## Desktop test

Verified the revised chase view in A3_FlightTest on Metal over the countryside. Both wingtips and the tail fit at default zoom. An earlier run recorded about 242 FPS at 1435 × 936, Low, 4x MSAA. This was one sample before the final scale adjustment. Log Performance Stats printed to Editor.log but failed to write a3_perf.txt because its external destination folder was missing. No headset measurements yet.

## Propeller, wingtip vapour and forest detail

Files changed outside Assets/Partner/ for this pass

- `Assets/Assignment3/Scripts/CessnaParts.cs` replaces the four ghost copies with a single exposure disc. Adrian authorised the visual edit. Uses the existing normalised RPM input scaled to 2,700 RPM. Retains the original public fields for compatibility. Legacy ghost and drift settings are hidden and unused.
- `Assets/Assignment3/Resources/A3Shaders/A3PropExposure.shader` and `Assets/Assignment3/Resources/A3Shaders/A3PropExposure.shader.meta` cover the blade sweep, yellow tips and oblique viewing angles.
- `Assets/Assignment3/Scripts/A3Look.cs` attaches WingtipVapour to the active aircraft.
- `Assets/Assignment3/Resources/A3Shaders/A3WingtipVapour.shader` and `Assets/Assignment3/Resources/A3Shaders/A3WingtipVapour.shader.meta` shade two tapered trails. Clear air retains a faint line to match the screenshot. Cloud cover and angle of attack approximate conditions for stronger condensation.
- `Assets/Assignment3/Scripts/LowPolyWorld.cs` adds a shared 128 px mipmapped canopy texture, uneven crowns and lighting variation with the same tree triangle counts, density and LOD thresholds.

The existing FBX has a radius of about 1.05 model metres. The effect fits this mesh and preserves the spinner. The 172S handbook lists two blades and 2,700 RPM at rated power. The blur averages over a half turn at speed to suppress strobing. No engine, lift or turbulence changes.

In A3_FlightTest, start Play from walking and choose Tools > Assignment 3 > Forest visual check. This editor-only command boards, launches, flies three passes and pauses at a front-quarter view. Stop Play to reset. Search Editor.log for [ForestPass]. The first pass warms the cache. Wind and adaptive culling can vary between runs.

Metal Game view at 1209 × 687, two four-second passes per version after warm-up. Baseline 216.4 and 211.0 FPS, final 209.1 and 216.9 FPS. The mean changed from 213.7 to 213.0 FPS. This small difference falls within the observed variation. No headset test.

## URP forest pass

Files changed outside Assets/Partner/ for this pass

- `Assets/Scenes/A3_FlightTest.unity` changes only the world generator's tree prefab list. It now references three URP Tree Models prefabs in place of the 44 previous entries.
- `Assets/Assignment3/Scripts/LowPolyWorld.cs` limits detailed tree triangles, draws baked views for the remaining trees in detail chunks and stores one root matrix per tree with baked views. Tree placement, collision generation, world size and the runway are unchanged.

The local URP Tree Models subset under `Assets/Partner/URPTrees` uses the pack's LOD3 meshes (1,893 / 1,103 / 1,324 triangles), instanced URP Lit materials and mipmapped textures. The second model has bare branches, so it appears less frequently. The prior asset folders remain in place. Keep the vendor notice in `URPTrees/Doc/2_Notices.txt` with the assets.

The 144,000 triangle budget allows at most 76 detailed trees with this set at full quality. It scales down with the existing adaptive quality value. Close shadows still use opaque proxy geometry. Each baked tree uses six triangles with two side views and one overhead view, fixed in world space for stereo. The outermost terrain chunks still use the existing merged geometry. If replacing the three models, regenerate their 512 px atlases and materials in Edit mode with Tools > Assignment 3 > Bake URP tree views. The forest check also logs peak detailed tree counts.

Unity 6.6 Metal Game view, 1209 × 687. Two four-second passes after warm-up with Forest visual check. Previous trees averaged 213.0 FPS (209.1 and 216.9), p95 frame times 5.46 and 4.96 ms. Final URP trees averaged 226.8 FPS (232.6 and 220.9), p95 4.83 and 5.35 ms, peak 52 and 76 detailed trees. Initial streaming still spiked to 17.61 ms at p95 during warm-up. Flight height, wind and adaptive quality vary. These are short desktop measurements only. Quest performance and stereo appearance still need an on-device check. Both editor logs were clear of C# errors.

## Generated meadow grass

Files changed outside Assets/Partner/ for this pass

- `Assets/Assignment3/Scripts/LowPolyWorld.cs` includes green pasture in the existing grass mask and supplies wind and terrain samples to the instanced renderer.
- `Assets/Assignment3/Resources/A3Shaders/A3Grass.shader` draws wind-bent, tinted grass tufts using the mipmapped blade atlas.
- `Assets/Assignment3/Shaders/A3Terrain.shader` adds grass texture and broad wind variation to pasture and grass surfaces.

The A3_FlightTest scene file was unchanged in this pass. The baked atlas and instanced material are in Assets/Partner/Resources. Tools > Assignment 3 > Bake meadow grass rebuilds them from TerrainSampleAssets/Textures/Details/Grass_A_BaseColor.tif. The source pack is untracked in this checkout. The player only needs the baked files. To check at walking height, run Forest visual check from walking, wait for the automatic pause and choose Inspect meadow. Stop Play to return to the scene.
