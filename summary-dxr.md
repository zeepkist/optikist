# Zeepkist Performance DXR Spike v0.3.1 — implementation summary

## Scope

`ZeepCentraal.ZeepkistPerformance.DxrSpike` is an experimental Unity 2021 Built-in Render Pipeline DXR renderer. Main Performance Mod remains a soft dependency. ZeepSDK 2.6.1 supplies its only settings UI/store.

DXR requires 64-bit Windows, Direct3D 12, `SystemInfo.supportsRayTracing`, one active deferred player camera, supported gameplay state, and `-force-d3d12`. Unsupported states allocate no DXR session resources and preserve vanilla rendering.

Hardware ray tracing can improve off-screen reflection correctness. It is not assumed faster than raster shadows, cubemap probes, or Hx volumetrics. Live-game GPU profiling remains required.

## Active-camera contract

- `PlayerManager.cameraPlayer1` through `cameraPlayer4` determine active camera and split-screen gate.
- `DxrCameraHook.OnPreRender` captures matrices, position, projection orientation, resolution, and frame from exact camera about to render.
- Callback camera must still equal sole active PlayerManager camera. Camera switches immediately clear old command buffers, restore temporary shadow/Hx ownership, invalidate history, and attach renderer to replacement camera on next runtime tick.
- GPU projection uses camera target/`forceIntoRenderTexture` state. Shared UV-to-clip transforms drive depth reconstruction and temporal reprojection.
- Reflection incident vector is derived from reconstructed visible surface to captured camera origin. Rays start at visible surface offset along G-buffer normal.

## Geometry and reflection visibility

- One camera-centred, double-buffered acceleration structure serves reflections, shadows, and volumetrics.
- Static opaque/cutout level geometry, selected mesh dynamics, skinned meshes, local or spectated racer, and capped remote racers use capture-only renderer proxies with custom DXR material passes.
- Active DXR instances always use full `0xff` instance mask. Reflection `TraceRay` also uses `0xff`; source renderer layers and Unity reflection-probe culling masks are ignored.
- Proxy GameObjects use neutral layer 0 and do not rasterize, cast raster shadows, receive light probes, or sample reflection probes.
- Selected racer renderers remain eligible when first-person/bumper raster code disables them. Soapbox proxy uses `BulldozerTransparenter.regularMaterials` instead of transparent camera material.
- Inactive/destroyed sources receive zero instance mask only as lifecycle removal, not content filtering.
- True alpha blending, particles, trails, line renderers, UI, decals, and procedural VFX remain excluded.

## Exclusive reflection ownership

- Enabling operational DXR reflections snapshots and disables every loaded scene `ReflectionProbe`, including SkyboxManager scripted/static and realtime probes.
- Known vanilla scripted render call sites are suppressed while their probe is owned.
- Main Performance Mod reflection scheduling and racer capture proxies are suspended through reference-counted `ReflectionSuppressionApi` lease.
- Legacy `Replace Realtime Probe` key remains hidden for settings compatibility and normalizes to `true`; exclusive probe replacement cannot be disabled.
- Skybox cubemap generation remains active only as environment miss texture for DXR rays.
- Disable, unsupported transition, scene unload, fault, or plugin unload restores exact probe GameObject/component state, mode, refresh mode, time slicing, transform, scale, and culling mask.

## Reflections

- Perfect-specular, single-bounce rays run above configured smoothness threshold and maximum distance.
- Hits use approximate mapped albedo, metallic, smoothness, and emission. Misses sample current Zeepkist sky cubemap.
- Scaled ARGBHalf output and metadata are depth/normal-aware upscaled and composited with deferred specular/Fresnel response.

## Shadows and complete supported Hx replacement

- Optional surface shadows trace directional sun plus capped eligible point/spot lights. Selected raster shadow maps are suppressed only around active camera rendering and restored after render/watchdog paths.
- Optional volumetrics mirror supported Hx camera/light/settings data, then replace Hx camera effects, light callbacks, buffers, octree participation, and image effects after first valid DXR frame.
- Custom shaders implement directional and local-light scattering, occluded sun/moon/celestial godrays, Beer-Lambert extinction, Henyey-Greenstein phase, height fog, animated noise, tint, falloff/cookies, temporal accumulation, and bilateral resolve.
- Unsupported Hx contributors trigger atomic Hx fallback; reflection and surface-shadow DXR effects remain independent.

## Resource ownership

- Geometry rebuilds run under four-millisecond preparation budget. Active structure remains rendered until staging structure completes and swaps atomically.
- Dynamic transforms/skinning synchronize before queued acceleration-structure update and ray dispatch. No CPU `BakeMesh` fallback exists.
- Camera/resolution/scale/scene/membership changes invalidate relevant histories and recreate owned targets.
- Teardown order stops dispatch, restores probes/shadows/Hx state, detaches command buffers and hook, then releases acceleration structures, proxies, materials, textures, buffers, and AssetBundle.

## Validation boundary

Managed unit tests cover capability/options, camera freshness/orientation policy, geometry selection/masks, light/Hx state, histories, ownership, and schedulers. Unity batch build verifies current shader import and Windows AssetBundle creation. Only live DXR hardware testing can confirm visual origin, racer visibility, driver compatibility, GPU time, VRAM, and repeated-scene cleanup.
