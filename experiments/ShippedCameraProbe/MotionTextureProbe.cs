using System;
using UnityEngine;

namespace ZeepCentraal.GateA.CameraDiagnostic
{
    // Diagnostic only: a small synchronous GPU readback, never a production frame path.
    internal static class MotionTextureProbe
    {
        public static string Measure(Texture source, Action<Color[]> inspect = null)
        {
            if (source == null) throw new InvalidOperationException("Camera motion texture is absent.");
            if (!SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat) ||
                !SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat))
                throw new NotSupportedException("Float motion readback is unavailable.");
            var previous = RenderTexture.active;
            bool srgb = GL.sRGBWrite;
            RenderTexture copy = null;
            Texture2D pixels = null;
            try
            {
                copy = RenderTexture.GetTemporary(64, 64, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                pixels = new Texture2D(64, 64, TextureFormat.RGBAFloat, false, true);
                GL.sRGBWrite = false;
                Graphics.Blit(source, copy);
                RenderTexture.active = copy;
                pixels.ReadPixels(new Rect(0, 0, 64, 64), 0, 0, false);
                var values = pixels.GetPixels();
                inspect?.Invoke(values);
                int invalid = 0, moving = 0, positiveX = 0, negativeX = 0, positiveY = 0, negativeY = 0;
                double meanX = 0, meanY = 0;
                float peak = 0;
                int overOne = 0, overTen = 0, index = -1, peakIndex = -1;
                var magnitudes = new float[values.Length];
                foreach (var value in values)
                {
                    index++;
                    float x = value.r, y = value.g;
                    if (float.IsNaN(x) || float.IsInfinity(x) || float.IsNaN(y) || float.IsInfinity(y)) { invalid++; continue; }
                    meanX += x; meanY += y;
                    float magnitude = Mathf.Max(Mathf.Abs(x), Mathf.Abs(y));
                    magnitudes[index] = magnitude;
                    if (magnitude > peak) { peak = magnitude; peakIndex = index; }
                    if (magnitude > 1) overOne++; if (magnitude > 10) overTen++;
                    if (Mathf.Abs(x) > .00001f || Mathf.Abs(y) > .00001f) moving++;
                    if (x > .00001f) positiveX++; if (x < -.00001f) negativeX++;
                    if (y > .00001f) positiveY++; if (y < -.00001f) negativeY++;
                }
                int finite = values.Length - invalid;
                Array.Sort(magnitudes);
                return FormattableString.Invariant($"source={source.width}x{source.height}, grid=64x64, invalid={invalid}, moving={moving}, positiveX={positiveX}, negativeX={negativeX}, positiveY={positiveY}, negativeY={negativeY}, meanX={meanX / Math.Max(1, finite):G9}, meanY={meanY / Math.Max(1, finite):G9}, peak={peak:G9}, over1UV={overOne}, over10UV={overTen}, p99={(invalid == 0 ? magnitudes[4055].ToString("G9", System.Globalization.CultureInfo.InvariantCulture) : "unavailable")}, peakCell={peakIndex}");
            }
            finally
            {
                RenderTexture.active = previous; GL.sRGBWrite = srgb;
                if (copy != null) RenderTexture.ReleaseTemporary(copy);
                if (pixels != null) UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
    }
}
