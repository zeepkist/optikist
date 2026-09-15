# Zeepkist Performance Mod

BepInEx 5 / ZeepSDK plugin for Zeepkist V18. Reduces avoidable CPU work, managed allocations,
physics simulation, level-list parsing, and reflection/volumetric resource retention. Most defaults
preserve vanilla output; custom-light budgets deliberately bound excessive light rendering.

## Requirements

- Zeepkist V18
- BepInEx 5.4.21
- ZeepSDK 2.6.1 or newer

ZeepSDK is a hard runtime dependency. Settings use BepInEx `ConfigEntry<T>` values as their sole
persistence source and ZeepSDK's in-game mod-settings tabs for display, matching GTR. No secondary
JSON settings store or fallback exists.

Version 1.5.1 registers ZeepSDK settings tabs during plugin `Start`, after BepInEx completes plugin
construction. Settings-panel failures are logged without blocking runtime patches or cleanup.

## Default optimizations

This checkout targets v18_1 beta only. The main project and build.ps1 accept
`BetaGameAssembliesPath`, defaulting to `X:\Unity Asset Ripper\v18_1\Zeepkist\AuxiliaryFiles\GameAssemblies`.
Game references are never packaged. Native beta interpolation uses structs, so the retained pooling
preference is a no-op here. Production and Raykist remain separate.

Fast startup publishes beta Workshop lookups from the existing discovery pass and invalidates those
entries on native item refresh/removal. Optikist's stronger fingerprints remain authoritative for its
catalog path; native metadata cache files remain untouched. Native backup pruning keeps its settings.
Cold/warm timings, first adventure-load cost, peak memory, and responsiveness require live beta profiling.

- Fast game load replaces coarse boot and catalog work with async boot-scene activation, accurate
  staged progress, a shared 50 ms main-thread scheduling budget, bounded disk/parser workers, and
  transactional catalog commit. It covers folder migration, progression, replay conversion, cosmetics,
  adventure levels, local levels, Workshop metadata, sorting, cache persistence, and launcher cars.
- Boot scene loading uses High priority and overlaps audio readiness; activation waits for audio and
  Steam initialization and ordered beta preload objects, with frame barriers for required Start callbacks.
  Previous loading priority restores after the transition. Adventure metadata and UIDs register at startup;
  beta loads JSON on first use, without eager resource requests or prewarming.
  Progression, replay preparation, backup pruning, and catalog work overlap, while Unity work shares
  one 50 ms frame budget. Indivisible native calls can exceed it. Progress tracks concurrent work independently; loading labels remain one line
  and at most 26 Unicode text elements including compact counters. Menu entry does not wait for the
  progress animation to catch up. Loading-screen animation can be less smooth at High priority.
- Persistent schema-v2 metadata cache: game assembly changes invalidate parsed level entries only.
  Workshop records survive beta updates, subject to subscription and filesystem fingerprints.
  Schema-v1 level entries migrate after next successful load; reset reasons are logged.
- One sequential reader feeds a bounded two-item queue and at most two parser workers. Results
  commit in discovery order. Levels larger than 8 MiB use streaming read/parse on the reader to
  avoid retaining multiple huge JSON strings. Diagnostics separate discovery, reads, fingerprints,
  parser CPU, oversized streaming work, and index writes; overlapping timings are not additive.
- Warm hits bypass parser workers. Discovery retains FileInfo attributes and observes each shared
  index once per scan directory; refreshes after writes and mutation checks are explicit. Attribute
  timings include runtime fallback reads; observation counts are not operating-system syscall counts.
- Native IntroScene2 now loads concurrently with the UI bundle. Pending UI never gates activation;
  IntroScene3 routing is decided once, with native presentation retained when UI is unavailable.
  Launch diagnostics distinguish pre-Awake unattributed time, module setup, UI work, scene readiness,
  prerequisites, handoff, and first destination Update. Frame-budget spans are elapsed time, not CPU.
- Normal packaging requires the DLL, `ZeepCentraal.Optikist.loading`, and
  `ZeepCentraal.Optikist.occlusion`. Missing artifacts fail packaging; damaged installations retain
  runtime fallback. Loading assets rebuild from the beta export with Unity 2021.3.10f1.
- Workshop detail requests use batches of at most 50 with no more than two requests in flight and a
  15-second soft timeout. Valid cached metadata remains usable when Steam is slow or offline.
- v14/v15 block loading batched to an internal 50 ms main-thread budget.
- Allocation-reduced legacy CSV parsing with vanilla fallback for unsupported or malformed rows.
- Per-ghost network transform pooling, bounded to 64 retained objects.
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

## Experimental options

Experimental options default off:

- Distant remote suspension raycasts use deterministic frame phases after 40 m. Wheel rotation stays
  per-frame; near/camera-followed ghosts, power-up changes, settings changes, and teleports update
  immediately.
- Realtime reflection probe switches from `EveryFrame` to `ViaScripting`, renders immediately after
  activation/settings/movement, then caps at 10 Hz. Unfinished renders are never duplicated.
- Scripted reflection probes can use `IndividualFaces` time slicing.
- Camera-origin racer reflections move the actual realtime probe and its influence volume to the
  active player camera. Capture uses `AllFacesAtOnce` so every cubemap face shares one origin.
  Renderer-only proxies inject the local racer while driving or in offline photo mode, and the
  currently spectated built-in racer in online photo mode. A capture-only layer keeps proxies hidden
  from player/photo cameras and prevents recursive reflection sampling.
- Static level mesh combining replaces compatible repeated renderers with spatially chunked combined
  meshes after level construction and before gameplay starts. Default 64 m chunks, four-renderer
  minimum, 60,000-vertex outputs, and an internal 50 ms loading-frame budget reduce draw submissions while
  preserving source colliders and scripts. Original renderers restore on disable, failure, unload,
  or plugin shutdown.
- Dynamic occlusion culling builds a per-gameplay-camera 256/512/1024 Hi-Z depth pyramid and tests
  opaque/cutout level renderer bounds asynchronously. Two fresh hidden results from every relevant
  camera are required before raster suppression. Shadows remain enabled; reflection, thumbnail, and
  unrelated cameras see restored geometry. Default: 512 px, 2,048 queries/camera every two frames,
  15 m minimum distance. `LevelEditor2` and `WorkshopEditor` bypass this first version.
- Far-light distance checks can use deterministic phases instead of random polling.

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

Open ZeepSDK's in-game mod settings panel and select **Optikist**.

Five tabs keep navigation usable at lower resolutions:

- **General:** Enable Mod; Game Launch; Levels; Dynamic Occlusion.
- **Online:** Remote Player Soapboxes; Distant Wheel Suspension.
- **Lights:** Light Updates; Custom Light Limits; Distant Light Updates.
- **Reflections:** Skip Re-render; Cleanup Cubemaps; Sky Quality; Accurate Reflections.
- **Experimental:** reflection throttling/time slicing (off by default), plus Diagnostics.

Wheel distance presets are Performance (16 m), Balanced (32 m, default), High (64 m),
Very High (80 m), and Extreme (128 m). Wheel update intervals are Performance (30 frames),
Balanced (15), High (4, default), and Very High (2). Shadow-face presets are Performance (6),
Balanced (12, default), High (18), and Extreme (32).
Individual config entries now use the short on-screen titles, without numeric prefixes.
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

Requirements: Windows .NET 8 SDK and Unity 2021.3.10f1, matching Zeepkist's runtime exactly.

To build the consolidated UI locally from your own v18 AssetRipper export:

```powershell
./build.ps1 -LoadingSourceAssets 'X:\Unity Asset Ripper\v18_0\Zeepkist\ExportedProject\Assets'
```

Extracted art/fonts, generated prefab, and bundle stay Git-ignored. **Verify redistribution
permission before publishing these game assets.** No such permission is assumed by this repo.
The UI bundle retains the original English font glyphs; unrelated localization fallback fonts
are excluded. Game/catalog translations are unchanged. For an editor-rendered UI preview:

```powershell
./build-loading-ui.ps1 -SourceAssets 'X:\Unity Asset Ripper\v18_0\Zeepkist\ExportedProject\Assets' -Preview
```

```powershell
./build.ps1 -ZeepkistPath 'D:\SteamLibrary\steamapps\common\Zeepkist'
```

Without `-ZeepkistPath`, artifacts are written to `artifacts\performance-mod`:

```text
ZeepCentraal.Optikist.dll
ZeepCentraal.Optikist.occlusion
ZeepCentraal.Optikist.loading  (when built; required for consolidated loading)
```

Manual installation: copy the DLL and available bundles into:

```text
<Zeepkist>\BepInEx\plugins\
```

Do not copy `ZeepSDK.dll` from build output. Install ZeepSDK separately through normal mod tooling.
Both build scripts install directly into `plugins`, reject duplicate copies in child directories,
and require Zeepkist to be closed. Existing DLL/bundle pairs are backed up under
`BepInEx\backups\performance-<id>` before replacement; installed SHA-256 hashes are verified.
Missing/incompatible occlusion bundle disables only experimental dynamic occlusion module.
Bundle compatibility is checked before Unity's native loader is called. Failed loads remain disabled
until settings change, preventing per-frame native error stacks and frame-rate collapse.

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

Harmony targets are resolved independently. Fast game load validates its complete launch contract
and rejects foreign prefixes/transpilers on launch targets before taking ownership; mismatch restores
vanilla loading. Other missing methods or mismatched transpiler patterns disable only affected module
and leave vanilla code active. Plugin unload restores patched methods, renderer
materials, rigidbody flags, Hx state, probe modes, and callbacks where Unity object still exists.

Build/tests validate managed behavior and V18 patch structure. FPS, GPU time, crowded 63-player lobby
behavior, and visual parity still require live-game profiling with Unity Profiler and representative
levels/scenes.

## Uninstall

Delete:

```text
<Zeepkist>\BepInEx\plugins\ZeepCentraal.Optikist.dll
<Zeepkist>\BepInEx\plugins\ZeepCentraal.Optikist.occlusion
```

If installed, remove experimental spike files separately:

```text
<Zeepkist>\BepInEx\plugins\ZeepCentraal.Raykist.dll
<Zeepkist>\BepInEx\plugins\ZeepCentraal.Raykist.dxr
```

Optionally delete BepInEx config and metadata cache files. No game files are modified.
