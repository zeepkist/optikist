using System.IO;
using Xunit;

namespace ZeepCentraal.Optikist.Tests;

public sealed class PerformanceSettingTitlesTests
{
    [Theory]
    [InlineData("General", "Parallel LOD And Lights", "General", "Parallel LOD Light And Occlusion")]
    [InlineData("Levels", "Fast Level Load", "2. Loading", "2. Level-Load Batching")]
    [InlineData("Levels", "Merge Meshes", "6. Experimental", "7.2 Static Level Mesh Combining")]
    [InlineData("Remote Player Soapboxes", "Pool Transforms", "3. Online Ghosts", "1. Interpolation Pooling")]
    [InlineData("Reflections", "Accurate Reflections", "6. Experimental", "7.1 Camera-Origin Racer Reflections")]
    public void NewEntryTitlesResolveOldSavedKeys(string section, string title, string oldSection, string oldTitle)
    {
        Assert.True(PerformanceSettingTitles.TryGetLegacy(section, title, out string? actualSection, out string? actualTitle));
        Assert.Equal(oldSection, actualSection);
        Assert.Equal(oldTitle, actualTitle);
    }

    [Fact]
    public void KeySnapshotDistinguishesExplicitNewDefaultsFromAbsentValues()
    {
        using var reader = new StringReader(
            "# Fast Level Load = false\n[2. Loading]\n2. Level-Load Batching = false\n" +
            "[Levels]\nFast Level Load = true\n\n[Lights]\nSome Value = a=b\n");
        var keys = PerformanceSettingTitles.ReadKeys(reader);
        Assert.Contains(PerformanceSettingTitles.Key("Levels", "Fast Level Load"), keys);
        Assert.Contains(PerformanceSettingTitles.Key("2. Loading", "2. Level-Load Batching"), keys);
        Assert.DoesNotContain(PerformanceSettingTitles.Key("Levels", "Merge Meshes"), keys);
        Assert.Equal(3, keys.Count);
    }

    [Fact]
    public void RepeatedTitlesAreScopedBySection()
    {
        Assert.True(PerformanceSettingTitles.TryGetLegacy("Distant Wheel Suspension", "Update Frequency",
            out _, out string? wheel));
        Assert.True(PerformanceSettingTitles.TryGetLegacy("Distant Light Updates", "Update Frequency",
            out _, out string? light));
        Assert.NotEqual(wheel, light);
    }
}
