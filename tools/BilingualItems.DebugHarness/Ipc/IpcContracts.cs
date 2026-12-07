namespace BilingualItems.DebugHarness.Ipc;

public sealed class IpcSuiteRequest
{
    public string? RunId { get; set; }
    public string? OutputDirectory { get; set; }
    public string? Suite { get; set; } = "all";
    public List<string>? Scenarios { get; set; }
    public string? AutoLoadSave { get; set; }
    public float[]? UiScales { get; set; }
    public bool[]? SecondaryFirstModes { get; set; }
    public string[]? SecondaryFontSizes { get; set; }
    public string[]? SecondaryLanguages { get; set; }
    public string[]? PrimaryLocales { get; set; }
    public bool? CaptureUiLayer { get; set; }
    public bool? CaptureCompositedLayer { get; set; }
    public int? SettleFrames { get; set; }
    public int BenchmarkWarmupFrames { get; set; }
    public int BenchmarkMeasureFrames { get; set; }
    public bool ExitAfterRun { get; set; }
}

public sealed class IpcResultPointer
{
    public string RunId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string SummaryPath { get; set; } = string.Empty;
    public string CompletedAtUtc { get; set; } = string.Empty;
    public int OkCount { get; set; }
    public int SkippedCount { get; set; }
    public int FailedCount { get; set; }
    public int NewErrorCount { get; set; }
    public string? Error { get; set; }
}
