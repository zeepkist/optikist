#nullable disable
using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    /// <summary>Pinned Hx compositor adapter. Record AFTER transparent geometry.
    /// Does not switch Hx render order, alter materials, or suppress its late callback.
    /// Caller must coordinate that callback and retain all targets until GPU completion.</summary>
    public sealed class UpscalingHxComposite
    {
        private const string Hash = "11D5D90A99AA20EE05AB92B404A281BA72067D46A3D0E2C2B5E203EC0DCA5366";
        private readonly Component _hx;
        private readonly Camera _camera;
        private readonly FieldInfo _order, _transparency, _normal, _opaque, _material, _banding;
        private readonly System.Collections.Generic.Dictionary<string, FieldInfo> _attachments = new System.Collections.Generic.Dictionary<string, FieldInfo>();
        public MethodInfo LateMethod { get; }
        public Component Component => _hx;
        public Behaviour NormalCallback { get { Validate(out _); return (Behaviour)_normal.GetValue(_hx); } }
        public int CameraId => _camera != null ? _camera.GetInstanceID() : 0;
        public UpscalingHxComposite(Component hx, Camera camera)
        {
            if (hx == null || camera == null || hx.gameObject != camera.gameObject || hx.GetType().FullName != "HxVolumetricCamera")
                throw new ArgumentException("Hx and rendering camera must belong to the same object.");
            var type = hx.GetType();
            using (var file = File.OpenRead(type.Assembly.Location))
            using (var sha = SHA256.Create())
                if (BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") != Hash)
                    throw new NotSupportedException("Hx compositor assembly is not validated.");
            _hx = hx; _camera = camera;
            _order = type.GetField("RenderOrder"); _transparency = type.GetField("TransparencySupport");
            _normal = type.GetField("callBackImageEffect"); _opaque = type.GetField("callBackImageEffectOpaque");
            _material = type.GetField("ApplyMaterial", BindingFlags.Static | BindingFlags.Public);
            _banding = type.GetField("RemoveColorBanding");
            foreach (string name in new[] { "Active", "ActiveCamera", "resolution", "VolumetricTexture", "ScaledDepthTexture", "VolumetricTextureRTID", "ScaledDepthTextureRTID", "FullBlurRT", "FullBlurRT2", "VolumetricUpsampledBlurTextures", "UpSampledblurCount", "TemporalSampling", "TemporalTexture", "ParticleDensitySupport", "densityResolution", "DensityBufferDepth", "VolumetricDensityTextures", "VolumetricDensity" })
                _attachments.Add(name, type.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                    ?? throw new NotSupportedException("Hx attachment layout changed: " + name));
            LateMethod = type.GetMethod("EventOnRenderImage", new[] { typeof(RenderTexture), typeof(RenderTexture) });
            if (_order == null || _transparency == null || _normal == null || _opaque == null ||
                _material == null || _material.FieldType != typeof(Material) || _banding == null || LateMethod == null || LateMethod.ReturnType != typeof(void))
                throw new NotSupportedException("Hx compositor layout changed.");
        }
        public Material Validate(out int pass)
        {
            if (_hx == null || _camera == null || _hx.gameObject != _camera.gameObject)
                throw new InvalidOperationException("Hx camera was destroyed or replaced.");
            if (_order.GetValue(_hx).ToString() != "ImageEffect" || (bool)_transparency.GetValue(_hx))
                throw new NotSupportedException("Composition requires original Hx image-effect mode without its separate transparency feature.");
            var normal = _normal.GetValue(_hx) as Behaviour;
            var opaque = _opaque.GetValue(_hx) as Behaviour;
            if (normal == null || !normal.enabled || (opaque != null && opaque.enabled))
                throw new NotSupportedException("Hx callback state is not the validated normal path.");
            var material = _material.GetValue(null) as Material;
            pass = (QualitySettings.activeColorSpace == ColorSpace.Linear ? 1 : 2) + ((bool)_banding.GetValue(_hx) ? 0 : 2);
            if (material == null || material.shader == null || !material.shader.isSupported || material.passCount <= pass || !material.HasProperty("_MainTex"))
                throw new NotSupportedException("Hx apply material/pass unavailable.");
            return material;
        }
        public void Record(CommandBuffer commands, RenderTargetIdentifier source, RenderTargetIdentifier destination)
        {
            if (commands == null || source.Equals(default(RenderTargetIdentifier)) || destination.Equals(default(RenderTargetIdentifier)) || source.Equals(destination))
                throw new ArgumentException("Hx composition requires distinct valid source/destination and a command buffer.");
            var material = Validate(out int pass);
            commands.Blit(source, destination, material, pass);
        }

        // Run after the shipped Hx pre-cull rebuild, before Unity executes its
        // camera buffers. Descriptors and RT identifiers only: no native pointers,
        // GPU readbacks, GPU allocation, or changes to Hx settings/materials.
        public string ValidateAttachments(bool describe = false)
        {
            if (!ReferenceEquals(Read("Active"), _hx) || Read("ActiveCamera") as Camera != _camera)
                throw new InvalidOperationException("Hx buffer owner differs from the FSR scene camera.");
            int resolution = Convert.ToInt32(Read("resolution"));
            if (resolution < 0 || resolution > 3) throw new NotSupportedException("Unknown Hx resolution.");
            int width = _camera.pixelWidth, height = _camera.pixelHeight;
            int scaledWidth = Mathf.CeilToInt(width / (float)(1 << resolution));
            int scaledHeight = Mathf.CeilToInt(height / (float)(1 << resolution));
            var volume = (RenderTexture)Read("VolumetricTexture");
            var depth = ((RenderTexture[])Read("ScaledDepthTexture"))[resolution];
            RequireSize(volume, scaledWidth, scaledHeight, "VolumetricTexture");
            RequireSize(depth, scaledWidth, scaledHeight, "ScaledDepthTexture", 16);
            if (!((RenderTargetIdentifier)Read("VolumetricTextureRTID")).Equals(new RenderTargetIdentifier(volume)) ||
                !((RenderTargetIdentifier[])Read("ScaledDepthTextureRTID"))[resolution].Equals(new RenderTargetIdentifier(depth)))
                throw new InvalidOperationException("Hx scaled colour/depth identifiers reference stale textures.");
            if (resolution != 0)
            {
                var full = (RenderTexture)Read("FullBlurRT");
                RequireSize(full, width, height, "FullBlurRT", 16);
                if ((int)Read("UpSampledblurCount") > 0)
                {
                    var second = (RenderTexture)Read("FullBlurRT2");
                    RequireSize(second, width, height, "FullBlurRT2");
                    var mrt = (RenderTargetIdentifier[])Read("VolumetricUpsampledBlurTextures");
                    if (!mrt[0].Equals(new RenderTargetIdentifier(full)) || !mrt[1].Equals(new RenderTargetIdentifier(second)))
                        throw new InvalidOperationException("Hx full-resolution MRT identifiers reference stale textures.");
                }
            }
            if ((bool)Read("TemporalSampling")) RequireSize((RenderTexture)Read("TemporalTexture"), width, height, "TemporalTexture", 16);
            if ((bool)Read("ParticleDensitySupport"))
            {
                int densityResolution = Math.Max(resolution, Convert.ToInt32(Read("densityResolution")));
                int count = Convert.ToInt32(Read("DensityBufferDepth")) + 1;
                var textures = (RenderTexture[])Read("VolumetricDensityTextures");
                var ids = ((RenderTargetIdentifier[][])Read("VolumetricDensity"))[count - 1];
                for (int i = 0; i < count; i++)
                {
                    RequireSize(textures[i], Mathf.CeilToInt(width / (float)(1 << densityResolution)),
                        Mathf.CeilToInt(height / (float)(1 << densityResolution)), "VolumetricDensityTextures[" + i + "]", i == 0 ? 16 : 0);
                    if (!ids[i].Equals(new RenderTargetIdentifier(textures[i]))) throw new InvalidOperationException("Hx density MRT identifier is stale.");
                }
            }
            return describe ? "camera=" + width + "x" + height + ", scaled=" + scaledWidth + "x" + scaledHeight +
                ", resolution=" + resolution + ", upsample blur=" + Read("UpSampledblurCount") + ", temporal=" + Read("TemporalSampling") +
                ", density=" + Read("ParticleDensitySupport") + "; colour/depth descriptors and identifiers match" : string.Empty;
        }
        private object Read(string name) => _attachments[name].GetValue(_hx);
        private static void RequireSize(RenderTexture texture, int width, int height, string name, int minimumDepth = 0)
        {
            // Hx creates native storage lazily when its command buffer first binds.
            if (texture == null || texture.width != width || texture.height != height || texture.depth < minimumDepth || texture.antiAliasing != 1)
                throw new InvalidOperationException("Hx attachment mismatch: " + name + "=" +
                    (texture == null ? "null" : texture.width + "x" + texture.height + "/depth=" + texture.depth + "/samples=" + texture.antiAliasing) +
                    ", expected=" + width + "x" + height + "/depth>=" + minimumDepth + "/samples=1");
        }
    }
}
