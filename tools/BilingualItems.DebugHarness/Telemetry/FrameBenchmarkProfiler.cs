using System.Diagnostics;
using BilingualItems.DebugHarness.Capture;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;

namespace BilingualItems.DebugHarness.Telemetry;

/// <summary>
/// Harness-only Harmony profiler for <c>Game1._draw</c>, <c>Game1._update</c>,
/// inter-frame intervals, cold first draw after hover, and GC/managed memory deltas.
/// Explicitly gated off whenever <see cref="FrameCaptureService.IsPending"/> is true
/// so PNG readback/encoding never contaminates benchmark timings.
/// </summary>
public static class FrameBenchmarkProfiler
{
    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    private static IMonitor? _monitor;
    private static bool _installed;
    private static volatile bool _awaitingColdFirstDraw;
    private static volatile bool _measuring;

    private static double? _coldFirstDrawMs;
    private static long _lastDrawStartTs;
    private static long _startMemoryBytes;
    private static int _startGen0;
    private static int _startGen1;
    private static int _startGen2;

    private static readonly List<double> _drawSamplesMs = new(64);
    private static readonly List<double> _updateSamplesMs = new(64);
    private static readonly List<double> _frameIntervalSamplesMs = new(64);

    public static int DrawSampleCount
    {
        get
        {
            lock (_drawSamplesMs)
                return _drawSamplesMs.Count;
        }
    }

    public static void Install(Harmony harmony, IMonitor monitor)
    {
        if (_installed)
            return;

        _monitor = monitor;

        var drawMethod = AccessTools.Method(typeof(Game1), "_draw", new[] { typeof(GameTime), typeof(RenderTarget2D) });
        if (drawMethod != null)
        {
            harmony.Patch(
                drawMethod,
                prefix: new HarmonyMethod(typeof(FrameBenchmarkProfiler), nameof(DrawPrefix)),
                postfix: new HarmonyMethod(typeof(FrameBenchmarkProfiler), nameof(DrawPostfix)));
            monitor.Log("FrameBenchmarkProfiler hooked Game1._draw(GameTime, RenderTarget2D).", LogLevel.Trace);
        }
        else
        {
            monitor.Log("FrameBenchmarkProfiler failed: Game1._draw(GameTime, RenderTarget2D) not found.", LogLevel.Warn);
        }

        var updateMethod = AccessTools.Method(typeof(Game1), "_update", new[] { typeof(GameTime) });
        if (updateMethod != null)
        {
            harmony.Patch(
                updateMethod,
                prefix: new HarmonyMethod(typeof(FrameBenchmarkProfiler), nameof(UpdatePrefix)),
                postfix: new HarmonyMethod(typeof(FrameBenchmarkProfiler), nameof(UpdatePostfix)));
            monitor.Log("FrameBenchmarkProfiler hooked Game1._update(GameTime).", LogLevel.Trace);
        }
        else
        {
            monitor.Log("FrameBenchmarkProfiler failed: Game1._update(GameTime) not found.", LogLevel.Warn);
        }

        _installed = true;
    }

    public static void ResetScenario()
    {
        _measuring = false;
        _awaitingColdFirstDraw = false;
        _coldFirstDrawMs = null;
        _lastDrawStartTs = 0;
        lock (_drawSamplesMs) _drawSamplesMs.Clear();
        lock (_updateSamplesMs) _updateSamplesMs.Clear();
        lock (_frameIntervalSamplesMs) _frameIntervalSamplesMs.Clear();
    }

    public static void ArmColdFirstDraw()
    {
        _coldFirstDrawMs = null;
        _awaitingColdFirstDraw = true;
    }

    public static void StartMeasurement()
    {
        lock (_drawSamplesMs) _drawSamplesMs.Clear();
        lock (_updateSamplesMs) _updateSamplesMs.Clear();
        lock (_frameIntervalSamplesMs) _frameIntervalSamplesMs.Clear();

        _startMemoryBytes = GC.GetTotalMemory(false);
        _startGen0 = GC.CollectionCount(0);
        _startGen1 = GC.CollectionCount(1);
        _startGen2 = GC.CollectionCount(2);
        _measuring = true;
    }

    public static ScenarioPerformanceSummary StopAndBuildSummary(double openMs, double hoverMs)
    {
        _measuring = false;
        long endMemoryBytes = GC.GetTotalMemory(false);
        int gen0Delta = GC.CollectionCount(0) - _startGen0;
        int gen1Delta = GC.CollectionCount(1) - _startGen1;
        int gen2Delta = GC.CollectionCount(2) - _startGen2;

        double[] drawCopy;
        double[] updateCopy;
        double[] intervalCopy;
        lock (_drawSamplesMs) drawCopy = _drawSamplesMs.ToArray();
        lock (_updateSamplesMs) updateCopy = _updateSamplesMs.ToArray();
        lock (_frameIntervalSamplesMs) intervalCopy = _frameIntervalSamplesMs.ToArray();

        return new ScenarioPerformanceSummary
        {
            SampleFrames = drawCopy.Length,
            OpenMs = Math.Round(openMs, 3),
            HoverMs = Math.Round(hoverMs, 3),
            ColdFirstDrawMs = _coldFirstDrawMs.HasValue ? Math.Round(_coldFirstDrawMs.Value, 3) : null,
            DrawMs = ComputeStats(drawCopy),
            UpdateMs = ComputeStats(updateCopy),
            FrameIntervalMs = ComputeStats(intervalCopy),
            ManagedMemoryDeltaBytes = endMemoryBytes - _startMemoryBytes,
            Gen0Collections = Math.Max(0, gen0Delta),
            Gen1Collections = Math.Max(0, gen1Delta),
            Gen2Collections = Math.Max(0, gen2Delta)
        };
    }

    private struct DrawTimingState
    {
        public long StartTs;
        public bool IsCold;
        public bool IsMeasure;
    }

    private static void DrawPrefix(out DrawTimingState __state)
    {
        if (FrameCaptureService.IsPending)
        {
            _lastDrawStartTs = 0;
            __state = default;
            return;
        }

        long now = Stopwatch.GetTimestamp();
        if (_measuring && _lastDrawStartTs > 0)
        {
            double intervalMs = (now - _lastDrawStartTs) * TicksToMs;
            lock (_frameIntervalSamplesMs)
                _frameIntervalSamplesMs.Add(intervalMs);
        }
        _lastDrawStartTs = now;

        bool isCold = _awaitingColdFirstDraw;
        bool isMeasure = _measuring;
        if (!isCold && !isMeasure)
        {
            __state = default;
            return;
        }

        __state = new DrawTimingState
        {
            StartTs = now,
            IsCold = isCold,
            IsMeasure = isMeasure
        };
    }

    private static void DrawPostfix(DrawTimingState __state)
    {
        if (__state.StartTs == 0 || FrameCaptureService.IsPending)
            return;

        double elapsedMs = (Stopwatch.GetTimestamp() - __state.StartTs) * TicksToMs;

        if (__state.IsCold && _awaitingColdFirstDraw)
        {
            _coldFirstDrawMs = elapsedMs;
            _awaitingColdFirstDraw = false;
        }

        if (__state.IsMeasure && _measuring)
        {
            lock (_drawSamplesMs)
                _drawSamplesMs.Add(elapsedMs);
        }
    }

    private static void UpdatePrefix(out long __state)
    {
        if (!_measuring || FrameCaptureService.IsPending)
        {
            __state = 0;
            return;
        }

        __state = Stopwatch.GetTimestamp();
    }

    private static void UpdatePostfix(long __state)
    {
        if (__state == 0 || !_measuring || FrameCaptureService.IsPending)
            return;

        double elapsedMs = (Stopwatch.GetTimestamp() - __state) * TicksToMs;
        lock (_updateSamplesMs)
            _updateSamplesMs.Add(elapsedMs);
    }

    private static PerformanceMetricStats ComputeStats(double[] values)
    {
        if (values.Length == 0)
            return new PerformanceMetricStats();

        Array.Sort(values);
        double sum = 0;
        for (int i = 0; i < values.Length; i++)
            sum += values[i];

        return new PerformanceMetricStats
        {
            Count = values.Length,
            Mean = Math.Round(sum / values.Length, 3),
            P50 = Math.Round(Percentile(values, 0.50), 3),
            P95 = Math.Round(Percentile(values, 0.95), 3),
            Min = Math.Round(values[0], 3),
            Max = Math.Round(values[^1], 3)
        };
    }

    private static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 1)
            return sorted[0];

        double idx = p * (sorted.Length - 1);
        int lo = (int)Math.Floor(idx);
        int hi = (int)Math.Ceiling(idx);
        if (lo == hi)
            return sorted[lo];

        double frac = idx - lo;
        return sorted[lo] + (sorted[hi] - sorted[lo]) * frac;
    }
}
