using System;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace ZeepCentraal.Optikist;

internal static class ConsolidatedLoadingView
{
    private static AssetBundleCreateRequest? _bundleRequest;
    private static AssetBundleRequest? _prefabRequest;
    private static AssetBundle? _bundle;
    private static GameObject? _root;
    private static TMP_Text? _status;
    private static Slider? _slider;
    private static Image? _secondaryFill;
    private static bool _failed;
    private static AsyncOperation? _destination;
    private static string? _destinationName;
    private static float _progress;
    private static RectTransform? _statusRect;
    private static IDisposable? _bundleTiming;
    private static IDisposable? _prefabTiming;
    internal static bool Ready => _root != null;

    // 0 pending; 1 validated; -1 unavailable. Never wait synchronously for the bundle.
    internal static int Prepare()
    {
        if (_failed) return -1;
        if (Ready) return 1;
        try
        {
            if (_bundleRequest == null)
            {
                string path = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!, "ZeepCentraal.Optikist.loading");
                if (!File.Exists(path)) throw new FileNotFoundException("Loading UI bundle missing; retaining vanilla scenes.");
                _bundleTiming = LaunchDiagnostics.Measure("UI bundle load");
                _bundleRequest = AssetBundle.LoadFromFileAsync(path);
                return 0;
            }
            if (!_bundleRequest.isDone) return 0;
            _bundleTiming?.Dispose(); _bundleTiming = null;
            _bundle = _bundleRequest.assetBundle;
            if (_bundle == null) throw new InvalidOperationException("Loading UI bundle is incompatible.");
            if (_prefabRequest == null)
            {
                _prefabTiming = LaunchDiagnostics.Measure("UI prefab load");
                _prefabRequest = _bundle.LoadAssetAsync<GameObject>("Assets/Generated/Loading.prefab");
                return 0;
            }
            if (!_prefabRequest.isDone) return 0;
            _prefabTiming?.Dispose(); _prefabTiming = null;
            using var validationTiming = LaunchDiagnostics.Measure("UI validation and setup");
            var prefab = _prefabRequest.asset as GameObject;
            if (prefab == null || prefab.GetComponentInChildren<TMP_Text>(true)?.font == null ||
                prefab.GetComponentInChildren<Slider>(true)?.handleRect == null)
                throw new InvalidOperationException("Loading UI contract invalid.");
            if (prefab.GetComponentInChildren<TMP_Text>(true).fontSharedMaterial?.shader?.name != "TextMeshPro/Distance Field")
                throw new InvalidOperationException("Loading font shader missing.");
            if (!prefab.GetComponentInChildren<TMP_Text>(true).fontSharedMaterial.shader.isSupported)
                throw new InvalidOperationException("Loading font shader unsupported by this graphics device.");
            // No game scripts, cameras, sounds, or initialization callbacks are permitted in this prefab.
            foreach (Component component in prefab.GetComponentsInChildren<Component>(true))
                if (!(component is Transform) && !(component is Canvas) && !(component is CanvasRenderer) &&
                    !(component is CanvasScaler) && !(component is Image) && !(component is Slider) &&
                    !(component is TMP_Text)) throw new InvalidOperationException("Unexpected loading prefab component.");
            using (LaunchDiagnostics.Measure("UI instantiation"))
                _root = UnityEngine.Object.Instantiate(prefab);
            UnityEngine.Object.DontDestroyOnLoad(_root);
            _status = _root.GetComponentInChildren<TMP_Text>(true);
            _statusRect = _status.rectTransform;
            _slider = _root.GetComponentInChildren<Slider>(true);
            foreach (Image image in _root.GetComponentsInChildren<Image>(true))
                if (image.name == "SecondaryFill") _secondaryFill = image;
            if (_secondaryFill == null) throw new InvalidOperationException("Loading fill binding missing.");
            SceneManager.sceneLoaded += SceneLoaded;
            Show(0, "Preparing game load");
            PerformanceRuntime.Logger.LogInfo("Consolidated vanilla-style loading UI ready.");
            LaunchDiagnostics.Mark("UI ready");
            return 1;
        }
        catch (Exception exception)
        {
            PerformanceRuntime.Logger.LogWarning($"Consolidated loading fallback: {exception.Message}");
            Release(); _failed = true; return -1;
        }
    }

    internal static void Show(float progress, string rows)
    {
        if (!Ready) return;
        _progress = Mathf.Max(_progress, Mathf.Clamp01(progress));
        _slider!.value = _progress;
        _secondaryFill!.fillAmount = _progress;
        int count = 1;
        foreach (char character in rows) if (character == '\n') count++;
        // Keep the vanilla one-label rectangle; expand upwards only for concurrent rows.
        _statusRect!.anchorMin = new Vector2(.2f, .47f);
        _statusRect.anchorMax = new Vector2(.8f, Mathf.Min(.96f, .58f + (count - 1) * .07f));
        _status!.enableAutoSizing = count > 1;
        _status.fontSizeMin = 22; _status.fontSizeMax = 1920 * .033f;
        _status.text = rows;
    }

    internal static void LoadDestination(string sceneName)
    {
        _destinationName = sceneName;
        Show(.95f, sceneName == "IntroScene3" ? "Loading intro" : "Loading main menu");
        _destination = SceneManager.LoadSceneAsync(sceneName);
        if (_destination == null) throw new InvalidOperationException("Destination scene request failed.");
    }

    internal static void Tick()
    {
        if (_destination != null && Ready)
            Show(.95f + .05f * Mathf.Clamp01(_destination.progress / .9f),
                _destinationName == "IntroScene3" ? "Loading intro" :
                _destinationName == "Online Lobby" ? "Loading friend lobby" : "Loading main menu");
    }

    private static void SceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == "IntroScene2" || scene.name == "IntroScene") return;
        Release();
    }

    internal static void AbandonForLaunch()
    {
        _failed = true;
        Release();
    }

    internal static void Release()
    {
        _bundleTiming?.Dispose(); _bundleTiming = null;
        _prefabTiming?.Dispose(); _prefabTiming = null;
        SceneManager.sceneLoaded -= SceneLoaded;
        if (_root != null) { _root.SetActive(false); UnityEngine.Object.Destroy(_root); }
        _root = null; _slider = null; _status = null; _statusRect = null; _secondaryFill = null;
        // Unload pending requests too once Unity completes them; never retain late completions on unload.
        if (_prefabRequest != null && !_prefabRequest.isDone)
        {
            AssetBundle? pendingBundle = _bundle;
            _prefabRequest.completed += operation => pendingBundle?.Unload(true);
        }
        else if (_bundleRequest != null && !_bundleRequest.isDone)
            _bundleRequest.completed += operation => ((AssetBundleCreateRequest)operation).assetBundle?.Unload(true);
        else (_bundle ?? _bundleRequest?.assetBundle)?.Unload(true);
        _bundle = null; _bundleRequest = null; _prefabRequest = null;
        _destination = null; _destinationName = null; _progress = 0;
    }
}
