# Zeepkist Performance DXR Spike v0.4.0 — implementation summary

## Scope

`ZeepCentraal.ZeepkistPerformance.DxrSpike` is an experimental Unity 2021 Built-in Render Pipeline DXR renderer. Main Performance Mod remains a soft dependency. ZeepSDK 2.6.1 supplies its only settings UI/store.

ZeepSDK tab registration runs during plugin `Start`, after BepInEx assigns `PluginInfo.Instance`; settings UI failures remain isolated from runtime startup.

DXR requires 64-bit Windows, Direct3D 12, `SystemInfo.supportsRayTracing`, one active deferred player camera, supported gameplay state, and `-force-d3d12`. Unsupported states allocate no DXR session resources and preserve vanilla rendering.

Hardware ray tracing can improve off-screen reflection correctness and add diffuse indirect lighting. It is not assumed faster than raster shadows, cubemap probes, or Hx volumetrics. Live-game GPU profiling remains required.

Version 0.4.0 adds a clean-room RTXGI-style DDGI implementation. It includes no NVIDIA RTXGI SDK or `RTXGI-DDGI-URP` source or binaries.

## Active-camera contract

- Static `Camera.onPreCull`, `Camera.onPreRender`, and `Camera.onPostRender` callbacks own frame setup and restoration.
- Active `FlyingCameraScript.GetTheCamera()` wins before `GameMaster.isPhotoMode` or `PlayerManager.cameraPlayer1` catches up. Otherwise active player-one camera is authoritative; player-two through player-four remain split-screen gates.
- Preview, reflection, render-texture, secondary-display, inactive, non-game, and non-deferred cameras are rejected.
- Camera switches detach old command buffers, reset histories, and start urgent camera-centred staging. Old structure remains alive but reflections stay suspended until replacement structure is ready.
- Geometry build center and frustum come from captured `cameraToWorldMatrix`/`cullingMatrix`, not `Camera.transform`; same-camera view jumps also force urgent staging.
- Each accepted pre-render callback binds explicit camera origin and camera-to-world matrices into ray-generation, resolve, and composite shaders. Unity implicit camera globals no longer own moving-camera state.
- Reflection incident vector is derived from reconstructed visible surface to active camera. Secondary rays start at visible surface plus normal offset.

## Geometry and reflection visibility

- One camera-centred, double-buffered acceleration structure serves reflections, shadows, volumetrics, and DDGI.
- Static opaque/cutout level geometry, selected mesh dynamics, skinned meshes, local or spectated racer, and capped remote racers use capture-only renderer proxies with custom DXR material passes.
- Active DXR instances always use full `0xff` instance mask. Reflection `TraceRay` also uses `0xff`; source renderer layers and Unity reflection-probe culling masks are ignored.
- Proxy GameObjects use neutral layer 0 and do not rasterize, cast raster shadows, receive light probes, or sample reflection probes.
- Racer subject signature tracks flying-camera mode, selected ghost, live/ragdoll representation, vehicle/death state, and hierarchy revision. Setup, target, and death hooks trigger rebuilds.
- Selected racer proxies live under an independent always-active root. Semantic root inactivity is ignored while disabled renderers and inactive child variants remain filtered.
- Local death/finish capture includes soapbox plus detached active ragdoll. Spectator capture selects active ghost or cameraman representation.
- Soapbox proxy uses `BulldozerTransparenter.regularMaterials`. Other selected-racer fade/blend materials become opaque approximations while cutouts retain alpha testing.
- Inactive/destroyed sources receive zero instance mask as lifecycle removal.
- True alpha blending, particles, trails, line renderers, UI, decals, and procedural VFX remain excluded.

## Exclusive reflection ownership

- Enabling operational DXR reflections snapshots and disables every loaded scene `ReflectionProbe`, including SkyboxManager scripted/static and realtime probes.
- Known vanilla scripted render call sites are suppressed while their probe is owned.
- Main Performance Mod reflection scheduling and racer capture proxies are suspended through reference-counted `ReflectionSuppressionApi` lease.
- Legacy `Replace Realtime Probe` key remains hidden for settings compatibility and normalizes to `true`; exclusive probe replacement cannot be disabled.
- Skybox cubemap generation remains active only as environment miss texture for DXR rays.
- `RenderSettings.reflectionIntensity` is captured and forced to zero only around accepted gameplay camera render, then restored exactly by post-render, watchdog, fault, scene, option, and unload paths.
- Disable, unsupported transition, scene unload, fault, or plugin unload restores exact probe GameObject/component state, mode, refresh mode, time slicing, transform, scale, and culling mask.

## Reflections

- Perfect-specular, single-bounce rays run above configured smoothness threshold and maximum distance.
- Hits use approximate mapped albedo, metallic, smoothness, and emission. Misses sample current Zeepkist sky cubemap.
- Scaled ARGBHalf output and metadata are depth/normal-aware upscaled and composited with deferred specular/Fresnel response.

## RTXGI-style DDGI

- Optional diffuse GI reuses the shared acceleration structure and current sky cubemap.
- A camera-centred, world-grid-snapped `16 x 8 x 16` default probe volume traces 64 rays for each of 256 probe updates per frame.
- Closest-hit shading includes emissive surfaces, directional sun, and capped point/spot lights with DXR visibility rays. Misses sample the current sky.
- Eight-by-eight octahedral irradiance and distance-moment texels per probe accumulate temporally in double-buffered texture arrays.
- Deferred composite samples eight neighbouring probes with trilinear, normal-wrap, and Chebyshev visibility weights. Normal and view bias reduce self-occlusion and leaks.
- Toroidal scrolling preserves overlapping history when the snapped volume moves. Newly exposed slabs are invalidated; jumps exceeding an axis extent reset the volume.
- GI remains hidden until the first complete probe sweep. Optional ambient replacement then snapshots and suppresses Built-in ambient lighting only during accepted camera rendering, restoring exact state after render, failure, disable, scene change, or unload.
- GI defaults off. Current limits: one uniform volume, no probe relocation/classification, no transparent or procedural geometry, and approximate captured material response.

## Shadows and complete supported Hx replacement

- Optional surface shadows trace directional sun plus capped eligible point/spot lights. Selected raster shadow maps are suppressed only around active camera rendering and restored after render/watchdog paths.
- Optional volumetrics mirror supported Hx camera/light/settings data, then replace Hx camera effects, light callbacks, buffers, octree participation, and image effects after first valid DXR frame.
- Custom shaders implement directional and local-light scattering, occluded sun/moon/celestial godrays, Beer-Lambert extinction, Henyey-Greenstein phase, height fog, animated noise, tint, falloff/cookies, temporal accumulation, and bilateral resolve.
- Unsupported Hx contributors trigger atomic Hx fallback; reflection and surface-shadow DXR effects remain independent.

## Resource ownership

- Geometry rebuilds run under four-millisecond preparation budget. Active structure remains rendered until staging structure completes and swaps atomically.
- Dynamic transforms/skinning synchronize before queued acceleration-structure update and ray dispatch. No CPU `BakeMesh` fallback exists.
- Camera/resolution/scale/scene/membership changes invalidate relevant histories and recreate owned targets.
- Teardown order stops dispatch, restores ambient/environment/probes/shadows/Hx state, detaches command buffers, then releases acceleration structures, independent proxy roots, materials, textures, buffers, and AssetBundle.

## Validation boundary

Managed unit tests cover capability/options, camera freshness/orientation policy, geometry selection/masks, light/Hx state, histories, ownership, and schedulers. Unity batch build verifies current shader import and Windows AssetBundle creation. Only live DXR hardware testing can confirm visual origin, racer visibility, driver compatibility, GPU time, VRAM, and repeated-scene cleanup.
