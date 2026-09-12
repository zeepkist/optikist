using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class TemporalSequenceRunner
{
    private const string Pending = "Optikist.TemporalSequence.Pending";
    static TemporalSequenceRunner()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    public static void Validate()
    {
        Begin("Temporal");
    }

    public static void ValidateNative()
    {
        Begin("Native");
    }

    public static void ValidateCoordinator()
    {
        Begin("CoordinatorRender");
    }
    public static void ValidateFsrScene() => Begin("FsrScene");
    public static void ValidateFsrPostProcessing() => Begin("FsrPostProcessing");

    public static void ValidatePostProcessingLoop() => Begin("PostProcessingLoop");
    public static void ValidatePostProcessingLoopUi() => Begin("PostProcessingLoopUi");
    public static void ValidatePostProcessingAutomatic() => Begin("PostProcessingAutomatic");
    public static void ValidatePostProcessingPresentation() => Begin("PostProcessingPresentation");

    private static void Begin(string gate)
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Run temporal sequence through the batch harness script.");
        UpscalingHarnessBuilder.Validate();
        // A fresh empty scene prevents the depth test's lighting/objects becoming temporal fixtures.
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetBool(Pending, true);
        SessionState.SetString(Pending + ".Gate", gate);
        if (gate == "FsrPostProcessing" || gate == "PostProcessingLoop" || gate == "PostProcessingLoopUi" || gate == "PostProcessingAutomatic" || gate == "PostProcessingPresentation")
        {
            string[] args = Environment.GetCommandLineArgs();
            foreach (string key in new[] { "-postProcessingAssembly", "-hookHarnessAssembly" })
            {
                int index = Array.IndexOf(args, key);
                if (index < 0 || index + 1 >= args.Length) throw new ArgumentException("Missing " + key);
                SessionState.SetString(Pending + key, args[index + 1]);
            }
        }
        EditorApplication.isPlaying = true;
    }

    private static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (!SessionState.GetBool(Pending, false)) return;
        if (state == PlayModeStateChange.EnteredPlayMode)
        {
            SessionState.SetBool(Pending, false);
            if (SessionState.GetString(Pending + ".Gate", "Temporal") == "Native")
            {
                var probe = new GameObject("Native access runner").AddComponent<NativeAccessProbe>();
                probe.Completed = success => EditorApplication.Exit(success ? 0 : 1);
            }
            else
            {
                var sequence = new GameObject("Temporal sequence runner").AddComponent<TemporalSequence>();
                sequence.UseCoordinator = SessionState.GetString(Pending + ".Gate", "Temporal") == "CoordinatorRender";
                sequence.Completed = success => EditorApplication.Exit(success ? 0 : 1);
                string gate = SessionState.GetString(Pending + ".Gate", "Temporal");
                sequence.CameraRotationChecks = gate == "Temporal";
                if (gate == "FsrScene")
                {
                    var assets = ScriptableObject.CreateInstance<FidelityFX.FSR3.Fsr3UpscalerAssets>();
                    typeof(FidelityFX.FSR3.Fsr3UpscalerAssets).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(assets, null);
                    var session = new FsrSceneSession(assets.shaders, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
                    sequence.FsrScene = true; sequence.UseCoordinator = true; sequence.CameraRotationChecks = true;
                    sequence.InitializePostProcessing = session.Initialize;
                    sequence.PreparePostProcessing = session.Prepare;
                    sequence.RenderPostProcessing = session.Render;
                    sequence.ValidatePostProcessing = session.Validate;
                    sequence.ValidatePreparedInputs = session.ValidateInputs;
                    sequence.DisposePostProcessing = () => { session.Dispose(); UnityEngine.Object.DestroyImmediate(assets); };
                }
                if (gate == "FsrPostProcessing" || gate == "PostProcessingLoop" || gate == "PostProcessingLoopUi" || gate == "PostProcessingAutomatic" || gate == "PostProcessingPresentation")
                {
                    object session = null;
                    try
                    {
                        Type type = Assembly.LoadFrom(SessionState.GetString(Pending + "-hookHarnessAssembly", ""))
                            .GetType("PostProcessingLoopSession", true);
                        session = Activator.CreateInstance(type, new object[] { SessionState.GetString(Pending + "-postProcessingAssembly", "") });
                        sequence.PresentBackbuffer = gate == "PostProcessingPresentation";
                        sequence.AutomaticPostProcessing = gate == "FsrPostProcessing" || gate == "PostProcessingAutomatic" || sequence.PresentBackbuffer;
                        if (sequence.AutomaticPostProcessing) type.GetMethod("ConfigureAutomatic").Invoke(session, null);
                        sequence.UseCoordinator = true;
                        sequence.InitializePostProcessing = (Action<Camera>)Delegate.CreateDelegate(typeof(Action<Camera>), session, "Initialize");
                        sequence.PreparePostProcessing = (Action<int, int, int>)Delegate.CreateDelegate(typeof(Action<int, int, int>), session, "Prepare");
                        sequence.RenderPostProcessing = (Action<RenderTexture>)Delegate.CreateDelegate(typeof(Action<RenderTexture>), session, "RenderImage");
                        sequence.ValidatePostProcessing = (Action)Delegate.CreateDelegate(typeof(Action), session, "Validate");
                        sequence.DisposePostProcessing = (Action)Delegate.CreateDelegate(typeof(Action), session, "Dispose");
                        if (gate == "FsrPostProcessing")
                        {
                            var assets = ScriptableObject.CreateInstance<FidelityFX.FSR3.Fsr3UpscalerAssets>();
                            typeof(FidelityFX.FSR3.Fsr3UpscalerAssets).GetMethod("Reset", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(assets, null);
                            var fsr = new FsrSceneSession(assets.shaders, AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/FsrPrepare.compute"));
                            type.GetMethod("ConfigureReconstruction").Invoke(session, new object[] {
                                (Action<UnityEngine.Rendering.CommandBuffer, UnityEngine.Rendering.RenderTargetIdentifier, RenderTexture>)fsr.Record,
                                (Action<RenderTexture, RenderTexture>)fsr.ValidatePresented });
                            var init = sequence.InitializePostProcessing; var prepare = sequence.PreparePostProcessing;
                            var validate = sequence.ValidatePostProcessing; var dispose = sequence.DisposePostProcessing;
                            sequence.InitializePostProcessing = camera => { init(camera); fsr.Initialize(camera); };
                            sequence.PreparePostProcessing = (w, h, frame) => { fsr.Prepare(w, h, frame); prepare(w, h, frame); };
                            sequence.ValidatePostProcessing = () => { validate(); fsr.Validate(); };
                            sequence.DisposePostProcessing = () => { dispose(); fsr.Dispose(); UnityEngine.Object.DestroyImmediate(assets); };
                            sequence.FsrPostProcessing = true; sequence.CameraRotationChecks = true;
                            sequence.ValidatePreparedInputs = fsr.ValidateInputs;
                            sequence.GetRasterSource = (Func<RenderTexture>)Delegate.CreateDelegate(typeof(Func<RenderTexture>), session, "GetSceneInput");
                        }
                        if (gate == "PostProcessingLoopUi" || sequence.AutomaticPostProcessing)
                        {
                            sequence.GetPostProcessedOutput = (Func<RenderTexture>)Delegate.CreateDelegate(typeof(Func<RenderTexture>), session, "GetOutput");
                            sequence.CreateLoopUi = camera => LoopUiComposition.Create(camera, (ui, owned) =>
                            {
                                CompositionHarness.CreateUi(ui, owned, out Color[] expected);
                                return expected;
                            });
                        }
                    }
                    catch (Exception exception)
                    {
                        (session as IDisposable)?.Dispose();
                        Debug.LogException(exception);
                        EditorApplication.Exit(1);
                    }
                }
            }
        }
    }
}
