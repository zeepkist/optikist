#nullable disable
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist
{
    /// <summary>Opt-in main-thread reset notifications, independent of render
    /// callbacks. Never activates an upscaler or modifies game restart behaviour.</summary>
    public sealed class UpscalingGameResetSignals : IDisposable
    {
        private const string Id = "zeepcentraal.optikist.upscaling.game-resets";
        private static UpscalingGameResetSignals _current;
        private readonly Harmony _harmony = new Harmony(Id);
        private readonly Action<UpscalingResetReason> _invalidate;
        private bool _disposed;
        public int SceneGeneration { get; private set; }
        public Exception Failure { get; private set; }
        public UpscalingGameResetSignals(Action<UpscalingResetReason> invalidate)
        {
            if (_current != null) throw new InvalidOperationException("Upscaling reset signals already installed.");
            _invalidate = invalidate ?? throw new ArgumentNullException(nameof(invalidate));
            var restart = Require(typeof(GameMaster), "RestartLevel", Type.EmptyTypes);
            var spawn = Require(typeof(GameMaster), "SpawnPlayers", Type.EmptyTypes);
            var camera = Require(typeof(PlayerManager), "SetActiveCameraReference", new[] { typeof(int), typeof(Camera), typeof(Rigidbody) });
            try
            {
                _current = this;
                // Restart begins a coroutine. Signal both its request and the real
                // later spawn, not just the first method returning before respawn.
                _harmony.Patch(restart, postfix: new HarmonyMethod(typeof(UpscalingGameResetSignals), nameof(AfterWorldChange)));
                _harmony.Patch(spawn, postfix: new HarmonyMethod(typeof(UpscalingGameResetSignals), nameof(AfterWorldChange)));
                _harmony.Patch(camera, postfix: new HarmonyMethod(typeof(UpscalingGameResetSignals), nameof(AfterCameraChange)));
                SceneManager.sceneLoaded += SceneLoaded;
                SceneManager.sceneUnloaded += SceneUnloaded;
            }
            catch { Dispose(); throw; }
        }
        private static MethodInfo Require(Type type, string name, Type[] parameters)
        {
            var method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, parameters, null);
            if (method == null || method.ReturnType != typeof(void)) throw new NotSupportedException("Game reset method layout changed: " + type.Name + "." + name);
            return method;
        }
        private static void AfterWorldChange(GameMaster __instance)
        {
            var manager = PlayerManager.Instance;
            if (_current != null && manager != null && ReferenceEquals(manager.currentMaster, __instance))
                _current.Emit(UpscalingResetReason.Discontinuity);
        }
        private static void AfterCameraChange(PlayerManager __instance, int __0)
        {
            if (_current != null && __0 == 0 && ReferenceEquals(PlayerManager.Instance, __instance))
                _current.Emit(UpscalingResetReason.CameraChanged);
        }
        private void SceneLoaded(Scene scene, LoadSceneMode mode) => SceneChanged();
        private void SceneUnloaded(Scene scene) => SceneChanged();
        private void SceneChanged()
        {
            SceneGeneration = unchecked(SceneGeneration + 1);
            Emit(UpscalingResetReason.SceneChanged);
        }
        private void Emit(UpscalingResetReason reason)
        {
            if (Failure != null) return;
            try { _invalidate(reason); }
            catch (Exception error) { Failure = error; } // Never interrupt game spawning/camera selection.
        }
        public void Dispose()
        {
            if (_disposed) return;
            SceneManager.sceneLoaded -= SceneLoaded; SceneManager.sceneUnloaded -= SceneUnloaded;
            _harmony.UnpatchSelf();
            if (ReferenceEquals(_current, this)) _current = null;
            _disposed = true;
        }
    }
}
