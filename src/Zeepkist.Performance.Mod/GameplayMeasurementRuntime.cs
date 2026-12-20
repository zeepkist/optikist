using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using Newtonsoft.Json;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist;

public static class GameplayMeasurementApi
{
    // Start the same replay/camera segment manually, or call from replay orchestration on Unity's main thread.
    public static void Start(GameplayMeasurementScenario scenario, string replayPath, string runLabel = "")
        => GameplayMeasurementRuntime.Start(scenario, replayPath, runLabel);
    public static void Stop() => GameplayMeasurementRuntime.Stop("manual stop");
    public static bool Recording => GameplayMeasurementRuntime.Running;
}

internal static class GameplayMeasurementRuntime
{
    private sealed class Session
    {
        public int SchemaVersion = 4;
        public string Mode = "", Scenario = "", RunLabel = "", Scene = "", LevelSha256 = "", ReplaySha256 = "";
        public string GameSettingsSha256 = "", UnityVersion = "", GameVersion = "", PluginVersion = "";
        public string GraphicsApi = "", Gpu = "", Cpu = "", OtherMods = "", OptionsJson = "", SettingsJson = "";
        public string RenderingPath = "";
        public string StartedUtc = "", EndReason = "", Output = "";
        public string MetricNotes = "Blank means unavailable. Working set sampled once per second. Gfx Used Memory is Unity graphics memory, not dedicated VRAM. Probe counts cover Optikist realtime requests and pending active captures only. FrameTimingManager samples can lag CPU counters. Replay hash verifies supplied file, not playback. Vanilla automatic probes expose no capture request ID; their completion latency is unavailable.";
        public bool Completed, StableConditions, PhotoMode;
        public int Width, Height, RenderWidth, RenderHeight, QualityLevel, VSync, TargetFps, GhostCount, Frames;
        public float FixedDeltaTime, CameraFov;
        public double WarmupSeconds, DurationSeconds;
    }
    private static AccessTools.FieldRef<GameMaster, LevelScriptableObject>? _level;

    internal static void Prepare()
        => _level = AccessTools.FieldRefAccess<GameMaster, LevelScriptableObject>("GlobalLevel");

    private static readonly FrameTiming[] Timings = new FrameTiming[1];
    private static ProfilerRecorder _mainThread, _allocations, _drawCalls, _graphics;
    private static double _nextMemorySample;
    private static int _lastRequests;

    private static long? SampleMemory()
    {
        if (_elapsed < _nextMemorySample) return null;
        _nextMemorySample = _elapsed + 1;
        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            long bytes = process.WorkingSet64;
            return bytes > 0 ? bytes : (long?)null;
        }
        catch (Exception)
        {
            _nextMemorySample = double.PositiveInfinity;
            return null;
        }
    }
    private static GameplayFrameSample[]? _samples;
    private static Session? _session;
    private static Task<string>? _export;
    private static Camera? _camera;
    private static int _count, _lastFrame = -1, _lastCompletedCaptures;
    private static ulong _lastGpuTimestamp;
    private static double _startsAt, _endsAt, _elapsed;
    public static bool Running => _session != null;

    public static void Tick()
    {
        if (_export != null && _export.IsCompleted)
        {
            if (_export.IsFaulted) PerformanceRuntime.Logger.LogWarning("Gameplay measurement export failed: " + _export.Exception!.GetBaseException().Message);
            else PerformanceRuntime.Logger.LogInfo("Gameplay measurement saved: " + _export.Result);
            _export = null;
        }
        if (PerformanceRuntime.Options.EnableGameplayRecording && Input.GetKeyDown(KeyCode.F8))
        {
            if (Running) Stop("manual stop");
            else
            {
                try { Start(PerformanceRuntime.Options.MeasurementScenario, PerformanceRuntime.Options.MeasurementReplayPath, "F8"); }
                catch (Exception exception) { PerformanceRuntime.Logger.LogWarning("Gameplay measurement not started: " + exception.Message); }
            }
        }
        if (_session == null) return;
        AdaptiveRuntime.CaptureTimings();
        if (Time.realtimeSinceStartup < _startsAt)
        { _lastCompletedCaptures = ReflectionRuntime.CompletedCaptures; return; }
        if (!Application.isFocused) { Stop("focus lost"); return; }
        if (Time.realtimeSinceStartup >= _endsAt) { Stop("duration complete"); return; }
        if (_camera == null || PlayerManager.Instance == null || !ReferenceEquals(_camera, PlayerManager.Instance.cameraPlayer1))
        { Stop("camera changed"); return; }
        if (_lastFrame == Time.frameCount) return;
        _lastFrame = Time.frameCount;
        if (_count == _samples!.Length) { Stop("sample buffer full"); return; }

        double cpu = double.NaN, gpu = double.NaN; ulong timestamp = 0;
        if (FrameTimingManager.GetLatestTimings(1, Timings) > 0 && Timings[0].cpuTimePresentCalled != _lastGpuTimestamp)
        {
            _lastGpuTimestamp = Timings[0].cpuTimePresentCalled;
            if (_lastGpuTimestamp != 0)
            {
                timestamp = _lastGpuTimestamp;
                if (Timings[0].cpuFrameTime > 0) cpu = Timings[0].cpuFrameTime;
                if (Timings[0].gpuFrameTime > 0) gpu = Timings[0].gpuFrameTime;
            }
        }
        Vector3 position = _camera.transform.position; Quaternion rotation = _camera.transform.rotation;
        double latency = double.NaN;
        if (!PerformanceRuntime.VanillaBenchmarkMode && ReflectionRuntime.CompletedCaptures != _lastCompletedCaptures)
            latency = ReflectionRuntime.LastCaptureLatencyMs;
        _lastCompletedCaptures = ReflectionRuntime.CompletedCaptures;
        var master = PlayerManager.Instance.currentMaster;
        if (_count > 0 && master != null && master.currentLevelPhysicsTime < _samples![_count - 1].GameplayTime)
        { Stop("gameplay clock reset"); return; }
        double frameMs = Time.unscaledDeltaTime * 1000.0;
        if (frameMs <= 0) return;
        _elapsed += Time.unscaledDeltaTime;
        bool probes = PerformanceRuntime.Active && FeatureAvailability.Available(Feature.Reflections);
        int requests = ReflectionRuntime.ProbeRequests;
        _samples[_count] = new GameplayFrameSample
        {
            Frame = Time.frameCount - 1, Elapsed = _elapsed, FrameMs = frameMs,
            GameplayTime = master == null ? double.NaN : master.currentLevelPhysicsTime,
            CpuMs = cpu, GpuMs = gpu, GpuTimestamp = timestamp,
            MainThreadMs = _mainThread.Valid && _mainThread.Count > 0 && _mainThread.LastValue > 0 ? _mainThread.LastValue / 1000000.0 : double.NaN,
            GcBytes = _allocations.Valid && _allocations.Count > 0 ? _allocations.LastValue : double.NaN,
            DrawCalls = _drawCalls.Valid && _drawCalls.Count > 0 ? _drawCalls.LastValue : double.NaN,
            WorkingSetBytes = SampleMemory(),
            GraphicsBytes = _graphics.Valid && _graphics.Count > 0 && _graphics.LastValue > 0 ? _graphics.LastValue : (long?)null,
            ProbeRequests = probes && _count > 0 ? unchecked(requests - _lastRequests) : (int?)null,
            ProbePending = probes ? ReflectionRuntime.PendingCaptures() : (int?)null,
            AdaptiveLevel = PerformanceRuntime.Active ? AdaptiveRuntime.Quality.Level : (int?)null,
            ReflectionLatencyMs = latency,
            JobPreparationMs = NumericalJobs.LastTimingFrame == Time.frameCount - 1 ? NumericalJobs.LastPreparationMs : double.NaN,
            JobWaitMs = NumericalJobs.LastTimingFrame == Time.frameCount - 1 ? NumericalJobs.LastWaitMs : double.NaN,
            CameraX = position.x, CameraY = position.y, CameraZ = position.z,
            RotationX = rotation.x, RotationY = rotation.y, RotationZ = rotation.z, RotationW = rotation.w,
        };
        _count++;
        _lastRequests = requests;
    }

    public static void Start(GameplayMeasurementScenario scenario, string replayPath, string runLabel)
    {
        if (!PerformanceRuntime.Options.Enabled) throw new InvalidOperationException("Enable Optikist before recording.");
        if (Running || _export != null) throw new InvalidOperationException("Recording or export already active.");
        var manager = PlayerManager.Instance;
        var master = manager == null ? null : manager.currentMaster;
        var camera = manager == null ? null : manager.cameraPlayer1;
        if (master == null || !master.everythingLoaded || camera == null || !camera.isActiveAndEnabled)
            throw new InvalidOperationException("Load a level and activate the player camera first.");
        if (string.IsNullOrWhiteSpace(replayPath) || !File.Exists(replayPath))
            throw new FileNotFoundException("Set Replay File to the exact replay used by both runs.", replayPath);
        if (_level == null || !FeatureAvailability.Available(Feature.Recording))
            throw new InvalidOperationException("Recording is unavailable for this game version.");
        var level = _level(master);
        string levelData = level == null ? "" : level.useLevelV15Data ? level.LevelDataV15 : string.Join("\n", level.LevelData ?? Array.Empty<string>());
        if (string.IsNullOrEmpty(levelData)) throw new InvalidOperationException("Loaded level content unavailable for fingerprinting.");
        string settings = JsonUtility.ToJson(manager!.instellingen.Settings);
        var options = PerformanceRuntime.Options;
        string output = Path.Combine(Paths.BepInExRootPath, "OptikistMeasurements");
        Directory.CreateDirectory(output);
        string stem = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff", System.Globalization.CultureInfo.InvariantCulture) + "-" + scenario + "-" + (PerformanceRuntime.VanillaBenchmarkMode ? "vanilla" : "optikist");
        var session = new Session
        {
            Mode = PerformanceRuntime.VanillaBenchmarkMode ? "vanilla" : "optikist", Scenario = scenario.ToString(), RunLabel = runLabel,
            Scene = SceneManager.GetActiveScene().name, LevelSha256 = Hash(levelData), ReplaySha256 = HashFile(replayPath),
            SettingsJson = settings, GameSettingsSha256 = Hash(settings), OptionsJson = JsonConvert.SerializeObject(options),
            UnityVersion = Application.unityVersion, GameVersion = typeof(GameMaster).Assembly.GetName().Version.ToString(), PluginVersion = Plugin.PluginVersion,
            GraphicsApi = SystemInfo.graphicsDeviceType + "/" + SystemInfo.graphicsDeviceVersion,
            Gpu = SystemInfo.graphicsDeviceName, Cpu = SystemInfo.processorType,
            OtherMods = string.Join(";", Chainloader.PluginInfos.Values.Where(info => info.Metadata.GUID != Plugin.PluginGuid)
                .Select(info => info.Metadata.GUID + "@" + info.Metadata.Version).OrderBy(value => value, StringComparer.Ordinal)),
            Width = Screen.width, Height = Screen.height, QualityLevel = QualitySettings.GetQualityLevel(),
            RenderWidth = camera.pixelWidth, RenderHeight = camera.pixelHeight,
            RenderingPath = camera.actualRenderingPath.ToString(), PhotoMode = master.isPhotoMode,
            VSync = QualitySettings.vSyncCount, TargetFps = Application.targetFrameRate,
            FixedDeltaTime = Time.fixedDeltaTime, CameraFov = camera.fieldOfView,
            GhostCount = UnityEngine.Object.FindObjectsOfType<NetworkedZeepkistGhost>().Length,
            StartedUtc = DateTime.UtcNow.ToString("O"), Output = Path.Combine(output, stem + ".csv"),
            WarmupSeconds = options.MeasurementWarmupSeconds, DurationSeconds = options.MeasurementDurationSeconds,
        };
        try
        {
            // Allocate before warmup. No formatting, disk writes or buffer growth during capture.
            _samples = new GameplayFrameSample[60000];
            _nextMemorySample = 0;
            try { _graphics = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Gfx Used Memory", 1); }
            catch (Exception) { _graphics = default; }
            _mainThread = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
            _allocations = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame", 1);
            _drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count", 1);
        }
        catch { DisposeRecorders(); _samples = null; throw; }
        _camera = camera; _count = 0; _elapsed = 0; _lastFrame = -1; _lastGpuTimestamp = 0;
        _lastCompletedCaptures = ReflectionRuntime.CompletedCaptures;
        _startsAt = Time.realtimeSinceStartup + options.MeasurementWarmupSeconds;
        _endsAt = _startsAt + options.MeasurementDurationSeconds; _session = session;
        PerformanceRuntime.Logger.LogInfo($"Gameplay measurement armed: {session.Mode}/{scenario}; warmup={session.WarmupSeconds}s; capture={session.DurationSeconds}s; F8 stops.");
    }

    public static void Stop(string reason)
    {
        var session = _session; if (session == null) return;
        _session = null; DisposeRecorders();
        session.EndReason = reason; session.Completed = reason == "duration complete";
        session.Frames = _count;
        var manager = PlayerManager.Instance;
        session.StableConditions = manager != null && ReferenceEquals(_camera, manager.cameraPlayer1) && _camera != null &&
            session.GameSettingsSha256 == Hash(JsonUtility.ToJson(manager.instellingen.Settings)) &&
            session.Scene == SceneManager.GetActiveScene().name && session.Width == Screen.width && session.Height == Screen.height &&
            session.GhostCount == UnityEngine.Object.FindObjectsOfType<NetworkedZeepkistGhost>().Length &&
            session.CameraFov == _camera.fieldOfView && session.VSync == QualitySettings.vSyncCount &&
            session.TargetFps == Application.targetFrameRate && session.FixedDeltaTime == Time.fixedDeltaTime &&
            session.RenderWidth == _camera.pixelWidth && session.RenderHeight == _camera.pixelHeight &&
            session.RenderingPath == _camera.actualRenderingPath.ToString() && session.QualityLevel == QualitySettings.GetQualityLevel() &&
            manager.currentMaster != null && session.PhotoMode == manager.currentMaster.isPhotoMode &&
            session.OptionsJson == JsonConvert.SerializeObject(PerformanceRuntime.Options);
        var samples = _samples!; _samples = null; _camera = null;
        _export = Task.Run(() => Export(session, samples));
    }
    private static string Export(Session session, GameplayFrameSample[] samples)
    {
        string temporaryCsv = session.Output + ".tmp";
        using (var writer = new StreamWriter(temporaryCsv, false, new UTF8Encoding(false)))
        {
            writer.WriteLine(GameplayFrameSample.CsvHeader);
            for (int index = 0; index < session.Frames; index++) samples[index].WriteCsv(writer);
        }
        string metadata = Path.ChangeExtension(session.Output, ".json");
        File.WriteAllText(metadata + ".tmp", JsonConvert.SerializeObject(session, Formatting.Indented));
        File.Move(metadata + ".tmp", metadata); File.Move(temporaryCsv, session.Output);
        return session.Output;
    }
    private static string Hash(string text)
    { using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant(); }
    private static string HashFile(string path)
    { using (var file = File.OpenRead(path)) using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "").ToLowerInvariant(); }
    private static void DisposeRecorders() { _mainThread.Dispose(); _allocations.Dispose(); _drawCalls.Dispose(); _graphics.Dispose(); }
    public static void Shutdown()
    {
        Stop("plugin shutdown");
        if (_export != null)
        {
            try { _export.GetAwaiter().GetResult(); }
            catch (Exception exception) { PerformanceRuntime.Logger.LogWarning("Gameplay measurement export failed: " + exception.Message); }
            _export = null;
        }
    }
}
