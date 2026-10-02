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

Run shader/bundle validation and real GPU fixtures with licensed Unity 2021.3.10f1:

```powershell
./build-reflections.ps1 -GameDirectory 'path/to/Zeepkist'
```

Game directory supplies read-only `Unity.Postprocessing.Runtime.dll`. Editor imports production
planar/SSR runtime sources with only C# namespace syntax conversion. Fixture shims replace game
singletons/logging, not Unity rendering. NuGet HarmonyX 2.7.0 and existing dependencies support
native Mono hook installation. Generated sources and imported DLLs stay ignored and do not ship.
Editor enters its own fixture play mode; it never launches or installs Zeepkist. Script exits only
after bundle and render markers succeed. Packaging rejects bundles from failed fixture runs.

Current validation: Release build has zero warnings/errors; 361 managed tests pass without skips;
V18 contracts include post-processing owning assembly and every registered target; CLR checks
validate typed field accessors, actual packet IL, and SSR/light injection signatures. CLR cannot
compile Unity ECall bodies, so native SSR installation/uninstallation runs inside Unity instead.

Unity D3D11 validation on RTX 3060 Ti passes 62 render checks. Fixtures check HDR/alpha,
diffuse/emission preservation, roughness mip selection, material specular color, Fresnel, SSR/planar
composition once, mask fallback, offset pivots, locally tilted cube faces, nonuniform scale,
inverse-transpose perpendicularity, all six face masks, finite planes, absent bundles, forward
camera fallback, automatic discovery, material/mesh rejection, mesh invalidation, global capture
budget through toggles, and command/resource cleanup. Native SSR fixture additionally checks real
Harmony install/uninstall, three actual renderer invocations through trace/history/composition,
capability cache reuse/invalidation, native preset restoration, and shader restoration on failure.
Fixture downsample/copy shaders supply isolated test resources; shipped trace/history passes remain
stock. These fixtures do not establish Zeepkist scene parity or GPU/FPS improvements.

Managed capture regression removes an active worker and verifies no unfinished publication,
restored probe texture/mode/position, destroyed buffers, and destroyed worker owner. Layer retry
tests cover failed-search cooldown plus camera/probe/mask changes. Scheduling tests enforce one
capture per frame, global 30 captures/s limit, and selection hysteresis.

Remaining acceptance requires manual Zeepkist runs with fixed scene/replay/camera/settings. Compare
at least three vanilla/Optikist pairs. Verify feature toggles with real eligible geometry, viewport
edges, camera motion/TAA, normal maps, HDR, lighting, scene transitions and companion interactions.
Collect whole-frame CPU/GPU/FPS plus submission counts, reflection age and fallback reasons.
Inspect discovery/capture/mask/composition profiler markers. Discovery uses a cooperative 2 ms
slice; single native mesh reads/uploads cannot be interrupted. Roughness filtering uses mipmaps,
not full GGX convolution. Keep existing defaults and cubemap scheduling until live measurements
justify changes. DXR stays excluded.
