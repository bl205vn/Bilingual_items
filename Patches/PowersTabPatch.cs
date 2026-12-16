using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using StardewValley;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Harmony patch on <see cref="PowersTab.performHoverAction(int, int)"/>
/// to display bilingual titles for unlocked special powers while preserving "???" spoilers (LOCK-03).
/// </summary>
public static class PowersTabPatch
{
    private static PowerNameResolver? _powerResolver;
    private static ISourceCatalog? _catalog;
    private static Func<ModConfig>? _getConfig;
    private static Func<string>? _getLiveLocale;
    private static Func<bool>? _isEnabled;
    private static Action<string>? _warnOnce;
    private static bool _loggedError;

    public static void Configure(
        PowerNameResolver powerResolver,
        ISourceCatalog catalog,
        Func<ModConfig> getConfig,
        Func<string> getLiveLocale,
        Func<bool> isEnabled,
        Action<string>? warnOnce = null)
    {
        _powerResolver = powerResolver;
        _catalog = catalog;
        _getConfig = getConfig;
        _getLiveLocale = getLiveLocale;
        _isEnabled = isEnabled;
        _warnOnce = warnOnce;
        _loggedError = false;
    }

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("PowersTab.performHoverAction", typeof(PowersTab), nameof(PowersTab.performHoverAction),
            new[] { typeof(int), typeof(int) },
            typeof(PerformHoverActionPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false)
    };

    /// <summary>
    /// Builds a 2-line bilingual title composition for a hovered unlocked power,
    /// preserving "???" spoilers (LOCK-03) and suppressing duplicates when configured.
    /// </summary>
    public static StructuredTextComposition? TryBuildPowersTitleComposition(
        string? label,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates)
    {
        if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = label.Trim();
        string secondary = secondaryName.Trim();

        if (primary == "???" || secondary == "???")
            return null;

        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        return StructuredTextComposition.CreateTwoLine(primary, secondary, secondaryFirst);
    }

    internal static class PerformHoverActionPatch
    {
        public static void Postfix(PowersTab __instance, int x, int y)
        {
            try
            {
                if (_isEnabled == null || !_isEnabled())
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || _powerResolver == null || _catalog == null)
                    return;

                if (string.IsNullOrEmpty(__instance.hoverText) || __instance.hoverText == "???")
                    return;

                if (__instance.powers == null || __instance.currentPage < 0 || __instance.currentPage >= __instance.powers.Count)
                    return;

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                SourceId secSource = SourceId.Parse(cfg.SecondaryLanguage);

                foreach (ClickableTextureComponent c in __instance.powers[__instance.currentPage])
                {
                    if (c.containsPoint(x, y) && c.drawShadow)
                    {
                        string? primaryTitle = !string.Equals(c.label?.Trim(), "???", StringComparison.Ordinal)
                            ? (_powerResolver.GetSecondaryPowerName(c.name, primarySource, fallbackToEn: false) ?? c.label)
                            : c.label;
                        string? secondaryTitle = _powerResolver.GetSecondaryPowerName(
                            c.name,
                            secSource,
                            cfg.FallbackToVanillaEnglish);

                        StructuredTextComposition? comp = TryBuildPowersTitleComposition(
                            primaryTitle,
                            secondaryTitle,
                            cfg.SecondaryFirst,
                            cfg.HideDuplicateNames);

                        if (comp != null)
                        {
                            BilingualStringTracker.RegisterComposition(comp);
                            __instance.hoverText = comp.FullText;

                            using (BilingualRenderScope.Begin())
                            {
                                __instance.descriptionText = Game1.parseText(
                                    c.hoverText,
                                    Game1.smallFont,
                                    Math.Max((int)Game1.dialogueFont.MeasureString(__instance.hoverText).X, 320));
                            }
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    _warnOnce?.Invoke($"Optional PowersTab.performHoverAction error: {ex.Message}");
                }
            }
        }
    }
}
