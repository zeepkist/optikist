# HX Volumetric Lighting — Cleanup & Improvement List

A catalogue of everything found while reading through the HX Volumetric Lighting plugin
(`DSH ZK Plugins/HxVolumetricLighting`). It covers bugs, dead code, performance work, memory
use, and structural problems, plus a list of things that were checked and found to be fine so
nobody "fixes" them later.

## How to read this

- Sections run from safest to riskiest. **Section 0 first** — there are changes that will
  silently break the plugin.
- Each item carries a tag:
  - `[BUG]` — behaves incorrectly today.
  - `[DEAD]` — code that never runs. Deleting it changes nothing.
  - `[PERF-GPU]` / `[PERF-CPU]` — correct, but does more work than needed.
  - `[MEM]` — memory or build size.
  - `[STRUCT]` — larger restructuring work.
  - `[WARN]` — do not change without understanding the consequence.
- Each item carries a confidence marker:
  - **V** — verified by direct line-by-line read during this review.
  - **R** — reported by a secondary review pass and *not* independently re-read. Treat as a
    lead to confirm before acting.
- No Unity Profiler capture has been taken yet. All performance magnitudes here are from
  static reading of the source, not measurement. Measure before and after any change.

## Context

The plugin is roughly 5,700 lines of C# across 20 files, plus 14 shader files. The camera
class alone is 3,151 lines. It implements volumetric lighting for Unity's built-in render
pipeline by hijacking the camera's render schedule with command buffers, because the effect
does not fit Unity's object-and-material rendering model.

The algorithms are better than the code around them. Nothing here suggests incompetence —
it suggests a long development history with no cleanup passes.

---

## Section 0 — Do not touch without understanding

### 0.1 `#pragma target 3.0` is load-bearing `[WARN]` — V

Every volumetric light shader declares `#pragma target 3.0`. This looks antique and is an
obvious target for "modernisation". **Raising it will silently break density volumes and make
performance worse.**

`HxVolumetricLightCore.cginc:164` branches on `#if SHADER_TARGET <= 30` to choose between two
sets of volume data:

- `SHADER_TARGET <= 30` → reads `hxVolumeSettingsOld[10]`, which is what the C# actually
  uploads (`HxVolumetricLight.cs:609-610`).
- Otherwise → reads `hxVolumeSettings[50]`, which on modern Unity is **never written**. The
  50-entry upload path sits behind a pre-Unity-5.4 `#else` (`HxVolumetricLight.cs:612-750`).

Raising the target also changes the volume loop bound from 10 to 50 iterations **per raymarch
step**, which is both broken and roughly five times more expensive.

Leave the target at 3.0. If it ever needs to change, the 50-entry upload path must be restored
first.

### 0.2 `HxQualitySettings.cginc` is machine-written `[WARN]` — V

`Resources/Shaders/HxQualitySettings.cginc` is two lines: `#define DS_12` and `#define TS_8`.
It is rewritten from the editor by `HxVolumetricShadersUsed.RebuildQualityFile()` and triggers
`AssetDatabase.Refresh()`, which reimports every shader that includes it. Hand-editing it will
be overwritten, and the refresh is expensive.

`TS_16` is also misleading: `HxVolumetricLightCore.cginc:10-16` forces `S_12` for `TS_16` on
anything other than Direct3D 11 or PlayStation 4. Selecting "16 slices" does not give 16 slices.

### 0.3 Global shader keywords are set from C# at runtime `[WARN]` — V

`DENSITYPARTICLES_ON`, `VTRANSPARENCY_ON`, `NOISE_ON`, `HEIGHTFOG_ON` and `FULL_ON` are
declared `#pragma shader_feature` but enabled globally via `Shader.EnableKeyword`
(`HxVolumetricCamera.cs:1030, 1057`). Globally enabled `shader_feature` keywords are not
reliably stripped at build time. This works in the editor and can behave differently in a
player build. See Section 6.4.

### 0.4 Don't rename the typos `[WARN]` — V

Pervasive typos exist in public identifiers: `HighValie`, `UpdateLightPoistions`,
`CalcualteDensityShape`, `Transperency`, `CompatableTBuffer`. They are public, serialized, or
referenced across files. Renaming them is a large, risky change for zero benefit.

---

## Section 1 — Confirmed bugs

### 1.1 Fog volume ghost at exactly nine active volumes `[BUG]` — V

`HxVolumetricLight.cs:1485`:

```
if( c < 9 ) { VolumeSettingsArraysOld[c] = new Vector2( 0, -1 ); }
```

The shader is told where the volume list ends by a sentinel (`.y == -1`) written into the next
free slot. With **exactly nine** active volumes, `c == 9`, the condition is false, the sentinel
is never written, and slot 9 still holds last frame's data. The shader then applies a volume
that no longer exists.

Eight volumes is fine. Ten is fine. Nine misbehaves.

**Fix:** change to `if( c < 10 )`, or write the sentinel unconditionally after the loop.

**Symptom to look for:** a fog volume that lingers a frame behind, or refuses to disappear.

### 1.2 The first density volume to disable destroys the octree for all of them `[BUG]` — V

`HxDensityVolume.cs:46-68`:

```
DensityOctree.Remove(this);
DensityOctree = null;
```

`DensityOctree` is **static** and shared by every volume in the scene. Disabling one volume
nulls it for all the others, which then hold stale handles into a discarded tree.

**Fix:** only null it when the last volume leaves (check `AllDensityVolumes`), or never null it.

### 1.3 Inverted condition means the multi-camera hook never subscribes `[BUG]` — V

`HxVolumetricCamera.cs:1504-1505` (and again at `:1518-1519`):

```
if( preCullEventAdded ) { Camera.onPreCull += MyPreCull; preCullEventAdded = true; }
```

`preCullEventAdded` is initialised `false` (`:1509`) and never set true before this line, so
the subscription never happens. The mirror in `OnDestroy`/`OnDisable` (`:2335, :2373`) tests
`!preCullEventAdded` and unsubscribes something that was never subscribed.

`MyPreCull` (`:336-339`) exists to release light buffers when a *different* camera renders —
its comment reads "add a listen event incase there are other camera that dont have this
script". That support is therefore entirely non-functional.

**Impact:** scenes with more than one camera (reflection probes, portals, second viewports)
may show stale or duplicated volumetric output on the secondary camera. Invisible in a
single-camera scene.

**Fix:** the condition should be `if( !preCullEventAdded )` in both places.

### 1.4 `dirty` flags that are never cleared `[BUG]` `[DEAD]` — V

`HxVolumetricCamera.cs:937` and `HxVolumetricLight.cs:39` both declare `bool dirty = true;`
and **never assign it false anywhere in either file**. Every `if( dirty )` branch always runs.

The camera's `dirty` block (`:2141-2329`) is the per-frame rebuild path. Most of what it does
is genuinely needed every frame, so this is not a live bug — but it means the optimisation the
flag was written for was abandoned half-finished, and the flag is now a lie that will mislead
anyone reading the code.

**Fix:** either implement the invalidation properly or delete the flag and the branch. Do not
simply flip it to `false` — see 0.1-style care; some of that block is load-bearing.

### 1.5 `if( transform.hasChanged || true )` `[BUG]` — V

`HxVolumetricParticleSystem.cs:39`. The `|| true` makes the test meaningless, so every
particle system re-reads its renderer bounds and re-moves itself in the octree every frame.
The comment at `:38` suggests this was deliberate ("probably just update every frame cause its
a particle emitter?"), but it is dead code pretending to be a check.

**Fix:** drop `|| true`, or compare bounds before calling `Move`.

### 1.6 Dead store to a global uniform `[DEAD]` — V

`HxVolumetricDirectionalLight.shader:359` writes `Phase = 0.07958f;` to the global `Phase`
uniform (`HxVolumetricLightCore.cginc:30`). The value is never read afterwards — line 376 uses
the local `phase` computed at line 290. Harmless, but confusing.

### 1.7 No-op accumulation `[DEAD]` — V

`HxVolumetricLightCore.cginc:234`: `vrout.col0 += float4(0, 0, 0, 0);`. Adds zero to a value
that is overwritten before output anyway.

### 1.8 Wrong data read in unreachable code `[BUG]` `[DEAD]` — V

`HxVolumetricApplyImageEffect.shader:181-233` (`GetNearestDepthSample`) reads only `.r` from
`VolumetricDepth`, but the depth buffer is written as `EncodeFloatRG(...)` into `.rg`
(`HxVolumetricDownscaleDepth.shader:158, 190, 259`). It should use `DecodeFloatRG(...rg)`.

This is currently harmless: `GetNearestDepthSample` is only called from `frag` (pass 0 of
`Hidden/HxVolumetricApply`), and the C# only ever selects passes 1-4 for that material
(`HxVolumetricCamera.cs:2422`). The live depth-aware path is `ApplyDirect`, which decodes
correctly (`HxVolumetricApplyDirect.shader:222-273`).

**It is a landmine** — if anyone ever enables pass 0, the depth resampling breaks visibly.
Delete the whole path (Section 2.1) rather than fixing it.

### 1.9 Duplicate destruction calls `[DEAD]` — V

`HxVolumetricCamera.cs:2470-2479` calls `GameObject.DestroyImmediate` on `ApplyMaterial` and
`DensityMaterial` twice each. Harmless (destroying null is a no-op) but sloppy.

### 1.10 `if` without braces around a following statement `[BUG-prone]` — V

`HxVolumetricCamera.cs:2468`: `if( CollectionAll != null ) GameObject.DestroyImmediate(...);
CollectionAll = null;` — the second statement is outside the `if`. It happens to be correct
behaviour here, but it reads as a mistake and would silently break if the line were moved.

---

## Section 2 — Dead code (safe deletions)

Deleting these changes no behaviour. They are the cheapest cleanup available and they make the
remaining code far easier to read. None of them are performance wins.

### 2.1 Entire unreachable passes and functions — V

| What | Where | Note |
|---|---|---|
| `GetNearestDepthSample` and the `frag` pass that calls it | `HxVolumetricApplyImageEffect.shader:150-284` | Pass 0 of `Hidden/HxVolumetricApply` is never selected. Also contains bug 1.8. |
| `DownSampledFullBlur` | `HxVolumetricCamera.cs:2434-2448` | **No callers at all.** Uses immediate-mode GL drawing. |
| `ScalePass()` | `HxVolumetricCamera.cs:2426-2432` | **No callers.** The live pass index is `(int)resolution` at `:1600`. |
| `fragHalf` and `MinArea` / `MaxArea` / `MinAreaStep` / `MaxAreaStep` | `HxVolumetricDownscaleDepth.shader:98-134, 262-283` | Pass 4 is never selected; `(int)resolution` only reaches 3. Also writes `outDepth` twice (`:273/278` then `:282`). |
| `ShaderModel4()` | `HxVolumetricLight.cs:477-486` | Hardcoded `return false` with a comment explaining why. Every `if( ShaderModel4() )` branch is therefore dead — including the entire 50-entry volume upload path. |
| `PostoIndex` and the commented-out noise generator | `HxVolumetricCamera.cs:3049-3108` | Superseded by loading a texture asset. |
| Entire file | `Scripts/Editor/HxSceneCleaner.cs` | Every line commented out. |
| `SampleScale` array | `HxVolumetricCamera.cs:928` | Declared, never referenced anywhere. |

### 2.2 Unused shader declarations — V/R

| What | Where |
|---|---|
| `sampler2D hxBlur1` / `hxBlur2` / `hxBlur3` and `hxBlurScale` | `HxVolumetricApplyImageEffect.shader:334-337` — never sampled. **V** |
| `lowResTexelSize2` | `HxVolumetricApplyImageEffect.shader:158` — computed, unused. **V** |
| `blurAmount` parameter of `BlurredColor` | `HxVolumetricApplyImageEffect.shader:339-342` — never used by the body. **V** |
| `BlurDir` / `offset` in the Gaussian blur | `HxVolumetricDepthAwareBlur.shader:24, 89, 143` — `offset` is computed and never used, so the kernel is 2D as written. **V** |
| `#pragma exclude_renderers` inside `.cginc` files | `HxVolumetricLightCore.cginc:3`, `BuiltIn-Replacement/HxVolumetricCore.cginc:6` — pragmas in included files are inert. **R** |
| `#pragma multi_compile __ VTRANSPARENCY_ON` inside a `.cginc` | `BuiltIn-Replacement/HxVolumetricCore.cginc:28` — inert; the keyword actually comes from C#. **R** |

### 2.3 Fetched-then-discarded values — R

`HxVolumetricApplyImageEffect.shader:386` fetches `ScreenColor` and never uses it — one full
texture read per pixel of a full-screen pass, for nothing. The same pattern is reported in
`HxVolumetricApplyDirect.shader` around line 473. **Confirm before deleting** — the reported
line numbers were not independently re-read.

### 2.4 Large commented-out blocks — V

Worth deleting on sight whenever the surrounding code is touched:

- `HxVolumetricCamera.cs:951-959` — three enormous `new Material[128] { null, null, ... }`
  initialisers, each several hundred characters, all commented out.
- `HxVolumetricCamera.cs:491-558` — the commented-out `WarmUpShaders == ShaderWarm.Scene` block.
- `HxVolumetricCamera.cs:765-812` — commented-out body of `DefineFull()`. The method runs
  every frame and does nothing.
- `HxVolumetricLight.cs:612-750` — the pre-Unity-5.4 twenty-entry volume upload path.
  **Do not delete without reading 0.1** — this is the code that would have to be restored if
  the shader target ever changes.
- `HxVolumetricDirectionalLight.shader:216-230, 265-274`; `HxVolumetricProjector.shader:122-132`;
  `HxVolumetricSpotLight.shader:112-142` — commented-out function bodies and stale stereo scaling.
- `HxVolumetricLightCore.cginc:286-293, 379-382` — commented-out sampler declarations for
  transparency and density textures 4-7.

---

## Section 3 — Performance: GPU (shader)

Things the GPU does that it does not need to do. Same picture, less work.

### 3.1 The depth-aware blur is 52 texture reads where 20 would do `[PERF-GPU]` — V

**File:** `Resources/Shaders/HxVolumetricDepthAwareBlur.shader:77-127`

The blur applies a full 5×5 grid in a single pass. Each of the 25 taps calls `AddResult`
(`:45-58`), which reads a depth value **and** a colour value. Plus one central depth read
(`:81`) and one central colour read (`:107`). Total per output pixel:

- **52 texture reads** (25 depth + 26 colour)
- **25 `exp()` calls**, 25 divides, 25 `abs()`

The kernel is **exactly separable**, so it can be done as two 1D passes with no change in
result. The 25 weights in the file take only six distinct values:

```
0.005865  0.018686  0.027481  0.059536  0.087555  0.12876
```

which are exactly the pairwise products of a symmetric five-tap kernel:

```
k = { 0.0766, 0.2440, 0.3588, 0.2440, 0.0766 }     (sums to 1.0)
```

Verify: `k[2]² = 0.12876` ✓, `k[1]k[2] = 0.08755` ✓, `k[2]k[0] = 0.02748` ✓,
`k[1]² = 0.05954` ✓, `k[1]k[0] = 0.01869` ✓, `k[0]² = 0.00587` ✓.

So the fix is: two passes, each sampling five taps at offsets `-2, -1, 0, +1, +2` along one
axis with weights `{k0, k1, k2, k1, k0}`, keeping the per-tap depth test from `AddResult`
unchanged. That gives **10 depth + 10 colour = 20 reads** across both passes instead of 52,
and 10 `exp` instead of 25.

The unused `BlurDir` uniform (`:24`) is clearly the vestige of a direction parameter — the two
passes are exactly what it was for, so pass the axis in through it.

**Note:** at the shipped settings this pass runs **once** per frame, not several times.
`blurCount = 1` and `UpSampledblurCount = 0` mean the loops at `HxVolumetricCamera.cs:1827`
and `:1878` each execute once or not at all. Raising either setting multiplies this cost.

### 3.2 The directional light marches twice as many steps as configured `[PERF-GPU]` — V

**File:** `Resources/Shaders/HxVolumetricDirectionalLight.shader:308, 352-383`

The march is split into a shadowed segment and an unshadowed tail:

```
float shadowMarch = min( MaxRayDistance.x, rayDistance );
float NonShadowMarch = rayDistance - shadowMarch;
...
for( int i = 0; i < NUM_SAMPLES; i++ )   // shadowed segment, :308
...
if( NonShadowMarch > 0 )
{
    ...
    for( int i = 0; i < NUM_SAMPLES; i++ )   // unshadowed tail, :366 — full budget again
```

The default `DirectionalSampleCount` is 8, so 16 iterations run. The tail loop has no shadow
fetch (`float shadowTerm = 1;`, `:374`), so each of its iterations is much cheaper — but it
still performs the fog/noise evaluation, and the sample budget is genuinely doubled.

**Fix:** bound the second loop by the distance it covers, e.g.
`int numAfter = clamp((int)(NUM_SAMPLES * NonShadowMarch / max(rayDistance, 1e-5)), 1, NUM_SAMPLES);`
with `stepSize = NonShadowMarch / numAfter`.

**Honest magnitude:** because the tail iteration is cheap, expect roughly 20-35% off directional
raymarch time, not 50%.

### 3.3 Shadow lookup transforms through all four cascades and discards three `[PERF-GPU]` — V

**File:** `Resources/Shaders/HxVolumetricDirectionalLight.shader:175-183`, called from `:312`
inside the loop.

```
float3 sc0 = mul(unity_WorldToShadow[0], wpos).xyz;
float3 sc1 = mul(unity_WorldToShadow[1], wpos).xyz;
float3 sc2 = mul(unity_WorldToShadow[2], wpos).xyz;
float3 sc3 = mul(unity_WorldToShadow[3], wpos).xyz;
return float4(sc0 * cascadeWeights[0] + sc1 * cascadeWeights[1] + ... );
```

`getCascadeWeights` (`:150-156`) returns a one-hot weight vector — exactly one cascade applies
to any in-range point. So three of the four matrix transforms are multiplied by zero, every
step. Each is a full 4×4 matrix-vector product.

**Fix:** determine the cascade index once per pixel, then transform once per step. The split-sphere
variant that would enable this is already in the file but commented out at `:187`. The sibling
spot shader already assumes coherent branching is acceptable
(`HxVolumetricSpotLight.shader:18`).

### 3.4 Transparency recomputes the same `pow()` eight times per step `[PERF-GPU]` — V

**File:** `HxVolumetricLightCore.cginc:218-241`

`AddTransparency` issues eight `GetTransparencySliceIntensity` calls (with `TS_8`). Each one
internally calls `GetLookupDepthTransparency(inSampleDepth)`, and `inSampleDepth` is the same
`rayWorldDis` for all eight — only the slice index differs. So the identical `pow()` is
evaluated eight times per raymarch step.

**Fix:** compute the slice position once at the top of `AddTransparency` and pass it in to a
reduced helper that only does `saturate(intensity * (1 - saturate(slicePos - sliceIndex)))`.

**Caveat:** HLSL compilers often eliminate this common subexpression already, so the realised
gain may be small on Direct3D 11. The int-to-float conversion and the redundant `saturate`
calls are removed regardless.

### 3.5 Density slice position recomputed per step, and the array index is dynamic `[PERF-GPU]` — V

**File:** `HxVolumetricLightCore.cginc:434-444`

```
float slice = pow( (worldDistance / SliceSettings.x), SliceSettings.y ) * (SliceSettings.z - 1);
float lowSlice = floor(slice);
if (lowSlice != CurrentLow)
{
    LowValue  = dm.SliceData[lowSlice];        // dynamic index into a 12-float local array
    HighValue = dm.SliceData[lowSlice + 1];
}
```

Two separate problems:

1. A `pow()` per raymarch step on a value that advances by a constant. `LoadSliceData` already
   computed the same quantity per pixel (`:321`). Because `slice = C * d^k`, it can be advanced
   incrementally with a per-step multiplier computed outside the loop — removing `pow` from the
   loop entirely.
2. `SliceData[lowSlice]` indexes a local array with a **runtime-varying** index. On most
   compilers that forces the whole 12-float array out of registers and into local memory, which
   is slow. Marking `LoadSliceData` `inline` and passing the struct as `in DensityMap` instead
   of by value gives the compiler a chance to keep it in registers.

Only active when `DENSITYPARTICLES_ON` is on. The author's own recommended preset
(`HxVolumetricCameraGood.preset`) has it **off**.

### 3.6 Up to ten matrix transforms per step for density volumes `[PERF-GPU]` — V

**File:** `HxVolumetricLightCore.cginc:94-183`

`GetFogDensity` runs per raymarch step, and calls `GetVolumeDensity`, which loops over active
fog volumes calling `CalcualteDensityShape`. Each iteration does a 4×4 matrix transform
(`:96`) and, for sphere and cylinder shapes, a `length()` — which is a square root and a
reciprocal.

This is the single largest per-step cost when fog volumes are in view. It scales with
(volumes in view) × (samples) × (pixels) × (lights). It is completely invisible in the inspector.

Two safe micro-fixes:

- `length(lpos) < 0.5f` (`:119`) and `length(lpos.xz) < 0.5f` (`:138`) can be replaced with
  squared-distance comparisons (`dot(lpos, lpos) < 0.25`), which is mathematically identical
  and removes the square root. `[PERF-GPU]` — V
- The loop bound could come from a CPU-supplied count instead of probing a sentinel value each
  iteration, removing a uniform load per iteration. `[PERF-GPU]` — R

**Do not** apply the same squared-distance trick to `HxVolumetricPointLight.shader:195-201` —
the bias term there can be negative, so squaring is not equivalent. `[WARN]` — R

### 3.7 Gamma conversion uses `pow` per channel per pixel `[PERF-GPU]` — R

`pow(fogSample.rgb, 0.4545f)` in a full-screen blit (`HxVolumetricApplyDirect.shader:483, 491`;
`HxVolumetricApplyImageEffect.shader:483, 491`). A three-channel `pow` is roughly six
special-function operations per pixel. A cheaper polynomial approximation already exists in the
same file at `:262-268`. Small but free.

### 3.8 Dither uses a sine hash where blue noise is already bound `[PERF-GPU]` — R

`nrand()` = `frac(sin(dot(uv, float2(12.9898, 78.233))) * 43758.5453)` — once per pixel of a
full-screen pass. `Tile5x5` (a 1024×1024 blue-noise texture) is already bound globally for the
raymarch dither and would give better-looking dithering. The quality argument is stronger than
the performance one; a texture fetch is not free either.

### 3.9 Density particle shader recomputes `pow` twelve times per fragment `[PERF-GPU]` — R

`Resources/Shaders/HxVolumetricDensity.shader:45-50, 104-148`. `GetLookupDepth` depends only on
the particle depth, which is constant across all twelve slice calls. Compute it once per
fragment. The old vertex-shader version that precomputed exactly this is still present,
commented out, at `:65-68`.

### 3.10 `AddDensity` chain evaluates provably-zero terms `[PERF-GPU]` — R

`HxVolumetricLightCore.cginc:384-425`. Twelve `AddDensity` calls per step under `DS_12`. Because
`slice` advances monotonically, every term whose slice index exceeds the current position is
provably zero, so the tail could be skipped. Real branch, so it only pays off for short rays.
The same guard pattern already exists in `BuiltIn-Replacement/HxVolumetricCore.cginc:94, 103, 112`.

---

## Section 4 — Performance: CPU

### 4.1 The octree shrink walk runs every frame on all three octrees `[PERF-CPU]` — V

`HxVolumetricCamera.cs:2612, 2618, 2629` call `TryShrink()` unconditionally, every frame, for the
light octree, the density-volume octree, and the particle octree. `TryShrink`
(`HxOctreeNode.cs:399-481`) walks the node's objects and then calls the **recursive**
`HasObjects()` (`:492-507`) on up to eight children, descending until it finds an object or
proves the subtree empty.

It does not stop once shrinking is known to be impossible, and a root that already has children
can never shrink in place anyway (`:460` is the only in-place path).

**Fix:** make it dirty-driven. Add a flag to `HxOctree<T>`, set it in `Add`/`Remove`/`Move`,
and return immediately from `TryShrink()` when clean. Call sites need no change.

### 4.2 `Remove` scans the whole subtree even when the node is already known `[PERF-CPU]` — V

`HxOctreeNode.cs:147-203`. `Remove` linearly scans `Objects` and then recurses through all eight
children. `HxOctree.Move` calls it at `HxOctree.cs:78` whenever an object leaves its node — but
the caller is holding the exact `NodeObject`, and `NodeObject.Node` is the node to remove from.

**Fix:** add an internal removal that takes the `NodeObject` and removes it from its known node
directly, keeping the public search path for the generic `HxOctree.Remove(T)` API.

### 4.3 `TryShrink` is also called on every removal `[PERF-CPU]` — R

`HxOctree.cs:120-130`. Combined with 4.1, removing N objects one at a time is O(N²). Removing
this call (or routing it through the same dirty flag) fixes it. Teardown and bulk-disabling are
where this bites.

### 4.4 `ExpandRoot` allocates seven sibling nodes that are never used `[PERF-CPU]` — V

`HxOctree.cs:153-168`. Only `children[index] = oldRoot` (`:158`) is ever populated; the other
seven are constructed and abandoned. Each allocates a `List` plus two `Vector3[8]` bounds arrays
(`HxOctreeNode.cs:34, 64-65`) — roughly 1-2 KB of garbage per root doubling. Setup-time, not
per-frame.

**Fix:** allocate the bounds arrays lazily. They are only read in `TryShrink` (`:420`).

### 4.5 The root-expansion retry loop cannot converge `[PERF-CPU]` `[BUG-prone]` — R

`HxOctree.cs:34-43` and `:79-97` retry `ExpandRoot` up to **16 times**. But `ExpandRoot` picks
the promotion slot from `direction = Root.Origin - center` (`:134`), and both terms are constant
after the first attempt — so if the object did not fit after one doubling, no later attempt can
succeed. Sixteen iterations means sixteen unusable levels and ~11 KB of garbage before logging
an error.

**Fix:** bail after two or three attempts, and log the actual bounds.

### 4.6 Per-frame sort of density volumes `[PERF-CPU]` — V (cause corrected)

`HxVolumetricCamera.cs:1450-1452`:

```
ActiveVolumes.Sort( delegate ( HxDensityVolume a, HxDensityVolume b ) { ... } );
```

This runs every frame whenever any density volume is in view.

**Cause correction:** the allocation is *not* the anonymous delegate — the compiler caches
non-capturing delegates in a static field. The allocation is inside
`List<T>.Sort(Comparison<T>)`, which wraps the comparison in an internal comparer object on
every call.

**Fix:** use a cached `static readonly IComparer<HxDensityVolume>` with the `Sort(IComparer<T>)`
overload, which does not wrap. Hoisting the delegate alone would not remove the allocation.
Also skip the sort entirely when `Count < 2`.

### 4.7 Command buffers are removed and re-added every frame `[PERF-CPU]` — V

- `BufferRender`: removed at `HxVolumetricCamera.cs:2102`, re-added at `:2323`.
- `BufferRenderLights`: removed at `:2673`, re-added at `:2667-2697`.
- Per shadow-casting light: removed in `ReleaseBuffer` (`HxVolumetricLight.cs:340-346`),
  re-added at `:592-593` with the comment `//have to add again because of bug.`

Each remove/add pair is a native re-registration. The buffers are already `Clear()`-ed and
refilled, so the re-registration is not obviously necessary — Unity's usual guidance is to
register once and refill. **Confirm the reason for the "bug" comment before changing the light
path.**

### 4.8 Global shader keywords toggled every frame `[PERF-CPU]` — V

`Shader.EnableKeyword("DENSITYPARTICLES_ON")` / `DisableKeyword` / same for `VTRANSPARENCY_ON`
at `HxVolumetricCamera.cs:1030, 1043, 1049, 1057, 1068`, plus `Shader.DisableKeyword(
"VTRANSPARENCY_ON")` in `OnPostRender` at `:1076`. The state is usually unchanged between
frames. Cache the current state and only call through on change.

### 4.9 String-to-ID lookups in hot paths `[PERF-CPU]` — V

- `Shader.PropertyToID( "PointCookieTexture" )` inside the point-light draw path —
  `HxVolumetricLight.cs:1180`. Called per light, per frame. Should be a cached static int, as
  the neighbouring properties already are.
- Many `SetGlobalVector` / `SetGlobalFloat` calls use string literals rather than cached IDs —
  e.g. `"MaxRayDistance"` (`:515`), `"Phase2"` (`:529`), `"FirstLight"` (`:543`),
  `"AmbientStrength"` (`:544`), `"ExtinctionEffect"` (`:561`). Each does a name lookup.

### 4.10 `SystemInfo.graphicsDeviceType` queried per frame `[PERF-CPU]` — V

`HxVolumetricCamera.compatibleTBuffer()` (`:214-224`) reads `SystemInfo.graphicsDeviceType`,
a native property, and is called several times per frame from `RenderParticles`,
`CreateLightbuffers`, and `CreateTempTextures`. Cache it once in `Awake`.

### 4.11 Volume data re-uploaded once per light per frame `[PERF-CPU]` — V

`LoadVolumeDateIntoBuffer` is called from all four light-buffer builders
(`HxVolumetricLight.cs:526, 827, 930, 1138`), pushing the same ten matrices and ten vectors to
the GPU once per light. Upload once per frame from the camera instead.

### 4.12 `myProjector.material` instantiates a copy on every access `[PERF-CPU]` — V

`HxVolumetricLight.cs:183` (`LightColor`) and `:955` (projector buffer) both read
`myProjector.material`, which creates a material instance if one does not exist. Projector
lights only. Cache the reference, or use `sharedMaterial` if modification is not intended.

### 4.13 Editor-only issues `[PERF-CPU]` — R

- `HxVolumetricShadersUsed.CheckDirty` (`:69-90`) calls `Resources.Load` twice per invocation.
  Editor-reachable only. Cache the result.
- `HxVolumetricLightEditor.cs:270-286` and `HxDensityVolumeEditor.cs:21-37`: once
  `ExtraRenderFrames` reaches zero it re-arms to 70, putting the editor into a permanent
  full-repaint cycle. Gate the re-arm on an actual change.
- `HxVolumetricCameraEditor.cs:464`: `new GUIStyle(...)` per inspector draw. The same file
  already caches `toggles` — apply the same pattern.

---

## Section 5 — Memory and build size `[MEM]`

### 5.1 Slice render targets use half-float where a byte would do — V

`HxVolumetricCamera.cs:1262` (transparency slices) and `:1348` (density slices) allocate
`RenderTextureFormat.ARGBHalf` — 8 bytes per texel. The stored values are small normalised
densities. With `TS_8` and `DS_12` that is 9 + 12 render targets; at half-resolution 1080p this
is on the order of 90 MB of video memory.

The author flagged this twice in comments: `//this might actually be fine as an 888 texture?`
(`:1262`) and `//might be fine with 8888 texture.` (`:1347`).

All four channels are genuinely used (four slices are packed per texture), so the reduction is
`ARGBHalf` → `ARGB32`, halving bandwidth and memory. Precision drops to 1/128, which is likely
acceptable. **Verify visually before committing to it.**

### 5.2 `Resources/` ships assets whether used or not — V

- Six `NoiseTexture*.asset` files at ~2 MB each — only `NoiseTexture` is loaded
  (`HxVolumetricCamera.cs:3051`). The other five appear unused.
- `tex_BlueNoise_1024x1024_UNI.tga` at 3.1 MB, plus its `.meta` (2 KB).
- `HxUsedShaderVariantCollection.shadervariants` at 81 KB.
- Two 2 MB `NoiseTexture` duplicates plus a 47 KB TGA and a 26 KB preset.

Everything in a `Resources` folder is included in the build regardless of use. Moving the unused
noise textures out of `Resources` (or deleting them) is a build-size win.

### 5.3 Warm-up cost is a deliberate trade-off — V

`WarmUp()` (`HxVolumetricCamera.cs:489-498`) loads the variant collection and calls
`CollectionAll.WarmUp()`, precompiling every shader variant up front. This is a startup hitch
that prevents per-frame hitches later. Reasonable as designed — note it so it is not "optimised"
away by accident.

---

## Section 6 — Structural / architectural `[STRUCT]`

Larger work. None of it is required for correctness or speed; it is about the code staying
maintainable.

### 6.1 One class of 3,151 lines — V

`HxVolumetricCamera.cs` contains camera logic, command-buffer scheduling, PID management, mesh
generation (box, quad, cone, sphere, icosphere), noise texture generation, and resource
lifetime. Natural seams: mesh generation, PID/ID caching, and render-target management could all
be separate files without changing behaviour.

### 6.2 Public fields everywhere — V

Nearly every tunable is a bare `public` field. The project style guide (`AI_AGENTS.md`) prefers
`[SerializeField] private`. Consistency with existing serialized data means this must not be a
mass rewrite — change only what is touched, per the style guide.

### 6.3 Copy-paste where a loop belonged — V

- `LoadVolumeDateIntoBuffer` (`HxVolumetricLight.cs:599-750`) is roughly 100 lines of
  near-identical `SetGlobalMatrix` / `SetGlobalVector` pairs. The modern path already uses
  `SetGlobalMatrixArray` / `SetGlobalVectorArray` (`:609-610`), so the long form is dead as well
  (see 2.1).
- The 50-entry cap and the 10-entry cap are magic numbers repeated across three files.

### 6.4 `shader_feature` versus global keywords — R

The plugin declares `shader_feature` for keywords it then enables globally at runtime
(`HxVolumetricCamera.cs:1030, 1057`). `shader_feature` variants that are never referenced by a
material can be stripped from builds, while globally enabled keywords are not reliably stripped.
The two mechanisms do not match. Since these are scene-wide toggles, `multi_compile` (with the
`HxVolumetricShadersUsed` collection keeping the count down) is the correct directive.

### 6.5 `UNITY_SINGLE_PASS_STEREO` declared as a `shader_feature` in four shaders — R

Unity defines this automatically for XR. For a non-VR project these pragmas are dead weight
across four shaders. The `#ifdef` bodies can stay; the pragmas can go.

### 6.6 Global keywords prevent per-light quality decisions — V

Because `NOISE_ON`, `HEIGHTFOG_ON`, `VTRANSPARENCY_ON`, `DENSITYPARTICLES_ON` and `FULL_ON` are
global, every light in the scene pays for the scene-wide setting. A distant lamp costs the same
as the one filling the screen. This is an architectural limit, not a bug, but it is the reason
quality settings feel like they cost more than expected.

### 6.7 Fog volumes have hard edges — V

`CalcualteDensityShape` (`HxVolumetricLightCore.cginc:98-160`) is a strict inside/outside test
with a constant blend. So a fog box has a hard boundary, softened only by the downstream blur and
dither. Modern engines fade fog in over a blend distance. Adding that would mean making the shape
test produce a gradient rather than a yes/no. This is a **missing feature**, not a cleanup, and
it is probably the most valuable new feature the plugin could gain.

### 6.8 No visual debugging for fog volumes — V

`HxDensityVolume` draws a wire cube gizmo but nothing shows its actual effect or its blend-mode
interaction with neighbours. With blend modes Add/Sub/Max/Min and a ten-volume cap, debugging a
scene's fog by eye is guesswork.

---

## Section 7 — Checked and found fine (do not "fix" these)

Recorded so that future cleanups do not waste effort or introduce regressions.

| Claim | Verdict | Evidence |
|---|---|---|
| `GetVolumeDensity` loops up to 50 times per step | **False** — it is 10 | `HxVolumetricLightCore.cginc:164` guards on `SHADER_TARGET <= 30`, and all light shaders declare `#pragma target 3.0`. The compiled path is `while( c < 10 )` over the `Old` arrays. |
| The blur runs 4 times per frame (~100 reads/pixel) | **False** — once | At shipped settings only the `blurCount` loop at `HxVolumetricCamera.cs:1823` executes. `:1878` and `:1934` require settings that are off. |
| The octree query allocates per frame | **False** — allocation-free | Caller's `List` reused, `Plane[]` passed by `ref`, `CameraPlanes` a reused static (`HxVolumetricCamera.cs:1426`). |
| Per-frame LINQ / `GetComponent` / `Camera.main` / string building | **None found** | Checked specifically across all Scripts files. |
| `CreateTempTextures` churns render targets | **False** — correctly guarded | Only reallocates when null or the size changed (`:1176-1363`). |
| The blue-noise dither is sampled per raymarch step | **False** — once per pixel | `HxVolumetricDirectionalLight.shader:282`, outside the loop at `:308`. |
| `normalize(tolight)` in the spot light is wasteful | **False** — required | `HenyeyPhase` needs a true cosine; no cheaper form. `HxVolumetricSpotLight.shader:549`. |
| `exp(-extinction)` per step is avoidable | **False** — inherent to the integration | One MUFU instruction on modern hardware. |
| The shader variant count is an explosion | **False** — modest in practice | Raw `shader_feature` counts look alarming (up to 128 combinations), but `HxVolumetricShadersUsed.BuildShaders()` filters and de-duplicates. |
| `ApplyDirect`'s `.rg` decode is wrong | **False** — correct | The buffer is written with `EncodeFloatRG` at `HxVolumetricDownscaleDepth.shader:158, 190, 259`. The `.r`-only reader is the dead path (1.8). |
| `HxShadowCasterFix` draws real geometry every frame | **Cheap** — degenerate by design | All vertices collapse to `float4(0,0,0,0)` and the fragment discards (`HxShadowCasterFix.shader:28, 34`). Three degenerate draw calls per frame. |
| `Scripts/XRUtil.cs` costs anything | **No** | `isPresent()` is a hardcoded `return false` (`:19`). |
| `Scripts/HxDummyLight.cs` costs anything | **No** | Empty `Update()`. |

---

## Section 8 — Corrections log

Errors made during this review, recorded so they do not propagate into the work.

1. **Blur kernel weights.** An earlier draft quoted the 1D factor as
   `{0.1211, 0.2393, 0.3518, 0.2393, 0.1211}`. That is wrong — those values do not even sum to
   1. The correct factorisation of the shipped 5×5 kernel is
   `{0.0766, 0.2440, 0.3588, 0.2440, 0.0766}`. See 3.1. **Use the values in 3.1.**
2. **Proposed blur tap offsets.** An earlier draft suggested offsets of `0, ±1.3846, ±3.2308`
   texels using a linear-sampling trick. That requires specific weight ratios that this kernel
   does not have. The correct implementation is five taps at `-2, -1, 0, +1, +2` per axis with
   weights `{k0, k1, k2, k1, k0}`. See 3.1.
3. **"Up to 50 matrix multiplies"** for the volume loop — it is 10. See Section 7.
4. **"4 blur executions per frame"** — it is 1 at shipped settings. See Section 7.
5. **Cause of the per-frame sort allocation** — it is the internal comparer wrapper inside
   `List<T>.Sort(Comparison<T>)`, not the delegate. See 4.6.
6. **`GetVolumeDensity` loop bound** was attributed to a hardcoded 50 in the shader; the
   `SHADER_TARGET` guard selects 10. See 0.1 and Section 7.

---

## Section 9 — Suggested order of work

Measure a baseline first. Without a Profiler and Frame Debugger capture on the actual scene,
the ordering below is inference, not evidence.

**Tier 1 — self-contained shader fixes, largest expected return**
1. Split the depth-aware blur into two 1D passes (3.1). Exact, no visual change.
2. Scale the directional light's second march loop to the distance it covers (3.2).
3. Select one shadow cascade instead of transforming through four (3.3).
4. Hoist the transparency slice-position `pow` out of the per-slice calls (3.4).
5. Pass `DensityMap` by `in` and mark `LoadSliceData` `inline` (3.5).

**Tier 2 — CPU, low risk**
6. Dirty-flag `TryShrink`; drop it from `Remove` (4.1, 4.3).
7. Remove directly from the known node in `Move` (4.2).
8. Drop the `|| true` in the particle update (1.5).
9. Cache the volume comparer; skip the sort below two volumes (4.6).
10. Guard keyword toggles, cache the property ID, cache `graphicsDeviceType` (4.8, 4.9, 4.10).

**Tier 3 — bugs worth fixing regardless**
11. Nine-volume sentinel (1.1).
12. Static density octree (1.2).
13. Inverted pre-cull subscription (1.3) — matters only in multi-camera scenes.
14. `myProjector.material` caching (4.12).

**Tier 4 — cleanup, no behaviour change**
15. Delete the dead code in Section 2.
16. Move unused assets out of `Resources` (5.2).
17. Consider `ARGB32` for slice textures (5.1) — verify visually.

**Tier 5 — structural, only if the plugin is going to be maintained long-term**
18. Section 6 items.

**Not scheduled, but the most valuable new feature:** soft-edged fog volumes (6.7).
