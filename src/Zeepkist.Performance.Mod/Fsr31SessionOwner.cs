#nullable disable
using System;
using UnityEngine;

namespace ZeepCentraal.Optikist
{
    /// <summary>Main-thread DX11 session owner. Does not select or modify cameras.
    /// Apply settings only between frames, after detaching the previous session's
    /// command buffers and submitting all its consumers. Keep polling through shutdown.</summary>
    public sealed class Fsr31SessionOwner : IDisposable
    {
        private readonly Fsr31Backend _backend;
        private readonly ComputeShader _preparation;
        private readonly IDisposable _resources;
        private readonly Fsr31RetirementQueue _retirement = new Fsr31RetirementQueue();
        private UpscalingContextDescription _description;
        private bool _closing, _closed;
        public Fsr31RenderSession Active { get; private set; }
        public Upscaler Requested { get; private set; } = Upscaler.Off;
        public UpscalingQuality Quality { get; private set; } = UpscalingQuality.Quality;
        public string UnavailableReason { get; private set; } = "Upscaling is Off.";
        public int PendingRetirements => _retirement.PendingCount;

        public static Fsr31SessionOwner Load(string absoluteBundlePath, string sha256)
        {
            var bundle = new Fsr31ShaderBundle(absoluteBundlePath, sha256);
            try { return new Fsr31SessionOwner(new Fsr31Backend(bundle.Shaders), bundle.Preparation, bundle); }
            catch { bundle.Dispose(); throw; }
        }

        // Source shader lifetime belongs to caller unless resources is explicitly transferred.
        public Fsr31SessionOwner(Fsr31Backend backend, ComputeShader preparation, IDisposable resources = null)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _preparation = preparation != null ? preparation : throw new ArgumentNullException(nameof(preparation));
            _resources = resources;
        }

        public bool ApplyAtFrameBoundary(Upscaler requested, UpscalingContextDescription description)
        {
            if (_closing) throw new ObjectDisposedException(nameof(Fsr31SessionOwner));
            if (!Enum.IsDefined(typeof(Upscaler), requested)) throw new ArgumentOutOfRangeException(nameof(requested));
            if (Active != null && Active.IsSubmissionPending)
                throw new InvalidOperationException("Settings cannot change while a frame is recorded but not submitted or cancelled.");
            Poll();
            Requested = requested; Quality = description.Quality;
            if (requested == Upscaler.Fsr31 && Active != null && Same(_description, description)) return true;
            RetireActive();
            if (requested != Upscaler.Fsr31)
            {
                UnavailableReason = requested == Upscaler.Off ? "Upscaling is Off." : "This owner implements only FSR 3.1 / DX11; requested backend is not substituted.";
                return false;
            }
            if (!_retirement.CanAllocateReplacement)
            {
                UnavailableReason = "GPU retirement backlog prevents context allocation; vanilla rendering remains active.";
                return false;
            }
            try
            {
                Active = new Fsr31RenderSession(_backend, _preparation, description);
                _description = description; UnavailableReason = string.Empty;
                return true;
            }
            catch (Exception exception)
            {
                UnavailableReason = "FSR context unavailable: " + exception.Message;
                return false;
            }
        }

        public void ResetHistory(UpscalingResetReason reason) { Active?.ResetHistory(reason); }
        public void Poll() { if (!_closed) _retirement.Collect(); }
        public void BeginShutdown()
        {
            if (_closed) return;
            RetireActive(); _closing = true;
        }
        public bool TryFinishShutdown()
        {
            if (_closed) return true;
            if (!_closing) throw new InvalidOperationException("Begin shutdown after detaching all camera resource consumers.");
            Poll();
            if (_retirement.PendingCount != 0) return false;
            _resources?.Dispose(); _closed = true;
            return true;
        }
        public void Dispose()
        {
            BeginShutdown();
            if (!TryFinishShutdown()) throw new InvalidOperationException("FSR shutdown awaits GPU completion; retain owner and poll TryFinishShutdown.");
        }
        private void RetireActive()
        {
            if (Active == null) return;
            _retirement.Retire(Active); Active = null;
        }
        private static bool Same(UpscalingContextDescription a, UpscalingContextDescription b) =>
            a.CameraId == b.CameraId && a.OutputWidth == b.OutputWidth && a.OutputHeight == b.OutputHeight && a.Quality == b.Quality;
    }
}
