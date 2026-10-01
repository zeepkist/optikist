using System;
using System.Collections.Generic;
using FMODUnity;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.Optikist;

internal static class BootSceneLoadRuntime
{
    private static readonly Dictionary<int, State> States = new Dictionary<int, State>();

    private static readonly FieldInfo AsyncField = AccessTools.Field(typeof(LoadIntroScene2), "asyncLoad");
    private static readonly FieldInfo DidLoadField = AccessTools.Field(typeof(LoadIntroScene2), "didLoad");
    private static readonly FieldInfo ActivatedField = AccessTools.Field(typeof(LoadIntroScene2), "allowedActivation");
    private static readonly FieldInfo FramesField = AccessTools.Field(typeof(LoadIntroScene2), "frames");
    private static readonly FieldInfo StepField = AccessTools.Field(typeof(LoadIntroScene2), "preloadStep");
    private static readonly FieldInfo WaitField = AccessTools.Field(typeof(LoadIntroScene2), "preloadWaitCounter");
    private static readonly FieldInfo DoneField = AccessTools.Field(typeof(LoadIntroScene2), "alldoneticker");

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
        if (!state.StartupStarted && !FastGameLoadRuntime.IsEnabledForLaunch)
        {
            Restore(state);
            ConsolidatedLoadingView.Release();
            state.UseVanilla = true;
            return true;
        }
        if (state.StartupStarted) return false;
        int frames = (int)FramesField.GetValue(loader) + 1;
        FramesField.SetValue(loader, frames);
        if (frames <= 2) return false;
        if (state.Operation == null && !state.UiPreflightComplete)
        {
            SetText(loader, "Preparing loading UI");
            int preparation = ConsolidatedLoadingView.Prepare();
            if (preparation == 0) return false;
            state.UiPreflightComplete = true;
            state.UiReadyFrame = Time.frameCount;
            return false;
        }
        if (state.Operation == null && Time.frameCount == state.UiReadyFrame) return false;
        bool bootstrap = ConsolidatedLoadingView.Ready && loader.gameObject.scene.name == "IntroScene2" &&
            loader.sceneName == "IntroScene3";
        if (!bootstrap && state.Operation == null)
        {
            SetText(loader, "Preparing scene");
            // Give the existing vanilla loading text a frame before native loading work.
            if (Time.frameCount == state.CreatedFrame) return false;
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
                AsyncField.SetValue(loader, state.Operation);
                DidLoadField.SetValue(loader, true);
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

        // Resume the serialized sequence exactly where vanilla left it.
        if (state.Preloads == null)
            state.Preloads = new BootPreloadSequence((int)StepField.GetValue(loader), (int)WaitField.GetValue(loader));
        try
        {
            int activation = state.Preloads.Tick(loader.preloadObjects?.Length ?? 0, loader.preloadWaitFrames);
            if (activation >= 0)
            {
                GameObject item = loader.preloadObjects![activation];
                if (item != null)
                {
                    SetText(loader, "Preloading " + item.name);
                    item.SetActive(true);
                }
            }
            StepField.SetValue(loader, state.Preloads.Step);
            WaitField.SetValue(loader, state.Preloads.WaitCounter);
            DoneField.SetValue(loader, state.Preloads.CompletedFrames);
        }
        catch (Exception exception)
        {
            Restore(state);
            // Vanilla resumes this same async request after the remaining preloads.
            ConsolidatedLoadingView.Release();
            state.UseVanilla = true;
            PerformanceRuntime.Logger.LogWarning($"Boot preload failed; restoring vanilla: {exception.GetBaseException().Message}");
            return true;
        }
        if (!state.Preloads.Ready) return false;
        if (bootstrap)
        {
            state.StartupStarted = true;
            FastGameLoadRuntime.BeginInBootstrap(loader);
            return false;
        }

        if (state.Operation!.progress < 0.9f)
        {
            ConsolidatedLoadingView.Show(.25f * Mathf.Clamp01(state.Operation.progress / .9f),
                $"Loading game assets {Mathf.RoundToInt(state.Operation.progress / .9f * 100)}%");
            SetText(loader, $"Loading game assets {Mathf.RoundToInt(state.Operation.progress / 0.9f * 100f)}%");
            return false;
        }
        if (!state.ActivationRequested)
        {
            PerformanceRuntime.Logger.LogInfo(
                $"Boot {loader.sceneName} ready: {(Time.realtimeSinceStartup - state.SceneStartedAt) * 1000f:F0} ms.");
            SetText(loader, loader.sceneName == "IntroScene2" ? "Activating managers" : "Activating scene");
            state.ActivationStartedAt = Time.realtimeSinceStartup;
            state.ActivationRequested = true;
            state.Operation.allowSceneActivation = true;
            ActivatedField.SetValue(loader, true);
        }

        if (state.Operation.isDone)
        {
            Restore(state);
            States.Remove(id);
        }
        return false;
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
            // Vanilla owns the same operation and activates it after its remaining preloads.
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
        public int CreatedFrame { get; } = Time.frameCount;
        public int UiReadyFrame { get; set; } = -1;
        public bool UiPreflightComplete { get; set; }
        public bool StartupStarted { get; set; }
        public BootPreloadSequence? Preloads { get; set; }
    }
}
