#nullable disable
using System;

namespace ZeepCentraal.Optikist
{
    public interface IUpscalingGameplayRuntime
    {
        Upscaler Requested { get; set; }
        UpscalingQuality Quality { get; set; }
        bool Active { get; }
        string Status { get; }
        bool ShutdownComplete { get; }
        void Tick();
        void BeginShutdown();
    }

    /// <summary>Main-thread lazy ownership. Off/unavailable never invokes the GPU factory.</summary>
    public sealed class UpscalingRuntimeHost
    {
        private readonly Func<IUpscalingGameplayRuntime> _factory;
        private IUpscalingGameplayRuntime _runtime;
        private string _failure;
        private bool _closing, _retirementFailed;
        public string Status { get; private set; } = "Upscaling Off";
        public bool Active => !_closing && _failure == null && _runtime != null && _runtime.Active;
        public bool ShutdownComplete => _closing && !_retirementFailed && (_runtime == null || _runtime.ShutdownComplete);
        public UpscalingRuntimeHost(Func<IUpscalingGameplayRuntime> factory)
        { _factory = factory ?? throw new ArgumentNullException(nameof(factory)); }

        public void Tick(Upscaler requested, UpscalingQuality quality, string unavailableReason)
        {
            if (_retirementFailed) return;
            if (_closing)
            {
                try { _runtime?.Tick(); }
                catch (Exception error) { RetainFailedRetirement(error); }
                return;
            }
            string reason = !Enum.IsDefined(typeof(Upscaler), requested) ? "Unknown upscaler" :
                !Enum.IsDefined(typeof(UpscalingQuality), quality) ? "Unknown quality" : unavailableReason;
            bool run = requested == Upscaler.Fsr31 && string.IsNullOrEmpty(reason) && _failure == null;
            try
            {
                if (run && _runtime == null) _runtime = _factory() ?? throw new InvalidOperationException("FSR factory returned no runtime.");
                if (_runtime != null)
                {
                    _runtime.Requested = run ? Upscaler.Fsr31 : Upscaler.Off;
                    if (Enum.IsDefined(typeof(UpscalingQuality), quality)) _runtime.Quality = quality;
                    _runtime.Tick();
                }
                Status = _failure ?? (requested == Upscaler.Off ? "Upscaling Off" :
                    !string.IsNullOrEmpty(reason) ? reason : run ? _runtime.Status : "Requested backend unavailable; vanilla active");
            }
            catch (Exception error)
            {
                _failure = "FSR unavailable until restart: " + error.Message;
                Status = _failure;
                // Keep failed owners alive; never infer GPU completion from an exception.
                try { _runtime?.BeginShutdown(); }
                catch (Exception retirementError) { RetainFailedRetirement(retirementError); }
            }
        }
        public void BeginShutdown()
        {
            if (_closing) return;
            _closing = true;
            try { _runtime?.BeginShutdown(); Status = "Upscaling shutting down"; }
            catch (Exception error) { RetainFailedRetirement(error); }
        }
        private void RetainFailedRetirement(Exception error)
        {
            _retirementFailed = true;
            _failure = Status = "FSR retirement failed; resources retained until exit: " + error.Message;
        }
    }
}
