using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

// Diagnostic plugin only. At most six batches per process, never every frame.
// Requests are queued after the frame and before any later retirement marker.
// No textures/pointers are retained by callbacks; native data is consumed there.
internal sealed class FrameEvidence
{
    private readonly HashSet<string> _captured = new HashSet<string>();
    private string _candidate = "";
    private int _stable, _lastFrame = -1;
    private int _pending;
    public bool Pending => System.Threading.Volatile.Read(ref _pending) != 0;
    private bool _readbackWindow;
    public Action? ResetPerformanceWindow;
    public void RecordBaseline(CommandBuffer commands, RenderTexture texture)
    {
        Debug.Log("FSR vanilla evidence: " + DescribeSky());
        Capture(texture, "VANILLA-opaque-before-Hx", "vanilla-" + Time.frameCount, commands);
    }
    private static string DescribeSky()
    {
        var sky = RenderSettings.skybox;
        if (sky == null) return "sky=none";
        var texture = sky.HasProperty("_Tex") ? sky.GetTexture("_Tex") : null;
        return "sky=" + sky.GetInstanceID() + ", shader=" + sky.shader.name + ", texture=" +
            (texture == null ? "none" : texture.name + "/" + texture.GetInstanceID() + "/" + texture.width) +
            ", tint=" + (sky.HasProperty("_Tint") ? sky.GetColor("_Tint").ToString() : "n/a") +
            ", exposure=" + (sky.HasProperty("_Exposure") ? sky.GetFloat("_Exposure").ToString(CultureInfo.InvariantCulture) : "n/a");
    }
    public void Observe(Fsr31RenderSession session, string label, UpscalingCameraFrame? frame = null)
    {
        if (_readbackWindow)
        {
            ResetPerformanceWindow?.Invoke();
            if (System.Threading.Volatile.Read(ref _pending) == 0) _readbackWindow = false;
            return;
        }
        if (_captured.Count >= 6 || _captured.Contains(label)) return;
        if (_candidate != label || Time.frameCount != _lastFrame + 1)
        { _candidate = label; _stable = 0; }
        _lastFrame = Time.frameCount;
        if (++_stable < 120) return;
        _captured.Add(label);
        _readbackWindow = true;
        ResetPerformanceWindow?.Invoke();
        string id = Time.frameCount.ToString(CultureInfo.InvariantCulture);
        Debug.Log("FSR active sky evidence: id=" + id + ", " + DescribeSky());
        var sky = RenderSettings.skybox;
        Debug.Log("FSR evidence begin: id=" + id + ", " + label + ", colourSpace=" + QualitySettings.activeColorSpace +
            ", skyShader=" + (sky == null ? "none" : sky.shader.name) +
            ", skyExposure=" + (sky != null && sky.HasProperty("_Exposure") ? sky.GetFloat("_Exposure").ToString(CultureInfo.InvariantCulture) : "n/a") +
            "; bounded diagnostic readbacks, exclude this interval from performance comparisons.");
        Capture(session.OpaqueColour, "opaque-before-Hx", id);
        Capture(session.Inputs.Colour, "linear-input-after-Hx", id);
        Capture(session.Output, "linear-reconstruction", id);
        Capture(session.PostProcessedColour, "post-processing-and-UI", id);
        Capture(session.Inputs.Depth, "device-depth", id, frame: frame);
        Capture(session.Inputs.Motion, "current-to-previous-motion", id);
        Capture(session.Inputs.Reactive, "reactive-mask", id);
    }
    private void Capture(RenderTexture texture, string stage, string id, CommandBuffer? commands = null, UpscalingCameraFrame? frame = null)
    {
        // Readback callbacks use value snapshots, never live cameras or matrices
        // changed by the presenter. Both texture-Y conventions are diagnostic;
        // neither replaces object motion or silently changes input orientation.
        Matrix4x4 inverse = Matrix4x4.identity, current = Matrix4x4.identity, previous = Matrix4x4.identity;
        if (frame.HasValue)
        {
            var f = frame.Value;
            inverse = (GL.GetGPUProjectionMatrix(f.JitteredProjection, true) * f.View).inverse;
            current = GL.GetGPUProjectionMatrix(f.UnjitteredProjection, true) * f.View;
            previous = GL.GetGPUProjectionMatrix(f.PreviousProjection, true) * f.PreviousView;
        }
        int textureWidth = texture.width, textureHeight = texture.height;
        // Fixed normalized locations compare the same part of each stage. Both
        // upper/lower samples avoid assuming a texture's visual Y convention.
        foreach (var uv in new[] { new Vector2(.5f, .5f), new Vector2(.25f, .8f),
            new Vector2(.75f, .8f), new Vector2(.25f, .2f), new Vector2(.75f, .2f) })
        {
            int width = Math.Min(8, texture.width), height = Math.Min(8, texture.height);
            int x = Mathf.Clamp((int)(uv.x * texture.width) - width / 2, 0, texture.width - width);
            int y = Mathf.Clamp((int)(uv.y * texture.height) - height / 2, 0, texture.height - height);
            string sample = "FSR evidence: id=" + id + ", stage=" + stage + ", uv=" + uv;
            System.Threading.Interlocked.Increment(ref _pending);
            try { Action<AsyncGPUReadbackRequest> callback = request =>
            {
                try
                {
                    if (request.hasError) { Debug.LogWarning(sample + ", readback failed"); return; }
                    var data = request.GetData<Color>();
                    Vector3 sum = Vector3.zero, low = Vector3.one * float.PositiveInfinity, high = Vector3.one * float.NegativeInfinity;
                    int invalid = 0;
                    foreach (var c in data)
                    {
                        if (!Finite(c.r) || !Finite(c.g) || !Finite(c.b)) { invalid++; continue; }
                        var v = new Vector3(c.r, c.g, c.b);
                        sum += v; low = Vector3.Min(low, v); high = Vector3.Max(high, v);
                    }
                    Debug.Log(sample + ", mean=" + Format(sum / Math.Max(1, data.Length - invalid)) +
                        ", min=" + Format(low) + ", max=" + Format(high) + ", invalid=" + invalid);
                    if (frame.HasValue)
                    {
                        foreach (int sign in new[] { 1, -1 })
                        {
                            Vector2 motion = Vector2.zero; int count = 0;
                            for (int i = 0; i < data.Length; i++)
                            {
                                Vector4 world = inverse * new Vector4(2 * (x + i % width + .5f) / textureWidth - 1,
                                    sign * (2 * (y + i / width + .5f) / textureHeight - 1), data[i].r, 1);
                                Vector4 now = current * world, before = previous * world;
                                if (Mathf.Abs(now.w) < 1e-7f || Mathf.Abs(before.w) < 1e-7f) continue;
                                motion += new Vector2(before.x / before.w - now.x / now.w,
                                    sign * (before.y / before.w - now.y / now.w)) * .5f;
                                count++;
                            }
                            motion /= Math.Max(1, count);
                            Debug.Log(sample + ", static-camera-motion-ySign=" + sign + ", expectedUV=" +
                                motion.x.ToString("G6", CultureInfo.InvariantCulture) + "/" + motion.y.ToString("G6", CultureInfo.InvariantCulture));
                        }
                    }
                }
                catch (Exception error) { Debug.LogWarning(sample + ", diagnostic failure=" + error.Message); }
                finally { System.Threading.Interlocked.Decrement(ref _pending); }
            };
                if (commands == null) AsyncGPUReadback.Request(texture, 0, x, width, y, height, 0, 1, TextureFormat.RGBAFloat, callback);
                else commands.RequestAsyncReadback(texture, 0, x, width, y, height, 0, 1, TextureFormat.RGBAFloat, callback);
            }
            catch { System.Threading.Interlocked.Decrement(ref _pending); throw; }
        }
    }
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static string Format(Vector3 value) => value.x.ToString("G6", CultureInfo.InvariantCulture) + "/" +
        value.y.ToString("G6", CultureInfo.InvariantCulture) + "/" + value.z.ToString("G6", CultureInfo.InvariantCulture);
}
