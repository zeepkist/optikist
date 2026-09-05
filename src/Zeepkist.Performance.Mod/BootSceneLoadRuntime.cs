using System;
using System.Collections.Generic;
using FMODUnity;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ZeepCentraal.ZeepkistPerformance;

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
            state = new State(loader, Application.backgroundLoadingPriority, Time.realtimeSinceStartup);
            States.Add(id, state);
        }
        if (state.UseVanilla)
            return true;
        if (state.CreatedFrame == Time.frameCount)
        {
            SetText(loader, loader.listenerToLoad == null ? "Preparing scene loading" : "Initializing audio banks");
            return false;
        }

        if (state.Operation == null)
        {
            if (loader.listenerToLoad != null && !state.SteamStarted)
            {
                SetText(loader, "Initializing audio banks");
                if (!loader.listenerToLoad.enabled)
                    loader.listenerToLoad.enabled = true;
                if (!state.AudioStarted)
                {
                    state.AudioStarted = true;
                    state.AudioFrame = Time.frameCount;
                    return false;
                }
                if (Time.frameCount == state.AudioFrame)
                    return false;
                bool timedOut = Time.realtimeSinceStartup - state.StartedAt >= 10f;
                if (!RuntimeManager.HaveAllBanksLoaded && !timedOut)
                    return false;
                if (timedOut)
                    PerformanceRuntime.Logger.LogWarning("Audio bank readiness exceeded 10 seconds; continuing boot.");
                SetText(loader, "Initializing Steam");
                if (loader.steamManager != null && !loader.steamManager.activeSelf)
                    loader.steamManager.SetActive(true);
                state.SteamStarted = true;
                state.SteamFrame = Time.frameCount;
                return false;
            }

            if (state.SteamStarted && Time.frameCount - state.SteamFrame < 3)
                return false;

            state.PreviousPriority = Application.backgroundLoadingPriority;
            Application.backgroundLoadingPriority = ThreadPriority.Low;
            SetText(loader, "Loading " + loader.sceneName);
            try
            {
                state.Operation = SceneManager.LoadSceneAsync(loader.sceneName);
            }
            catch (Exception exception)
            {
                Restore(state);
                state.UseVanilla = true;
                PerformanceRuntime.Logger.LogWarning(
                    $"Async boot-scene loading failed; using vanilla scene load: {exception.Message}");
                return true;
            }
            if (state.Operation == null)
            {
                Restore(state);
                state.UseVanilla = true;
                return true;
            }
            state.Operation.allowSceneActivation = false;
            return false;
        }

        if (state.Operation.progress < 0.9f)
        {
            SetText(loader, $"Loading {loader.sceneName} — {Mathf.RoundToInt(state.Operation.progress / 0.9f * 100f)}%");
            return false;
        }

        if (!state.ActivationRequested)
        {
            SetText(loader, "Activating " + loader.sceneName);
            state.ActivationRequested = true;
            state.Operation.allowSceneActivation = true;
            return false;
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
        foreach (State state in States.Values)
            Restore(state);
        States.Clear();
    }

    private static void Restore(State state)
    {
        if (!state.PriorityRestored)
        {
            Application.backgroundLoadingPriority = state.PreviousPriority;
            state.PriorityRestored = true;
        }
    }

    private static void SetText(LoadIntroScene2 loader, string text)
    {
        if (loader.preloadingText != null && loader.preloadingText.text != text)
            loader.preloadingText.text = text;
    }

    private sealed class State
    {
        public State(LoadIntroScene2 loader, ThreadPriority previousPriority, float startedAt)
        {
            Loader = loader;
            PreviousPriority = previousPriority;
            StartedAt = startedAt;
            CreatedFrame = Time.frameCount;
        }

        public LoadIntroScene2 Loader { get; }
        public ThreadPriority PreviousPriority { get; set; }
        public float StartedAt { get; }
        public int CreatedFrame { get; }
        public AsyncOperation? Operation { get; set; }
        public bool AudioStarted { get; set; }
        public int AudioFrame { get; set; }
        public bool SteamStarted { get; set; }
        public int SteamFrame { get; set; }
        public bool ActivationRequested { get; set; }
        public bool PriorityRestored { get; set; }
        public bool UseVanilla { get; set; }
    }
}
