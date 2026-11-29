using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace BilingualItems.DebugHarness.AutoLoad;

/// <summary>
/// Automatically loads a designated test save from <see cref="TitleMenu"/> when requested
/// by IPC or <see cref="ModConfig.AutoLoadSaveFolder"/>.
/// </summary>
public sealed class SaveAutoLoader
{
    private readonly IMonitor _monitor;
    private string? _pendingSaveFolder;
    private bool _loadTriggered;
    private int _titleSettleTicks;
    private int _worldSettleTicks;
    private Action? _onWorldReady;
    private Action<string>? _onLoadFailed;

    public bool IsActive => !string.IsNullOrWhiteSpace(_pendingSaveFolder);

    public SaveAutoLoader(IMonitor monitor)
    {
        _monitor = monitor;
    }

    public void RequestAutoLoad(string saveFolderOrLatest, Action onWorldReady, Action<string> onLoadFailed)
    {
        _pendingSaveFolder = saveFolderOrLatest;
        _loadTriggered = false;
        _titleSettleTicks = 30;
        _worldSettleTicks = 45;
        _onWorldReady = onWorldReady;
        _onLoadFailed = onLoadFailed;
        _monitor.Log($"Queued auto-load for save '{saveFolderOrLatest}'.", LogLevel.Info);
    }

    public void OnSaveLoaded()
    {
        if (!IsActive)
            return;

        _worldSettleTicks = 45;
        _monitor.Log("Test save loaded; settling world before starting scenarios...", LogLevel.Info);
    }

    public void OnUpdateTicked()
    {
        if (!IsActive)
            return;

        if (Context.IsWorldReady)
        {
            if (_worldSettleTicks > 0)
            {
                _worldSettleTicks--;
                return;
            }

            Action? ready = _onWorldReady;
            Clear();
            ready?.Invoke();
            return;
        }

        if (_loadTriggered)
            return;

        if (Game1.activeClickableMenu is not TitleMenu titleMenu)
            return;

        if (TitleMenu.subMenu != null || titleMenu.isTransitioningButtons || Game1.globalFade || Game1.fadeToBlack || Game1.currentLoader != null)
            return;

        if (--_titleSettleTicks > 0)
            return;

        string? resolved = ResolveSaveFolder(_pendingSaveFolder!);
        if (string.IsNullOrWhiteSpace(resolved))
        {
            string err = $"Auto-load save '{_pendingSaveFolder}' could not be found under %APPDATA%\\StardewValley\\Saves.";
            _monitor.Log(err, LogLevel.Error);
            Action<string>? fail = _onLoadFailed;
            Clear();
            fail?.Invoke(err);
            return;
        }

        _loadTriggered = true;
        _worldSettleTicks = 45;
        Game1.options.pauseWhenOutOfFocus = false;
        _monitor.Log($"Auto-loading test save '{resolved}' via SaveGame.Load...", LogLevel.Info);
        SaveGame.Load(resolved);
        Game1.exitActiveMenu();
    }

    public void Clear()
    {
        _pendingSaveFolder = null;
        _loadTriggered = false;
        _titleSettleTicks = 0;
        _worldSettleTicks = 0;
        _onWorldReady = null;
        _onLoadFailed = null;
    }

    public static string? ResolveSaveFolder(string folderOrLatest)
    {
        string savesRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "StardewValley",
            "Saves");
        if (!Directory.Exists(savesRoot))
            return null;

        if (string.Equals(folderOrLatest, "latest", StringComparison.OrdinalIgnoreCase))
        {
            var latest = new DirectoryInfo(savesRoot)
                .EnumerateDirectories()
                .Where(d => File.Exists(Path.Combine(d.FullName, d.Name)))
                .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d.FullName, d.Name)))
                .FirstOrDefault();
            return latest?.Name;
        }

        string candidateDir = Path.Combine(savesRoot, folderOrLatest);
        string candidateFile = Path.Combine(candidateDir, folderOrLatest);
        return File.Exists(candidateFile) ? folderOrLatest : null;
    }
}
