using System;
using System.Collections.Generic;

namespace ZeepCentraal.Optikist
{
    public sealed class UpscalingBenchmarkSettingsLease : IDisposable
    {
        public const int ModeCount = 7;
        private readonly Upscaler _backend;
        private readonly UpscalingQuality _quality;
        private readonly bool _reference;
        private readonly Action<Upscaler, UpscalingQuality, bool> _apply;
        private bool _disposed;
        public UpscalingBenchmarkSettingsLease(Upscaler backend, UpscalingQuality quality, bool reference,
            Action<Upscaler, UpscalingQuality, bool> apply)
        { _backend = backend; _quality = quality; _reference = reference; _apply = apply ?? throw new ArgumentNullException(nameof(apply)); }
        public void Apply(int index)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UpscalingBenchmarkSettingsLease));
            if (index < 0 || index >= ModeCount) throw new ArgumentOutOfRangeException(nameof(index));
            _apply(index == 0 ? Upscaler.Off : Upscaler.Fsr31,
                index == 0 ? _quality : (UpscalingQuality)((index - 1) / 2), index != 0 && index % 2 == 1);
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true; _apply(_backend, _quality, _reference);
        }
    }
    /// <summary>Bounded benchmark aggregation; no Unity objects or rendering changes.</summary>
    public sealed class UpscalingBenchmarkSamples
    {
        private readonly List<double> _frames = new List<double>();
        private double _total, _gpu, _cpu;
        public int Count => _frames.Count;
        public int GpuCount { get; private set; }
        public int CpuCount { get; private set; }
        public double FramesPerSecond => _total == 0 ? 0 : Count * 1000.0 / _total;
        public double MeanMilliseconds => Count == 0 ? 0 : _total / Count;
        public double MeanGpuMilliseconds => GpuCount == 0 ? 0 : _gpu / GpuCount;
        public double MeanCpuMilliseconds => CpuCount == 0 ? 0 : _cpu / CpuCount;
        public static bool Valid(double value) => value > 0 && value < 60000 && !double.IsNaN(value) && !double.IsInfinity(value);
        public void Add(double frameMs, double gpuMs = 0, double cpuMs = 0)
        {
            if (!Valid(frameMs)) throw new ArgumentOutOfRangeException(nameof(frameMs));
            if (Count >= 60000) throw new InvalidOperationException("Benchmark sample limit reached.");
            _frames.Add(frameMs); _total += frameMs;
            if (Valid(gpuMs)) { _gpu += gpuMs; GpuCount++; }
            if (Valid(cpuMs)) { _cpu += cpuMs; CpuCount++; }
        }
        public double Percentile(double fraction)
        {
            if (double.IsNaN(fraction) || fraction < 0 || fraction > 1) throw new ArgumentOutOfRangeException(nameof(fraction));
            if (Count == 0) return 0;
            var sorted = _frames.ToArray(); Array.Sort(sorted);
            return sorted[Math.Max(0, (int)Math.Ceiling(fraction * Count) - 1)];
        }
    }
}
