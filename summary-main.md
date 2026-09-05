# Zeepkist Performance Mod v1.5.1 — native implementation summary

## Purpose and architecture

This document describes every optimization demonstrated by `ZeepCentraal.ZeepkistPerformance` against Zeepkist V18.

Harmony patches are compatibility prototypes. Native Zeepkist implementation should move equivalent logic into each owning game class, expose typed state directly, and remove Harmony/reflection access. Preserve serialized level data, network packets, send rates, enabled gameplay physics, material emission, and user graphics settings.

Cost tags: `[CPU]`, `[GPU]`, `[GC]`, `[RAM]`, `[VRAM]`, `[I/O]`.

Evidence labels:

- **Inspected:** observed in exported V18 C# or scene/prefab data. Not a runtime benchmark.
- **Calculated:** deterministic size or work calculation from inspected data.
- **Expected:** performance effect requiring live profiling.
- **Measured:** reserved for profiler results. No FPS gain is claimed by this document.

## Baseline evidence

- **Inspected:** 63 remote racers can contain 756 rigidbodies, 252 wheel components, and 3,717 renderers.
- **Inspected:** asset library contains 815 `LampBrightness` components with `useScaling == false`.
- **Inspected:** ghost fade code repeatedly creates/assigns material arrays; interpolation creates `TrackedPosition` objects as network state arrives.
- **Inspected:** disabled remote particles still create pools; disabled online physics leaves remote ragdoll bodies simulated.
- **Inspected:** custom point/spot blocks use `Streetlamp` settings and can enable Unity lights, soft shadows, and Hx volumetrics simultaneously.
- **Inspected:** runtime reflected-sky cubemap defaults to 2048 x 2048 RGBA across six faces.
- **Calculated:** `2048 * 2048 * 4 bytes * 6 faces = 100,663,296 bytes = 96 MiB` raw texel payload for one mip level. Driver padding, staging, duplicate cubemaps, and render targets can add more.
- **Expected:** gains vary with level library, player count, visible lights, GPU, resolution, and graphics settings. Validate CPU time, GPU time, GC allocation, and memory separately.

## Settings contract

`PerformanceOptions.Normalize()` clamps values. Defaults marked experimental remain disabled.

| Setting | Default | Valid range/values | Modification |
|---|---:|---|---:|
| `Enabled` | `true` | Boolean | Infrastructure |
| `EnableFastGameLoad` | `true` | Boolean; latched per launch | 1 |
| `EnableLevelLoadBatching` | `true` | Boolean | 2 |
| `LevelLoadBudgetMs` | `8` | 1–50 ms | 2 |
| `EnableInterpolationPooling` | `true` | Boolean | 4 |
| `EnableFadeMaterialCaching` | `true` | Boolean | 5 |
| `EnableDisabledParticleSuspension` | `true` | Boolean | 6–7 |
| `EnableDisabledRagdollSuspension` | `true` | Boolean | 8 |
| `EnableVolumetricStateSync` | `true` | Boolean | 10, 13–14 |
| `EnableInactiveVolumetricLightSuspension` | `true` | Boolean | 12 |
| `EnableIdleLampWatcherSuspension` | `true` | Boolean | 15 |
| `EnableLogicLightChangeDetection` | `true` | Boolean | 16 |
| `EnableCustomLightBudget` | `true` | Boolean | 17–19 |
| `MaxCustomDirectLights` | `48` | 0–256 | 17 |
| `MaxCustomVolumetricLights` | `12` | 0–128 | 18 |
| `CustomLightShadowFaceBudget` | `12` | 0–384 | 19 |
| `EnableReflectionStateGuards` | `true` | Boolean | 21 |
| `EnableOwnedCubemapCleanup` | `true` | Boolean | 22 |
| `ReflectedSkyCubemapResolution` | `2048` | 256, 512, 1024, 2048 | 22 |
| `EnableDistantWheelPhysicsLod` | `false` | Boolean; experimental | 9 |
| `WheelPhysicsLodStartDistance` | `40` | 5–500 m | 9 |
| `DistantWheelRaycastInterval` | `4` | 2–16 frames | 9 |
| `EnableRealtimeProbeThrottling` | `false` | Boolean; experimental | 23 |
| `RealtimeProbeUpdatesPerSecond` | `10` | 1–60 Hz | 23 |
| `RealtimeProbeMovementThreshold` | `1` | 0.05–100 m | 23 |
| `EnableScriptedProbeTimeSlicing` | `false` | Boolean; experimental | 24 |
| `EnableCameraOriginRacerReflections` | `false` | Boolean; experimental | 25–26 |
| `EnableStaticLevelMeshCombining` | `false` | Boolean; experimental | 27 |
| `StaticMeshCombineChunkSize` | `64` | 32, 64, 128, 256 m | 27 |
| `StaticMeshCombineBuildBudgetMs` | `4` | 1–20 ms | 27 |
| `StaticMeshCombineMinRenderers` | `4` | 2–64 | 27 |
| `EnableDynamicOcclusionCulling` | `false` | Boolean; experimental | 28 |
| `DynamicOcclusionDepthResolution` | `512` | 256, 512, 1024 | 28 |
| `DynamicOcclusionQueriesPerCamera` | `2048` | 128–8192 | 28 |
| `DynamicOcclusionQueryIntervalFrames` | `2` | 1–8 frames | 28 |
| `DynamicOcclusionMinimumDistance` | `15` | 0–100 m | 28 |
| `EnableLightLodScheduler` | `false` | Boolean; experimental | 20 |
| `LightLodIntervalFrames` | `4` | 2–16 frames | 20 |
| `LogStartupSummary` | `true` | Boolean | Infrastructure |

Zero custom-light budgets disable that contribution while leaving lamp mesh/material emission unchanged. Disabling `EnableCustomLightBudget` restores current vanilla-effective light state.

## Modifications

### 1. Bounded fast-game-load pipeline and schema-v2 metadata cache

- **Target:** boot `LoadIntroScene2`, `GameLoader.BeginLoading()`, startup folder/replay/cosmetic work, and `LevelManager.LoadAllLevels(UnityAction<float,string>)`.
- **Problem:** synchronous boot scenes, unawaited replay conversion, repeated directory walks, quadratic Workshop reconciliation, full metadata parsing, and unbounded Unity registration create long main-thread stalls. Workshop progress ends before expensive directory processing, leaving UI apparently stuck near 89%. `[CPU] [GC] [I/O]`
- **Change:** use asynchronous boot-scene loading and staged launch coordination. Background work uses one sequential disk/parser worker; Steam details use 50-item batches with at most two requests in flight and 15-second soft timeouts. Unity object work runs on main thread in 4 ms slices. Local/Workshop catalog state builds off-side and commits transactionally. Progress reports real cache, replay, cosmetics, file, Steam, registration, persistence, and launcher work through existing loading UI, monotonically advancing at most five percentage points per frame.
- **Cache:** schema-v2 `BepInEx/config/ZeepCentraalPerformance/level-metadata-cache.json` stores level plus Workshop records. Fingerprints cover normalized path, level/index and Workshop metadata state, schema, and game assembly MVID. Schema-v1 level entries remain readable and migrate on successful write. Corrupt/stale data becomes a miss; failed and blank-UID records are never cached; unseen files and unsubscribed items are pruned.
- **Performance reason:** cold loading bounds main-thread slices; warm loading avoids repeated reads/parsing/Steam requests; accurate progress exposes unavoidable native/API waits. **Expected**, library and storage dependent.
- **Native implementation:** make launch coordinator and plain metadata DTOs game-owned, retain bounded worker/Steam queues and transactional catalog swap, and publish typed progress events without Harmony/reflection.
- **Preserve:** Steam failure behavior, progression/unlock semantics, replay best-time selection, cosmetics ordering, filesystem ordering, duplicate-UID precedence, UID override, medal defaults, vanilla-compatible Workshop cache, and clean vanilla fallback.

### 2. Time-budgeted v14/v15 block construction

- **Target:** `GeneralLevelLoader.PrimeGeneric(string)`, `GeneralLevelLoader.DoLoad_v14()`, and `GeneralLevelLoader.DoLoad_v15()`.
- **Problem:** vanilla yield threshold follows `Time.smoothDeltaTime`, causing frequent yields and variable loading throughput. `[CPU]`
- **Change:** initialize `lastInterval` at load start; construct blocks in source order until configured `LevelLoadBudgetMs` expires; yield after current block.
- **Performance reason:** replaces frame-time-derived batching with predictable, configurable load-frame work. A higher effective budget can reduce yields; a lower budget can reduce loading-frame stalls. **Expected**; total block work remains similar.
- **Native implementation:** use an explicit stopwatch/deadline inside both loaders instead of frame-time proxy state.
- **Preserve:** block order, block contents, version-specific paths, and one-block completion before yielding.

### 3. Automatic allocation-reduced legacy CSV parser

- **Target:** `Extensions.FastCSVSplit(string)`.
- **Problem:** legacy rows allocate through general parsing paths. `[CPU] [GC]`
- **Change:** while plugin is enabled, scan commas/quoted fields directly and allocate only result strings/array. Reject unsupported or malformed shapes and execute vanilla parser unchanged. No separate setting exists.
- **Performance reason:** reduces temporary allocations and parser overhead for valid legacy rows. **Expected** during legacy level loads.
- **Native implementation:** replace hot parser with a span/index scanner; retain a tested compatibility fallback until all historical row shapes are covered.
- **Preserve:** valid output parity, empty fields, quoted commas, doubled quotes, and vanilla malformed-input behavior.

### 4. Bounded online-ghost interpolation object pooling

- **Target:** `NetworkedZeepkistGhost.AddInterpolatedState(...)`, `NetworkedZeepkistGhost.Update()`, and `NetworkedZeepkistGhost.Reset(Vector3, Quaternion)`.
- **Problem:** each received/interpolated state creates `NetworkedZeepkistGhost.TrackedPosition`; crowded sessions amplify allocation and GC frequency. `[CPU] [GC] [RAM]`
- **Change:** maintain one pool per ghost; reset every field before return; reclaim consumed and reset entries; retain at most 64 objects per ghost.
- **Performance reason:** converts recurring network-state allocations into bounded reuse. **Expected** lower `GC.Alloc` and collection spikes.
- **Native implementation:** make the ghost own a fixed-capacity free list or ring buffer; recycle at the exact consume/reset point.
- **Preserve:** interpolation ordering, timestamps, velocity/steering state, reset pose, and network format.

### 5. Cached ghost fade arrays and transition-only renderer writes

- **Target:** `FadeGhostModel.DoSetup()` and `FadeGhostModel.Update()`.
- **Problem:** fade path rebuilds material arrays and rewrites renderer materials, shadow modes, visibility, and color during steady state. `[CPU] [GC] [GPU]`
- **Change:** build faded `Material[]` arrays once per renderer layout; assign `sharedMaterials` only when fade mode changes; change alpha, shadow mode, and renderer visibility only when value changes; remove destroyed renderer entries; destroy owned fade material on lifecycle end.
- **Performance reason:** avoids per-frame arrays, native renderer calls, and material-state churn across up to thousands of remote renderers. **Expected** lower main-thread and GC cost; GPU image remains equivalent.
- **Native implementation:** cache normal/faded arrays inside `FadeGhostModel`; store last applied state; give runtime material explicit ownership.
- **Preserve:** fade curve, chat color, photo-mode behavior, shadow distance, hide-with-fade option, and original materials on disable/unload.

### 6. Disabled remote-particle pool destruction and deferred rebuild

- **Target:** `GeneralParticles.Awake()` and `GeneralParticles.Update()` for `ParticleType.OnlineGhost`.
- **Problem:** remote particle pools are populated and retained even when global particles or other-player particles are disabled. `[CPU] [RAM] [GPU]`
- **Change:** stop population, destroy pooled particle objects and holder, clear free lists, and skip updates while disabled. Recreate holder and repopulate once when settings re-enable particles.
- **Performance reason:** releases inactive GameObjects/components and prevents pool-building/update work. **Expected** lower memory and main-thread cost in crowded sessions.
- **Native implementation:** make particle setting transition an explicit suspend/resume lifecycle rather than polling a populated disabled pool.
- **Preserve:** configured pool size multiplied by current particle multiplier, emitter behavior after resume, and vanilla enabled output.

### 7. Empty particle bridge and inactive emitter suspension

- **Target:** `UnityParticlesBridge.Start()`, `UnityParticleCustomEmitter.Start()`, and `UnityParticleCustomEmitter.SetEmitting(bool)`.
- **Problem:** empty bridge callbacks and non-emitting custom emitters remain in Unity update lists. `[CPU]`
- **Change:** disable empty online bridge behavior; disable custom emitter component after startup when not emitting; re-enable before an active transition; restore callbacks when option/plugin disables.
- **Performance reason:** removes no-op per-frame managed callbacks multiplied by remote effects. **Expected** small CPU saving.
- **Native implementation:** register callbacks only while emitter has active work; use explicit state transition from particle owner.
- **Preserve:** emission start/stop timing and enabled behavior.

### 8. Disabled online-ragdoll physics suspension

- **Target:** `FakeRagdollManagerOnline.DoSetup()` and `FakeRagdollManagerOnline.Update()`.
- **Problem:** vanilla `online_disable_physics` can hide/avoid results while remote dynamic rigidbodies continue participating in simulation. `[CPU]`
- **Change:** capture original `isKinematic` and `detectCollisions` for base, arms, legs, and bottom bodies; zero velocities; set kinematic and collision-disabled while setting is active. Restore flags; call `ResetRagdollPose()` and `WarpInstantly()` when re-enabled.
- **Performance reason:** removes disabled remote bodies from dynamic integration and collision work. **Expected** lower `Physics.Simulate` cost, especially near 63 racers.
- **Native implementation:** suspend bodies directly when online physics setting changes; avoid per-frame flag writes.
- **Preserve:** original body flags, gameplay physics when enabled, visible pose continuity, and network state.

### 9. Experimental distant remote-wheel raycast scheduling

- **Target:** `Ghost_AnimateWheel_v16.Update()`.
- **Problem:** every remote wheel performs suspension raycasts each frame even when distant. 63 racers can expose 252 wheel components. `[CPU]`
- **Change:** beyond `WheelPhysicsLodStartDistance` (default 40 m), assign deterministic phases and reuse last hit for `DistantWheelRaycastInterval` frames (default 4). Force immediate raycast when near, first seen, teleported more than 5 m, power-up changes, or online-physics setting changes. Keep wheel pose interpolation and rotation every frame.
- **Performance reason:** reduces distant physics queries by approximately interval factor without freezing wheel animation. **Expected**; disabled by default due visual/ground-contact tradeoff.
- **Native implementation:** separate suspension sampling cadence from visual wheel animation and cache hit per wheel.
- **Preserve:** near/spectated behavior, teleport recovery, power-up wheel model, braking, rotation, and disabled-physics behavior.

### 10. Unified effective Unity/Hx light-state evaluation

- **Target:** `LightLOD.SetVolumetricsEnabledDisabled()` and post-state enforcement around `LightLOD.Update()`.
- **Problem:** Unity light, Hx light, and shadow states are calculated in separate paths; global/category/distance/online/logic settings can disagree. `[CPU] [GPU]`
- **Change:** calculate one `EffectiveLightState`: Unity light requires category, online-player allowance, distance, logic, and direct-budget permit; Hx additionally requires global/category volumetrics and block permission; regular and volumetric shadows require their complete global/category/direct-light gates.
- **Performance reason:** prevents disabled contributions from retaining render work and provides one state contract for later budgets. **Expected** CPU/GPU reduction where old states remained active.
- **Native implementation:** centralize policy in `LightLOD`; pass typed settings snapshot and budget permits; apply result once.
- **Preserve:** existing category mapping. Custom/logic lamps remain `Streetlamp`; material emission remains independent.

### 11. Redundant Unity/Hx native-property write elimination

- **Target:** light application paths used by `LightLOD.Update()`, `LightLOD.SetVolumetricsEnabledDisabled()`, logic lights, custom-light budget, and directional sun synchronization.
- **Problem:** assigning unchanged `Light.enabled`, `Light.shadows`, `Behaviour.enabled`, `HxVolumetricLight.Shadows`, and `ShadowCasting` still crosses managed/native boundaries and may trigger internal dirty work. `[CPU] [GPU]`
- **Change:** compare current and desired value before every native property assignment.
- **Performance reason:** removes repeated native calls and avoids unnecessary light/render-state invalidation. **Expected**, most useful on levels with many stable lights.
- **Native implementation:** retain last applied state or compare component properties inside one apply method.
- **Preserve:** exact desired values and update timing when state changes.

### 12. Inactive Hx light removal through component lifecycle

- **Target:** `HxVolumetricLight` attached to each `LightLOD`.
- **Problem:** inactive contributions can remain enabled and registered in Hx global hash sets/octrees, increasing camera pre-cull and command-buffer work. `[CPU] [GPU] [RAM]`
- **Change:** disable Hx component when effective volumetric state is false; re-enable only on transition. Normal `OnDisable`/`OnEnable` performs Hx collection removal/reinsertion.
- **Performance reason:** reduces active Hx light count rather than only making output visually ineffective. **Expected** lower Hx culling and ray-marching setup cost.
- **Native implementation:** make Hx registration follow effective light state explicitly.
- **Preserve:** block `overrideDisableVolumetric`, category settings, and exact original Hx enabled/shadow state on unload.

### 13. Global Hx camera enable/resource synchronization

- **Target:** `HXVolumetricListenToSettings.Start()` and `HXVolumetricListenToSettings.Update()`.
- **Problem:** global volumetric toggle can disable intended output while `HxVolumetricCamera` remains active with resources/callbacks. `[CPU] [GPU] [VRAM]`
- **Change:** enable Hx camera only when `graphics_volumetric_light` is enabled and current skybox is not `simulateLofi`; use normal component lifecycle to release/recreate resources.
- **Performance reason:** fully removes Hx camera render work and retained render resources while volumetrics are disabled. **Expected** GPU/VRAM saving.
- **Native implementation:** subscribe camera lifecycle directly to graphics/skybox setting changes instead of polling independent flags.
- **Preserve:** original component enabled state on plugin unload and lofi behavior.

### 14. Directional sun volumetric and shadow synchronization

- **Target:** `SkyboxManager.sun` and `SkyboxManager.volumeLight`.
- **Problem:** scene sun lacks `LightLOD`; directional regular/volumetric shadow settings are therefore not consistently applied. `[CPU] [GPU]`
- **Change:** apply global shadow quality plus directional shadow type to `sun`; enable directional Hx only when sun, global volumetrics, directional volumetrics, and non-lofi skybox allow it; require all regular/volumetric shadow gates for Hx shadows.
- **Performance reason:** disabled directional contributions stop consuming shadow/Hx work; state becomes deterministic. **Expected** GPU reduction in disabled configurations.
- **Native implementation:** give directional sky light same effective-state function or a dedicated `DirectionalLightController`.
- **Preserve:** skybox sun identity, light color/intensity, lofi behavior, and original states on unload.

### 15. Non-scaling `LampBrightness.Update` suspension

- **Target:** `LampBrightness.Awake()` and `LampBrightness.SkyboxChanged()`.
- **Problem:** 815 inspected components perform scale checks although `useScaling == false`. `[CPU]`
- **Change:** disable component update for non-scaling lamps; retain skybox event listener so day/night brightness changes still execute. Scalable lamps keep existing lossy-scale watcher.
- **Performance reason:** removes hundreds of useless per-frame Unity callbacks and transform reads. **Expected** lower scripting time on lamp-heavy assets.
- **Native implementation:** omit `Update()` registration when scaling is unused; move skybox response to event-owned method/component.
- **Preserve:** day/night brightness, scalable lamp behavior, and original enabled state on unload.

### 16. Logic-light input change detection and 50 Hz log removal

- **Target:** `LogicScript_DynamicLight.EarlyResolveInputs_ActiveAndGameplay(int)`, `DrawBlock()`, and `Restart()`.
- **Problem:** logic tick rewrites range, angle, color, intensity, type, and Hx state even when unchanged; angle formatting/logging executes at 50 Hz. `[CPU] [GC] [I/O]`
- **Change:** snapshot raw inputs plus block configuration; write only changed fields; remove unconditional `Debug.Log`; invalidate snapshot after draw/restart. Keep active enable/disable decision each logic tick for timing compatibility.
- **Performance reason:** eliminates native light writes, color calculations, string formatting, and log I/O in stable circuits. **Expected** strong CPU/GC reduction on logic-light-heavy levels.
- **Native implementation:** use dirty flags from logic input ports and block edits; logging only behind explicit diagnostics.
- **Preserve:** input fallback values, angle clamp 100–17900, 50 Hz active timing, light type, color/intensity/range output, and distance-LOD interaction.

### 17. Camera-aware custom direct-light budget

- **Target:** register `BlockEdit_CustomLight.Awake()` point/spot lights; select in allocation-reused `LateUpdate`; enforce after vanilla light updates.
- **Problem:** many visible deferred point/spot volumes cause GPU overdraw and per-light CPU setup. Scheduler-only changes cannot reduce rendered lights. `[CPU] [GPU]`
- **Change:** in `GameScene`, `LevelEditor2`, and `WorkshopEditor`, select at most 48 direct custom lights by default. Bypass in photo mode, unsupported scenes, or missing cameras. Zero keeps only mesh/material emission.
- **Performance reason:** hard cap bounds deferred light-volume rendering and light submission cost. **Expected** more stable dense-light frame cost; deliberate visual-quality tradeoff.
- **Native implementation:** maintain custom-light registry in level runtime and run selector after camera motion/settings update.
- **Preserve:** block serialization, `Streetlamp` category settings, color, range, intensity, type, mesh renderer, and emission.

Custom-light visibility and ranking contract:

1. Read active `PlayerManager.cameraPlayer1` through `cameraPlayer4`; combine all active frustums for split-screen.
2. Point influence: sphere at light position with radius `Light.range`.
3. Spot influence: bounding sphere centered halfway along cone; radius covers half-length and cone base.
4. Reject candidate outside every active camera frustum or excluded by camera/light culling masks.
5. Per camera: `score = intensity * radius^2 / max(1, distanceToVolume^2)`.
6. Candidate score is maximum across cameras, so one split-screen view can retain it.
7. Multiply current winners by `1.15` before ranking; tie-break by Unity instance ID. This hysteresis reduces rapid winner oscillation.
8. Recompute selection every two frames; reuse camera arrays, six-plane arrays, lists, and sets. Enforce selected state every `LateUpdate` after vanilla writes.

### 18. Independent Hx volumetric custom-light budget

- **Target:** registered custom-light `HxVolumetricLight` components.
- **Problem:** each enabled custom Hx light adds volumetric culling and ray-marching/command-buffer work even if direct-light count is bounded. `[CPU] [GPU] [RAM]`
- **Change:** select at most 12 volumetric-eligible lights by default, independently ranked but restricted to direct-light winners. Disable rejected Hx components, removing them from Hx collections. Budget remains active even when general `EnableVolumetricStateSync` is disabled.
- **Performance reason:** directly caps expensive volumetric contributors. **Expected** lower Hx active-light and GPU volumetric cost.
- **Native implementation:** expose a volumetric permit in custom-light render state and unregister rejected lights.
- **Preserve:** global/category volumetric settings, per-block override, direct lighting, and material emission.

### 19. Custom-light shadow-map face budget

- **Target:** `Light.shadows` for registered custom point/spot lights.
- **Problem:** shadowed point light renders six cubemap faces; shadowed spot light renders one view. Light-count cap alone does not bound shadow passes. `[CPU] [GPU] [VRAM]`
- **Change:** greedily allocate 12 shadow faces by score by default. Spot costs 1; point costs 6. Skip candidate if remaining face budget cannot pay full cost; rejected light uses `LightShadows.None` but can retain direct/Hx contribution.
- **Performance reason:** bounds shadow culling, draw passes, and shadow-map pressure. **Expected** major saving where many custom lights request soft shadows.
- **Native implementation:** budget shadow views, not light count; integrate with shadow atlas scheduler.
- **Preserve:** selected light's requested shadow type, global shadow quality, streetlamp shadow distance, volumetric-shadow gates, and zero-budget semantics.

### 20. Experimental deterministic far-light LOD scheduling

- **Target:** prefix/transpiler around `LightLOD.Update()`; replaces far-light `UnityEngine.Random.value` polling.
- **Problem:** random polling creates uneven update distribution and still evaluates far lights unpredictably. `[CPU]`
- **Change:** assign stable phase per `LightLOD`; far lights run once per `LightLodIntervalFrames` (default 4). Forced updates and lights inside turn-off distance run immediately.
- **Performance reason:** spreads far-light distance checks predictably across frames. **Expected** reduced spikes, not reduced GPU light volume by itself.
- **Native implementation:** central phased scheduler with stable light index and immediate dirty queue.
- **Preserve:** near-light response, setting changes, forced updates, and final effective state. Disabled by default.

### 21. Reflection transform and unfinished-render guards

- **Target:** `SkyboxManager.SetRealtimeReflectionProbePosition(Vector3)` and scripted `ReflectionProbe.RenderProbe()` call inside `SkyboxManager.SetToSkybox(...)`.
- **Problem:** inactive/identical position writes and duplicate scripted renders create avoidable native work; a second render can be requested before prior render finishes. Inspected “baked” environment probe is a realtime-mode, `ViaScripting` probe rendered around skybox/level construction, so its pre/post-level captures represent different scene states. `[CPU] [GPU]`
- **Change:** skip inactive probe writes; skip identical transforms; retain render ID and suppress duplicate request until `IsFinishedRendering(id)`.
- **Performance reason:** avoids transform invalidation and overlapping six-face probe work. **Expected** lower transition/update cost.
- **Native implementation:** make probe controller own in-flight render state and transform dirty check.
- **Preserve:** required initial/post-level renders, skybox/editor/podium/photo transitions, probe masks, clip planes, box projection, and shadow distance.

### 22. Runtime sky-cubemap ownership, cleanup, and resolution control

- **Target:** two `new Cubemap(2048, TextureFormat.RGBA32, 1)` sites inside `SkyboxManager.SetToSkybox(...)`.
- **Problem:** scene-created cubemaps can survive owner transitions; 2048 RGBA cubemap has 96 MiB raw base payload. `[RAM] [VRAM] [GPU]`
- **Change:** track only cubemaps created through runtime path; destroy replaced/dead-owner instances when cleanup enabled; never destroy serialized source or active manager cubemap during plugin unload. Allow 256/512/1024/2048 resolution; default 2048 preserves vanilla.
- **Performance reason:** prevents retained runtime textures across scene churn. Each resolution halving quarters texel payload and per-update raster work, with explicit quality loss. **Calculated**, not measured.
- **Native implementation:** give `SkyboxManager` explicit ownership/disposal; use render-texture/cubemap pool where safe; recreate only after setting change.
- **Preserve:** default quality, active cubemap, scene/skybox semantics, and serialized assets.

### 23. Experimental realtime-probe throttling

- **Target:** realtime `ReflectionProbe` managed by `SkyboxManager`.
- **Problem:** `EveryFrame` realtime probe can render six scene views per update. Driving causes continuous cubemap raster cost. `[CPU] [GPU]`
- **Change:** switch to `ViaScripting`; render immediately after activation/settings change or movement threshold (default 1 m), otherwise cap at 10 updates/s; never dispatch while prior render is unfinished.
- **Performance reason:** bounds six-view capture frequency. **Expected** large GPU saving when realtime reflections are enabled; reflections become less fresh.
- **Native implementation:** central probe scheduler driven by camera/probe movement and dirty events.
- **Preserve:** exact prior refresh/time-slicing modes on disable/unload, immediate forced refresh, and current position. Disabled by default.

### 24. Experimental scripted-probe time slicing

- **Target:** scripted probes rendered from `SkyboxManager.SetToSkybox(...)` and realtime probe mode policy.
- **Problem:** all six cubemap faces in one frame can spike GPU/main-thread time. `[CPU] [GPU]`
- **Change:** optional `IndividualFaces` for scripted probe renders. Camera-origin realtime mode overrides this with `AllFacesAtOnce` so all faces share one camera origin.
- **Performance reason:** spreads face cost across frames but delays complete reflection visibility. **Expected** lower peak, similar total work.
- **Native implementation:** choose time-slicing per probe purpose; retain original mode for restoration.
- **Preserve:** render count, finished-render guard, and exact prior mode. Disabled by default.

### 25. Experimental camera-origin realtime-probe placement

- **Target:** `SkyboxManager.SetRealtimeReflectionProbePosition(Vector3)` plus `Application.onBeforeRender` final synchronization.
- **Problem:** probe attached to soapbox produces spatially distorted reflections while passing surfaces and wrong origin in photo mode. `[GPU]` visual correctness feature.
- **Change:** when one active `cameraPlayer1` exists, realtime reflections are enabled, and split-screen is off, move actual probe transform/influence origin to exact camera position after camera `LateUpdate`. Force `AllFacesAtOnce`. Store latest vanilla-requested position and restore it when feature disables.
- **Performance reason:** not an optimization; changes capture correctness and can add no direct FPS gain. `AllFacesAtOnce` avoids positional seams while filters complete later.
- **Native implementation:** camera/reflection controller should set origin before capture and retain gameplay-origin fallback.
- **Preserve:** split-screen vanilla placement, probe size/center/resolution/masks/clip planes/box projection, refresh policy unless throttling enabled, and exact prior modes.

### 26. Capture-only local/spectated racer reflection proxies

- **Target:** renderer-cache invalidation after `SetupCar.DoCarSetupSingleplayer()`, `SetupCar.DoCarSetup(int, Rect)`, and `SetupModelCar.DoCarSetup(CosmeticsV16, bool, bool, bool)`; proxy sync in `Application.onBeforeRender`.
- **Problem:** realtime probe masks exclude racer layers, so moving probe to camera still does not capture soapbox/character. `[CPU] [GPU] [RAM]`
- **Change:** mirror one active subject with renderer-only proxies: local `SetupCar` while driving/offline photo mode; current built-in spectated ghost's `ghostModel` and `cameraManModel` in online photo mode. Support `MeshRenderer` and `SkinnedMeshRenderer`; share meshes/materials/bones; sync enabled state, property block, bounds, shadows, and blend shapes. Add no colliders, lights, particles, scripts, or player-name renderer.
- **Performance reason:** visual feature adds one racer's geometry to six cubemap faces. Capture-only layer avoids duplicate main-camera raster and recursive probe sampling; no performance gain claimed.
- **Native implementation:** preferable solution is a dedicated reflection-culling mask or renderer-list override. If proxies remain, use explicit renderer ownership and rebuild only after cosmetics/hierarchy changes.
- **Preserve:** original source layers/renderers, main/photo camera output, only one selected racer, existing remote-racer exclusion, and GTR procedural ghost exclusion.

Capture-only layer rules:

- Search unnamed layers 25–31.
- Require active camera, static probe, and original realtime probe masks to exclude layer.
- Require no loaded non-proxy renderer to use layer.
- Add only selected bit to realtime probe mask; reapply after `SetToSkybox` rewrites settings.
- Remove only mod-added bit on target/option/scene/plugin changes.
- If no safe layer exists, keep camera-following placement but disable racer injection and log once.

### 27. Experimental static gameplay-mesh combining

- **Target:** intercept `SetupGame.EndStart()`; replace `BlockProperties.RegisterYannicBatching()` and `StaticMeshCombiner.CombineBlockMeshes(...)` only while complete replacement module is validated and enabled.
- **Problem:** repeated static level-block renderers retain one renderer and draw submission per object even when many use identical render state. `[CPU] [GPU] [RAM]`
- **Change:** after level construction, discover conservative static candidates and observe transform, active state, mesh, material, bounds, and lightmap scale/offset across two end-of-frame points. Group exact-compatible renderers by horizontal chunk, material, physics material, layer, tag, shadow/LOD state, probe state, lightmaps, sorting, motion vectors, occlusion, rendering layer, ray-tracing mode, and static-shadow-caster state. Deterministically split outputs at 60,000 vertices and require configured minimum source count. Build under configured loading-frame budget, then atomically disable sources only after every output succeeds.
- **Eligibility:** loaded `GameScene` blocks only. Exclude editor/special/dynamic/logic/logic-door-target blocks, geometry-switching LODs, mixed physics materials, property blocks, transparent materials, unreadable/multi-submesh/multi-material/mirrored/oversized meshes, and hierarchies containing rigidbodies, joints, animation, skinned geometry, lights, probes, particles/trails/lines/text, or active scripts with rendering/motion callbacks.
- **Performance reason:** fewer renderer submissions and compatible-material draws can reduce render-thread and GPU overhead on repeated block-heavy levels. Larger chunks weaken frustum/occlusion granularity and can increase overdraw. **Expected**; disabled by default and requires per-level profiling.
- **Ownership:** keep original GameObjects, colliders, scripts, meshes, and materials. Disable only source renderers after successful commit. Generated renderer owns one generated mesh and shadow-only `CustomLOD`; source LOD registrations are restored exactly on disable, failure, scene unload, or plugin shutdown.
- **Failure behavior:** if any target signature is missing, keep vanilla batching. If discovery/build/commit fails or source state changes, destroy every generated object, restore source renderers/LOD registration, and resume `SetupGame.EndStart()`.
- **DXR interaction:** DXR geometry scan ignores disabled source renderers and accepts active combined renderers, preventing source/output duplication.
- **Native implementation:** move grouping into level construction with explicit renderer-state keys, asynchronous mesh-data jobs where safe, stable ownership handles, and platform-specific 32-bit-index support if outputs later exceed current 16-bit guard.
- **Preserve:** block serialization, physics/colliders, scripts, materials, lightmap transforms, probe/shadow state, split-screen/photo rendering, editor scenes, and vanilla path while disabled.

### 28. Experimental asynchronous Hi-Z level-mesh occlusion

- **Target:** opaque/cutout `MeshRenderer` descendants of loaded level blocks plus committed static-combine outputs; gameplay/photo cameras from `PlayerManager.cameraPlayer1` through `cameraPlayer4`.
- **Problem:** runtime-loaded levels do not have newly baked Unity occlusion data, so fully hidden block geometry can remain in raster submissions. `[CPU] [GPU] [VRAM]`
- **Change:** add only `DepthTextureMode.Depth`, linearize camera depth into a square `RFloat` texture, build a conservative max-depth mip pyramid, project eight world-space AABB corners, expand screen rectangles by two pixels, and asynchronously read back bounded visibility results through three reusable buffer slots per camera. Sky/invalid depth, camera-inside bounds, near-plane crossings, stale results, changed bounds, and missing camera observations remain visible. Require two current occluded observations from every camera whose frustum/layer includes renderer.
- **Scheduling:** default 2,048 bounds/camera every two frames. Starved candidates outrank retained hidden candidates; retained hidden candidates outrank ordinary visible candidates; age and instance ID make order deterministic. Results older than `max(4, interval * 3)` frames reveal immediately.
- **Rendering:** for confirmed opaque shadow casters, switch `ShadowCastingMode.On` to `ShadowsOnly` only around gameplay-camera culling. For non-shadow casters, temporarily use `forceRenderingOff`. Restore exact current state for reflection probes, thumbnails, screenshots, unrelated/nested cameras, watchdog, option changes, failure, scene unload, and shutdown. Never modify `Renderer.enabled`, GameObjects, materials, LODs, colliders, lights, audio, or serialized blocks.
- **Eligibility:** exclude transparent/premultiplied/alpha-blended materials, property blocks, skinned/particle/trail/line/UI renderers, forced-off renderers, `ShadowsOnly`, and two-sided shadow casters. Alpha-test geometry remains eligible. Disabled LOD members remain visible until enabled and freshly confirmed.
- **Compatibility:** `GameScene` only in v1.4. Missing/incompatible compute bundle or unsupported compute/readback/RFloat capability disables this module alone. Unity baked occlusion and DXR proxy inputs remain untouched.
- **Performance reason:** can reduce hidden renderer/draw/triangle work in occluder-heavy levels, with depth-pyramid dispatch/readback and CPU bounds bookkeeping as added cost. **Expected**; disabled by default and requires live profiling.

## Infrastructure and failure behavior

- `PerformanceConfigService` uses one BepInEx `ConfigEntry<T>` store and registers those entries with `ZeepSDK.Settings.SettingsApi.ConfigureModSettingsTabs`. ZeepSDK supplies in-game UI. No secondary JSON option store or fallback exists. Metadata cache is runtime data, not settings.
- `LogStartupSummary` only controls diagnostic summary. It is not an optimization.
- `PatchCoordinator` resolves each target independently. Missing method or patch exception logs warning and leaves that target on vanilla path. Transpilers validate exact patterns: one v14/v15 budget comparison; two 2048 cubemap constructors and one scripted render call in `SetToSkybox`.
- Static-mesh replacement validates `SetupGame.EndStart`, `BlockProperties.RegisterYannicBatching`, `StaticMeshCombiner.CombineBlockMeshes`, and `LODManager.SceneLODs` as one module. Native batching suppression activates only after all method patches succeed.
- Dynamic occlusion loads `zeepkist.performance.occlusion` beside plugin DLL and validates all three kernels. Bundle/capability failure leaves geometry visible and does not disable other modules.
- `Plugin.OnDestroy()` calls `Harmony.UnpatchSelf()` then runtime shutdown.
- `ReflectionSuppressionApi` exposes reference-counted leases for exclusive external reflection renderers. First acquisition restores and suspends main-mod probe scheduling/proxies; final release reapplies current Performance Mod reflection options.
- Option changes, photo-mode budget bypass, scene unload, module fault, and plugin unload restore owned state where object still exists: source materials/visibility, particle callbacks/pools, ragdoll flags, current vanilla-effective light state, original Hx camera/light state, original lamp enabled state, probe refresh/time-slicing/position, and proxy mask bit.
- Owned runtime materials, proxies, and dead-owner cubemaps are destroyed. Serialized/active cubemaps and unrelated mask bits are never claimed.
- No network packet, send rate, level serialization, block data, material emission, racer visibility policy, or enabled gameplay physics is changed.

## Patch-target coverage

| Owning type | Patched methods | Modification |
|---|---|---:|
| `Extensions` | `FastCSVSplit` | 3 |
| `GeneralLevelLoadStatic` | `LoadLevelMetadataScriptableObject` | 1 |
| `LevelManager` | `LoadLevel`, `LoadAllLevels` | 1 |
| `GeneralLevelLoader` | `PrimeGeneric`, `DoLoad_v14`, `DoLoad_v15` | 2 |
| `NetworkedZeepkistGhost` | `AddInterpolatedState`, `Update`, `Reset` | 4 |
| `FadeGhostModel` | `DoSetup`, `Update` | 5 |
| `GeneralParticles` | `Awake`, `Update` | 6 |
| `UnityParticlesBridge` | `Start` | 7 |
| `UnityParticleCustomEmitter` | `Start`, `SetEmitting` | 7 |
| `FakeRagdollManagerOnline` | `DoSetup`, `Update` | 8 |
| `Ghost_AnimateWheel_v16` | `Update` | 9 |
| `LightLOD` | `SetVolumetricsEnabledDisabled`, `Update` | 10–12, 20 |
| `BlockEdit_CustomLight` | `Awake` | 17–19 |
| `HXVolumetricListenToSettings` | `Start`, `Update` | 13 |
| `LampBrightness` | `Awake`, `SkyboxChanged` | 15 |
| `LogicScript_DynamicLight` | `EarlyResolveInputs_ActiveAndGameplay`, `DrawBlock`, `Restart` | 16 |
| `SkyboxManager` | `SetRealtimeReflectionProbePosition`, `SetToSkybox` | 21–25 |
| `SetupCar` | `DoCarSetupSingleplayer`, `DoCarSetup` | 26 |
| `SetupModelCar` | `DoCarSetup` | 26 |
| `SetupGame` | `EndStart` | 27–28 |
| `BlockProperties` | `RegisterYannicBatching` | 27 |
| `StaticMeshCombiner` | `CombineBlockMeshes` | 27 |

## Native validation checklist

### Correctness

- Compare cold and warm local/Workshop library metadata: UID, author/collaborators, medals, validation, names, paths, block counts, and invalidation after level/index edit.
- Load representative v14/v15 and malformed legacy levels; compare block order, transforms, properties, failures, and load completion.
- Test 1–63 remote racers through join/leave, reset, fade, death, particles/physics/shadows toggles, and repeated level restarts.
- Test dense static, dynamic, custom, and logic lamps; toggle every global/category light, regular-shadow, volumetric, and volumetric-shadow setting.
- Test day/night and custom skyboxes; verify directional sun and `LampBrightness` output.
- Test custom-light budgets while driving, rotating cameras, split-screen, `LevelEditor2`, `WorkshopEditor`, photo-mode entry/exit, settings changes, restart, and scene unload.
- Test realtime reflections off, vanilla `EveryFrame`, throttled, every cubemap resolution, camera-origin mode, local cosmetics rebuild, online spectator switching, podium, photo mode, and split-screen bypass.
- Test static combining on repeated block-heavy levels, negative-world chunks, lightmapped geometry, shadow-only LODs, photo mode, split-screen, restart, setting disable during build, scene unload, and forced build failure. Compare render output, collider/logic behavior, source restoration, draw calls, overdraw, and culling.
- Test dynamic occlusion with opaque walls, partial visibility, narrow gaps, cutout/transparent meshes, moving/logic blocks, LOD changes, static-combine transitions, photo mode, split-screen join/leave, reflection probes, DXR, camera cuts, restarts, and repeated scene changes. Confirm all-camera voting, preserved shadows, restored non-game-camera geometry, and no stale-result hiding.
- Repeat scene transitions and plugin option toggles; verify all owned objects/resources return to baseline and vanilla-effective state restores.

### Profiling

- `[CPU] [GC]`: `GC.Alloc`, main thread, level metadata scan, block construction, ghost update/fade, logic ticker, `LightLOD.Update`, `LampBrightness.Update`, Hx pre-cull, and `Physics.Simulate`.
- `[GPU]`: deferred light draws, shadow passes, Hx command-buffer/ray-march cost, `ReflectionProbe.RenderProbe`, cubemap face rendering, occlusion Hi-Z dispatch, renderer/triangle reduction, and total frame time.
- `[RAM] [VRAM]`: particle pools, runtime materials, Hx render resources, cubemap/render-texture memory, and repeated-unload baseline.
- Record hardware, resolution, scene, player count, light counts, settings, averages, percentiles, and capture duration. Report measured results separately from expected rationale.
