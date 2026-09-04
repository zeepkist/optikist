using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.ZeepkistPerformance.DxrSpike;

internal sealed class DxrLightFrame
{
    public const int MaximumShadowLights = 16;
    public const int MaximumVolumetricLights = 32;

    public readonly Light[] ShadowLights = new Light[MaximumShadowLights];
    public readonly Vector4[] ShadowPositions = new Vector4[MaximumShadowLights];
    public readonly Vector4[] ShadowDirections = new Vector4[MaximumShadowLights];
    public readonly Vector4[] ShadowColors = new Vector4[MaximumShadowLights];
    public readonly Vector4[] ShadowParameters = new Vector4[MaximumShadowLights];
    public readonly Vector4[] VolumePositions = new Vector4[MaximumVolumetricLights];
    public readonly Vector4[] VolumeDirections = new Vector4[MaximumVolumetricLights];
    public readonly Vector4[] VolumeColors = new Vector4[MaximumVolumetricLights];
    public readonly Vector4[] VolumeScattering = new Vector4[MaximumVolumetricLights];
    public readonly Vector4[] VolumeFlags = new Vector4[MaximumVolumetricLights];

    public Light? Sun;
    public int ShadowLightCount;
    public int VolumeLightCount;
    public Vector4 SunDirection;
    public Vector4 SunColor;
    public Vector4 VolumeSunDirection;
    public Vector4 VolumeSunColor;
    public float ShadowMaxDistance;
    public Vector4 VolumeGlobal;
    public Vector4 VolumeHeight;
    public Vector4 VolumeAmbient;
    public HxVolumetricCamera? HxCamera;
    public bool VolumeEnabled;

    public void Clear()
    {
        Sun = null;
        ShadowLightCount = 0;
        VolumeLightCount = 0;
        VolumeEnabled = false;
        HxCamera = null;
        ShadowMaxDistance = 500f;
    }
}

internal sealed class DxrLightCollector
{
    private readonly List<LightCandidate> _shadowCandidates = new List<LightCandidate>(256);
    private readonly List<VolumeCandidate> _volumeCandidates = new List<VolumeCandidate>(128);
    private readonly HashSet<int> _previousShadowWinners = new HashSet<int>();
    private readonly HashSet<int> _previousVolumeWinners = new HashSet<int>();
    private readonly Plane[] _planes = new Plane[6];
    private readonly DxrLightFrame _frame = new DxrLightFrame();
    private Light[] _sceneLights = Array.Empty<Light>();

    public void RefreshSceneLights() => _sceneLights = Resources.FindObjectsOfTypeAll<Light>();

    public DxrLightFrame Collect(Camera camera, DxrOptions options, HxVolumetricCamera? ownedHxCamera)
    {
        _frame.Clear();
        GeometryUtility.CalculateFrustumPlanes(camera, _planes);
        CollectShadows(camera, options);
        CollectVolumetrics(camera, options, ownedHxCamera);
        return _frame;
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
            Color color = sun.color.linear * sun.intensity;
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
            Color color = light.color.linear * light.intensity;
            _frame.ShadowPositions[index] = new Vector4(light.transform.position.x, light.transform.position.y, light.transform.position.z, light.range);
            _frame.ShadowDirections[index] = new Vector4(direction.x, direction.y, direction.z, spotCos);
            _frame.ShadowColors[index] = new Vector4(color.r, color.g, color.b, 0f);
            _frame.ShadowParameters[index] = new Vector4(
                light.shadowStrength,
                light.shadows == LightShadows.Soft ? 0.05f : 0f,
                0f,
                0f);
        }
        _frame.ShadowLightCount = count;
    }

    private void CollectVolumetrics(Camera camera, DxrOptions options, HxVolumetricCamera? ownedHxCamera)
    {
        if (!options.EnableDxrVolumetricLighting)
        {
            _previousVolumeWinners.Clear();
            return;
        }

        PlayerManager playerManager = PlayerManager.Instance;
        SkyboxManager skybox = SkyboxManager.Current;
        HxVolumetricCamera hxCamera = camera.GetComponent<HxVolumetricCamera>();
        if (playerManager == null || playerManager.instellingen == null ||
            !playerManager.instellingen.Settings.graphics_volumetric_light ||
            skybox == null || skybox.simulateLofi || hxCamera == null ||
            (!hxCamera.enabled && !ReferenceEquals(hxCamera, ownedHxCamera)))
        {
            _previousVolumeWinners.Clear();
            return;
        }

        _frame.HxCamera = hxCamera;
        _frame.VolumeEnabled = true;
        float maxDistance = Math.Max(1f, hxCamera.MaxDirectionalRayDistance);
        _frame.VolumeGlobal = new Vector4(
            Mathf.Max(0f, hxCamera.Density),
            Mathf.Clamp(hxCamera.MieScattering, 0f, 0.995f),
            Mathf.Max(0f, hxCamera.Extinction),
            maxDistance);
        _frame.VolumeHeight = new Vector4(
            hxCamera.FogHeight,
            Math.Max(0.001f, hxCamera.FogTransitionSize),
            hxCamera.AboveFogPercent,
            hxCamera.FogHeightEnabled ? 1f : 0f);
        Color ambient = RenderSettings.ambientLight.linear * hxCamera.AmbientLightingStrength;
        _frame.VolumeAmbient = new Vector4(ambient.r, ambient.g, ambient.b, hxCamera.NoiseContrast);

        HxVolumetricLight directional = skybox.volumeLight;
        Light sun = skybox.sun;
        if (directional != null && directional.enabled && sun != null && sun.enabled)
        {
            bool volumetricShadows = playerManager.instellingen.Settings.shadows_volumetric &&
                playerManager.instellingen.Settings.lights_shadow_volumetric_direction &&
                directional.Shadows && directional.ShadowCasting;
            Color color = (directional.CustomColor ? directional.Color : sun.color).linear;
            float intensity = directional.CustomIntensity ? directional.Intensity : sun.intensity;
            _frame.VolumeSunDirection = new Vector4(
                -sun.transform.forward.x,
                -sun.transform.forward.y,
                -sun.transform.forward.z,
                volumetricShadows ? 1f : 0f);
            _frame.VolumeSunColor = new Vector4(color.r * intensity, color.g * intensity, color.b * intensity, directional.Strength);
        }

        _volumeCandidates.Clear();
        if (options.MaxVolumetricLocalLights != 0)
        {
            Vector3 cameraPosition = camera.transform.position;
            foreach (HxVolumetricLight hx in HxVolumetricCamera.AllVolumetricLight)
            {
                if (hx == null || !hx.enabled || !hx.gameObject.activeInHierarchy || ReferenceEquals(hx, directional))
                    continue;
                Light light = hx.LightSafe();
                if (light == null || !light.enabled || (light.type != LightType.Point && light.type != LightType.Spot))
                    continue;
                if (!GeometryUtility.TestPlanesAABB(_planes, new Bounds(light.transform.position, Vector3.one * light.range * 2f)))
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
            Light light = candidate.Light;
            HxVolumetricLight hx = candidate.Hx;
            _previousVolumeWinners.Add(light.GetInstanceID());
            float spotCos = light.type == LightType.Spot
                ? Mathf.Cos(light.spotAngle * 0.5f * Mathf.Deg2Rad)
                : -1f;
            Color color = (hx.CustomColor ? hx.Color : light.color).linear;
            float intensity = hx.CustomIntensity ? hx.Intensity : light.intensity;
            float density = hx.CustomDensity ? hx.Density + hx.ExtraDensity : hxCamera.Density + hx.ExtraDensity;
            float mie = hx.CustomMieScatter ? hx.MieScattering : hxCamera.MieScattering;
            float extinction = hx.CustomExtinction ? hx.Extinction : hxCamera.Extinction;
            Vector3 direction = light.transform.forward;
            _frame.VolumePositions[index] = new Vector4(light.transform.position.x, light.transform.position.y, light.transform.position.z, light.range);
            _frame.VolumeDirections[index] = new Vector4(direction.x, direction.y, direction.z, spotCos);
            _frame.VolumeColors[index] = new Vector4(color.r * intensity, color.g * intensity, color.b * intensity, hx.Strength);
            _frame.VolumeScattering[index] = new Vector4(density, mie, extinction, hx.NoiseEnabled ? hx.NoiseContrast : 0f);
            _frame.VolumeFlags[index] = new Vector4(
                playerManager.instellingen.Settings.shadows_volumetric && hx.Shadows && hx.ShadowCasting ? 1f : 0f,
                0f,
                0f,
                0f);
        }
        _frame.VolumeLightCount = count;
    }

    private bool IsShadowLightEligible(Light? light, Camera camera, bool directional)
    {
        if (light == null || !light.enabled || !light.gameObject.activeInHierarchy ||
            light.shadows == LightShadows.None || light.shadowStrength <= 0f || light.cookie != null ||
            !light.gameObject.scene.IsValid() || light.gameObject.scene != SceneManager.GetActiveScene() ||
            (light.cullingMask & camera.cullingMask) == 0)
        {
            return false;
        }
        if (directional)
            return light.type == LightType.Directional;
        if (light.type != LightType.Point && light.type != LightType.Spot)
            return false;
        return GeometryUtility.TestPlanesAABB(
            _planes,
            new Bounds(light.transform.position, Vector3.one * light.range * 2f));
    }

    private static float DistanceToLightVolumeSquared(Light light, Vector3 cameraPosition)
    {
        float distance = Math.Max(0f, Vector3.Distance(light.transform.position, cameraPosition) - light.range);
        return distance * distance;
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

internal sealed class DxrHxSuspension
{
    private HxVolumetricCamera? _camera;
    private bool _wasEnabled;
    private bool _ownsState;

    public HxVolumetricCamera? OwnedCamera => _ownsState ? _camera : null;

    public void Enforce(HxVolumetricCamera? camera)
    {
        if (camera == null)
        {
            Restore();
            return;
        }
        if (!ReferenceEquals(_camera, camera))
        {
            Restore();
            _camera = camera;
            _wasEnabled = camera.enabled;
            _ownsState = true;
        }
        if (camera.enabled)
            camera.enabled = false;
    }

    public void Restore()
    {
        if (_ownsState && _camera != null)
        {
            PlayerManager manager = PlayerManager.Instance;
            SkyboxManager skybox = SkyboxManager.Current;
            bool settingEnabled = manager != null && manager.instellingen != null &&
                manager.instellingen.Settings.graphics_volumetric_light &&
                (skybox == null || !skybox.simulateLofi);
            _camera.enabled = _wasEnabled && settingEnabled;
        }
        _camera = null;
        _ownsState = false;
    }
}
