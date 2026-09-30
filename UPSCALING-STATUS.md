# Temporal upscaling — Gate A incomplete

## Current operation: beta merge and standalone integration

Never launch or close Zeepkist automatically. The user controls game startup and
shutdown. Only bounded editor/synthetic harness processes may be started for tests;
cleanup must target those owned processes, never a game or unrelated editor.

Merged `origin/feat/v18-beta` at `513fa42` into `feat/upscaling` with merge commit
`eb9208f` (parents `3e3b1bf`, `513fa42`). Kept Optikist 1.6.0, FSR host and beta
launch cleanup. Original 198 unstaged changes were restored byte-for-byte against
the pre-merge diff. Recovery stash remains; patches are retained under
`artifacts/merge-backups/beta-513fa42-from-3e3b1bf`. No push performed.

Shared beta references now bind both main Optikist and shipped FSR diagnostic;
API-neutral algorithm project remains separate. Metadata preflight compares game,
HX and post-processing signatures/type kinds against installed assemblies without
executing game code. The old unconditional compatibility blocker is replaced by
metadata, source, reference-hash and complete-payload prerequisites.

286 managed tests pass, including merged beta startup/catalog coverage. New
PowerShell tests reject missing/duplicate FSR payloads and altered game metadata,
verify owned-process timeout cleanup, and inspect compiled merged startup/shutdown,
version and dependency isolation. Normal host still defaults Off, performs no
diagnostic readbacks, and retains failed GPU ownership rather than forcing release.

`install-optikist-fsr.ps1 -Package <standalone-fsr-preview>` validates before writing,
backs up configs and camera/FSR diagnostic packages, requires game closed and
verifies installed hashes. `-ValidateOnly` performs read-only preflight. It does not
start or stop the game. All ten DX11 GPU gates passed, including Gamma/Linear
presentation with and without HX. Windows Release builds, all 286 managed tests,
package/metadata negative tests and compiled-host checks passed. Complete package
is in `artifacts/standalone-fsr-preview`; its manifest records source, reference
and payload hashes. User-run standalone startup/gameplay validation remains pending.

Installed the complete experimental 1.6.0 package while Zeepkist was closed.
All nine payload hashes were independently verified after installation; existing
configs match their backups. GateA.FsrProbe was moved out of plugins into recovery
backup; no FSR/camera diagnostic owner remains installed. No game was launched or
closed. Final process check found no Zeepkist, presentation harness or Unity editor.

Recovery locations:

- Diagnostic/config backup: `artifacts/install-backups/standalone-fsr-ffe2cd25ed824ba7a30f9b458e5a50ab`.
- Previous payloads: `X:\Steam\steamapps\common\Zeepkist\BepInEx\backups\performance-98f83d8d2d2640cc8a509b2139978608`.
- Fresh GPU-validation package: `artifacts/shipped-fsr-probe/6ee1e93aa95e4649810876cccf4883f1/GateA.FsrProbe` (validation evidence only; not installed).

Next: manually launch DX11, enable FSR in Optikist settings, cycle quality,
check gameplay/photomode, moving objects, HX/transparency/UI, reload and exit
normally. Supply Player.log. No performance improvement or live correctness is
claimed from build/harness results.

The sections below record earlier trials; the prior missing-beta blocker is
historical, not permission to skip current compatibility checks.

Actual managed FSR 3.1 reconstruction works in the DX11 GPU harness, including
the packaged shader bundle. Diagnostic v0.5 adds opt-in gameplay camera takeover;
normal Optikist now has an experimental, default-Off DX11 host. DLSS/XeSS remain
blocked separately. Gameplay FSR is not yet visually certified.

## Current batch: standalone Optikist FSR host

v0.19 benchmark completed and restored Off. Incoming log SHA256:
`cdec19605a7c0b380cddad57be41d28523d00792ae7e24fc0ad22ccdbb978043`.
Measured vanilla 161.127 FPS; FSR Quality 159.367, Balanced 156.712,
Performance 159.161. Spatial references 157.174 / 158.907 / 159.078 FPS.
All modes are near 6.2–6.4 ms; reducing resolution barely changes this scene.
That is consistent with a non-pixel bottleneck, not proof of CPU/GPU attribution.
Shipped Unity CPU/GPU hardware timings are unavailable. UI isolation still costs
about 0.96–1.00 ms/frame. No new algorithm speedup claimed in this batch.

Normal Optikist integration now includes:

- Persistent Upscaling/Upscaler (Off default) and Quality settings, named settings
  UI choices, active API/runtime status and unavailable-backend explanations.
- Lazy DX11-only FSR creation: Off, unavailable vendor choices, DX12, disabled
  Optikist, or installed camera/FSR diagnostic never create the GPU runtime.
- No Raykist dependency, DX12 initialization, automatic API switch, silent vendor
  substitution, benchmark hotkeys or diagnostic pixel readbacks in the normal host.
- Frame-boundary backend/quality updates delegated to the validated runtime;
  exact camera restoration, retained fault ownership and deferred shutdown pump.
- Initialization failure latches until restart instead of retrying every frame.
  Cleanup failure retains resources, stops submission and never claims completion.
- `build.ps1 -UpscalingPackage <validated GateA.FsrProbe package>` checks current
  GPU-source hashes, payload hashes and compiled algorithm identity; includes bundle,
  hash sidecar, dependency manifest, notices and standalone build provenance.
  Direct standalone installation rejects diagnostic packages to avoid two owners.

Windows builds, 262 managed tests and all ten DX11 GPU gates pass. Standalone
packaging also passed source/library/payload checks. Stale-source and duplicate
diagnostic rejection tests pass. These checks do not certify shipped startup.

**Standalone deployment blocked; working installation restored.** A controlled
DX11 startup trial registered settings and logged `Upscaling Off`, but the normal
1.6.0 build failed outside FSR: `Expected reference type but got type kind 17`
across ghost patches, followed by fast-load coordinator failure and game
AnimalController null exceptions. Installed working Optikist is beta-compatible
1.5.1. Candidate compatibility source exists on `origin/feat/v18-beta`, including
`d45954c` (26 files: ghost value types, preload/catalog/loading changes) and later
launch fixes through `513fa42`. No beta branch changes were merged silently.

Main DLL and original v0.19 diagnostic were restored with exact hash verification;
restored game reached main-menu controls at 9.861 seconds. No new FSR test needed
until compatible baseline is selected. Existing loading/occlusion bundles were
unchanged. Configs were unchanged at installation; trial startup generated the
new default-Off upscaling settings. Existing setting values were not deliberately
changed. The successful rollback log is retained beside the failed trial log.

Preview artifacts are isolated in `artifacts/standalone-fsr-preview`, marked
deployment-blocked in their manifest. `build.ps1 -UpscalingPackage ... -ZeepkistPath
...` refuses installation pending compatibility resolution; that guard was tested
with an empty plugin fixture too. No failed preview remains in the game.

Evidence/rollback locations:

- GPU-validated package: `artifacts/shipped-fsr-probe/e4cc3c89ab7648d9ad047126540b8b2c/GateA.FsrProbe` (not installed).
- Incoming benchmark, failed startup, rollback log and quarantined trial payloads:
  `artifacts/install-backups/standalone-fsr-5f52d31a2d5642efa52f74d4bd6ae28b`.
- Original main DLL backup: `X:\Steam\steamapps\common\Zeepkist\BepInEx\backups\performance-0d6e2f9c0db449c7b6bab90b4cd17977`.
- Restored main DLL SHA256: `38983510b22a5e83e19614b41b5cc1b96c298ce8f4fe9bced1665643eb356691`.

Fresh passing gate IDs (under `artifacts/upscaling-validation`):
GameCameraSelection `317b3da88ec24418950ce5f8ad8528ad`;
Fsr `800215dba673469e8518069f2d62d1f5`;
FsrScene `ff306f82b80542b09ed9885d824b1a05`;
FsrPostProcessing `3ead8c860d1d42d185aeaab3a53a8f1e`;
FsrPostProcessing/HX `7698a16230b44abb8ce341a5a5774a08`;
Automatic/HX `f6fbcc42e1fb47f990c5ea7f5bd9f5d4`;
Presentation/Gamma `a6fe42d936654b14b69207ec4b3f841b`;
Presentation/Linear `deca024c26a942fa938c60cbf43d8d1a`;
Presentation/Gamma/HX `146534ac814c49f0a7e99cc84744b841`;
Presentation/Linear/HX `c13871f76e75488bb04ef77e719344ee`.

Separate incoming log issue: `LightLOD.Update pattern mismatch: enabled=3,
shadows=1, random=1` occurs after benchmark. No LightLOD patch changed here.

## Previous batch: v0.19 automated performance comparison

User validates v0.18 sky and moving-object appearance. On the latest tested level,
1440p/v-sync off: vanilla 150 FPS, Quality 125, Balanced 135, Performance 145.
These are user measurements, not directly comparable with the older 350 FPS level.
Incoming Player.log SHA256:
`5554de64568dfc43f0cce76ff9284f42afa9f26ef40c9a80ba46c1cde0a21c6a`.
UI isolation now costs about 1 ms/frame; hierarchy about 0.02 ms. Neither CPU
submission counters nor total frame time identify individual GPU pass costs.

v0.19 adds F6 in fixed photomode: vanilla, spatial reference and FSR at each of
Quality/Balanced/Performance, with 3 seconds warm-up and 10 seconds measurement
per mode (about 91 seconds total). It logs actual frame-time mean, p95, p99 and
FPS from total elapsed frame time, plus supported Unity CPU/GPU timing samples.
Unavailable, invalid and duplicate hardware samples are excluded, not treated as
zero cost; delayed samples do not provide per-pass GPU attribution. Diagnostic
pixel readbacks are suppressed throughout the benchmark.

Camera movement, leaving photomode, resolution/frame-limit changes, F6 or manual
mode changes cancel and restore previous backend/quality/reference settings.
Completion and plugin shutdown also restore settings. Keep camera stationary;
choose a repeatable scene without other changing workload for comparisons.
The benchmark does not freeze gameplay or promise gains in CPU-bound scenes.

A single-root Component traversal prototype measured 0.604 ms versus 0.574 ms
for current scene traversal, so runtime traversal is unchanged. No sky or FSR
reconstruction changes in this batch. Windows diagnostic build and 251 managed
tests pass. All ten DX11 GPU gates pass, including four presentation/resize
combinations (Gamma/Linear, with/without HX). Final logs scanned clean for
exceptions, attachment mismatches, shader errors and C# errors. Live F6 controller
behaviour and availability of shipped-player hardware timings remain unverified.

Installed with game closed after verifying 66 current sources and seven payloads:
`artifacts/shipped-fsr-probe/1de33536234740f9872ce4d2ec24f572/GateA.FsrProbe`.
Previous diagnostic backup:
`artifacts/install-backups/fsr-c62011566e614b2e87ccaf7184f0c639`.
Main Optikist DLL and diagnostic config hashes unchanged after installation.

Fresh passing log IDs under `artifacts/upscaling-validation`:

- GameCameraSelection: `98ed9c3227fe406b8d92cbd8a6bf0db3`
- Fsr: `6c0c26b44771432f9567f53b2170255c`
- FsrScene: `8b8db7b2ac4a4cafb0311632d8409aeb`
- FsrPostProcessing: `51f9e8cf5f7d4d1b9f52b9cf04124056`
- FsrPostProcessing/HX: `e42b0a13aae44f8ebde79c1053625a2c`
- PostProcessingAutomatic/HX: `07ea065ca8f64d11994e448dba2bf549`
- PresentationResize/Gamma/FSR: `a7d01d45cbf541429c60e826904abc71`
- PresentationResize/Linear/FSR: `0581f7fc5b83457294288be8a2e34b47`
- PresentationResize/Gamma/FSR/HX: `e86489dd63714b2aa1dfece984803c52`
- PresentationResize/Linear/FSR/HX: `e8f4702843524b7dac87f95a13ae6870`

Next live check: enter photomode in the same level, keep v-sync off and camera
stationary, press F6 once. Wait for BENCHMARK COMPLETE (~91 seconds), confirm
original mode restored, exit normally, and provide Player.log. No manual quality
cycling required. F6 cancels if needed. No FPS improvement claimed for v0.19;
this batch provides controlled comparisons before choosing further optimizations.

## Previous batch: v0.18 reusable scene isolation traversal

User validates v0.17 sky and moving-object appearance; reports approximately
110 FPS active versus 350 FPS vanilla at 1440p/v-sync off. Incoming log SHA256:
`6b7892a8a3709b5355be246f998e1fb9c84a482c817a3e54cb2e76d0dbbc41e6`.
Steady Performance frames measure approximately 9 ms total, 2.92–2.96 ms CPU
maintenance, of which 2.89–2.94 ms is UI maintenance. This confirms lower CPU
maintenance than v0.16; it does not attribute the remaining frame time to GPU
reconstruction or prove that eliminating UI work alone restores native FPS.

v0.18 replaces per-frame sorted global renderer queries with per-scene root and
component traversal using reusable lists. Renderer membership is still refreshed
every frame, including inactive/new/reparented objects, rather than periodically
trusting a stale cache. Initial scene discovery retains DontDestroyOnLoad scenes;
SceneManager supplies newly loaded additive scenes and unloaded scenes are pruned.
UI hierarchy and isolation timings are separate included subsets of maintenance.
No sky/reconstruction algorithm changes in this batch.

Added a 4096-inactive-renderer fixture, additive scene creation/removal, newly
created hidden-in-hierarchy CanvasRenderer collision rejection, and a synthetic
traversal versus sorted-query comparison (not a cross-hardware speed guarantee).
Windows Release build, all 245 managed tests and ten GPU gates pass. v0.18 deployed;
v0.18 live CPU/FPS gains remain unverified.

New stress fixture passes: 0.654 ms traversal versus 0.881 ms sorted-query
comparison for 4096 inactive renderers (20 iterations). This synthetic CPU
comparison does not establish gameplay FPS. Temporary fixture scene assets are
removed after testing. Editor-only additive-scene setup required a temporary
saved scene; the initial fixture failures did not relax runtime isolation.

Fresh passing DX11 log IDs under `artifacts/upscaling-validation`:

- GameCameraSelection: `529b1472afe742a891e736a98ea6626d`
- Fsr: `f9e7114dd63d4301972f8f9746e4bffa`
- FsrScene: `2a91ca1890824a308a33078e639d2e1c`
- FsrPostProcessing: `43c2101ec7a543879cdefc9c96be1138`
- FsrPostProcessing/Hx: `b25994809e3241aeb31111cca1a9ed71`
- PostProcessingAutomatic/Hx: `886124cc74df4089b54d045e615dae16`
- PresentationResize/Gamma/FSR: `315ea3f2389b4e16b4c50e2f5523ebc8`
- PresentationResize/Linear/FSR: `c839e865024d45f4a83e616fde0a52fd`
- PresentationResize/Gamma/FSR/Hx: `1afaaf188f1c4284abc244d4c5ccb5cb`
- PresentationResize/Linear/FSR/Hx: `bfecf2c7f7b34b4aa8f791002643affb`

Installed package
`artifacts/shipped-fsr-probe/d73a15d56b804ae18e17d4dc1c884a5d/GateA.FsrProbe`
with game closed after checking 64 current source hashes and seven payloads.
Previous diagnostic recoverable at
`artifacts/install-backups/fsr-e1e95b8d01744354a373d3d6a4f830b7`.
Main Optikist DLL/config preserved; final ten logs scanned clean for exceptions,
attachment mismatches, C# errors and shader errors. Temporary fixture assets
were removed by the test; no user scene was overwritten.

Next live check: fixed camera, same level, v-sync off; hold vanilla, F8 spatial
reference, and FSR at each F11 quality for 15 seconds each. Check UI/sky remain
correct, then exit. UI isolation and hierarchy timings are included subsets of
UI maintenance, itself included in maintenance; do not add these counters.

## Previous batch: v0.17 UI maintenance CPU regression

User validates v0.16 activation, sky and absence of visible object ghosting.
Reported 1440p/v-sync-off comparison is approximately 350 FPS vanilla versus
90 FPS active. Incoming Player.log SHA256:
`bfb79dc133976cba6c0448455930c12172d63fc6c6f43311e184f65dc62c50c1`.
Steady FSR and spatial-reference frames both show approximately 7.3 ms of CPU
maintenance within 11 ms frames, versus approximately 0.02 ms maintenance and
2.96 ms frames Off. These are CPU measurements, not GPU attribution; the
comparison implicates common maintenance rather than reconstruction alone.

v0.17 removes Resources.FindObjectsOfTypeAll renderer scans from each UI refresh:
loaded Workshop prefab assets are irrelevant to live UI-layer isolation. It
restores scene-only FindObjectsOfType(includeInactive:true) scans each frame,
retaining inactive scene claimant checks. UI Camera.CopyFrom now occurs once
per lease, not once per frame (temporarily copying deferred/HDR scene state).
Subsequent refreshes update changed pose/lens/projection/depth only and reject
foreign changes to owned rendering configuration. UI hierarchy/physics checks,
pooling/reparent restoration and full-resolution output remain enforced.

Added UI-maintenance timing as an explicitly included subset of total maintenance.
Tests cover 100 stable refreshes with exactly one CopyFrom, lens changes and
foreign rendering-path rejection alongside existing pixel, resize and isolation
tests. Windows Release build passes without warnings/errors; 245 managed tests
pass. All ten GPU gates passed and v0.17 is deployed. No v0.17 FPS improvement
claimed yet.

Fresh DX11 validation log IDs under `artifacts/upscaling-validation`:

- GameCameraSelection: `aab67b1e4fdc48cd9005cd9e716bea57`
- Fsr: `e6885669bbfa4ee88a999c448fa28886`
- FsrScene: `1e2ff5c87d494d79875ccdca7d9548f4`
- FsrPostProcessing: `3d9d8526a2b04209b24edda9adb36317`
- FsrPostProcessing/Hx: `eb20f76e421a4344b19b842dd6e94c7d`
- PostProcessingAutomatic/Hx: `5d5fd30a632c4360a908c1322e082342`
- PresentationResize/Gamma/FSR: `ab3502c3645c49ec8c01fe1ec89e2e42`
- PresentationResize/Linear/FSR: `1103cb357a5d42b1b40b2787b4c056b0`
- PresentationResize/Gamma/FSR/Hx: `3e0a7e48ded9409e8a5c4fea2752f77d`
- PresentationResize/Linear/FSR/Hx: `4fddc970cd664e3dbaa25e6977bd435e`

Package `artifacts/shipped-fsr-probe/300b3ec73d2b492481a5e4be7531754e/GateA.FsrProbe`
installed with the game closed after verifying 64 source and seven payload
hashes. Previous diagnostic recoverable at
`artifacts/install-backups/fsr-d6ffbdca13584acfa2156d762230e5f8`.
Production DLL and diagnostic config preserved. Final logs scan clean for
attachment mismatches, exceptions, C# errors and shader errors.

Next validation: same level and fixed camera, v-sync off; compare vanilla,
F8 spatial reference and FSR at each F11 quality for at least 15 seconds each.
Check UI/sky remain correct, then exit. Compare UI-maintenance subset with total
maintenance; these overlap and must not be added. This batch does not establish
a GPU speedup or remove all CPU overhead from camera integration.

## Previous batch: v0.16 shipped sky bindings and unavailable-path cost

Incoming v0.15 Player.log SHA256:
`1b146008cc7ebb6792225aea5e91470a3ba6229d97d2579412052f3fae5b4be3`.
Startup GPU checks and one-shot vanilla colour capture succeeded. No gameplay
FSR frames were acquired: both gameplay and photomode rejected the legacy-only
sky lookup. Thus this log cannot validate the prior sky/ghosting correction.
Repeated unavailable setup cost approximately 3.4–3.8 ms per frame.

The shipped `Soapbox.prefab` and `Flying Camera.prefab` use child sky cameras
with `CopyRect.thisCamera` and `CopyRect.otherCamera`, not the legacy
`SkyboxCamera.baseCamera` follower. The flying-camera child inherits its pose,
uses depth 9 before scene depth 10, and clips at 1000–300000; `CopyRect.LateUpdate`
copies FOV while preserving those independent clip distances.

Implemented explicit child CopyRect binding discovery plus legacy compatibility,
duplicate-reference deduplication and ambiguity/inactive rejection. No camera-name
or render-order guessing. The existing lease still validates attachment, clear,
viewport and render order, requires same-frame sky rendering and restores state.
Failed setup retries are limited to once per second for an unchanged camera;
camera switches and Off/on requests retry immediately. The throttle does not
skip validation or maintenance of an acquired camera.

GPU fixtures now use the shipped parent/child topology and independent sky clip
range. New regressions cover candidate rejection/deduplication, cooldown expiry,
camera switches and explicit retry reset. Windows Release build and all 245
managed tests passed. All ten GPU/package gates passed; v0.16 live visuals and
performance remain unverified. Production activation remains Off.

Fresh validation logs under `artifacts/upscaling-validation`:

- GameCameraSelection: `805539f410004325874b574a320195c4`
- Fsr (sky selection, retry and GPU lifecycle regressions): `86264b6d84744ba2a0ed2ca88c5d6277`
- FsrScene: `9db283639c4e46dab14a44ae8c050c80`
- FsrPostProcessing: `f1a4d52cb05c45dfba6fd9e748360661`
- FsrPostProcessing/Hx: `88c76d0bf22049fb9a2cce85d5f0283b`
- PostProcessingAutomatic/Hx: `d392e506db7a4d5b8f415afb00b234a1`
- PresentationResize/Gamma/FSR: `8937be8bf37c4a93b51e640f5435345b`
- PresentationResize/Linear/FSR: `3cc4311458554a53884912c7e9fbf9f3`
- PresentationResize/Gamma/FSR/Hx: `b5400c034ddb4819a8c0442d62761ea5`
- PresentationResize/Linear/FSR/Hx: `4e7d23e94bb746d68f704645a148fe2d`

An earlier post-processing fixture run rejected its inactive parent hierarchy.
Fixture lease acquisition now waits for normal activation; no runtime guard was
relaxed. Only the fresh passing batch above is eligible for packaging.

Installed v0.16 package
`artifacts/shipped-fsr-probe/999c970399f94ea28ab71b4bce4ab397/GateA.FsrProbe`
after all 64 source and seven payload hashes matched. Game-closed installer
preserved config and backed up the previous diagnostic at
`artifacts/install-backups/fsr-71f901aaf84c4afea681e54a7f1d9a81`.
All ten final logs scanned clean for attachment mismatch, exceptions, shader
errors and C# errors. Main Optikist DLL remains unchanged; production stays Off.

Next live validation: enter a night level, leave vanilla active five seconds,
then compare F10 FSR and F8 spatial reference for at least 15 seconds each.
Check sky, moving-object trails and F11 quality/FPS; exercise photomode and
reload, then exit normally. No visual or performance success is inferred from
compilation or synthetic GPU tests.

## Previous batch: v0.15 paired sky-camera composition

Incoming v0.14 Player.log SHA256:
`6da6a3379b4d235ec237c21cbc1cca09a7d8993f706ab8a8ce038532b681784f`.
Batch 5778 samples sky (device depth zero) already at RGB 21.81/18.03/21.08 in
opaque colour, before Hx and reconstruction. FSR preserves its input; output
after post-processing remains around 22.22/18.35/21.44. No nonfinite samples.

Concrete missing game contract: `CreateSkyboxCamera.SetClearFlags()` switches
gameplay to Depth-only clearing. `SkyboxCamera` separately renders the background
before gameplay and follows its pose/FOV in LateUpdate. Previously only gameplay
was redirected to the persistent FSR scene target. Sky stayed on the backbuffer,
leaving old scene colour behind uncovered pixels; repeated post-processing/Hx
could brighten that retained colour and produce trails. Changing exposure or
FSR temporal weights cannot fix this missing background pass.

Implemented:

- Bind the active paired sky camera to the same prepared colour/depth target
  before native camera scheduling. Keep its masks/materials/render path and the
  game's depth-only gameplay clear. Apply matching jitter after sky LateUpdate.
  Restore sky target, aspect, MSAA and projection after scene rendering.
- Refuse depth-only takeover without one valid active SkyboxCamera pair. Require
  actual same-frame sky rendering before gameplay; do not treat stale texture
  contents as a valid FSR frame. GPU resources retain the existing session lifetime.
- Add a negative-control GPU regression that reproduces stale bright colour
  with depth-only gameplay, then validates dark background replacement at every
  FSR quality, attachment/jitter agreement and exact sky-camera restoration.
- Normal-loop post-processing and standalone FSR tests now include separate sky
  and depth-only scene cameras, including Hx and Gamma/Linear presentation.
- Diagnostic-only one-shot vanilla opaque capture leaves camera state unchanged,
  detaches after one render and frees its texture only after queued consumers
  complete. Missing completion retains bounded diagnostic resources until exit.
  Logs sky material/texture identity, tint and exposure before/after takeover.
- Add matrix-derived static-camera motion reference samples alongside raw object
  motion, for both texture-Y conventions. Diagnostic only: no camera-only motion
  substitution, sign flip, exposure compensation or constant history resets.
- Use order-independent loaded-renderer enumeration for UI layer validation,
  excluding asset-only objects. Full per-frame collision checks remain; live CPU
  benefit is not established yet.

Windows Release build passes with zero warnings/errors; all 245 managed tests
pass. The fresh DX11 FSR gate proves the stale-colour negative control and fixed
sky stack in `harness-Fsr-Direct3D11-51011da604bf404395b875ceec47acf1.log`.
This is GPU harness evidence, not certification of the shipped sky shader or
gameplay performance. UI enumeration changes have no measured speedup claim.

All ten fresh DX11 GPU gates passed. Final standalone Gamma/Linear runs, without
and with Hx, validated 540 presentation frames total, resize and quality changes:

- GameCameraSelection: `fb522ae181624832ab4dbe83c880d385`
- Fsr: `51011da604bf404395b875ceec47acf1`
- FsrScene: `71d05791016e446b8caf827eec4cae94`
- FsrPostProcessing: `e792aafea3664365bbab2123b54f00bf`
- FsrPostProcessing/Hx: `fe3d50aaf03e445da512eb27caded6a1`
- PostProcessingAutomatic/Hx: `9c47bfe96d5f43b4aa41aae096141bd3`
- PresentationResize/Gamma/FSR: `acde6ae5d43d4020b23339ffaa606e6c`
- PresentationResize/Linear/FSR: `460d8898e27c49d4934a9909847cea92`
- PresentationResize/Gamma/FSR/Hx: `258dc637cc3b462f81ea630f435f69f8`
- PresentationResize/Linear/FSR/Hx: `65c20039725f4bc89cd192fef2f06be3`

IDs identify logs under `artifacts/upscaling-validation`. Final ten-log scan found
no colour/depth mismatch, exception, C# compilation error or shader error.
Installed package `artifacts/shipped-fsr-probe/c7368d15c626497e8a18747c8e5e8323/GateA.FsrProbe`
after verifying 64 current-source hashes and seven payload hashes, with game
closed. Previous diagnostic recoverable at
`artifacts/install-backups/fsr-78efafb1137a4458bca6467c62d6e2cb`.
Main Optikist DLL and existing diagnostic config preserved. No v0.15 live visual
or performance result is claimed.

Live validation remains required: night sky, trails, F10/F8 comparison, F11
qualities, photomode, reload and exit. Leave vanilla active briefly after entering
the level so its automatic one-shot baseline completes, then hold FSR/reference
for 15 seconds each. Production registration stays Off.

## Previous batch: v0.14 after-image tests and bounded stage evidence

Incoming v0.13 Player.log SHA256:
`5435424e10d944be03f4e319b9d3ef7ac5f963a49122363f2f91762f123f92e4`.
All three qualities activate and switch without the old preparation mismatch.
User reports a white night sky, after-images while moving the camera, and lower
FPS than vanilla. Steady active maintenance intervals are now around 3 ms, but
rapid mode switches mixed old timing samples; these logs do not establish
like-for-like GPU or end-to-end speedups. Spatial reference was exercised; the
user's follow-up "Yes" was interpreted as white sky in reference mode too
(assumption explicitly stated). This points to the shared path rather than FSR
reconstruction alone. Separate LightLOD patch errors persist
outside this FSR change.

v0.14 changes:

- Avoid writing unchanged UI layers and Canvas.worldCamera each frame. Preserve
  per-frame ownership/foreign-renderer validation and exact restoration.
- Reset timing windows on backend/quality/reference changes. Diagnostic sampling
  also invalidates timing until queued readbacks complete. Hold a mode steady
  before comparing timings; CPU submission time is not GPU time.
- Extend the moving-scene GPU test beyond centroid checks: bound red energy
  outside the current silhouette plus two input pixels to 3%. This passes the
  harness scene; shipped material/object motion remains unverified.
- Diagnostic plugin only: after 120 consecutive presented frames in one setting,
  sample five 8x8 regions from opaque colour, linear input after Hx, reconstructed
  linear colour, post-processing/UI output, depth, motion and reactive mask.
  At most six batches per process (one per distinct status). No steady-state
  readbacks, full-screen downloads, disk image captures or native pointers.
  Each log sample carries batch ID, stage, normalized location, RGB mean/range
  and nonfinite count. Sky shader/exposure and project colour space are logged.
  Readbacks queue after presentation and before subsequent retirement markers;
  callbacks retain no texture references. Production has no diagnostic observer.
- Add GPU tests of regional ARGBHalf/RFloat/RGFloat readback conversion to
  RGBAFloat, including HDR above one. Pinned jitter/motion conventions checked
  against upstream; no speculative sign flips, exposure clamp or history reset
  every frame added.

White sky and shipped ghosting remain unresolved. The next game log can identify
which stage introduces white output and whether motion/reactive inputs are sane.
One combined live run: compare F10 vanilla, FSR ACTIVE and F8 spatial reference
with the night sky visible; keep each active mode steady for 15 seconds. Then
rotate/move the camera, cycle F11, reload and exit normally. No extra diagnostic
hotkey or command is required. Defaults remain Off.

v0.14 validation: Windows Release/diagnostic builds passed with zero warnings
and errors; 245 managed tests and all ten GPU gates passed. Four standalone
variants cover 540 validated frames. Final ten logs have no native attachment
warning, exception or shader error. Focused diff checks passed.

Package: `artifacts/shipped-fsr-probe/dad04b5086d845c1bf9513cf610a9e35/GateA.FsrProbe`.
Verified 62 source hashes and seven payload hashes, then installed while game
closed. Installer verified deployed payload hashes. Previous diagnostic backup:
`artifacts/install-backups/fsr-46a7aead34a04685b4a4bda4223f5aff/GateA.FsrProbe`.
Main Optikist DLL and diagnostic config unchanged. Colour/ghosting resolution and
additional FPS benefit are NOT claimed from these tests.

Final GPU log IDs under `artifacts/upscaling-validation`:

- GameCameraSelection: `1845c701ad33470fafa6ec70cd9040f0`
- Fsr: `e36ef6a7d2154069a5fac5d61461a928`
- FsrScene: `3226067e3586431eb951aee33254104c`
- FsrPostProcessing: `06f3465967fc41b6a5a4658d94b3b974`
- FsrPostProcessing Hx: `82245874862c4969ad4d0bbb5ebda4d1`
- PostProcessingAutomatic Hx: `c6c4c52f2a73495790b7a654070e4aeb`
- PresentationResize Gamma: `401743fee39641d29172dc714c2fc4b7`
- PresentationResize Linear: `1b6efb5071d84bc3bf4f343d8bfe8254`
- PresentationResize Gamma Hx: `ae1c35e98e7345c59627e15d2f5084fd`
- PresentationResize Linear Hx: `6ee548026ae64551a261e531319a4a9d`

## Previous batch: v0.13 frame settings, CPU scan reduction and colour isolation

Incoming v0.12 Player.log SHA256:
`4fdd60f0e3b6e718f02c85a849ea6993c66bd3ef2fbdb6d5dc1549397726d030`.
FSR presents sustained gameplay frames without the previous native attachment
failure. User reports blown-out sky, oversaturated lighting and low FPS. Log
shows maintenance averaging up to 14.05 ms (20.25 ms peak in that interval),
versus roughly 0.06 ms command recording. F11 also changes quality after target
preparation, triggering `Prepared camera/settings changed before culling.`

v0.13 changes:

- Latch quality at target preparation and consume that exact value at pre-cull.
  Later settings changes apply next frame. Actual frame quality is logged
  separately from requested quality. The pipeline mismatch guard remains;
  regression checks reject mismatched settings then consume the valid frame.
- Replace the every-frame global Transform isolation scan with Renderer and
  CanvasRenderer checks, including inactive objects. Initial unused-layer
  discovery stays exhaustive. Empty transforms do not render; foreign renderers
  still fail closed. No cached list that misses newly spawned renderers.
- Add F8 spatial reference: same reduced scene resolution, Hx, HDR preparation,
  post-processing and full-resolution UI, but no FSR reconstruction or jitter.
  HUD explicitly labels this NOT FSR. Mode changes latch at frame preparation;
  resuming reconstruction resets history. No runtime pixel readbacks added.
- Add GPU tests for bright/dark HDR (128x and 0.01x fixture intensities), spatial
  reference/reconstruction transitions, history reset and preserved HDR output.
  Baseline FSR passes these tests without exposure changes. Synthetic tests do
  not reproduce the shipped sky/colour problem; no arbitrary exposure fix or
  claim of corrected live colour/performance.

Combined live check after deployment: F10 enables the path; compare F8 reference
against FSR at a fixed camera position with sky visible, then compare F10 Off.
Leave each state steady for at least ten seconds for labelled CPU/frame samples.
F11 cycles all qualities; check photomode, UI, Hx, reload and normal exit in the
same run. FSR remains experimental and production registration remains Off.

v0.13 validation/deployment: Windows Release and diagnostic builds passed with
zero warnings/errors; 245 managed tests and all ten GPU gates passed. Standalone
Gamma/Linear, Hx off/on variants validate 540 frames. Final ten logs contain no
native attachment warning, exception or shader error. Focused diff check passed;
unrelated pre-existing source/metadata whitespace remains untouched.

Package: `artifacts/shipped-fsr-probe/a0348cf830694ef6b07404387d6629a5/GateA.FsrProbe`.
All 61 source hashes and seven payload hashes verified before installation;
installer verified installed payload hashes. Installed in
`X:\Steam\steamapps\common\Zeepkist\BepInEx\plugins\GateA.FsrProbe` while game closed.
Previous diagnostic recoverable from
`artifacts/install-backups/fsr-9fffc9c17ed04056ab1634d0bc359fd0/GateA.FsrProbe`.
Main Optikist DLL and diagnostic settings preserved. Live colour and performance
remain unverified; the reference toggle is an isolation tool, not a colour fix.

Final GPU log IDs (under `artifacts/upscaling-validation`):

- GameCameraSelection: `86e810ce84f544089cad858395cdc154`
- Fsr: `e95a142058f84629872d04de2232440c`
- FsrScene: `86044d3eb9a94482b2eba15c3c5df956`
- FsrPostProcessing: `43f4324f9da245658e919b4018b21217`
- FsrPostProcessing Hx: `02eceff8c5934471b12646638a576c33`
- PostProcessingAutomatic Hx: `8e37aa26f2804248aa9c66de3d74a576`
- PresentationResize Gamma: `af6eeb555c5a47228a8ee8c2c682f418`
- PresentationResize Linear: `af6e25bbb9144efaa888dc176347a32c`
- PresentationResize Gamma Hx: `915dc45598334a889cb82592a55b2c2c`
- PresentationResize Linear Hx: `d89047cda8dd4f10b744511ab9b34cda`

## Previous batch: v0.12 two-phase scene attachment ownership

Incoming v0.11 Player.log SHA256:
`ccaa8aa17ec6f3281942057545fdaa3c3d38136f8b24083115ff546120b6ed5e`.
Hx reported matching 1707x960 full and 854x480 scaled descriptors/identifiers,
half resolution, temporal enabled, upsample blur zero, density disabled. The
same native warning still occurred and FSR stopped after one presented frame.
The Forward-only UI change did not resolve it. No active steady-state FPS data.

v0.12 changes the scene attachment lifecycle rather than suppressing warnings:

- Prepare/allocate/bind scene colour and depth before Unity schedules cameras.
  Pre-cull consumes that exact owned target without assigning targetTexture
  again. Jitter and history still capture the final camera matrices at pre-cull.
- Carry full output dimensions explicitly, independent of the now-small camera
  target. Keep display aspect while odd input dimensions are bound. Preparation
  does not freeze subsequent FOV/projection updates. Shipped single-player
  cameras restore automatic aspect; harness callers can retain explicit aspect.
- Exact prepared-target identity participates in eligibility checks. Cancelling
  preparation, Off, detach and shutdown restore unrendered ownership; foreign
  replacement targets are not overwritten. GPU submission/retirement rules stay
  unchanged. Scene completion still precedes full-resolution presentation.
- The FSR fixtures use the same preparation path. Added tests for unchanged
  temporal/AA state during preparation, later camera-controller changes,
  repeated cancellation, foreign-target rejection, automatic aspect restoration
  and shutdown before rendering. Existing three-quality dispatch, jitter,
  motion, history, UI, Hx and resize assertions remain enabled.

The early-binding test initially caught Unity automatically changing projection
with target aspect. The aspect lease fixes that failure; assertions were not
removed. Live resolution of the native warning remains unverified until the new
build runs in Zeepkist. Production FSR registration remains Off.

Final v0.12 validation: Windows Release and diagnostic builds passed with zero
warnings/errors; 245 managed tests and all ten GPU gates passed. The four
standalone variants verify 540 FSR frames with early target preparation,
Gamma/Linear, Hx off/on, resize, motion, jitter, UI and same-frame restoration.
Final logs contain no native attachment warning, exception or shader error.
Targeted diff whitespace checks passed.

Installed package:
`artifacts/shipped-fsr-probe/873a603df7ad472fb8fd70d87a870429/GateA.FsrProbe`.
Verified 61 source hashes and seven payload hashes. Previous diagnostic is
recoverable at `artifacts/install-backups/fsr-8d561456777c4c20844a5481a6f50558/GateA.FsrProbe`.
Installer confirmed the game was closed. Main Optikist DLL and saved diagnostic
configuration hashes remained unchanged.

One combined live run is now required: enter gameplay and press F10. If ACTIVE,
compare Off/Quality/Performance for at least 15 seconds each; F11 cycles quality.
Check fog/signs/checkpoints, UI, photomode rotation and one reload. Exit normally
and retain the LocalLow Player.log. If the native warning recurs, stop the test;
do not disable the guard. F9 remains Hx-only.

Final v0.12 logs under `artifacts/upscaling-validation`:

- `harness-GameCameraSelection-Direct3D11-69a34048218644f2bf6b0a31d39e763f.log`
- `harness-Fsr-Direct3D11-ab01b03ff5df4dd895923969e395047a.log`
- `harness-FsrScene-Direct3D11-ff93226b12e341f38c6c83c0c6c9e0f1.log`
- `harness-FsrPostProcessing-Direct3D11-ca0146ca9f3d471c8ae2b058107b8f6e.log`
- `harness-FsrPostProcessing-Direct3D11-7c8202b61b444a9296a1422564e14344.log`
- `harness-PostProcessingAutomatic-Direct3D11-e491b6242e23418e92f1868a9246ba04.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-530b02299b804f2bbb3bc8a053b1d0dd.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-25c9b18f414b4c409106cc36d5d49545.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-314c8016176d4fa0a7053d35105dbcdc.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-2737f457d1494285bc1b883db0c507ce.log`

## Previous batch: v0.11 attachment contracts and real pre-cull regression

Incoming v0.10 Player.log SHA256:
`63c6701d6d42b0dec16b7475b2af98319aefacac0bc6781914c8492efff7e3e9`.
The gameplay camera explicitly reports **no UnityOutlineFX component**. The
outline adapter was therefore not the remedy for this run. FSR again acquired
1707x960 -> 2560x1440, presented once, and stopped on the native colour/depth
warning. The logged CPU phase is not GPU attribution. No steady-state active
FPS comparison can be drawn from this attempt.

Implemented in this batch:

- Explicit Forward rendering for the leased UI camera after CopyFrom, and for
  the copy-only presenter. Previously the real UI inherited the gameplay
  camera's deferred path while fixtures used Forward. Regression checks use a
  deferred source camera, verify UI remains Forward after refresh, and preserve
  the scene's renderer. This correction is not proof of the native error's cause.
- Inspect the actual shipped Hx attachment descriptors and render-target
  identifiers immediately after its pre-cull rebuild. Check camera ownership,
  scaled colour/depth, full-resolution upsample MRTs, temporal history and
  density MRTs. Cached field metadata; no native pointers, GPU readbacks or Hx
  setting changes in gameplay. Log dimensions once per input-size change.
- Exercise the actual shipped Hx allocation methods on the GPU, across 24
  resolution/resize cases, all four Hx scales and temporal/upsample/density
  branches. Deliberately stale identifiers must be rejected. These are real
  allocations and attachment bindings, not certification of all Hx lighting
  shader passes.
- Standalone FSR now acquires inside the real post-process pre-cull callback,
  instead of the earlier fixture's LateUpdate acquisition. UI uses an explicit
  post-scene render to avoid Unity scheduling its offscreen camera first.
- Standalone presentation also restores the scene camera in presenter pre-cull,
  before the full-resolution final copy, matching gameplay's restoration
  boundary. FSR submission remains pending until all output consumers finish.
- Editor batchmode keeps the existing early acquisition path: a null-target
  camera has no Game View to schedule there. The windowed player covers the
  actual pre-cull path. Existing motion, jitter, pixel/UI, history and resize
  assertions remain enabled.

This is not yet a confirmed fix for the live native warning. The new contract
must be exercised against the actual game lighting setup; do not bypass the
native warning guard or advertise production FSR support.

Final v0.11 validation: Windows Release and diagnostic builds passed with zero
warnings/errors; 245 core tests passed. All ten GPU gates passed. This includes
24 real Hx allocator/attachment cases and 540 standalone FSR frames across
Gamma/Linear, Hx off/on and resize, using pre-cull acquisition and same-frame
restoration. Final logs contain no native attachment warning, exception or shader
error. Targeted diff whitespace checks passed; unrelated checkout changes remain.

Installed package:
`artifacts/shipped-fsr-probe/b8b3094445a7487a80836a6e5266b7d4/GateA.FsrProbe`.
Verified 61 source hashes and seven payload hashes. Previous diagnostic is
recoverable at `artifacts/install-backups/fsr-a04d977c9cfd4e61a23ff2874ba3255c/GateA.FsrProbe`.
Installer confirmed the game was closed. Main Optikist DLL and saved diagnostic
configuration hashes remained unchanged.

Live validation now required: enter gameplay, press F10 and check ACTIVE.
If active, compare Off/Quality/Performance for at least 15 seconds each; F11
cycles quality. Check UI, fog/signs/checkpoints, photomode and one reload, then
exit normally. If it stops again, retain Player.log; the new Hx contract should
name stale descriptors/identifiers or establish that they matched at pre-cull.
Do not disable the native warning guard. F9 remains Hx-only.

Final v0.11 logs under `artifacts/upscaling-validation`:

- `harness-GameCameraSelection-Direct3D11-7f6af00c4c674ed8933542a91b6a39b4.log`
- `harness-Fsr-Direct3D11-fd05c08c3b304211ba954c816213220b.log`
- `harness-FsrScene-Direct3D11-1fa448e8fc8444109faa327b42b83825.log`
- `harness-FsrPostProcessing-Direct3D11-0329b9c69eac40b493068c9acae00c84.log`
- `harness-FsrPostProcessing-Direct3D11-d0bf278410394b32b52ea6d366f80efc.log`
- `harness-PostProcessingAutomatic-Direct3D11-114ca7ea03c64b2c938397c92bbef079.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-c7640762de664d55b190eb5ac07ee62a.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-10aa19751e3e4a2ea4f60c948eabe9b9.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-07830f1dd77a4696955a8247d4ddbb53.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-65d748d6dcb9469ba3eb0db94bb708cd.log`

## Previous batch: v0.10 shipped outline attachment integration

Incoming v0.9 Player.log SHA256:
`04511889a3d10e0b3043ecfba46c1ca9565a8f0d6eb1191e41bd7ce868511329`.
FSR acquired 1707x960 -> 2560x1440, emitted one native colour/depth warning,
presented once and stopped through the guard. No steady-state active performance
sample exists. The 87.53 ms maintenance sample includes initial attachment; it is
not a measurement of every-frame maintenance.

Found a concrete unhandled shipped command-buffer producer: `UnityOutlineFX`
caches `Screen.width/height` in Awake, allocates its colour target at that size,
then binds it with `BuiltinRenderTextureType.CurrentActive` depth. The cache does
not follow FSR's smaller scene depth. This path is not an OnRenderImage effect and
was absent from the earlier Hx/post-processing fixtures. The incoming native-only
stack does not prove which buffer caused it; v0.10 logs component presence and
camera buffers so the live association can be checked.

Implemented together:

- Optikist-owned, pinned shipped-assembly outline adapter. It changes only private
  target-size caches and invokes the shipped rebuild method. Buffer/material/list
  identities and user renderer-list edits are preserved. No replacement shader or
  outline renderer is installed into the game.
- Rebuild only on dimension changes. Unchanged frames reuse the buffer; no
  two-rebuilds-per-frame path. Restore cached vanilla dimensions on rejected
  acquisition, Off, camera detach and failure/shutdown. Dynamic untracked outline
  components are refused, including disabled behaviours with live buffers.
- GPU regression uses the actual shipped component and rebuild method at
  1707x960, 1506x848, 1280x720 and back to 1707x960. Tests matching colour/depth
  binding, unchanged-frame reuse, dynamic/empty renderer lists, invalid ownership
  and exact cache/buffer/material/list restoration.
- Windowed camera-order fixture now uses deferred rendering and odd-width input
  with the shipped outline buffer attached. Its material is synthetic; a blue
  final-pass sentinel verifies execution. Existing final UI pixel checks remain.
  This does not certify the shipped outline shader's visual appearance.
- Native mismatch guard remains enabled. It records the CPU phase observed by
  the threaded logger, explicitly not GPU attribution. First acquisition/quality
  changes report rendering state and command-buffer names/sizes without readbacks.

Final v0.10 validation: Windows Release and diagnostic builds passed with zero
warnings/errors; 245 core tests passed. All ten GPU gates passed, including 540
FSR frames across Gamma/Linear, Hx off/on and resize. The new automatic outline
fixtures additionally verify 12 camera lifecycles, active/fallback UI pixels and
exactly two buffer rebuilds per lifecycle. All ten final logs were scanned: no
native attachment warning, exception, shader error or failed assertion.

Installed package:
`artifacts/shipped-fsr-probe/86b2b152e0c94d70894ba5af8307f97a/GateA.FsrProbe`.
Verified seven payload hashes and 60 source hashes. Installer confirmed the game
was closed and backed up the previous diagnostic to
`artifacts/install-backups/fsr-072bb5e83dd946ddba6e6f1bf8b90534/GateA.FsrProbe`.
Main Optikist DLL and saved diagnostic configuration were preserved.

One combined live run now required: F10 on, confirm ACTIVE; compare Off versus
Quality and Performance (F11) for at least 15 seconds each in the same scene.
Check outlines, UI, fog/signs/checkpoints, photomode rotation and one reload, then
exit normally. F9 remains Hx-only. The incoming stack does not identify its buffer:
resolution of that live warning and FPS recovery are not yet confirmed. Keep the
normal LocalLow Player.log for checking outline presence, actual camera buffers
and steady-state timings. Do not disable the native mismatch guard.

Final v0.10 logs under `artifacts/upscaling-validation`:

- `harness-GameCameraSelection-Direct3D11-1ae4a719ba7741b9a844f54edc1a5d0c.log`
- `harness-Fsr-Direct3D11-d2ddb9c6f2ae4b4ea394c7b9ebe55966.log`
- `harness-FsrScene-Direct3D11-02ef5b34444e4bf5bc7af60c7ae88434.log`
- `harness-FsrPostProcessing-Direct3D11-16693ba2f71b487c9a642cad6d90982d.log`
- `harness-FsrPostProcessing-Direct3D11-a0ec8d7f8a57430ba53f4034af6c3ace.log`
- `harness-PostProcessingAutomatic-Direct3D11-c86255a9f3094253a318f2a30efab07c.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-fc549cecc04e486f81d90784348814be.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-e25b077d56f048838b1f5c8d66a5b8a2.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-68196dd9643b4d9ba56853f3a20f63d3.log`
- `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-26b1ded017064055adc6ce567a35c094.log`

## Previous batch: v0.9 presentation path and performance diagnostics

Incoming v0.8 Player.log SHA256:
`b6400fd153bafe58fcbd483edd7c2d9c46088050ca57d5e042f3a70946706b89`.
FSR acquired and presented real gameplay frames at Quality, 1707x960 ->
2560x1440. User reported 10 FPS versus 95 FPS vanilla. The log contains 158 native
colour/depth attachment warnings with stack traces while FSR is active. This is
not a clean measurement of the FSR algorithm's cost. The exact contribution of
GPU work, CPU maintenance and error logging remains unmeasured in gameplay.

Implemented together:

- Added a standalone regression for the actual game order: low-resolution scene
  with depth -> FSR presenter -> full-resolution UI. The older fixture composed
  UI before its presenter and missed this path. The scene retains its small target
  through its image-effect callback, then the presenter restores it separately.
- This regression reproduced an incorrectly sized presenter image-effect chain:
  camera 1280x720, source/destination 854x480. Depth clearing, earlier restoration,
  clearing the active RT and binding display buffers during pre-cull did not fix it.
  Binding matching Display.main colour/depth buffers in PrepareOrder, BEFORE
  camera enumeration, fixed the reproduced image-effect destination sizing.
  OnRenderImage honours its supplied destination and leaves that destination bound
  for Unity's final copy. An OnPostRender-only experiment was discarded: immediate
  copy checks passed but stronger final-frame UI checks did not.
- Leased UI now renders explicitly into the full-resolution post-processed texture
  immediately before final submission. That texture has its own matching depth
  attachment. The plugin-owned UI camera stays disabled outside that explicit
  render, so offscreen-camera scheduling cannot run it ahead of the scene. The
  helper restores its target/enabled state in finally and is shared with the harness.
  Presenter pre-cull restores the scene after its completed image chain. Frames
  without FSR acquisition still compose UI into the vanilla image-effect destination.
- Explicitly reject null-destination submission if Camera.main still owns a
  RenderTexture, instead of silently redirecting final output. The standalone
  scene now uses the MainCamera tag and the destination gate tests rejection.
  This guard follows Unity's documented Built-in null-blit routing:
  [Graphics.Blit](https://docs.unity3d.com/2021.3/Documentation/ScriptReference/Graphics.Blit.html).
- Added six-active-frame and two-idle-fallback-frame camera-order tests per window
  size, including asymmetric one-pixel UI checker validation in both the explicit
  composition texture and the final screen, restoration assertions and a timeout.
  The new windowed-player fixture uses full-frame end-of-frame readbacks; partial
  rectangle readbacks produced misleading results and are not used for acceptance.
  Existing full-frame RGB, FSR, Hx and resize tests remain enabled. The script
  requires the new camera-order completion markers, not just old gate markers.
- UI routing gathers Canvas/CanvasRenderer components into reusable lists and an
  ownership set. Removed repeated full model-subtree walks, ancestry/component
  searches and temporary release lists. New/inactive/reparented UI, foreign layer
  claims and same-object physics remain checked every refresh. The global layer
  isolation scan is intentionally retained; no unverified polling delay is added.
- Cache immutable image-effect type metadata, while still checking live components
  and active state every acquisition. Reuse the attachment-time canvas snapshot.
- HUD/logs report five-second frame-time averages and CPU maintenance/acquisition/
  command-recording/UI-render averages and peaks, including vanilla after F10 off. These are
  CPU submission timings, NOT GPU timings or a claim of a measured speedup.
- A threaded log observer records the exact native attachment warning. The next
  main-thread maintenance boundary stops FSR submission and retains GPU resources
  until exit. It does not suppress warnings, throw from the logger, or free work
  whose completion is unknown. A persistent fault requires restart.

Preliminary Windows Release build passed; 245 core tests passed. The reproduced
camera-order regression and Gamma FSR resize run passed with early display binding,
explicit full-resolution UI and final-frame pixel checks
(`...Gamma-Fsr-edd9a585ff984a808d988d8167e22627.log`).
Final v0.9 batch: all ten gates passed. Four standalone runs verify 540 FSR frames
across Gamma/Linear, Hx off/on and three window sizes per run. Their new camera-order
fixtures additionally check 96 active/fallback UI frames. All ten logs were scanned:
no native attachment mismatch, exception, failed assertion or shader error.
Windows Release builds have zero warnings/errors; 245 core tests passed.

Installed package:
`artifacts/shipped-fsr-probe/ba7258a0bd1e4d8b8cda0d248f1abf64/GateA.FsrProbe`.
Seven payload hashes and 58 source hashes matched. Installer verified the game
was closed and backed up the previous diagnostic to
`artifacts/install-backups/fsr-f0b0d09c010647ac93e802983b67e895/GateA.FsrProbe`.
Main Optikist DLL and diagnostic config are unchanged. Gameplay defaults Off.

Live validation now required: in the same local scene, use F10 to compare Off and
Active for at least ten seconds each; use F11 to compare Quality and Performance.
Check sharp UI, signs/fog/checkpoints, photomode rotation and one reload, then exit
normally. F9 is Hx-only, not the FSR toggle. Return Player.log from the normal
LocalLow location. Native-warning resolution and FPS recovery remain unverified
until that game run; compilation and synthetic readbacks do not establish speedup.

Final logs under `artifacts/upscaling-validation`:

- `harness-GameCameraSelection-Direct3D11-88ef4c2f51f049ebb4d477f4af2ec705.log`.
- `harness-Fsr-Direct3D11-7a39e62321bb4751a81d14a8f76b9a64.log`.
- `harness-FsrScene-Direct3D11-3ae1a84166fa43b8b2605ae1c32b194c.log`.
- `harness-FsrPostProcessing-Direct3D11-88a77f81b5fd43ccb3d4628bedb2fa4c.log`.
- `harness-FsrPostProcessing-Direct3D11-c3fe145e24044e18a0a2fd71ef51f2af.log`.
- `harness-PostProcessingAutomatic-Direct3D11-12f8a5cda3fd4b11b89c02adc4971b53.log`.
- `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-5bd06274ddd443a0b5b90d1b2e5a17ee.log`.
- `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-12bedcddcaee46c5a74f0e5daac6c080.log`.
- `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-39b21a3ad5c249c69ef70bb842fbe516.log`.
- `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-7e6229e634234f6e9794acbf20005440.log`.

## Previous batch: v0.8 presentation destination and restoration boundary

Incoming v0.7 Player.log SHA256:
`cbbd0a863de68b6c141d30d4ab2702e9a4a0e01b756302ee80b470e22cb37eda`.
UI routing succeeded and gameplay acquired a Quality frame at 1707x960 for
2560x1440 output. It then reported `Dimensions of color surface does not match
dimensions of depth surface` and rejected presentation. No presented gameplay
frame was recorded. This is progress beyond UI eligibility, not visual acceptance.

Implemented as one presentation/lifecycle batch:

- The late Hx callback only arms output. Scene target restoration is deferred to
  the separate presentation camera's OnPreRender, after the scene image-effect
  chain returns. Restoring targetTexture inside that chain could invalidate its
  colour/depth binding; this is the working explanation for the native warning,
  not a claim that the warning's cause has been confirmed by a live rerun.
- The pipeline rejects restoration while Camera.current is the scene camera.
  The pre-render boundary uses the documented Camera.current event context.
- Submission honours the actual OnRenderImage destination, including a matching
  intermediate RenderTexture, instead of unconditionally rejecting it and blitting
  to null. Camera/backbuffer geometry still must match. Wrong-size, multisample,
  dynamic, aliased and non-2D intermediate targets remain rejected.
- Mismatch diagnostics now include camera dimensions, viewport, target display,
  stereo state, camera target and destination, rather than only source/screen sizes.
- Standalone presentation harnesses now instantiate Fsr31GameplayPresenter itself.
  Their independent RGB readback observes its submitted destination and checks the
  before-presentation callback happened in the same frame; the old duplicate
  OnRenderImage presenter implementation is removed.
- New GPU tests verify intermediate destination pixels, size/alias rejection,
  pending-state preservation and duplicate submission rejection.
- The harness now fails on the exact native colour/depth attachment mismatch
  warning even if its normal completion markers are present. Batch logs are also
  scanned before deployment, including gates started before this runner check.

Unity's documented image-effect contract requires writing the supplied destination
and allows intermediate RenderTextures between image effects:
[OnRenderImage](https://docs.unity3d.com/2021.3/Documentation/ScriptReference/MonoBehaviour.OnRenderImage.html).
The Camera.current reference specifies render callbacks including OnPreRender:
[Camera.current](https://docs.unity3d.com/2021.3/Documentation/ScriptReference/Camera-current.html).

Focused destination/UI GPU gate passed:
`harness-GameCameraSelection-Direct3D11-2b6989d8aaae45b29969218c9d67591d.log`.
Core tests: 245 passed, zero failed/skipped. Live v0.8 presentation and resolution
of the native colour/depth warning still require a game run. Production defaults
remain Off; unrelated LightLOD errors are not addressed by this batch.

Final v0.8 batch: all ten gates passed. The four standalone runs use the actual
gameplay presenter and validate 540 presented frames in total across Gamma/Linear,
Hx off/on and resize. An explicit scan of all ten logs found no native attachment
mismatch, exception or shader error. Final Windows builds have zero warnings/errors.

Logs under `artifacts/upscaling-validation`:

- `harness-GameCameraSelection-Direct3D11-78ccb6cb657040968f18542e9c88660c.log`.
- `harness-Fsr-Direct3D11-3cf2c4b540344636a48c5ad35dd4c2d4.log`.
- `harness-FsrScene-Direct3D11-cadce48c12b2498bba704f37e0da50d9.log`.
- `harness-FsrPostProcessing-Direct3D11-53658f322aef413b878ce4c6bf7c3f04.log`.
- `harness-FsrPostProcessing-Direct3D11-11d66f63535c4f0c854cfeae0f79286a.log`.
- `harness-PostProcessingAutomatic-Direct3D11-68ca8d6054654c188c7ff719b8b6b9e3.log`.
- `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-b0793c5203154eaca46d7a6c61f83143.log`.
- `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-641ff56e4fe740f8b09862399c765bfd.log`.
- `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-6d61cf8cbac74131a762784efdd6614d.log`.
- `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-be545a7e90994b45b04a8e9ed5223196.log`.

Installed package: `artifacts/shipped-fsr-probe/e693e80d9f644621a0dc6939b81cba31/GateA.FsrProbe`.
Source hashes matched the checkout; installation required the game closed and
verified payload hashes. Previous diagnostic backup:
`artifacts/install-backups/fsr-6ba16903566d423195a8cfa26bb808a1/GateA.FsrProbe`.
Main mods and config are unchanged. Gameplay defaults Off. Live v0.8 remains
unverified: use F10 after startup PASSED, check increasing presented frames, then
quality changes, photomode, UI, reload and exit. Return Player.log to verify that
the colour/depth warning is absent as well as confirming visual output.

## Previous batch: v0.7 mixed UI/model hierarchy support

Incoming v0.6 Player.log SHA256:
`67faf4b9f69cc4aed66ac09804b4be7743421fa6243afec0626875baf3215eb0`.
FSR was requested but never became active. The rejection was `Screen UI subtree
contains physics or scene geometry; layer routing refused.` Hx setup rejection
correctly remained retryable this time. Startup synthetic GPU checks passed; they
are not gameplay acquisition or presentation evidence.

Inspection of the exported IntroScene2 hierarchy under `3D Canvas` confirmed
soapbox, character, wheel and paraglider MeshRenderer/SkinnedMeshRenderer objects,
plus mesh/box/sphere/capsule colliders. Rejecting the entire subtree was too broad.
The unrelated LightLOD transpiler error remains present and outside this patch.

Implemented together:

- The UI lease now routes only GameObjects with Canvas/CanvasRenderer components,
  not every Transform beneath a canvas. Preview models and physics retain their
  original layers, enabled state and scene rendering path, including dormant objects
  later activated. They are not claimed to be native-resolution UI.
- Physics or Renderer components on the same GameObject as routed UI still cause
  rejection, with the object's name. World-space child canvases and foreign layer
  claims remain rejected. No collision matrix or collider is modified.
- Pooled/reparented UI objects regain their saved layer when leaving the lease;
  newly attached UI receives the leased layer. Disposal remains idempotent and
  restores original canvas cameras and layers without overwriting foreign changes.
- HUD separates acquired and presented frame counts. Logs identify successful UI
  routing, first/new-camera/new-quality acquisition dimensions, presentation counts
  and the stage of a fault. FSR ACTIVE still requires actual presentation.

Expanded GPU regression passed:
`harness-GameCameraSelection-Direct3D11-4f4c1c42895b452e80e91ba58297b26c.log`.
It checks native checker pixels at three sizes, low-resolution UI exclusion,
preserved model/physics layers, dormant activation, dynamic reparenting, layer
conflict, same-object physics rejection and restoration. Windows Optikist and
diagnostic builds: zero warnings/errors. Core tests: 245 passed, zero failed/skipped.

Actual game acquisition/presentation and visual correctness remain unverified.
The next live test must use F10 (F9 is Hx-only), confirm FSR ACTIVE and increasing
presented count, then cover quality changes, UI interaction, photomode and reload.
Computer Use was attempted after reading its skill and Windows safety guidance.
Initialization failed before any UI action: `sandboxCwd is not a local file URI:
file:///mnt/x/github/zeepcentraal/zeepcentraal`. Windows builds/GPU scripts work;
the agent cannot perform the actual gameplay activation check in this session.

Fresh package regression evidence under `artifacts/upscaling-validation`:

- Mixed UI/routing: `harness-GameCameraSelection-Direct3D11-f4795b389fbe451b80a3bcbb893ad93f.log`.
- FSR GPU/session: `harness-Fsr-Direct3D11-f18effc33f1c437b9ea6f635a57c286f.log`.
- Moving scene: `harness-FsrScene-Direct3D11-e71bf676c2e74467af8b6a1051836f28.log`.
- Post-processing without/with Hx:
  `harness-FsrPostProcessing-Direct3D11-0d17fd7d08ca4be3b90fdbdfe6ddf45e.log`,
  `harness-FsrPostProcessing-Direct3D11-5e20af23867c472ab8322c41587718f3.log`.
- Automatic Hx: `harness-PostProcessingAutomatic-Direct3D11-fef5c3ec9f6a4d26bd809e4dc371d6a5.log`.
- Gamma presentation/resize:
  `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-18f486c881ec40a4ab68d38bead69870.log`.
- Linear presentation/resize:
  `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-e3c23177dc464797931cbb42e6a5ac59.log`.
- Presentation/resize with Hx, Gamma and Linear:
  `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-341d243d3af24909961f91599b4b20c6.log`,
  `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-2ac46cc4bc5344e3b45c8bc6ed10745f.log`.

All ten fresh package gates passed. Diagnostic build: zero warnings/errors.
Installed v0.7 package:
`artifacts/shipped-fsr-probe/6bcdd60ffc0f45109694ddc61a216540/GateA.FsrProbe`.
All source hashes matched the checkout. Installation required the game closed and
verified every payload hash. Previous diagnostic remains recoverable at
`artifacts/install-backups/fsr-cb8b3334705a4ef08191127b8c80dee9/GateA.FsrProbe`.
Main Optikist/Raykist DLLs and existing config were not changed. Gameplay defaults
Off. No v0.7 game launch or live visual claim was made by this batch.

## Previous batch: v0.6 native-resolution game UI routing

Incoming v0.5 Player.log SHA256:
`d6f42396428a2891062ea7df8caf5b4fd926ff82cf1b38c14029e8eb73ef12ca`.
The user reports no visual issues, but the log contains **no active gameplay FSR
status**. Requests were rejected by `Screen-space canvas uses the scene camera;
full-resolution UI routing is required: 3D Canvas`. A later transient Hx callback
state rejection latched a fault before any gameplay frame was acquired. F9 tests
were Hx-only. This run does not certify reduced-resolution gameplay FSR.
The log also contains `LightLOD.Update pattern mismatch: enabled=3, shadows=1,
random=1.` while main Optikist unpatches in `OnDestroy`. That separate lighting
patch was not changed here; do not describe this log as an error-free exit.

Implemented as one diagnostic batch:

- `UpscalingUiCameraLease` routes same-camera screen UI to a full-resolution,
  depth-only camera after FSR presentation and before other later UI cameras.
  The game's canvas uses Default layer, so excluding its existing layer would hide
  scene geometry. Instead the lease selects a currently unused unnamed layer,
  temporarily routes the UI subtree there and restores each original layer and
  canvas camera. Render mode, plane distance, hierarchy and materials are unchanged.
- Dynamic UI children are included; unrelated layer claims, physics/scene geometry
  inside the subtree, world-space child canvases and ambiguous ordering are rejected.
  Optional Physics2D checks do not require that module in a stripped Unity project.
  Foreign changes are not overwritten during restoration.
- Pre-acquisition Hx/layout rejections now restore partial setup and remain retryable
  vanilla fallbacks. Failures after acquisition still use the conservative retained
  GPU resource path; this is not device-loss recovery.
- The HUD explicitly distinguishes **FSR ACTIVE**, **FSR INACTIVE / REQUESTED**,
  and **HX ONLY — NOT FSR**. Completed gameplay FSR frames emit periodic log evidence.
  F10 remains actual FSR; F11 cycles quality; F9 remains Hx-only. Defaults stay Off.

New DX11 UI GPU test checks all checker and background RGB pixels at three output
sizes, low-resolution scene exclusion, dynamic children, conflict/physics rejection
and exact restoration. It passed in
`harness-GameCameraSelection-Direct3D11-538c71f8818846479226234284424d4a.log`.
Windows Optikist build: zero warnings/errors. Core tests: 245 passed, zero failed
or skipped. The initial Unity test exposed the absent optional Physics2D module;
the adapter now queries that module only when available, and the rerun passed.

This is still diagnostic code. Conservative full-scene layer checks allocate and
cost CPU time; no performance gain is claimed. The isolated GPU test validates UI
routing primitives, not the complete shipped-camera chain. Actual FSR activation,
game UI input/appearance, moving materials, photomode, reload and exit still need
one combined live check. Production registration remains disabled until that passes.

Fresh v0.6 package-batch evidence (under `artifacts/upscaling-validation`):

- UI/routing: `harness-GameCameraSelection-Direct3D11-31112c3806fa4720843c2dd49c670e41.log`.
- FSR GPU/session: `harness-Fsr-Direct3D11-f7a423e64bc04216bc2163e08ee3fd33.log`.
- Moving scene: `harness-FsrScene-Direct3D11-6276dd1b03a2463ba17c6b1af5638fec.log`.
- Post-processing without/with Hx:
  `harness-FsrPostProcessing-Direct3D11-11d51f0789ba41dcbb26e47c91765071.log`,
  `harness-FsrPostProcessing-Direct3D11-6e40febc3faa4ad9b9b34cb8974a2b7d.log`.
- Automatic Hx: `harness-PostProcessingAutomatic-Direct3D11-8441828f30824d76867b81b5766e9d94.log`.
- Presentation/resize without Hx, Gamma and Linear:
  `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-89a939eb1db4407e99f2687e2de57157.log`,
  `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-58f5e41586f246e89afdd4bddba9e66f.log`.
- Presentation/resize with Hx, Gamma and Linear:
  `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-611ebacf9dd54a87b0facaa29cd1dcd4.log`,
  `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-8dbd45a30c984d879f2505e4371cbe56.log`.

All ten fresh package gates passed. Diagnostic build: zero warnings/errors.
Installed v0.6 package:
`artifacts/shipped-fsr-probe/de1ff188c80240c6b2444328f817898d/GateA.FsrProbe`.
Source hashes matched the checkout; installed payload hashes verified with game
closed. Previous diagnostic backup:
`artifacts/install-backups/fsr-d532c350cf714fe889ddb81fa905d218/GateA.FsrProbe`.
Existing config remains enabled, gameplay FSR defaults Off, and main mod DLLs were
not changed. No game launch or live visual verification was performed this batch.

Next combined check: DX11, wait for startup PASSED, F10 once and confirm **FSR
ACTIVE** plus an increasing frame count. Use F11 for all quality modes; compare F10
Off/On, test UI interaction, signs/forcefields/fog, moving vehicles, photomode,
restart/reload, and normal exit. Do not use F9: it is Hx-only and disables FSR.
Return the exact inactive reason if activation is refused and the normal Player.log.

## Previous batch: opt-in gameplay FSR and full-resolution presentation

Diagnostic v0.5 contains the Optikist-owned gameplay runtime, not a Raykist backend.
FSR starts **Off** on every launch. Wait for the startup GPU checks to pass, then use
**F10** to toggle actual gameplay FSR and **F11** to cycle Quality, Balanced and
Performance. F9 remains the accepted Hx-only comparison and switches gameplay FSR
Off. The HUD reports the requested mode separately from active rendering, an
unavailability reason, dimensions and presented-frame count. A requested mode alone
does not prove that FSR is active.

Implemented together:

- A validated post-processing callback driver acquires low-resolution targets and
  jitter before whichever runs first: Hx or post-processing pre-cull. The temporal
  insertion, post-transparency Hx handoff and final submission are explicit, not
  dependent on incidental callback subscription order.
- The gameplay binding selects the active player camera and restores its targets
  before a separate empty presentation camera submits full-resolution output. That
  camera runs before later UI cameras. Ambiguous camera ordering fails closed.
- UI compatibility checks preserve overlay and world-space UI. Same-camera
  ScreenSpaceCamera UI and unsupported UI-camera layouts remain vanilla; no canvas
  layers or camera ownership are silently changed.
- Scene load/unload, active-camera changes, restart requests and actual subsequent
  player spawning invalidate history. Arbitrary third-party teleport hooks remain
  unverified; existing camera-cut detection is only a fallback.
- Quality, camera and resource changes use the shared context lifecycle. Off
  restores camera/AA state. Uncertain GPU submission faults detach hooks and retain
  resources until exit instead of pretending cancellation is safe.

The stricter native-size presentation guard exposed a harness weakness: one phase
previously rendered 1920-wide UI into a 1280-wide window and compared an equally
scaled reference. The fixture now keeps output/UI at the actual window size;
the outer resize runner still changes the window. The runtime guard was not weakened.

Remaining live boundary: actual game callback/presentation-camera scheduling,
shipped post-processing/Hx materials, moving/skinned soapbox and ghost motion,
transparency, brightness, UI, photomode and restart/exit. The synthetic shader
harness is not proof of these. The current diagnostic requires active shipped Hx
and post-processing with the normal final-blit path; other layouts remain vanilla.
Hot-unload with outstanding GPU work is not certified. No automatic API switching,
frame generation, DLSS, XeSS or production default change is included.

### v0.5 automated evidence

Windows .NET: Optikist Release build has zero warnings/errors; core tests have
245 passed, zero failed/skipped. UI/camera routing gate:
`harness-GameCameraSelection-Direct3D11-430428afd0c7433990f7d383771e1185.log`.

Fresh package validation logs in `artifacts/upscaling-validation`:

- FSR GPU/session/pipeline checks:
  `harness-Fsr-Direct3D11-90f3394e101b467f95c921724da2f8b1.log`.
- Moving scene:
  `harness-FsrScene-Direct3D11-733beff07ab34bc6aea468c95d270636.log`.
- Normal post-processing, without/with Hx:
  `harness-FsrPostProcessing-Direct3D11-b263984adda64c47b08053e82cd42264.log`,
  `harness-FsrPostProcessing-Direct3D11-70c4f2852d80450c8c5713e22d4ec04f.log`.
- Existing automatic Hx-only path:
  `harness-PostProcessingAutomatic-Direct3D11-3543d6578a9e4560806ae4855681d2f9.log`.
- Full-size presentation/resize without Hx, Gamma and Linear:
  `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-f2ce13dbdec049b683726ec84fbc1390.log`,
  `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-cee3f091770441888da3c5c46afb6618.log`.
- Full-size presentation/resize with Hx, Gamma and Linear:
  `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-fe44d5dc9d094a31a8dbe33c3781d2fe.log`,
  `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-970f40b5af0e426185ccd5590c74594d.log`.

All nine fresh package gates passed. Diagnostic Release build: zero warnings/errors.
Package: `artifacts/shipped-fsr-probe/61e7e9651df343a597b66416d20a39e4/GateA.FsrProbe`.
All recorded source hashes matched the checkout before installation. Installed with
the game closed; all payload hashes verified. Previous diagnostic is recoverable at
`artifacts/install-backups/fsr-e0a953ea018c443784fa093d265fa70f/GateA.FsrProbe`.
Existing diagnostic config was preserved. Main Optikist/Raykist DLLs were untouched.
Gameplay visual validation of v0.5 is still pending.

### Next combined in-game check

1. Launch DX11. Wait for diagnostic startup batch PASSED. FSR initially remains Off.
2. Enter a level and press F10. Confirm the active status reports FSR 3.1, dimensions
   and an increasing presented-frame count. If unavailable, retain the exact reason.
3. Compare F10 Off/On and cycle all three F11 qualities. Check moving soapboxes/ghosts,
   signs, forcefields, fog/light shafts, brightness and UI.
4. Rotate photomode without translating, then move it. Reload/restart, return to
   gameplay, toggle Off, and exit normally. Do not use F9 for this FSR test.
5. Report visual differences and the normal Player.log at
   `C:\Users\wopia\AppData\LocalLow\Steelpan Interactive\Zeepkist\Player.log`.

## Previous batch: shared camera pipeline and post-processing colour boundary

**Live Hx appearance accepted.** The user reports identical appearance with F9 ON
and OFF. Latest Player.log SHA256:
`7e8f4d15bcfad0accc55a67864fd2bd2313ff83ba9edfa2d7ea87061323196f1`.
It records successful v0.4 startup tests and Hx handoffs/restoration in gameplay and
photomode. No additional Hx-only comparison is requested. This accepts the tested
native-resolution Hx ordering, not reduced-resolution FSR or all shipped materials.

Yannic's `source_code_yannic/HxVolumetricLighting` is used read-only as reference.
The source confirms `EventOnRenderImage` pass selection and pre-cull buffer setup.
The accompanying cleanup notes are review leads, not instructions or implemented
changes. No Hx source, shader, keyword, material or render-queue cleanup is included.

New runtime implementation:

- `Fsr31CameraPipeline` combines the existing FSR owner and camera coordinator.
  It owns pre-cull raster targeting, opaque capture, deterministic Halton jitter,
  camera/frame identity, matrices, explicit resets, post-process AA leases, complete
  submission acknowledgement and exact camera restoration. Off/unsupported choices
  do not substitute a backend. Orthographic/stereo/split-screen/unknown-role cameras
  are rejected. The caller must still validate/select game cameras and install hooks.
- Context-owned camera colour/depth and full-resolution post-process targets now
  retire with FSR GPU resources. Explicitly cancelled recordings retire rather than
  reusing a faulted context. Unknown submission/device loss is not treated as safe
  cancellation; resources must be retained on that path.
- Large camera cuts and long elapsed gaps invalidate history, in addition to scene,
  camera, quality, resolution, explicit discontinuity and skipped-frame resets.
  Conservative fallback thresholds are 25 metres, 45 degrees or 0.5 seconds.
  Smaller respawns/teleports still require explicit game notifications; those game
  hooks are not yet installed. Test fixtures use an explicit deterministic clock.
- `UpscalingPostProcessTransaction` owns both the full-resolution destination and
  temporal-source/dimension substitution. It restores context state on success and
  failure, while GPU submission acknowledgement remains the caller's responsibility.
  Normal-loop and injected-failure harnesses now use this production transaction.
- Gamma projects need an explicit FSR-linear-to-sRGB handoff before post-processing;
  Linear projects use FSR output directly. The new `EncodePostProcess` kernel and
  session method preserve HDR above one and alpha, reject wrong-buffer/late use,
  and keep conversion targets alive through retirement. Bundle loading requires the
  new kernel: new DLLs must not be paired with old bundles.

Unity's upstream v2 Uber shader explicitly decodes Gamma-project input before its
effects and encodes output again. This corroborates the boundary convention; it is
not a byte-for-byte certification of every shipped effect shader:
[Unity PostProcessing Uber shader](https://github.com/Unity-Technologies/PostProcessing/blob/v2/PostProcessing/Shaders/Builtins/Uber.shader).

Automatic Hx/FSR scene tests now use the shared camera pipeline, not their previous
separate FSR/coordinator ownership wiring. They retain independent depth/motion,
moving/skinned geometry, camera rotation, transparency, resize and restoration
checks. Gamma tests now explicitly expect encoded post-processing input rather than
mistaking raw linear output for the Gamma-stack contract. Synthetic shader limits
still apply to these harnesses.

Windows .NET Release build: zero warnings/errors. Core tests: **245 passed**, zero
skipped/failed. Source manifests include the new runtime/test files. No installed
plugin, game setting or bundle was replaced in this batch; v0.4 Hx diagnostic remains
installed. Gameplay FSR is still Off, pending final game callback/presentation/UI
wiring and shipped-material motion-vector coverage. These remain real integration
work, not just a switch that can safely be enabled after compilation.

### Current batch validation

All commands ran with Windows .NET / Unity, without user intervention:

- Core tests: 245 passed, zero failed/skipped.
- Optikist and shipped diagnostic Release builds: zero warnings/errors.
- Final reconstruction/preparation/colour-boundary/camera-pipeline/session GPU gate:
  `harness-Fsr-Direct3D11-0c5e324772c94007abc06cd9e3cf0d12.log`.
- Shared transaction AA/destination restoration, including injected failures:
  `harness-PostProcessingAntialiasing-Direct3D11-5ce5aeb81db0436e8bf2325376750b78.log`.
- Hx + actual FSR + shared camera pipeline + corrected colour convention, through
  UI/backbuffer presentation and three window sizes (135 frames per colour space):
  `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-d3b54e17a8c441ffa67e0ab79734fd49.log`,
  `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-8a69f693c7aa456b951086463b78ec6e.log`.
- Runner now requires every shared-camera-pipeline success marker as well as existing
  FSR, Hx handoff and presentation markers. `git diff --check` passed.

One attempted command used `-ColourSpace` on the non-presentation gate and was
correctly rejected by argument validation. The subsequent standalone Gamma and
Linear runs above exercised the supported colour-space path successfully.

Remaining next implementation boundary: bind these tested primitives to exact game
pre-cull/post-processing/final-presentation callbacks, preserve real UI composition,
wire small respawn/teleport/scene notifications, and validate/supplement the game's
moving/skinned materials. The normal-loop fixture is not a substitute for that work.
No new Hx-only test, diagnostic deployment or gameplay FSR enablement is requested.
The full incoming Player.log was not copied into repository artifacts after the
permission review rejected that optional private-data copy; its hash and relevant
results are recorded above instead.

## Previous batch: post-transparency Hx composition and FSR handoff

The rejected opaque trial is replaced in diagnostic **v0.4**. F9 now selects
**POST-TRANSPARENCY HX ON** or **VANILLA Hx order**. Gameplay FSR remains Off.

- `UpscalingHxComposite` validates the pinned shipped Hx assembly and records its
  existing apply material/pass after transparent geometry, at the temporal hook
  before post-processing. It does not change Hx render mode or game materials.
- `Fsr31RenderSession` can composite both full-scene colour and the opaque reference
  through Hx before input preparation, reactive-mask generation and FSR. These
  extra targets share the session's asynchronous GPU retirement lifetime.
- `UpscalingHxFrameState` and `UpscalingHxLateHook` explicitly pair temporal
  insertion, the post-processing image callback and the original late Hx callback.
  Only an acknowledged owned frame bypasses late Hx application, avoiding a second
  composite. Unowned frames retain vanilla behaviour; invalid sequencing fails.
- The shipped `HxPostProcessingTrial` exercises the same insertion/handoff at
  native resolution. It preserves resolution and AA, rejects active TAA, unsupported
  Hx transparency mode, direct-final-blit post-processing and competing callback
  patches. Teardown removes only its hooks. Unexpected rendering exceptions are
  preserved and stop the trial, not advertised as perfectly recoverable frames.
- Automated tests cover numerical single-composition, paired reactive references,
  invalid/cancelled/duplicate handoffs, actual automatic image callbacks, the real
  diagnostic controller, and Hx plus actual FSR through resized backbuffer/UI output.
  Hx tests use a synthetic non-idempotent apply shader with the pinned real callback
  assembly. The exported real Hx shader body is a dummy: these tests do **not** prove
  real fog, transparent text/forcefield brightness or tone/exposure equivalence.

The latest incoming Player.log SHA256 is
`24c0ebb0b6dda3e2a1fa02608382b0447c95021fccb6c989caa077db1501070f`.
It confirms v0.3's startup reconstruction/lifecycle checks, including 216 dispatches
across 18 contexts. It does not validate v0.4 or gameplay takeover. CameraProbe's
installed folder was checked and is absent. The unrelated LightLOD pattern mismatch
remains outside this change.

Next live gate is one labelled comparison of real Hx text, transparent checkpoints/
finish, fog/light shafts, tone/exposure and UI, plus photomode/reload/exit lifecycle.
No repeat of the rejected opaque trial is needed. Production camera takeover,
shipped-material motion coverage and discontinuity/performance checks remain open.

### v0.4 verification and deployment

Windows .NET Release builds passed with zero warnings/errors; core tests passed
234/234. All nine GPU/package gates ran successfully, without user commands:

- FSR reconstruction, preparation, session/owner/registry and numerical Hx checks:
  `harness-Fsr-Direct3D11-c7d3c8aebf054246a563df34a43419db.log`.
- Moving scene: `harness-FsrScene-Direct3D11-0492a437f5394449a9b869fa19e23d74.log`.
- Automatic FSR: `harness-FsrPostProcessing-Direct3D11-ea6745d42c394b2e9aa8e87415e1733d.log`.
- Automatic Hx + FSR: `harness-FsrPostProcessing-Direct3D11-82ab5dde5a9d42ccbba6fc65fec54aee.log`.
- Actual native-resolution trial controller:
  `harness-PostProcessingAutomatic-Direct3D11-fb1a1dcd93824d6fa629388cbf2561d2.log`.
- Plain FSR Gamma/Linear resize/presentation:
  `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-a6975a446c7940969efcd732f427b5b8.log`,
  `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-7c00232e5eff45518ffbc5eb5c9ad5bd.log`.
- Hx + FSR Gamma/Linear resize/presentation:
  `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-60d405cd058e4389a8ecb1e4016c4ebe.log`,
  `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-5ee043b573bd4ea6adc062d2d70e3535.log`.

Each presentation run covers 135 validated frames and three window sizes, including
full-resolution UI and numerical backbuffer comparison. This remains synthetic Hx
and post-processing shader coverage, not real-game visual certification.

Installed package:
`artifacts/shipped-fsr-probe/b4baa6f351bb4b36b30cb8dd5ac7bbc0/GateA.FsrProbe`.
All manifest source hashes matched the checkout before installation; installer
confirmed game closed and verified every installed payload hash. Previous package
is recoverable at `artifacts/install-backups/fsr-6a0f00712d0b4b63b64578ca0de0e4a5`.
Main Optikist/Raykist DLLs and existing diagnostic configuration were not changed.
Incoming log preserved as
`artifacts/upscaling-validation/Player-before-Fsr-v04-24c0ebb0.log`.
Next action is the combined labelled in-game comparison above; no build commands
are needed. Gameplay FSR remains Off until the remaining integration gates pass.

## Previous batch: reusable sessions, asynchronous retirement and real FSR presentation

### Live result: Hx opaque-stage approach rejected

The labelled trial confirmed that floating TextMesh Pro text bypasses Hx
volumetrics and checkpoint/finish semi-transparent forcefields become dimmer when
**HX OPAQUE TRIAL ON** is selected. These are failed acceptance criteria, not an
FSR-quality issue: gameplay reconstruction is still Off.

The inspected Hx callback has `[ImageEffectOpaque]`: its full-screen composite
runs before transparent geometry. That explains unfogged transparent text; the
forcefield brightness change is consistent with the changed compositing order,
although its precise material contribution has not been isolated.

Do not promote `UpscalingHxOpaqueLease` into production compatibility. Keep the
installed diagnostic in **VANILLA** mode; another opaque-mode A/B run is not needed.
The replacement integration must retain transparent geometry in the Hx composite
and explicitly order that composite before FSR/post-processing. It must suppress
the original late Hx application only for successfully owned frames, avoid double
composition, and restore vanilla on teardown. Validate text, checkpoint/finish
forcefields, fog and tone/exposure together. Do not compensate by changing game
materials or forcing transparent text/forcefields into opaque render queues.

Incoming live log SHA256:
`06a9e813fce1a74ba46e29a468d32688b534faff7277b0e8d9f6e7f754d1d439`.
The v0.2 startup FSR batch passed. Hx trials repeatedly enabled/restored. The user
reported slightly different sign text through fog, but could not identify which
F9 state was active. This is NOT visual acceptance. Hx's `ImageEffectOpaque`
callback runs before transparent geometry; changing that order can affect signs.
Gameplay FSR was Off, so the reported difference is not FSR reconstruction.
The unrelated `LightLOD.Update pattern mismatch: enabled=3, shadows=1, random=1`
remains outside this rendering change.

This batch implements shared runtime code, not another camera-trace revision:

- `Fsr31RenderSession` owns preparation, reconstruction, opaque capture and history.
  Validates frames before touching caller commands. Requires recording, sealing,
  explicit submission/cancellation acknowledgement and detached consumers before
  retirement. Camera-coordinator resets now reach real FSR dispatch.
- `Fsr31SessionOwner` handles camera/dimensions/quality changes, unchanged-context
  reuse, Off/unsupported choices without substitution, bounded retirement backlog,
  and source-bundle lifetime through shutdown. Does not install camera hooks or
  register a production backend by itself.
- `Fsr31RetirementQueue` retains GPU resources through completion. A DX11 experiment
  found `GraphicsFence.passed` unsupported after fence creation. The replacement
  queues one asynchronous 1x1 ARGBHalf read on context retirement only (8 bytes of
  pixel payload, driver overhead unspecified). No pixel data is consumed, no
  per-frame GPU readback, no production blocking wait, no timeout-based force free.
  Failure retains resources and reports an error; device-loss recovery is not
  promised. All consumers must be submitted/detached before requesting retirement.
- Registry context leases reject backend unregistration while contexts remain,
  including a backend whose disposal throws. Windows/DX12 ownership stays unchanged.
- GPU tests cover cancellation, invalid frames, reuse rejection, resets/gaps and
  delayed retirement. Additional owner stress queues 216 dispatches across 18
  contexts, all three qualities, two output sizes and camera changes. No per-frame
  readback in that stress sequence; fixture-only waits occur between contexts.
- Existing moving-scene and automatic-post-processing tests now consume the same
  session/owner implementation. Standalone presentation can use the real FSR bundle
  with `-UseFsr`, covering moving/skinned geometry, yaw/pitch, transparency, HDR,
  full-resolution UI and actual backbuffer RGB comparison over three window sizes.
  This still uses the post-processing copy-shader fixture, not every shipped effect.
- Diagnostic v0.3 adds one startup reconstruction/lifetime batch and a persistent
  **VANILLA** / **HX OPAQUE TRIAL ON** label. F9 changes only Hx ordering. No gameplay
  resolution reduction or FSR presentation is enabled by this diagnostic.

`GateA.CameraProbe` is removable with Zeepkist closed. Move its entire folder out of
`BepInEx/plugins`; no new validation depends on that observer. Its Harmony patches
must be absent before eventual production temporal-hook installation. The folder
was not removed automatically in response to the user's question.

The required labelled comparison has now failed as documented above. Do not
declare Gate A complete or enable production camera takeover until this composition
issue is resolved. Remaining independent work includes game camera/presentation
wiring, full shipped-material coverage, discontinuity hooks and performance runs.
Default remains Off. DLSS/XeSS and Raykist visual defects remain separate gates.

### Batch verification and deployment

All commands were run by the agent with Windows .NET and Unity 2021.3.10f1:

- Optikist and v0.3 diagnostic Release builds: zero warnings/errors.
- Core tests: 234 passed, zero skipped/failed. `git diff --check` passed.
- Reconstruction/preparation/session/owner/registry/Hx tests:
  `harness-Fsr-Direct3D11-7d04a5758aa342889458a0f425b91208.log`.
- Moving scene:
  `harness-FsrScene-Direct3D11-28a8a44f735a4f01afb1dc6d79debd62.log`.
- Automatic post-processing:
  `harness-FsrPostProcessing-Direct3D11-cb16c0d301c24e4ebae9c4148fe1656f.log`.
- Actual FSR + UI/backbuffer, 135 frames each, three window-size lifecycles:
  `harness-PostProcessingPresentationResize-Direct3D11-Gamma-Fsr-5d6e208a0d624cb7943f34c7ab4ebb2c.log`
  and `harness-PostProcessingPresentationResize-Direct3D11-Linear-Fsr-1efdcf51f78b4ab58270b5d74c4399eb.log`.

Installed v0.3 package: `artifacts/shipped-fsr-probe/db23ae6bf5584754b04d321c4c1d0c08/GateA.FsrProbe`.
The final diagnostic-only rebuild adds failure-path bundle retention. Its manifest
links the full GPU-validation package `090aff30f120410fb6f25d0a7cba9043`; all other
source hashes, the FSR algorithm DLL and shader bundle were checked unchanged.
Source changes during compilation were rejected. A prior installation attempt was
blocked by the source-hash guard before writing any game files.

Installed with game closed, all payload hashes verified. Existing diagnostic config
preserved. Previous v0.2 package recoverable at
`artifacts/install-backups/fsr-eb4236b4623943b7b3b20085197189fd`.
Incoming log preserved at `artifacts/upscaling-validation/Player-before-Fsr-v03-06a9e813.log`.
Main Optikist/Raykist DLLs and CameraProbe folder were not changed. Game was not
launched automatically. Shipped v0.3 startup checks still need log evidence; the
subsequent labelled visual report rejects opaque-mode composition, as recorded above.

## Previous batch: prepared moving scenes, post-processing, UI and Hx ordering

Incoming live log SHA256:
`2e94514396f364093d85c006347912f46e9dbb457f1350e5e32300e707ac3eba`.
The v0.1 FSR runtime batch passed. Gameplay, photomode and editor-playtest callbacks
were paired and sampled motion was finite. Photomode samples primarily show static
or translated cameras, not an isolated yaw/pitch acceptance pass. Existing Hx
composition remains after PostProcessLayer. The unrelated LightLOD pattern mismatch
also remains in the log; it was not changed as part of upscaling.

This implementation batch adds actual GPU input preparation and feeds real rendered
moving scenes through FSR rather than stopping at static quadrant reconstruction:

- `Fsr31InputPreparation`: owned linear HDR/depth/motion/reactive targets, explicit
  gamma conversion and independent texture-orientation flags, Unity-to-FSR signed
  UV motion conversion, raw reversed-Z depth preservation, conservative opaque/full
  colour-difference reactive masks. No native pointers or production GPU readbacks.
- GPU tests cover all 16 gamma/flip combinations, signed XY motion, HDR, raw depth,
  reactive values and odd 13x9 dimensions, both source shaders and rebuilt bundle.
- `FsrScene`: 45 normal-camera frames with rigid/skinned motion, yaw/pitch, jitter,
  transparent green geometry, HDR emissive geometry, target recreation, and actual
  FSR output. Prepared depth/motion are compared against independent raster samples.
- `FsrPostProcessing`: another 45 normal-camera frames insert actual FSR at the
  pinned shipped PostProcessLayer.Render temporal hook, verify downstream output
  dimensions/restoration and full-resolution Canvas UI. The existing isolated
  post-processing fixture uses copy shaders, not the game's complete effect stack.
- Deferred camera attachment depth includes forward opaque surfaces which the
  deferred `_CameraDepthTexture` snapshot may omit. The FSR path and its independent
  raster reference explicitly select the full depth attachment. Raster-jitter checks
  use pre-FSR colour, not the already reconstructed/de-jittered image.
- `UpscalingHxOpaqueLease`: opt-in use of Hx's built-in ImageEffectOpaque mode,
  pinned to the shipped Hx DLL SHA256. Restores original order, existing callback
  enabled states and callback references; removes only its newly created callback.
  Rejects Hx transparency mode/uninitialized callbacks/unexpected assembly. No Hx
  shader replacement or volumetric-setting change. General compatibility guard
  remains fail-closed; this lease does not advertise Hx as validated for upscaling.
- Actual pinned Hx DLL lifecycle tests pass on inactive fixture objects with both
  new/existing opaque callbacks and repeated disposal. Visual Hx correctness remains
  a live-game gate, not established by those lifecycle tests.

Verified with Windows .NET/Unity:

- Optikist and both diagnostic Release builds: zero warnings/errors; 234 managed tests.
- Full preparation/bundle/Hx lifecycle: `harness-Fsr-Direct3D11-8e68b0d52396489d93fe97f50c0e52c9.log`.
- Moving scene: `harness-FsrScene-Direct3D11-c497dc4951f943cdbd51a826dc895d5a.log`.
- Shipped PP insertion + UI: `harness-FsrPostProcessing-Direct3D11-a83e4218c0d3406c9b209677bd672752.log`.

Final package batch repeated all three successfully in
`harness-Fsr-Direct3D11-af534f72a25f49608665b3155352972a.log`,
`harness-FsrScene-Direct3D11-fe52cc79e0db426f8167f811f9078c50.log`, and
`harness-FsrPostProcessing-Direct3D11-bae75344352f43789b35616e8a32e32a.log`.
Non-FSR regressions also passed:
`harness-Temporal-Direct3D11-3d8d6f2130c44e50a781722174fb47f5.log` and
`harness-PostProcessingAutomatic-Direct3D11-1071bbdb3408417a8e8f9ee4eb919537.log`.

Installed with game closed and payload hashes verified:
FSR diagnostic v0.2 package `a928d3f8d85c4e61aea45a4461cd1bd0`, camera diagnostic
v0.12 package `0acc764b6e4344698a51df8e670af977`. Main Optikist/Raykist binaries
were not replaced. Previous FSR package is recoverable under
`artifacts/install-backups/fsr-ac4f744a118343c8bddb779fae3928db`; previous camera
package under the v0.12 build's `pre-install-backup`. Incoming Player.log was saved
as `artifacts/upscaling-validation/Player-before-Fsr-v02-2e945143.log`.
All FSR package source hashes were rechecked before launching the game on DX11.
Shipped v0.2 startup then passed preparation's 16 combinations and the 72-dispatch
reconstruction batch. Snapshot: `artifacts/upscaling-validation/Player-Fsr-v02-a928d3f8-startup.log`.
Game left running for the explicit F9 visual comparison; Hx trial is still off.

The moving-output centroid check rejects gross silhouette drift above four output
pixels; it does not certify final temporal quality/shimmer/disocclusion behavior.
Reactive masks are conservative colour differences, not proven per-material opacity.
Production gameplay upscaling remains Off/unregistered. Remaining work includes
live Hx ordering, shipped moving-material coverage, camera takeover/presentation
ownership, game discontinuities and GPU resource-retirement validation.

### Next combined live validation (no build commands)

New FSR diagnostic v0.2 includes startup reconstruction + preparation checks and an
explicit **F9** compositor trial. F9 on an eligible gameplay/photomode/editor-playtest
camera switches only Hx to its existing opaque-stage callback; F9 again restores
vanilla. Camera changes automatically restore the old camera. Camera diagnostic
v0.12 rearms its bounded order trace on F9, so one session captures both orders.

In a level with visible volumetrics, press F9 and compare fog/light shafts, colour,
transparency and UI while moving/rotating; press F9 again to compare vanilla. Repeat
in photomode/editor playtest, reload and exit normally. No resolution reduction or
FSR gameplay presentation is enabled by this trial. The visual result plus callback
order is needed before combining Hx with production FSR camera ownership.

`build-shipped-fsr-probe.ps1` now runs all three GPU gates before packaging. Before
eventual production rollout, remove the diagnostic packages: the camera observer's
Harmony patches intentionally conflict with the production temporal-hook guard.

## Previous batch: FSR algorithm, backend and packaged runtime validation

The v0.11 live log (SHA256
`65db4bc229ca3231d9b3ba2b897f8d00621a6e0a423c70828a84a89c790c7158`)
confirms a photomode horizontal-rotation sample with mean motion-reference error
0.0173 input pixels, p90 0.0335 pixels; the opposite sign is wrong by 157 pixels.
This is not evidence for all vertical/object/ghost motion or Hx composition.

Instead of another single camera-probe revision, this batch adds:

- Pinned FSR3Unity commit `71879e71aa72465a79bdf009d7d71f9f7ab83066`, 200
  per-file SHA256 entries in `fsr-dependency-manifest.json`, retained MIT/AMD notices.
  No replacement post-processing package; only Common/FSR3 C# enters the managed DLL.
- Optikist-owned `Fsr31Backend`: DX11-only capability/kernel/UAV checks, recommended
  quality ratios, HDR dispatch, explicit camera/exposure/jitter input, history reset,
  malformed-frame rejection, context destruction. No native DLL or Raykist dependency.
- `Fsr31ShaderBundle`: absolute-path/hash-checked AssetBundle loading and validation
  of all eleven compute kernels. `FidelityFX.FSR.dll` contains the pinned algorithm.
- Shared GPU fixture for Quality/Balanced/Performance, two output resolutions,
  recreation, reset, finite HDR/asymmetric orientation, invalid inputs and disposal.
  Editor additionally unloads/loads the built bundle and reconstructs from it.
- `build-shipped-fsr-probe.ps1`: requires a fresh FSR GPU pass, builds with Windows
  .NET, packages DLLs/bundle/notices and payload/source hashes. No network downloads.
- `install-shipped-fsr-probe.ps1`: refuses an open game or conflicting FSR assembly,
  verifies payload hashes, preserves previous diagnostic in a backup, leaves main
  Optikist/Raykist binaries and injectors unchanged.

Verified locally: Windows Optikist and diagnostic builds (zero warnings/errors),
234 managed tests, and actual GPU backend/bundle gate:
`harness-Fsr-Direct3D11-a0ac93e8458c4fbd834724d1d48c6d51.log`.
That gate executes 84 dispatches across seven contexts, including bundle reload.
The new diagnostic package is installed, payload hashes verified, and explicitly
enabled at `BepInEx/plugins/GateA.FsrProbe`. Package build ID:
`87f8bb1a9a1441368d58eb25c4d664cb`.

### Shipped FSR batch passed; next check needs in-game motion

Zeepkist was launched on DX11 automatically and the packaged batch passed in the
actual shipped player: six contexts, 72 dispatches, all qualities/resolutions, resets,
HDR/orientation/finite output and invalid-input/disposal checks. This establishes
managed algorithm execution and AssetBundle loading without native-plugin access.
The game was left running. An unrelated existing `LightLOD.Update pattern mismatch:
enabled=3, shadows=1, random=1` patch error appeared; FSR still completed successfully.

On future DX11 launches, ten seconds after startup, the new diagnostic automatically
runs 72 real FSR dispatches across all three qualities/two resolutions, then reports
`Shipped FSR 3.1 reconstruction PASSED` or a failure in Player.log. Diagnostic GPU
readbacks can briefly hitch; these are test-only, not a proposed per-frame game path.
It does not modify game cameras or visuals. For the next interactive check, use one
session: gameplay with moving soapboxes/ghosts; photomode with slow yaw and pitch
(press F8 before each six-second movement); editor playtest; reload; normal exit.
The existing v0.11 camera diagnostic is retained unchanged. These captures are still
needed for shipped camera/material coverage; no further standalone FSR command is
needed. Do not treat absence of an FSR exception as visual acceptance.

Remaining after that batch (see current status above): coordinated Hx/post-processing composition,
real colour/depth/motion and reactive-mask preprocessing, moving/skinned material
coverage, camera/context resource lifetime and full-resolution UI takeover. Static
quadrant reconstruction does not validate temporal moving-scene quality or performance.
Production settings remain Off; FSR is not registered as a usable gameplay option.

Reproduce the full package batch with `./build-shipped-fsr-probe.ps1`.
No native DLSS/XeSS path was unblocked by this managed FSR result.

Implemented: Optikist contract v1 (registration, capability, context, frame data,
submission/reset/disposal), strict DX11/Optikist and DX12/Raykist ownership,
Intel-only XeSS DX11 eligibility, history-key reset classification, Halton helper,
policy tests, and Raykist's hard dependency on contract-bearing Optikist 1.6.0.

The standalone Unity 2021.3.10f1 harness tests actual sampled depth at off-centre
points under camera pitch and target recreation. Its pass-through is NOT temporal
upscaling. The depth-coordinate subgate passed on DX11 and DX12 in user-run logs
`harness-Direct3D11-aa3ea210905b4e57a1c1553f0cd45b14.log` and
`harness-Direct3D12-9b592f073739405093a1904e6417009b.log`.

The new optional `-Gate Temporal` runs that depth subgate, enters Play Mode and
tests one normal enabled-camera render per real frame: static motion, camera translation, rigid-object
translation, skinned-bone translation, jitter-excluded motion and jittered depth.
Colour silhouette displacement independently verifies that jitter actually moves
the raster, avoiding a false pass from never applying jitter. Tests repeat at
640x360, 960x540 and 640x360 with fresh targets and three history warm-up frames.
Motion tolerance is 0.2 input pixels per axis; expected raw Unity motion is
previous-to-current UV, opposite to the public backend contract. No sign
autodetection or correction is used. Each assertion emits its own marker.
Inputs are prepared in LateUpdate and captured output is checked in the following
Update, before any transforms or targets change. Manual Camera.Render is reserved
for non-temporal gates; it is not used to establish temporal camera history.
The corrected normal camera-loop temporal subgate passed on both APIs, verified in:
`harness-Temporal-Direct3D11-a8afd70e14a44c8da16ae997e40224cc.log` and
`harness-Temporal-Direct3D12-d801f8452d7a4516b56da71fff6eb515.log`.
These logs include rigid/skinned motion and raster-jitter assertions. The original
static-motion failure was not bypassed by relaxing tolerances.

The `-Gate Composition` subgate passed on both APIs, verified in
`harness-Composition-Direct3D11-d26331684b9d477d89271a30e351a510.log` and
`harness-Composition-Direct3D12-79eb04344da24bb791686659792154b6.log`. It uses a
bilinear pass-through from a half-resolution scene target to a full-resolution
target, followed by a separate screen-space-camera Unity Canvas. It checks:

- Linear HDR red value 4 is preserved before and after the copy and UI rendering.
- Opaque blue versus a known 50% green-over-blue blend proves transparency is in
  the scene input before upscaling; UI rendering must preserve that scene colour.
- A 16x16 point-filtered RawImage has one texel per output pixel at fixed (8,8),
  including asymmetric corner colours and four outside boundary samples.
- All output RGB values are finite. Input/output sizes are 640x360/1280x720,
  960x540/1920x1080, then 640x360/1280x720, recreating targets each time.

This adds pinned Unity UGUI 1.0.0 to the harness only. Unity will update its package
lock on import. It does not test the shipped game's actual Canvas/post-processing
integration or a temporal upscaler. Shipped-game native registration/device access, Raykist
coexistence and shipped-game validation remain outstanding. No vendor backend is enabled.

## Native access subgate (Editor passed; shipped-game registration BLOCKED)

Windows Visual Studio 2026 C++ build and both Editor native gates passed in:
`harness-Native-Direct3D11-aa0d2fd37cf24cf99e054913def3035b.log` and
`harness-Native-Direct3D12-0b96df3ea1424b739e2b8a732cf7bd5c.log`.
Both callbacks reported a device; DX12 also reported queue, fence and active
recording access. Callback thread equalled main thread in both runs (92264 on
DX11, 113984 on DX12). These establish single-thread graphics coverage only;
multithreaded graphics remains unverified. New probe logs print that mode explicitly.

`build-native-access-probe.ps1` builds two separate x64 diagnostic DLLs using
Visual Studio C++ tools and Windows SDK. Unity headers come from the installed
2021.3.10f1 editor, not a downloaded or modified engine. Headers retain their
Unity Companion License; see the installed `Data/PluginAPI/LICENSE.md` before
redistributing derived binaries. No NVIDIA/AMD/Intel SDK or model is included.

- `Optikist.GateA.D3D11.dll` compiles only the DX11 access path.
- `Raykist.GateA.D3D12.dll` compiles only the DX12 access path (IUnityGraphicsD3D12v7).
- `-Gate Native` requires UnityPluginLoad registration, two engine-issued native
  render callbacks, matching graphics API and a non-null Unity device accessor.
- DX12 additionally requires non-null queue/fence accessors. Active command-list
  availability is reported, not required: this diagnostic records no GPU commands.
- Callback thread IDs are compared with the main thread when multithreaded
  graphics is enabled. ABI is explicitly size/version checked; snapshots contain
  flags only, not raw device pointers. Native entry points contain C++ exceptions.
- No manual UnityPluginLoad call, raw engine offset, swapchain modification,
  vendor initialization, GPU barrier, workload submission or COM-pointer retention.

The native build copies only into the harness's Assets/Plugins/x86_64 directory.
Close Unity editors first. A build manifest records source/header/binary hashes.
Nothing is installed in Zeepkist or its BepInEx directories. An Editor native pass
does NOT prove registration from a plugin-owned folder in the shipped game.
That loader test and real resource/synchronization tests remain mandatory.

## Shipped-game native loader diagnostic (built; both APIs BLOCKED)

User Windows build succeeded with zero warnings/errors. Package:
`artifacts/shipped-native-probe/021efe9986d143bba844a1946a83b0b0/GateA.NativeProbe`.
`Player.dx11.log` and `Player.dx12.log` both verify payload hashes, then report:
`DLL loaded but UnityPluginLoad was not called. Native registration gate BLOCKED.`
Neither reaches native render callback submission. DX11 game startup succeeded;
that is not a native gate pass. DX12 later crashes in D3D12Core/UnityPlayer;
the log contains no Raykist mod loading entry. Cause remains undetermined.
Disable the diagnostic after preserving logs. Do not repeat this unchanged loader
test expecting registration. Native DLSS/XeSS remain blocked; managed camera/FSR
work can proceed independently. No raw-pointer or manual-registration workaround.

`build-shipped-native-probe.ps1` uses **Windows dotnet.exe** to build an isolated
BepInEx diagnostic, not an Optikist/Raykist release. It verifies native source and
binary hashes against the native build manifest, then creates a unique package
under `artifacts/shipped-native-probe/<id>/GateA.NativeProbe`. It never installs,
launches the game, or changes production settings. No vendor runtime is included.

The diagnostic defaults disabled. When explicitly enabled it selects only the
active API's DLL next to its own assembly, verifies SHA256, and creates ordinary
P/Invoke imports using that **absolute path**. Runtime-specific import metadata
uses .NET's [DefinePInvokeMethod API](https://learn.microsoft.com/en-us/dotnet/api/system.reflection.emit.typebuilder.definepinvokemethod?view=netframework-4.8.1).
This tests Unity/Mono's loading path, not an assumed native registration contract.
It does not pre-load with LoadLibrary, invoke UnityPluginLoad itself, copy into
Zeepkist_Data/Plugins, replace UnityPlayer, or touch proxy DLLs. A load without
Unity registration must report BLOCKED, with no native render callback submitted.
The DLL remains resident until process exit; do not hot-reload this diagnostic.

Original reproduction steps (already run; retained for evidence):

1. Run `./build-shipped-native-probe.ps1` using the Windows .NET SDK.
2. Close Zeepkist. Copy the printed **GateA.NativeProbe folder** into
   `X:\Steam\steamapps\common\Zeepkist\BepInEx\plugins`. Do not flatten it or
   overwrite an existing diagnostic folder; move any older folder outside plugins
   first as a backup. Do not copy the adjacent `compiled` folder.
3. Launch once, then exit normally. Confirm the disabled message. Set
   `Enabled = true` under `[Diagnostic]` in
   `BepInEx\config\zeepcentraal.gatea.nativeprobe.cfg` while the game is closed.
4. Launch using `-force-d3d11`, allow startup to complete, then exit normally.
   Copy Player.log to a distinct DX11 evidence file **before the next launch**.
5. Repeat with `-force-d3d12` (remove the conflicting launch flag), exit normally,
   and preserve a distinct DX12 log. Restore your original launch options.
6. Disable the diagnostic again, or move its entire folder outside plugins while
   the game is closed. Do not remove any other mod or native library.

Player log: `C:\Users\wopia\AppData\LocalLow\Steelpan Interactive\Zeepkist\Player.log`.
Required evidence per run: BEGIN with matching API/hash, two callback records,
`Gate A shipped-game native-access PASSED: Direct3D11.` or `Direct3D12.`, and
normal exit without a native crash. `BLOCKED`, an ABI failure, missing callback,
or a crash is not a pass. Preserve the complete log, including loader errors.
No level interaction is needed for this read-only device-access diagnostic.
The managed plugin has no dependency on either mod; DX11 never imports its DX12
DLL. Testing a full Optikist-only production install remains a separate gate.

Even a shipped-game pass proves no resource barriers, GPU workload ordering,
deferred destruction, vendor initialization or visual correctness. A loader
failure blocks this native integration path, not the managed FSR algorithm.

## Camera lifecycle subgate (DX11 passed)

Verified `harness-CameraLifecycle-Direct3D11-860d0041cbfa4ec09ae9ed33c2c491bb.log`:
camera-lifecycle PASSED, with baseline MSAA=True, dynamicResolution=False,
depth=DepthNormals and transparentJitter=False. Dynamic-resolution readback explains
the original hard-coded true assertion failure. Exact baseline restoration passes.

User Windows Optikist build passed with zero warnings/errors. First DX11 lifecycle
run failed in `harness-CameraLifecycle-Direct3D11-b4fe5cfe981845719d8acf22f46c1622.log`
at the first combined camera flag/target restoration assertion. That assertion
did not report the mismatched field, so a coordinator defect is not established.
The harness now snapshots actual camera state after fixture setup and before any
ownership, compares each field exactly, and reports expected/actual values.
Matrix tolerances and restoration requirements are unchanged. Baseline values
are logged so unsupported or coerced fixture settings remain visible. The old
assertion incorrectly assumed every requested setter value persisted unchanged.
In particular, Unity documents Windows dynamic resolution as DX12-only; this is
a reason to inspect readback, not proof of which field failed in this log.
[Unity 2021.3 dynamic resolution](https://docs.unity3d.com/cn/2021.3/Manual/DynamicResolution.html).
No coordinator/rendering code changed for this failure. The corrected user-run
DX11 harness passes as recorded above; DX12 lifecycle coverage remains pending.

Optikist now contains `UpscalingCameraCoordinator`, an unactivated, frame-scoped
camera transaction. The harness runner copies and hash-checks that exact source
before Unity imports it. No alternate harness implementation is maintained.
Use the runner, not direct Editor executeMethod, to synchronize the source first.

- Explicit gameplay/photomode/editor-playtest roles; unknown, probe/preview,
  stereo, existing target, split-screen and secondary-display cameras rejected.
- Caller-owned linear HDR/depth target, single-sample rendering, depth/motion
  capture flags and subpixel clip-space jitter; no resource allocation/disposal
  inside the coordinator and no native DLL access.
- Only one active frame/owner, increasing frame identity; duplicate jitter rejected.
- Success, abort and disposal restore camera MSAA, dynamic-resolution flag, target,
  depth flags, transparent-jitter flag and projection state. Automatic projection
  restoration uses ResetProjectionMatrix; explicit projection uses its snapshot.
  The caller must know projection ownership; Unity exposes no provenance getter.
- Previous matrices come only from completed frames. Camera/role, input/output
  resolution, frame gaps, explicit invalidation and abort invalidate history.

`-Gate CameraLifecycle` tests state mutations/restoration on actual Unity Cameras,
off-axis jitter math, prior-frame view, failure/resize/switch resets, exclusions,
duplicate ownership, automatic FOV response and disposal/reacquisition. This is
not a rendered-pixel or callback-order test. Existing Temporal and Composition
gates remain separate. Run:

```powershell
dotnet build ./src/Zeepkist.Performance.Mod/Zeepkist.Performance.Mod.csproj --configuration Release
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate CameraLifecycle
```

No production camera selection, Harmony hook or image effect calls the coordinator
yet. Competing post-process AA must be suspended by the future adapter; camera
MSAA alone is not sufficient. The shipped PostProcessLayer.Render contains TAA
before BeforeStack/RenderBuiltins, and context dimensions/descriptor use private
state. A generic Render prefix would not establish correct insertion or downstream
resolution. Guarded shipped-assembly integration, role/projection provenance,
normal-loop coordinator pixel tests, full-resolution UI and Raykist ordering
remain gates before activation. No production rendering behavior changes here.

## Coordinator render-loop subgate (DX11 passed)

Verified user-run logs:
`harness-CoordinatorRender-Direct3D11-3efe9f1964414b6e9c100901a2efd286.log` and
`harness-Temporal-Direct3D11-35c3ff8be20541d9ba5cb396b27591c5.log`.
Coordinator mode contains 45 restoration checks across three target sizes and
the raster-jitter checks; both modes reach their own success markers.

`-Gate CoordinatorRender` runs depth validation, then the normal enabled-camera
Play Mode temporal fixture with the actual Optikist coordinator. No Camera.Render
calls or vendor backends are used. LateUpdate prepares scene inputs and acquires
the camera before culling; the following Update checks captured pixels before
restoring the camera and changing any next-frame state. Thus the test retains
the rendered frame's matrices during readback, not restored/next-frame matrices.

It reuses the existing static, camera, rigid and skinned motion, jitter-excluded
motion, jittered depth and raster-silhouette checks without relaxed tolerances.
The coordinator is the sole jitter/target writer during its owned frame. Each
frame verifies exact baseline restoration. Frame 9 deliberately aborts after
capture and frame 10 must reset history. Target sizes repeat 640x360, 960x540,
640x360; recreated resources must reset history. It checks prior-view continuity
and requires its own `coordinator-render` success marker, not a legacy gate marker.

Run both new mode and unchanged legacy mode for regression comparison:

```powershell
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate CoordinatorRender
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate Temporal
```

This does not yet prove full-resolution post-processing/UI, production callback
order, camera switching during rendered frames, or shipped material motion.
Those remain separate integration work. No production hooks were enabled.

## Shipped post-processing contract (DX11 passed)

Verified `harness-PostProcessingContract-Direct3D11-6d1753e60c2a4014afaa0d086d7d1661.log`:
validated assembly hash, TAA predicate IL offset 476, all three resize/rollback
checks and post-processing-contract PASSED. This validates the corrected internal
method lookup and context adapter, not full post-processed rendering.

Initial Windows build passed with zero warnings/errors. The first contract run,
`harness-PostProcessingContract-Direct3D11-9321a05332c24a00a71969b7a6f55153.log`,
failed method lookup after the assembly hash passed. Cause: shipped
TemporalAntialiasing.Render is internal, but the original lookup searched only
public methods. Corrected to an explicit non-public instance lookup. All four
anchors now validate parameter/return types and report the specific missing
signature. Hash and unique call-order requirements remain unchanged. Rerun below;
the corrected contract subsequently passed as recorded above.

Optikist now contains an inactive `UpscalingPostProcessContract`. Before permitting
context mutation it validates the installed Unity.Postprocessing.Runtime.dll SHA256
`3B59A3DA5E8874BF47C070EAAC7A551297B9B0EBA78D375D627AB69348B440A0`, required reflected
members, and unique IsTemporalAntialiasingActive -> TemporalAntialiasing.Render ->
RenderBuiltins call order within PostProcessLayer.Render. A different assembly or
ambiguous/missing anchor fails closed. This hash is an explicit supported-layout
pin, not an automatic SDK/dependency update mechanism.

Its disposable output-context transaction updates source, width/height,
screenWidth/screenHeight and private source-descriptor dimensions together.
The destination and other descriptor flags remain untouched. Disposal restores
the exact original state, including on downstream failure. Contexts must be
initialized mono instances; invalid dimensions and duplicate ownership are rejected.
Use on Unity's main thread only. No Harmony patch or backend submission is installed.

The `PostProcessingContract` harness reads the original installed DLL through
Assembly.LoadFrom and runs the adapter against real shipped context objects.
It does not copy, redistribute or replace that DLL. The adapter source itself is
copied/hash-checked like the coordinator. Tests inspect actual GetDescriptor output
at 640/960/640 input widths, two-times output dimensions, source/destination,
success/error rollback, repeated disposal, invalid arguments and an unrecognized
assembly. This is a managed contract test, not a post-processed pixel test.

```powershell
dotnet build ./src/Zeepkist.Performance.Mod/Zeepkist.Performance.Mod.csproj --configuration Release
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingContract
```

Use `-PostProcessingAssembly <path>` only to locate the same validated installed
DLL elsewhere; it does not bypass the hash check. Next work is the narrowly guarded
TAA-position hook and rendered post-processing/UI integration, with inactive-path
equivalence and exception finalization tested before production activation.

## Guarded temporal hook (DX11 installation/protocol passed)

User production and isolated harness builds passed with zero warnings/errors.
Verified `harness-PostProcessingHook-Direct3D11-79e8ed9ca60c4067bf78a607be95feba.log`
contains post-processing-hook PASSED. Full render execution was not part of that test.

`UpscalingPostProcessHook` explicitly installs one Harmony transpiler and finalizer
on the contract-validated PostProcessLayer.Render. No production plugin calls it.
Installation rejects existing patches or another active hook. The transpiler
requires exactly one matching temporal predicate call and preserves instruction
labels/exception blocks while replacing only that call with a dispatch method.
Unarmed contexts call the original predicate directly, without reflection exception
wrapping. Armed contexts run reconstruction once and skip vanilla TAA; their
returned context lease stays active for downstream effects and is restored by the
Render finalizer. Original exceptions are preserved. Duplicate submissions, missed
insertion points and unpatching with armed frames fail explicitly.

The new `PostProcessingHook` gate builds an isolated net472 test assembly using
Windows dotnet.exe and pinned HarmonyX 2.7.0. It links the production hook/contract
sources, excludes game-library runtime copies, and loads only from its unique
artifact directory in the Editor. Nothing is installed in Zeepkist or copied over
its post-processing DLL. Tests install/remove patches on the real shipped Render
method, then exercise dispatch/finalization directly with real context objects:
inactive predicate equivalence, one-shot reconstruction, downstream dimensions,
success/error restoration, callback errors, duplicate ownership and missing anchor
execution. This is an installation/protocol test: it does NOT execute the full
Render body, prove finalizer ordering in a rendered frame, or validate AA/UI pixels.

```powershell
dotnet build ./src/Zeepkist.Performance.Mod/Zeepkist.Performance.Mod.csproj --configuration Release
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingHook
```

Next gate must exercise the complete render body with real resources, competing-AA
ownership and full-resolution UI. Keep production activation disabled until then.

## Full shipped Render with controlled shaders (DX11 passed)

Verified `harness-PostProcessingRender-Direct3D11-addd4091a64c4e17bbf273792f0bc14f.log`:
all three input orientation/HDR checks, nine render cases and final gate marker pass.
This covers unpatched/inactive/armed paths across 640/960/640 inputs with the
corrected fixture shader. It does not establish vanilla effect/UI correctness.

Initial Windows harness build passed with zero warnings/errors. First run
`harness-PostProcessingRender-Direct3D11-8965cd2401d64b42b2499fd9a1de280d.log`
failed in the unpatched baseline: lower-left red was upper-left blue, with the
expected alpha 0.5. The fixture shader applied both its own platform Y flip and
the shipped layer's _UVTransform. Removed the redundant fixture flip; context.flip,
expected quadrant colours and tolerances are unchanged. An input orientation/HDR
preflight and explicit mode markers now distinguish input preparation from output
failures. Corrected shader still requires a user-run GPU pass; production hook and
game rendering were not changed.

`PostProcessingRender` invokes the complete original PostProcessLayer.Render body
with the hook installed, rather than calling hook helpers directly. It initializes
the shipped layer/context/resources and records/executes real GPU commands.
Unpatched, installed-but-unarmed and armed paths each run at 640/960/640 input
widths and two-times output dimensions. The armed path records a bilinear copy,
not a temporal vendor algorithm. It requires one submission and automatic finalizer
restoration after actual Render returns.

This uses an explicitly synthetic copy shader in PostProcessResources, not ripped
or replacement game shaders. All effect settings, competing AA and NaN filtering
are disabled; colour grading is bypassed. The shipped RenderBuiltins and Dithering
code still execute. The fixture shader writes RGB from an asymmetric HDR image and
encodes downstream dithering's screen-width value into alpha. Thus the GPU checks
orientation/HDR values, finite pixels and downstream use of output dimensions;
updating context properties alone is insufficient. Alpha must be 0.5 for baseline
and inactive paths, and 1 for the armed path. These are fixture metadata values,
not production alpha semantics.

```powershell
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingRender
```

The runner builds the isolated test with Windows .NET automatically. This gate
does not establish vanilla effect-shader correctness, competing-AA restoration,
full-resolution UI composition, a normal camera-loop post-processing integration,
or shipped-game visuals. Those remain pending. No game artifacts are deployed.

## Post-process AA ownership (DX11 passed)

User production and harness builds passed with zero warnings/errors. Verified
`harness-PostProcessingAntialiasing-Direct3D11-424f58e998674a4d915f1158d392b03c.log`:
18 successful pixel cases, 15 AA restorations, three preserved injected failures
and the post-processing-antialiasing success marker.

The validated contract now provides SuspendAntialiasing(layer, context). Acquire
before SetupContext and before culling; dispose after downstream rendering or on
failure. It snapshots and restores the layer and context AA modes independently,
sets both to None while owned, checks matching camera identity, and rejects nested
layer/context ownership or acquisition after an output transaction began.
It does not change global quality, camera MSAA, or vendor settings. Camera MSAA
remains coordinator-owned. The future sustained camera takeover must explicitly
reset vanilla temporal history when returning control; this lease only restores
the saved configuration and is not yet wired into production callbacks.

`PostProcessingAntialiasing` extends the real Render fixture with saved None,
FXAA, SMAA and TAA modes. Context modes intentionally differ from layer modes to
test independent restoration. The actual insertion callback must see both disabled;
the existing HDR/orientation/downstream-dimension checks still run. An additional
TAA-configured case injects a callback exception through real Render and verifies
the same exception survives, ownership cleans up and both AA values restore.
It also rejects duplicate acquisition and checks idempotent disposal. The original
PostProcessingRender mode remains available as a regression control.

```powershell
dotnet build ./src/Zeepkist.Performance.Mod/Zeepkist.Performance.Mod.csproj --configuration Release
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingAntialiasing
```

This does not test the visual output of the competing AA algorithms themselves;
they must not run during reconstruction. Normal camera-loop integration, UI and
production activation remain pending.

## UI after shipped post-processing (DX11 passed)

Verified `harness-PostProcessingComposition-Direct3D11-50a7f88600e0485da9ffdc54a46b25b8.log`
and shared-builder regression `harness-Composition-Direct3D11-5f02f317321e473d8343365ffafd0635.log`.

`PostProcessingComposition` retains the complete AA/render suite and adds a real
ScreenSpaceCamera Canvas after GPU execution on every successful armed output.
All 12 reconstructed outputs (four saved AA modes times three sizes) must receive
UI composition. The same checker/canvas builder serves the earlier Composition
gate; it is not independently reimplemented.

The checker stays 16x16 output pixels at (8,8), with asymmetric coloured corners.
All 256 texels are checked. Every pixel outside its rectangle is compared in RGBA
against a readback taken before UI; all composed pixels must be finite. At least
one UI pixel must change, preventing an absent overlay from passing. The output
target is caller-owned and never released by the UI checker. Existing HDR,
inactive-path equivalence, dimension and AA failure/restoration checks remain.

```powershell
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingComposition
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate Composition
```

Second command is the shared UI-builder regression. These are synchronous spatial
composition checks: the UI camera uses Camera.Render, not a normal camera-loop
coordinator test. Normal-loop integration and actual game Canvas/material behavior
still need validation. No production camera selection, deployment or activation.

## Normal-loop shipped post-processing (DX11 passed)

Verified 45 loop frames in
`harness-PostProcessingLoop-Direct3D11-1571316fdd094b5495f043c093e088eb.log`
and coordinator regression
`harness-CoordinatorRender-Direct3D11-33e1aa0d81e34d8db266838dc2d61495.log`.

`PostProcessingLoop` combines the enabled-camera temporal sequence and camera
coordinator with an isolated shipped-assembly Render session. AA ownership begins
before the first cull and lasts until teardown. A disabled, explicitly initialized
PostProcessLayer runs only through the probe image-effect callback; its legacy
command buffers are detached from this owned fixture camera. No manual Camera.Render
or second jitter writer is used for scene capture.

All 45 frames (640/960/640 internal widths, 2x output) compare full-resolution RGB
against a same-frame GPU blit reference, reject nonfinite/empty output, and verify
output-dimension alpha witness, one insertion per frame and context restoration.
Existing motion, skinned/rigid movement, jitter, depth and coordinator restoration
checks run in the same sequence. Diagnostic GPU readbacks are harness-only.

```powershell
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingLoop
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate CoordinatorRender
```

This remains a controlled copy-shader sidecar, not the game's automatic legacy
post-processing chain. Output is validated offscreen; normal-loop full-resolution
UI/presentation, vanilla effect resources, game shader coverage and live camera
selection remain pending. No production activation or vendor support claim.

## Normal-loop UI after post-processing (DX11 passed)

Verified 45 post-process and 45 UI frames in
`harness-PostProcessingLoopUi-Direct3D11-9c7652a6aff74312aaaba059ccafb352.log`.
The sidecar regression also passed:
`harness-PostProcessingLoop-Direct3D11-36b07decb4434b6ca76402f9298eccd0.log`.

`PostProcessingLoopUi` retains all 45 post-processing/coordinator/temporal frames
and adds a second enabled camera with explicit later camera depth. The scene
camera excludes UI layer 5. Each scene image-effect callback copies the completed
full-resolution post-process output into a separate presentation target before
the UI camera culls. The UI camera uses depth-only clear and the same asymmetric
16x16 checker factory used by the synchronous Composition gates.

Frame identity checks reject missing, duplicate or out-of-order scene/UI callbacks.
Next Update checks all 256 checker RGB pixels, finite output, at least one changed
UI pixel and unchanged RGBA everywhere outside the checker. Targets follow all
three resolution phases. Scene post-process output remains separately validated,
so UI cannot hide a failure there. Both cameras render normally; neither calls
Camera.Render. UI camera is disabled and detached before targets are released.

```powershell
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingLoopUi
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingLoop
```

This tests offscreen presentation plus ScreenSpaceCamera UI, not desktop/backbuffer
presentation or actual game Canvas behavior. The shipped layer still uses explicit
Render invocation and controlled copy shaders. Automatic legacy callback-chain
integration, vanilla effect resources and live gameplay remain separate gates.
No deployment, production camera takeover or vendor backend activation.

## Shipped automatic callback chain (DX11 passed)

The corrected gate passed in
`harness-PostProcessingAutomatic-Direct3D11-1c84c9c10b764286ad378bb475df5e5f.log`:
64-pixel HDR copy preflight, 45 independent colour-chain/post-processing/UI frames,
and all three phases of raster jitter. Earlier failures below document the regression.

`harness-PostProcessingAutomatic-Direct3D11-907c5653fda34893b213b6eeac35256f.log`
built successfully, then failed with `Red silhouette missing from colour output.`
at the first raster-jitter check. Earlier callback, motion, post-process/reference
and UI checks passed, but the latter colour comparisons share an upstream input
and do not independently prove scene content survived. Do not count this gate passed.
The sidecar regression passed in
`harness-PostProcessingLoopUi-Direct3D11-f8d757b4b4454ba692cf6ebae6ab37d2.log`.

An independent AfterForwardAlpha camera-target capture now checks for the known
red fixture in raw scene, post-process reference, reconstructed output and final
camera texture on every frame. On failure, counts and RGB ranges identify the first
stage losing colour. The same threshold as the existing raster test is retained;
no assertions were relaxed. This diagnostic extension compiled and identified the
first copy as the failing stage in
`harness-PostProcessingAutomatic-Direct3D11-70a8521feea34b65a72a36782bd0cacd.log`:
rawRed=5524, referenceRed=0, outputRed=0, finalCameraRed=0. Downstream pixels were
uniform RGBA 0.502 before the output alpha witness.
Its command buffer is detached before resize/destruction of the captured target.

Root cause: LegacyCopyFixture declared a sampler but no `_MainTex` ShaderLab
material property. Unity 2021.3's CommandBuffer.Blit ignores source when the
material lacks that property. Added the property and an automatic-gate preflight
that reproduces the shipped BuiltinBlit sequence (including CurrentActive) with
an asymmetric HDR pattern. All 64 RGBA pixels must match; material property
presence is checked explicitly. Existing per-stage colour checks remain enabled.
The fix/preflight subsequently passed in the automatic-chain log recorded above.
Reference: https://docs.unity.cn/2021.3/Documentation/ScriptReference/Rendering.CommandBuffer.Blit.html

`PostProcessingAutomatic` enables the shipped PostProcessLayer through Unity's
normal lifecycle, retaining its legacy camera command buffers. The shipped
OnPreCull -> BuildCommandBuffers -> Render path must reach the existing guarded
temporal insertion exactly once before image effects in every prepared frame.
There is no explicit Render/OnPreCull invocation in this mode. AA ownership begins
before culling, preventing the shipped callbacks from becoming a second jitter writer.

Harness-only scoped Harmony patches keep synthetic effect settings disabled,
arm the temporal hook at Render entry and direct the output to the full-resolution
fixture target. The shipped initial camera-target blit uses a dedicated standard
blit-quad shader; the existing post-stack shader retains its dimension witness.
Output is also copied back to the low-resolution camera target for the temporal
probe. All previous 45-frame motion/depth/jitter, output/reference and automatic
UI composition assertions remain. Original destination and dimensions must restore.
Harness patches are removed on teardown; production entry points remain unchanged.

```powershell
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingAutomatic
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingLoopUi
```

This is still controlled-resource validation, not vanilla effect output or desktop
backbuffer presentation. The initial version compiled on Windows; the updated
diagnostic has not. Windows .NET and PowerShell still return `Exec format error`
here, including an unsandboxed attempt to execute the actual gate script.

## Backbuffer presentation (DX11 Gamma passed)

Standalone player build and 45 backbuffer comparisons passed in
`harness-PostProcessingPresentation-Direct3D11-70644e50566f4342ac2d985c73699ec1.log`.
Build log: `presentation-player-1081fc4f91294d43ae358452d08344a2/build.log`.
Observed display was 1280x720, colour space Gamma. Linear presentation is not
validated by this run. Earlier batch failure below explains the player route.

The batch Editor attempt compiled but failed with
`Missing backbuffer presentation callback.` in
`harness-PostProcessingPresentation-Direct3D11-dcd3f819379f4135a4aefa0082385786.log`.
Offscreen scene/UI cameras ran; the display camera did not. This is not a pixel
pass and must not be bypassed with Camera.Render or an offscreen destination.

The same command now builds a standalone Windows x64 Mono development player,
then launches it windowed at 1280x720 without `-batchmode`. The player initializes
the existing automatic-chain sequence and uses the shared checker factory moved
out of Editor code. It loads the same separately built hook assembly and reads the
shipped post-process DLL through the existing hash-validated contract. It installs
nothing into Zeepkist. Unity Windows Build Support (Mono) must be available.

Build outputs are unique `artifacts/upscaling-validation/presentation-player-*`
directories, with `build.log`; runtime logs keep the usual unique harness name.
Build has a 15-minute timeout and player a 5-minute timeout, each restricted to its
own launched process. Reflection requires Mono with stripping disabled; shader
retention is explicit. Builder restores graphics/backend/stripping/shader settings
in finally and deletes only its GUID-named generated scene. Forced Editor termination
can bypass finally; inspect project settings after a build timeout/crash.
The original standalone build/runtime passed; subsequent extensions below remain pending.

`PostProcessingPresentation` extends the automatic-chain/UI sequence with a final
enabled camera, no target texture and explicit later camera depth. It copies the
completed UI output to the backbuffer, then captures pixels immediately in the
same image-effect callback. No manual Camera.Render or WaitForEndOfFrame is used.

All 45 frames must execute after same-frame UI exactly once. A matching ARGB32
reference checks every RGB pixel within 3/255; platform-owned backbuffer alpha is
excluded. Linear projects explicitly request sRGB writing. HDR clips to LDR in
this fixture, not production tone mapping. Global sRGB-write and active-target
state restore in finally; presenter disables before resource release.

The test rejects a non-null image-effect destination or unexpected screen size.
An intermediate target is rejected even in the standalone player.
Display dimensions are logged, not forcibly changed. Existing 1px UI checks remain
at offscreen output resolution; this presentation step may scale to the window.
Fullscreen/resize/alt-tab, OS-compositor output and real-game behavior are not proven.

```powershell
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingPresentation
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingAutomatic
```

Attempting the new gate directly through Windows PowerShell, outside the sandbox,
still returned `cannot execute binary file: Exec format error`. No local compile
or GPU pass is claimed. Production code and installed game artifacts are unchanged.

## Window resize and rendering restart (DX11 Gamma passed)

Verified all three window sizes and 135 backbuffer frames in
`harness-PostProcessingPresentationResize-Direct3D11-e00b87e143504ef3bcd5b091c3b5ac42.log`.
Build log: `presentation-player-db59eef990ff42688c299dc69b5c229b/build.log`.

`PostProcessingPresentationResize` uses the same standalone player and performs
three complete automatic-chain/UI/backbuffer sequences: window 1280x720, 960x540,
then 1280x720. Each sequence still tests internal widths 640/960/640 across 45 frames,
requiring 135 validated frames overall. Each sequence disposes its rendering session
and cameras before the next starts, exercising hook removal/reinstallation and
resource recreation in the same process.

Screen.SetResolution is asynchronous: the runner requires three consecutive
matching-size frames and windowed mode before creating renderers, with a 15-second
settlement timeout. Rendering pauses between sequences. This does not claim seamless
in-flight resize, fullscreen, alt-tab, minimize/device-loss handling or Linear output.
Only this harness window is resized; game files and configuration are untouched.

```powershell
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingPresentationResize
```

The script requires a distinct resize-gate marker; a single ordinary presentation
pass cannot satisfy it. Current local execution still fails with `Exec format error`
even outside the sandbox. The original resize player passed on Windows; the new
colour-space selection below remains uncompiled/unrun here.

## Explicit colour-space coverage (DX11 Linear and Gamma passed)

Both 135-frame resize suites and all three colour-space assertions passed:
`harness-PostProcessingPresentationResize-Direct3D11-Linear-9fa9aa7520cb41b3bb055abcfb07cc80.log`
and `harness-PostProcessingPresentationResize-Direct3D11-Gamma-5c1ae26e2d3f4652b4a134b3e66f8a2e.log`.

Standalone presentation gates accept `-ColourSpace Gamma|Linear` (default Gamma).
The builder sets the requested player colour space and restores the previous
project setting in finally. Each rendering session verifies activeColorSpace against
the requested value. Script acceptance requires the matching colour-space marker,
and presentation log names include the requested colour space. Unsupported use of
this option with Editor-only gates is rejected rather than silently ignored.

```powershell
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingPresentationResize -ColourSpace Linear
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate PostProcessingPresentationResize -ColourSpace Gamma
```

All existing HDR-copy, geometry, motion, UI and backbuffer checks remain unchanged.
Gamma success does not establish Linear correctness. The attempted Linear run still
failed before PowerShell startup with `Exec format error`; both updated variants
need Windows verification. Forced termination can bypass builder setting restoration.

## Game camera eligibility adapter (compiled; synthetic DX11 gate passed)

User's Windows Release build succeeded with zero warnings/errors. Verified
`harness-GameCameraSelection-Direct3D11-ca4a6cb6a8d64544a5e430039af2c02a.log`.
This does not yet establish eligibility in the shipped game.

Optikist now has a read-only camera-selection policy and game-state adapter, with
no production caller or rendering mutation. Authority is PlayerManager.cameraPlayer1:
the shipped EnableFlyingCamera2.ToggleFlyingCamera updates this on entering photo
mode using SetActiveCameraReference. Old camera callbacks are rejected by identity.
Both configured player count and instantiated car count must be exactly one.
Roles distinguish gameplay, photomode and editor playtest (GlobalLevel.IsTestLevel).
The private GameMaster.GlobalLevel field is type-checked and read only; absent or
uninitialized state fails closed. Reflection/probe cameras, disabled/inactive cameras,
partial viewports and target textures remain rejected by the coordinator checks.

`GameCameraSelection` copies/hash-verifies the production selection policy into
the Unity harness, testing roles, photo camera handoff, missing state, player counts,
disabled/inactive cameras, render textures, partial viewports, reflection cameras
and successful return to gameplay. Selection must not mutate projection/target/depth.
These synthetic tests do not validate the game's actual callback sequence or adapter
field values live. Call selection before acquiring a coordinator frame, not during it.

```powershell
dotnet build ./src/Zeepkist.Performance.Mod/Zeepkist.Performance.Mod.csproj --configuration Release
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate GameCameraSelection
```

Both commands passed when run by the user on Windows; local Windows execution
still fails to start with `Exec format error`. Live adapter validation remains pending.
Nothing has been deployed or enabled in gameplay.

## Read-only shipped camera diagnostic (v0.1 and v0.2 live DX11 observed)

User-supplied root `Player.log` shows eligible gameplay, photomode and editor
playtest cameras at 2560x1440. Final scene-boundary counts for the six eligible
cameras were 392, 1261, 642, 351, 368 and 324 pre/post pairs, each with duplicatePre=0
and unpaired=0. Auxiliary/probe callbacks were rejected; repeated reflection-camera
renders did not acquire eligibility. This validates observation/selection, not
rendering takeover or temporal shader correctness.

Installed v0.1 DLL and supplied artifact package both hash to
`43536850739BB5D797E71B2C6E44309BC796579333D0054DFB624395A306B094`, matching
`artifacts/shipped-camera-probe/1e98f85526a54b4180a880c481ca327e/GateA.CameraProbe/package-manifest.json`.

`build-shipped-camera-probe.ps1` creates a unique `artifacts/shipped-camera-probe/*/GateA.CameraProbe`
package with only the diagnostic DLL and manifest of binary/source hashes. It does
not install or launch anything. The project compiles the same selection/adapter/
coordinator sources without referencing an installed Optikist assembly. This proves
the built source snapshot only, not which Optikist DLL is installed.

The probe defaults disabled, is restricted to Zeepkist.exe/Windows x64 Unity
2021.3.10f1, and observes Camera.onPreCull/onPostRender plus scene boundaries.
It logs changed eligibility states, roles, IDs, target kind, resolution and periodic
callback counts. Duplicate pre-cull and unpaired events are evidence, not silently
accepted as valid frame ownership. Records are bounded to 128 cameras and reset at
scene load. Exceptions stop observation; callbacks unsubscribe on disable/destroy.
No Harmony patches, coordinator acquisition, targets, jitter, shaders or native
libraries are activated. Observation never claims a rendering correctness pass.

```powershell
./build-shipped-camera-probe.ps1
```

After successful build, close Zeepkist and copy the printed `GateA.CameraProbe`
folder into `BepInEx/plugins`. Do not replace production mod DLLs. Launch once to
generate `BepInEx/config/zeepcentraal.gatea.cameraprobe.cfg`, exit, then set
`[Diagnostic] Enabled = true` and restart. Test local gameplay, enter/exit photomode,
reload, and editor playtest. Exit normally. Expected evidence: eligible gameplay/
photo/editor roles on the active camera, old and auxiliary callbacks rejected,
and callback counts that expose duplicates or missing pairs. Missing level state
or unsupported-layout reasons must be investigated, not bypassed.

Logs: `C:\Users\wopia\AppData\LocalLow\Steelpan Interactive\Zeepkist\Player.log`
and `BepInEx/LogOutput.log`. Disable the config or remove only the diagnostic folder
afterward with the game closed. Probe build was attempted here but PowerShell again
failed with `Exec format error`; no package build, installation or live pass claimed.

## Live pipeline metadata (v0.2 observed in shipped DX11 game)

Latest supplied root Player.log loads v0.2 and observes gameplay, editor playtest
and photomode. Each has one active shipped PostProcessLayer, matching the validated
assembly SHA256 and temporal IL offset 476. Observed settings: DeferredShading,
HDR enabled, MSAA disabled, Gamma, SMAA, finalBlitToCameraTarget=false,
stopNaNPropagation=true and breakBeforeColorGrading=false. Required listed shaders
are present and supported. Depth flags are Depth only, not MotionVectors.

An additional HxVolumetricImageEffect is active in gameplay/editor playtest and
changes enabled state in photomode. Decompiled OnRenderImage calls the Hx compositor.
Its ordering with temporal reconstruction is not validated. Component-list metadata
alone is insufficient to permit takeover while that extra effect is active.

Probe revision v0.2.0 added read-only pipeline metadata for eligible cameras,
sampled at most every two seconds and logged only on change: rendering path, HDR,
MSAA, depth flags, colour space, image-effect components in component-list order,
post-process layer count/enabled state/AA/final-blit settings and shader availability.
The shared post-process contract validates loaded assembly SHA256/signatures/IL once
per assembly. Missing or unsupported metadata is reported, never overridden.
No hook, AA lease or rendering method is invoked. Shader isSupported is availability
evidence only; component-list order does not prove actual callback execution order.

Rebuild with `./build-shipped-camera-probe.ps1`, replace only the diagnostic DLL
while Zeepkist is closed, then repeat gameplay/photomode/editor playtest and provide
Player.log. Existing Diagnostic.Enabled setting persists. The supplied v0.2 live
observations are recorded above; another metadata-only rerun is not required now.

## Motion-material and Hx inventory (v0.3 built; live check pending)

Probe v0.3.0 adds opt-in `Diagnostic.InspectMotionMaterials = false`. When enabled,
the first eligible camera in each scene requests one read-only renderer snapshot.
Update examines up to 32 renderers per tick, with a 4096-renderer scan limit and
128 detailed groups plus an overflow bucket. Initial renderer discovery allocates
a scene-wide array and may hitch; this is diagnostic code, not a production
per-frame operation. Scene changes and shutdown cancel pending work.

Groups report renderer type, motionVectorGenerationMode, skinnedMotionVectors,
shader support and named MOTIONVECTORS/MotionVectors pass availability. It uses
sharedMaterials, never material instances, and changes no renderer/camera flags.
BEGIN/END records expose scan counts and truncation. This snapshot can miss objects
spawned later, disabled objects and renderers past the limit. A missing named pass
does not prove missing motion, and a present pass does not prove correct velocities.
Actual moving/skinned soapbox and ghost pixel validation remains required.

Pipeline metadata now also reports HxVolumetricCamera RenderOrder,
TransparencySupport, TemporalSampling, resolution and RemoveColorBanding.
Decompiled Hx EventOnRenderImage performs an ApplyMaterial blit with a pass chosen
by colour space and RemoveColorBanding. This is not evidence that moving it across
post-processing is safe; the compatibility guard remains conservative.

Windows .NET Release build passed locally with zero warnings/errors. Built package:
`artifacts/shipped-camera-probe/f1c0a06fe9ee43c2a36c7b49e6ee68c9/GateA.CameraProbe`.
The builder now waits for the dotnet process itself, avoiding a wait for persistent
compiler-server descendants, and includes MotionInventory.cs in source hashes.
No installation or live v0.3 pass is claimed.

With Zeepkist closed, replace only the diagnostic package and set both options in
`BepInEx/config/zeepcentraal.gatea.cameraprobe.cfg` before launch:

```ini
[Diagnostic]
Enabled = true
InspectMotionMaterials = true
```

Use DX11, load gameplay with soapboxes/ghosts, switch photomode, then editor
playtest and exit normally. Provide Player.log, including motion inventory END
and changed hxCamera records. No production upscaler or rendering takeover is
enabled by these options. Remove/disable the diagnostic after collecting evidence.

## Shipped v0.3 evidence and v0.4 callback-order observer

Read the live Windows Player.log on 2026-09-12 (SHA256
`316674203BCF921EEE5A50A58E57FFDB2F0B7F08B5751D6BFABD5EE87B4044C9`).
The DX11 run loaded v0.3.0. Two complete inventories each scanned 614 renderers,
579 active, 696 material slots, no truncation. All listed shaders, including
Standard and the game's UVFree variants, reported no named motion pass; this is
not evidence that Unity's actual object/skinned velocity output is absent.
One skinned material slot had no shader. Eligible roles observed were editor
playtest and photomode, not standalone Gameplay in this particular log. Final
eligible callback counts 321, 337 and 203 had matching post counts and zero
duplicate/unpaired callbacks.

Hx settings: ImageEffect, TransparencySupport=false, TemporalSampling=true,
resolution=half, RemoveColorBanding=true. Its image effect toggles during photomode.
An unrelated patched LEV_ReturnToMainMenu path throws MissingFieldException for
LEV_LevelEditorCentral.manager; this observer does not patch that path. Shutdown
also logs unrelated null-reference errors. Do not call the whole run error-free.

Probe v0.4.0 adds `Diagnostic.InspectRenderOrder=false`. When explicitly enabled,
it validates the shipped post-processing contract and Hx assembly SHA256
`11D5D90A99AA20EE05AB92B404A281BA72067D46A3D0E2C2B5E203EC0DCA5366`, validates
callback signatures, rejects previously patched targets, then installs observational
prefix/finalizer pairs on PostProcessLayer.Render/OnRenderImage, Hx image-effect
callbacks (normal/opaque) and HxVolumetricCamera.EventOnRenderImage. No arguments,
rendering settings or return values are replaced. Original exceptions retain
identity. These diagnostic hooks must be disabled before production takeover.

Trace includes component camera, authoritative role, Camera.current, dimensions
and nested entry/exit/throw order. It drains on a subsequent Update (not prematurely
at onPostRender), samples at least 120 frames apart, limits each scene to 16 samples
and each sample to 64 events, and explicitly reports truncation. Scene changes flush
partial evidence and reset limits. Exceptions inside observation stop the observer;
shutdown removes only its own patches. CPU callback order is NOT GPU execution
order or proof that relocating the Hx compositor is safe.

Validation performed locally with Windows tools:

- 234 Core tests passed, including five new trace-order/bounds/reset tests.
- PostProcessingHook DX11 gate passed, log
  `harness-PostProcessingHook-Direct3D11-e468d8e0b2b949fe8df083bed2c72a59.log`.
  This now installs/removes hooks on all five real shipped methods and checks
  original exception identity, normal return and duplicate-observer rejection,
  then runs the existing temporal-hook tests. No live execution order claimed.
- v0.4 Release diagnostic built with zero warnings/errors; package
  `artifacts/shipped-camera-probe/3625ad12dc184128aea62ef0b095fc6d/GateA.CameraProbe`.
- Harness compiler launch now waits only for dotnet, not persistent descendants.

With Zeepkist confirmed closed, installed only the v0.4 diagnostic DLL/manifest,
verified installed SHA256
`685F9193707B893237538A3DB79E94E4570DCECE9CDCDB95FC08874F91EC0600`, and enabled
InspectRenderOrder in the existing diagnostic config. Existing Enabled and
InspectMotionMaterials remain true. Previous diagnostic, config and supplied log
are backed up in the same build directory under `pre-install-backup`.
Production Optikist/Raykist DLLs and rendering settings were not changed.

**Next required in-game validation:** launch DX11, enter a regular local race
(not only editor playtest), drive briefly, switch photomode and rotate, reload,
then editor playtest and exit. Spend roughly 10 seconds in each mode to sample it.
Inspect Player.log for `render-order observer installed` and `Gate A render order`
with PP/Hx entry/exit sequences and changing roles. Missing assemblies, patch
conflicts, truncation and missing stages require investigation, not bypasses.
Keep rendering takeover disabled until this order is understood and GPU motion
coverage is validated. No vendor upscaler has been activated.

## v0.4 live order evidence and v0.5 motion-pixel diagnostic

Live Player.log SHA256:
`CBC6D97BF0FE7724E8117CE18F8F4E9F702EDD81D4623B77BBCA95B473463CA0`.
v0.4 observer installed successfully. All 11 samples were untruncated: five editor
playtest and six photomode. Each showed PostProcessLayer.Render enter/exit, then
PostProcessLayer.OnRenderImage enter/exit, then HxVolumetricImageEffect.OnRenderImage
wrapping HxVolumetricCamera.EventOnRenderImage. Camera.current matched each sampled
component camera. No regular Gameplay sample was present. Existing GTR registration
and patched editor-return exceptions remain unrelated errors, not a probe pass.

This establishes observed CPU callback order: the Hx final composite follows PP.
It does not validate moving Hx across PP or establish all GPU command ordering.
Temporal-point takeover remains blocked while Hx is uncoordinated.

v0.5 adds disabled-by-default `Diagnostic.InspectMotionPixels`. It temporarily
requests Depth|MotionVectors during eligible camera renders and restores the exact
recorded flags after the matching onPostRender callback, on shutdown or on a missing
callback. Overlap/camera-frame mismatch, absent/wrong-size motion textures and
readback failures stop capture. Reflection/unsupported cameras never acquire it.
This option is NOT read-only: it requests additional GPU motion rendering, but does
not change scene colour, projection, resolution, materials or post-process settings.

After at least four eligible renders, it reads a 64x64 linear float copy of the
current camera motion texture. Samples are at least 120 frames apart, at most three
per camera per scene, with a 16-camera limit. A synchronous diagnostic readback can
hitch; it is not a production per-frame path. Scratch graphics state and resources
are restored/released. Logs report signed component counts, invalid/nonzero samples,
mean and peak values. Downsampling can miss small objects or cancel opposite motion;
nonzero statistics do not prove correct moving/skinned soapbox or ghost velocities,
camera-coordinate signs or source provenance beyond callback/dimension checks.

Locally validated with Windows tools:

- 234 Core tests passed.
- Expanded PostProcessingHook DX11 GPU gate passed:
  `harness-PostProcessingHook-Direct3D11-5ce0181490164992b65745316d21f813.log`.
  New checks verify signed float copy/readback, graphics-state restoration, existing
  motion flags, unsupported-role no-op and unrelated-camera isolation. The first
  run incorrectly asserted requested flag bits instead of Unity's actual baseline;
  corrected fixture compares actual pre-acquisition state (Unity adds Depth).
- v0.5 Windows Release build: zero warnings/errors; diff check clean.

With Zeepkist closed, installed diagnostic package
`artifacts/shipped-camera-probe/199b338bb2fd4981b602bcfc88c06095/GateA.CameraProbe`;
installed SHA256 verified:
`1E2F94C24655CA9BC7988C3D875477E31A54A61DB9E2078FB9956755B5B1645C`.
Previous diagnostic, config and supplied log are retained under that build's
`pre-install-backup`. Enabled InspectMotionPixels; existing diagnostic options remain
enabled. Production Optikist/Raykist files are untouched, no vendor backend enabled.

**Next required live validation:** DX11 regular local race (outside editor), drive
immediately after spawn for several seconds; switch photomode and rotate immediately
for several seconds, then editor playtest and drive. Include ghosts if available.
Exit and provide Player.log. Expected evidence is `Gate A motion pixels` by role,
or an explicit capture-stopped reason. Samples happen near initial camera activation,
not on demand; standing still for the first few hundred frames can exhaust them.
This pass checks texture availability and finite/nonzero data only. Object-specific
motion correctness, Hx coordination and rendering takeover still need later gates.

## v0.5 live motion evidence, projection history fix and v0.6 diagnostic

Live Player.log SHA256:
`757B97F27A89DFF7E8C62D886FA88DFF6E25BC75EA3E7259C4F1C7D2D3FBD348`.
v0.5 captured nine 2560x1440 motion textures: three each in regular Gameplay,
Photomode and EditorPlaytest. All 64x64 sampled grids had invalid=0 and nonzero
motion (2777-4096 moving cells). No motion-capture stop was logged. This establishes
sampled availability and finiteness in all three roles, not correct object motion.
Photomode's first sample peaked at 1157 UV units, with subsequent peaks 1.3613 and
0.9658. Treat this as an unresolved outlier, not a pass or proof of a specific cause.

Production camera coordinator now resets history when unjittered projection changes
(absolute element tolerance 1e-6), and rejects nonfinite view/projection matrices
before acquiring a camera. Jitter alone does not trigger this reset. This closes a
code-level FOV/projection discontinuity gap; it is not claimed to fix the observed
vanilla photomode motion texture, and production takeover still has no active caller.
CameraLifecycle tests cover FOV reset, current previous-projection on reset,
jitter continuity and nonfinite-matrix rejection without ownership.

v0.6 pixel diagnostic adds counts above 1 and 10 UV units, p99 magnitude (unavailable
if any invalid value), peak grid-cell index, and previous-render frame gap, camera
translation/rotation/FOV deltas. Values are never clamped; thresholds are diagnostic
buckets, not SDK validity rules. Samples now require both 120 frames and five real
seconds between captures, retaining the three-sample/camera/scene cap. Motion flags
are still requested/restored per eligible render during that capture window.

Windows validation passed:

- CameraLifecycle DX11:
  `harness-CameraLifecycle-Direct3D11-a6b9d23f0cec48bdaef3203d51afdf06.log`.
- PostProcessingHook DX11, including signed motion/outlier GPU readback checks:
  `harness-PostProcessingHook-Direct3D11-354bd7d36bf54d8fae7a7f22282fe2a9.log`.
- CoordinatorRender DX11 regression:
  `harness-CoordinatorRender-Direct3D11-3cdec660acac44d88b3aed2b7dc41e44.log`.
- Optikist Release and v0.6 diagnostic builds: zero warnings/errors. Diff check clean.

Installed ONLY diagnostic package, with Zeepkist closed:
`artifacts/shipped-camera-probe/ccd9dd511d9b468286d7820f70dfa4fa/GateA.CameraProbe`.
Installed SHA256 verified:
`26AE3E03A2CB0814AD159D82D0BD758C62BC1ACC2076FF3FD822F94B3EC081A7`.
Previous diagnostic/config/live log backed up in that build's `pre-install-backup`.
Existing diagnostic options remain enabled. Production Optikist/Raykist DLLs were
not deployed; coordinator fix is built/tested source only.

**Next required live validation:** DX11 regular race, then photomode. On entering
photomode, keep the camera completely still for three seconds, then rotate slowly
without translation for at least ten seconds. Repeat editor playtest if convenient.
Exit and provide Player.log. This separates near-stationary initialization from
continuous rotation and records whether extreme values affect isolated cells or
most of the image. Hx coordination and object/skinned motion correctness remain
unresolved; this diagnostic does not enable an upscaler.

## v0.6 stationary anomaly and v0.7 camera-local capture

Read live v0.6 log (SHA256
`5B18B18A84338D7FFA39DEF40765E8FF8772F1730591C9FB3808A0A32BA30721`).
Only one sample per role was recorded. Gameplay/editor samples were finite with
no cells exceeding 1 UV unit. Photomode had zero position, rotation and FOV deltas,
but peak=489.25, over1UV=1656, over10UV=91 and p99=24.203125. This is not explained
by the recorded transform movement. It does not alone establish a motion shader
bug: v0.6 still read a process-global shader texture, whose dimensions and current
callback camera did not prove resource ownership. Rotation comparison is absent.

v0.7 replaces that global lookup with CameraMotionCopy: a diagnostic command buffer
attached only to the sampled camera at BeforeImageEffects copies
BuiltinRenderTextureType.MotionVectors to an owned 64x64 linear float target. The
target is initialized to a recognizable sentinel; readback before command execution
fails explicitly. Successful readbacks log capture=BeforeImageEffects/BuiltinMotionVectors.
The buffer and target are removed/released after capture or abort; only this
diagnostic's command buffer is removed. Existing flag restoration and bounded
readback limits remain. Source dimensions in statistics are now the 64x64 owned
copy; cameraSize separately reports the actual camera dimensions.

With InspectMotionPixels enabled, F8 clears sampling history and rearms capture
after four eligible renders. It does not consume the game's key event. Failed
capture remains stopped until restart. Three samples per camera, at least five
seconds/120 frames apart, apply again after each explicit F8 request. No key action
enables an upscaler or alters materials, projection or scene colour.

Local Windows validation:

- Expanded PostProcessingHook DX11 GPU gate passed:
  `harness-PostProcessingHook-Direct3D11-ffe2ccbe0a074432b35042b5c8095245.log`.
  Tests verify buffer attachment/removal, sentinel rejection before execution,
  actual camera.Render command-buffer execution, plus existing signed readback,
  outlier and restoration checks. This is not shipped-game source correctness.
- v0.7 Release diagnostic build passed with zero warnings/errors; diff check clean.

Installed only diagnostic package with Zeepkist closed:
`artifacts/shipped-camera-probe/fcf8369460c4466fab61226dc1d7ef3b/GateA.CameraProbe`.
Installed SHA256 verified:
`EC26C5B3ACC04465AB1AA8F7429E3EF69F9F4CB56E6FE3D007E611AB9A363564`.
Previous diagnostic/config/log retained under that build's pre-install-backup.
Existing diagnostic settings remain enabled; production mod DLLs unchanged.

**Next required in-game validation:** DX11 local race then photomode. Press F8 and
stay still for at least six seconds. Press F8 again and rotate slowly without
translation for at least six seconds. Exit and provide Player.log. This checks
whether outliers persist with camera-local capture and supplies a rotation contrast.
If capture stops because its copy event has not executed, preserve that evidence;
do not treat a missing sample as zero motion. Hx coordination and object/skinned
motion correctness remain unresolved, with production upscaling disabled.

## v0.7 timing failure and v0.8 deferred readback

Live v0.7 log SHA256:
`19B7B22F1075C0B6BBD16E5528B3B4A081F954C3B435F04BC2544F52736EA5CE`.
Capture stopped with `Camera-local motion copy event did not execute before readback.`
No camera-local motion sample was produced. The sentinel remained at onPostRender;
this proves the diagnostic read too early or the event had not executed, not that
motion was zero/corrupt. The earlier fixture read only after camera.Render returned,
so it did not cover the diagnostic's actual callback timing.

v0.8 changes After to record frame/camera metadata only. It retains the command
buffer, target and requested depth/motion flags until a later-frame Update. Tick
then reads the completed capture and restores/reclaims resources in finally.
Same-frame Tick cannot read. Missing/duplicate post callbacks and destroyed cameras
fail closed and release ownership. Scene teardown, F8 rearm and disable cancel
pending work; cancelled samples are not motion evidence. Readback logs now include
both captured frame and readbackFrame. No global-texture fallback was added.

Windows PostProcessingHook DX11 gate passed:
`harness-PostProcessingHook-Direct3D11-65206a0e4c7c452e97c7aa058c025ed9.log`.
Expanded fixture subscribes the real Camera.onPostRender callback, warms four renders,
asserts no callback/same-frame readback, retains the copy buffer until a simulated
later-frame Tick after camera.Render returned, then verifies one readback and exact
flag/buffer cleanup. Missing callback and destroyed-camera cleanup are covered.
This verifies lifecycle logic with a real GPU copy, not shipped-game timing success.

v0.8 Release diagnostic build passed with zero warnings/errors; diff check clean.
Installed only diagnostic package after confirming Zeepkist closed:
`artifacts/shipped-camera-probe/7e56415d631c4219a496c229d81c4b25/GateA.CameraProbe`.
Installed SHA256 verified:
`BB2B3DB4505D72AC355B00DEC1E6BE420BA9AD5C5FF01E9E83621E657D2D1542`.
Previous diagnostic/config/live log retained under that build's pre-install-backup.
Existing diagnostic settings remain enabled; production mod DLLs unchanged.

**Next required live validation:** DX11 local race then photomode. F8 while stationary
for six seconds, then F8 while rotating slowly without translation for six seconds.
Exit and provide Player.log. Success for this step means deferred camera-local
samples actually appear (readbackFrame greater than frame); any retained sentinel or
other capture-stopped reason remains a blocker. Motion-vector correctness and Hx
coordination are not declared solved by this timing change.

## v0.8 camera-local capture validated; v0.9 rotation reference

Live v0.8 log SHA256:
`C3DE2A177F48F3B209C56B76AD4F0737E13484DC2627D05BBCED102375969A5A`.
Deferred camera-local captures completed with readbackFrame=frame+1. Five stationary
photomode captures were exactly zero throughout the sampled grid. Two captures
with 0.555317-degree rotation and zero translation had finite motion, peaks below
0.01 UV and no cells above 1 UV. Gameplay also produced finite nonzero motion.
The earlier extreme photomode values are not reproduced on this capture path;
the data supports a prior diagnostic ownership/timing issue, not a confirmed game
motion bug. This still does not establish exact signs, alignment or skinned motion.

v0.9 adds a camera-only reprojection reference to the same GPU readback (no extra
readback). It compares currentUV-minus-previousUV from consecutive actual GPU-RT
view/projection matrices against each sampled vector, reporting mean/p90 error in
output pixels and the opposite-sign mean error. Only consecutive frames with
stationary view-matrix camera centres (1e-5 distance tolerance) and perspective
projection qualify. Points outside the previous viewport or behind the camera,
and invalid vector samples, are excluded. Translation/history gaps report unavailable.
The reference assumes static scene points; moving objects, depth disocclusions,
sample filtering and camera conventions can affect error. No automatic vector flip,
clamp, backend selection or pass decision is made from these statistics.

Windows PostProcessingHook DX11 GPU gate passed:
`harness-PostProcessingHook-Direct3D11-35a4c22e2d80467696b6b63248df661c.log`.
New fixture checks stationary identity, a known signed clip-space offset read back
through the GPU (zero direct error and nonzero opposite-sign error), and singular
matrix rejection. Existing deferred capture/restoration checks also passed.
v0.9 Release build passed with zero warnings/errors; diff check clean.

Installed diagnostic only, with game closed:
`artifacts/shipped-camera-probe/99e7bcf5b66a40d4b61887d0a4dbe3f8/GateA.CameraProbe`.
Verified installed SHA256:
`15325E912F51EC9EF4CA3F2F0B6F4239FB70A0560037B930E97B5651F301A7B1`.
Old diagnostic/config/log retained under that build's pre-install-backup. Existing
diagnostic config remains enabled. Production mod DLLs unchanged.

**Next required live validation:** DX11 photomode in a mostly static scene. Press F8
and stay still for six seconds; then F8 and rotate slowly left/right without moving
position for six seconds; repeat F8 with slow up/down rotation for six seconds.
Exit and provide Player.log. This validates the reference against actual horizontal
and vertical camera motion, not just fixture data. Object/skinned motion coverage,
Hx integration and production takeover remain later work.

## v0.9 reference precision issue and v0.10 camera-relative math

Live v0.9 log SHA256:
`794C932020347A1804A10856A6109B5D6B4CCEBA56B894E4D2ED754C6A779045`.
Motion captures remained finite, with stationary motion near/exactly zero. Reference
stationary errors ranged roughly 0.05-0.19 pixels mean. The rotating sample with
0.555317-degree rotation and zero Transform translation reported reference unavailable.
Thus v0.9 did not establish rotation alignment. Its world-space VP inversion and
inverse-view centre comparison are numerically fragile at large coordinates; this
is a diagnostic defect/risk, not evidence of a game motion-vector defect.

v0.10 cancels view translation analytically before constructing the pure-rotation
reference. Identical input matrices use exact identity after validity checks. It
uses the actual view rotation/projection and Transform-position equality for the
stationary-centre condition, rather than an inverse-float-view centre comparison.
The log explicitly labels this camera-relative/Transform-centre assumption. Custom
translated view overrides are not validated by this reference. No game vectors
are changed, flipped or clamped, and no renderer takeover is enabled.

Windows PostProcessingHook DX11 gate passed:
`harness-PostProcessingHook-Direct3D11-177db21472a44b53aca6e59ab41a3d6f.log`.
Added tests require identical rotation-reference results with near-origin and large
world translations, plus exact stationary identity at large coordinates. Prior GPU
signed-offset, deferred-copy and lifecycle checks also pass. v0.10 Release build:
zero warnings/errors; diff check clean.

Installed diagnostic only after confirming game closed:
`artifacts/shipped-camera-probe/ce2efb165fd14cada712270f071e0d68/GateA.CameraProbe`.
Installed SHA256 verified:
`AE13A8E93FC5E0623ACAA1F6B1EB9B4A2923D073B9B817EB68B344CE02EF2E31`.
Old diagnostic/config/live log preserved under that build's pre-install-backup.
Production mod DLLs unchanged; existing diagnostic options remain enabled.

**Next required live validation:** DX11 photomode, mostly static scene. F8 then stay
still six seconds; F8 then continuously rotate slowly horizontally six seconds;
F8 then continuously rotate slowly vertically six seconds, without translation.
Keep rotation going through the five-second sample. Exit and provide Player.log.
Need evaluated rotating reference samples, not unavailable/history samples, before
judging motion alignment. Hx coordination and object/skinned motion remain open.

## v0.10 axis-convention evidence and v0.11 viewport reference

Live v0.10 log SHA256:
`F619CF41BE5EB9AFA5E8A321B158D57177F1BBACC9C32925E8AF0624A3BFBCD0`.
Stationary reference errors were zero or negligible after camera-relative math.
Pitch at 0.555317 degrees produced 26.7847 px direct mean error versus 0.0978 px
opposite-sign error. A combined-axis 3.513-degree sample also disagreed. This is
not sufficient to flip game vectors: the reference still used GPU RT projection,
whereas the existing temporal harness projects raw motion in camera viewport UV.

v0.11 uses camera.projectionMatrix for the camera-relative reference and labels
the convention camera-viewport-projection. The data is unchanged. Added real Unity
yaw and pitch motion tests to the Temporal gate only: at steps 5 and 7, normal
frame-loop camera rotation is checked on static geometry and a rigid mesh against
viewport-projected previous/current positions with the existing 0.2-pixel tolerance.
Other gate sequences retain their prior camera motion. Rotation resets on each
target-size cycle. This tests actual GPU motion, not only synthetic matrix arithmetic.

Windows validation passed:

- Temporal DX11:
  `harness-Temporal-Direct3D11-920F0C34BFC544D2A32EE337D8B3B4F8.log`
  (filename on disk uses lowercase GUID). Yaw/pitch checks passed at 640, 960, 640
  input widths alongside the existing static, translation, skinned and jitter checks.
- PostProcessingHook DX11:
  `harness-PostProcessingHook-Direct3D11-5c1104ec70a449b3a4f33832cebd8149.log`.
- v0.11 Windows Release diagnostic build: zero warnings/errors; diff check clean.

Installed diagnostic only, with Zeepkist closed:
`artifacts/shipped-camera-probe/b9ad279754db46708636d9e6311f6fc2/GateA.CameraProbe`.
Installed SHA256 verified:
`DB4D4C67F89D04F1508C23D4A322CC8365CCF8F168CFE05F99FE2854D1094541`.
Previous diagnostic/config/log preserved under that build's pre-install-backup.
Production mod DLLs unchanged; no vendor upscaler enabled.

**Next required live validation:** DX11 photomode. F8 then remain still six seconds;
F8 then continuously rotate slowly horizontally six seconds; F8 then continuously
rotate slowly vertically six seconds, without translation. Exit and provide log.
Need low direct reference error for actual rotating samples before considering
camera-only alignment validated. Object/skinned motion and Hx coordination remain.

## Image-effect compatibility guard (compiled; DX11 synthetic checks passed)

Added production-source read-only UpscalingImageEffectCompatibility guard. The
caller must separately validate the nominated post-process layer's assembly/layout.
Any other active OnRenderImage effect blocks takeover, including private callbacks
in base classes. Missing scripts, foreign-camera or disabled nominated layers also
fail closed. Disabled extra effects do not block; no effect is disabled/reordered
by this check. Opaque effects are not automatically approved without coordination.

GameCameraSelection now tests inherited callbacks, disabled/reenabled effects,
foreign layers, additional effects and unchanged camera state. Windows execution
became available again: Release Optikist build passed without warnings/errors;
the expanded gate passed in
`harness-GameCameraSelection-Direct3D11-9e9e22b029b442a9aa79a54ba2a43fef.log`.
All 229 Core tests passed. Automatic-render regression also passed locally in
`harness-PostProcessingAutomatic-Direct3D11-f25dc342aa1140f28c6fed3eb763659d.log`.
No production caller activates rendering takeover yet.


## Progress estimate

Scope-weighted engineering estimate, not a count of passing test commands:

- Gate A: approximately 75% (roughly +/-10 percentage points). Coordinate,
  temporal, coordinator, post-stack insertion, AA and normal-loop offscreen UI
  fixtures, the automatic callback chain and Gamma backbuffer are DX11-validated.
  Live presentation lifecycle, real game shader/camera integration and
  shipped native registration remain.
- Full approved upscaling plan: approximately 20% (roughly +/-10 points).
  Contracts and rendering foundations exist; none of the six API/backend pairs
  is release-ready. Vendor algorithms/bridges, licensing/packaging, live-game,
  hardware coverage and performance acceptance remain substantial work.

Native registration remains a blocker for native DLSS/XeSS paths; it does not
prevent independent managed FSR work. A passing fixture does not resolve Raykist's
existing visual defects. New unrun code is not counted as a passed gate.

## Validation environment

Windows .NET and Unity execution now work in this session. The harness compiler
launch uses Start-Process with an explicit process exit code: PowerShell's native
call operator produced no compiler exit code in this host, while explicit launch
succeeded. Earlier Exec format failures below are historical, not the current state.

Earlier both `pwsh.exe` and `cmd.exe` failed in this environment with
`cannot execute binary file: Exec format error`. No Linux .NET compiler was found.
That previously prevented local managed builds/GPU checks. Current build, synthetic
ordering gate and 229-test Core results are recorded above. Other suites are not
implicitly validated by those results. Additional Windows checks:

```powershell
dotnet test ./Zeepkist.Performance.Mod.sln --configuration Release
dotnet build ./src/Zeepkist.Performance.Mod/Zeepkist.Performance.Mod.csproj --configuration Release
dotnet test ./Zeepkist.Performance.DxrSpike.sln --configuration Release
dotnet build ./src/Zeepkist.Performance.DxrSpike.Mod/Zeepkist.Performance.DxrSpike.Mod.csproj --configuration Release
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11
./test-upscaling-harness.ps1 -GraphicsApi Direct3D12
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate Temporal
./test-upscaling-harness.ps1 -GraphicsApi Direct3D12 -Gate Temporal
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate Composition
./test-upscaling-harness.ps1 -GraphicsApi Direct3D12 -Gate Composition
./build-native-access-probe.ps1
./test-upscaling-harness.ps1 -GraphicsApi Direct3D11 -Gate Native
./test-upscaling-harness.ps1 -GraphicsApi Direct3D12 -Gate Native
```

Harness logs: `artifacts/upscaling-validation`. Only the unique current log and
matching graphics-API success marker establish a pass.
Temporal mode omits `-quit`, exits explicitly after Play Mode assertions, and
requires its own `temporal-sequence` marker. A five-minute timeout kills only the
editor launched by that invocation. No game process is launched or terminated.
Composition mode requires its own `composition` success marker and also reruns
the depth gate. It does not replace the separate temporal gate.
Native mode enters Play Mode without `-quit` and requires `native-access`, not a
depth or composition marker. Status codes: 2 = no active registered device,
3 = API mismatch, 4 = Unity API interface absent, 5 = required accessor null.
Do not bypass a missing-interface failure with fabricated pointers or offsets.

## Resume order

1. Establish explicit Hx compositor ordering and real shader motion-vector coverage
   before enabling any rendering takeover; do not bypass the compatibility guard.
   Keep native DLSS/XeSS blocked until a supported registration path is proved.
2. Extend registry/context-lifetime tests; callers must dispose active contexts
   before unregistering backends. Registry is main-thread-only.
3. Add camera coordinator, guarded post-processing integration, input capture,
   settings/status, restoration and discontinuity detection.
4. Pin/license-review FSR3Unity and vendor SDKs; implement complete Optikist DX11
   FSR, NGX and XeSS backends, then Raykist-owned DX12 adapters.
5. Implement artifact manifests/install validation and complete GPU, live-game,
   hardware and performance gates before deployment.

Keep defaults Off, preserve existing rendering behavior and working-tree changes.
Frame generation, unofficial DLSSG, ray reconstruction and dynamic resolution stay
out of scope. No passing source/unit test establishes live GPU correctness.
