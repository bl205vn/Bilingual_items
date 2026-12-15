using System.Text;
using System.Text.RegularExpressions;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace BilingualItems.Patches;

/// <summary>
/// Hooks for <c>IClickableMenu.drawToolTip</c> and <c>IClickableMenu.drawHoverText</c>.
/// Preserves <c>ModNameTooltip</c> coexistence strictly (zero IL Transpiler on drawHoverText, LOCK-06).
/// </summary>
public static class TooltipPatch
{
    private static readonly Regex CountSuffixRegex = new(@"(\s+x\d+)$", RegexOptions.Compiled);
    public const float SoftTooltipOuterTargetWidth = 480f;

    public static void InvalidateCaches() => TooltipBarterHelper.InvalidateCache();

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
        TooltipBarterHelper.Configure(resolver, catalog, getConfig, getLiveLocale);
    }

    public static float ComputeMaxTooltipTitleWidth(
        CraftingRecipe? craftingIngredients = null,
        IList<Item>? additionalCraftMaterials = null)
    {
        float safeWidth = 1280f;
        try
        {
            int w = Utility.getSafeArea().Width;
            if (w > 0)
                safeWidth = w;
        }
        catch
        {
            // Headless unit test fallback
        }

        float craftSubWidth = 0f;
        try
        {
            if (craftingIngredients != null && Game1.options?.showAdvancedCraftingInformation == true && Game1.smallFont != null)
            {
                int craftableCount = craftingIngredients.getCraftableCount(additionalCraftMaterials);
                if (craftableCount > 1)
                    craftSubWidth = Game1.smallFont.MeasureString(" (" + craftableCount + ")").X + 12f;
            }
        }
        catch
        {
            // Ignore in headless tests
        }

        float targetOuter = Math.Clamp(SoftTooltipOuterTargetWidth, 320f, Math.Max(320f, safeWidth - 32f));
        return Math.Clamp(targetOuter - 32f - craftSubWidth, 200f, Math.Max(200f, safeWidth - 68f - craftSubWidth));
    }

    public static StructuredTextComposition? BuildTooltipComposition(
        string hoverTitle,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        string? overridePrimaryName = null,
        string? localizedRecipeSuffix = null,
        float maxTitleWidth = 0f,
        Func<StructuredTextComposition, Vector2>? measureTitle = null)
    {
        if (string.IsNullOrEmpty(hoverTitle) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        SplitTooltipSuffix(hoverTitle, out string liveBase, out string countSuffix, out string recipeSuffix, localizedRecipeSuffix);
        string suffix = countSuffix + recipeSuffix;
        string renderedBase = !string.IsNullOrWhiteSpace(overridePrimaryName) ? overridePrimaryName.Trim() : liveBase;

        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(renderedBase, secondaryName))
            return null;

        string secondaryLine = secondaryName.Trim();
        StructuredTextComposition comp;
        if (!secondaryFirst)
        {
            string renderedPrimaryLine = string.IsNullOrEmpty(suffix) ? renderedBase : renderedBase + suffix;
            StructuredTextComposition baseTwoLine = StructuredTextComposition.CreateTwoLine(renderedPrimaryLine, FontRole.Primary, secondaryLine, FontRole.Secondary);
            comp = new StructuredTextComposition(baseTwoLine.FullText, baseTwoLine.Spans)
            {
                ExtraBottomPadding = 4f
            };
        }
        else
        {
            string secNorm = NormalizeNfc(secondaryLine);
            string baseNorm = NormalizeNfc(renderedBase);
            string line1Prefix = string.IsNullOrEmpty(countSuffix) ? secNorm : secNorm + countSuffix;
            string fullText = string.Concat(line1Prefix, recipeSuffix, "\n", baseNorm);

            var spans = new List<RoleSpan>(3)
            {
                new(0, line1Prefix.Length, FontRole.Secondary, IsSubordinate: false)
            };
            if (!string.IsNullOrEmpty(recipeSuffix))
                spans.Add(new(line1Prefix.Length, recipeSuffix.Length, FontRole.Primary, IsSubordinate: false));
            spans.Add(new(line1Prefix.Length + recipeSuffix.Length + 1, baseNorm.Length, FontRole.Primary, IsSubordinate: true));

            comp = new StructuredTextComposition(fullText, spans)
            {
                SwapRoleProminence = true,
                ExtraBottomPadding = 4f
            };
        }

        if (maxTitleWidth > 0f)
        {
            Func<StructuredTextComposition, Vector2> measureFn =
                measureTitle ?? (static c => CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, c, 12f));
            if (measureFn(comp).X > maxTitleWidth)
                comp = CompositionLayout.WrapTwoRoleCompositionToWidth(comp, maxTitleWidth, measureFn);
        }

        return comp;
    }

    public static void SplitTooltipSuffix(
        string hoverTitle,
        out string baseTitle,
        out string suffix,
        string? localizedRecipeSuffix = null)
    {
        SplitTooltipSuffix(hoverTitle, out baseTitle, out string countSuffix, out string recipeSuffix, localizedRecipeSuffix);
        suffix = countSuffix + recipeSuffix;
    }

    private static void SplitTooltipSuffix(
        string hoverTitle,
        out string baseTitle,
        out string countSuffix,
        out string recipeSuffix,
        string? localizedRecipeSuffix)
    {
        baseTitle = hoverTitle;
        countSuffix = string.Empty;
        recipeSuffix = string.Empty;
        if (string.IsNullOrEmpty(hoverTitle))
            return;

        string[] recipeCandidates = !string.IsNullOrWhiteSpace(localizedRecipeSuffix) && localizedRecipeSuffix != " (Recipe)"
            ? new[] { localizedRecipeSuffix, " (Recipe)" }
            : new[] { " (Recipe)" };

        foreach (string candidate in recipeCandidates)
        {
            if (baseTitle.EndsWith(candidate, StringComparison.Ordinal))
            {
                recipeSuffix = candidate;
                baseTitle = baseTitle[..^candidate.Length];
                break;
            }
        }

        Match countMatch = CountSuffixRegex.Match(baseTitle);
        if (countMatch.Success)
        {
            countSuffix = countMatch.Groups[1].Value;
            baseTitle = baseTitle[..^countSuffix.Length];
        }
    }

    private static string NormalizeNfc(string value) =>
        value.IsNormalized(NormalizationForm.FormC) ? value : value.Normalize(NormalizationForm.FormC);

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

    internal static class DrawToolTipPatch
    {
        public static void Prefix(
            ref string hoverTitle,
            Item? hoveredItem,
            CraftingRecipe? craftingIngredients,
            IList<Item>? additionalCraftMaterials,
            out IDisposable? __state)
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
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
                BilingualNamePair pair = _resolver.Resolve(hoveredItem, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);

                string? recipeSuffix = TryLoadLiveRecipeSuffix();
                SplitTooltipSuffix(hoverTitle, out string liveBase, out _, recipeSuffix);
                string? overridePrimary = !string.IsNullOrWhiteSpace(pair.Primary) &&
                    !ItemNameResolver.AreEquivalentNames(pair.Primary, hoveredItem.DisplayName) &&
                    ItemNameResolver.AreEquivalentNames(liveBase, hoveredItem.DisplayName)
                    ? pair.Primary
                    : null;

                float maxTitleW = ComputeMaxTooltipTitleWidth(craftingIngredients, additionalCraftMaterials);
                StructuredTextComposition? comp = BuildTooltipComposition(
                    hoverTitle,
                    pair.Secondary,
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    overridePrimaryName: overridePrimary,
                    recipeSuffix,
                    maxTitleWidth: maxTitleW);

                if (comp != null)
                {
                    hoverTitle = comp.FullText;
                    BilingualStringTracker.RegisterComposition(comp);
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
            ref string? boldTitleText,
            ref string? extraItemToShowIndex,
            int extraItemToShowAmount,
            out IDisposable? __state)
        {
            __state = null;
            if (!string.IsNullOrWhiteSpace(extraItemToShowIndex))
                extraItemToShowIndex = TooltipBarterHelper.NormalizeBarterItemIdForVanillaSizing(extraItemToShowIndex);

            if (string.IsNullOrEmpty(boldTitleText) &&
                MuseumGeodeStoragePatch.TryConsumeDescriptionOnlyTitle(text, out StructuredTextComposition? descTitleComp) &&
                descTitleComp != null)
            {
                boldTitleText = descTitleComp.FullText;
                BilingualStringTracker.RegisterComposition(descTitleComp);
                BilingualStringTracker.Register(boldTitleText);
            }

            bool hasBarter = !string.IsNullOrWhiteSpace(extraItemToShowIndex);
            bool shouldScope = hasBarter || BilingualStringTracker.IsTracked(text) || BilingualStringTracker.IsTracked(boldTitleText);
            if (!shouldScope)
                return;

            __state = BilingualRenderScope.Begin();
            if (hasBarter)
                TooltipBarterHelper.RegisterBarterSubstitutionsIfNeeded(extraItemToShowIndex, extraItemToShowAmount);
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
            SpriteFont? font,
            int xOffset,
            int yOffset,
            int moneyAmountToDisplayAtBottom,
            ref string? boldTitleText,
            int healAmountToDisplay,
            string[]? buffIconsToDisplay,
            Item? hoveredItem,
            int currencySymbol,
            ref string? extraItemToShowIndex,
            int extraItemToShowAmount,
            int overrideX,
            ref int overrideY,
            CraftingRecipe? craftingIngredients,
            IList<Item>? additional_craft_materials,
            int boxHeightOverride,
            out IDisposable? __state)
        {
            __state = null;
            if (!string.IsNullOrWhiteSpace(extraItemToShowIndex))
                extraItemToShowIndex = TooltipBarterHelper.NormalizeBarterItemIdForVanillaSizing(extraItemToShowIndex);

            if (string.IsNullOrEmpty(boldTitleText) && text != null && text.Length > 0 &&
                MuseumGeodeStoragePatch.TryConsumeDescriptionOnlyTitle(text.ToString(), out StructuredTextComposition? descTitleComp) &&
                descTitleComp != null)
            {
                boldTitleText = descTitleComp.FullText;
                BilingualStringTracker.RegisterComposition(descTitleComp);
                BilingualStringTracker.Register(boldTitleText);
            }

            bool hasBarter = !string.IsNullOrWhiteSpace(extraItemToShowIndex);
            bool hasTrackedText = !hasBarter &&
                (BilingualStringTracker.IsTracked(boldTitleText) ||
                 (BilingualStringTracker.HasAnyTracked && text != null && text.Length > 0 && BilingualStringTracker.IsTracked(text.ToString())));
            if (!hasBarter && !hasTrackedText)
                return;

            __state = BilingualRenderScope.Begin();
            if (hasBarter)
            {
                TooltipBarterHelper.RegisterBarterSubstitutionsIfNeeded(extraItemToShowIndex, extraItemToShowAmount);
                TooltipBarterHelper.TryAdjustBarterOverrideY(
                    text,
                    font,
                    xOffset,
                    yOffset,
                    moneyAmountToDisplayAtBottom,
                    boldTitleText,
                    healAmountToDisplay,
                    buffIconsToDisplay,
                    hoveredItem,
                    currencySymbol,
                    extraItemToShowIndex,
                    extraItemToShowAmount,
                    overrideX,
                    ref overrideY,
                    craftingIngredients,
                    additional_craft_materials,
                    boxHeightOverride);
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
