using System;
using System.Reflection;
using FidelityFX.FSR3;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

public static class HxCompositeChecks
{
    public static void Run(Fsr3UpscalerShaders shaders, ComputeShader prepare)
    {
        var assembly = Assembly.LoadFrom(@"X:\Steam\steamapps\common\Zeepkist\Zeepkist_Data\Managed\HxVolumetricLighting.dll");
        var type = assembly.GetType("HxVolumetricCamera", true);
        var materialField = type.GetField("ApplyMaterial"); var originalMaterial = materialField.GetValue(null);
        var go = new GameObject("Inactive Hx post-transparency fixture"); go.SetActive(false);
        var material = new Material(Shader.Find("Hidden/Optikist/GateA/HxCompositeFixture"));
        var owner = new Fsr31SessionOwner(new Fsr31Backend(shaders), prepare);
        Texture2D full = null, opaque = null;
        try
        {
            var camera = go.AddComponent<Camera>();
            var hx = go.AddComponent(type);
            var normal = (Behaviour)go.AddComponent(assembly.GetType("HxVolumetricImageEffect", true));
            type.GetField("callBackImageEffect").SetValue(hx, normal);
            materialField.SetValue(null, material);
            var adapter = new UpscalingHxComposite(hx, camera);
            owner.ApplyAtFrameBoundary(Upscaler.Fsr31, new UpscalingContextDescription(camera.GetInstanceID(), 192, 128, UpscalingQuality.Performance));
            var session = owner.Active;
            full = Texture(session.Inputs.Width, session.Inputs.Height, true);
            opaque = Texture(session.Inputs.Width, session.Inputs.Height, false);
            using (var commands = new CommandBuffer())
            {
                var frame = new UpscalingFrame {
                    CameraId = camera.GetInstanceID(), FrameId = 1, InputWidth = full.width, InputHeight = full.height,
                    OutputWidth = 192, OutputHeight = 128, Colour = full, OpaqueColour = opaque, Depth = opaque, Motion = opaque, Output = session.Output };
                type.GetField("TransparencySupport").SetValue(hx, true);
                Reject(() => session.Record(commands, frame, false, false, hx: adapter));
                if (commands.sizeInBytes != 0) throw new Exception("Unsupported Hx mutated commands.");
                type.GetField("TransparencySupport").SetValue(hx, false);
                session.Record(commands, frame, false, false, hx: adapter);
                session.Seal(commands); Graphics.ExecuteCommandBuffer(commands); session.ConfirmSubmitted();
                var prepared = FsrPreparationChecks.Read(session.Inputs.Colour);
                var reactive = FsrPreparationChecks.Read(session.Inputs.Reactive);
                var source = full.GetPixels();
                for (int i = 0; i < source.Length; i++)
                {
                    var expected = source[i] * .8f + new Color(.002f, .004f, .006f, .2f);
                    for (int c = 0; c < 3; c++) if (Mathf.Abs(prepared[i][c] - expected[c]) > .002f)
                        throw new Exception("Transparent colour was excluded or Hx was applied twice.");
                    bool transparent = i % full.width >= full.width / 2;
                    if (transparent ? reactive[i].r < .05f : reactive[i].r > .001f)
                        throw new Exception("Hx full/opaque reference produced the wrong reactive mask.");
                }
                foreach (var colour in FsrPreparationChecks.Read(session.Output))
                    for (int c = 0; c < 3; c++) if (float.IsNaN(colour[c]) || float.IsInfinity(colour[c])) throw new Exception("Hx + FSR output nonfinite.");
            }
            if (!normal.enabled || type.GetField("RenderOrder").GetValue(hx).ToString() != "ImageEffect")
                throw new Exception("Compositor changed Hx callback/order settings.");
            var state = new UpscalingHxFrameState();
            if (state.ConsumeLate(0)) throw new Exception("Unowned Hx callback suppressed.");
            state.Record(1); Reject(() => state.Record(1)); Reject(() => state.ConsumeLate(1));
            state.ConfirmPostProcessingSubmitted(1);
            if (!state.ConsumeLate(1)) throw new Exception("Owned Hx callback not consumed.");
            Reject(() => state.ConsumeLate(1)); state.Record(2); state.CancelUnsubmitted(2);
            if (state.ConsumeLate(2)) throw new Exception("Cancelled frame did not restore vanilla callback.");
            state.Record(3); Reject(() => state.ConsumeLate(4)); state.CancelUnsubmitted(3);
            Debug.Log("Hx post-transparency + FSR PASSED: all fixture pixels fogged once, opaque/reactive reference aligned, actual pinned Hx contract, no order/material mutation, submission/bypass/cancellation guards. Synthetic apply shader; live Hx visual validation remains required.");
        }
        finally
        {
            owner.BeginShutdown(); AsyncGPUReadback.WaitAllRequests(); owner.Dispose();
            materialField.SetValue(null, originalMaterial);
            UnityEngine.Object.DestroyImmediate(full); UnityEngine.Object.DestroyImmediate(opaque);
            UnityEngine.Object.DestroyImmediate(material); UnityEngine.Object.DestroyImmediate(go);
        }
    }
    private static Texture2D Texture(int width, int height, bool transparent)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
        var pixels = new Color[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = transparent && i % width >= width / 2 ? new Color(1, .5f, .25f, 1) : new Color(.25f, .25f, .25f, 1);
        texture.SetPixels(pixels); texture.Apply(); return texture;
    }
    private static void Reject(Action action)
    { try { action(); } catch (InvalidOperationException) { return; } catch (NotSupportedException) { return; } throw new Exception("Unsafe Hx operation accepted."); }
}
