using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;

namespace BilingualItems.DebugHarness.Input;

/// <summary>
/// Temporarily overrides <c>Game1.getMouseX(bool)</c> / <c>Game1.getMouseY(bool)</c> during
/// active automated hover scenarios so tooltips remain locked regardless of OS cursor placement.
/// </summary>
public static class SyntheticCursorController
{
    private static volatile bool _overrideActive;
    private static int _overrideUiX;
    private static int _overrideUiY;

    public static bool IsOverrideActive => _overrideActive;

    public static void Install(Harmony harmony, IMonitor monitor)
    {
        var getX = AccessTools.Method(typeof(Game1), nameof(Game1.getMouseX), new[] { typeof(bool) });
        var getY = AccessTools.Method(typeof(Game1), nameof(Game1.getMouseY), new[] { typeof(bool) });
        var getOldX = AccessTools.Method(typeof(Game1), nameof(Game1.getOldMouseX), new[] { typeof(bool) });
        var getOldY = AccessTools.Method(typeof(Game1), nameof(Game1.getOldMouseY), new[] { typeof(bool) });

        if (getX != null)
            harmony.Patch(getX, prefix: new HarmonyMethod(typeof(SyntheticCursorController), nameof(GetMouseXPrefix)));
        else
            monitor.Log("SyntheticCursorController: Game1.getMouseX(bool) not found.", LogLevel.Warn);

        if (getY != null)
            harmony.Patch(getY, prefix: new HarmonyMethod(typeof(SyntheticCursorController), nameof(GetMouseYPrefix)));
        else
            monitor.Log("SyntheticCursorController: Game1.getMouseY(bool) not found.", LogLevel.Warn);

        if (getOldX != null)
            harmony.Patch(getOldX, prefix: new HarmonyMethod(typeof(SyntheticCursorController), nameof(GetMouseXPrefix)));
        else
            monitor.Log("SyntheticCursorController: Game1.getOldMouseX(bool) not found.", LogLevel.Warn);

        if (getOldY != null)
            harmony.Patch(getOldY, prefix: new HarmonyMethod(typeof(SyntheticCursorController), nameof(GetMouseYPrefix)));
        else
            monitor.Log("SyntheticCursorController: Game1.getOldMouseY(bool) not found.", LogLevel.Warn);
    }

    public static void HoverPoint(IClickableMenu? menu, int uiX, int uiY)
    {
        _overrideUiX = uiX;
        _overrideUiY = uiY;
        _overrideActive = true;
        menu?.performHoverAction(uiX, uiY);
    }

    public static bool HoverComponent(IClickableMenu? menu, ClickableComponent? component)
    {
        if (component == null)
            return false;

        Point center = component.bounds.Center;
        HoverPoint(menu, center.X, center.Y);
        return true;
    }

    public static void ClearOverride()
    {
        _overrideActive = false;
    }

    private static bool GetMouseXPrefix(bool ui_scale, ref int __result)
    {
        if (!_overrideActive)
            return true;

        if (ui_scale)
        {
            __result = _overrideUiX;
        }
        else
        {
            float zoom = Math.Max(0.01f, Game1.options?.zoomLevel ?? 1f);
            float ui = Math.Max(0.01f, Game1.options?.uiScale ?? 1f);
            __result = (int)(_overrideUiX * ui / zoom);
        }
        return false;
    }

    private static bool GetMouseYPrefix(bool ui_scale, ref int __result)
    {
        if (!_overrideActive)
            return true;

        if (ui_scale)
        {
            __result = _overrideUiY;
        }
        else
        {
            float zoom = Math.Max(0.01f, Game1.options?.zoomLevel ?? 1f);
            float ui = Math.Max(0.01f, Game1.options?.uiScale ?? 1f);
            __result = (int)(_overrideUiY * ui / zoom);
        }
        return false;
    }
}
