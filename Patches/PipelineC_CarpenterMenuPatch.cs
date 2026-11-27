using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Phase 2 Pipeline C hook for <see cref="CarpenterMenu.draw"/>.
/// Keeps ingredient rows bounded inside CarpenterMenu's 68px vertical pitch (66px max height)
/// by falling back to width-clamped compact formatting when 2-line dialogue text would overlap.
/// </summary>
public static class PipelineC_CarpenterMenuPatch
{
    public const float DefaultMaxRowHeight = 66f;
    public const float DefaultMaxRowWidth = 340f;

    private static IItemNameResolver? _resolver;
    private static ISourceCatalog? _catalog;
    private static Func<ModConfig>? _getConfig;
    private static Func<string>? _getLiveLocale;
    private static Func<bool>? _isEnabled;
    private static Action<string>? _warnOnce;
    private static bool _loggedError;

    public static void Configure(
        IItemNameResolver resolver,
        ISourceCatalog catalog,
        Func<ModConfig> getConfig,
        Func<string> getLiveLocale,
        Func<bool> isEnabled,
        Action<string>? warnOnce = null)
    {
        _resolver = resolver;
        _catalog = catalog;
        _getConfig = getConfig;
        _getLiveLocale = getLiveLocale;
        _isEnabled = isEnabled;
        _warnOnce = warnOnce;
        _loggedError = false;
    }

    public static StructuredTextComposition? BuildCarpenterIngredientComposition(
        string primaryName,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        float measuredTwoLineHeight,
        float maxRowHeight = DefaultMaxRowHeight,
        float maxWidth = DefaultMaxRowWidth,
        Func<string, float>? measureWidth = null)
    {
        Func<string, float> widthFn = measureWidth ?? (static s => s.Length * 12f);
        return BuildCarpenterIngredientComposition(
            primaryName,
            secondaryName,
            secondaryFirst,
            hideDuplicates,
            c =>
            {
                bool isTwoLine = c.FullText.Contains('\n');
                float lineWidth = isTwoLine
                    ? Math.Max(widthFn(primaryName.Trim()), widthFn(secondaryName?.Trim() ?? string.Empty))
                    : widthFn(c.FullText);
                float lineHeight = isTwoLine ? measuredTwoLineHeight : 32f;
                return new Vector2(lineWidth, lineHeight);
            },
            maxRowHeight,
            maxWidth);
    }

    public static StructuredTextComposition? BuildCarpenterIngredientComposition(
        string primaryName,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        Func<StructuredTextComposition, Vector2> measureComposition,
        float maxRowHeight = DefaultMaxRowHeight,
        float maxWidth = DefaultMaxRowWidth)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = primaryName.Trim();
        if (primary == "???")
            return null;

        string secondary = secondaryName.Trim();
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, Vector2> measureFn =
            measureComposition ?? (static c => new Vector2(c.FullText.Length * 12f, 32f));

        StructuredTextComposition twoLine = secondaryFirst
            ? StructuredTextComposition.CreateTwoLine(secondary, FontRole.Secondary, primary, FontRole.Primary)
            : StructuredTextComposition.CreateTwoLine(primary, FontRole.Primary, secondary, FontRole.Secondary);

        Vector2 twoLineSize = measureFn(twoLine);
        if (twoLineSize.X <= maxWidth && twoLineSize.Y <= maxRowHeight)
            return twoLine;

        StructuredTextComposition? compact = PipelineC_CraftingRecipePatch.BuildClampedCompactComposition(
            primary,
            secondary,
            maxWidth,
            measureFn,
            hideDuplicates: false);

        if (compact == null)
            return null;

        Vector2 compactSize = measureFn(compact);
        return compactSize.X <= maxWidth && compactSize.Y <= maxRowHeight ? compact : null;
    }

    public static class CarpenterDrawPatch
    {
        public static void Prefix(CarpenterMenu __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() || _resolver == null || _catalog == null)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || __instance.onFarm || __instance.ingredients == null || __instance.ingredients.Count == 0)
                    return;

                __state = BilingualRenderScope.Begin();

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
                float maxWidth = Math.Max(1f, __instance.maxWidthOfDescription - 76f);

                foreach (Item item in __instance.ingredients)
                {
                    if (item == null)
                        continue;

                    string displayName = item.DisplayName;
                    if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim() == "???")
                        continue;

                    BilingualNamePair pair = _resolver.Resolve(item, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);
                    if (string.IsNullOrWhiteSpace(pair.Secondary))
                        continue;

                    string primaryName = string.IsNullOrWhiteSpace(pair.Primary) ? displayName : pair.Primary;

                    StructuredTextComposition? comp = BuildCarpenterIngredientComposition(
                        primaryName,
                        pair.Secondary,
                        cfg.SecondaryFirst,
                        cfg.HideDuplicateNames,
                        c => PipelineC_CraftingRecipePatch.MeasureCompositionSize(Game1.dialogueFont, c, 12f),
                        DefaultMaxRowHeight,
                        maxWidth);

                    if (comp != null)
                        BilingualRenderScope.RegisterScopedSubstitution(displayName, comp);
                }
            }
            catch (Exception ex)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    _warnOnce?.Invoke($"PipelineC CarpenterMenu.draw error: {ex.Message}");
                }
            }
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }
}
