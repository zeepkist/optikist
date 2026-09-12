#nullable disable
using System;
using System.IO;
using System.Security.Cryptography;
using FidelityFX.FSR3;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    // Owner must dispose all contexts before unloading their source shaders.
    public sealed class Fsr31ShaderBundle : IDisposable
    {
        private AssetBundle _bundle;
        public Fsr3UpscalerShaders Shaders { get; private set; }
        public ComputeShader Preparation { get; private set; }
        public Fsr31ShaderBundle(string absolutePath, string expectedSha256)
        {
            if (!Path.IsPathRooted(absolutePath)) throw new ArgumentException("FSR bundle path must be absolute.");
            using (var stream = File.OpenRead(absolutePath))
            using (var sha = SHA256.Create())
                if (!string.Equals(BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", ""), expectedSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("FSR bundle SHA256 mismatch.");
            _bundle = AssetBundle.LoadFromFile(absolutePath);
            if (_bundle == null) throw new InvalidDataException("Unity could not load the FSR shader bundle.");
            try
            {
                Preparation = _bundle.LoadAsset<ComputeShader>("assets/fsrprepare.compute");
                if (Preparation == null || !Preparation.HasKernel("Prepare") || !Preparation.HasKernel("EncodePostProcess")) throw new InvalidDataException("FSR input/output preparation kernel missing; rebuild the matching bundle.");
                Shaders = new Fsr3UpscalerShaders
                {
                    prepareInputsPass = Load("prepare_inputs"), lumaPyramidPass = Load("luma_pyramid"),
                    shadingChangePyramidPass = Load("shading_change_pyramid"), shadingChangePass = Load("shading_change"),
                    prepareReactivityPass = Load("prepare_reactivity"), lumaInstabilityPass = Load("luma_instability"),
                    accumulatePass = Load("accumulate"), sharpenPass = Load("rcas"), autoGenReactivePass = Load("autogen_reactive"),
                    tcrAutoGenPass = Load("tcr_autogen"), debugViewPass = Load("debug_view")
                };
            }
            catch { Dispose(); throw; }
        }
        private ComputeShader Load(string name)
        {
            string suffix = "/ffx_fsr3upscaler_" + name + "_pass.compute";
            foreach (string path in _bundle.GetAllAssetNames())
                if (path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    var shader = _bundle.LoadAsset<ComputeShader>(path);
                    if (shader != null && shader.HasKernel("CS")) return shader;
                }
            throw new InvalidDataException("FSR bundle kernel missing: " + name);
        }
        public void Dispose() { if (_bundle != null) _bundle.Unload(true); _bundle = null; Shaders = null; }
    }
}
