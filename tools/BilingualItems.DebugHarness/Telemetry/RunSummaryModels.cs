namespace BilingualItems.DebugHarness.Telemetry;

public sealed class RunSummary
{
    public string RunId { get; set; } = string.Empty;
    public string Status { get; set; } = "running";
    public string StartedAtUtc { get; set; } = string.Empty;
    public string CompletedAtUtc { get; set; } = string.Empty;
    public string OutputDirectory { get; set; } = string.Empty;
    public RunEnvironmentInfo Environment { get; set; } = new();
    public SmapiLogDelta SmapiLogDelta { get; set; } = new();
    public List<ScenarioRunResult> Scenarios { get; set; } = new();
    public string? Error { get; set; }
}

public sealed class RunEnvironmentInfo
{
    public string GameVersion { get; set; } = string.Empty;
    public string SaveFolder { get; set; } = string.Empty;
    public string LiveLocale { get; set; } = string.Empty;
    public float UiScale { get; set; }
    public float ZoomLevel { get; set; }
    public int ViewportWidth { get; set; }
    public int ViewportHeight { get; set; }
    public bool BilingualItemsLoaded { get; set; }
    public string? BilingualAuditReport { get; set; }
}

public sealed class SmapiLogDelta
{
    public List<string> NewErrors { get; set; } = new();
    public List<string> NewWarnings { get; set; } = new();
}

public sealed class ScenarioRunResult
{
    public string Id { get; set; } = string.Empty;
    public string Phase { get; set; } = string.Empty;
    public float UiScale { get; set; } = 1.0f;
    public bool? SecondaryFirst { get; set; }
    public string? SecondaryFontSize { get; set; }
    public string? SecondaryLanguage { get; set; }
    public string? PrimaryLocale { get; set; }
    public string Status { get; set; } = "pending";
    public string? CompositedImage { get; set; }
    public string? UiImage { get; set; }
    public string? UiSkippedReason { get; set; }
    public string? Notes { get; set; }
    public string? Error { get; set; }
    public ScenarioTelemetrySummary Telemetry { get; set; } = new();
    public ScenarioPerformanceSummary? Performance { get; set; }
}

public sealed class ScenarioPerformanceSummary
{
    public int SampleFrames { get; set; }
    public double OpenMs { get; set; }
    public double HoverMs { get; set; }
    public double? ColdFirstDrawMs { get; set; }
    public PerformanceMetricStats DrawMs { get; set; } = new();
    public PerformanceMetricStats UpdateMs { get; set; } = new();
    public PerformanceMetricStats FrameIntervalMs { get; set; } = new();
    public long ManagedMemoryDeltaBytes { get; set; }
    public int Gen0Collections { get; set; }
    public int Gen1Collections { get; set; }
    public int Gen2Collections { get; set; }
}

public sealed class PerformanceMetricStats
{
    public int Count { get; set; }
    public double Mean { get; set; }
    public double P50 { get; set; }
    public double P95 { get; set; }
    public double Min { get; set; }
    public double Max { get; set; }
}

public sealed class ScenarioTelemetrySummary
{
    public int MeasureCount { get; set; }
    public int DrawCount { get; set; }
    public int SecondaryFontDrawCount { get; set; }
    public int ViewportOverflowCount { get; set; }
    public Dictionary<string, int> BackendCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<RenderTelemetrySample> Samples { get; set; } = new();
}

public sealed class RenderTelemetrySample
{
    public string Phase { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public string Backend { get; set; } = string.Empty;
    public float Width { get; set; }
    public float Height { get; set; }
    public float PosX { get; set; }
    public float PosY { get; set; }
    public int LineCount { get; set; }
    public bool UsedSecondaryFont { get; set; }
    public bool ViewportOverflow { get; set; }
}
