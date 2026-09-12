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
    }
}
