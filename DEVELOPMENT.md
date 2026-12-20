# Optikist development

The mod targets .NET Framework 4.7.2. Build with the .NET 8 SDK on Windows.
The project references GameLibs 18.10.2087 and ZeepSDK 2.7.5. The project version supplies the plugin version.

## Runtime notes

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

## Default optimizations

- **Manage Material Lifetimes** reuses particle clones and owns checkpoint clones. Supplied materials remain untouched; active checkpoint clones retain cleanup ownership across plugin unload.
- **Optimize Mesh LOD** preserves the initial pass and distance thresholds, then limits steady-state work to 201 entries / 2 ms per frame. Shadow state is verified on revisits at least every four frames.
- **Efficient Light Selection** uses bounded ranking with reusable workspace, preserving deterministic selections and the existing selector API.
- **Optimize Particle Pools** preserves FIFO recycling and coordinates pool warmup across emitters within 2 ms per frame, with at most ten creations per emitter.
- **Optimize Thumbnail Browsing** uses V18’s native asynchronous importer and 256 MiB cache, deduplicates requests, invalidates changed files, and protects displayed images. The next-level browser rejects stale page results and avoids repeated global asset cleanup.
- Thumbnail cache internals are runtime-only V18 contracts: the supplied game exposes newer cache bookkeeping than the NuGet reference assembly. A mismatch disables the complete thumbnail module.
- Remote wheels batch 32 due physics queries at a time with V18 PhysicsScene-aware Unity jobs (one hit per ray). Jobs complete in LateUpdate before visual application; smaller batches use the original scene query. The independent switch defaults on and does not enable distant-wheel LOD. Disable, owner destruction, and scene teardown complete jobs before releasing buffers.
- Numerical LOD distances and custom-light influence use reusable Unity job buffers for 128 or more candidates. Bounds, cameras, frustum planes, masks, identifiers, and settings are captured on the main thread. Jobs complete before decisions. Existing LOD thresholds, light ranking, and parent feature defaults are preserved.
- Reusable per-fan collider scratch storage, controlled by **Reuse Fan Scratch** (enabled by default).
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
scheduling default on. Distant-wheel LOD defaults off.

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
  Renderer-only proxies inject the local racer on a capture-only layer hidden from player cameras.
  Remote racers use their own meshes, including the spectated racer in Photo Mode.
  Both V18 real-time masks include Default and exclude Soapbox. Optikist moves remote visual meshes
  between these layers on setup and setting changes. It keeps name labels on Soapbox and skips
  objects with colliders. Disable or suppression restores layers that Optikist still controls.
  The capture worker contributes no reflection volume. Captures never read their own unfinished target.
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
time, CPU/GPU frame time, main-thread time, allocations, draw calls, cubemap capture-publication
latency, and last numerical-batch preparation/wait time. New exports use schema 3. Comparison
accepts schemas 1/2/3 and ignores obsolete columns in older captures. FrameTimingManager and
ProfilerRecorder metrics remain blank/null when unavailable. Timing timestamps accompany GPU
samples because frame timings can lag CPU counters. Vanilla automatic probe completion latency
remains unavailable without a request ID. Compare **Low Latency** in separate quality/cost runs.
No live gameplay measurements are included in this repository.

Open ZeepSDK's in-game mod settings panel and select **Optikist**.

Five tabs group related settings into categories:

- **General:** Mod; Game Launch; Physics; Materials; Particles; Parallel Calculations; Diagnostics.
- **Levels:** Browsing; Mesh LOD.
- **Online:** Remote Soapboxes; Wheel Suspension.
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
Settings persist in:

```text
BepInEx\config\zeepcentraal.optikist.cfg
```

**Skip Intro** (General / Game Launch) goes straight to the menu or pending friend lobby at 100%.
Turn off **Enable Mod** to disable all features, including **Skip Intro** and recording.
Saved settings remain available. Vanilla benchmark mode requires **Enable Mod** and a restart.

With **Enable Mod** on, Unity gets higher background loading priority during the initial scene load.
This can reduce loading screen smoothness. Zeepkist still controls preloading, scene activation and catalog work.

## Build and install

Requirements: Windows .NET 8 SDK.

```powershell
./build.ps1 -ZeepkistPath '<Zeepkist>'
```

Without `-ZeepkistPath`, artifacts are written to `artifacts\performance-mod`:

```text
ZeepCentraal.Optikist.dll
```

`build.ps1` builds and tests fresh Release outputs under a temporary `artifacts\build-<id>`
directory, then removes that directory. V18 checks inspect the fresh plugin DLL. Existing locks
on default `bin` outputs do not block this build. Gameplay comparison scripts run in child
PowerShell processes, so repeated checks neither lock DLLs in the caller nor reuse old assemblies.
An older terminal that already loaded a DLL must exit before direct `dotnet build` can overwrite
that default output. No terminal is stopped automatically.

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

Release tests include opt-in Cecil audits against the
installed V18 assemblies. Managed
stand-ins test particle warmup lifecycle and material restoration without executing Unity native code.
`tests/Test-HarmonyRuntime.ps1 -GameDirectory '<Zeepkist>'` checks typed accessors against real fields
and validates custom light hooks with installed Harmony without launching the game.

## Compatibility and diagnostics

GameLibs exposes some private game members publicly for compilation. Runtime access to those members
uses cached reflection or delegates. The opt-in V18 IL audit rejects direct access to non-public game
fields and methods, including thumbnail menu redraw.

Related hooks install together. Missing methods or mismatched transpiler patterns disable only the affected module
and leave vanilla code active. Plugin unload restores patched methods, renderer
materials, rigidbody flags, Hx state, probe modes, and callbacks where Unity object still exists.

Compatibility tests share the runtime method/field contract manifest and inspect original V18 IL
without executing Unity. Enable them against your installed game after building the Mod:

```powershell
$env:ZEEPKIST_V18_ASSEMBLIES = '<Zeepkist>\Zeepkist_Data\Managed'
dotnet build Zeepkist.Performance.Mod.sln --configuration Release
dotnet test Zeepkist.Performance.Mod.sln --configuration Release --no-build --no-restore
```

Without that environment variable, the assembly tests are explicitly skipped. `OPTIKIST_ASSEMBLY`
can select a different built plugin DLL; otherwise the test configuration determines its path.

## Stable release checks

Run the following from the repository root. Use a clean Steam installation with BepInEx and ZeepSDK.
The validation script reads game assemblies and tests the DLL in a temporary folder. It leaves the game installation untouched.

```powershell
./tests/Test-Release.ps1 -GameDirectory '<Zeepkist>'
```

Record the commit, tested Steam build, SDK and BepInEx versions and DLL SHA-256.
Use the same artifact for all live checks. A passing automated run does not verify gameplay.

- Test fresh install, upgrade with old settings, rollback and uninstall. Check vanilla batching with an old Merge Meshes setting enabled.
- Check startup with Enable Mod and Skip Intro on and off. Check a friend invitation, normal menu entry and loading priority restoration.
- Test local, Adventure, Workshop, online and split-screen play, Photo Mode and the editor. Check shadows, light limits and reflections against matched views.
- Disable during a reflection capture, change levels while disabled, then re-enable several times. Watch GPU memory, stale rooms, materials, jobs and duplicate callbacks.
- Run three matched pairs per scenario as described above. Compare medians of paired percentage changes. Investigate repeatable drops over 5% in mean FPS or 1% lows and increases over 5% in P99 frame time. Retest fixes.
- Hold release until demanding scenes show repeatable gains beyond normal variation and no significant regressions remain. Verify redistribution rights and notices. Test the exact packaged DLL and compare its hash before publication.
