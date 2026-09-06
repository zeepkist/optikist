using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

// Run explicitly with -force-d3d11: exercises the real compute kernel without DXR or a game launch.
public static class DxrVolumeResolveRegression
{
    public static void Run()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || !SystemInfo.supportsComputeShaders)
            throw new InvalidOperationException("Volumetric regression requires a graphics device.");
        var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/DxrVolumetricResolve.compute");
        Color fog = new Color(.2f, .3f, .4f, .8f);
        Check(shader, "surface", fog, new Color(.5f,.5f,1), .5f, fog);
        Check(shader, "missing normal", fog, new Color(.5f,.5f,.5f), .5f, fog);
        Check(shader, "sky", fog, Color.clear, SystemInfo.usesReversedZBuffer ? 0 : 1, fog);
        Check(shader, "invalid radiance", new Color(float.NaN,0,0,0), Color.clear, .5f, new Color(0,0,0,1));
        Check(shader, "valid opaque fog", Color.clear, new Color(.5f,.5f,1), .5f, Color.clear);
        Debug.Log("DXR volumetric compute regression passed: 5 cases; GPU=" + SystemInfo.graphicsDeviceType);
    }

    private static void Check(ComputeShader shader, string label, Color fog, Color normal, float depth, Color expected)
    {
        int kernel = shader.FindKernel("ResolveVolumetrics");
        var raw = Pixel(fog);
        var normals = Pixel(normal);
        var depths = Pixel(new Color(depth,0,0,0));
        var previous = Pixel(new Color(float.NaN,0,0,0));
        var surface = Pixel(new Color(0,0,.5f,1));
        var previousNormal = Pixel(new Color(0,0,1,0));
        var output = Target(RenderTextureFormat.ARGBFloat);
        var outputDepth = Target(RenderTextureFormat.RFloat);
        var outputSurface = Target(RenderTextureFormat.ARGBFloat);
        var outputNormal = Target(RenderTextureFormat.ARGBFloat);
        var read = new Texture2D(1,1,TextureFormat.RGBAFloat,false,true);
        RenderTexture saved = RenderTexture.active;
        try
        {
            shader.SetTexture(kernel,"_DxrVolumeRaw",raw);
            shader.SetTexture(kernel,"_DxrVolumeRawDepth",depths);
            shader.SetTexture(kernel,"_DxrVolumeNormals",normals);
            shader.SetTexture(kernel,"_DxrPreviousVolume",previous);
            shader.SetTexture(kernel,"_DxrPreviousVolumeSurface",surface);
            shader.SetTexture(kernel,"_DxrPreviousVolumeNormal",previousNormal);
            shader.SetTexture(kernel,"_DxrResolvedVolume",output);
            shader.SetTexture(kernel,"_DxrResolvedVolumeDepth",outputDepth);
            shader.SetTexture(kernel,"_DxrResolvedVolumeSurface",outputSurface);
            shader.SetTexture(kernel,"_DxrResolvedVolumeNormal",outputNormal);
            shader.SetVector("_DxrVolumeSize",Vector4.one);
            shader.SetVector("_DxrSourceSize",Vector4.one);
            shader.SetVector("_DxrVolumeTemporal",Vector4.one);
            shader.SetVector("_DxrVolumeResolve",new Vector4(2,2,.01f,1));
            shader.SetVector("_DxrVolumeBlur",Vector4.one);
            shader.SetVector("_DxrPreviousClipToUv",new Vector4(.5f,.5f,.5f,.5f));
            shader.SetMatrix("_DxrCameraToWorld",Matrix4x4.identity);
            shader.SetMatrix("_DxrCameraInvProjection",Matrix4x4.identity);
            shader.SetMatrix("_DxrPreviousViewProjection",Matrix4x4.identity);
            shader.SetFloat("_DxrProjectionFlip",-1);
            shader.SetInt("_DxrVolumeHistoryValid",1);
            shader.Dispatch(kernel,1,1,1);
            RenderTexture.active = output;
            read.ReadPixels(new Rect(0,0,1,1),0,0);
            Color actual = read.GetPixel(0,0);
            for (int channel=0;channel<4;channel++)
                if (float.IsNaN(actual[channel]) || float.IsInfinity(actual[channel]) ||
                    Mathf.Abs(actual[channel]-expected[channel]) > .001f)
                    throw new InvalidOperationException(label + ": expected " + expected + ", got " + actual);
        }
        finally
        {
            RenderTexture.active = saved;
            foreach (var texture in new Texture[] { raw,normals,depths,previous,surface,previousNormal,output,outputDepth,outputSurface,outputNormal,read })
                UnityEngine.Object.DestroyImmediate(texture);
        }
    }

    private static Texture2D Pixel(Color value)
    {
        var texture = new Texture2D(1,1,TextureFormat.RGBAFloat,false,true);
        texture.SetPixel(0,0,value);
        texture.Apply();
        return texture;
    }

    private static RenderTexture Target(RenderTextureFormat format)
    {
        var texture = new RenderTexture(1,1,0,format,RenderTextureReadWrite.Linear) { enableRandomWrite=true };
        texture.Create();
        return texture;
    }
}
