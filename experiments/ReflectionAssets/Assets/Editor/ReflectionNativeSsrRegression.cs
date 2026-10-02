using System;
using System.Reflection;
using System.Linq;
using HarmonyLib;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.PostProcessing;
using ZeepCentraal.Optikist;
using Object = UnityEngine.Object;

public static class ReflectionNativeSsrRegression
{
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException("Native SSR fixture: " + message); }
    public static void Run(Camera camera, Shader hybridShader)
    {
        var rendererType=typeof(PostProcessLayer).Assembly.GetType("UnityEngine.Rendering.PostProcessing.ScreenSpaceReflectionsRenderer",true);
        var volume=AccessTools.Method(typeof(PostProcessLayer),"UpdateVolumeSystem",new[]{typeof(Camera),typeof(CommandBuffer)});
        var render=AccessTools.Method(rendererType,"Render",new[]{typeof(PostProcessRenderContext)});
        var harmony=new Harmony("optikist.native.ssr.fixture");
        var resources=ScriptableObject.CreateInstance<PostProcessResources>();
        resources.shaders=new PostProcessResources.Shaders { screenSpaceReflections=hybridShader };
        resources.shaders.copy=Shader.Find("Hidden/Optikist/FixtureCopy");
        AccessTools.Method(typeof(RuntimeUtilities),"UpdateResources").Invoke(null,new object[]{resources});
        resources.computeShaders=new PostProcessResources.ComputeShaders {
            gaussianDownsample=AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/Editor/ReflectionFixtureDownsample.compute") };
        var noise=new Texture2D(16,16,TextureFormat.RGBA32,false); noise.Apply(); resources.blueNoise256=new[]{noise};
        var settings=ScriptableObject.CreateInstance<ScreenSpaceReflections>();
        var renderer=(PostProcessEffectRenderer)Activator.CreateInstance(rendererType,true);
        rendererType.GetMethod("SetSettings",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(renderer,new object[]{settings});
        var commands=new CommandBuffer(); var sheets=new PropertySheetFactory();
        var source=new RenderTexture(64,64,0,RenderTextureFormat.ARGBHalf); source.Create();
        var destination=new RenderTexture(64,64,0,RenderTextureFormat.ARGBHalf); destination.Create();
        var context=new PostProcessRenderContext { camera=camera,command=commands,source=source,destination=destination,sourceFormat=RenderTextureFormat.ARGBHalf };
        typeof(PostProcessRenderContext).GetProperty("resources").SetValue(context,resources);
        typeof(PostProcessRenderContext).GetProperty("propertySheets").SetValue(context,sheets);
        var inactive=new GameObject("Native SSR Contract Fixture"); inactive.SetActive(false);
        var layer=inactive.AddComponent<PostProcessLayer>();
        bool wasEnabled=camera.enabled; camera.enabled=true;
        try
        {
            harmony.Patch(volume,new HarmonyMethod(AccessTools.Method(typeof(HybridReflectionRuntime),"VolumePrefix")),
                new HarmonyMethod(AccessTools.Method(typeof(HybridReflectionRuntime),"VolumePostfix")),null,null,null);
            harmony.Patch(render,new HarmonyMethod(AccessTools.Method(typeof(HybridReflectionRuntime),"RenderPrefix")),
                new HarmonyMethod(AccessTools.Method(typeof(HybridReflectionRuntime),"RenderPostfix")),null,
                new HarmonyMethod(AccessTools.Method(typeof(HybridReflectionRuntime),"RenderFinalizer")),null);
            Check(Harmony.GetPatchInfo(volume).Owners.Contains(harmony.Id)&&Harmony.GetPatchInfo(render).Owners.Contains(harmony.Id),"real PP hooks installed");
            HybridReflectionRuntime.ConfigureModule(true); PerformanceRuntime.Options.EnableScreenSpaceReflections=true;
            camera.renderingPath=RenderingPath.Forward; camera.Render(); HybridReflectionRuntime.VolumePostfix(layer,camera);
            Check(HybridReflectionRuntime.FallbackReason==ReflectionFallbackReason.UnsupportedCamera,"forward camera rejected before native settings change");
            camera.renderingPath=RenderingPath.DeferredShading; camera.Render(); HybridReflectionRuntime.VolumePostfix(layer,camera);
            Check(HybridReflectionRuntime.FallbackReason==ReflectionFallbackReason.MissingCapability,"missing native resources reported");
            var cacheType=typeof(HybridReflectionRuntime).GetNestedType("OverrideState",BindingFlags.NonPublic);
            var cache=Activator.CreateInstance(cacheType,true); var cachedFailure=AccessTools.Method(typeof(HybridReflectionRuntime),"CachedFailure");
            Check((string)cachedFailure.Invoke(null,new[]{cache,(object)camera,resources})==string.Empty,"available SSR capabilities accepted");
            double checkedAt=(double)cacheType.GetField("CapabilityCheckedAt").GetValue(cache);
            cachedFailure.Invoke(null,new[]{cache,(object)camera,resources});
            Check((double)cacheType.GetField("CapabilityCheckedAt").GetValue(cache)==checkedAt,"unchanged resources reuse capability result");
            resources.shaders.screenSpaceReflections=Shader.Find("Hidden/InternalErrorShader");
            Check(((string)cachedFailure.Invoke(null,new[]{cache,(object)camera,resources})).Contains("SSR shader"),"resource changes invalidate capability cache immediately");
            resources.shaders.screenSpaceReflections=hybridShader;
            settings.enabled.value=false; settings.preset.value=ScreenSpaceReflectionPreset.Custom;
            settings.maximumMarchDistance.value=234; settings.maximumIterationCount.value=97;
            settings.thickness.value=7; settings.resolution.value=ScreenSpaceReflectionResolution.FullSize;
            settings.enabled.overrideState=true;
            var snapshot=new NativeSsrOverride();
            for(int toggle=0;toggle<3;toggle++)
            {
                snapshot.Apply(settings,camera); commands.Clear(); long before=HybridReflectionRuntime.Invocations;
                Graphics.Blit(camera.targetTexture,source);
                Shader.SetGlobalMatrix("_InverseProjectionMatrix",GL.GetGPUProjectionMatrix(camera.projectionMatrix,false).inverse);
                renderer.Render(context); Graphics.ExecuteCommandBuffer(commands);
                Check(HybridReflectionRuntime.Invocations==before+1,"actual native SSR renderer invocation counted");
                Check(settings.maximumIterationCount.value==32&&settings.thickness.value==16,"native Medium preset mutates fields");
                snapshot.Restore(); snapshot.Restore();
                Check(!settings.enabled.value&&settings.enabled.overrideState&&settings.preset.value==ScreenSpaceReflectionPreset.Custom&&
                    settings.maximumMarchDistance.value==234&&settings.maximumIterationCount.value==97&&settings.thickness.value==7&&
                    settings.resolution.value==ScreenSpaceReflectionResolution.FullSize,"repeated SSR toggle restores native fields");
            }
            // Finalizer must restore leased shader even when native renderer throws before submitting commands.
            var original=Shader.Find("Hidden/InternalErrorShader"); resources.shaders.screenSpaceReflections=original;
            PerformanceRuntime.Options.EnablePlanarReflections=true;
            HybridReflectionRuntime.RenderPrefix(context,out var lease);
            Check(resources.shaders.screenSpaceReflections==hybridShader,"ready planar capture selects shared SSR compositor");
            var failure=new InvalidOperationException("fixture capture failure");
            Check(ReferenceEquals(failure,HybridReflectionRuntime.RenderFinalizer(failure,lease))&&resources.shaders.screenSpaceReflections==original,"finalizer restores shader and preserves exception");
        }
        finally
        {
            harmony.UnpatchSelf(); PerformanceRuntime.Options.EnableScreenSpaceReflections=false;
            camera.enabled=wasEnabled;
            AccessTools.Method(typeof(RuntimeUtilities),"UpdateResources").Invoke(null,new object[]{null});
            commands.Dispose(); renderer.Release(); sheets.Release();
            Object.Destroy(source); Object.Destroy(destination); Object.Destroy(resources); Object.Destroy(noise); Object.Destroy(settings); Object.Destroy(inactive);
        }
        Check(!Harmony.GetPatchInfo(volume).Owners.Contains(harmony.Id)&&!Harmony.GetPatchInfo(render).Owners.Contains(harmony.Id),"real PP hooks uninstalled");
        Debug.Log("Native SSR activation passed: real PP assembly; Harmony install/uninstall; 3 renderer invocations; preset restoration; shader finalizer.");
    }
}
