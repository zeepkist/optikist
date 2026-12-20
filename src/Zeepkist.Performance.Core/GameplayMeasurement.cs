using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ZeepCentraal.Optikist;

public enum GameplayMeasurementScenario { LargeTrack, DenseLights, Multiplayer, ReflectiveInterior }

public struct GameplayFrameSample
{
    public const string CsvHeader = "frame,elapsed_s,gameplay_s,frame_ms,cpu_ms,gpu_ms,gpu_timestamp,main_thread_ms,gc_bytes,draw_calls,reflection_latency_ms,job_prepare_ms,job_wait_ms,camera_x,camera_y,camera_z,camera_rotation_x,camera_rotation_y,camera_rotation_z,camera_rotation_w,working_set_bytes,gfx_used_bytes,probe_requests,probe_pending,adaptive_level";
    public int Frame;
    public ulong GpuTimestamp;
    public double Elapsed, GameplayTime, FrameMs, CpuMs, GpuMs, MainThreadMs, GcBytes, DrawCalls;
    public double ReflectionLatencyMs, JobPreparationMs, JobWaitMs;
    public long? WorkingSetBytes, GraphicsBytes;
    public int? ProbeRequests, ProbePending, AdaptiveLevel;
    public float CameraX, CameraY, CameraZ, RotationX, RotationY, RotationZ, RotationW;
    public void WriteCsv(TextWriter writer)
    {
        writer.Write(Frame.ToString(CultureInfo.InvariantCulture));
        Write(writer, Elapsed); Write(writer, GameplayTime); Write(writer, FrameMs); Write(writer, CpuMs); Write(writer, GpuMs);
        writer.Write(','); if (GpuTimestamp != 0) writer.Write(GpuTimestamp.ToString(CultureInfo.InvariantCulture));
        Write(writer, MainThreadMs); Write(writer, GcBytes); Write(writer, DrawCalls); Write(writer, ReflectionLatencyMs);
        Write(writer, JobPreparationMs); Write(writer, JobWaitMs);
        Write(writer, CameraX); Write(writer, CameraY); Write(writer, CameraZ);
        Write(writer, RotationX); Write(writer, RotationY); Write(writer, RotationZ); Write(writer, RotationW);
        Write(writer, (double?)WorkingSetBytes ?? double.NaN);
        Write(writer, (double?)GraphicsBytes ?? double.NaN);
        Write(writer, (double?)ProbeRequests ?? double.NaN);
        Write(writer, (double?)ProbePending ?? double.NaN);
        Write(writer, (double?)AdaptiveLevel ?? double.NaN);
        writer.WriteLine();
    }
    private static void Write(TextWriter writer, double value)
    { writer.Write(','); if (GameplayStatistics.Finite(value)) writer.Write(value.ToString("R", CultureInfo.InvariantCulture)); }
}

public sealed class GameplayStatistics
{
    public int Samples { get; private set; }
    public double MeanMs { get; private set; }
    public double MeanFps => Samples == 0 ? double.NaN : 1000 / MeanMs;
    public double OnePercentLowFps { get; private set; } = double.NaN;
    public double P99Ms { get; private set; } = double.NaN;
    public static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    public static GameplayStatistics Analyze(IReadOnlyList<double> milliseconds, bool allowZero = false)
    {
        var sorted = new List<double>(milliseconds.Count);
        double sum = 0;
        for (int index = 0; index < milliseconds.Count; index++)
        { double value = milliseconds[index]; if (Finite(value) && (value > 0 || (allowZero && value == 0))) { sorted.Add(value); sum += value; } }
        var result = new GameplayStatistics { Samples = sorted.Count };
        if (sorted.Count == 0) return result;
        sorted.Sort(); result.MeanMs = sum / sorted.Count;
        result.P99Ms = sorted[(int)Math.Ceiling(sorted.Count * 0.99) - 1];
        int worstCount = Math.Max(1, (int)Math.Ceiling(sorted.Count * 0.01)); double worst = 0;
        for (int index = sorted.Count - worstCount; index < sorted.Count; index++) worst += sorted[index];
        result.OnePercentLowFps = 1000 / (worst / worstCount);
        return result;
    }
}
