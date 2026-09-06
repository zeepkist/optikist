using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

[StructLayout(LayoutKind.Sequential)]
internal struct DxrGpuShadowLight
{
    public const int Stride = 5 * 16;

    public Vector4 PositionRange;
    public Vector4 DirectionCone;
    public Vector4 Color;
    public Vector4 Parameters;
    public Vector4 Cookie;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DxrGpuGiLight
{
    public const int Stride = 4 * 16;

    public Vector4 PositionRange;
    public Vector4 DirectionCone;
    public Vector4 Color;
    public Vector4 Parameters;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DxrGpuVolumeLight
{
    public const int Stride = 12 * 16;

    public Vector4 PositionRange;
    public Vector4 DirectionCone;
    public Vector4 ColorStrength;
    public Vector4 Scattering;
    public Vector4 Noise;
    public Vector4 Fog;
    public Vector4 Flags;
    public Vector4 Tint;
    public Vector4 TintEdge;
    public Vector4 Extra;
    public Vector4 NoiseScale;
    public Vector4 NoiseOffset;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DxrGpuAtmosphere
{
    public const int Stride = 15 * 16;

    public Vector4 Global;
    public Vector4 Height;
    public Vector4 AmbientSky;
    public Vector4 AmbientEquator;
    public Vector4 AmbientGround;
    public Vector4 NoiseScale;
    public Vector4 NoiseOffset;
    public Vector4 Temporal;
    public Vector4 Resolve;
    public Vector4 Extinction;
    public Vector4 Tint;
    public Vector4 TintEdge;
    public Vector4 TintParameters;
    public Vector4 Celestial;
    public Vector4 Blur;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DxrGpuDirectionalLight
{
    public const int Stride = 13 * 16;

    public Vector4 SurfaceDirection;
    public Vector4 SurfaceColor;
    public Vector4 VolumeDirection;
    public Vector4 VolumeColor;
    public Vector4 Scattering;
    public Vector4 Noise;
    public Vector4 Fog;
    public Vector4 Flags;
    public Vector4 Tint;
    public Vector4 TintEdge;
    public Vector4 Extra;
    public Vector4 NoiseScale;
    public Vector4 NoiseOffset;
}

internal sealed class DxrLightFrame
{
    public const int MaximumShadowLights = 16;
    public const int MaximumVolumetricLights = 32;
    public const int MaximumGiLights = 16;

    public readonly Light[] ShadowLights = new Light[MaximumShadowLights];
    public readonly DxrGpuShadowLight[] ShadowData = new DxrGpuShadowLight[MaximumShadowLights];
    public readonly DxrGpuVolumeLight[] VolumeData = new DxrGpuVolumeLight[MaximumVolumetricLights];
    public readonly Texture?[] ShadowCookies = new Texture?[MaximumShadowLights];
    public readonly Texture?[] VolumeCookies = new Texture?[MaximumVolumetricLights];
    public readonly Texture?[] VolumeFalloffs = new Texture?[MaximumVolumetricLights];
    public readonly Texture3D?[] VolumeNoiseTextures = new Texture3D?[MaximumVolumetricLights];
    public readonly int[] VolumeLightIds = new int[MaximumVolumetricLights];
    public readonly DxrGpuAtmosphere[] AtmosphereData = new DxrGpuAtmosphere[1];
    public readonly DxrGpuDirectionalLight[] DirectionalData = new DxrGpuDirectionalLight[1];
    public readonly DxrGpuGiLight[] GiData = new DxrGpuGiLight[MaximumGiLights];

    public Light? Sun;
    public int ShadowLightCount;
    public int VolumeLightCount;
    public int GiLightCount;
    public bool GiHasSun;
    public Vector4 GiSunDirection;
    public Vector4 GiSunColor;
    public Vector4 SunDirection;
    public Vector4 SunColor;
    public Vector4 VolumeSunDirection;
    public Vector4 VolumeSunColor;
    public float ShadowMaxDistance;
    public Vector4 VolumeGlobal;
    public Vector4 VolumeHeight;
    public Vector4 VolumeAmbient;
    public Vector4 VolumeAmbientSky;
    public Vector4 VolumeAmbientEquator;
    public Vector4 VolumeAmbientGround;
    public Vector4 VolumeNoiseScale;
    public Vector4 VolumeNoiseOffset;
    public Vector4 VolumeTemporal;
    public Vector4 VolumeResolve;
    public Vector4 VolumeBlur;
    public Vector4 VolumeExtinction;
    public Vector4 VolumeTint;
    public Vector4 VolumeTintEdge;
    public Vector4 VolumeTintParameters;
    public Vector4 VolumeCelestial;
    public DxrCelestialKind VolumeCelestialKind;
    public Texture3D? VolumeNoiseTexture;
    public Texture3D? VolumeDirectionalNoiseTexture;
    public DxrHxFallbackReason HxFallbackReason;
    public HxVolumetricCamera? HxCamera;
    public bool VolumeEnabled;
    public int StateHash;

    public void Clear()
    {
        Sun = null;
        ShadowLightCount = 0;
        VolumeLightCount = 0;
        GiLightCount = 0;
        GiHasSun = false;
        VolumeEnabled = false;
        HxCamera = null;
        HxFallbackReason = DxrHxFallbackReason.None;
        VolumeNoiseTexture = null;
        VolumeDirectionalNoiseTexture = null;
        StateHash = 17;
        ShadowMaxDistance = 500f;
        SunDirection = Vector4.zero;
        SunColor = Vector4.zero;
        VolumeSunDirection = Vector4.zero;
        VolumeSunColor = Vector4.zero;
        GiSunDirection = Vector4.zero;
        GiSunColor = Vector4.zero;
        VolumeGlobal = Vector4.zero;
        VolumeHeight = Vector4.zero;
        VolumeAmbient = Vector4.zero;
        VolumeAmbientSky = Vector4.zero;
        VolumeAmbientEquator = Vector4.zero;
        VolumeAmbientGround = Vector4.zero;
        VolumeNoiseScale = Vector4.zero;
        VolumeNoiseOffset = Vector4.zero;
        VolumeTemporal = Vector4.zero;
        VolumeResolve = Vector4.zero;
        VolumeBlur = Vector4.zero;
        VolumeExtinction = Vector4.zero;
        VolumeTint = Vector4.zero;
        VolumeTintEdge = Vector4.zero;
        VolumeTintParameters = Vector4.zero;
        VolumeCelestial = Vector4.zero;
        VolumeCelestialKind = DxrCelestialKind.None;
        DirectionalData[0] = default;
        for (int index = 0; index < MaximumShadowLights; index++)
            ShadowCookies[index] = null;
        for (int index = 0; index < MaximumVolumetricLights; index++)
        {
            VolumeCookies[index] = null;
            VolumeFalloffs[index] = null;
            VolumeNoiseTextures[index] = null;
        }
    }
}

internal sealed class DxrLightCollector
{
    private readonly List<LightCandidate> _shadowCandidates = new List<LightCandidate>(256);
    private readonly List<LightCandidate> _giCandidates = new List<LightCandidate>(256);
    private readonly List<VolumeCandidate> _volumeCandidates = new List<VolumeCandidate>(128);
    private readonly HashSet<int> _previousShadowWinners = new HashSet<int>();
    private readonly HashSet<int> _previousGiWinners = new HashSet<int>();
    private readonly HashSet<int> _previousVolumeWinners = new HashSet<int>();
    private readonly Dictionary<int, NoiseMotion> _noiseMotion = new Dictionary<int, NoiseMotion>();
    private readonly Plane[] _planes = new Plane[6];
    private readonly DxrLightFrame _frame = new DxrLightFrame();
    private readonly Texture? _defaultFalloff = Resources.Load<Texture>("HxFallOff");
    private readonly Texture? _defaultSpotCookie = Resources.Load<Texture>("LightSoftCookie");
    private Light[] _sceneLights = Array.Empty<Light>();

    public void RefreshSceneLights() => _sceneLights = Resources.FindObjectsOfTypeAll<Light>();

    public DxrLightFrame Collect(
        Camera camera,
        DxrOptions options,
        DxrHxTakeover? takeover,
        DxrHxFallbackReason fallbackReason)
    {
        _frame.Clear();
        _frame.HxFallbackReason = fallbackReason;
        GeometryUtility.CalculateFrustumPlanes(camera, _planes);
        CollectGlobalIllumination(camera, options);
        CollectShadows(camera, options);
        CollectVolumetrics(camera, options, takeover, fallbackReason);
        _frame.AtmosphereData[0] = new DxrGpuAtmosphere
        {
            Global = _frame.VolumeGlobal,
            Height = _frame.VolumeHeight,
            AmbientSky = _frame.VolumeAmbientSky,
            AmbientEquator = _frame.VolumeAmbientEquator,
            AmbientGround = _frame.VolumeAmbientGround,
            NoiseScale = _frame.VolumeNoiseScale,
            NoiseOffset = _frame.VolumeNoiseOffset,
            Temporal = _frame.VolumeTemporal,
            Resolve = _frame.VolumeResolve,
            Extinction = _frame.VolumeExtinction,
            Tint = _frame.VolumeTint,
            TintEdge = _frame.VolumeTintEdge,
            TintParameters = _frame.VolumeTintParameters,
            Celestial = _frame.VolumeCelestial,
            Blur = _frame.VolumeBlur,
        };
        DxrGpuDirectionalLight directional = _frame.DirectionalData[0];
        directional.SurfaceDirection = _frame.SunDirection;
        directional.SurfaceColor = _frame.SunColor;
        directional.VolumeDirection = _frame.VolumeSunDirection;
        directional.VolumeColor = _frame.VolumeSunColor;
        _frame.DirectionalData[0] = directional;
        _frame.StateHash = CalculateStateHash(_frame);
        return _frame;
    }

    private void CollectGlobalIllumination(Camera camera, DxrOptions options)
    {
        if (!options.EnableDxrGlobalIllumination && !options.EnableReflections)
        {
            _previousGiWinners.Clear();
            return;
        }

        SkyboxManager manager = SkyboxManager.Current;
        Light? sun = manager == null ? null : manager.sun;
        if (IsGiLightEligible(sun, camera, true))
        {
            _frame.GiHasSun = true;
            _frame.GiSunDirection = ToVector(-sun!.transform.forward, 0f);
            Color color = Linear(sun.color) * sun.intensity;
            _frame.GiSunColor = ColorVector(color, 0f);
        }

        _giCandidates.Clear();
        int sharedLightLimit = Math.Max(options.EnableDxrGlobalIllumination ? options.MaxGiLocalLights : 0, options.EnableReflections ? 8 : 0);
        if (sharedLightLimit == 0)
        {
            _previousGiWinners.Clear();
            return;
        }

        float halfX = (options.GiProbeCountX - 1) * options.GiProbeSpacing * 0.5f;
        float halfY = (options.GiProbeCountY - 1) * options.GiProbeSpacing * 0.5f;
        float halfZ = (options.GiProbeCountZ - 1) * options.GiProbeSpacing * 0.5f;
        float volumeRadiusSquared = options.EnableDxrGlobalIllumination
            ? (halfX * halfX) + (halfY * halfY) + (halfZ * halfZ) : 0f;
        if (options.EnableReflections)
            volumeRadiusSquared = Math.Max(volumeRadiusSquared, options.GeometryRadius * options.GeometryRadius);
        Vector3 cameraPosition = camera.transform.position;
        for (int index = 0; index < _sceneLights.Length; index++)
        {
            Light light = _sceneLights[index];
            if (!IsGiLightEligible(light, camera, false))
                continue;
            float distanceSquared = DistanceToLightVolumeSquared(light, cameraPosition);
            if (distanceSquared > volumeRadiusSquared)
                continue;
            float score = light.intensity * light.range * light.range / Math.Max(1f, distanceSquared);
            if (_previousGiWinners.Contains(light.GetInstanceID()))
                score *= 1.15f;
            _giCandidates.Add(new LightCandidate(light, score));
        }

        _giCandidates.Sort(CompareLights);
        _previousGiWinners.Clear();
        int count = Math.Min(sharedLightLimit, _giCandidates.Count);
        for (int index = 0; index < count; index++)
        {
            Light light = _giCandidates[index].Light;
            _previousGiWinners.Add(light.GetInstanceID());
            Vector3 direction = light.transform.forward;
            float outerCos = light.type == LightType.Spot
                ? Mathf.Cos(light.spotAngle * 0.5f * Mathf.Deg2Rad)
                : -1f;
            float innerCos = light.type == LightType.Spot
                ? Mathf.Cos(light.innerSpotAngle * 0.5f * Mathf.Deg2Rad)
                : -1f;
            Color color = Linear(light.color) * light.intensity;
            _frame.GiData[index] = new DxrGpuGiLight
            {
                PositionRange = ToVector(light.transform.position, light.range),
                DirectionCone = ToVector(direction, outerCos),
                Color = ColorVector(color, 0f),
                Parameters = new Vector4(innerCos, light.type == LightType.Spot ? 1f : 0f, 0f, 0f),
            };
        }
        _frame.GiLightCount = count;
    }

    private void CollectShadows(Camera camera, DxrOptions options)
    {
        SkyboxManager manager = SkyboxManager.Current;
        PlayerManager playerManager = PlayerManager.Instance;
        if (playerManager != null && playerManager.instellingen != null)
        {
            _frame.ShadowMaxDistance = Mathf.Max(1f, playerManager.instellingen.Settings.shadow_render_distance);
            if (playerManager.instellingen.Settings.shadow_quality == ShadowQuality.Disable ||
                QualitySettings.shadows == ShadowQuality.Disable)
            {
                _previousShadowWinners.Clear();
                return;
            }
        }
        Light? sun = manager == null ? null : manager.sun;
        if (options.EnableDxrSunShadows && sun != null && IsShadowLightEligible(sun, camera, true))
        {
            _frame.Sun = sun;
            _frame.SunDirection = new Vector4(-sun.transform.forward.x, -sun.transform.forward.y, -sun.transform.forward.z, sun.shadows == LightShadows.Soft ? 0.25f : 0f);
            Color color = Linear(sun.color) * sun.intensity;
            _frame.SunColor = new Vector4(color.r, color.g, color.b, sun.shadowStrength);
        }

        _shadowCandidates.Clear();
        if (!options.EnableDxrLocalShadows || options.MaxLocalShadowLights == 0)
        {
            _previousShadowWinners.Clear();
            return;
        }

        Vector3 cameraPosition = camera.transform.position;
        for (int index = 0; index < _sceneLights.Length; index++)
        {
            Light light = _sceneLights[index];
            if (!IsShadowLightEligible(light, camera, false))
                continue;
            float distanceSquared = DistanceToLightVolumeSquared(light, cameraPosition);
            float score = light.intensity * light.range * light.range / Math.Max(1f, distanceSquared);
            if (_previousShadowWinners.Contains(light.GetInstanceID()))
                score *= 1.15f;
            _shadowCandidates.Add(new LightCandidate(light, score));
        }

        _shadowCandidates.Sort(CompareLights);
        _previousShadowWinners.Clear();
        int count = Math.Min(options.MaxLocalShadowLights, _shadowCandidates.Count);
        for (int index = 0; index < count; index++)
        {
            Light light = _shadowCandidates[index].Light;
            _frame.ShadowLights[index] = light;
            _previousShadowWinners.Add(light.GetInstanceID());
            Vector3 direction = light.transform.forward;
            float spotCos = light.type == LightType.Spot
                ? Mathf.Cos(light.spotAngle * 0.5f * Mathf.Deg2Rad)
                : -1f;
            Color color = Linear(light.color) * light.intensity;
            Vector4 positionRange = new Vector4(
                light.transform.position.x,
                light.transform.position.y,
                light.transform.position.z,
                light.range);
            Vector4 directionCone = new Vector4(direction.x, direction.y, direction.z, spotCos);
            Vector4 lightColor = new Vector4(color.r, color.g, color.b, 0f);
            Vector4 parameters = new Vector4(
                light.shadowStrength,
                light.shadows == LightShadows.Soft ? 0.05f : 0f,
                light.type == LightType.Spot ? 1f : 0f,
                light.type == LightType.Spot
                    ? Mathf.Cos(light.innerSpotAngle * 0.5f * Mathf.Deg2Rad)
                    : -1f);
            _frame.ShadowData[index] = new DxrGpuShadowLight
            {
                PositionRange = positionRange,
                DirectionCone = directionCone,
                Color = lightColor,
                Parameters = parameters,
                Cookie = new Vector4(light.cookie != null ? 1f : 0f, light.cookieSize, 0f, index),
            };
            _frame.ShadowCookies[index] = light.cookie;
        }
        _frame.ShadowLightCount = count;
    }

    private void CollectVolumetrics(
        Camera camera,
        DxrOptions options,
        DxrHxTakeover? takeover,
        DxrHxFallbackReason fallbackReason)
    {
        if (!options.EnableDxrVolumetricLighting || fallbackReason != DxrHxFallbackReason.None || takeover == null)
        {
            _previousVolumeWinners.Clear();
            return;
        }

        PlayerManager playerManager = PlayerManager.Instance;
        SkyboxManager skybox = SkyboxManager.Current;
        HxVolumetricCamera? hxCamera = takeover.ActiveCamera;
        if (playerManager == null || playerManager.instellingen == null ||
            !playerManager.instellingen.Settings.graphics_volumetric_light ||
            skybox == null || skybox.simulateLofi || hxCamera == null)
        {
            _previousVolumeWinners.Clear();
            return;
        }

        _frame.HxCamera = hxCamera;
        _frame.VolumeEnabled = true;
        PopulateAtmosphere(camera, skybox, hxCamera);
        PopulateDirectional(playerManager, skybox, hxCamera, takeover);

        _volumeCandidates.Clear();
        if (options.MaxVolumetricLocalLights != 0)
        {
            Vector3 cameraPosition = camera.transform.position;
            IReadOnlyList<HxVolumetricLight> lights = takeover.Lights;
            for (int index = 0; index < lights.Count; index++)
            {
                HxVolumetricLight hx = lights[index];
                if (hx == null || !IsVolumetricLightEnabled(hx, takeover, playerManager.instellingen.Settings) ||
                    !hx.gameObject.activeInHierarchy ||
                    ReferenceEquals(hx, skybox.volumeLight))
                {
                    continue;
                }
                Light light = hx.GetComponent<Light>();
                if (light == null || !light.enabled || (light.type != LightType.Point && light.type != LightType.Spot))
                    continue;
                if (!GeometryUtility.TestPlanesAABB(_planes, InfluenceBounds(light)))
                    continue;
                float distanceSquared = DistanceToLightVolumeSquared(light, cameraPosition);
                float score = light.intensity * light.range * light.range / Math.Max(1f, distanceSquared);
                if (_previousVolumeWinners.Contains(light.GetInstanceID()))
                    score *= 1.15f;
                _volumeCandidates.Add(new VolumeCandidate(hx, light, score));
            }
        }

        _volumeCandidates.Sort(CompareVolumes);
        _previousVolumeWinners.Clear();
        int count = Math.Min(options.MaxVolumetricLocalLights, _volumeCandidates.Count);
        for (int index = 0; index < count; index++)
        {
            VolumeCandidate candidate = _volumeCandidates[index];
            PopulateVolumeLight(
                index,
                candidate.Hx,
                candidate.Light,
                hxCamera,
                playerManager.instellingen.Settings,
                takeover);
            _previousVolumeWinners.Add(candidate.Light.GetInstanceID());
        }
        _frame.VolumeLightCount = count;
    }

    private void PopulateAtmosphere(Camera camera, SkyboxManager skybox, HxVolumetricCamera hx)
    {
        _frame.VolumeGlobal = new Vector4(
            Mathf.Max(0f, hx.Density),
            Mathf.Clamp(hx.MieScattering, 0f, 0.995f),
            Mathf.Max(0f, hx.Extinction),
            Math.Max(1f, hx.MaxDirectionalRayDistance));
        _frame.VolumeHeight = new Vector4(
            hx.FogHeight,
            Math.Max(0.001f, hx.FogTransitionSize),
            Mathf.Clamp01(hx.AboveFogPercent),
            hx.FogHeightEnabled ? 1f : 0f);

        Color sky;
        Color equator;
        Color ground;
        if (hx.Ambient == HxVolumetricCamera.HxAmbientMode.UseRenderSettings)
        {
            sky = RenderSettings.ambientSkyColor;
            equator = RenderSettings.ambientEquatorColor;
            ground = RenderSettings.ambientGroundColor;
            if (RenderSettings.ambientMode == UnityEngine.Rendering.AmbientMode.Flat)
                sky = equator = ground = RenderSettings.ambientLight;
        }
        else if (hx.Ambient == HxVolumetricCamera.HxAmbientMode.Color)
        {
            sky = equator = ground = hx.AmbientSky;
        }
        else
        {
            sky = hx.AmbientSky;
            equator = hx.AmbientEquator;
            ground = hx.AmbientGround;
        }

        float ambientStrength = Mathf.Max(0f, hx.AmbientLightingStrength * hx.AmbientIntensity);
        _frame.VolumeAmbientSky = ColorVector(Linear(sky) * ambientStrength, (float)hx.Ambient);
        _frame.VolumeAmbientEquator = ColorVector(Linear(equator) * ambientStrength, 0f);
        _frame.VolumeAmbientGround = ColorVector(Linear(ground) * ambientStrength, 0f);
        _frame.VolumeAmbient = _frame.VolumeAmbientSky;
        _frame.VolumeNoiseScale = ToVector(hx.NoiseScale, hx.NoiseEnabled ? 1f : 0f);
        _frame.VolumeNoiseOffset = ToVector(
            AdvanceNoise(hx.GetInstanceID(), hx.Offset, hx.NoiseVelocity),
            Mathf.Max(0f, hx.NoiseContrast));
        _frame.VolumeNoiseTexture = hx.NoiseTexture3D;
        _frame.VolumeTemporal = new Vector4(
            Mathf.Clamp01(hx.DitherSpeed),
            Mathf.Clamp01(hx.LuminanceFeedback),
            Mathf.Clamp01(hx.MaxFeedback),
            hx.TemporalSampling ? 1f : 0f);
        _frame.VolumeResolve = new Vector4(
            Mathf.Max(0, hx.blurCount),
            Mathf.Max(0, hx.UpSampledblurCount),
            Mathf.Max(0.0001f, hx.DepthThreshold),
            hx.GaussianWeights ? 1f : 0f);
        _frame.VolumeBlur = new Vector4(
            Mathf.Max(0f, hx.BlurDepthFalloff),
            Mathf.Max(0f, hx.DownsampledBlurDepthFalloff),
            hx.MapToLDR ? 1f : 0f,
            hx.RemoveColorBanding ? 1f : 0f);
        _frame.VolumeExtinction = new Vector4(
            Mathf.Clamp01(hx.ExtinctionEffect),
            Mathf.Clamp01(hx.SunSize),
            hx.SunBleed ? 1f : 0f,
            Mathf.Clamp(hx.DirectionalSampleCount, 2, 64));
        _frame.VolumeTint = ColorVector(Linear(hx.TintColor) * hx.TintIntensity, 0f);
        _frame.VolumeTintEdge = ColorVector(Linear(hx.TintColor2) * hx.TintIntensity, 0f);
        _frame.VolumeTintParameters = new Vector4(
            (float)hx.TintMode,
            Mathf.Clamp01(hx.TintGradient),
            hx.MapToLDR ? 1f : 0f,
            hx.RemoveColorBanding ? 1f : 0f);
        _frame.VolumeCelestial = CalculateCelestial(camera, skybox, out DxrCelestialKind celestialKind);
        _frame.VolumeCelestialKind = celestialKind;
    }

    private void PopulateDirectional(
        PlayerManager playerManager,
        SkyboxManager skybox,
        HxVolumetricCamera camera,
        DxrHxTakeover takeover)
    {
        HxVolumetricLight hx = skybox.volumeLight;
        Light sun = skybox.sun;
        if (hx == null || sun == null || !sun.enabled || !sun.gameObject.activeInHierarchy ||
            !takeover.IsDesiredEnabled(hx) || !playerManager.instellingen.Settings.lights_volumetric_direction)
        {
            return;
        }

        bool shadows = playerManager.instellingen.Settings.shadows_volumetric &&
            playerManager.instellingen.Settings.lights_shadow_volumetric_direction &&
            hx.Shadows && hx.ShadowCasting;
        Color color = Linear(hx.CustomColor ? hx.Color : sun.color);
        float intensity = hx.CustomIntensity ? hx.Intensity : sun.intensity;
        _frame.VolumeSunDirection = ToVector(-sun.transform.forward, shadows ? 1f : 0f);
        _frame.VolumeSunColor = new Vector4(
            color.r * intensity,
            color.g * intensity,
            color.b * intensity,
            hx.CustomStrength ? hx.Strength : sun.shadowStrength);
        float density = (hx.CustomDensity ? hx.Density : camera.Density) + hx.ExtraDensity;
        float mie = hx.CustomMieScatter ? hx.MieScattering : camera.MieScattering;
        float extinction = hx.CustomExtinction ? hx.Extinction : camera.Extinction;
        bool noiseEnabled = hx.CustomNoiseEnabled ? hx.NoiseEnabled : camera.NoiseEnabled;
        float noiseContrast = hx.CustomNoiseContrast ? hx.NoiseContrast : camera.NoiseContrast;
        Vector3 noiseScale = hx.CustomNoiseScale ? hx.NoiseScale : camera.NoiseScale;
        Vector3 noiseOffset = hx.CustomNoiseVelocity
            ? AdvanceNoise(hx.GetInstanceID(), hx.Offset, hx.NoiseVelocity)
            : _frame.VolumeNoiseOffset;
        bool fogEnabled = hx.CustomFogHeightEnabled ? hx.FogHeightEnabled : camera.FogHeightEnabled;
        float fogHeight = hx.CustomFogHeight ? hx.FogHeight : camera.FogHeight;
        float fogTransition = hx.CustomFogTransitionSize ? hx.FogTransitionSize : camera.FogTransitionSize;
        float aboveFog = hx.CustomAboveFogPercent ? hx.AboveFogPercent : camera.AboveFogPercent;
        HxVolumetricCamera.HxTintMode tintMode = hx.CustomTintMode ? hx.TintMode : camera.TintMode;
        Color tint = Linear(hx.CustomTintColor ? hx.TintColor : camera.TintColor);
        Color tintEdge = Linear(hx.CustomTintColor2 ? hx.TintColor2 : camera.TintColor2);
        float tintIntensity = hx.CustomTintIntensity ? hx.TintIntensity : camera.TintIntensity;
        float tintGradient = hx.CustomTintGradient ? hx.TintGradient : camera.TintGradient;
        int samples = Mathf.Clamp(hx.CustomSampleCount ? hx.SampleCount : camera.DirectionalSampleCount, 2, 64);
        float maximumDistance = hx.CustomMaxLightDistance ? hx.MaxLightDistance : camera.MaxDirectionalRayDistance;
        float sunSize = hx.CustomSunSize ? hx.SunSize : camera.SunSize;
        bool sunBleed = hx.CustomSunBleed ? hx.SunBleed : camera.SunBleed;
        _frame.VolumeDirectionalNoiseTexture = hx.CustomNoiseTexture && hx.NoiseTexture3D != null
            ? hx.NoiseTexture3D
            : camera.NoiseTexture3D;
        _frame.VolumeExtinction.w = Mathf.Max(_frame.VolumeExtinction.w, samples);
        _frame.DirectionalData[0] = new DxrGpuDirectionalLight
        {
            VolumeDirection = _frame.VolumeSunDirection,
            VolumeColor = _frame.VolumeSunColor,
            Scattering = new Vector4(
                Mathf.Max(0f, density),
                Mathf.Clamp(mie, 0f, 0.995f),
                Mathf.Max(0f, extinction),
                Mathf.Clamp01(camera.ExtinctionEffect)),
            Noise = new Vector4(Mathf.Max(0f, noiseContrast), noiseEnabled ? 1f : 0f, samples, Mathf.Max(1f, maximumDistance)),
            Fog = new Vector4(fogHeight, Math.Max(0.001f, fogTransition), Mathf.Clamp01(aboveFog), fogEnabled ? 1f : 0f),
            Flags = new Vector4(shadows ? 1f : 0f, sun.shadows == LightShadows.Soft ? 1f : 0f, 0f, 0f),
            Tint = ColorVector(tint * tintIntensity, 0f),
            TintEdge = ColorVector(tintEdge * tintIntensity, 0f),
            Extra = new Vector4((float)tintMode, Mathf.Clamp01(tintGradient), Mathf.Clamp01(sunSize), sunBleed ? 1f : 0f),
            NoiseScale = ToVector(noiseScale, 0f),
            NoiseOffset = ToVector(noiseOffset, 0f),
        };
    }

    private void PopulateVolumeLight(
        int index,
        HxVolumetricLight hx,
        Light light,
        HxVolumetricCamera camera,
        BaseGameSettingsScriptableObject settings,
        DxrHxTakeover takeover)
    {
        float outerCos = light.type == LightType.Spot
            ? Mathf.Cos(light.spotAngle * 0.5f * Mathf.Deg2Rad)
            : -1f;
        float innerCos = light.type == LightType.Spot
            ? Mathf.Cos(light.innerSpotAngle * 0.5f * Mathf.Deg2Rad)
            : -1f;
        Color color = Linear(hx.CustomColor ? hx.Color : light.color);
        float intensity = hx.CustomIntensity ? hx.Intensity : light.intensity;
        float density = (hx.CustomDensity ? hx.Density : camera.Density) + hx.ExtraDensity;
        float mie = hx.CustomMieScatter ? hx.MieScattering : camera.MieScattering;
        float extinction = hx.CustomExtinction ? hx.Extinction : camera.Extinction;
        // Hx exposes the override flag but no separate per-light ExtinctionEffect value.
        // Its shader continues using camera ExtinctionEffect for local lights.
        float extinctionEffect = camera.ExtinctionEffect;
        bool noiseEnabled = hx.CustomNoiseEnabled ? hx.NoiseEnabled : camera.NoiseEnabled;
        float noiseContrast = hx.CustomNoiseContrast ? hx.NoiseContrast : camera.NoiseContrast;
        Vector3 noiseScale = hx.CustomNoiseScale ? hx.NoiseScale : camera.NoiseScale;
        Vector3 noiseOffset = hx.CustomNoiseVelocity
            ? AdvanceNoise(hx.GetInstanceID(), hx.Offset, hx.NoiseVelocity)
            : _frame.VolumeNoiseOffset;
        bool fogEnabled = hx.CustomFogHeightEnabled ? hx.FogHeightEnabled : camera.FogHeightEnabled;
        float fogHeight = hx.CustomFogHeight ? hx.FogHeight : camera.FogHeight;
        float fogTransition = hx.CustomFogTransitionSize ? hx.FogTransitionSize : camera.FogTransitionSize;
        float aboveFog = hx.CustomAboveFogPercent ? hx.AboveFogPercent : camera.AboveFogPercent;
        HxVolumetricCamera.HxTintMode tintMode = hx.CustomTintMode ? hx.TintMode : camera.TintMode;
        Color tint = Linear(hx.CustomTintColor ? hx.TintColor : camera.TintColor);
        Color tintEdge = Linear(hx.CustomTintColor2 ? hx.TintColor2 : camera.TintColor2);
        float tintIntensity = hx.CustomTintIntensity ? hx.TintIntensity : camera.TintIntensity;
        float tintGradient = hx.CustomTintGradient ? hx.TintGradient : camera.TintGradient;
        float maxDistance = hx.CustomMaxLightDistance ? hx.MaxLightDistance : camera.MaxLightDistance;
        LightLOD? lod = hx.GetComponent<LightLOD>();
        bool shadows = settings.shadows_volumetric && hx.Shadows && hx.ShadowCasting &&
            (lod == null || takeover.IsPerformanceBudgetShadowAllowed(lod));
        float strength = hx.CustomStrength ? hx.Strength : light.shadowStrength;
        _frame.VolumeCookies[index] = light.cookie ?? (light.type == LightType.Spot ? _defaultSpotCookie : null);
        _frame.VolumeFalloffs[index] = hx.LightFalloff ?? _defaultFalloff;
        _frame.VolumeNoiseTextures[index] = hx.CustomNoiseTexture && hx.NoiseTexture3D != null
            ? hx.NoiseTexture3D
            : camera.NoiseTexture3D;
        _frame.VolumeLightIds[index] = light.GetInstanceID();
        _frame.VolumeExtinction.w = Mathf.Max(
            _frame.VolumeExtinction.w,
            Mathf.Clamp(hx.CustomSampleCount ? hx.SampleCount : camera.SampleCount, 2, 64));

        _frame.VolumeData[index] = new DxrGpuVolumeLight
        {
            PositionRange = ToVector(light.transform.position, light.range),
            DirectionCone = ToVector(light.transform.forward, outerCos),
            ColorStrength = new Vector4(color.r * intensity, color.g * intensity, color.b * intensity, strength),
            Scattering = new Vector4(
                Mathf.Max(0f, density),
                Mathf.Clamp(mie, 0f, 0.995f),
                Mathf.Max(0f, extinction),
                Mathf.Clamp01(extinctionEffect)),
            Noise = new Vector4(
                Mathf.Max(0f, noiseContrast),
                noiseEnabled ? 1f : 0f,
                Mathf.Clamp(hx.CustomSampleCount ? hx.SampleCount : camera.SampleCount, 2, 64),
                Mathf.Max(1f, maxDistance)),
            Fog = new Vector4(fogHeight, Math.Max(0.001f, fogTransition), Mathf.Clamp01(aboveFog), fogEnabled ? 1f : 0f),
            Flags = new Vector4(
                light.type == LightType.Spot ? 1f : 0f,
                shadows ? 1f : 0f,
                light.shadows == LightShadows.Soft ? 1f : 0f,
                innerCos),
            Tint = ColorVector(tint * tintIntensity, 0f),
            TintEdge = ColorVector(tintEdge * tintIntensity, 0f),
            Extra = new Vector4((float)tintMode, Mathf.Clamp01(tintGradient), Mathf.Max(0f, hx.NearPlane), index),
            NoiseScale = ToVector(noiseScale, _frame.VolumeCookies[index] != null ? 1f : 0f),
            NoiseOffset = ToVector(noiseOffset, _frame.VolumeFalloffs[index] != null ? 1f : 0f),
        };
    }

    private static Vector4 CalculateCelestial(
        Camera camera,
        SkyboxManager skybox,
        out DxrCelestialKind kind)
    {
        kind = DxrCelestialPolicy.Select(
            skybox.isNight,
            IsActive(skybox.sun_object),
            IsActive(skybox.brightsun_object),
            IsActive(skybox.moon_object),
            IsActive(skybox.bloodmoon_object));
        Transform? target = kind switch
        {
            DxrCelestialKind.Sun => skybox.sun_object,
            DxrCelestialKind.BrightSun => skybox.brightsun_object,
            DxrCelestialKind.Moon => skybox.moon_object,
            DxrCelestialKind.BloodMoon => skybox.bloodmoon_object,
            _ => null,
        };
        if (target == null)
            return ToVector(-skybox.sun.transform.forward, 0f);

        Vector3 offset = target.position - camera.transform.position;
        float distance = Math.Max(0.001f, offset.magnitude);
        Renderer renderer = target.GetComponent<Renderer>();
        float radius = renderer == null ? target.lossyScale.magnitude * 0.5f : renderer.bounds.extents.magnitude;
        float angularRadius = Mathf.Clamp(Mathf.Atan2(radius, distance), 0.001f, 0.35f);
        return ToVector(offset / distance, angularRadius);
    }

    private static bool IsVolumetricLightEnabled(
        HxVolumetricLight hx,
        DxrHxTakeover takeover,
        GameSettingsScriptableObject settings)
    {
        if (!takeover.IsDesiredEnabled(hx))
            return false;

        Light? light = hx.GetComponent<Light>();
        if (light == null || !light.enabled)
            return false;

        LightLOD? lod = hx.GetComponent<LightLOD>();
        if (lod == null)
            return true;
        bool categoryEnabled;
        bool onlineEnabled = true;
        switch (lod.thisLightType)
        {
            case LightLOD.LightLODEnumThing.Directional:
                categoryEnabled = settings.lights_volumetric_direction;
                break;
            case LightLOD.LightLODEnumThing.Streetlamp:
                categoryEnabled = settings.lights_toggle_streetlamps && settings.lights_volumetric_streetlamps;
                break;
            case LightLOD.LightLODEnumThing.Zeepkist:
                categoryEnabled = settings.lights_toggle_zeepkists && settings.lights_volumetric_zeepkist;
                onlineEnabled = !lod.isOnlinePlayer || !settings.online_disable_zeepkist_lights;
                break;
            case LightLOD.LightLODEnumThing.StaticDetail:
                categoryEnabled = settings.lights_toggle_details_static && settings.lights_volumetric_details_static;
                break;
            case LightLOD.LightLODEnumThing.DynamicDetail:
                categoryEnabled = settings.lights_toggle_details_dynamic && settings.lights_volumetric_details_dynamic;
                break;
            default:
                return false;
        }

        DxrHxLightState state = DxrHxLightStatePolicy.Evaluate(new DxrHxLightStateInput(
            settings.graphics_volumetric_light,
            categoryEnabled,
            !lod.overrideDisableVolumetric,
            light.enabled,
            onlineEnabled,
            light.enabled,
            takeover.IsPerformanceBudgetDirectAllowed(lod),
            takeover.IsPerformanceBudgetVolumetricAllowed(lod),
            true,
            true,
            true,
            true));
        return state.VolumetricEnabled;
    }

    private static int CalculateStateHash(DxrLightFrame frame)
    {
        unchecked
        {
            int hash = 17;
            Add(ref hash, frame.VolumeGlobal);
            Add(ref hash, frame.VolumeHeight);
            Add(ref hash, frame.VolumeAmbientSky);
            Add(ref hash, frame.VolumeAmbientEquator);
            Add(ref hash, frame.VolumeAmbientGround);
            Add(ref hash, frame.VolumeNoiseScale);
            Add(ref hash, new Vector4(0f, 0f, 0f, frame.VolumeNoiseOffset.w));
            Add(ref hash, frame.VolumeTemporal);
            Add(ref hash, frame.VolumeResolve);
            Add(ref hash, frame.VolumeBlur);
            Add(ref hash, frame.VolumeExtinction);
            Add(ref hash, frame.VolumeTint);
            Add(ref hash, frame.VolumeTintEdge);
            Add(ref hash, frame.VolumeTintParameters);
            hash = hash * 31 + (int)frame.VolumeCelestialKind;
            Add(ref hash, frame.VolumeSunColor);
            DxrGpuDirectionalLight directional = frame.DirectionalData[0];
            Add(ref hash, directional.Scattering);
            Add(ref hash, directional.Noise);
            Add(ref hash, directional.Fog);
            Add(ref hash, directional.Flags);
            Add(ref hash, directional.Tint);
            Add(ref hash, directional.TintEdge);
            Add(ref hash, directional.Extra);
            Add(ref hash, directional.NoiseScale);
            hash = hash * 31 + (frame.VolumeDirectionalNoiseTexture == null
                ? 0
                : frame.VolumeDirectionalNoiseTexture.GetInstanceID());
            hash = hash * 31 + frame.VolumeLightCount;
            hash = hash * 31 + (frame.VolumeNoiseTexture == null ? 0 : frame.VolumeNoiseTexture.GetInstanceID());
            for (int index = 0; index < frame.VolumeLightCount; index++)
            {
                DxrGpuVolumeLight light = frame.VolumeData[index];
                hash = hash * 31 + frame.VolumeLightIds[index];
                Add(ref hash, new Vector4(0f, 0f, 0f, light.PositionRange.w));
                Add(ref hash, new Vector4(0f, 0f, 0f, light.DirectionCone.w));
                Add(ref hash, light.ColorStrength);
                Add(ref hash, light.Scattering);
                Add(ref hash, light.Noise);
                Add(ref hash, light.Fog);
                Add(ref hash, light.Flags);
                Add(ref hash, light.Tint);
                Add(ref hash, light.TintEdge);
                Add(ref hash, light.Extra);
                Add(ref hash, light.NoiseScale);
                Add(ref hash, new Vector4(0f, 0f, 0f, light.NoiseOffset.w));
                hash = hash * 31 + (frame.VolumeCookies[index] == null ? 0 : frame.VolumeCookies[index]!.GetInstanceID());
                hash = hash * 31 + (frame.VolumeFalloffs[index] == null ? 0 : frame.VolumeFalloffs[index]!.GetInstanceID());
                hash = hash * 31 + (frame.VolumeNoiseTextures[index] == null
                    ? 0
                    : frame.VolumeNoiseTextures[index]!.GetInstanceID());
            }
            return hash;
        }
    }

    private static void Add(ref int hash, Vector4 value)
    {
        unchecked
        {
            hash = hash * 31 + value.x.GetHashCode();
            hash = hash * 31 + value.y.GetHashCode();
            hash = hash * 31 + value.z.GetHashCode();
            hash = hash * 31 + value.w.GetHashCode();
        }
    }

    private bool IsShadowLightEligible(Light? light, Camera camera, bool directional)
    {
        if (light == null || !light.enabled || !light.gameObject.activeInHierarchy ||
            light.shadows == LightShadows.None || light.shadowStrength <= 0f ||
            !light.gameObject.scene.IsValid() || light.gameObject.scene != SceneManager.GetActiveScene() ||
            (light.cullingMask & camera.cullingMask) == 0)
        {
            return false;
        }
        if (directional)
            return light.type == LightType.Directional;
        if (light.type != LightType.Point && light.type != LightType.Spot)
            return false;
        if (light.cookie != null && !(light.cookie is Texture2D))
            return false;
        return GeometryUtility.TestPlanesAABB(_planes, InfluenceBounds(light));
    }

    private static bool IsGiLightEligible(Light? light, Camera camera, bool directional)
    {
        if (light == null || !light.enabled || !light.gameObject.activeInHierarchy ||
            light.bakingOutput.lightmapBakeType == LightmapBakeType.Baked ||
            !light.gameObject.scene.IsValid() || light.gameObject.scene != SceneManager.GetActiveScene() ||
            (light.cullingMask & camera.cullingMask) == 0)
        {
            return false;
        }
        return directional
            ? light.type == LightType.Directional
            : light.type == LightType.Point || light.type == LightType.Spot;
    }

    private static Bounds InfluenceBounds(Light light)
    {
        if (light.type == LightType.Point)
            return new Bounds(light.transform.position, Vector3.one * light.range * 2f);
        float halfRange = light.range * 0.5f;
        float baseRadius = Mathf.Tan(Mathf.Min(89f, light.spotAngle * 0.5f) * Mathf.Deg2Rad) * light.range;
        float radius = Mathf.Sqrt(halfRange * halfRange + baseRadius * baseRadius);
        return new Bounds(light.transform.position + light.transform.forward * halfRange, Vector3.one * radius * 2f);
    }

    private static float DistanceToLightVolumeSquared(Light light, Vector3 cameraPosition)
    {
        float distance = Math.Max(0f, Vector3.Distance(light.transform.position, cameraPosition) - light.range);
        return distance * distance;
    }

    private static bool IsActive(Transform? transform)
        => transform != null && transform.gameObject.activeInHierarchy;

    private static Color Linear(Color color)
        => QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color;

    private static Vector4 ToVector(Vector3 value, float w)
        => new Vector4(value.x, value.y, value.z, w);

    private static Vector4 ColorVector(Color value, float w)
        => new Vector4(value.r, value.g, value.b, w);

    private Vector3 AdvanceNoise(int id, Vector3 sourceOffset, Vector3 velocity)
    {
        float now = Time.realtimeSinceStartup;
        if (!_noiseMotion.TryGetValue(id, out NoiseMotion motion))
            motion = new NoiseMotion(sourceOffset, now);
        float delta = Mathf.Clamp(now - motion.Time, 0f, 0.1f);
        motion = new NoiseMotion(motion.Offset + velocity * delta, now);
        _noiseMotion[id] = motion;
        return motion.Offset;
    }

    private static int CompareLights(LightCandidate left, LightCandidate right)
    {
        int score = right.Score.CompareTo(left.Score);
        return score != 0 ? score : left.Light.GetInstanceID().CompareTo(right.Light.GetInstanceID());
    }

    private static int CompareVolumes(VolumeCandidate left, VolumeCandidate right)
    {
        int score = right.Score.CompareTo(left.Score);
        return score != 0 ? score : left.Light.GetInstanceID().CompareTo(right.Light.GetInstanceID());
    }

    private readonly struct LightCandidate
    {
        public LightCandidate(Light light, float score)
        {
            Light = light;
            Score = score;
        }

        public Light Light { get; }
        public float Score { get; }
    }

    private readonly struct VolumeCandidate
    {
        public VolumeCandidate(HxVolumetricLight hx, Light light, float score)
        {
            Hx = hx;
            Light = light;
            Score = score;
        }

        public HxVolumetricLight Hx { get; }
        public Light Light { get; }
        public float Score { get; }
    }

    private readonly struct NoiseMotion
    {
        public NoiseMotion(Vector3 offset, float time)
        {
            Offset = offset;
            Time = time;
        }

        public Vector3 Offset { get; }
        public float Time { get; }
    }
}

internal sealed class DxrShadowSuspension
{
    private readonly Light[] _lights = new Light[DxrLightFrame.MaximumShadowLights + 1];
    private readonly LightShadows[] _shadows = new LightShadows[DxrLightFrame.MaximumShadowLights + 1];
    private int _count;

    public void Enforce(DxrLightFrame frame)
    {
        Restore();
        Capture(frame.Sun);
        for (int index = 0; index < frame.ShadowLightCount; index++)
            Capture(frame.ShadowLights[index]);
    }

    public void Restore()
    {
        for (int index = 0; index < _count; index++)
        {
            Light light = _lights[index];
            if (light != null)
                light.shadows = _shadows[index];
            _lights[index] = null!;
        }
        _count = 0;
    }

    private void Capture(Light? light)
    {
        if (light == null || _count >= _lights.Length)
            return;
        _lights[_count] = light;
        _shadows[_count] = light.shadows;
        _count++;
        light.shadows = LightShadows.None;
    }
}
