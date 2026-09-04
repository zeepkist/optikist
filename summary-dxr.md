# Zeepkist Performance DXR Spike v0.1.0 — native implementation summary

## Dependency and scope

`ZeepCentraal.ZeepkistPerformance.DxrSpike` is functionally independent: main Performance Mod is a BepInEx soft dependency, and DXR code calls no main-plugin API. Peak performance assumes Performance Mod v1.2.1, or equivalent native Zeepkist changes, remains enabled.

Relationship:

- DXR directly samples `SkyboxManager.Current.cubemap` for ray misses. Main mod's runtime cubemap ownership, cleanup, and configurable resolution affect that miss source.
- Main ghost pooling/fade/particles/ragdoll work reduces CPU/GC/physics pressure.
- Main custom direct-light, shadow-face, and Hx budgets reduce GPU work competing with DXR dispatch/composite.
- Main loading and reflection lifecycle work reduces stalls and retained memory around scene transitions.
- DXR does not duplicate these optimizations. Running DXR alone preserves vanilla costs outside its own render pass.

DXR goal is off-screen reflection quality, not guaranteed higher FPS. Hardware ray tracing adds GPU and VRAM cost. Budgets bound that cost; live profiling decides feasibility.

Cost tags: `[CPU]`, `[GPU]`, `[GC]`, `[RAM]`, `[VRAM]`, `[I/O]`.

Evidence labels:

- **Inspected:** behavior read from current C#/ShaderLab/HLSL implementation.
- **Calculated:** deterministic resource/work relationship.
- **Expected:** effect requiring live game/driver profiling.
- **Measured:** reserved for profiler results. Build success is not a performance measurement.

## Settings contract

| Setting | Default | Normalized range/values | Modification |
|---|---:|---|---:|
| `Enabled` | `false` | Boolean | 1 |
| `RenderScale` | `0.5` | 0.25, 0.5, 1.0 | 14 |
| `MaxRayDistance` | `64` | 8–256 m | 12 |
| `SmoothnessThreshold` | `0.8` | 0.5–1.0 | 12, 16 |
| `GeometryRadius` | `128` | 32–512 m | 7 |
| `GeometryRecenterDistance` | `32` | 8–128 m; at most half radius | 9 |
| `MaxTracedTriangles` | `2,000,000` | 100,000–10,000,000 | 7 |
| `ReplaceRealtimeProbe` | `true` | Boolean | 18 |
| `DebugView` | `Composite` | `Composite`, `DXR Only`, `Hit Mask` | 17 |
| `DiagnosticLogging` | `true` | Boolean | 19 |

`DxrConfigService` uses one BepInEx `ConfigEntry<T>` store and exposes it through `ZeepSDK.Settings.SettingsApi.ConfigureModSettingsTabs`. No JSON or alternate settings fallback exists.

## Current hard limits

- Static opaque active-scene `MeshRenderer` + `MeshFilter` geometry only.
- No `SkinnedMeshRenderer`: no racers, characters, skinned ghosts, or animated skinned props.
- No non-kinematic rigidbodies, dynamic objects, transparent/cutout materials, particles, trails, UI, editor gizmos, or reflection proxies.
- No stochastic rough reflections, denoising, global illumination, multiple bounces, transparent hits, DXR shadows, DXR volumetrics, or Hx integration.
- One active deferred gameplay/photo camera only; split-screen bypasses DXR.
- `GameScene` only.
- Requires 64-bit Windows, DXR-capable GPU/driver, Direct3D 12, and user-supplied `-force-d3d12` launch option.
- AssetBundle is built with Unity 2021.3.21f1; Zeepkist runtime is 2021.3.10f1. Successful bundle/build does not prove cross-patch runtime compatibility.
- No FPS improvement is claimed. Compare GPU time, VRAM, build stalls, and visual output against realtime cubemap probe in live game.

## Modifications

### 1. Capability and runtime gates

- **Target:** `DxrRuntime.Tick()`, `DxrCapability.Evaluate(...)`, `PlayerManager.cameraPlayer1` through `cameraPlayer4`, and active scene/camera state.
- **Problem:** Unity experimental DXR APIs can fail or behave incorrectly on unsupported platform, graphics API, render path, scene, or multi-camera layout. `[CPU] [GPU]`
- **Change:** remain inert unless setting enabled, active scene is `GameScene`, process is 64-bit Windows, API is `Direct3D12`, `SystemInfo.supportsRayTracing` is true, exactly one active player camera exists, and camera uses deferred shading. Log once when actionable platform/API/capability/camera-path failure changes, including `-force-d3d12` guidance for D3D12.
- **Performance reason:** avoids allocating/loading DXR resources and issuing unsupported GPU work. **Expected** disabled/unsupported path matches vanilla rendering cost except small gate polling.
- **Native implementation:** perform capability check before feature/resource creation; expose reason in graphics UI; require restart for graphics API change.
- **Preserve:** vanilla rendering, split-screen, unsupported scenes, and user-controlled launch arguments. Never relaunch game automatically.

### 2. Unity 2021.3 DXR AssetBundle contract

- **Target:** `DxrAssets.Load()`, `build-dxr-spike.ps1`, and `DxrAssetBundleBuilder.BuildFromCommandLine()`.
- **Problem:** `RayTracingShader` and compatible ShaderLab ray-tracing passes must be authored/compiled by Unity; managed DLL alone cannot provide renderer. `[I/O] [RAM]`
- **Change:** build Windows64/D3D12 bundle `zeepkist.performance.dxr` containing `DxrReflections.raytrace`, `ZeepCentraal/DXR/Capture`, and `Hidden/ZeepCentraal/DXR/Composite`; load from plugin directory and fail closed if missing/incompatible.
- **Performance reason:** no direct speed gain; strict packaging prevents partial renderer activation and leaked resources after load failure.
- **Native implementation:** ship shaders with game player build to remove AssetBundle patch-version risk; validate shader availability before enabling UI state.
- **Preserve:** normal Performance Mod artifact/build remains independent; missing bundle leaves vanilla rendering.

### 3. Camera command-buffer integration

- **Target:** `DxrFrameRenderer.Attach()`, `DxrCameraHook.OnPreRender()`, and `CameraEvent.BeforeImageEffectsOpaque`.
- **Problem:** ray dispatch requires current camera matrices/G-buffer and must composite before opaque image effects. `[CPU] [GPU]`
- **Change:** add one owned command buffer to active camera; request depth texture only if absent; prepare commands in `OnPreRender`; remove buffer and restore only owned depth flag on detach.
- **Performance reason:** inserts DXR at deterministic point without extra camera or full raster pass. **Expected** command construction and dispatch cost each rendered frame.
- **Native implementation:** integrate into built-in deferred camera renderer immediately after G-buffer availability and before image effects.
- **Preserve:** existing camera command buffers, pre-existing depth mode, resolution, viewport, and image-effect order.

### 4. Static opaque geometry eligibility filtering

- **Target:** `DxrGeometryBuilder.TryCreateCandidate(MeshRenderer, out Candidate)` and `DxrMaterialMapper.IsOpaque(Material)`.
- **Problem:** tracing all loaded renderers exceeds prototype correctness, triangle, build-time, and VRAM budgets. `[CPU] [RAM] [VRAM]`
- **Change:** include only enabled active-scene `MeshRenderer` with non-empty `MeshFilter`, all-opaque materials, eligible layer, and no non-kinematic parent `Rigidbody`. Exclude player/soapbox/character/ragdoll/ghost/UI/particle layers and owned proxies.
- **Performance reason:** removes unsupported geometry before material/proxy/RTAS allocation. **Expected** lower scan aftermath, build time, AS size, and ray traversal cost.
- **Native implementation:** maintain renderer database from scene/level construction events; classify material/render flags once rather than `Resources.FindObjectsOfTypeAll` per rebuild.
- **Preserve:** raster renderers and source objects are never modified.

### 5. Capture-only geometry and material proxies

- **Target:** `DxrGeometryBuilder.CreateNextProxy()` and ray-tracing pass `ZeepCentraalDxrCapture`.
- **Problem:** game materials lack required ray-tracing ShaderLab pass; source renderers cannot be inserted reliably into manual AS. `[CPU] [RAM] [VRAM]`
- **Change:** create hidden child GameObject per selected renderer; share mesh; replace materials with DXR capture materials; disable raster shadows, light probes, reflection probes, motion vectors, and dynamic occlusion. Capture shader exposes only ray-tracing pass, so proxy does not rasterize to player camera.
- **Performance reason:** enables hardware hits without duplicating mesh asset data or raster draw passes. Proxies still add GameObjects, renderers, materials, and AS instances. **Expected** memory/CPU overhead.
- **Native implementation:** add proper ray-tracing pass to native materials and insert source renderer directly where Unity API permits; avoid proxy hierarchy.
- **Preserve:** source transform through identity child, source mesh ownership, raster appearance, physics, and scripts.

### 6. Approximate material mapping

- **Target:** `DxrMaterialMapper.GetOrCreate(Material)`, `DxrMaterialPolicy.Map(...)`, and `DxrReflectionClosestHit`.
- **Problem:** game shaders expose different property names; full lighting model is unavailable in spike. `[CPU] [GPU] [RAM]`
- **Change:** cache one capture material per source material instance. Read `_BaseColor`/`_Color`, `_BaseMap`/`_MainTex`, UV scale/offset, `_Metallic`, `_Smoothness`/`_Glossiness`, and `_EmissionColor`; clamp values; closest-hit returns approximate diffuse + metallic/smooth specular + emission.
- **Performance reason:** material cache avoids duplicate runtime materials; simplified hit shading limits shader work. **Expected** lower cost than full PBR, with visible mismatch risk.
- **Native implementation:** share native material buffers/textures and implement exact Zeepkist BRDF only after feasibility profiling.
- **Preserve:** source materials/textures; mapped materials are owned and destroyed by DXR builder.

### 7. Deterministic radius and triangle-budget selection

- **Target:** `DxrGeometryBuilder` candidate sorting/selection and `DxrGeometrySelector` policy tests.
- **Problem:** unbounded scene geometry makes AS build time, AS memory, and ray traversal unpredictable. `[CPU] [RAM] [VRAM] [GPU]`
- **Change:** rank by squared distance from camera center to renderer bounds, then Unity instance ID; include within `GeometryRadius` (default 128 m) until `MaxTracedTriangles` (default 2,000,000) is exhausted; skip candidates that cannot fit remaining budget.
- **Performance reason:** bounds selected triangle count and makes rebuild output stable. **Expected** bounded AS pressure; renderer count and mesh complexity still affect cost.
- **Native implementation:** spatial index static level geometry; query radius; apply explicit triangle/instance/BLAS budgets.
- **Preserve:** source order-independent deterministic selection and full raster fallback outside traced set.

### 8. Four-millisecond incremental proxy preparation

- **Target:** `DxrGeometryBuilder.Tick()` scanning and proxy-creation stages.
- **Problem:** scanning thousands of renderers and creating proxies in one frame stalls main thread. `[CPU] [GC]`
- **Change:** process scan/sort/proxy preparation under 4 ms stopwatch budget per frame; suspend DXR composite and retain probe/raster fallback until ready.
- **Performance reason:** spreads managed/GameObject preparation across frames. **Expected** lower preparation spikes.
- **Native implementation:** perform pure geometry classification off-thread where Unity data permits; time-slice only Unity object work on main thread.
- **Preserve:** deterministic final selection. Important: final `RayTracingAccelerationStructure.Build()` remains synchronous and is not covered by 4 ms budget.

### 9. Movement-triggered AS recentering

- **Target:** `DxrRecenterScheduler` and `DxrRuntime.Tick()`.
- **Problem:** static radius centered forever misses new nearby geometry; rebuilding continuously causes stalls. `[CPU] [GPU] [VRAM]`
- **Change:** rebuild when camera moves `GeometryRecenterDistance` (default 32 m), but no more often than once every 2 seconds after completed build. Clamp recenter distance to at most half geometry radius. Restore realtime probe and suspend DXR composition during rebuild.
- **Performance reason:** amortizes rebuild cost while keeping local geometry window relevant. **Expected** occasional build spike and temporary fallback.
- **Native implementation:** incrementally update AS instances from spatial cells instead of full rebuild where API/data layout supports it.
- **Preserve:** first build occurs immediately after capability passes; failed/incomplete build never replaces probe output.

### 10. Manual ray-tracing acceleration-structure ownership

- **Target:** `RayTracingAccelerationStructure.AddInstance(...)`, `Build()`, `GetSize()`, and `Release()` in `DxrGeometryBuilder`.
- **Problem:** ray dispatch needs explicit traceable instance set and deterministic resource lifetime. `[CPU] [GPU] [VRAM]`
- **Change:** create manual AS; add each proxy submesh with `Enabled | ClosestHitOnly`; build once per selected window; expose only after ready; release before replacement/unload/fault. Log renderer count, triangle count, AS MiB, and synchronous build milliseconds when diagnostics enabled.
- **Performance reason:** manual ownership bounds content and prevents accumulation. Build and traversal remain hardware/driver costs. **Measured** values must come from logs/profiler.
- **Native implementation:** retain/reuse BLAS for immutable meshes and update TLAS transforms/instances incrementally.
- **Preserve:** empty geometry keeps fallback active; no stale AS is dispatched.

### 11. Deferred depth/G-buffer reconstruction

- **Target:** ray-generation shader inputs `_CameraDepthTexture`, `GBuffer1`, `GBuffer2`, inverse GPU projection, and camera-to-world matrix.
- **Problem:** reflection ray requires world-space surface position, normal, smoothness, and view direction without rerendering scene. `[GPU]`
- **Change:** sample deferred depth and normal; reconstruct view/world position; read smoothness/specular from G-buffer; reject invalid depth/normal.
- **Performance reason:** reuses existing deferred buffers instead of geometry prepass. **Expected** texture/matrix cost per DXR pixel.
- **Native implementation:** use renderer's canonical G-buffer decode functions/macros to ensure platform/reversed-Z compatibility.
- **Preserve:** source G-buffer and camera target; shader reads only.

### 12. One perfect-specular reflection ray per eligible pixel

- **Target:** `DxrReflectionsRaygen()` and `TraceRay(...)`.
- **Problem:** multiple stochastic rays and rough reflection integration exceed spike budget. `[GPU]`
- **Change:** if G-buffer smoothness is at least `SmoothnessThreshold` (default 0.8), cast one reflected ray from normal-offset surface; cull back faces; cap `TMax` at `MaxRayDistance` (default 64 m). Ineligible pixels write empty result.
- **Performance reason:** bounds ray count to at most scaled target pixels and one ray each; threshold skips rough surfaces. **Calculated** dispatch size follows render scale squared; traversal cost remains scene/hardware dependent.
- **Native implementation:** retain simple mode as quality tier; add rough/denoised paths only after separate design and budget.
- **Preserve:** no GI, shadow, bounce, or transparent ray side effects.

### 13. Existing sky cubemap for ray misses

- **Target:** `SkyboxManager.Current.cubemap`, `_SkyCubemap`, and `DxrReflectionMiss()`.
- **Problem:** rays leaving selected geometry need environment result; black misses create holes. `[GPU] [VRAM]`
- **Change:** sample current Zeepkist sky cubemap in ray direction at mip 0; use owned 1 x 1 black cubemap only when sky source is unavailable.
- **Performance reason:** reuses existing environment texture rather than generating second environment capture. **Expected** one cubemap sample per miss.
- **Native implementation:** bind authoritative sky/environment reflection texture with explicit lifetime notifications.
- **Preserve:** main mod cubemap resolution/ownership semantics; DXR never destroys game sky cubemap.

### 14. Scaled reflection and metadata targets

- **Target:** `DxrFrameRenderer.EnsureTargets()`.
- **Problem:** full-resolution DXR ray count and half-float targets can be expensive. `[GPU] [VRAM]`
- **Change:** allocate scaled `ARGBHalf` reflection plus `RGHalf` metadata at 0.25, 0.5, or 1.0 camera resolution; default 0.5; random-write enabled; no mipmaps; recreate on resolution/scale change.
- **Performance reason:** width/height scale changes pixel/ray count quadratically: 0.5 scale = 25% pixels, 0.25 = 6.25%, 1.0 = 100%. Target base payload is approximately 12 bytes per scaled pixel before driver overhead (8-byte ARGBHalf + 4-byte RGHalf). **Calculated**.
- **Native implementation:** allocate from render-target pool and expose dynamic-resolution policy.
- **Preserve:** source camera resolution and target ownership; old textures released/destroyed before replacement.

### 15. Depth/normal-aware bilateral upscale

- **Target:** `Hidden/ZeepCentraal/DXR/Composite` `AccumulateSample()`.
- **Problem:** bilinear upscale bleeds reflections across depth and normal edges. `[GPU]`
- **Change:** gather four neighboring low-resolution reflection/metadata samples; weight by depth difference and normal dot product; normalize accepted result.
- **Performance reason:** improves reduced-resolution quality with fixed four-sample cost per output pixel. This is quality/cost tradeoff, not free optimization. **Expected** cheaper than full-resolution ray dispatch.
- **Native implementation:** integrate with temporal/dynamic-resolution system if added; validate G-buffer normal decode.
- **Preserve:** no history buffer or denoiser state.

### 16. G-buffer specular/smoothness/Fresnel composite

- **Target:** composite shader final pass.
- **Problem:** replacing camera color directly ignores material response and over-applies reflections. `[GPU]`
- **Change:** copy camera target into temporary full-resolution `ARGBHalf`, derive F0 from G-buffer specular, Schlick-like Fresnel from normal/view direction, smoothness weight above threshold, and hit/miss metadata; lerp original camera color to DXR result.
- **Performance reason:** fixed full-screen copy plus composite allows rays to remain restricted to smooth surfaces while retaining plausible weighting. Temporary target adds about 8 bytes per full-resolution pixel before driver overhead. **Calculated** resource size; **expected** extra fullscreen GPU cost.
- **Native implementation:** composite in deferred lighting/reflection stage to avoid copying camera target where possible.
- **Preserve:** original frame alpha and pixels with zero eligible/hit weight.

### 17. Diagnostic output views

- **Target:** `DxrDebugView` and composite shader `_DebugView`.
- **Problem:** visual proof must distinguish hardware result from normal probe/screen-space output. `[GPU]`
- **Change:** `Composite` shows final result; `DXR Only` shows raw reflection; `Hit Mask` shows traced hits, sky misses, and skipped pixels.
- **Performance reason:** diagnostics do not improve performance; they support correctness and cost analysis. Debug output still dispatches DXR.
- **Native implementation:** keep developer-only render-debug modes outside normal user quality controls.
- **Preserve:** option changes rebuild command state safely.

### 18. Realtime reflection-probe suspension and exact restoration

- **Target:** private `SkyboxManager.reflectionProbe_realTime` through `DxrProbeSuspension`.
- **Problem:** running realtime six-face cubemap and DXR simultaneously duplicates reflection cost. `[CPU] [GPU] [VRAM]`
- **Change:** when DXR geometry is ready and `ReplaceRealtimeProbe == true`, capture probe `activeSelf`, `enabled`, refresh mode, time-slicing mode, and transform; disable component only. Restore exact snapshot before rebuild, setting change, camera change, scene unload, failure, or plugin unload.
- **Performance reason:** removes realtime cubemap update while DXR output is available. Static environment probe remains fallback. **Expected** offsets part of DXR cost.
- **Native implementation:** reflection system should arbitrate one active dynamic reflection provider and own fallback transition.
- **Preserve:** probe GameObject state, modes, transform, static probes, and raster fallback during DXR unavailability.

### 19. Resolution handling, cleanup, fault containment, and profiling

- **Target:** `DxrRuntime.TearDownSession()`, `DxrFrameRenderer.Dispose()`, `DxrGeometryBuilder.Dispose()`, `DxrAssets.Dispose()`, scene unload, option changes, and profiler samples.
- **Problem:** camera/resolution/scene churn can leak command buffers, targets, proxies, materials, AssetBundle assets, or AS resources; partial faults can leave probe disabled. `[CPU] [RAM] [VRAM]`
- **Change:** recreate targets on size change; detach owned command buffer/hook; restore probe first; release AS, targets, proxy objects/materials, fallback sky, composite material, and bundle; reset recenter state. Runtime exception tears session down and leaves feature faulted/inert until option/session reset. Mark AS build, ray dispatch, and composite with profiler samples; optionally log capabilities and resource counts/sizes.
- **Performance reason:** returns resources to baseline across repeated transitions and makes objective cost visible. No direct FPS claim.
- **Native implementation:** use one disposable renderer owner with ordered shutdown: stop dispatch, restore fallback, detach camera, release GPU resources, release Unity objects/assets.
- **Preserve:** vanilla renderer remains active after any unsupported state or failure.

## Native integration order

1. **Capability gate:** validate Windows64, D3D12, DXR, one deferred camera, supported scene; allocate nothing on failure.
2. **Geometry database:** classify static opaque renderers/materials during level construction; maintain spatial index and immutable mesh/material records.
3. **Incremental RTAS build:** select by radius/budgets; reuse mesh BLAS; time-slice main-thread work; expose only complete AS.
4. **Camera dispatch:** bind current deferred buffers, matrices, AS, sky, settings, and scaled targets at `BeforeImageEffectsOpaque` equivalent.
5. **Composite:** bilateral upscale then material-aware reflection blend; retain diagnostic views for development.
6. **Probe fallback:** disable realtime probe only after DXR ready; restore before any rebuild/failure/unsupported transition.
7. **Cleanup:** stop dispatch and restore probe before releasing AS, targets, materials, proxies, shaders, or scene data.

## Native validation checklist

- Launch D3D11, unsupported GPU, missing/incompatible shader assets, forward camera, no camera, and split-screen. Confirm vanilla rendering and no retained resources.
- Launch with `-force-d3d12` on DXR hardware. Log exact graphics device/API, Unity version, capability result, camera path, target resolution, renderer/triangle counts, AS MiB, and build time.
- Use mirror test scene with distinctive off-screen static geometry. Verify hit mask and `DXR Only` prove non-screen-space hits.
- Compare 0.25/0.5/1.0 scale and smoothness/ray/geometry budgets. Record dispatch, composite, AS build, total GPU frame time, main-thread time, `GC.Alloc`, and VRAM.
- Drive across recenter boundaries; confirm no rebuild more often than two seconds, probe fallback during build, no dispatch against incomplete AS, and deterministic selected geometry.
- Change resolution, camera mode, skybox, settings, and levels repeatedly. Verify camera command-buffer count, depth flags, proxies, materials, targets, bundle, AS, and probe state return to baseline.
- Compare against vanilla realtime probe and main Performance Mod enabled/disabled. Report quality and cost separately; do not label build/test success as runtime compatibility or FPS gain.
