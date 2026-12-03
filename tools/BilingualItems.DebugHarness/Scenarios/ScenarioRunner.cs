using System.Diagnostics;
using System.Text.Json;
using BilingualItems.DebugHarness.Capture;
using BilingualItems.DebugHarness.Input;
using BilingualItems.DebugHarness.Telemetry;
using StardewModdingAPI;
using StardewValley;

namespace BilingualItems.DebugHarness.Scenarios;

public sealed class ScenarioRunOptions
{
    public string RunId { get; set; } = DateTime.Now.ToString("yyyyMMdd_HHmmss");
    public string OutputDirectory { get; set; } = string.Empty;
    public List<ISurfaceScenario> Scenarios { get; set; } = new();
    public float[] UiScales { get; set; } = Array.Empty<float>();
    public bool?[] SecondaryFirstModes { get; set; } = new bool?[] { null };
    public bool CaptureComposited { get; set; } = true;
    public bool CaptureUi { get; set; } = true;
    public int SettleFrames { get; set; } = 4;
    public int BenchmarkWarmupFrames { get; set; }
    public int BenchmarkMeasureFrames { get; set; }
    public bool FreezeTime { get; set; } = true;
    public bool ExitAfterRun { get; set; }
    public Action<RunSummary>? OnCompleted { get; set; }
}

public sealed class ScenarioRunner
{
    private enum RunnerPhase
    {
        Idle,
        OpenScenario,
        SettleOpen,
        ApplyHover,
        SettleHover,
        BenchmarkWarmup,
        BenchmarkMeasure,
        WaitCapture,
        NextStep,
        PendingQuit
    }

    private readonly IMonitor _monitor;
    private readonly IModHelper _helper;
    private readonly Func<IBilingualDiagnosticsApi?> _getDiagnosticsApi;

    private RunnerPhase _phase = RunnerPhase.Idle;
    private ScenarioRunOptions? _options;
    private RunSummary? _summary;
    private Queue<(ISurfaceScenario Scenario, float Scale, bool? SecondaryFirstMode)> _queue = new();
    private (ISurfaceScenario Scenario, float Scale, bool? SecondaryFirstMode) _currentWork;
    private bool? _activeSecondaryFirstMode;
    private IDisposable? _activeConfigOverride;
    private ScenarioContext? _currentContext;
    private TelemetryCollector? _currentTelemetry;
    private ScenarioRunResult? _currentResult;
    private int _ticksRemaining;
    private int _captureWaitTicks;
    private double _currentOpenMs;
    private double _currentHoverMs;
    private float _originalUiScale = 1f;
    private bool _originalPauseOutOfFocus = true;
    private long _logStartOffset;

    public bool IsIdle => _phase == RunnerPhase.Idle;

    public ScenarioRunner(IMonitor monitor, IModHelper helper, Func<IBilingualDiagnosticsApi?> getDiagnosticsApi)
    {
        _monitor = monitor;
        _helper = helper;
        _getDiagnosticsApi = getDiagnosticsApi;
    }

    public bool StartRun(ScenarioRunOptions options)
    {
        if (!IsIdle)
        {
            _monitor.Log("ScenarioRunner is already running.", LogLevel.Warn);
            return false;
        }
        if (!Context.IsWorldReady)
        {
            _monitor.Log("ScenarioRunner cannot start: world is not ready (load a save first).", LogLevel.Error);
            return false;
        }

        _options = options;
        _originalUiScale = Game1.options.desiredUIScale;
        _originalPauseOutOfFocus = Game1.options.pauseWhenOutOfFocus;
        Game1.options.pauseWhenOutOfFocus = false;
        _logStartOffset = SmapiLogScanner.CaptureOffset();
        Directory.CreateDirectory(options.OutputDirectory);

        float[] scales = options.UiScales.Length > 0 ? options.UiScales : new[] { Game1.options.uiScale };
        bool?[] sfModes = options.SecondaryFirstModes is { Length: > 0 }
            ? options.SecondaryFirstModes
            : new bool?[] { null };

        _queue = new Queue<(ISurfaceScenario, float, bool?)>();
        foreach (bool? sfMode in sfModes)
        {
            foreach (float scale in scales)
            {
                foreach (ISurfaceScenario s in options.Scenarios)
                    _queue.Enqueue((s, scale, sfMode));
            }
        }

        IBilingualDiagnosticsApi? diag = _getDiagnosticsApi();
        _summary = new RunSummary
        {
            RunId = options.RunId,
            Status = "running",
            StartedAtUtc = DateTime.UtcNow.ToString("O"),
            OutputDirectory = options.OutputDirectory,
            Environment = new RunEnvironmentInfo
            {
                GameVersion = Game1.version,
                SaveFolder = Constants.SaveFolderName ?? string.Empty,
                LiveLocale = LocalizedContentManager.CurrentLanguageString ?? "en",
                UiScale = Game1.options.uiScale,
                ZoomLevel = Game1.options.zoomLevel,
                ViewportWidth = Game1.uiViewport.Width,
                ViewportHeight = Game1.uiViewport.Height,
                BilingualItemsLoaded = _helper.ModRegistry.IsLoaded("GiaHung.BilingualItems"),
                BilingualAuditReport = SafeGetAudit(diag)
            }
        };

        _monitor.Log($"Starting visual test run '{options.RunId}' ({_queue.Count} step(s)) -> {options.OutputDirectory}", LogLevel.Info);
        _phase = RunnerPhase.NextStep;
        return true;
    }

    public void OnUpdateTicked()
    {
        if (_phase == RunnerPhase.Idle)
            return;

        if (_phase == RunnerPhase.PendingQuit)
        {
            if (--_ticksRemaining <= 0)
            {
                _phase = RunnerPhase.Idle;
                _monitor.Log("DebugHarness exiting game cleanly (without saving) per request.", LogLevel.Info);
                Game1.quit = true;
            }
            return;
        }

        if (_options?.FreezeTime == true && Context.IsWorldReady)
            Game1.gameTimeInterval = 0;

        switch (_phase)
        {
            case RunnerPhase.NextStep:
                AdvanceToNextStep();
                break;

            case RunnerPhase.OpenScenario:
                ExecuteOpen();
                break;

            case RunnerPhase.SettleOpen:
                if (--_ticksRemaining <= 0)
                    _phase = RunnerPhase.ApplyHover;
                break;

            case RunnerPhase.ApplyHover:
                ExecuteHover();
                break;

            case RunnerPhase.SettleHover:
                if (--_ticksRemaining <= 0)
                    ArmCapture();
                break;

            case RunnerPhase.BenchmarkWarmup:
                if (--_ticksRemaining <= 0)
                {
                    FrameBenchmarkProfiler.StartMeasurement();
                    _ticksRemaining = _options!.BenchmarkMeasureFrames * 3 + 30;
                    _phase = RunnerPhase.BenchmarkMeasure;
                }
                break;

            case RunnerPhase.BenchmarkMeasure:
                if (FrameBenchmarkProfiler.DrawSampleCount >= _options!.BenchmarkMeasureFrames || --_ticksRemaining <= 0)
                {
                    _currentResult!.Performance = FrameBenchmarkProfiler.StopAndBuildSummary(_currentOpenMs, _currentHoverMs);
                    ArmCapture();
                }
                break;

            case RunnerPhase.WaitCapture:
                CheckCaptureCompletion();
                break;
        }
    }

    public void ForceAbort(string reason)
    {
        CleanupCurrentStep();
        DisposeConfigOverride();
        if (_options != null)
        {
            Game1.options.pauseWhenOutOfFocus = _originalPauseOutOfFocus;
            if (_options.UiScales.Length > 0)
                ApplyUiScale(_originalUiScale);
        }
        if (_summary != null)
        {
            _summary.Status = "aborted";
            _summary.Error = reason;
            _summary.CompletedAtUtc = DateTime.UtcNow.ToString("O");
        }
        _phase = RunnerPhase.Idle;
    }

    private void AdvanceToNextStep()
    {
        if (_queue.Count == 0)
        {
            FinalizeRun();
            return;
        }

        _currentWork = _queue.Dequeue();
        if (_currentWork.SecondaryFirstMode != _activeSecondaryFirstMode)
        {
            DisposeConfigOverride();
            _activeSecondaryFirstMode = _currentWork.SecondaryFirstMode;
            if (_activeSecondaryFirstMode.HasValue)
                _activeConfigOverride = _getDiagnosticsApi()?.PushDiagnosticConfigOverride(_activeSecondaryFirstMode.Value);
        }

        if (_options!.UiScales.Length > 0 && Math.Abs(Game1.options.uiScale - _currentWork.Scale) > 0.001f)
            ApplyUiScale(_currentWork.Scale);

        _currentResult = new ScenarioRunResult
        {
            Id = _currentWork.Scenario.Id,
            Phase = _currentWork.Scenario.Phase,
            UiScale = _currentWork.Scale,
            SecondaryFirst = _currentWork.SecondaryFirstMode,
            Status = "running"
        };
        _phase = RunnerPhase.OpenScenario;
    }

    private void ExecuteOpen()
    {
        try
        {
            Game1.exitActiveMenu();
            SyntheticCursorController.ClearOverride();
            FrameBenchmarkProfiler.ResetScenario();
            _currentOpenMs = 0;
            _currentHoverMs = 0;
            _currentContext = new ScenarioContext(_monitor, _helper)
            {
                OutputDirectory = _options?.OutputDirectory,
                SecondaryFirstMode = _currentWork.SecondaryFirstMode
            };
            _currentTelemetry = new TelemetryCollector(_getDiagnosticsApi());

            long openStart = Stopwatch.GetTimestamp();
            _currentWork.Scenario.Open(_currentContext);
            _currentOpenMs = (Stopwatch.GetTimestamp() - openStart) * 1000.0 / Stopwatch.Frequency;

            if (_currentContext.SkipCapture)
            {
                _currentResult!.Status = "skipped";
                _currentResult.Notes = _currentContext.SkipReason ?? _currentContext.Notes;
                _currentResult.Telemetry = _currentTelemetry.BuildSummary();
                _summary!.Scenarios.Add(_currentResult);
                CleanupCurrentStep();
                _phase = RunnerPhase.NextStep;
                return;
            }

            _ticksRemaining = Math.Max(1, _options!.SettleFrames);
            _phase = RunnerPhase.SettleOpen;
        }
        catch (Exception ex)
        {
            FailCurrentStep($"Open failed: {ex.Message}", ex);
        }
    }

    private void ExecuteHover()
    {
        try
        {
            FrameBenchmarkProfiler.ArmColdFirstDraw();
            long hoverStart = Stopwatch.GetTimestamp();
            _currentWork.Scenario.ApplyHover(_currentContext!, Game1.activeClickableMenu);
            _currentHoverMs = (Stopwatch.GetTimestamp() - hoverStart) * 1000.0 / Stopwatch.Frequency;

            if (_options!.BenchmarkMeasureFrames > 0)
            {
                _ticksRemaining = Math.Max(1, _options.BenchmarkWarmupFrames);
                _phase = RunnerPhase.BenchmarkWarmup;
            }
            else
            {
                _ticksRemaining = Math.Max(1, _options.SettleFrames);
                _phase = RunnerPhase.SettleHover;
            }
        }
        catch (Exception ex)
        {
            FailCurrentStep($"ApplyHover failed: {ex.Message}", ex);
        }
    }

    private void ArmCapture()
    {
        bool wantComp = _options!.CaptureComposited;
        bool wantUi = _options.CaptureUi && _currentWork.Scenario.CaptureUiLayer;
        if (!wantComp && !wantUi)
        {
            _currentResult!.Notes = _currentContext?.Notes;
            _currentResult.Telemetry = _currentTelemetry?.BuildSummary() ?? new ScenarioTelemetrySummary();
            _currentResult.Status = "ok";
            _summary!.Scenarios.Add(_currentResult);
            CleanupCurrentStep();
            _phase = RunnerPhase.NextStep;
            return;
        }

        string scaleTag = _options.UiScales.Length > 1 ? $"_s{_currentWork.Scale:0.00}" : string.Empty;
        string stepDir = _currentWork.SecondaryFirstMode.HasValue
            ? Path.Combine(_options.OutputDirectory, _currentWork.SecondaryFirstMode.Value ? "sf_true" : "sf_false")
            : _options.OutputDirectory;
        Directory.CreateDirectory(stepDir);

        string prefix = Path.Combine(stepDir, $"{_currentWork.Scenario.Id}{scaleTag}");
        FrameCaptureService.ArmCapture(
            $"{prefix}_composited.png",
            $"{prefix}_ui.png",
            wantComp,
            wantUi);
        _captureWaitTicks = 60;
        _phase = RunnerPhase.WaitCapture;
    }

    private void CheckCaptureCompletion()
    {
        if (FrameCaptureService.TryConsumeResult(out CaptureResult? cap) && cap != null)
        {
            _currentResult!.CompositedImage = cap.CompositedPath;
            _currentResult.UiImage = cap.UiPath;
            _currentResult.UiSkippedReason = cap.UiSkippedReason;
            _currentResult.Notes = _currentContext?.Notes;
            _currentResult.Telemetry = _currentTelemetry?.BuildSummary() ?? new ScenarioTelemetrySummary();

            if (cap.Succeeded)
            {
                _currentResult.Status = "ok";
            }
            else
            {
                _currentResult.Status = "failed";
                _currentResult.Error = cap.Error ?? "Capture produced no images.";
            }

            _summary!.Scenarios.Add(_currentResult);
            CleanupCurrentStep();
            _phase = RunnerPhase.NextStep;
            return;
        }

        if (--_captureWaitTicks <= 0)
            FailCurrentStep("Timed out waiting for renderScreenBuffer capture.", null);
    }

    private void FailCurrentStep(string message, Exception? ex)
    {
        _monitor.Log($"Scenario '{_currentWork.Scenario.Id}' failed: {message}", LogLevel.Error);
        if (ex != null)
            _monitor.Log(ex.ToString(), LogLevel.Trace);

        if (_currentResult != null)
        {
            _currentResult.Status = "failed";
            _currentResult.Error = message;
            _currentResult.Telemetry = _currentTelemetry?.BuildSummary() ?? new ScenarioTelemetrySummary();
            _summary?.Scenarios.Add(_currentResult);
        }

        CleanupCurrentStep();
        _phase = RunnerPhase.NextStep;
    }

    private void CleanupCurrentStep()
    {
        try
        {
            FrameBenchmarkProfiler.ResetScenario();
            SyntheticCursorController.ClearOverride();
            FrameCaptureService.Reset();
            if (_currentContext != null)
            {
                try { _currentWork.Scenario?.Teardown(_currentContext); }
                catch (Exception ex) { _monitor.Log($"Teardown error: {ex.Message}", LogLevel.Warn); }
            }
            Game1.exitActiveMenu();
            Game1.activeClickableMenu = null;
        }
        finally
        {
            _currentTelemetry?.Dispose();
            _currentTelemetry = null;
            _currentContext = null;
            _currentResult = null;
        }
    }

    private void FinalizeRun()
    {
        DisposeConfigOverride();
        if (_options != null)
        {
            Game1.options.pauseWhenOutOfFocus = _originalPauseOutOfFocus;
            if (_options.UiScales.Length > 0)
                ApplyUiScale(_originalUiScale);
        }
        SyntheticCursorController.ClearOverride();

        if (_summary != null && _options != null)
        {
            _summary.SmapiLogDelta = SmapiLogScanner.ReadDelta(_logStartOffset);
            bool anyFailed = _summary.Scenarios.Any(s => s.Status == "failed");
            _summary.Status = anyFailed ? "completed_with_failures" : "completed";
            _summary.CompletedAtUtc = DateTime.UtcNow.ToString("O");

            string summaryPath = Path.Combine(_options.OutputDirectory, "run_summary.json");
            string json = JsonSerializer.Serialize(_summary, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(summaryPath, json);

            int okCount = _summary.Scenarios.Count(s => s.Status == "ok");
            int skipCount = _summary.Scenarios.Count(s => s.Status == "skipped");
            int failCount = _summary.Scenarios.Count(s => s.Status == "failed");
            _monitor.Log($"Visual suite '{_summary.RunId}' finished: ok={okCount}, skipped={skipCount}, failed={failCount}, newErrors={_summary.SmapiLogDelta.NewErrors.Count}. Summary: {summaryPath}", LogLevel.Info);

            _options.OnCompleted?.Invoke(_summary);

            if (_options.ExitAfterRun)
            {
                _ticksRemaining = 10;
                _phase = RunnerPhase.PendingQuit;
                return;
            }
        }

        _phase = RunnerPhase.Idle;
    }

    private void DisposeConfigOverride()
    {
        try { _activeConfigOverride?.Dispose(); }
        catch { /* Ignore restore failure on dispose. */ }
        _activeConfigOverride = null;
        _activeSecondaryFirstMode = null;
    }

    private static string? SafeGetAudit(IBilingualDiagnosticsApi? diag)
    {
        try { return diag?.GetAuditReport(); }
        catch (Exception ex) { return $"Audit failed: {ex.Message}"; }
    }

    private static void ApplyUiScale(float scale)
    {
        Game1.options.desiredUIScale = scale;
        Game1.game1?.refreshWindowSettings();
    }
}
