using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;

namespace BilingualItems.DebugHarness.Capture;

public sealed record CaptureResult(
    bool Succeeded,
    string? CompositedPath,
    string? UiPath,
    int CompositedWidth,
    int CompositedHeight,
    int UiWidth,
    int UiHeight,
    string? UiSkippedReason,
    string? Error);

/// <summary>
/// Captures dual-layer PNG frames (BackBuffer composited + Game1.uiScreen pure UI)
/// inside a Harmony Postfix on <c>Game1.renderScreenBuffer</c> so compositing is guaranteed complete.
/// </summary>
public static class FrameCaptureService
{
    private static volatile bool _capturePending;
    private static string? _targetCompositedPath;
    private static string? _targetUiPath;
    private static bool _wantComposited;
    private static bool _wantUi;
    private static IMonitor? _monitor;
    private static CaptureResult? _lastResult;

    public static bool IsPending => _capturePending;

    public static void Install(Harmony harmony, IMonitor monitor)
    {
        _monitor = monitor;
        var target = AccessTools.Method(typeof(Game1), "renderScreenBuffer", new[] { typeof(RenderTarget2D) });
        if (target == null)
        {
            monitor.Log("FrameCaptureService failed: Game1.renderScreenBuffer(RenderTarget2D) not found.", LogLevel.Error);
            return;
        }

        var postfix = new HarmonyMethod(typeof(FrameCaptureService), nameof(RenderScreenBufferPostfix));
        harmony.Patch(target, postfix: postfix);
        monitor.Log("FrameCaptureService hooked Game1.renderScreenBuffer(RenderTarget2D).", LogLevel.Trace);
    }

    public static void ArmCapture(string compositedPath, string uiPath, bool captureComposited, bool captureUi)
    {
        _lastResult = null;
        _targetCompositedPath = compositedPath;
        _targetUiPath = uiPath;
        _wantComposited = captureComposited;
        _wantUi = captureUi;
        _capturePending = true;
    }

    public static bool TryConsumeResult(out CaptureResult? result)
    {
        if (_capturePending || _lastResult == null)
        {
            result = null;
            return false;
        }

        result = _lastResult;
        _lastResult = null;
        return true;
    }

    public static void Reset()
    {
        _capturePending = false;
        _lastResult = null;
    }

    private static void RenderScreenBufferPostfix()
    {
        if (!_capturePending)
            return;

        string? compOut = null;
        string? uiOut = null;
        int cw = 0, ch = 0, uw = 0, uh = 0;
        string? uiSkip = null;
        string? error = null;

        try
        {
            GraphicsDevice? device = Game1.graphics?.GraphicsDevice;
            if (device == null || device.IsDisposed)
            {
                error = "GraphicsDevice unavailable or disposed.";
            }
            else
            {
                if (_wantComposited && !string.IsNullOrWhiteSpace(_targetCompositedPath))
                {
                    cw = device.PresentationParameters.BackBufferWidth;
                    ch = device.PresentationParameters.BackBufferHeight;
                    if (cw > 0 && ch > 0)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(_targetCompositedPath)!);
                        var pixels = new Color[cw * ch];
                        device.GetBackBufferData(pixels);
                        using var tex = new Texture2D(device, cw, ch, false, SurfaceFormat.Color);
                        tex.SetData(pixels);
                        using FileStream fs = File.Create(_targetCompositedPath);
                        tex.SaveAsPng(fs, cw, ch);
                        compOut = _targetCompositedPath;
                    }
                }

                if (_wantUi && !string.IsNullOrWhiteSpace(_targetUiPath))
                {
                    RenderTarget2D? uiScreen = Game1.game1?.uiScreen;
                    if (uiScreen == null || uiScreen.IsDisposed)
                    {
                        uiSkip = "Game1.uiScreen is null or disposed.";
                    }
                    else
                    {
                        uw = uiScreen.Width;
                        uh = uiScreen.Height;
                        Directory.CreateDirectory(Path.GetDirectoryName(_targetUiPath)!);
                        using FileStream ufs = File.Create(_targetUiPath);
                        uiScreen.SaveAsPng(ufs, uw, uh);
                        uiOut = _targetUiPath;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            error = ex.ToString();
            _monitor?.Log($"FrameCaptureService error: {ex}", LogLevel.Error);
        }
        finally
        {
            _lastResult = new CaptureResult(
                Succeeded: error == null && (compOut != null || uiOut != null),
                CompositedPath: compOut,
                UiPath: uiOut,
                CompositedWidth: cw,
                CompositedHeight: ch,
                UiWidth: uw,
                UiHeight: uh,
                UiSkippedReason: uiSkip,
                Error: error);
            _capturePending = false;
        }
    }
}
