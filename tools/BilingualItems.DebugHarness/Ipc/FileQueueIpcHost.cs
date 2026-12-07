using System.Text.Json;
using BilingualItems.DebugHarness.AutoLoad;
using BilingualItems.DebugHarness.Scenarios;
using BilingualItems.DebugHarness.Telemetry;
using StardewModdingAPI;
using StardewValley;

namespace BilingualItems.DebugHarness.Ipc;

public sealed class FileQueueIpcHost
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly IMonitor _monitor;
    private readonly IModHelper _helper;
    private readonly ModConfig _config;
    private readonly ScenarioRegistry _registry;
    private readonly ScenarioRunner _runner;
    private readonly SaveAutoLoader _autoLoader;
    private readonly string _ipcDir;
    private readonly string _requestPath;
    private readonly string _processingPath;
    private readonly string _latestResultPath;

    private int _pollCounter;
    private bool _hasActiveRequest;

    public FileQueueIpcHost(
        IMonitor monitor,
        IModHelper helper,
        ModConfig config,
        ScenarioRegistry registry,
        ScenarioRunner runner,
        SaveAutoLoader autoLoader)
    {
        _monitor = monitor;
        _helper = helper;
        _config = config;
        _registry = registry;
        _runner = runner;
        _autoLoader = autoLoader;
        _ipcDir = Path.Combine(helper.DirectoryPath, "ipc");
        _requestPath = Path.Combine(_ipcDir, "request.json");
        _processingPath = Path.Combine(_ipcDir, "processing.json");
        _latestResultPath = Path.Combine(_ipcDir, "latest_result.json");
        Directory.CreateDirectory(_ipcDir);
    }

    public void OnUpdateTicked()
    {
        if (!_config.EnableFileQueueIpc || _hasActiveRequest || !_runner.IsIdle || _autoLoader.IsActive)
            return;

        if (++_pollCounter < Math.Max(5, _config.IpcPollIntervalTicks))
            return;
        _pollCounter = 0;

        if (!File.Exists(_requestPath))
            return;

        IpcSuiteRequest? req;
        try
        {
            if (File.Exists(_processingPath))
                File.Delete(_processingPath);

            File.Move(_requestPath, _processingPath);
            string raw = File.ReadAllText(_processingPath);
            req = JsonSerializer.Deserialize<IpcSuiteRequest>(raw, JsonOptions);
            if (req == null)
                throw new InvalidDataException("Deserialized request.json was null.");
        }
        catch (Exception ex)
        {
            _monitor.Log($"FileQueueIpcHost failed reading request.json: {ex.Message}", LogLevel.Error);
            WriteErrorPointer("invalid", $"Failed parsing request.json: {ex.Message}");
            TryDeleteProcessing();
            return;
        }

        _hasActiveRequest = true;
        string runId = string.IsNullOrWhiteSpace(req.RunId) ? DateTime.Now.ToString("yyyyMMdd_HHmmss") : req.RunId!;
        req.RunId = runId;

        if (Context.IsWorldReady)
        {
            string currentSave = Constants.SaveFolderName ?? string.Empty;
            string requestedSave = (req.AutoLoadSave ?? string.Empty).Trim();
            string requestedLeaf = Path.GetFileName(requestedSave.TrimEnd('\\', '/'));
            if (!string.IsNullOrWhiteSpace(requestedLeaf) &&
                !string.Equals(requestedLeaf, "latest", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(currentSave, requestedLeaf, StringComparison.OrdinalIgnoreCase))
            {
                string msg = $"Safety abort: game is currently loaded in save '{currentSave}', refusing to run request targeting '{requestedSave}'.";
                _monitor.Log(msg, LogLevel.Error);
                WriteErrorPointer(runId, msg);
                _hasActiveRequest = false;
                TryDeleteProcessing();
                return;
            }

            DispatchRequestInWorld(req);
        }
        else
        {
            string? saveFolder = !string.IsNullOrWhiteSpace(req.AutoLoadSave)
                ? req.AutoLoadSave
                : _config.AutoLoadSaveFolder;

            if (string.IsNullOrWhiteSpace(saveFolder))
            {
                WriteErrorPointer(runId, "World is not loaded and neither request.autoLoadSave nor config.AutoLoadSaveFolder was provided.");
                _hasActiveRequest = false;
                TryDeleteProcessing();
                return;
            }

            _autoLoader.RequestAutoLoad(
                saveFolder,
                onWorldReady: () => DispatchRequestInWorld(req),
                onLoadFailed: err =>
                {
                    WriteErrorPointer(runId, err);
                    _hasActiveRequest = false;
                    TryDeleteProcessing();
                    if (req.ExitAfterRun)
                        Game1.quit = true;
                });
        }
    }

    private void DispatchRequestInWorld(IpcSuiteRequest req)
    {
        List<ISurfaceScenario> selected = _registry.ResolveSelection(req.Suite, req.Scenarios);
        string runId = req.RunId!;
        string outputDir = !string.IsNullOrWhiteSpace(req.OutputDirectory)
            ? req.OutputDirectory.Trim()
            : Path.Combine(_helper.DirectoryPath, "test-runs", runId);

        var runOptions = new ScenarioRunOptions
        {
            RunId = runId,
            OutputDirectory = outputDir,
            Scenarios = selected,
            UiScales = req.UiScales ?? Array.Empty<float>(),
            SecondaryFirstModes = req.SecondaryFirstModes is { Length: > 0 }
                ? req.SecondaryFirstModes.Select(b => (bool?)b).ToArray()
                : new bool?[] { null },
            SecondaryFontSizes = req.SecondaryFontSizes is { Length: > 0 }
                ? req.SecondaryFontSizes.Select(s => string.IsNullOrWhiteSpace(s) ? null : s.Trim()).ToArray()
                : new string?[] { null },
            SecondaryLanguages = req.SecondaryLanguages is { Length: > 0 }
                ? req.SecondaryLanguages.Select(s => string.IsNullOrWhiteSpace(s) ? null : s.Trim()).ToArray()
                : new string?[] { null },
            PrimaryLocales = req.PrimaryLocales is { Length: > 0 }
                ? req.PrimaryLocales.Select(s => string.IsNullOrWhiteSpace(s) ? null : s.Trim()).ToArray()
                : new string?[] { null },
            CaptureComposited = req.CaptureCompositedLayer ?? _config.CaptureCompositedLayer,
            CaptureUi = req.CaptureUiLayer ?? _config.CaptureUiLayer,
            SettleFrames = req.SettleFrames ?? _config.DefaultSettleFrames,
            BenchmarkWarmupFrames = Math.Max(0, req.BenchmarkWarmupFrames),
            BenchmarkMeasureFrames = Math.Max(0, req.BenchmarkMeasureFrames),
            FreezeTime = _config.FreezeTimeDuringSuite,
            ExitAfterRun = req.ExitAfterRun,
            OnCompleted = summary =>
            {
                WriteSummaryPointer(summary);
                _hasActiveRequest = false;
                TryDeleteProcessing();
            }
        };

        if (!_runner.StartRun(runOptions))
        {
            WriteErrorPointer(runId, "ScenarioRunner refused to start.");
            _hasActiveRequest = false;
            TryDeleteProcessing();
        }
    }

    private void WriteSummaryPointer(RunSummary summary)
    {
        var pointer = new IpcResultPointer
        {
            RunId = summary.RunId,
            Status = summary.Status,
            SummaryPath = Path.Combine(summary.OutputDirectory, "run_summary.json"),
            CompletedAtUtc = summary.CompletedAtUtc,
            OkCount = summary.Scenarios.Count(s => s.Status == "ok"),
            SkippedCount = summary.Scenarios.Count(s => s.Status == "skipped"),
            FailedCount = summary.Scenarios.Count(s => s.Status == "failed"),
            NewErrorCount = summary.SmapiLogDelta.NewErrors.Count,
            Error = summary.Error
        };
        WritePointerAtomic(pointer);
    }

    private void WriteErrorPointer(string runId, string error)
    {
        var pointer = new IpcResultPointer
        {
            RunId = runId,
            Status = "failed",
            SummaryPath = string.Empty,
            CompletedAtUtc = DateTime.UtcNow.ToString("O"),
            Error = error
        };
        WritePointerAtomic(pointer);
    }

    private void WritePointerAtomic(IpcResultPointer pointer)
    {
        string tmp = _latestResultPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(pointer, JsonOptions));
        File.Move(tmp, _latestResultPath, overwrite: true);
    }

    private void TryDeleteProcessing()
    {
        try
        {
            if (File.Exists(_processingPath))
                File.Delete(_processingPath);
        }
        catch
        {
            // Ignore cleanup failure.
        }
    }
}
