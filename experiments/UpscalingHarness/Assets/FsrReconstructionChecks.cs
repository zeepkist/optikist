using System;
using FidelityFX.FSR3;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

// Shared GPU reconstruction fixture: Unity Editor and shipped-game diagnostic.
public static class FsrReconstructionChecks
{
    public static void Run(Fsr3UpscalerShaders shaders, float ratio, int outputWidth = 192, int outputHeight = 128, float hdrScale = 1)
    {
        int width = Mathf.RoundToInt(outputWidth / ratio), height = Mathf.RoundToInt(outputHeight / ratio);
        var colour = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
        var depth = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
        var motion = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
        var output = new RenderTexture(outputWidth, outputHeight, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { enableRandomWrite = true };
        var readback = new Texture2D(outputWidth, outputHeight, TextureFormat.RGBAFloat, false, true);
        IUpscalingContext context = null;
        var commands = new CommandBuffer { name = "Gate A actual FSR dispatch" };
        var previous = RenderTexture.active;
        bool arrayKeyword = Shader.IsKeywordEnabled("UNITY_FSR_TEXTURE2D_X_ARRAY");
        try
        {
            output.Create();
            var pixels = new Color[width * height]; var depths = new Color[pixels.Length];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                pixels[y * width + x] = Expected(x / (float)width, y / (float)height) * hdrScale;
                pixels[y * width + x].a = 1;
                depths[y * width + x] = new Color(.5f, 0, 0, 0);
            }
            colour.SetPixels(pixels); colour.Apply(); depth.SetPixels(depths); depth.Apply();
            motion.SetPixels(new Color[pixels.Length]); motion.Apply();
            var quality = ratio == 1.5f ? UpscalingQuality.Quality : ratio == 1.7f ? UpscalingQuality.Balanced : UpscalingQuality.Performance;
            context = new Fsr31Backend(shaders).CreateContext(new UpscalingContextDescription(101, outputWidth, outputHeight, quality));
            if (context.InputWidth != width || context.InputHeight != height) throw new InvalidOperationException("Backend quality dimensions mismatch.");
            foreach (var invalidate in new Action<UpscalingFrame>[] {
                f => f.CameraId++, f => f.InputWidth++, f => f.ExposureScale = 0,
                f => f.Jitter = new Vector2(float.NaN, 0), f => f.Motion = default(RenderTargetIdentifier) })
            {
                var invalid = new UpscalingFrame { CameraId = 101, FrameId = 0,
                    InputWidth = width, InputHeight = height, OutputWidth = outputWidth, OutputHeight = outputHeight,
                    Colour = colour, Depth = depth, Motion = motion, Output = output };
                invalidate(invalid);
                bool rejected = false;
                try { context.Submit(commands, invalid); } catch (ArgumentException) { rejected = true; }
                if (!rejected || commands.sizeInBytes != 0) throw new InvalidOperationException("Invalid FSR submission was not rejected before recording GPU work.");
            }
            for (int frame = 0; frame < 12; frame++)
            {
                commands.Clear();
                if (frame == 6) context.ResetHistory(UpscalingResetReason.Discontinuity);
                context.Submit(commands, new UpscalingFrame
                {
                    CameraId = 101, FrameId = frame, InputWidth = width, InputHeight = height, OutputWidth = outputWidth, OutputHeight = outputHeight,
                    Colour = colour, Depth = depth, Motion = motion, Output = output,
                    CameraNear = .1f, CameraFar = 1000, VerticalFovRadians = 60 * Mathf.Deg2Rad,
                    ResetReason = frame == 0 ? UpscalingResetReason.FirstFrame : UpscalingResetReason.None
                });
                Graphics.ExecuteCommandBuffer(commands);
                RenderTexture.active = output; readback.ReadPixels(new Rect(0, 0, outputWidth, outputHeight), 0, 0); readback.Apply();
                foreach (var c in readback.GetPixels())
                    if (!Finite(c.r) || !Finite(c.g) || !Finite(c.b)) throw new InvalidOperationException("Nonfinite FSR output.");
                foreach (var uv in new[] { new Vector2(.25f, .25f), new Vector2(.75f, .25f), new Vector2(.25f, .75f), new Vector2(.75f, .75f) })
                {
                    Color actual = readback.GetPixel((int)(uv.x * outputWidth), (int)(uv.y * outputHeight)), expected = Expected(uv.x, uv.y);
                    expected *= hdrScale;
                    float tolerance = hdrScale == 1 ? .12f : .002f + .03f * Mathf.Max(expected.r, expected.g, expected.b);
                    if (Mathf.Max(Mathf.Abs(actual.r - expected.r), Mathf.Abs(actual.g - expected.g), Mathf.Abs(actual.b - expected.b)) > tolerance)
                        throw new InvalidOperationException($"FSR orientation/HDR mismatch ratio={ratio}, frame={frame}, uv={uv}, actual={actual}, expected={expected}");
                }
            }
            context.Dispose(); context.Dispose();
            bool disposedRejected = false;
            try { context.ResetHistory(UpscalingResetReason.Discontinuity); }
            catch (ObjectDisposedException) { disposedRejected = true; }
            if (!disposedRejected) throw new InvalidOperationException("Disposed FSR context accepted work.");
            Debug.Log($"Actual FSR 3.1 GPU checks PASSED: ratio={ratio}, input={width}x{height}, output={outputWidth}x{outputHeight}, frames=12, resets=2, hdrScale={hdrScale}, invalid-input/disposal checks=passed.");
        }
        finally
        {
            RenderTexture.active = previous;
            if (arrayKeyword) Shader.EnableKeyword("UNITY_FSR_TEXTURE2D_X_ARRAY");
            else Shader.DisableKeyword("UNITY_FSR_TEXTURE2D_X_ARRAY");
            context?.Dispose(); commands.Release();
            output.Release();
            foreach (var obj in new UnityEngine.Object[] { colour, depth, motion, output, readback }) UnityEngine.Object.DestroyImmediate(obj);
        }
    }
    private static Color Expected(float x, float y) => x < .5f ? (y < .5f ? new Color(2, .1f, .05f, 1) : new Color(.05f, .1f, 1.5f, 1)) :
        (y < .5f ? new Color(.1f, 1.2f, .05f, 1) : new Color(.7f, .3f, .1f, 1));
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
