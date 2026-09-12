#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    // Explicit experiment, not an automatic compatibility bypass. Uses Hx's own
    // supported opaque-stage mode. Acquire/release outside camera rendering.
    public sealed class UpscalingHxOpaqueLease : IDisposable
    {
        public const string AssemblySha256 = "11D5D90A99AA20EE05AB92B404A281BA72067D46A3D0E2C2B5E203EC0DCA5366";
        private static readonly HashSet<Assembly> Validated = new HashSet<Assembly>();
        private Component _hx;
        private readonly FieldInfo _order, _normalField, _opaqueField;
        private readonly MethodInfo _setup;
        private readonly object _oldOrder;
        private readonly Behaviour _normal, _opaque;
        private readonly bool _normalEnabled, _opaqueEnabled;
        private Behaviour _created;
        public UpscalingHxOpaqueLease(Component hx)
        {
            if (hx == null || hx.GetType().FullName != "HxVolumetricCamera") throw new ArgumentException("Hx camera required.");
            var type = hx.GetType();
            if (!Validated.Contains(type.Assembly))
            {
                using (var stream = File.OpenRead(type.Assembly.Location))
                using (var sha = SHA256.Create())
                    if (BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") != AssemblySha256)
                        throw new NotSupportedException("Hx assembly differs from the validated shipped build.");
                Validated.Add(type.Assembly);
            }
            _order = type.GetField("RenderOrder"); _normalField = type.GetField("callBackImageEffect"); _opaqueField = type.GetField("callBackImageEffectOpaque");
            _setup = type.GetMethod("SetUpRenderOrder", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (_order == null || _normalField == null || _opaqueField == null || _setup == null || _setup.ReturnType != typeof(void))
                throw new NotSupportedException("Hx order contract changed.");
            if ((bool)type.GetField("TransparencySupport").GetValue(hx)) throw new NotSupportedException("Hx transparency mode is outside this trial.");
            _oldOrder = _order.GetValue(hx);
            if (_oldOrder.ToString() != "ImageEffect") throw new NotSupportedException("Trial requires Hx's normal image-effect mode.");
            _normal = _normalField.GetValue(hx) as Behaviour; _opaque = _opaqueField.GetValue(hx) as Behaviour;
            if (_normal == null || !_normal.enabled) throw new NotSupportedException("Hx normal compositor is not initialized/enabled.");
            if (_opaque == null && hx.GetComponent(type.Assembly.GetType("HxVolumetricImageEffectOpaque", true)) != null)
                throw new NotSupportedException("Untracked Hx opaque callback exists.");
            _normalEnabled = _normal.enabled; _opaqueEnabled = _opaque != null && _opaque.enabled;
            _hx = hx;
            try
            {
                _order.SetValue(hx, Enum.Parse(_order.FieldType, "ImageEffectOpaque"));
                _setup.Invoke(hx, null);
                var active = _opaqueField.GetValue(hx) as Behaviour;
                if (_opaque == null) _created = active;
                if (_normal.enabled || active == null || !active.enabled) throw new InvalidOperationException("Hx opaque-stage handover failed.");
            }
            catch { Dispose(); throw; }
        }
        public void Dispose()
        {
            if (_hx == null) return;
            var hx = _hx; _hx = null;
            _order.SetValue(hx, _oldOrder);
            _setup.Invoke(hx, null);
            if (_normal != null) _normal.enabled = _normalEnabled;
            if (_opaque != null) _opaque.enabled = _opaqueEnabled;
            if (_created != null) { _created.enabled = false; UnityEngine.Object.DestroyImmediate(_created); }
            _normalField.SetValue(hx, _normal); _opaqueField.SetValue(hx, _opaque);
        }
    }
}
