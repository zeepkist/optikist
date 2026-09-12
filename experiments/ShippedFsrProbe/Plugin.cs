using System;
using System.Collections;
using System.IO;
using BepInEx;
using UnityEngine;
using UnityEngine.Rendering;
using ZeepCentraal.Optikist;

[BepInPlugin("zeepcentraal.gatea.fsrprobe", "Gate A FSR reconstruction", "0.1.0")]
public sealed class Plugin : BaseUnityPlugin
{
    private IEnumerator Start()
    {
        if (!Config.Bind("Diagnostic", "Enabled", false,
            "Run once at startup: real FSR GPU reconstruction checks. Readbacks can hitch. Does not modify game cameras.").Value) yield break;
        yield return new WaitForSecondsRealtime(10);
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
        {
            Logger.LogWarning("FSR shipped gate unavailable: DX11 required. No graphics API switching.");
            yield break;
        }
        try
        {
            string directory = Path.GetDirectoryName(Info.Location)!;
            string path = Path.Combine(directory, "ZeepCentraal.Optikist.upscaling");
            using (var shaders = new Fsr31ShaderBundle(path, File.ReadAllText(path + ".sha256").Trim()))
            {
                Logger.LogInfo("FSR bundle hash/kernels verified; beginning six-context GPU batch.");
                foreach (float ratio in new[] { 1.5f, 1.7f, 2f })
                {
                    FsrReconstructionChecks.Run(shaders.Shaders, ratio);
                    FsrReconstructionChecks.Run(shaders.Shaders, ratio, 256, 160);
                }
            }
            Logger.LogInfo("Shipped FSR 3.1 reconstruction PASSED: DX11, 3 qualities, 2 resolutions, 72 dispatches, 12 resets, HDR/orientation/finite output. Gameplay takeover NOT tested.");
        }
        catch (Exception exception) { Logger.LogError("Shipped FSR reconstruction FAILED; gameplay unchanged. " + exception); }
    }
}
