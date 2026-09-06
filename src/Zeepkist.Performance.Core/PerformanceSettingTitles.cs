using System;
using System.Collections.Generic;
using System.IO;

namespace ZeepCentraal.ZeepkistPerformance;

// Legacy names exist only here for migration. Config entries use the displayed titles.
public static class PerformanceSettingTitles
{
    private static readonly string[][] Names =
    {
        new[] { "General", "Enable Mod", "1. General", "1. Enabled" },
        new[] { "Game Launch", "Fast Game Load", "2. Loading", "1. Fast Game Load" },
        new[] { "Game Launch", "Skip Intro", "2. Loading", "4. Skip Intro" },
        new[] { "Levels", "Fast Level Load", "2. Loading", "2. Level-Load Batching" },
        new[] { "Levels", "Merge Meshes", "6. Experimental", "7.2 Static Level Mesh Combining" },
        new[] { "Levels", "Chunk Size", "6. Experimental", "7.3 Static Mesh Chunk Size" },
        new[] { "Levels", "Min Blocks", "6. Experimental", "7.5 Static Mesh Minimum Renderers" },
        new[] { "Dynamic Occlusion", "Dynamic Occlusion", "6. Experimental", "7.6 Dynamic Occlusion Culling" },
        new[] { "Dynamic Occlusion", "Depth Buffer", "6. Experimental", "7.7 Dynamic Occlusion Depth Resolution" },
        new[] { "Dynamic Occlusion", "Meshes per Update", "6. Experimental", "7.8 Dynamic Occlusion Queries Per Camera" },
        new[] { "Dynamic Occlusion", "Update Frequency", "6. Experimental", "7.9 Dynamic Occlusion Query Interval" },
        new[] { "Dynamic Occlusion", "Min Distance", "6. Experimental", "7.10 Dynamic Occlusion Minimum Distance" },
        new[] { "Remote Player Soapboxes", "Pool Transforms", "3. Online Ghosts", "1. Interpolation Pooling" },
        new[] { "Remote Player Soapboxes", "Cache Materials", "3. Online Ghosts", "2. Fade Material Caching" },
        new[] { "Remote Player Soapboxes", "Suspend Particles", "3. Online Ghosts", "3. Suspend Disabled Particles" },
        new[] { "Remote Player Soapboxes", "Kinematic Ragdolls", "3. Online Ghosts", "4. Suspend Disabled Ragdolls" },
        new[] { "Distant Wheel Suspension", "Enable", "6. Experimental", "1. Distant Wheel Physics LOD" },
        new[] { "Distant Wheel Suspension", "Enabled Distance", "6. Experimental", "2. Wheel LOD Start Distance" },
        new[] { "Distant Wheel Suspension", "Update Frequency", "6. Experimental", "3. Distant Wheel Raycast Interval" },
        new[] { "Light Updates", "Sync Settings", "4. Lighting", "1. Volumetric State Sync" },
        new[] { "Light Updates", "Remove Inactive Lights", "4. Lighting", "2. Suspend Inactive Volumetric Lights" },
        new[] { "Light Updates", "Skip Idle Checks", "4. Lighting", "3. Suspend Idle Lamp Watchers" },
        new[] { "Light Updates", "Light Logic", "4. Lighting", "4. Logic-Light Change Detection" },
        new[] { "Custom Light Limits", "Limit Lights", "4. Lighting", "5. Custom-Light Visibility Budget" },
        new[] { "Custom Light Limits", "Max Direct Lights", "4. Lighting", "6. Max Direct Custom Lights" },
        new[] { "Custom Light Limits", "Max Volumetric Lights", "4. Lighting", "7. Max Volumetric Custom Lights" },
        new[] { "Custom Light Limits", "Max Shadow Faces", "4. Lighting", "8. Custom-Light Shadow Faces" },
        new[] { "Distant Light Updates", "Deterministic Lights", "6. Experimental", "8. Deterministic Light LOD" },
        new[] { "Distant Light Updates", "Update Frequency", "6. Experimental", "9. Light LOD Interval" },
        new[] { "Reflections", "Skip Re-render", "5. Reflections", "1. Reflection State Guards" },
        new[] { "Reflections", "Cleanup Cubemaps", "5. Reflections", "2. Owned Cubemap Cleanup" },
        new[] { "Reflections", "Sky Quality", "5. Reflections", "3. Reflected Sky Resolution" },
        new[] { "Reflections", "Accurate Reflections", "6. Experimental", "7.1 Camera-Origin Racer Reflections" },
        new[] { "Reflection Updates", "Throttle Reflections", "6. Experimental", "4. Realtime Probe Throttling" },
        new[] { "Reflection Updates", "Updates per Second", "6. Experimental", "5. Realtime Probe Updates Per Second" },
        new[] { "Reflection Updates", "Movement Threshold", "6. Experimental", "6. Probe Movement Threshold" },
        new[] { "Reflection Updates", "Spread Probe Updates", "6. Experimental", "7. Scripted Probe Time Slicing" },
        new[] { "Diagnostics", "Startup Summary", "7. Diagnostics", "1. Startup Summary" },
    };

    public static string Key(string section, string title) => section + "\n" + title;

    public static bool TryGetLegacy(string section, string title, out string? oldSection, out string? oldTitle)
    {
        foreach (string[] names in Names)
        {
            if (names[0] != section || names[1] != title) continue;
            oldSection = names[2];
            oldTitle = names[3];
            return true;
        }
        oldSection = oldTitle = null;
        return false;
    }

    public static HashSet<string> ReadKeys(string path)
    {
        if (!File.Exists(path)) return new HashSet<string>(StringComparer.Ordinal);
        using var reader = File.OpenText(path);
        return ReadKeys(reader);
    }

    public static HashSet<string> ReadKeys(TextReader reader)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        string section = string.Empty;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            line = line.Trim();
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
            if (line[0] == '[' && line[line.Length - 1] == ']')
            {
                section = line.Substring(1, line.Length - 2);
                continue;
            }
            int separator = line.IndexOf('=');
            if (separator < 0) continue;
            keys.Add(Key(section, line.Substring(0, separator).Trim()));
        }
        return keys;
    }
}
