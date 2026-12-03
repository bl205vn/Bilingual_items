using BilingualItems.DebugHarness.AutoLoad;
using BilingualItems.DebugHarness.Capture;
using BilingualItems.DebugHarness.Input;
using BilingualItems.DebugHarness.Ipc;
using BilingualItems.DebugHarness.Scenarios;
using BilingualItems.DebugHarness.Telemetry;
using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace BilingualItems.DebugHarness;

public sealed class ModEntry : Mod, IDisposable
{
    private ModConfig _config = new();
    private Harmony? _harmony;
    private ScenarioRegistry _registry = new();
    private ScenarioRunner? _runner;
    private SaveAutoLoader? _autoLoader;
    private FileQueueIpcHost? _ipcHost;
    private IBilingualDiagnosticsApi? _diagnosticsApi;
    private ScenarioContext? _interactiveContext;

    public override void Entry(IModHelper helper)
    {
        _config = helper.ReadConfig<ModConfig>();
        _registry = new ScenarioRegistry();

        _harmony = new Harmony(ModManifest.UniqueID);
        FrameCaptureService.Install(_harmony, Monitor);
        SyntheticCursorController.Install(_harmony, Monitor);
        FrameBenchmarkProfiler.Install(_harmony, Monitor);

        _autoLoader = new SaveAutoLoader(Monitor);
        _runner = new ScenarioRunner(Monitor, helper, () => _diagnosticsApi);
        _ipcHost = new FileQueueIpcHost(Monitor, helper, _config, _registry, _runner, _autoLoader);

        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
        helper.Events.GameLoop.SaveLoaded += OnSaveLoaded;
        helper.Events.GameLoop.ReturnedToTitle += OnReturnedToTitle;
        helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;

        RegisterConsoleCommands(helper);
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        _diagnosticsApi = Helper.ModRegistry.GetApi<IBilingualDiagnosticsApi>("GiaHung.BilingualItems");
        Monitor.Log(
            _diagnosticsApi != null
                ? "Connected to Bilingual_items IBilingualDiagnosticsApi for render telemetry."
                : "Bilingual_items IBilingualDiagnosticsApi not available (running visual-only mode).",
            LogLevel.Info);
    }

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
    {
        _autoLoader?.OnSaveLoaded();
    }

    private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
    {
        SyntheticCursorController.ClearOverride();
        FrameCaptureService.Reset();
        _interactiveContext?.RestoreAll();
        _interactiveContext = null;
        if (_runner != null && !_runner.IsIdle)
            _runner.ForceAbort("Returned to title screen.");
    }

    private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
    {
        _autoLoader?.OnUpdateTicked();
        _ipcHost?.OnUpdateTicked();
        _runner?.OnUpdateTicked();
    }

    private void RegisterConsoleCommands(IModHelper helper)
    {
        helper.ConsoleCommands.Add(
            "bdbg_list",
            "List all registered BilingualItems.DebugHarness UI scenarios.",
            (_, _) =>
            {
                var lines = _registry.All.Select(s => $"  [{s.Phase}] {s.Id,-32} - {s.Description}");
                Monitor.Log("Registered DebugHarness scenarios:\n" + string.Join("\n", lines), LogLevel.Info);
            });

        helper.ConsoleCommands.Add(
            "bdbg_open",
            "Open a specific UI scenario interactively. Usage: bdbg_open <scenarioId>",
            (_, args) =>
            {
                if (!Context.IsWorldReady || args.Length == 0)
                {
                    Monitor.Log("Usage (in-game): bdbg_open <scenarioId>", LogLevel.Warn);
                    return;
                }

                ISurfaceScenario? scenario = _registry.GetById(args[0]);
                if (scenario == null)
                {
                    Monitor.Log($"Unknown scenario '{args[0]}'. Run bdbg_list.", LogLevel.Warn);
                    return;
                }

                _interactiveContext?.RestoreAll();
                _interactiveContext = new ScenarioContext(Monitor, Helper);
                scenario.Open(_interactiveContext);
                scenario.ApplyHover(_interactiveContext, Game1.activeClickableMenu);
                Monitor.Log($"Opened scenario '{scenario.Id}'. Run bdbg_close when done.", LogLevel.Info);
            });

        helper.ConsoleCommands.Add(
            "bdbg_capture",
            "Capture current frame (composited + ui) to test-runs/manual/. Usage: bdbg_capture <name>",
            (_, args) =>
            {
                string name = args.Length > 0 ? args[0] : DateTime.Now.ToString("yyyyMMdd_HHmmss");
                string dir = Path.Combine(Helper.DirectoryPath, "test-runs", "manual");
                FrameCaptureService.ArmCapture(
                    Path.Combine(dir, $"{name}_composited.png"),
                    Path.Combine(dir, $"{name}_ui.png"),
                    _config.CaptureCompositedLayer,
                    _config.CaptureUiLayer);
                Monitor.Log($"Armed capture '{name}' -> {dir}", LogLevel.Info);
            });

        helper.ConsoleCommands.Add(
            "bdbg_suite",
            "Run automated UI visual test suite. Usage: bdbg_suite [all|p1|p2|missing|edge|bench|audit|id1,id2] [exit]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || _runner == null)
                {
                    Monitor.Log("Load a save before running bdbg_suite.", LogLevel.Warn);
                    return;
                }

                string suiteArg = args.Length > 0 ? args[0] : "all";
                bool exitAfter = args.Any(a => string.Equals(a, "exit", StringComparison.OrdinalIgnoreCase));
                List<ISurfaceScenario> selection = suiteArg.Contains(',')
                    ? _registry.ResolveSelection(null, suiteArg.Split(','))
                    : _registry.GetById(suiteArg) != null
                        ? _registry.ResolveSelection(null, new[] { suiteArg })
                        : _registry.ResolveSelection(suiteArg, null);

                string runId = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                _runner.StartRun(new ScenarioRunOptions
                {
                    RunId = runId,
                    OutputDirectory = Path.Combine(Helper.DirectoryPath, "test-runs", runId),
                    Scenarios = selection,
                    CaptureComposited = _config.CaptureCompositedLayer,
                    CaptureUi = _config.CaptureUiLayer,
                    SettleFrames = _config.DefaultSettleFrames,
                    FreezeTime = _config.FreezeTimeDuringSuite,
                    ExitAfterRun = exitAfter
                });
            });

        helper.ConsoleCommands.Add(
            "bdbg_bench",
            "Run automated performance benchmark suite without PNG capture. Usage: bdbg_bench [suite=bench] [warmup=5] [frames=30] [exit]",
            (_, args) =>
            {
                if (!Context.IsWorldReady || _runner == null)
                {
                    Monitor.Log("Load a save before running bdbg_bench.", LogLevel.Warn);
                    return;
                }

                string suiteArg = args.Length > 0 ? args[0] : "bench";
                int warmup = args.Length > 1 && int.TryParse(args[1], out int w) ? Math.Max(0, w) : 5;
                int frames = args.Length > 2 && int.TryParse(args[2], out int f) ? Math.Max(1, f) : 30;
                bool exitAfter = args.Any(a => string.Equals(a, "exit", StringComparison.OrdinalIgnoreCase));
                List<ISurfaceScenario> selection = suiteArg.Contains(',')
                    ? _registry.ResolveSelection(null, suiteArg.Split(','))
                    : _registry.GetById(suiteArg) != null
                        ? _registry.ResolveSelection(null, new[] { suiteArg })
                        : _registry.ResolveSelection(suiteArg, null);

                string runId = "bench_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
                _runner.StartRun(new ScenarioRunOptions
                {
                    RunId = runId,
                    OutputDirectory = Path.Combine(Helper.DirectoryPath, "test-runs", runId),
                    Scenarios = selection,
                    CaptureComposited = false,
                    CaptureUi = false,
                    SettleFrames = _config.DefaultSettleFrames,
                    BenchmarkWarmupFrames = warmup,
                    BenchmarkMeasureFrames = frames,
                    FreezeTime = _config.FreezeTimeDuringSuite,
                    ExitAfterRun = exitAfter
                });
            });

        helper.ConsoleCommands.Add(
            "bdbg_debug",
            "Execute a vanilla Stardew Valley DebugCommands command directly. Usage: bdbg_debug <subcommand> [args...]",
            (_, args) =>
            {
                if (args.Length == 0)
                {
                    Monitor.Log("Usage: bdbg_debug <subcommand> [args...]", LogLevel.Warn);
                    return;
                }
                DebugCommands.TryHandle(args);
            });

        helper.ConsoleCommands.Add(
            "bdbg_close",
            "Close active menu, clear synthetic cursor override, and restore interactive test state.",
            (_, _) =>
            {
                SyntheticCursorController.ClearOverride();
                _interactiveContext?.RestoreAll();
                _interactiveContext = null;
                Game1.exitActiveMenu();
                Game1.activeClickableMenu = null;
                Monitor.Log("Cleared synthetic cursor and closed menu.", LogLevel.Info);
            });
    }

    public new void Dispose()
    {
        SyntheticCursorController.ClearOverride();
        FrameCaptureService.Reset();
        _interactiveContext?.RestoreAll();
        _harmony?.UnpatchAll(ModManifest.UniqueID);
        base.Dispose();
    }
}
