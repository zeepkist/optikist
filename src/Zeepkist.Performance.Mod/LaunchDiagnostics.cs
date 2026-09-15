using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist;

internal static class LaunchDiagnostics
{
    private static readonly ConcurrentQueue<string> Pending = new ConcurrentQueue<string>();
    private static bool _menuObserved;
    private static bool _controlsReady;
    public static void MenuStarted()
    {
        if (_controlsReady) return;
        _controlsReady = true;
        Mark("MainMenuUI.Start complete (camera and controls initialized)");
    }
    public static IDisposable Measure(string label) => new Measurement(label);
    public static void Mark(string label) => Pending.Enqueue($"{label}: {Time.realtimeSinceStartup:F3} s since Unity startup");
    public static void Flush(ManualLogSource logger)
    {
        while (Pending.TryDequeue(out string message)) logger.LogInfo("Launch timing: " + message);
    }
    public static void Begin()
    {
        Mark("Optikist Awake entry (preceding time is unattributed Unity/BepInEx startup)");
        SceneManager.sceneLoaded += SceneLoaded;
    }
    private static void SceneLoaded(Scene scene, LoadSceneMode mode)
    {
        Mark("Scene loaded " + scene.name);
    }
    public static void Tick()
    {
        // First Update in the menu follows scene activation and required Start callbacks.
        if (!_menuObserved && (SceneManager.GetActiveScene().name == "3D_MainMenu" || SceneManager.GetActiveScene().name == "Online Lobby"))
        {
            _menuObserved = true;
            Mark(_controlsReady ? "Destination first Update, menu controls ready" :
                "Destination first Update (menu controls not independently confirmed)");
            SceneManager.sceneLoaded -= SceneLoaded;
        }
        Flush(PerformanceRuntime.Logger);
    }
    public static void Shutdown() => SceneManager.sceneLoaded -= SceneLoaded;
    private sealed class Measurement : IDisposable
    {
        private readonly string _label;
        private readonly Stopwatch _timer = Stopwatch.StartNew();
        public Measurement(string label) => _label = label;
        public void Dispose() => Pending.Enqueue($"{_label}: {_timer.Elapsed.TotalMilliseconds:F2} ms elapsed (overlapping intervals are not additive)");
    }
}
