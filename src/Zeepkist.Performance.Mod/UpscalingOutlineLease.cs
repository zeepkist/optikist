#nullable disable
using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Rendering;

namespace ZeepCentraal.Optikist
{
    /// <summary>Shipped outline command buffers pair a cached-size colour target
    /// with CurrentActive depth. Resize that cache before the owned scene renders.
    /// Keep the same buffer, material and renderer lists; no replacement renderer.</summary>
    public sealed class UpscalingOutlineLease : IDisposable
    {
        private const string AssemblyHash = "D42829792D3ECEC490A8C24583E81AB1B482C4F81E1EBF6CAC97EB7093DB2703";
        private readonly Camera _camera;
        private readonly Component _outline;
        private readonly FieldInfo _width, _height, _buffer;
        private readonly MethodInfo _rebuild;
        private readonly int _originalWidth, _originalHeight;
        private int _currentWidth, _currentHeight;
        private bool _disposed;
        public int RebuildCount { get; private set; }
        public bool Present => _outline != null;

        public UpscalingOutlineLease(Camera camera)
        {
            _camera = camera != null ? camera : throw new ArgumentNullException(nameof(camera));
            foreach (var component in camera.GetComponents<MonoBehaviour>())
            {
                // Disabled behaviours can still have attached command buffers.
                if (component == null || component.GetType().FullName != "UnityOutlineFX") continue;
                if (_outline != null) throw new NotSupportedException("Multiple outline components are not validated.");
                _outline = component;
            }
            if (_outline == null) return;
            var type = _outline.GetType();
            using (var file = File.OpenRead(type.Assembly.Location))
            using (var hash = SHA256.Create())
                if (BitConverter.ToString(hash.ComputeHash(file)).Replace("-", "") != AssemblyHash)
                    throw new NotSupportedException("Outline assembly is not the validated shipped build.");
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            _width = type.GetField("_RTWidth", fields); _height = type.GetField("_RTHeight", fields);
            _buffer = type.GetField("_commandBuffer", fields);
            _rebuild = type.GetMethod("RecreateCommandBuffer", fields, null, Type.EmptyTypes, null);
            if (_width?.FieldType != typeof(int) || _height?.FieldType != typeof(int) ||
                _buffer?.FieldType != typeof(CommandBuffer) || _rebuild?.ReturnType != typeof(void))
                throw new NotSupportedException("Outline command-buffer layout changed.");
            _originalWidth = _currentWidth = (int)_width.GetValue(_outline);
            _originalHeight = _currentHeight = (int)_height.GetValue(_outline);
            if (_buffer.GetValue(_outline) == null || _originalWidth <= 0 || _originalHeight <= 0)
                throw new NotSupportedException("Outline command buffer is not initialized.");
        }

        public void Prepare(RenderTexture sceneTarget)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UpscalingOutlineLease));
            foreach (var component in _camera.GetComponents<MonoBehaviour>())
                if (component != null && component.GetType().FullName == "UnityOutlineFX" && component != _outline)
                    throw new NotSupportedException("Outline component changed after FSR attachment.");
            if (_outline == null) return;
            if (sceneTarget == null || !sceneTarget.IsCreated() || sceneTarget.depth < 24 ||
                sceneTarget.antiAliasing != 1 || _camera.targetTexture != sceneTarget)
                throw new InvalidOperationException("Outline resizing requires the owned scene colour/depth target.");
            if ((int)_width.GetValue(_outline) != _currentWidth || (int)_height.GetValue(_outline) != _currentHeight)
                throw new InvalidOperationException("Another owner changed the outline texture dimensions.");
            Resize(sceneTarget.width, sceneTarget.height);
        }

        // Called before any unowned frame and on teardown. Not every presentation:
        // unchanged dimensions reuse the buffer, avoiding two rebuilds per frame.
        public void Restore()
        {
            if (!_disposed && _outline != null) Resize(_originalWidth, _originalHeight);
        }
        private void Resize(int width, int height)
        {
            if (_currentWidth == width && _currentHeight == height) return;
            _width.SetValue(_outline, width); _height.SetValue(_outline, height);
            _currentWidth = width; _currentHeight = height;
            _rebuild.Invoke(_outline, null);
            RebuildCount++;
        }
        public void Dispose() { if (_disposed) return; Restore(); _disposed = true; }
    }
}
