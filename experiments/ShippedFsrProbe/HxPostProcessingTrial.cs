#nullable disable
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

// Diagnostic native-resolution controller. Production owns the reusable compositor,
// temporal hook and handoff; this trial does not enable FSR or alter camera/AA settings.
public sealed class HxPostProcessingTrial : IDisposable
{
    private const string Id = "zeepcentraal.gatea.hx-post-transparency";
    private static HxPostProcessingTrial _current;
    private readonly Component _layer;
    private readonly UpscalingPostProcessContract _contract;
    private readonly UpscalingHxComposite _composite;
    private readonly UpscalingHxFrameState _state = new UpscalingHxFrameState();
    private readonly Harmony _harmony = new Harmony(Id);
    private UpscalingPostProcessHook _temporal;
    private UpscalingHxLateHook _late;
    private IDisposable _armed;
    private CommandBuffer _commands;
    private readonly int _temporary;
    private bool _allocated, _disposed;
    public int CompletedFrames { get; private set; }
    public string FailureReason { get; private set; }
    public HxPostProcessingTrial(Component hx, Component layer)
    {
        if (_current != null) throw new InvalidOperationException("Hx trial already installed.");
        if (layer == null || !(layer is Behaviour behaviour) || !behaviour.isActiveAndEnabled)
            throw new NotSupportedException("Active shipped post-processing layer required.");
        _layer = layer; _contract = new UpscalingPostProcessContract(layer.GetType().Assembly);
        _composite = new UpscalingHxComposite(hx, layer.GetComponent<Camera>()); _composite.Validate(out _);
        if ((bool)layer.GetType().GetField("finalBlitToCameraTarget").GetValue(layer))
            throw new NotSupportedException("Hx trial requires the normal post-processing image-effect chain, not direct final blit.");
        _temporary = Shader.PropertyToID("_OptikistHxTrial_" + layer.GetInstanceID());
        try
        {
            _temporal = new UpscalingPostProcessHook(_contract);
            _late = new UpscalingHxLateHook(hx, layer, frame => {
                bool skip = _state.ConsumeLate(frame); if (skip) CompletedFrames++; return skip;
            }, frame => { if (_state.Pending) _state.ConfirmPostProcessingSubmitted(frame); }, () => _state.Pending);
            _current = this;
            _harmony.Patch(_contract.RenderMethod,
                prefix: new HarmonyMethod(typeof(HxPostProcessingTrial), nameof(BeforeRender)),
                finalizer: new HarmonyMethod(typeof(HxPostProcessingTrial), nameof(AfterRender)));
        }
        catch { Dispose(); throw; }
    }
    private static void BeforeRender(object __instance, object __0)
    {
        var s = _current;
        if (s == null || !ReferenceEquals(__instance, s._layer) || s.FailureReason != null) return;
        try
        {
            // The general FSR hook suppresses vanilla TAA. This native-resolution
            // comparison must not change AA, so decline active TAA instead.
            if ((bool)s._contract.TemporalPredicate.Invoke(__0, null)) throw new NotSupportedException("Disable TAA before the Hx-only trial; it must not silently change AA.");
            s._composite.Validate(out _);
            if (s._state.Pending || s._armed != null) throw new InvalidOperationException("Previous Hx trial frame did not finish.");
            var type = __0.GetType();
            s._commands = (CommandBuffer)type.GetProperty("command").GetValue(__0);
            s._armed = s._temporal.Arm(__0, () => {
                int width = (int)type.GetProperty("width").GetValue(__0), height = (int)type.GetProperty("height").GetValue(__0);
                if (width < 1 || height < 1) throw new InvalidOperationException("Invalid Hx trial dimensions.");
                var source = (RenderTargetIdentifier)type.GetProperty("source").GetValue(__0);
                s._commands.GetTemporaryRT(s._temporary, width, height, 0, FilterMode.Bilinear, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                s._allocated = true;
                s._composite.Record(s._commands, source, new RenderTargetIdentifier(s._temporary));
                s._state.Record(Time.frameCount);
                return s._contract.BeginOutput(__0, new RenderTargetIdentifier(s._temporary), width, height);
            });
        }
        catch (Exception exception) { s.FailureReason = exception.Message; Debug.LogException(exception); }
    }
    private static Exception AfterRender(Exception __exception, object __instance)
    {
        var s = _current;
        if (s == null || !ReferenceEquals(__instance, s._layer)) return __exception;
        try
        {
            s._armed?.Dispose(); s._armed = null;
            if (s._allocated) { s._commands.ReleaseTemporaryRT(s._temporary); s._allocated = false; }
            if (__exception != null)
            {
                // Render is command recording. The failed frame must not claim a
                // successful handoff; preserve the original exception and stop trial.
                if (s._state.Pending) s._state.CancelUnsubmitted(Time.frameCount);
                s.FailureReason = __exception.Message;
            }
        }
        catch (Exception cleanup) { s.FailureReason = cleanup.Message; return __exception ?? cleanup; }
        return __exception;
    }
    public void Dispose()
    {
        if (_disposed) return;
        _armed?.Dispose(); _armed = null;
        _late?.Dispose(); _late = null;
        _harmony.Unpatch(_contract.RenderMethod, HarmonyPatchType.All, Id);
        _temporal?.Dispose(); _temporal = null;
        _current = null; _disposed = true;
    }
}
