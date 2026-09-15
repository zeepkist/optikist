using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class PresentationPlayerBuilder
{
    public static void Build()
    {
        if (Application.unityVersion != "2021.3.10f1") throw new InvalidOperationException("Use Unity 2021.3.10f1.");
        string output = PresentationPlayer.Argument("-presentationPlayer");
        var colourSpace = PresentationPlayer.RequestedColourSpace();
        var previousColourSpace = PlayerSettings.colorSpace;
        const BuildTarget target = BuildTarget.StandaloneWindows64;
        const BuildTargetGroup group = BuildTargetGroup.Standalone;
        var previousApis = PlayerSettings.GetGraphicsAPIs(target);
        bool previousDefault = PlayerSettings.GetUseDefaultGraphicsAPIs(target);
        var previousBackend = PlayerSettings.GetScriptingBackend(group);
        var previousStrip = PlayerSettings.GetManagedStrippingLevel(group);
        bool previousEngineStrip = PlayerSettings.stripEngineCode;
        // Shader.Find calls and reflection-loaded assemblies require explicit retention.
        var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset")[0]);
        var shaders = settings.FindProperty("m_AlwaysIncludedShaders");
        var previousShaders = Enumerable.Range(0, shaders.arraySize).Select(i => shaders.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
        string scenePath = "Assets/Presentation-" + Guid.NewGuid().ToString("N") + ".unity";
        try
        {
            PlayerSettings.colorSpace = colourSpace;
            string[] names = { "Standard", "UI/Default", "Hidden/UnityOutline", "Hidden/Optikist/CompositionFixture", "Hidden/Optikist/GateA/HxCompositeFixture", "Hidden/Optikist/TemporalProbe", "Hidden/Optikist/GateA/LegacyCopy", "Hidden/Optikist/GateA/PostProcessCopy" };
            foreach (string name in names)
            {
                var shader = Shader.Find(name);
                if (shader == null) throw new InvalidOperationException("Missing player shader: " + name);
                int index = shaders.arraySize++;
                shaders.GetArrayElementAtIndex(index).objectReferenceValue = shader;
            }
            settings.ApplyModifiedPropertiesWithoutUndo();
            PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
            PlayerSettings.SetGraphicsAPIs(target, new[] { SystemInfo.graphicsDeviceType });
            PlayerSettings.SetScriptingBackend(group, ScriptingImplementation.Mono2x);
            PlayerSettings.SetManagedStrippingLevel(group, ManagedStrippingLevel.Disabled);
            PlayerSettings.stripEngineCode = false;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            if (!EditorSceneManager.SaveScene(scene, scenePath)) throw new InvalidOperationException("Cannot save player fixture scene.");
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scenePath }, locationPathName = output, target = target,
                options = BuildOptions.Development
            });
            if (report.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Presentation player build failed: " + report.summary.result);
            Debug.Log("Presentation player build PASSED.");
        }
        finally
        {
            PlayerSettings.SetGraphicsAPIs(target, previousApis);
            PlayerSettings.SetUseDefaultGraphicsAPIs(target, previousDefault);
            PlayerSettings.SetScriptingBackend(group, previousBackend);
            PlayerSettings.SetManagedStrippingLevel(group, previousStrip);
            PlayerSettings.stripEngineCode = previousEngineStrip;
            PlayerSettings.colorSpace = previousColourSpace;
            shaders.arraySize = previousShaders.Length;
            for (int i = 0; i < previousShaders.Length; i++) shaders.GetArrayElementAtIndex(i).objectReferenceValue = previousShaders[i];
            settings.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.DeleteAsset(scenePath); // Only this invocation's GUID-named generated scene.
        }
    }
}
