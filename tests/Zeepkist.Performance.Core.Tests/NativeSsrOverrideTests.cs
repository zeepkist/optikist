using UnityEngine;
using UnityEngine.Rendering.PostProcessing;
using Xunit;

namespace ZeepCentraal.Optikist.Tests
{

public sealed class NativeSsrOverrideTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedTogglesRestoreEveryNativePresetMutation(bool enabled)
    {
        var settings = new ScreenSpaceReflections();
        settings.enabled.value = enabled; settings.preset.value = ScreenSpaceReflectionPreset.Custom;
        settings.maximumMarchDistance.value = 234; settings.maximumIterationCount.value = 97;
        settings.thickness.value = 7; settings.resolution.value = ScreenSpaceReflectionResolution.FullSize;
        settings.enabled.overrideState = true;
        var camera = new Camera { depthTextureMode = DepthTextureMode.DepthNormals };
        var snapshot = new NativeSsrOverride();
        for (int toggle = 0; toggle < 5; toggle++)
        {
            snapshot.Apply(settings, camera);
            Assert.True(settings.enabled.value);
            Assert.Equal(ScreenSpaceReflectionPreset.Medium, settings.preset.value);
            Assert.Equal(80, settings.maximumMarchDistance.value);
            // Native renderer selects these values from Medium preset after volume hook returns.
            settings.maximumIterationCount.value = 32; settings.thickness.value = 16;
            settings.resolution.value = ScreenSpaceReflectionResolution.Downsampled;
            camera.depthTextureMode |= DepthTextureMode.DepthNormals;
            snapshot.Restore(); snapshot.Restore();
            Assert.Equal(enabled, settings.enabled.value);
            Assert.True(settings.enabled.overrideState);
            Assert.Equal(ScreenSpaceReflectionPreset.Custom, settings.preset.value);
            Assert.Equal(234, settings.maximumMarchDistance.value);
            Assert.Equal(97, settings.maximumIterationCount.value);
            Assert.Equal(7, settings.thickness.value);
            Assert.Equal(ScreenSpaceReflectionResolution.FullSize, settings.resolution.value);
            Assert.Equal(DepthTextureMode.DepthNormals, camera.depthTextureMode);
        }
    }

    [Fact]
    public void PreservePreexistingDepthAndMotionVectorRequests()
    {
        var settings = new ScreenSpaceReflections();
        var camera = new Camera { depthTextureMode = DepthTextureMode.Depth | DepthTextureMode.MotionVectors };
        var snapshot = new NativeSsrOverride(); snapshot.Apply(settings, camera); snapshot.Restore();
        Assert.Equal(DepthTextureMode.Depth | DepthTextureMode.MotionVectors, camera.depthTextureMode);
    }
}

}

namespace UnityEngine
{
    [System.Flags] public enum DepthTextureMode { None = 0, Depth = 1, DepthNormals = 2, MotionVectors = 4 }
    public class Camera : Object { public DepthTextureMode depthTextureMode; }
}

namespace UnityEngine.Rendering.PostProcessing
{
    public class Parameter<T> { public T value = default!; public bool overrideState; }
    public enum ScreenSpaceReflectionPreset { Custom, Medium }
    public enum ScreenSpaceReflectionResolution { Downsampled, FullSize }
    public class ScreenSpaceReflections : UnityEngine.Object
    {
        public Parameter<bool> enabled = new();
        public Parameter<ScreenSpaceReflectionPreset> preset = new();
        public Parameter<float> maximumMarchDistance = new(), thickness = new();
        public Parameter<int> maximumIterationCount = new();
        public Parameter<ScreenSpaceReflectionResolution> resolution = new();
    }
}
