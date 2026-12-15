using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Hooks for <see cref="PondQueryMenu"/> Fish Pond title and fetch-request status text.
/// </summary>
public static class PondQueryMenuPatch
{
    private const int MaxMemoEntries = 256;

    private static readonly AccessTools.FieldRef<PondQueryMenu, FishPond?>? PondRef =
        TryCreateFieldRef<PondQueryMenu, FishPond?>("_pond");
    private static readonly AccessTools.FieldRef<PondQueryMenu, StardewValley.Object?>? PondFishItemRef =
        TryCreateFieldRef<PondQueryMenu, StardewValley.Object?>("_fishItem");
    private static readonly AccessTools.FieldRef<PondQueryMenu, string?>? PondStatusTextRef =
        TryCreateFieldRef<PondQueryMenu, string?>("_statusText");

    internal static bool ArePondFieldsBound => PondRef != null && PondFishItemRef != null && PondStatusTextRef != null;

    private readonly record struct PondMemoKey(
        string FishId,
        string FishName,
        string NeededId,
        string StatusText,
        string LiveLocale,
        string SecondaryLang,
        bool SecondaryFirst,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

    private sealed record PondCachedSubstitutions(
        string PondNameKey,
        StructuredTextComposition? PondNameComp,
        string StatusKey,
        StructuredTextComposition? StatusComp);

    private static readonly BoundedLruCache<PondMemoKey, PondCachedSubstitutions> PondCache = new(MaxMemoEntries);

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

    public static void InvalidateCaches() => PondCache.Clear();

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("PondQueryMenu.draw", typeof(PondQueryMenu), nameof(PondQueryMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(PondQueryMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    public static StructuredTextComposition? BuildPondTitleComposition(
        string? pondTitleText,
        string? fishPrimaryName,
        string? fishSecondaryName,
        bool hideDuplicates,
        bool secondaryFirst = false)
    {
        if (string.IsNullOrWhiteSpace(pondTitleText) || string.IsNullOrWhiteSpace(fishPrimaryName) || string.IsNullOrWhiteSpace(fishSecondaryName))
            return null;

        return ItemNameInTextLayout.BuildInlineItemNames(
            pondTitleText,
            new[] { (fishPrimaryName.Trim(), fishSecondaryName.Trim()) },
            hideDuplicates,
            secondaryFirst);
    }

    public static StructuredTextComposition? BuildPondStatusComposition(
        string? displayedStatusText,
        IReadOnlyList<(string Primary, string Secondary)> candidates,
        bool hideDuplicates,
        float maxWidth,
        Func<StructuredTextComposition, float> measureLineWidth,
        bool secondaryFirst = false)
    {
        StructuredTextComposition? comp = ItemNameInTextLayout.BuildInlineItemNames(
            displayedStatusText,
            candidates,
            hideDuplicates,
            secondaryFirst);

        if (comp == null)
            return null;

        return ItemNameInTextLayout.WrapInlineItemNames(comp, maxWidth, measureLineWidth);
    }

    private static AccessTools.FieldRef<TOwner, TField>? TryCreateFieldRef<TOwner, TField>(string fieldName)
    {
        try
        {
            return AccessTools.FieldRefAccess<TOwner, TField>(fieldName);
        }
        catch
        {
            return null;
        }
    }

    private static void WarnOnce(string message)
    {
        if (!_loggedError)
        {
            _loggedError = true;
            _warnOnce?.Invoke(message);
        }
    }

    public static class PondQueryMenuDrawPatch
    {
        public static void Prefix(PondQueryMenu __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || Game1.globalFade || _isEnabled == null || !_isEnabled() ||
                    _resolver == null || _catalog == null ||
                    PondRef == null || PondFishItemRef == null || PondStatusTextRef == null)
                {
                    return;
                }

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip)
                    return;

                FishPond? pond = PondRef(__instance);
                StardewValley.Object? fishItem = PondFishItemRef(__instance);
                if (pond == null || fishItem == null || string.IsNullOrWhiteSpace(fishItem.DisplayName))
                    return;

                Item? needed = pond.neededItem?.Value;
                string statusText = PondStatusTextRef(__instance) ?? string.Empty;
                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                var key = new PondMemoKey(
                    fishItem.QualifiedItemId ?? string.Empty,
                    fishItem.DisplayName,
                    needed?.QualifiedItemId ?? string.Empty,
                    statusText,
                    liveLocale,
                    cfg.SecondaryLanguage ?? string.Empty,
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    (int)cfg.SecondaryFontSize,
                    fontGen);

                if (!PondCache.TryGetValue(key, out PondCachedSubstitutions? cached))
                {
                    cached = BuildPondSubstitutions(pond, fishItem, needed, statusText, cfg);
                    PondCache.Set(key, cached);
                }

                if (cached.PondNameComp == null && cached.StatusComp == null)
                    return;

                __state = BilingualRenderScope.Begin();
                if (cached.PondNameComp != null)
                    BilingualRenderScope.RegisterScopedSubstitution(cached.PondNameKey, cached.PondNameComp);
                if (cached.StatusComp != null && !string.IsNullOrEmpty(cached.StatusKey))
                    BilingualRenderScope.RegisterScopedSubstitution(cached.StatusKey, cached.StatusComp);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase3 PondQueryMenu.draw error: {ex.Message}");
            }
        }

        private static PondCachedSubstitutions BuildPondSubstitutions(
            FishPond pond,
            StardewValley.Object fishItem,
            Item? neededItem,
            string statusText,
            ModConfig cfg)
        {
            string liveLocale = _getLiveLocale?.Invoke() ?? "en";
            SourceId primarySource = _catalog!.ResolvePrimarySource("auto", liveLocale);
            SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);

            BilingualNamePair fishPair = _resolver!.Resolve(fishItem, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);
            string pondTitleKey = Game1.content.LoadString("Strings\\UI:PondQuery_Name", fishItem.DisplayName);
            string fishPrimary = !string.IsNullOrWhiteSpace(fishPair.Primary) ? fishPair.Primary : fishItem.DisplayName;
            string renderedPondTitle = !string.Equals(fishPrimary, fishItem.DisplayName, StringComparison.Ordinal)
                ? pondTitleKey.Replace(fishItem.DisplayName, fishPrimary, StringComparison.Ordinal)
                : pondTitleKey;
            StructuredTextComposition? titleComp = BuildPondTitleComposition(
                renderedPondTitle,
                fishPrimary,
                fishPair.Secondary,
                cfg.HideDuplicateNames,
                cfg.SecondaryFirst);

            string statusKey = string.Empty;
            StructuredTextComposition? statusComp = null;

            if (!string.IsNullOrWhiteSpace(statusText))
            {
                string renderedStatusText = statusText;
                var candidates = new List<(string Primary, string Secondary)>();
                if (neededItem != null && !string.IsNullOrWhiteSpace(neededItem.DisplayName))
                {
                    BilingualNamePair needPair = _resolver.Resolve(neededItem, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);
                    string needPrimary = !string.IsNullOrWhiteSpace(needPair.Primary) ? needPair.Primary : neededItem.DisplayName;
                    if (!string.Equals(needPrimary, neededItem.DisplayName, StringComparison.Ordinal))
                    {
                        string pluralLive = ItemNameResolver.LexiconPluralize(neededItem.DisplayName);
                        if (!string.Equals(pluralLive, neededItem.DisplayName, StringComparison.OrdinalIgnoreCase))
                            renderedStatusText = renderedStatusText.Replace(pluralLive, needPrimary, StringComparison.Ordinal);
                        renderedStatusText = renderedStatusText.Replace(neededItem.DisplayName, needPrimary, StringComparison.Ordinal);
                    }

                    if (!string.IsNullOrWhiteSpace(needPair.Secondary))
                    {
                        candidates.Add((needPrimary, needPair.Secondary));
                        string pluralNeeded = ItemNameResolver.LexiconPluralize(needPrimary);
                        if (!string.Equals(pluralNeeded, needPrimary, StringComparison.OrdinalIgnoreCase))
                            candidates.Add((pluralNeeded, needPair.Secondary));
                    }
                }

                if (!string.IsNullOrWhiteSpace(fishPair.Secondary))
                {
                    if (!string.Equals(fishPrimary, fishItem.DisplayName, StringComparison.Ordinal))
                        renderedStatusText = renderedStatusText.Replace(fishItem.DisplayName, fishPrimary, StringComparison.Ordinal);
                    candidates.Add((fishPrimary, fishPair.Secondary));
                }

                if (candidates.Count > 0)
                {
                    int wrapWidth = Math.Max(1, PondQueryMenu.width - IClickableMenu.spaceToClearSideBorder * 2 - 64);
                    statusKey = Game1.parseText(statusText, Game1.smallFont, wrapWidth);
                    statusComp = BuildPondStatusComposition(
                        renderedStatusText,
                        candidates,
                        cfg.HideDuplicateNames,
                        Math.Max(1f, wrapWidth - 4f),
                        static comp => CompositionLayout.MeasureCompositionSize(Game1.smallFont, comp, 10f).X,
                        cfg.SecondaryFirst);
                }
            }

            return new PondCachedSubstitutions(pondTitleKey, titleComp, statusKey, statusComp);
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }
}
