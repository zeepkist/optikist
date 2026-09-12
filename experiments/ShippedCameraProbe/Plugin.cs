using System;
using System.Collections.Generic;
using BepInEx;
using UnityEngine;
using UnityEngine.SceneManagement;
using ZeepCentraal.Optikist;

namespace ZeepCentraal.GateA.CameraDiagnostic
{
    [BepInPlugin("zeepcentraal.gatea.cameraprobe", "Gate A Camera Probe", "0.12.0")]
    [BepInProcess("Zeepkist.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private sealed class Observed
        {
            public string State;
            public int Frame = -1;
            public int Pre, Post, Duplicates, Unpaired;
            public bool Pending;
            public string Pipeline;
            public float NextPipeline;
        }
        private readonly Dictionary<int, Observed> _cameras = new Dictionary<int, Observed>();
        private bool _subscribed;
        private readonly PipelineObservation _pipeline = new PipelineObservation();
        private readonly MotionInventory _motion = new MotionInventory();
        private bool _inspectMotion, _inventoryRequested;
        private float _nextSummary;
        private RenderOrderObservation _renderOrder;
        private MotionCameraObservation _motionPixels;
        private void Awake()
        {
            bool inspectPixels = Config.Bind("Diagnostic", "InspectMotionPixels", false,
                "Diagnostic GPU readback: requests depth/motion until next Update, then restores flags. Up to three 64x64 samples per camera/scene; F8 rearms; may hitch. Restart required.").Value;
            bool inspectOrder = Config.Bind("Diagnostic", "InspectRenderOrder", false,
                "Opt-in observational Harmony hooks on validated PP/Hx callbacks. No rendering changes. Restart required.").Value;
            _inspectMotion = Config.Bind("Diagnostic", "InspectMotionMaterials", false,
                "Opt-in bounded material inventory per scene. Read-only but renderer discovery may cause a diagnostic CPU hitch. Restart required.").Value;
            if (!Config.Bind("Diagnostic", "Enabled", false,
                "Read-only camera callback diagnostic. Restart required. Does not enable upscaling.").Value)
            {
                Logger.LogInfo("Gate A camera probe disabled. Set Diagnostic.Enabled=true and restart to observe.");
                return;
            }
            if (Application.platform != RuntimePlatform.WindowsPlayer || IntPtr.Size != 8 || Application.unityVersion != "2021.3.10f1")
            {
                Logger.LogError("Camera probe requires Windows x64 Unity 2021.3.10f1.");
                return;
            }
            Camera.onPreCull += Before;
            Camera.onPostRender += After;
            SceneManager.sceneLoaded += Loaded;
            _subscribed = true;
            if (inspectPixels) _motionPixels = new MotionCameraObservation(message => Logger.LogInfo(message));
            _nextSummary = Time.realtimeSinceStartup + 15;
            Logger.LogInfo($"Gate A camera probe BEGIN: API={SystemInfo.graphicsDeviceType}; motionPixels={inspectPixels}; no upscaling/colour changes; pixel diagnostic temporarily requests depth/motion flags.");
            if (inspectOrder)
            {
                try { _renderOrder = new RenderOrderObservation(message => Logger.LogInfo(message),
                    camera => UpscalingGameCameraSelection.UnsupportedReason(camera, out var role).Length == 0 ? role.ToString() : null); }
                catch (Exception exception) { Logger.LogError("Render-order observer unavailable: " + exception); }
            }
        }

        private void Before(Camera camera)
        {
            if (camera == null) return;
            try
            {
                int id = camera.GetInstanceID();
                if (!_cameras.TryGetValue(id, out var record))
                {
                    if (_cameras.Count >= 128) return; // Bounded diagnostic; reset at scene load.
                    _cameras.Add(id, record = new Observed());
                }
                if (record.Pending) record.Unpaired++;
                if (record.Frame == Time.frameCount) record.Duplicates++;
                record.Frame = Time.frameCount; record.Pre++; record.Pending = true;
                string reason = UpscalingGameCameraSelection.UnsupportedReason(camera, out var role);
                if (reason.Length == 0) _motionPixels?.Before(camera, role.ToString());
                if (_inspectMotion && !_inventoryRequested && reason.Length == 0)
                {
                    _inventoryRequested = true;
                    _motion.Request();
                }
                string state = $"role={role}, reason={(reason.Length == 0 ? "eligible" : reason)}, type={camera.cameraType}, enabled={camera.isActiveAndEnabled}, target={(camera.targetTexture == null ? "display" : "texture")}, size={camera.pixelWidth}x{camera.pixelHeight}";
                if (state != record.State)
                {
                    record.State = state;
                    record.NextPipeline = 0;
                    Logger.LogInfo($"Gate A camera state: id={id}, frame={Time.frameCount}, {state}");
                }
                if (reason.Length == 0 && Time.realtimeSinceStartup >= record.NextPipeline)
                {
                    record.NextPipeline = Time.realtimeSinceStartup + 2;
                    string pipeline = _pipeline.Describe(camera);
                    if (pipeline != record.Pipeline)
                    {
                        record.Pipeline = pipeline;
                        Logger.LogInfo($"Gate A camera pipeline: id={id}, role={role}, {pipeline}");
                    }
                }
            }
            catch (Exception exception)
            {
                Logger.LogError("Camera observation stopped: " + exception);
                Stop();
            }
        }

        private void After(Camera camera)
        {
            _motionPixels?.After(camera);
            if (camera == null || !_cameras.TryGetValue(camera.GetInstanceID(), out var record)) return;
            record.Post++;
            if (!record.Pending || record.Frame != Time.frameCount) record.Unpaired++;
            record.Pending = false;
        }

        private void Update()
        {
            if (_subscribed && _motionPixels != null && Input.GetKeyDown(KeyCode.F8)) _motionPixels.Resample();
            // FSR diagnostic F9 toggles Hx order. Refresh bounded observation in the same run.
            if (_subscribed && Input.GetKeyDown(KeyCode.F9)) _renderOrder?.SceneBoundary();
            _motionPixels?.Tick();
            if (_subscribed) _renderOrder?.Tick();
            if (_subscribed && _inspectMotion)
            {
                try { _motion.Tick(message => Logger.LogInfo(message)); }
                catch (Exception exception) { _motion.Cancel(); Logger.LogError("Motion inventory stopped: " + exception); }
            }
            if (!_subscribed || Time.realtimeSinceStartup < _nextSummary) return;
            Summary("interval");
            _nextSummary = Time.realtimeSinceStartup + 15;
        }

        private void Summary(string phase)
        {
            foreach (var pair in _cameras)
            {
                var r = pair.Value;
                Logger.LogInfo($"Gate A camera counts: phase={phase}, id={pair.Key}, pre={r.Pre}, post={r.Post}, duplicatePre={r.Duplicates}, unpaired={r.Unpaired}, pending={r.Pending}, {r.State}");
            }
        }

        private void Loaded(Scene scene, LoadSceneMode mode)
        {
            Summary("scene-load");
            _cameras.Clear();
            _motion.Cancel(); _inventoryRequested = false;
            _motionPixels?.Dispose();
            _renderOrder?.SceneBoundary();
            Logger.LogInfo($"Gate A camera scene boundary: handle={scene.handle}, mode={mode}");
        }

        private void Stop()
        {
            if (!_subscribed) return;
            Camera.onPreCull -= Before;
            Camera.onPostRender -= After;
            SceneManager.sceneLoaded -= Loaded;
            _subscribed = false;
            _motion.Cancel();
            _motionPixels?.Dispose(); _motionPixels = null;
            _renderOrder?.Dispose(); _renderOrder = null;
            Summary("stop");
            _cameras.Clear();
            Logger.LogInfo("Gate A camera probe stopped. No live rendering correctness claim.");
        }
        private void OnDisable() => Stop();
        private void OnDestroy() => Stop();
    }
}
