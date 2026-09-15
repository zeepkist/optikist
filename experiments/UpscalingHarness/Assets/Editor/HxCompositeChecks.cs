using System;
using System.Reflection;
using FidelityFX.FSR3;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

// Real shipped outline cache/rebuild method, synthetic apply material. The GPU
// check isolates its colour + current-camera-depth attachment contract; it does
// not certify the shipped outline shader's appearance.
public static class OutlineAttachmentChecks
{
    public static void Run()
    {
        var assembly = Assembly.LoadFile(@"X:\Steam\steamapps\common\Zeepkist\Zeepkist_Data\Managed\Assembly-CSharp.dll");
        var type = assembly.GetType("UnityOutlineFX", true);
        var go = new GameObject("Inactive shipped outline attachment fixture"); go.SetActive(false);
        var material = new Material(Shader.Find("Hidden/Optikist/GateA/HxCompositeFixture"));
        var buffer = new CommandBuffer { name = "Shipped outline regression" };
        var renderers = new System.Collections.Generic.List<System.Collections.Generic.List<Renderer>> {
            new System.Collections.Generic.List<Renderer>() };
        UpscalingOutlineLease lease = null;
        RenderTexture target = null;
        var previous = RenderTexture.active;
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        try
        {
            var camera = go.AddComponent<Camera>();
            var outline = go.AddComponent(type);
            Action<string, object> set = (name, value) => type.GetField(name, fields).SetValue(outline, value);
            Func<string, object> get = name => type.GetField(name, fields).GetValue(outline);
            set("_camera", camera); set("_commandBuffer", buffer); set("_outlineMaterial", material);
            set("_objectRenderers", renderers); set("_RTWidth", 2560); set("_RTHeight", 1440);
            foreach (string name in new[] { "_depthRTID", "_outlineRTID", "_blurredRTID", "_temporaryRTID", "_idRTID" })
                set(name, Shader.PropertyToID("GateA.Outline." + name));
            lease = new UpscalingOutlineLease(camera);
            if (!lease.Present) throw new Exception("Shipped outline was not detected.");
            foreach (int width in new[] { 1707, 1506, 1280, 1707 })
            {
                if (target != null) { camera.targetTexture = null; UnityEngine.Object.DestroyImmediate(target); }
                target = new RenderTexture(width, width == 1506 ? 848 : width == 1280 ? 720 : 960, 24, RenderTextureFormat.ARGBHalf);
                target.Create(); camera.targetTexture = target;
                lease.Prepare(target);
                int rebuilds = lease.RebuildCount;
                lease.Prepare(target);
                if (lease.RebuildCount != rebuilds) throw new Exception("Outline rebuilt an unchanged frame.");
                if ((int)get("_RTWidth") != target.width || (int)get("_RTHeight") != target.height || buffer.sizeInBytes == 0)
                    throw new Exception("Shipped outline cache/buffer did not follow scene depth.");
                // Exercise the exact shipped attachment pair on the GPU. A
                // 2560x1440 cached colour against this target is invalid pre-fix.
                using (var commands = new CommandBuffer())
                {
                    int id = Shader.PropertyToID("GateA.Outline.Attachment");
                    commands.GetTemporaryRT(id, (int)get("_RTWidth"), (int)get("_RTHeight"), 0, FilterMode.Bilinear, RenderTextureFormat.ARGB32);
                    commands.SetRenderTarget(id, target);
                    commands.ClearRenderTarget(false, true, Color.magenta);
                    commands.Blit(id, target); commands.ReleaseTemporaryRT(id);
                    Graphics.ExecuteCommandBuffer(commands);
                }
                RenderTexture.active = target;
                var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                try
                {
                    pixel.ReadPixels(new Rect(target.width / 2, target.height / 2, 1, 1), 0, 0); pixel.Apply();
                    var c = pixel.GetPixel(0, 0);
                    if (c.r < .99f || c.g > .01f || c.b < .99f) throw new Exception("Outline attachment GPU clear/copy failed.");
                }
                finally { UnityEngine.Object.DestroyImmediate(pixel); RenderTexture.active = previous; }
                type.GetMethod("AddRenderers").Invoke(outline, new object[] { new System.Collections.Generic.List<Renderer>() });
                if ((int)get("_RTWidth") != target.width) throw new Exception("Dynamic outline update lost the owned dimensions.");
            }
            camera.targetTexture = null; lease.Restore();
            if ((int)get("_RTWidth") != 2560 || (int)get("_RTHeight") != 1440 ||
                !ReferenceEquals(get("_commandBuffer"), buffer) || !ReferenceEquals(get("_objectRenderers"), renderers) ||
                !ReferenceEquals(get("_outlineMaterial"), material)) throw new Exception("Outline did not restore exact cache or replaced user state.");
            int restoredCount = lease.RebuildCount; lease.Restore();
            if (lease.RebuildCount != restoredCount) throw new Exception("Duplicate outline restoration rebuilt commands.");
            type.GetMethod("ClearOutlineData").Invoke(outline, new object[] { true });
            camera.targetTexture = target; lease.Prepare(target);
            if (buffer.sizeInBytes != 0) throw new Exception("Empty outline list no longer skips rendering.");
            camera.targetTexture = null;
            try { lease.Prepare(target); throw new Exception("Outline accepted an unowned target."); }
            catch (InvalidOperationException) { }
            lease.Dispose(); lease.Dispose();
            if ((int)get("_RTWidth") != 2560 || (int)get("_RTHeight") != 1440) throw new Exception("Outline disposal lost vanilla cache.");
            Debug.Log("Shipped outline attachment PASSED: Quality/Balanced/Performance/resize, odd widths, GPU colour/depth binding, unchanged-frame reuse, dynamic renderer changes, empty outlines, unowned-target rejection and exact restoration. Synthetic material; live outline appearance unverified.");
        }
        finally
        {
            lease?.Dispose(); RenderTexture.active = previous;
            UnityEngine.Object.DestroyImmediate(go); buffer.Dispose();
            if (target != null) UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(material);
        }
    }
}

public static class HxAttachmentChecks
{
    public static void Run()
    {
        var assembly = Assembly.LoadFrom(@"X:\Steam\steamapps\common\Zeepkist\Zeepkist_Data\Managed\HxVolumetricLighting.dll");
        var type = assembly.GetType("HxVolumetricCamera", true);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var go = new GameObject("Inactive real Hx allocation fixture"); go.SetActive(false);
        var camera = go.AddComponent<Camera>();
        var hx = go.AddComponent(type);
        Func<string, object> read = name => type.GetField(name, flags).GetValue(hx);
        Action<string, object> write = (name, value) => type.GetField(name, flags).SetValue(hx, value);
        Action<string> call = name => type.GetMethod(name, flags).Invoke(hx, null);
        var oldActive = read("Active"); var oldCamera = read("ActiveCamera");
        var owned = new System.Collections.Generic.HashSet<RenderTexture>();
        var previous = RenderTexture.active;
        RenderTexture target = null;
        int cases = 0;
        try
        {
            write("Mycamera", camera); write("Active", hx); write("ActiveCamera", camera);
            var adapter = new UpscalingHxComposite(hx, camera);
            foreach (int resolution in new[] { 0, 1, 2, 3 })
            foreach (int width in new[] { 256, 171, 151, 128, 1707, 256 })
            {
                if (target != null) { camera.targetTexture = null; UnityEngine.Object.DestroyImmediate(target); }
                target = new RenderTexture(width, width == 1707 ? 960 : width * 9 / 16, 24, RenderTextureFormat.ARGBHalf);
                target.Create(); camera.targetTexture = target;
                write("resolution", Enum.ToObject(type.GetField("resolution").FieldType, resolution));
                write("UpSampledblurCount", cases % 3); write("TemporalSampling", cases % 2 == 0);
                write("ParticleDensitySupport", cases % 2 != 0);
                call("CheckTemporalTextures"); call("CreateTempTextures");
                foreach (var field in type.GetFields(flags))
                {
                    if (field.Name == "TemporalTexture") continue; // Unity's temporary pool owns this texture.
                    if (field.FieldType == typeof(RenderTexture) && field.GetValue(hx) is RenderTexture texture) owned.Add(texture);
                    if (field.FieldType == typeof(RenderTexture[]))
                        foreach (var item in (RenderTexture[])field.GetValue(hx)) if (item != null) owned.Add(item);
                }
                adapter.ValidateAttachments();
                var depthIds = (RenderTargetIdentifier[])read("ScaledDepthTextureRTID");
                var correctDepth = depthIds[resolution]; depthIds[resolution] = target;
                Reject(() => adapter.ValidateAttachments()); depthIds[resolution] = correctDepth;
                using (var commands = new CommandBuffer())
                {
                    commands.SetRenderTarget((RenderTargetIdentifier)read("VolumetricTextureRTID"), correctDepth);
                    commands.ClearRenderTarget(false, true, Color.magenta);
                    if (resolution != 0 && (int)read("UpSampledblurCount") > 0)
                    {
                        var mrt = (RenderTargetIdentifier[])read("VolumetricUpsampledBlurTextures");
                        var correct = mrt[1]; mrt[1] = target;
                        Reject(() => adapter.ValidateAttachments()); mrt[1] = correct;
                        commands.SetRenderTarget(mrt, (RenderTexture)read("FullBlurRT"));
                        commands.ClearRenderTarget(false, true, Color.green);
                    }
                    if ((bool)read("ParticleDensitySupport"))
                    {
                        int count = Convert.ToInt32(read("DensityBufferDepth"));
                        var mrt = ((RenderTargetIdentifier[][])read("VolumetricDensity"))[count];
                        commands.SetRenderTarget(mrt, mrt[0]); commands.ClearRenderTarget(false, true, Color.blue);
                    }
                    Graphics.ExecuteCommandBuffer(commands);
                }
                RenderTexture.active = (RenderTexture)read("VolumetricTexture");
                var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                try
                {
                    pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0); pixel.Apply();
                    var colour = pixel.GetPixel(0, 0);
                    if (colour.r < .99f || colour.b < .99f || colour.g > .01f) throw new Exception("Real Hx scaled attachment GPU clear failed.");
                }
                finally { UnityEngine.Object.DestroyImmediate(pixel); RenderTexture.active = previous; }
                cases++;
            }
            Debug.Log("Shipped Hx attachments PASSED: " + cases + " real allocation/resize cases, all four resolutions, upsample/temporal/density branches, scaled and full MRT GPU binding, stale identifier rejection. No substitute allocation algorithm.");
        }
        finally
        {
            AsyncGPUReadback.WaitAllRequests(); camera.targetTexture = null; RenderTexture.active = previous;
            if (read("TemporalTexture") is RenderTexture temporal) { RenderTexture.ReleaseTemporary(temporal); write("TemporalTexture", null); }
            call("ReleaseTempTextures");
            write("Active", oldActive); write("ActiveCamera", oldCamera);
            UnityEngine.Object.DestroyImmediate(go);
            foreach (var texture in owned) if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
            if (target != null) UnityEngine.Object.DestroyImmediate(target);
        }
    }
    private static void Reject(Action action)
    { try { action(); } catch (InvalidOperationException) { return; } throw new Exception("Stale Hx attachment accepted."); }
}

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
