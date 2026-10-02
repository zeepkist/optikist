using System.Collections.Generic;
using UnityEngine;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Assembly-CSharp-Editor")]

// Only game integration boundaries are substituted. Generated planar runtime uses real Unity objects and rendering.
public sealed class GameMaster : MonoBehaviour
{
    public bool everythingLoaded = true;
    public readonly List<ReflectionFixtureBlock> allBlockPropertiesInThisLevel = new List<ReflectionFixtureBlock>();
}
public sealed class ReflectionFixtureBlock : MonoBehaviour { public bool placeDynamic; }
public sealed class PlayerManager
{
    public static PlayerManager Instance;
    public Camera cameraPlayer1;
    public GameMaster currentMaster;
}
namespace ZeepCentraal.Optikist
{
    public struct NumericVector
    {
        public float X, Y, Z;
        public NumericVector(float x, float y, float z) { X = x; Y = y; Z = z; }
    }
    internal sealed class Plugin { }
    internal sealed class ReflectionFixtureOptions { public bool EnablePlanarReflections, EnableScreenSpaceReflections; }
    internal sealed class ReflectionFixtureLogger
    {
        public void LogInfo(string message) => Debug.Log(message);
        public void LogWarning(string message) => Debug.LogWarning(message);
    }
    internal static class PerformanceRuntime
    {
        public static bool Active = true;
        public static readonly ReflectionFixtureOptions Options = new ReflectionFixtureOptions();
        public static readonly ReflectionFixtureLogger Logger = new ReflectionFixtureLogger();
    }
    internal static class ReflectionSuppressionApi { public static bool IsSuppressed; }
}
