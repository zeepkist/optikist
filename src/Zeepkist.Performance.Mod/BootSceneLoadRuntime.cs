using System;
using System.Collections.Generic;
using FMODUnity;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist;

internal static class BootSceneLoadRuntime
{
    private static readonly Dictionary<int, State> States = new Dictionary<int, State>();

    public static bool Update(LoadIntroScene2 loader)
    {
        int id = loader.GetInstanceID();
        if (!States.TryGetValue(id, out State state))
        {
            if (!FastGameLoadRuntime.LatchForLaunch())
                return true;
            state = new State(loader, Application.backgroundLoadingPriority);
            States.Add(id, state);
            PerformanceRuntime.Logger.LogInfo(
                $"Boot {loader.gameObject.scene.name} first update: {Time.realtimeSinceStartup:F2} s since Unity startup.");
        }
        if (state.UseVanilla)
            return true;
        if (state.StartupStarted) return false;
        bool nextIsIntro3 = loader.gameObject.scene.name == "IntroScene2" && loader.sceneName == "IntroScene3";
        if (nextIsIntro3 && !state.Route.Decided)
        {
            ConsolidatedLoadingView.Prepare();
            // Required preload frames also advance bundle/prefab preparation. Choose only
            // at the handoff boundary; never add a frame solely to wait for the UI.
            bool preloadsReady = PrepareBetaObjects(loader, state);
            if (!state.Route.TryDecide(preloadsReady, ConsolidatedLoadingView.Ready)) return false;
            LaunchDiagnostics.Mark(state.Route.Consolidated
                ? "Boot route: consolidated after preloads" : "Boot route: native, UI unavailable after preloads");
            if (!state.Route.Consolidated)
                ConsolidatedLoadingView.AbandonForLaunch();
        }
        if (nextIsIntro3 && state.Route.Consolidated)
        {
            state.StartupStarted = true;
            FastGameLoadRuntime.BeginInBootstrap(loader);
            return false;
        }
        if (state.Operation == null)
        {
            SetText(loader, "Preparing scene");
            state.PreviousPriority = Application.backgroundLoadingPriority;
            Application.backgroundLoadingPriority = ThreadPriority.High;
            state.SceneStartedAt = Time.realtimeSinceStartup;
            SetText(loader, "Loading game assets");
            try
            {
                state.Operation = SceneManager.LoadSceneAsync(loader.sceneName);
                PerformanceRuntime.Logger.LogInfo(
                    $"Boot {loader.sceneName} scene request: {(Time.realtimeSinceStartup - state.SceneStartedAt) * 1000f:F0} ms.");
                if (state.Operation == null)
                    throw new InvalidOperationException("Scene load returned no operation.");
                state.Operation.allowSceneActivation = false;
                LaunchDiagnostics.Mark("Scene request " + loader.sceneName);
            }
            catch (Exception exception)
            {
                Restore(state);
                ConsolidatedLoadingView.Release();
                state.UseVanilla = true;
                PerformanceRuntime.Logger.LogWarning(
                    $"Async boot scene failed: {exception.Message}");
                return true;
            }
        }

        // UI work is independent; never hold scene loading/activation for its completion.
        if (!nextIsIntro3) ConsolidatedLoadingView.Prepare();
        if (!state.SceneReadyObserved && state.Operation.progress >= .9f)
        {
            state.SceneReadyObserved = true;
            LaunchDiagnostics.Mark("Scene 90% " + loader.sceneName);
        }
        if (!state.SteamStarted)
        {
            if (loader.listenerToLoad != null)
            {
                if (!state.AudioStarted)
                {
                    state.AudioStarted = true;
                    state.AudioStartedAt = Time.realtimeSinceStartup;
                    loader.listenerToLoad.enabled = true;
                }
                bool timedOut = Time.realtimeSinceStartup - state.AudioStartedAt >= 10f;
                if (!RuntimeManager.HaveAllBanksLoaded && !timedOut)
                {
                    SetText(loader, "Loading audio");
                    return false;
                }
                PerformanceRuntime.Logger.LogInfo(
                    $"Boot audio wait: {(Time.realtimeSinceStartup - state.AudioStartedAt) * 1000f:F0} ms.");
                if (timedOut)
                    PerformanceRuntime.Logger.LogWarning("Audio readiness exceeded 10 seconds; continuing boot.");
                SetText(loader, "Initializing Steam");
                float steamStart = Time.realtimeSinceStartup;
                if (loader.steamManager != null && !loader.steamManager.activeSelf)
                    loader.steamManager.SetActive(true);
                PerformanceRuntime.Logger.LogInfo(
                    $"Boot Steam initialization: {(Time.realtimeSinceStartup - steamStart) * 1000f:F0} ms.");
            }
            state.SteamStarted = true;
        }

        if (!PrepareBetaObjects(loader, state)) return false;
        if (state.Operation.progress < 0.9f)
        {
            ConsolidatedLoadingView.Show(.25f * Mathf.Clamp01(state.Operation.progress / .9f),
                $"Loading game assets {Mathf.RoundToInt(state.Operation.progress / .9f * 100)}%");
            SetText(loader, $"Loading game assets {Mathf.RoundToInt(state.Operation.progress / 0.9f * 100f)}%");
            return false;
        }
        if (!state.ActivationRequested)
        {
            LaunchDiagnostics.Mark("Activation requested " + loader.sceneName);
            PerformanceRuntime.Logger.LogInfo(
                $"Boot {loader.sceneName} ready: {(Time.realtimeSinceStartup - state.SceneStartedAt) * 1000f:F0} ms.");
            SetText(loader, loader.sceneName == "IntroScene2" ? "Activating managers" : "Activating scene");
            state.ActivationStartedAt = Time.realtimeSinceStartup;
            state.ActivationRequested = true;
            state.Operation.allowSceneActivation = true;
        }

        if (state.Operation.isDone)
        {
            Restore(state);
            States.Remove(id);
        }
        return false;
    }

    private static bool PrepareBetaObjects(LoadIntroScene2 loader, State state)
    {
        // A frame barrier lets Start run on the object activated in the preceding Update.
        GameObject[] objects = loader.preloadObjects;
        int count = objects == null ? 0 : objects.Length;
        while (state.Preloads.TryNext(Time.frameCount, count, out int index))
        {
            GameObject target = objects![index];
            if (target == null || target.activeSelf) continue;
            SetText(loader, FastLoadLabel.Count("Preload", index + 1, count));
            float started = Time.realtimeSinceStartup;
            target.SetActive(true);
            state.Preloads.Activated(Time.frameCount);
            PerformanceRuntime.Logger.LogInfo($"Preload {target.name}: {(Time.realtimeSinceStartup - started) * 1000f:F0} ms.");
            return false;
        }
        bool ready = state.Preloads.Ready(Time.frameCount, count);
        if (ready && !state.PreloadsObserved)
        {
            state.PreloadsObserved = true;
            LaunchDiagnostics.Mark("Preloads ready " + loader.gameObject.scene.name);
        }
        return ready;
    }

    public static void SceneUnloaded(Scene scene)
    {
        var remove = new List<int>();
        foreach (KeyValuePair<int, State> pair in States)
        {
            if (pair.Value.Loader == null || pair.Value.Loader.gameObject.scene == scene)
            {
                Restore(pair.Value);
                remove.Add(pair.Key);
            }
        }
        foreach (int id in remove)
            States.Remove(id);
    }

    public static void Shutdown()
    {
        ConsolidatedLoadingView.Release();
        foreach (State state in States.Values)
        {
            if (state.Operation != null) state.Operation.allowSceneActivation = true;
            Restore(state);
        }
        States.Clear();
    }

    private static void Restore(State state)
    {
        if (!state.PriorityRestored)
        {
            Application.backgroundLoadingPriority = state.PreviousPriority;
            if (state.ActivationRequested)
                PerformanceRuntime.Logger.LogInfo(
                    $"Boot {state.SceneName} activation/teardown: {(Time.realtimeSinceStartup - state.ActivationStartedAt) * 1000f:F0} ms.");
            state.PriorityRestored = true;
        }
    }

    private static void SetText(LoadIntroScene2 loader, string text)
    {
        text = FastLoadText.Format(text);
        ConsolidatedLoadingView.Show(0, text);
        if (loader.preloadingText != null && loader.preloadingText.text != text)
        {
            loader.preloadingText.enableWordWrapping = false;
            loader.preloadingText.text = text;
        }
    }

    private sealed class State
    {
        public State(LoadIntroScene2 loader, ThreadPriority previousPriority)
        {
            Loader = loader;
            SceneName = loader.sceneName;
            PreviousPriority = previousPriority;
        }

        public LoadIntroScene2 Loader { get; }
        public string SceneName { get; }
        public ThreadPriority PreviousPriority { get; set; }
        public AsyncOperation? Operation { get; set; }
        public float SceneStartedAt { get; set; }
        public float AudioStartedAt { get; set; }
        public float ActivationStartedAt { get; set; }
        public bool AudioStarted { get; set; }
        public bool SteamStarted { get; set; }
        public bool ActivationRequested { get; set; }
        public bool PriorityRestored { get; set; }
        public bool UseVanilla { get; set; }
        public bool SceneReadyObserved { get; set; }
        public bool PreloadsObserved { get; set; }
        public BootUiRoute Route { get; } = new BootUiRoute();
        public bool StartupStarted { get; set; }
        public BetaPreloadSequence Preloads { get; } = new BetaPreloadSequence();
    }
}
