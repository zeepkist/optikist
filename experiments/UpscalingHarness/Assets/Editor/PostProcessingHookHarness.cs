using System;
using System.Reflection;
using UnityEngine;

public static class PostProcessingHookHarness
{
    public static void Validate()
    {
        Run("PostProcessingHookChecks");
    }
    public static void ValidateRender()
    {
        Run("PostProcessingRenderChecks");
    }
    public static void ValidateAntialiasing()
    {
        Run("PostProcessingRenderChecks", "ValidateAntialiasing");
    }
    public static void ValidateComposition()
    {
        Run("PostProcessingRenderChecks", "ValidateComposition", CompositionHarness.ValidatePostProcessedOutput);
    }
    private static void Run(string typeName, string methodName = "Validate", Action<RenderTexture> composeUi = null)
    {
        string[] args = Environment.GetCommandLineArgs();
        int harness = Array.IndexOf(args, "-hookHarnessAssembly");
        int shipped = Array.IndexOf(args, "-postProcessingAssembly");
        if (harness < 0 || harness + 1 >= args.Length || shipped < 0 || shipped + 1 >= args.Length)
            throw new ArgumentException("Missing hook test assembly arguments.");
        object[] parameters = composeUi == null ? new object[] { args[shipped + 1] } :
            new object[] { args[shipped + 1], composeUi };
        Assembly.LoadFrom(args[harness + 1]).GetType(typeName, true)
            .GetMethod(methodName).Invoke(null, parameters);
    }
}
