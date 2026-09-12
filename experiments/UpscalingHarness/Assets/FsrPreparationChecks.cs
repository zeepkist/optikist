using System;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

public static class FsrPreparationChecks
{
    public static void Run(ComputeShader shader)
    {
        const int width = 13, height = 9; // Non-workgroup-aligned extents exercise bounds.
        var colour = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
        var opaque = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
        var depth = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
        var motion = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
        var encoded = new RenderTexture(width, height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { enableRandomWrite = true };
        if (!encoded.Create()) throw new Exception("Output conversion test target failed.");
        try
        {
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                var c = new Color(x / 6f, y / 10f, .02f, 1);
                colour.SetPixel(x, y, c);
                opaque.SetPixel(x, y, x < 6 ? c : c * .5f);
                depth.SetPixel(x, y, new Color((x + y * width) / 117f, 0, 0, 0));
                motion.SetPixel(x, y, new Color((x - 6) / 100f, (y - 4) / 100f, 0, 0));
            }
            colour.Apply(); opaque.Apply(); depth.Apply(); motion.Apply();
            using (var prepare = new Fsr31InputPreparation(shader, width, height))
            using (var commands = new CommandBuffer())
            for (int flags = 0; flags < 16; flags++)
            {
                bool gamma = (flags & 8) != 0, flipC = (flags & 1) != 0, flipD = (flags & 2) != 0, flipM = (flags & 4) != 0;
                commands.Clear(); prepare.Record(commands, colour, opaque, depth, motion, gamma, flipC, flipD, flipM);
                prepare.EncodePostProcess(commands, prepare.Colour, encoded);
                Graphics.ExecuteCommandBuffer(commands);
                Color[] c = Read(prepare.Colour), d = Read(prepare.Depth), m = Read(prepare.Motion), r = Read(prepare.Reactive);
                Color[] post = Read(encoded);
                for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    Color expected = Linear(colour.GetPixel(x, flipC ? height - 1 - y : y), gamma);
                    Color original = Linear(opaque.GetPixel(x, flipC ? height - 1 - y : y), gamma);
                    Color rawMotion = motion.GetPixel(x, flipM ? height - 1 - y : y);
                    for (int channel = 0; channel < 3; channel++) Check(c[i][channel], expected[channel], "linear HDR colour");
                    for (int channel = 0; channel < 3; channel++)
                    {
                        float linear = c[i][channel];
                        float gammaExpected = linear <= .0031308f ? linear * 12.92f : 1.055f * Mathf.Pow(linear, 1f / 2.4f) - .055f;
                        Check(post[i][channel], gammaExpected, "post-process input encoding");
                        if (Mathf.Abs(Convert(post[i][channel]) - linear) > .004f * Mathf.Max(1, linear))
                            throw new Exception("Gamma post-processing boundary changed linear HDR brightness.");
                    }
                    Check(post[i].a, c[i].a, "post-process alpha preservation");
                    Check(d[i].r, depth.GetPixel(x, flipD ? height - 1 - y : y).r, "device depth");
                    Check(m[i].r, -rawMotion.r, "signed motion X");
                    Check(m[i].g, rawMotion.g * (flipM ? 1 : -1), "signed motion Y");
                    float difference = Mathf.Max(Mathf.Abs(expected.r - original.r), Mathf.Abs(expected.g - original.g), Mathf.Abs(expected.b - original.b));
                    Check(r[i].r, Mathf.Clamp01(difference / Mathf.Max(1, expected.r, expected.g, expected.b)), "reactive mask");
                }
            }
            Debug.Log("FSR input preparation PASSED: 16 gamma/orientation combinations, signed XY motion, raw depth, HDR/opaque-reactive masks, 13x9 bounds.");
            Debug.Log("FSR post-processing colour boundary PASSED: sRGB encode/decode, dark branch, HDR above one, alpha and non-aligned bounds.");
        }
        finally { encoded.Release(); UnityEngine.Object.DestroyImmediate(encoded); foreach (var texture in new[] { colour, opaque, depth, motion }) UnityEngine.Object.DestroyImmediate(texture); }
    }
    private static Color Linear(Color c, bool gamma) => gamma ? new Color(Convert(c.r), Convert(c.g), Convert(c.b), 1) : c;
    private static float Convert(float x) => x <= .04045f ? x / 12.92f : Mathf.Pow((x + .055f) / 1.055f, 2.4f);
    private static void Check(float actual, float expected, string label)
    {
        if (float.IsNaN(actual) || float.IsInfinity(actual) || Mathf.Abs(actual - expected) > .003f)
            throw new InvalidOperationException($"FSR preparation {label}: actual={actual}, expected={expected}");
    }
    public static Color[] Read(RenderTexture target)
    {
        var previous = RenderTexture.active;
        bool srgb = GL.sRGBWrite;
        // DX11 ReadPixels cannot expand R/RG source formats directly to RGBAFloat.
        var expanded = RenderTexture.GetTemporary(target.width, target.height, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
        var readback = new Texture2D(target.width, target.height, TextureFormat.RGBAFloat, false, true);
        try { GL.sRGBWrite = false; Graphics.Blit(target, expanded); RenderTexture.active = expanded; readback.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); readback.Apply(); return readback.GetPixels(); }
        finally { GL.sRGBWrite = srgb; RenderTexture.active = previous; RenderTexture.ReleaseTemporary(expanded); UnityEngine.Object.DestroyImmediate(readback); }
    }
}
