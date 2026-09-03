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

## Default optimizations

- Persistent local and Workshop level metadata cache, invalidated by file/index fingerprints and
  game assembly MVID.
- v14/v15 block loading batched to an 8 ms main-thread budget.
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
volumetrics, or shadows exceed budget. Disable **Custom-light visibility budget** for vanilla light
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
- Far-light distance checks can use deterministic phases instead of random polling.

Camera-origin racer reflections preserve vanilla behavior when disabled and bypass split-screen.
Enabling them adds one racer's geometry to every rendered cubemap face. Other online racers remain
excluded. GTR procedural ghost rendering is not patched.

Reflected sky cubemap resolution defaults to vanilla 2048. Selecting 1024, 512, or 256 is an explicit
quality/memory tradeoff. Each halving reduces raw RGBA cubemap face payload by four.

## Settings and local data

Open ZeepSDK's in-game mod settings panel and select **ZeepCentraal Zeepkist Performance**.
Settings persist in:

```text
BepInEx\config\zeepcentraal.zeepkist.performance.cfg
```

Level metadata cache:

```text
BepInEx\config\ZeepCentraalPerformance\level-metadata-cache.json
```

Deleting that file forces a cold metadata scan. Corrupt, stale, incompatible, failed, and blank-UID
entries are treated as misses.

## Build and install

Requirements: Windows .NET 8 SDK.

```powershell
./build.ps1 -ZeepkistPath 'D:\SteamLibrary\steamapps\common\Zeepkist'
```

Without `-ZeepkistPath`, artifact is written to:

```text
src\Zeepkist.Performance.Mod\bin\Release\net472\ZeepCentraal.ZeepkistPerformance.dll
```

Manual installation: copy that single DLL into:

```text
<Zeepkist>\BepInEx\plugins\ZeepCentraalPerformance\
```

Do not copy `ZeepSDK.dll` from build output. Install ZeepSDK separately through normal mod tooling.

## Compatibility and diagnostics

Harmony targets are resolved independently. Missing methods or mismatched transpiler patterns disable
only affected module and leave vanilla code active. Plugin unload restores patched methods, renderer
materials, rigidbody flags, Hx state, probe modes, and callbacks where Unity object still exists.

Build/tests validate managed behavior and V18 patch structure. FPS, GPU time, crowded 63-player lobby
behavior, and visual parity still require live-game profiling with Unity Profiler and representative
levels/scenes.

## Uninstall

Delete:

```text
<Zeepkist>\BepInEx\plugins\ZeepCentraalPerformance\ZeepCentraal.ZeepkistPerformance.dll
```

Optionally delete BepInEx config and metadata cache files. No game files are modified.
