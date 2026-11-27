using System.Text;
using System.Text.RegularExpressions;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using StardewValley;
using StardewValley.BellsAndWhistles;

namespace BilingualItems.Patches;

/// <summary>
/// Phase 1 Pipeline A hooks for <c>IClickableMenu.drawToolTip</c> and <c>IClickableMenu.drawHoverText</c>.
/// Preserves <c>ModNameTooltip</c> coexistence strictly (zero IL Transpiler on drawHoverText, LOCK-06).
/// </summary>
public static class PipelineA_TooltipPatch
{
    private static readonly Regex CountSuffixRegex = new(@"(\s+x\d+)$", RegexOptions.Compiled);

    private static IItemNameResolver? _resolver;
    private static Func<ModConfig>? _getConfig;
    private static Func<string>? _getLiveLocale;
    private static ISourceCatalog? _catalog;
    private static Action<string>? _warnOnce;
    private static bool _loggedError;

    public static void Configure(
        IItemNameResolver resolver,
        ISourceCatalog catalog,
        Func<ModConfig> getConfig,
        Func<string> getLiveLocale,
        Action<string>? warnOnce = null)
    {
        _resolver = resolver;
        _catalog = catalog;
        _getConfig = getConfig;
        _getLiveLocale = getLiveLocale;
        _warnOnce = warnOnce;
        _loggedError = false;
    }

    public static StructuredTextComposition? BuildTooltipComposition(
        string hoverTitle,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        string? overridePrimaryName = null,
        string? localizedRecipeSuffix = null)
    {
        if (string.IsNullOrEmpty(hoverTitle) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        SplitTooltipSuffix(hoverTitle, out string liveBase, out string suffix, localizedRecipeSuffix);
        string renderedBase = !string.IsNullOrWhiteSpace(overridePrimaryName) ? overridePrimaryName.Trim() : liveBase;
        string renderedPrimaryLine = string.IsNullOrEmpty(suffix) ? renderedBase : renderedBase + suffix;

        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(renderedBase, secondaryName))
            return null;

        string secondaryLine = secondaryName.Trim();
        return secondaryFirst
            ? StructuredTextComposition.CreateTwoLine(secondaryLine, FontRole.Secondary, renderedPrimaryLine, FontRole.Primary)
            : StructuredTextComposition.CreateTwoLine(renderedPrimaryLine, FontRole.Primary, secondaryLine, FontRole.Secondary);
    }

    public static void SplitTooltipSuffix(
        string hoverTitle,
        out string baseTitle,
        out string suffix,
        string? localizedRecipeSuffix = null)
    {
        baseTitle = hoverTitle;
        suffix = string.Empty;
        if (string.IsNullOrEmpty(hoverTitle))
            return;

        string[] recipeCandidates = !string.IsNullOrWhiteSpace(localizedRecipeSuffix) && localizedRecipeSuffix != " (Recipe)"
            ? new[] { localizedRecipeSuffix, " (Recipe)" }
            : new[] { " (Recipe)" };

        foreach (string candidate in recipeCandidates)
        {
            if (baseTitle.EndsWith(candidate, StringComparison.Ordinal))
            {
                suffix = candidate;
                baseTitle = baseTitle[..^candidate.Length];
                break;
            }
        }

        Match countMatch = CountSuffixRegex.Match(baseTitle);
        if (countMatch.Success)
        {
            suffix = countMatch.Groups[1].Value + suffix;
            baseTitle = baseTitle[..^countMatch.Groups[1].Length];
        }
    }

    internal static void RegisterBarterSubstitutionsIfNeeded(string? extraItemToShowIndex, int extraItemToShowAmount)
    {
        ModConfig? cfg = _getConfig?.Invoke();
        if (cfg == null || !cfg.ShowBarterRequirementSecondary || _resolver == null || _catalog == null ||
            string.IsNullOrWhiteSpace(extraItemToShowIndex))
            return;

        SourceId secSource = SourceId.Parse(cfg.SecondarySourceId);
        string? secondaryName = _resolver.ResolveById(extraItemToShowIndex, secSource);
        if (string.IsNullOrWhiteSpace(secondaryName) && cfg.FallbackToVanillaEnglish && !secSource.IsBaseOrEnglish)
            secondaryName = _resolver.ResolveById(extraItemToShowIndex, SourceId.VanillaEnglish);

        if (string.IsNullOrWhiteSpace(secondaryName))
            return;

        // 1. Vanilla sizing path uses "(O)" + extraItemToShowIndex with Lexicon.makePlural when amount > 1
        var sizeData = ItemRegistry.GetDataOrErrorItem("(O)" + extraItemToShowIndex);
        if (sizeData != null && !sizeData.IsErrorItem && !string.IsNullOrWhiteSpace(sizeData.DisplayName))
        {
            string sizeObjName = extraItemToShowAmount > 1
                ? SafeLexiconMakePlural(sizeData.DisplayName)
                : sizeData.DisplayName;
            if (!cfg.HideDuplicateNames || !ItemNameResolver.AreEquivalentNames(sizeObjName, secondaryName))
                RegisterSingleBarterVariant(extraItemToShowAmount, sizeObjName, secondaryName);
        }

        // 2. Vanilla draw path uses extraItemToShowIndex directly (singular)
        var drawData = ItemRegistry.GetDataOrErrorItem(extraItemToShowIndex);
        if (drawData != null && !drawData.IsErrorItem && !string.IsNullOrWhiteSpace(drawData.DisplayName))
        {
            if (!cfg.HideDuplicateNames || !ItemNameResolver.AreEquivalentNames(drawData.DisplayName, secondaryName))
                RegisterSingleBarterVariant(extraItemToShowAmount, drawData.DisplayName, secondaryName);
        }
    }

    private static string SafeLexiconMakePlural(string word)
    {
        try
        {
            string result = Lexicon.makePlural(word);
            return string.IsNullOrWhiteSpace(result) ? ItemNameResolver.LexiconPluralize(word) : result;
        }
        catch
        {
            return ItemNameResolver.LexiconPluralize(word);
        }
    }

    private static string? TryLoadLiveRecipeSuffix()
    {
        try
        {
            return Game1.content?.LoadString("Strings\\StringsFromCSFiles:Object.cs.12657");
        }
        catch
        {
            return null;
        }
    }

    private static void RegisterSingleBarterVariant(int amount, string primaryDisplay, string secondaryName)
    {
        if (Game1.content == null)
            return;

        try
        {
            string fullReq = Game1.content.LoadString("Strings\\UI:ItemHover_Requirements", amount, primaryDisplay);
            int idx = fullReq.LastIndexOf(primaryDisplay, StringComparison.Ordinal);
            if (idx < 0)
                return;

            string prefix = fullReq[..idx];
            string suffix = fullReq[(idx + primaryDisplay.Length)..];
            string composedRight = $"{primaryDisplay} ({secondaryName}){suffix}";
            int sStart = prefix.Length + primaryDisplay.Length + 1;
            var comp = new StructuredTextComposition(
                prefix + composedRight,
                new RoleSpan[]
                {
                    new(0, prefix.Length + primaryDisplay.Length + 1, FontRole.Primary),
                    new(sStart, secondaryName.Length + 2, FontRole.Secondary)
                });
            BilingualRenderScope.RegisterScopedSubstitution(fullReq, comp);
        }
        catch { /* headless tests without Game1.content */ }
    }

    internal static class DrawToolTipPatch
    {
        public static void Prefix(ref string hoverTitle, Item? hoveredItem, out IDisposable? __state)
        {
            __state = null;
            try
            {
                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || hoveredItem == null ||
                    string.IsNullOrEmpty(hoverTitle) || _resolver == null || _catalog == null)
                {
                    return;
                }

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource(cfg.PrimarySourceId, liveLocale);
                SourceId secondarySource = SourceId.Parse(cfg.SecondarySourceId);
                BilingualNamePair pair = _resolver.Resolve(hoveredItem, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);

                bool primaryOverride = !cfg.PrimarySourceId.Equals("auto", StringComparison.OrdinalIgnoreCase);
                string? overridePrimary = primaryOverride ? pair.Primary : null;

                StructuredTextComposition? comp = BuildTooltipComposition(
                    hoverTitle,
                    pair.Secondary,
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    overridePrimary,
                    TryLoadLiveRecipeSuffix());

                if (comp != null)
                {
                    hoverTitle = comp.FullText;
                    BilingualStringTracker.RegisterComposition(comp);
                }
                else if (primaryOverride && !string.IsNullOrWhiteSpace(overridePrimary))
                {
                    SplitTooltipSuffix(hoverTitle, out _, out string suffix, TryLoadLiveRecipeSuffix());
                    hoverTitle = overridePrimary + suffix;
                }

                BilingualStringTracker.Register(hoverTitle);
                __state = BilingualRenderScope.Begin();
            }
            catch (Exception ex)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    _warnOnce?.Invoke($"PipelineA drawToolTip error: {ex.Message}");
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

    internal static class DrawHoverTextStringPatch
    {
        public static void Prefix(
            string? text,
            string? boldTitleText,
            string? extraItemToShowIndex,
            int extraItemToShowAmount,
            out IDisposable? __state)
        {
            __state = null;
            bool hasBarter = !string.IsNullOrWhiteSpace(extraItemToShowIndex);
            bool shouldScope = hasBarter || BilingualStringTracker.IsTracked(text) || BilingualStringTracker.IsTracked(boldTitleText);
            if (!shouldScope)
                return;

            __state = BilingualRenderScope.Begin();
            if (hasBarter)
                RegisterBarterSubstitutionsIfNeeded(extraItemToShowIndex, extraItemToShowAmount);
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    internal static class DrawHoverTextStringBuilderPatch
    {
        public static void Prefix(
            StringBuilder? text,
            string? boldTitleText,
            string? extraItemToShowIndex,
            int extraItemToShowAmount,
            out IDisposable? __state)
        {
            __state = null;
            string? textStr = text?.ToString();
            bool hasBarter = !string.IsNullOrWhiteSpace(extraItemToShowIndex);
            bool shouldScope = hasBarter || BilingualStringTracker.IsTracked(textStr) || BilingualStringTracker.IsTracked(boldTitleText);
            if (!shouldScope)
                return;

            __state = BilingualRenderScope.Begin();
            if (hasBarter)
                RegisterBarterSubstitutionsIfNeeded(extraItemToShowIndex, extraItemToShowAmount);
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }
}
