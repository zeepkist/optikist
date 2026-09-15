using System;
using System.Reflection;
using UnityEngine;
using ZeepCentraal.Optikist;

public static class PresentationPlayer
{
    public static ColorSpace RequestedColourSpace()
    {
        string requested = Argument("-presentationColourSpace");
        if (requested == "Gamma") return ColorSpace.Gamma;
        if (requested == "Linear") return ColorSpace.Linear;
        throw new ArgumentException("Presentation colour space must be Gamma or Linear.");
    }

    public static string Argument(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, name);
        if (index < 0 || index + 1 >= args.Length) throw new ArgumentException("Missing " + name);
        return args[index + 1];
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Start()
    {
        if (Application.isEditor) return;
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-presentationResize") >= 0)
        {
            new GameObject("Presentation resize runner").AddComponent<PresentationResizeRunner>();
            return;
        }
        StartSequence(success => Application.Quit(success ? 0 : 1));
    }

    public static void StartSequence(Action<bool> completed)
    {
        GameplayPresentationOrderCheck.Run(success =>
        {
            if (success) StartValidatedSequence(completed);
            else completed(false);
        });
    }

    private static void StartValidatedSequence(Action<bool> completed)
    {
        object session = null;
        try
        {
            var expectedColourSpace = RequestedColourSpace();
            if (QualitySettings.activeColorSpace != expectedColourSpace)
                throw new InvalidOperationException($"Presentation colour-space mismatch: requested={expectedColourSpace}, active={QualitySettings.activeColorSpace}");
            Debug.Log($"Presentation colour-space contract PASSED: {expectedColourSpace}.");
            if (Application.isBatchMode) throw new InvalidOperationException("Presentation requires a windowed player, not batch mode.");
            if (Application.unityVersion != "2021.3.10f1") throw new InvalidOperationException("Wrong presentation player Unity version.");
            Application.runInBackground = true;
            Type type = Assembly.LoadFrom(Argument("-hookHarnessAssembly")).GetType("PostProcessingLoopSession", true);
            session = Activator.CreateInstance(type, new object[] { Argument("-postProcessingAssembly") });
            type.GetMethod("ConfigureAutomatic").Invoke(session, null);
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-hxNativeTrial") >= 0) type.GetMethod("ConfigureHxTrial").Invoke(session, null);
            var sequence = new GameObject("Standalone presentation sequence").AddComponent<TemporalSequence>();
            sequence.UseCoordinator = sequence.AutomaticPostProcessing = sequence.PresentBackbuffer = true;
            sequence.Completed = success =>
            {
                UnityEngine.Object.Destroy(sequence.gameObject);
                completed(success);
            };
            sequence.InitializePostProcessing = (Action<Camera>)Delegate.CreateDelegate(typeof(Action<Camera>), session, "Initialize");
            sequence.PreparePostProcessing = (Action<int, int, int>)Delegate.CreateDelegate(typeof(Action<int, int, int>), session, "Prepare");
            sequence.RenderPostProcessing = (Action<RenderTexture>)Delegate.CreateDelegate(typeof(Action<RenderTexture>), session, "RenderImage");
            sequence.ValidatePostProcessing = (Action)Delegate.CreateDelegate(typeof(Action), session, "Validate");
            sequence.DisposePostProcessing = (Action)Delegate.CreateDelegate(typeof(Action), session, "Dispose");
            sequence.GetPostProcessedOutput = (Func<RenderTexture>)Delegate.CreateDelegate(typeof(Func<RenderTexture>), session, "GetOutput");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-fsrBundle") >= 0)
            {
                var bundle = new Fsr31ShaderBundle(Argument("-fsrBundle"), Argument("-fsrBundleSha256"));
                try { FsrSceneSession.Attach(sequence, session, bundle.Shaders, bundle.Preparation, bundle.Dispose); }
                catch { bundle.Dispose(); throw; }
                Debug.Log("FSR presentation bundle verified; real FSR reconstruction selected.");
            }
            sequence.CreateLoopUi = camera => LoopUiComposition.Create(camera, (ui, owned) =>
            {
                CompositionUiFixture.CreateUi(ui, owned, out Color[] expected);
                return expected;
            });
            Debug.Log($"Presentation player started: {SystemInfo.graphicsDeviceType}, {Screen.width}x{Screen.height}");
        }
        catch (Exception exception)
        {
            (session as IDisposable)?.Dispose();
            Debug.LogException(exception);
            completed(false);
        }
    }
}
