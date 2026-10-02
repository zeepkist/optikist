# Zeepkist Performance Mod

BepInEx 5 / ZeepSDK plugin for Zeepkist V18. Reduces avoidable CPU work, managed allocations,
physics simulation, level-list parsing, and reflection/volumetric resource retention. Most defaults
preserve vanilla output; custom-light budgets deliberately bound excessive light rendering.

Racer reflection proxies synchronize shared material slots, renderer property blocks, and indexed
material property blocks at capture time. Empty overrides clear old values. Cosmetic invalidation
rebuilds renderer and bone layouts; mesh and root-bone replacements refresh skinning. Stable material
slots reuse buffers without cloning materials.

Camera reflections use one capture worker and two filtered cubemap buffers. Completed texture and
capture origin publish together; camera movement never changes metadata on an unfinished capture.
Changing resolution, disabling Optikist, scene changes, and external reflection suppression restore
the original probe. Pending buffers retire after capture completion. Two cubemaps add GPU memory.

Low Latency is optional and defaults off. It selects `NoTimeSlicing` only after 30 distinct valid GPU
timings below GPU Frame Budget (default 8 ms). An over-budget frame triggers a two-second cooldown;
missing or stale timing retains `AllFacesAtOnce`. Budget measures total GPU frame time, not isolated
reflection cost. A capture can still exceed the budget before feedback arrives. Unity's filtered
`AllFacesAtOnce` cycle spans nine frames; Updates per Second limits starts, not completed cubemaps.

Racer proxies cast no shadows: original renderers already supply main-view shadows. Capture proxies
copy source light probes, lightmaps, shadow reception and sorting. They disable offscreen skinning
and suspend after the face-rendering window (request frame plus the next frame), remaining disabled
during mip filtering and idle periods. Shadow-only source renderers never become visible geometry.

Optional Screen Space Reflections uses the game's Medium SSR preset at 80 m march distance. It
requires the active camera's deferred path, motion vectors, compute, texture copy, supported SSR
shader and gaussian-downsample resource. Unsupported cameras keep cubemaps. Optikist never forces
deferred rendering. Disabling the override restores native enabled/preset/distance/iterations/
thickness/resolution values, including values changed by native preset selection. Native volume
settings can still enable SSR. Both post-processing hooks and custom-light notifications have exact
owning-assembly contracts; registration coverage includes dynamically resolved target types.

Optional Planar Mirrors requires the matching `ZeepCentraal.Optikist.reflections` beside the plugin.
Build and validate without game installation:

```powershell
./build-reflections.ps1 -GameDirectory 'path/to/Zeepkist'
# Or build all artifacts; this parameter supplies read-only fixture assemblies, never installation.
./build.ps1 -BuildReflectionAssets -ReflectionTestGameDirectory 'path/to/Zeepkist'
```

Discovery automatically accepts static, readable, opaque Standard/UVFree Standard geometry with
effective smoothness at least 0.9 and enabled glossy reflections. Indexed/global renderer property
blocks participate. Pixel masks also reject insufficient smoothness. Connected coplanar triangle
groups become separate mask submeshes, so each cube face reflects its own plane. Curved facets,
transparent/cutout materials, unsupported shaders, unreadable meshes, meshes above 65,536 vertices
or 196,608 indices, and dynamic blocks retain existing reflections. Geometry is cached per mesh;
grouping runs on a worker. Discovery yields at a cooperative 2 ms budget; a single Unity mesh read
or upload cannot be interrupted. Validate actual discovery time with the profiler on target tracks.

Automatic discovery has a separate registry and considers at most 16 nearby visible candidates for
selection. Companion mods can still register up to 16 `PlanarReflectionSurface` components. Set
`LocalNormal`, `LocalPlanePoint` (default zero), `MaterialIndex`, `Strength`, and `MaxDistance` on flat
opaque geometry. Normals use inverse transpose for nonuniform scale. Call
`PlanarReflectionGeometryApi.Invalidate(mesh)` on Unity's main thread after changing shared static
mesh geometry in place. Mesh replacement immediately excludes stale groups.

One selected surface uses a 512 x 512 HDR/LDR capture. Projected area and distance rank candidates;
20% selection hysteresis limits switching. Global 30 captures/s limit applies across surface switches.
Capture metadata retains the reflected view/projection that produced the texture; surface, mesh,
camera identity, and projection changes reject invalid captures. Mirrored view uses oblique clipping.
Automatic masks draw only selected triangle groups. Manual source renderers hide during capture.

Deferred composition replaces indirect specular through Unity's BRDF using material specular color,
normals, Fresnel, and roughness-dependent mip filtering. Diffuse lighting and emission remain intact.
When native SSR renders, its trace/history passes feed the same compositor once; otherwise planar
composition replaces cubemap contribution directly. Other surfaces retain existing SSR/cubemaps.
Roughness uses mip filtering, not a full GGX convolution. Stereo, forward and partial-viewport cameras
retain cubemaps. Planar captures add a scene render. Both optional features retain existing defaults.

Settings show requested values, actual camera path, fallback reason, native SSR renderer calls,
eligible/selected planar surfaces, capture count and age. No surfaces and missing/outdated bundles
report explicit failures. Counters describe submitted rendering work, not completed GPU work. State
changes log once. An enabled setting does not establish rendering success.

Companion mods can call `ReflectionVolumeApi.Register(worldBounds)` on Unity's main thread for up to
16 finite axis-aligned reflection rooms. Dispose registration when removed. Smallest containing
room supplies box-projection bounds at publication. Scene unload clears registrations. Outdoor
captures retain original probe projection; Optikist never invents room bounds from camera distance.

Custom-light selection queries a balanced bounds tree for lights whose owner and light both carry
Unity's static flag. Non-static lights retain live evaluation every selection. Point/spot influence
volumes stay conservative, including light sources outside the view whose range enters it.
Property and LOD notifications refit static bounds and enforce changed lights. Selection changes
update previous/new winners; at most 64 round-robin lights receive fallback validation per frame.
External mods must call `CustomLightBudgetApi.Invalidate(lightLOD)` after changing static lights.
Unannounced static mutations recover during bounded validation, potentially after `ceil(N/64)` frames.

Numerical jobs expose separate schedule/completion phases. Light maintenance and eight native LOD
updates overlap worker calculation. Completion, input validation and application stay in the same
frame; invalid snapshots use native evaluation. Existing 128-entry numerical and 32-wheel thresholds
remain unchanged until Unity crossover measurements exist. Preparation and completion-wait timing
are exposed to the gameplay recorder; managed benchmark results do not select Unity thresholds.
For 2,000 static bounds, the local .NET 8 benchmark measures 0.0744 ms full scan versus 0.0026 ms tree
query, both allocation-free after warmup. This excludes Unity reads, dynamic lights, tree rebuilds,
native rendering and frame time; it is not an FPS estimate.

## Requirements

- Zeepkist V18
- BepInEx 5.4.21
- ZeepSDK 2.7.5 or newer

ZeepSDK is a hard runtime dependency. Settings use BepInEx `ConfigEntry<T>` values as their sole
persistence source and ZeepSDK's in-game mod-settings tabs for display, matching GTR. No secondary
JSON settings store or fallback exists.

Version 1.6.0 targets GameLibs 18.10.2087 and ZeepSDK 2.7.5. V18's native struct/ring-buffer
interpolation replaces the old pooling patches; saved Pool Transforms keys are ignored.
Settings tabs register during plugin `Start`, after BepInEx completes plugin
construction. Settings-panel failures are logged without blocking runtime patches or cleanup.
The Mod project's `<Version>` generates `PluginVersion` during build, keeping BepInEx metadata
and startup logging aligned with the assembly release version.

## Default optimizations

- Fast game load replaces coarse boot and catalog work with async boot-scene activation, accurate
  staged progress, 4 ms main-thread slices, one bounded sequential disk/parser worker, and
  transactional catalog commit. It covers folder migration, progression, replay conversion, cosmetics,
  Adventure metadata, local levels, Workshop metadata, vanilla backup maintenance, sorting, cache persistence, and launcher cars.
- Boot scene loading uses High priority and overlaps audio readiness; activation waits for audio and
  Steam initialization and V18's ordered manager preloads with their configured frame delays. Previous
  loading priority restores after the transition. Adventure JSON loads on demand through V18's native
  level loader. Progression, replay preparation, and catalog work overlap, while Unity work shares
  one 4 ms frame budget. Progress tracks concurrent work independently; loading labels remain one line
  and at most 26 Unicode text elements including compact counters. Menu entry does not wait for the
  progress animation to catch up. Loading-screen animation can be less smooth at High priority.
- Persistent schema-v3 local and Workshop metadata cache, invalidated by level/index/Workshop
  fingerprints and game assembly MVID. V18 indexes use per-level path hashes in the central
  `LevelIndexes` directory. Older level fingerprints rebuild; compatible Workshop entries remain usable.
- Workshop detail requests use batches of at most 50 with no more than two requests in flight and a
  15-second soft timeout. Valid cached metadata remains usable when Steam is slow or offline.
- Received level packets use linear string assembly; **Efficient Packet Assembly** is enabled by default.
- **Manage Material Lifetimes** reuses particle clones and owns checkpoint clones. Supplied materials remain untouched; active checkpoint clones retain cleanup ownership across plugin unload.
- **Optimize Mesh LOD** preserves the initial pass and distance thresholds, then limits steady-state work to 201 entries / 2 ms per frame. Shadow state is verified on revisits at least every four frames.
- **Efficient Light Selection** uses bounded ranking with reusable workspace, preserving deterministic selections and the existing selector API.
- **Optimize Particle Pools** preserves FIFO recycling and coordinates pool warmup across emitters within 2 ms per frame, with at most ten creations per emitter.
- **Optimize Thumbnail Browsing** uses V18’s native asynchronous importer and 256 MiB cache, deduplicates requests, invalidates changed files, and protects displayed images. The next-level browser rejects stale page results and avoids repeated global asset cleanup.
- Thumbnail cache internals are runtime-only V18 contracts: the supplied game exposes newer cache bookkeeping than the NuGet reference assembly. A mismatch disables the complete thumbnail module.
- **Prepare Levels Asynchronously** reads selected files and prepares JSON using at most two workers, including online, Adventure and test levels. Unity resources, warnings and gameplay handoff remain on the main thread; stale requests are discarded and started work drains before fallback. Custom global JSON serializers retain vanilla loading.
- Remote wheels batch 32 due physics queries at a time with V18 PhysicsScene-aware Unity jobs (one hit per ray). Jobs complete in LateUpdate before visual application; smaller batches use the original scene query. The independent switch defaults on and does not enable distant-wheel LOD. Disable, owner destruction, and scene teardown complete jobs before releasing buffers.
- Numerical LOD distances and custom-light influence use reusable Unity job buffers for 128 or more candidates. Bounds, cameras, frustum planes, masks, identifiers, and settings are captured on the main thread. Jobs complete before decisions. Existing LOD thresholds, light ranking, and parent feature defaults are preserved.
- Static mesh combining prepares groups, partitions, relative transforms, and lightmap offsets on bounded workers after both stability observations. Worker snapshots contain identifiers and values only. Sources are revalidated before mesh creation and atomic activation; cancellation drains preparation before vanilla handoff. The independent preparation switch defaults on; static mesh combining retains its existing default.
- v14/v15 block loading batched to an internal 50 ms main-thread budget.
- Reusable per-fan collider scratch storage, controlled by **Reuse Fan Scratch** (enabled by default).
- Allocation-reduced legacy CSV parsing with vanilla fallback for unsupported or malformed rows.
- Cached faded material arrays and transition-only renderer assignments.
- Remote particle pool suspension while vanilla other-player particles are disabled.
- Remote ragdoll bodies made kinematic and non-colliding while vanilla online physics is disabled.
- Empty particle bridge callbacks and inactive particle emitter callbacks suspended.
- Effective Unity/Hx light state synchronized with global, category, distance, online-player, block,
  volumetric, and shadow settings.
- Inactive Hx lights removed from Hx global sets/octrees through normal component disable lifecycle.
- Directional sun volumetric and shadow settings applied despite missing `LightLOD`.
- Non-scaling `LampBrightness.Update` callbacks disabled while skybox event updates remain active.
- Logic lamps skip unchanged range, angle, color, intensity, type, and volumetric writes; noisy
  50 Hz angle logging is removed.
- Custom point/spot lights use camera-aware budgets: 48 direct lights, 12 Hx volumetric lights, and
  12 shadow-map faces by default. Point shadows cost six faces; spot shadows cost one.
- Reflection position/render guards and scene-owned runtime sky-cubemap cleanup.

No network packet, send-rate, level serialization, block data, material emission, racer visibility,
or enabled gameplay physics behavior is changed.

Custom-light budgets apply in gameplay, split-screen, `LevelEditor2`, and `WorkshopEditor`. Lights
are ranked by visible influence across active cameras with retention hysteresis to reduce popping.
Photo mode and other scenes bypass budgets. Lamp mesh emission remains visible when its direct light,
volumetrics, or shadows exceed budget. Disable **Limit Lights** for vanilla light
counts.

## Scheduling and optional tradeoffs

Reflection throttling, scripted probe time slicing, camera-origin racer reflections, and far-light
scheduling default on. Distant-wheel LOD and static mesh combining default off:

- Distant remote suspension raycasts use deterministic frame phases after 32 m. Wheel rotation stays
  per-frame; near/camera-followed ghosts, power-up changes, settings changes, and teleports update
  immediately.
- Realtime reflection probe switches from `EveryFrame` to `ViaScripting`, renders immediately after
  activation/settings changes, then uses a 60 Hz interval by default. Movement past the configured
  threshold bypasses that interval. Unfinished renders are never duplicated.
- Scripted reflection probes can use `IndividualFaces` time slicing.
- Camera-origin racer reflections move a separate capture worker to the active player camera.
  Completed cubemap and capture origin publish together on the game's display probe.
  Capture uses `AllFacesAtOnce` by default so every cubemap face shares one origin.
  Renderer-only proxies inject the local racer while driving or in offline photo mode, and the
  currently spectated built-in racer in online photo mode. A capture-only layer keeps proxies hidden
  from player/photo cameras. Proxies sample existing lighting while the capture worker contributes
  no reflection volume; captured reflections never read their own unfinished target.
- Static level mesh combining replaces compatible repeated renderers with spatially chunked combined
  meshes after level construction and before gameplay starts. Default 64 m chunks, four-renderer
  minimum, 60,000-vertex outputs, and an internal 50 ms loading-frame budget reduce draw submissions while
  preserving source colliders and scripts. Original renderers restore on disable, failure, unload,
  or plugin shutdown.
- Far-light distance checks can use deterministic phases instead of random polling.

Completed particle pools leave the warmup queue. Racer reflection proxies synchronize only when a
capture is due or its face-rendering window remains active. Custom-light runtime
selection sorts only admitted lights; public selector ordering and duplicate-ID handling stay unchanged.

Unity job thresholds remain 32 due wheel queries and 128 numerical candidates. Native buffer copying,
scheduling, and completion wait costs need gameplay profiling before changing these thresholds.
Pure Core benchmarks do not establish FPS gains or a Unity job crossover point.

Camera-origin racer reflections preserve vanilla behavior when disabled and bypass split-screen.
Enabling them adds one racer's geometry to every rendered cubemap face. Other online racers remain
excluded. GTR procedural ghost rendering is not patched.

Reflected sky cubemap resolution defaults to vanilla 2048. Selecting 1024, 512, or 256 is an explicit
quality/memory tradeoff. Each halving reduces raw RGBA cubemap face payload by four.

Static mesh combining is deliberately conservative: gameplay-only, readable one-submesh
`MeshRenderer` geometry, one opaque/cutout material, stable transforms across two end-of-frame
observations, exact compatible render/lightmap/probe/shadow state, and no property block. Dynamic,
logic-controlled, special, animated, skinned, light, particle, unsafe-callback, mirrored, geometry-LOD,
and logic-door-target blocks remain untouched. This is not GPU instancing. Larger chunks can reduce
draw calls further but weaken renderer culling and can increase overdraw; live profiling determines
whether a level benefits.

## Settings and local data

Gameplay recording defaults off. Enable **Record Gameplay**, choose one of four **Scenario** labels,
and set **Replay File** to the exact replay. Start matching replay/camera segments, then press F8.
Default warmup is 10 s; capture lasts 60 s. F8 stops early. Capture buffers 60,000 frames without disk
I/O, CSV formatting or buffer growth; worker export saves CSV and JSON under
`BepInEx/OptikistMeasurements`. Recorder overhead exists in both compared runs.

For the baseline, enable **Vanilla Benchmark** and restart: no Optikist patches or optimization loops
install. Disable **Vanilla Benchmark** and restart for Optikist. This switch affects only Optikist;
keep other mods identical, or remove other gameplay/graphics mods for a stock-game baseline. Keep
game settings, resolution, replay file, level, camera segment and player count fixed. Repeat both
modes at least three times for LargeTrack, DenseLights, Multiplayer and ReflectiveInterior. Live
multiplayer traffic remains nondeterministic; control players and describe that limitation.

Compare completed pairs with:

```powershell
./tests/Compare-GameplayMeasurements.ps1 -Baseline path/to/vanilla.csv -Optikist path/to/optikist.csv
```

Comparison rejects changed level/replay/settings hashes, hardware, other mods, resolution, camera
mode, partial/unstable sessions, clock resets and mismatched sampled camera trajectories. Camera
tolerances default to 1 m and 2 degrees, sampled every 0.25 s on overlapping gameplay time; paused
captures use elapsed time. Replay hash verifies the supplied file; playback is not automatically
controlled or independently verified. Camera checks do not prove identical lighting or traffic.

Output includes mean FPS, 1% low (1000 divided by mean slowest `ceil(N*0.01)` frame times), P99 frame
time, CPU/GPU frame time, main-thread time, allocations, draw calls, capture-publication latency, and
last numerical-batch preparation/wait time. Schema 2 also records actual native SSR invocations,
planar capture submissions, planar reflection age, and stable fallback reason codes. Comparison
accepts schemas 1/2 and summarizes submissions, age and fallback frames. Codes: 0 ready, 1 disabled,
2 waiting camera, 3 unsupported camera, 4 missing capability, 5 patch unavailable, 6 suppressed,
7 no surfaces, 8 missing bundle, 9 waiting capture, 10 runtime failure. Vanilla reflection counters
stay blank because those hooks are absent. `Optikist Planar Discovery`, `Optikist Planar Capture`,
`Optikist Planar Mask`, `Optikist Planar Composite`, and native `Screen-space Reflections` profiler
markers separate discovery/capture/composition work. FrameTimingManager and ProfilerRecorder metrics remain
blank/null when unavailable. Timing timestamps accompany GPU samples because frame timings can lag
CPU counters. Vanilla automatic probe completion latency remains unavailable without a request ID.
Use **Low Latency**, **Screen Reflections** and **Planar Mirrors** in separate quality/cost runs;
comparison prints those options. No live gameplay measurements are included in this repository.

Open ZeepSDK's in-game mod settings panel and select **Optikist**.

Five tabs group related settings into categories:

- **General:** Mod; Game Launch; Physics; Materials; Particles; Parallel Calculations; Diagnostics.
- **Levels:** Loading; Browsing; Mesh LOD; Mesh Combining.
- **Online:** Level Transfer; Remote Soapboxes; Wheel Suspension.
- **Lights:** Light Updates; Custom Light Limits; Distant Light Updates.
- **Reflections:** Sky Reflections; Reflection Updates.

Displayed option titles and category headers fit within 22 characters.
Tooltips use plain player-facing descriptions and fit within 40 characters per line.
Single line breaks are reflowed; blank lines preserve separate paragraphs and warnings.
Wrapping fills each line and avoids lone final words when moving a word does not add lines
or leave a lone word on the preceding line.
Remaining option values, defaults and ranges stay unchanged. The numerical jobs key migrates
to `Parallel LOD And Lights`, preserving its saved value.
Reflection updates now share the Reflections tab; Diagnostics moves to General.
Mesh combining remains disabled by default.
Dynamic Occlusion is removed. Old settings and its old bundle are no longer used.

Wheel distance presets are Performance (16 m), Balanced (32 m, default), High (64 m),
Very High (80 m), and Extreme (128 m). Wheel update intervals are Performance (30 frames),
Balanced (15), High (4, default), and Very High (2). Shadow-face presets are Performance (6),
Balanced (12, default), High (18), and Extreme (32).
Config entries keep their existing keys, without numeric prefixes. Some short display labels
use different wording to fit the settings panel.
Old keys migrate to the renamed sections and entries; an already-saved new value takes precedence.
Custom numeric values display as **Custom** until a preset or Reset is chosen.
Moving an option does not enable it.
Old per-level and mesh-build budget entries are no longer bound and do not affect runtime.
Mesh merging groups compatible render materials and preserves physics; inactive volumetric
lights are excluded from rendering, not deleted from the level.
Settings persist in:

```text
BepInEx\config\zeepcentraal.optikist.cfg
```

Level metadata cache:

```text
BepInEx\config\ZeepCentraalPerformance\level-metadata-cache.json
```

Deleting that file forces a cold metadata scan. Corrupt, stale, incompatible, failed, and blank-UID
entries are treated as misses. **Fast Game Load** defaults on and is latched when launch loading
starts; changing it applies on next game launch. Disabling it restores vanilla startup/catalog
loading. **Fast Level Load** controls block construction when entering an individual level.
Its 50 ms frame budget and the 50 ms mesh-building budget are internal, not user settings. Legacy CSV acceleration is automatic while
plugin is enabled and falls back to vanilla parsing for unsupported rows.

**Skip Intro** (General / Game Launch) requires Fast Game Load and applies next launch.
With the optional validated loading UI bundle present, the vanilla-style loading panel is
available before IntroScene2 is requested and stays through the entire staged load. IntroScene2
still creates the required managers/assets/input. Loading then runs there, rather than waiting
for IntroScene3. Skip Intro enters the main menu (or pending friend lobby) without loading
IntroScene3. With Skip Intro off, IntroScene3 runs presentation only; its catalog, replay,
progression, and cosmetic registration are not repeated. Input assignment is preserved on both routes.

The UI-only prefab reuses the exported orange bar, GameIcon handle, ComicHelvetic Heavy Shadow
font/material, and original slider anchors/colours. Concurrent stages display stable rows;
labels use compact counters such as `Adventure (24/120)`. Completed and zero-work rows disappear
immediately, without completion text. Serial stages use
one label. Waiting stages remain visible without fabricated progress. The overall bar retains
completed weights when rows disappear: boot occupies 0–25%, staged work 25–95%, and the destination
transition 95–100%. These weights are presentation estimates, not estimated remaining time.

Missing/incompatible UI assets retain the previous vanilla scene/single-label loading route.
Coordinator failure drains background work and restores vanilla loading. No scene is loaded just
to copy its panel. UI requests are asynchronous, and all owned UI/bundle resources are released
on destination arrival, unexpected scene changes, fallback, or unload.

Scene-request timing is logged separately from readiness and activation. Peak slices include
the active work label. Native scene loading exposes aggregate progress, not individual asset
names. This does not promise faster native loading or UI before Unity can render its first frame.

Mod-owned loading messages use built-in English text, capped at 26 Unicode text elements
on one line. They do not query nonexistent I2 translation keys. Existing game/catalog
translations are unchanged.

## Build and install

Requirements: Windows .NET 8 SDK. Building the optional loading UI also requires Unity
2021.3.10f1, matching Zeepkist's runtime exactly.

To build the consolidated UI locally from your own v18 AssetRipper export:

```powershell
./build.ps1 -LoadingSourceAssets 'X:\Unity Asset Ripper\v18_2\Zeepkist\ExportedProject\Assets'
```

Extracted art/fonts, generated prefab, and bundle stay Git-ignored. **Verify redistribution
permission before publishing these game assets.** No such permission is assumed by this repo.
The UI bundle retains the original English font glyphs; unrelated localization fallback fonts
are excluded. Game/catalog translations are unchanged. For an editor-rendered UI preview:

```powershell
./build-loading-ui.ps1 -SourceAssets 'X:\Unity Asset Ripper\v18_2\Zeepkist\ExportedProject\Assets' -Preview
```

```powershell
./build.ps1 -ZeepkistPath 'D:\SteamLibrary\steamapps\common\Zeepkist'
```

Without `-ZeepkistPath`, artifacts are written to `artifacts\performance-mod`:

```text
ZeepCentraal.Optikist.dll
ZeepCentraal.Optikist.loading  (when built; required for consolidated loading)
```

`build.ps1` builds and tests fresh Release outputs under a temporary `artifacts\build-<id>`
directory, then removes that directory. V18 checks inspect the fresh plugin DLL. Existing locks
on default `bin` outputs do not block this build. Gameplay comparison scripts run in child
PowerShell processes, so repeated checks neither lock DLLs in the caller nor reuse old assemblies.
An older terminal that already loaded a DLL must exit before direct `dotnet build` can overwrite
that default output. No terminal is stopped automatically.

Manual installation: copy the DLL and available bundles into:

```text
<Zeepkist>\BepInEx\plugins\
```

Do not copy `ZeepSDK.dll` from build output. Install ZeepSDK separately through normal mod tooling.
Both build scripts install directly into `plugins`, reject duplicate copies in child directories,
and require Zeepkist to be closed. Existing DLL/bundle pairs are backed up under
`BepInEx\backups\performance-<id>` before replacement; installed SHA-256 hashes are verified.

## Core performance measurements

Reproduce the focused managed-policy benchmarks without installing the plugin:

```powershell
$env:DOTNET_TieredCompilation = '0'
dotnet run --project tests/Zeepkist.Performance.Core.Benchmarks --configuration Release
```

Measured on 2026-10-01 using .NET 8.0.31 x64, AMD Family 25 Model 33, after ten warmup iterations.
Values are elapsed milliseconds per operation and managed bytes allocated on the calling thread.
These measurements compare pure Core policies; Unity Mono, physics, renderer/material allocations,
native jobs, disk/resource capture, and GPU work are excluded.

| Workload | Baseline ms | Optimized ms | Baseline bytes | Optimized bytes |
| --- | ---: | ---: | ---: | ---: |
| Four-reference fan removal scratch, 100,000 iterations | 0.0001 | <0.0001 | 88 | 0 |
| 256 received lines of 80 characters, 100 iterations | 0.2334 | 0.0043 | 5,401,600 | 84,064 |
| 2,000 unique lights, budgets 48/12/12, 1,000 iterations | 0.6864 | 0.3199 | 192 | 0 |
| Drain 4,096 free-particle indices, 1,000 iterations | 0.3594 | 0.0175 | 0 | 0 |

On 2026-10-02, the same 2,000-light workload took 0.4114 ms with the public bounded selector
and 0.0639 ms with the internal unique-ID runtime selector. Both allocated zero managed bytes
after warmup. The runtime path avoids sorting rejected candidates; selection matches the legacy
policy across randomized budgets, ties, eligibility, face costs, and retention flags.

For 2,048 LOD candidates and two viewers, the same numerical kernel took 0.1346 ms serially
and 0.0303 ms with managed `Parallel.For` (2,291 calling-thread bytes). This tests the pure
kernel's parallel suitability; the Mod uses reusable Unity job buffers, whose native scheduling
cost and allocations require a game session.

Preparing 10,000 static-mesh snapshots took 1.1950 ms synchronously and allocated 1,226,584 bytes.
Dispatch to a bounded worker took 0.0020 ms on the calling thread; total completion took 1.2500 ms.
Worker preparation moves this work off the main thread; it does not reduce its total elapsed cost.
Snapshot acquisition, waiting during cancellation, and native mesh creation are excluded.

Current managed validation: 318 tests pass in Release, including opt-in Cecil audits against the
installed V18 assemblies; the Performance solution builds with zero warnings/errors. Managed
stand-ins test particle warmup lifecycle and material restoration without executing Unity native code.
`tests/Test-HarmonyRuntime.ps1 -GameDirectory '<Zeepkist>'` checks typed accessors against real fields
and rewrites the actual V18 packet loop through installed Harmony, without launching the game.
Gameplay remains outside this static validation. Live launch/Skip Intro, browsing, local/Adventure/Workshop
and received online loading, ghosts, lighting/reflections, mesh combining and disable/unload
restoration remain unverified. Game frame-time, CPU, memory, and GPU measurements remain unavailable.

## Experimental DXR spike

`Raykist` is an isolated feasibility plugin. It does not ship in the normal
Performance Mod build and defaults disabled. Version 0.4.0 defers ZeepSDK settings registration until
BepInEx plugin construction completes, then binds explicit per-frame render-camera state and uses its
origin for one camera-centred acceleration structure. Independent effects provide hardware-raytraced
reflections, surface shadows, RTXGI-style diffuse global illumination (DDGI), and complete supported
Hx volumetric replacement. This is a custom DXR renderer, not Unity HDRP and not a screen-space
effect. DDGI code is a clean-room implementation of the technique; NVIDIA RTXGI SDK and
`RTXGI-DDGI-URP` source or binaries are not included.

Requirements:

- 64-bit Windows with current graphics drivers.
- DXR-capable Nvidia, AMD, or Intel GPU.
- Zeepkist launched with `-force-d3d12`.
- Deferred rendering and one active player/photo camera. Split-screen bypasses the spike.

Build with installed Unity 2021.3.10f1 and Windows .NET 8 SDK:

```powershell
./build-dxr-spike.ps1
```

Both Unity projects must retain `com.unity.modules.assetbundle` in `Packages/manifest.json`.
Without it, Unity writes shader data but omits the native AssetBundle object, producing the
misleading “not compatible with this newer version of the Unity runtime” error even with an
exact editor/runtime version match. Build scripts reject disabled-module warnings and require
successful typed loads of all expected assets before publishing artifacts.

Add `-ValidateGpu` to either build command for Direct3D12 shader/kernel support validation.
Default headless builds validate typed asset loading only: a null graphics device cannot resolve
platform kernels. GPU support validation is not a render/dispatch correctness test.

For live validation, inspect
`C:\Users\wopia\AppData\LocalLow\Steelpan Interactive\Zeepkist\Player.log`.
Load a level and check both bundle success messages, then exercise occlusion, reflections,
shadows, volumetrics and opt-in DDGI across scene changes. Preserve the previous log before
relaunching; native D3D12 launch crashes require separate isolation from bundle loading.

Artifacts are written to `artifacts\dxr-spike`:

```text
ZeepCentraal.Raykist.dll
ZeepCentraal.Raykist.dxr
```

Copy both files into the same BepInEx plugin directory, or pass `-ZeepkistPath` to the build script.
Settings appear under **ZeepCentraal DXR Rendering Spike** in ZeepSDK's mod settings panel. Existing
reflection keys remain in the `DXR Reflections Spike` section; `DXR Shadows`, `DXR Volumetrics`, and
`RTXGI DDGI` tabs configure optional effects. Master and reflection switches default to their 0.1
behavior. DXR shadows, volumetrics, and global illumination default off. No secondary settings store
exists.

Static, cutout, skinned, racer, ghost, and nearby dynamic renderer geometry is selected
deterministically under separate static and dynamic budgets. Local or spectated racer is reserved;
remote racers have their own cap. Double-buffered proxy construction is batched to a 4 ms frame
budget, so active DXR output remains available while next structure builds. Structure transform and
skinned-geometry updates occur before each dispatch. No CPU `BakeMesh` fallback is used.

Reflections use one GGX visible-normal single-bounce ray per eligible pixel, with depth/normal/
roughness-aware temporal and spatial resolve. Mirror-smooth pixels retain sharp rays. RGB Fresnel
weights additive indirect specular; DXR no longer replaces the textured surface-lighting result.
Capture materials sample base/detail normals, metallic/specular smoothness, albedo, vertex colour,
AO and emission, including an approximate UVFree triplanar path. Hit lighting includes sunlight,
ambient and up to eight ranked local lights. This is not arbitrary source-shader execution:
custom shader effects, parallax and exact UVFree projection parity still require separate work.
Material edits invalidate reflection history; dynamic hits do not reuse static history.

Fog starts at the camera near plane, uses analytic step extinction and applies inherited tint once.
The resolve retains a unit-weight centre sample when depth/normals are absent and rejects non-finite
samples/history. Invalid fog fails open to zero scattering and full transmittance, preserving raster
colour instead of blacking out the frame. The editor entry point
`DxrVolumeResolveRegression.Run` exercises five synthetic cases on a real graphics device;
run with Unity 2021.3.10f1, `-batchmode -force-d3d12 -quit -executeMethod DxrVolumeResolveRegression.Run`
and the DXR asset project's `-projectPath`. This is a compute regression test, not live-game validation.
The compositor no longer tone-maps the entire scene merely because Hx MapToLDR is enabled.
These corrections need live mud/metal and Hx reference captures; build success does not establish
pixel parity, stable denoising or GPU cost. Install the DLL and matching rebuilt bundle together.

Static
`Camera.onPreCull`, `onPreRender`, and `onPostRender` callbacks make the gameplay camera currently
rendering authoritative. Active flying/photo/freecam camera wins before `PlayerManager.cameraPlayer1`
catches up. Ray-generation, resolve, and composite shaders consume Unity camera variables supplied
for that dispatch camera. Secondary reflection rays still start at the reconstructed reflective
surface, which is physically required.

While DXR reflections are operational, every loaded Zeepkist reflection probe is inactive, scripted
probe renders are suppressed, and environment reflection intensity is zero only during accepted
camera rendering. Main Performance Mod reflection scheduling and capture proxies are suspended
through a lease. Probe and environment state restore exactly after rendering, disable, scene unload,
failure, or unload. The old **Replace Realtime Probe** key remains hidden for config compatibility;
exclusive replacement is mandatory. Sky-only cubemap generation remains available for DXR miss
shading.

DXR capture ignores source renderer layer and reflection-probe culling masks. Local/spectated racer
geometry is reserved independently from generic dynamic budgets. Proxies live under an independent,
always-active DXR root and mirror source world transforms, skinned state, property blocks, child
variants, and ragdoll representation. Selected-racer fade/blend materials become opaque capture
approximations; cutout materials retain alpha testing. `Include Racer Geometry` and remote-racer
budgets still control racer membership.

Optional surface shadows handle directional sun plus capped active point/spot lights. Selected raster
shadow maps are suppressed only around active camera render and restored by post-render/watchdog
paths. Unity deferred lights still provide surface illumination. Spot cookies are resampled into a
mod-owned GPU atlas; unsupported point-cookie types retain raster shadows.

Optional global illumination traces diffuse probe rays against the shared acceleration structure.
Default `16 x 8 x 16` camera-centred probe volume uses eight-metre spacing, 64 rays per updated probe,
and 256 probe updates per frame. Directional sun, capped point/spot lights, emissive hits, and sky
misses feed temporally accumulated irradiance and distance-moment atlases. Trilinear octahedral
sampling uses normal/view bias plus Chebyshev visibility to reduce leaks. Toroidal scrolling preserves
overlapping history as camera moves and invalidates newly exposed probe slabs. Output starts after the
first complete probe sweep; optional ambient replacement then suppresses Built-in ambient lighting
only around accepted camera rendering to avoid double lighting.

Optional volumetrics preflight every active Hx contributor, mirror supported camera and light state,
render one valid custom frame, then atomically disable all participating Hx cameras, image effects,
light components, callbacks, command buffers, octree membership, and temporary render targets.
Directional sun plus ranked point/spot winners use custom DXR visibility, Beer-Lambert extinction,
Henyey-Greenstein scattering, height fog, animated 3D noise, tint, falloff/cookie atlases, temporal
resolve, depth-aware filtering, and geometry-occluded godrays. Sun, bright-sun, moon, and blood-moon
renderers align celestial shafts; directional light direction remains illumination source.

Enabled Hx dummy/projector/area lights, density volumes, volumetric particles, particle-density
support, transparency support, non-2D light cookies, missing shader assets, or missing Harmony contracts trigger full Hx
volumetric fallback. Reflections and optional surface DXR shadows continue independently. Takeover
retries after unsupported input disappears or scene/settings state changes. `Max Volumetric Local
Lights = 0` keeps directional atmosphere and godrays only.

Debug views include `Composite`, `DXR Only`, `Hit Mask`, `Shadow Visibility`, `Volumetrics`, `Dynamic
Geometry`, `Volumetric Density`, `Volumetric Scattering`, `Volumetric Transmittance`, `Volumetric
Light Selection`, `Godray Visibility`, `HX Fallback Reason`, and `Global Illumination`. DDGI currently
uses one uniform scrolling volume without probe relocation or classification. Particle, trail, line,
UI, decal, true transparent, and procedural VFX geometry remains excluded. Unity/driver support,
visual correctness, GPU cost, VRAM, and repeated-scene cleanup require live-game validation. Build
success does not establish FPS improvement.

## Compatibility and diagnostics

GameLibs exposes some private game members publicly for compilation. Runtime access to those members
uses cached reflection or delegates. The opt-in V18 IL audit rejects direct access to non-public game
fields and methods, including Adventure UID registration and thumbnail menu redraw.

Harmony targets are resolved independently. Fast game load validates its complete launch contract
and rejects foreign prefixes/transpilers on launch targets before taking ownership; mismatch restores
vanilla loading. Other missing methods or mismatched transpiler patterns disable only affected module
and leave vanilla code active. Plugin unload restores patched methods, renderer
materials, rigidbody flags, Hx state, probe modes, and callbacks where Unity object still exists.

Compatibility tests share the runtime method/field contract manifest and inspect original V18 IL
without executing Unity. Enable them against your own export after building the Mod:

```powershell
$env:ZEEPKIST_V18_ASSEMBLIES = 'X:\Unity Asset Ripper\v18_2\Zeepkist\AuxiliaryFiles\GameAssemblies'
dotnet build Zeepkist.Performance.Mod.sln --configuration Release
dotnet test Zeepkist.Performance.Mod.sln --configuration Release --no-build --no-restore
```

Without that environment variable, the assembly tests are explicitly skipped. `OPTIKIST_ASSEMBLY`
can select a different built plugin DLL; otherwise the test configuration determines its path.
Only the Performance solution is built/tested; DXR projects are excluded.

Build/tests validate managed behavior and V18 patch structure. Live launch with Skip Intro on/off,
cold/warm catalogs, Adventure/local/Workshop levels, online ghosts, lighting, reflections, mesh
combining and disable/unload restoration remain the runtime acceptance checks.
FPS, GPU time, crowded 63-player lobby
behavior, and visual parity still require live-game profiling with Unity Profiler and representative
levels/scenes.

## Uninstall

Delete:

```text
<Zeepkist>\BepInEx\plugins\ZeepCentraal.Optikist.dll
```

If installed, remove experimental spike files separately:

```text
<Zeepkist>\BepInEx\plugins\ZeepCentraal.Raykist.dll
<Zeepkist>\BepInEx\plugins\ZeepCentraal.Raykist.dxr
```

Optionally delete BepInEx config and metadata cache files. No game files are modified.
