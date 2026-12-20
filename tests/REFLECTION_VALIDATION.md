# Reflection validation

Run Release build, managed tests, V18 compatibility checks, and CLR Harmony contract checks:

```powershell
$env:ZEEPKIST_V18_ASSEMBLIES = 'path/to/Zeepkist/Zeepkist_Data/Managed'
./build.ps1
$env:OPTIKIST_ASSEMBLY = (Resolve-Path 'artifacts/performance-mod/ZeepCentraal.Optikist.dll').Path
./tests/Test-HarmonyRuntime.ps1 -GameDirectory 'path/to/Zeepkist' -ModPath $env:OPTIKIST_ASSEMBLY
```

`build.ps1` includes managed/V18 tests, gameplay comparison checks and DLL isolation regressions.
Each run uses fresh temporary outputs, even when an older interactive shell locks default `bin`
outputs. Measurement scripts release their assemblies when child PowerShell processes exit.
For direct `dotnet` commands with locked default outputs, pass a workspace `-p:BaseOutputPath=...`
to build/test and point `OPTIKIST_ASSEMBLY`, `-ModPath`, and measurement `-CoreAssembly` at those outputs.

Managed capture regressions remove an active worker and verify no unfinished publication,
restored probe texture/mode/position, destroyed buffers, and destroyed worker owner. Layer retry
tests cover failed-search cooldown plus camera/probe/mask changes. Renderer synchronization tests
cover unchanged property writes and indexed/global material property blocks. Cubemap publication
and scheduling tests preserve capture-origin consistency and existing time slicing. Room dimensions
must remain finite and positive for registered cubemap box projection.

V18 metadata regressions verify removed reflection settings, hooks, runtime types and shader loader
are absent from built plugin. Cubemap capture pipeline, room registration, and custom-light
notification contract remain present. CLR Harmony checks verify typed field accessors, feature
preflights and custom-light injection signatures. These checks never launch or install Zeepkist.

In an online lobby, check **Show other play reflections** with both values while driving and
spectating in Photo Mode. Check a new arrival and a model change. Names must remain visible in
the normal view when enabled in Zeepkist and absent from both real-time probe modes.
Check that toggling the option leaves the local racer unchanged. Disable Optikist and check
that original layers return.

Remaining acceptance requires manual Zeepkist runs with fixed scene/replay/camera/settings. Compare
at least three vanilla/Optikist pairs. Verify racer visibility, camera movement, HDR, lighting,
scene transitions, suppression, disable/unload restoration and companion interactions. Collect
whole-frame CPU/GPU/FPS plus cubemap publication latency. Static checks cannot establish FPS gains.

## Compare captures

New exports use schema 4. The comparison accepts schemas 1 through 4. For two Optikist builds,
run the following from the repository root. Omit `-BaselineMode optikist` for a vanilla baseline.

```powershell
./tests/Compare-GameplayMeasurements.ps1 -Baseline before.csv -Optikist after.csv -BaselineMode optikist
```

Use the same replay, camera, settings, machine and game build. Compare three matched pairs per
scenario. Check the median change in mean FPS, 1% lows and P99 frame time. Investigate repeatable
regressions over 5%. Confirm the recorder itself does not cause spikes.

- Compare sampled peak and final working set across repeated level changes at matching points.
  Once-per-second process samples can miss short spikes. Unity graphics memory does not isolate
  dedicated VRAM. Use a GPU trace to confirm actual VRAM residency. Blank values mean unavailable.
- Compare probe requests, peak pending captures and latency in parked and moving views. Change
  settings during an active capture and check that no stale image appears.
- Start with Manual. Under sustained GPU load, verify Conservative only changes reflection cadence.
  Balanced can also reduce distant shadows. Aggressive can also reduce distant volumetric lights.
  The recorded adaptive level runs from 0 (manual quality) to 3 (maximum reduction).
- Check recovery, lost timings, pauses, Photo Mode and master disable. Verify saved settings,
  nearby lights, direct lights and render resolution remain unchanged.
