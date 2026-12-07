using System.Text;
using System.Text.RegularExpressions;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Enchantments;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Objects;
using StardewValley.Tools;

namespace BilingualItems.Patches;

/// <summary>
/// Hooks for <c>IClickableMenu.drawToolTip</c> and <c>IClickableMenu.drawHoverText</c>.
/// Preserves <c>ModNameTooltip</c> coexistence strictly (zero IL Transpiler on drawHoverText, LOCK-06).
/// </summary>
public static class TooltipPatch
{
    private static readonly Regex CountSuffixRegex = new(@"(\s+x\d+)$", RegexOptions.Compiled);
    private const int MaxBarterMemoEntries = 256;
    public const float SoftTooltipOuterTargetWidth = 480f;

    private readonly record struct BarterMemoKey(
        string ItemId,
        int Amount,
        string LiveLocale,
        string SecondaryLang,
        bool SecondaryFirst,
        bool FallbackToEn,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration,
        Gender PlayerGender);

    private static readonly BoundedLruCache<BarterMemoKey, List<(string VanillaKey, StructuredTextComposition Comp)>> BarterCache = new(MaxBarterMemoEntries);

    public static void InvalidateCaches() => BarterCache.Clear();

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

    internal static void RegisterBarterSubstitutionsIfNeeded(string? extraItemToShowIndex, int extraItemToShowAmount)
    {
        ModConfig? cfg = _getConfig?.Invoke();
        if (cfg == null || !cfg.ShowBarterRequirementSecondary || _resolver == null || _catalog == null ||
            string.IsNullOrWhiteSpace(extraItemToShowIndex))
            return;

        string liveLocale = _getLiveLocale?.Invoke() ?? "en";
        int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
        Gender playerGender = TryGetPlayerGender();
        var memoKey = new BarterMemoKey(
            extraItemToShowIndex,
            extraItemToShowAmount,
            liveLocale,
            cfg.SecondaryLanguage ?? string.Empty,
            cfg.SecondaryFirst,
            cfg.FallbackToVanillaEnglish,
            cfg.HideDuplicateNames,
            (int)cfg.SecondaryFontSize,
            fontGen,
            playerGender);

        if (!BarterCache.TryGetValue(memoKey, out List<(string VanillaKey, StructuredTextComposition Comp)>? cached))
        {
            cached = BuildBarterCacheEntries(extraItemToShowIndex, extraItemToShowAmount, cfg);
            BarterCache.Set(memoKey, cached);
        }

        for (int i = 0; i < cached.Count; i++)
            BilingualRenderScope.RegisterScopedSubstitution(cached[i].VanillaKey, cached[i].Comp);
    }

    internal static string? NormalizeBarterItemIdForVanillaSizing(string? extraItemToShowIndex)
    {
        if (string.IsNullOrWhiteSpace(extraItemToShowIndex) ||
            !extraItemToShowIndex.StartsWith("(O)", StringComparison.Ordinal))
        {
            return extraItemToShowIndex;
        }

        string bareId = extraItemToShowIndex[3..];
        if (string.IsNullOrWhiteSpace(bareId))
            return extraItemToShowIndex;

        try
        {
            ParsedItemData? data = ItemRegistry.GetDataOrErrorItem(bareId);
            if (data != null && !data.IsErrorItem &&
                string.Equals(data.QualifiedItemId, extraItemToShowIndex, StringComparison.Ordinal))
            {
                return bareId;
            }
        }
        catch
        {
            // Safe no-op in headless tests when ItemRegistry is uninitialized.
        }

        return extraItemToShowIndex;
    }

    private static Gender TryGetPlayerGender()
    {
        try { return Game1.player?.Gender ?? Gender.Male; }
        catch { return Gender.Male; }
    }

    private static List<(string VanillaKey, StructuredTextComposition Comp)> BuildBarterCacheEntries(
        string extraItemToShowIndex,
        int extraItemToShowAmount,
        ModConfig cfg)
    {
        var entries = new List<(string VanillaKey, StructuredTextComposition Comp)>(2);
        string liveLocale = _getLiveLocale?.Invoke() ?? "en";
        SourceId primarySource = _catalog!.ResolvePrimarySource("auto", liveLocale);
        SourceId secSource = SourceId.Parse(cfg.SecondaryLanguage);
        string? primaryResolved = _resolver!.ResolveById(extraItemToShowIndex, primarySource);
        string? secondaryName = _resolver.ResolveById(extraItemToShowIndex, secSource);
        if (string.IsNullOrWhiteSpace(secondaryName) && cfg.FallbackToVanillaEnglish && !secSource.IsBaseOrEnglish)
            secondaryName = _resolver.ResolveById(extraItemToShowIndex, SourceId.VanillaEnglish);

        if (string.IsNullOrWhiteSpace(secondaryName))
            return entries;

        // 1. Vanilla sizing path uses "(O)" + extraItemToShowIndex with Lexicon.makePlural when amount > 1
        var sizeData = ItemRegistry.GetDataOrErrorItem("(O)" + extraItemToShowIndex);
        if (sizeData != null && !sizeData.IsErrorItem && !string.IsNullOrWhiteSpace(sizeData.DisplayName))
        {
            string sizeObjName = extraItemToShowAmount > 1
                ? SafeLexiconMakePlural(sizeData.DisplayName)
                : sizeData.DisplayName;
            string effectiveSizePrimary = !string.IsNullOrWhiteSpace(primaryResolved) &&
                !ItemNameResolver.AreEquivalentNames(primaryResolved, sizeData.DisplayName)
                ? primaryResolved
                : sizeObjName;
            if (!cfg.HideDuplicateNames || !ItemNameResolver.AreEquivalentNames(effectiveSizePrimary, secondaryName))
                TryAddBarterVariant(entries, extraItemToShowAmount, sizeObjName, secondaryName, cfg.SecondaryFirst, effectiveSizePrimary);
        }

        // 2. Vanilla draw path uses extraItemToShowIndex directly (singular)
        var drawData = ItemRegistry.GetDataOrErrorItem(extraItemToShowIndex);
        if (drawData != null && !drawData.IsErrorItem && !string.IsNullOrWhiteSpace(drawData.DisplayName))
        {
            string effectiveDrawPrimary = !string.IsNullOrWhiteSpace(primaryResolved) ? primaryResolved : drawData.DisplayName;
            if (!cfg.HideDuplicateNames || !ItemNameResolver.AreEquivalentNames(effectiveDrawPrimary, secondaryName))
                TryAddBarterVariant(entries, extraItemToShowAmount, drawData.DisplayName, secondaryName, cfg.SecondaryFirst, effectiveDrawPrimary);
        }

        return entries;
    }

    public static StructuredTextComposition? BuildBarterComposition(
        string fullReq,
        string primaryDisplay,
        string secondaryName,
        bool secondaryFirst = false,
        string? overridePrimaryDisplay = null)
    {
        if (string.IsNullOrEmpty(fullReq) || string.IsNullOrWhiteSpace(primaryDisplay) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string normReq = NormalizeNfc(fullReq);
        string normMatchPrimary = NormalizeNfc(primaryDisplay);
        string normPrimary = !string.IsNullOrWhiteSpace(overridePrimaryDisplay)
            ? NormalizeNfc(overridePrimaryDisplay.Trim())
            : normMatchPrimary;
        string normSecondary = NormalizeNfc(secondaryName.Trim());

        int idx = normReq.LastIndexOf(normMatchPrimary, StringComparison.Ordinal);
        if (idx < 0)
            return null;

        string prefix = normReq[..idx];
        string suffix = normReq[(idx + normMatchPrimary.Length)..];

        if (!secondaryFirst)
        {
            if (string.IsNullOrWhiteSpace(suffix))
            {
                // Shift upward 6px inside y+20..y+minimum_box_height and reserve +22px bottom padding so inner bottom border stays balanced (~8-9px clear).
                string firstChunk = prefix + normPrimary;
                return new StructuredTextComposition(
                    firstChunk + "\n" + normSecondary,
                    new RoleSpan[]
                    {
                        new(0, firstChunk.Length, FontRole.Primary),
                        new(firstChunk.Length + 1, normSecondary.Length, FontRole.Secondary, IsSubordinate: true)
                    })
                {
                    DrawOffsetY = -6f,
                    InterLinePadOverride = 2f,
                    HonorSecondaryFontSizeOnSmallSurface = true,
                    ExtraBottomPadding = 22f
                };
            }

            string composedRight = $"{normPrimary} ({normSecondary}){suffix}";
            int sStart = prefix.Length + normPrimary.Length + 1;
            return new StructuredTextComposition(
                prefix + composedRight,
                new RoleSpan[]
                {
                    new(0, prefix.Length + normPrimary.Length + 1, FontRole.Primary),
                    new(sStart, normSecondary.Length + 2, FontRole.Secondary, IsSubordinate: true)
                })
            {
                IsInlineSubordinate = true
            };
        }

        if (string.IsNullOrWhiteSpace(suffix))
        {
            string fullWrap = string.Concat(prefix, normSecondary, "\n", normPrimary);
            var spansWrap = new List<RoleSpan>(3);
            if (prefix.Length > 0)
                spansWrap.Add(new(0, prefix.Length, FontRole.Primary, IsSubordinate: false));
            spansWrap.Add(new(prefix.Length, normSecondary.Length, FontRole.Secondary, IsSubordinate: false));
            spansWrap.Add(new(prefix.Length + normSecondary.Length + 1, normPrimary.Length, FontRole.Primary, IsSubordinate: true));
            return new StructuredTextComposition(fullWrap, spansWrap)
            {
                DrawOffsetY = -6f,
                InterLinePadOverride = 2f,
                HonorSecondaryFontSizeOnSmallSurface = true,
                ExtraBottomPadding = 22f,
                SwapRoleProminence = true
            };
        }

        string parenPrimary = $"({normPrimary})";
        string fullInline = $"{prefix}{normSecondary} {parenPrimary}{suffix}";
        var spansInline = new List<RoleSpan>(5);
        if (prefix.Length > 0)
            spansInline.Add(new(0, prefix.Length, FontRole.Primary, IsSubordinate: false));
        spansInline.Add(new(prefix.Length, normSecondary.Length, FontRole.Secondary, IsSubordinate: false));
        int spIdx = prefix.Length + normSecondary.Length;
        spansInline.Add(new(spIdx, 1, FontRole.Primary, IsSubordinate: false));
        spansInline.Add(new(spIdx + 1, parenPrimary.Length, FontRole.Primary, IsSubordinate: true));
        if (suffix.Length > 0)
            spansInline.Add(new(spIdx + 1 + parenPrimary.Length, suffix.Length, FontRole.Primary, IsSubordinate: false));

        return new StructuredTextComposition(fullInline, spansInline)
        {
            SwapRoleProminence = true,
            IsInlineSubordinate = true
        };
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

    private static void TryAddBarterVariant(
        List<(string VanillaKey, StructuredTextComposition Comp)> entries,
        int amount,
        string primaryDisplay,
        string secondaryName,
        bool secondaryFirst,
        string? overridePrimaryDisplay = null)
    {
        if (Game1.content == null)
            return;

        try
        {
            string fullReq = Game1.content.LoadString("Strings\\UI:ItemHover_Requirements", amount, primaryDisplay);
            StructuredTextComposition? comp = BuildBarterComposition(fullReq, primaryDisplay, secondaryName, secondaryFirst, overridePrimaryDisplay);
            if (comp != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    if (string.Equals(entries[i].VanillaKey, fullReq, StringComparison.Ordinal))
                        return;
                }
                entries.Add((fullReq, comp));
            }
        }
        catch { /* headless tests without Game1.content */ }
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
                extraItemToShowIndex = NormalizeBarterItemIdForVanillaSizing(extraItemToShowIndex);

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
                RegisterBarterSubstitutionsIfNeeded(extraItemToShowIndex, extraItemToShowAmount);
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    public static int ComputeClampedTooltipOverrideY(
        int startY,
        int mainHeight,
        int barterExtraHeight,
        int safeTop,
        int safeBottom)
    {
        if (barterExtraHeight <= 0 || startY + mainHeight + barterExtraHeight <= safeBottom)
            return -1;

        return Math.Max(safeTop + 4, safeBottom - mainHeight - barterExtraHeight);
    }

    private static void TryAdjustBarterOverrideY(
        StringBuilder? text,
        SpriteFont? font,
        int xOffset,
        int yOffset,
        int moneyAmountToDisplayAtBottom,
        string? boldTitleText,
        int healAmountToDisplay,
        string[]? buffIconsToDisplay,
        Item? hoveredItem,
        int currencySymbol,
        string? extraItemToShowIndex,
        int extraItemToShowAmount,
        int overrideX,
        ref int overrideY,
        CraftingRecipe? craftingIngredients,
        IList<Item>? additionalCraftMaterials,
        int boxHeightOverride)
    {
        if (overrideY != -1 || font == null || text == null || text.Length == 0 || string.IsNullOrWhiteSpace(extraItemToShowIndex))
            return;

        try
        {
            StringBuilder effectiveText = text;
            if (hoveredItem != null && craftingIngredients != null &&
                string.Equals(hoveredItem.getDescription(), text.ToString(), StringComparison.Ordinal))
            {
                effectiveText = new StringBuilder(" ");
            }

            int effectiveMoney = moneyAmountToDisplayAtBottom;
            if (effectiveMoney <= -1 && currencySymbol == 0 && hoveredItem != null &&
                Game1.player?.stats != null && Game1.player.stats.Get("Book_PriceCatalogue") != 0 &&
                hoveredItem is not Furniture && hoveredItem.CanBeLostOnDeath() &&
                hoveredItem is not Clothing && hoveredItem is not Wallpaper &&
                (hoveredItem is not StardewValley.Object objPrice || !objPrice.bigCraftable.Value) &&
                hoveredItem.sellToStorePrice(-1L) > 0)
            {
                effectiveMoney = hoveredItem.sellToStorePrice(-1L) * hoveredItem.Stack;
            }

            string? effectiveBoldTitle = string.IsNullOrEmpty(boldTitleText) ? null : boldTitleText;

            Vector2 textSize = font.MeasureString(effectiveText);
            Vector2 boldSize = effectiveBoldTitle != null && Game1.dialogueFont != null
                ? Game1.dialogueFont.MeasureString(effectiveBoldTitle)
                : Vector2.Zero;

            int width = Math.Max(
                healAmountToDisplay != -1 ? (int)font.MeasureString(healAmountToDisplay + "+ Energy" + 32).X : 0,
                Math.Max((int)textSize.X, effectiveBoldTitle != null ? (int)boldSize.X : 0)) + 32;

            int height = Math.Max(
                60,
                (int)textSize.Y + 32 +
                (int)(effectiveMoney > -1 ? Math.Max(font.MeasureString(effectiveMoney.ToString()).Y + 4f, 44f) : 0f) +
                (int)(effectiveBoldTitle != null ? boldSize.Y + 16f : 0f));

            ParsedItemData? sizeItemData = ItemRegistry.GetDataOrErrorItem("(O)" + extraItemToShowIndex);
            if (sizeItemData != null && !string.IsNullOrEmpty(sizeItemData.DisplayName) && Game1.content != null)
            {
                string objName = extraItemToShowAmount > 1 ? SafeLexiconMakePlural(sizeItemData.DisplayName) : sizeItemData.DisplayName;
                string sizeReq = Game1.content.LoadString("Strings\\UI:ItemHover_Requirements", extraItemToShowAmount, objName);
                int spriteWidth = sizeItemData.GetSourceRect().Width * 2 * 4;
                width = Math.Max(width, spriteWidth + (int)font.MeasureString(sizeReq).X);
            }

            if (buffIconsToDisplay != null)
            {
                foreach (string s in buffIconsToDisplay)
                {
                    if (!string.Equals(s, "0", StringComparison.Ordinal) && s.Length > 0)
                        height += 39;
                }
                height += 4;
            }

            if (craftingIngredients != null && Game1.options?.showAdvancedCraftingInformation == true &&
                craftingIngredients.getCraftCountText() != null)
            {
                height += (int)font.MeasureString("T").Y + 2;
            }

            if (hoveredItem != null)
            {
                if (hoveredItem is FishingRod)
                {
                    if (hoveredItem.attachmentSlots() == 1)
                        height += 68;
                    else if (hoveredItem.attachmentSlots() > 1)
                        height += 144;
                }
                else
                {
                    height += 68 * hoveredItem.attachmentSlots();
                }

                string categoryName = hoveredItem.getCategoryName();
                if (categoryName.Length > 0)
                {
                    width = Math.Max(width, (int)font.MeasureString(categoryName).X + 32);
                    height += (int)font.MeasureString("T").Y;
                }

                const int maxStat = 9999;
                const int buffer = 92;
                Point extraSpace = hoveredItem.getExtraSpaceNeededForTooltipSpecialIcons(
                    font, width, buffer, height, effectiveText, effectiveBoldTitle, effectiveMoney);
                if (extraSpace.X != 0) width = extraSpace.X;
                if (extraSpace.Y != 0) height = extraSpace.Y;

                if (hoveredItem is MeleeWeapon weapon)
                {
                    if (weapon.GetTotalForgeLevels() > 0)
                        height += (int)font.MeasureString("T").Y;
                    if (weapon.GetEnchantmentLevel<GalaxySoulEnchantment>() > 0)
                        height += (int)font.MeasureString("T").Y;
                }
                else if (hoveredItem is StardewValley.Object obj && obj.Edibility != -300 && obj.Edibility != 0)
                {
                    int healCheck = obj.staminaRecoveredOnConsumption();
                    height = healCheck == -1
                        ? height + 40
                        : height + 40 * ((healCheck <= 0 || obj.healthRecoveredOnConsumption() <= 0) ? 1 : 2);
                    if (Game1.content?.GetCurrentLanguage() == LocalizedContentManager.LanguageCode.zh &&
                        Game1.options?.useChineseSmoothFont == true)
                    {
                        height += 16;
                    }

                    if (Game1.content != null)
                    {
                        width = (int)Math.Max(
                            width,
                            Math.Max(
                                font.MeasureString(Game1.content.LoadString("Strings\\UI:ItemHover_Energy", maxStat)).X + buffer,
                                font.MeasureString(Game1.content.LoadString("Strings\\UI:ItemHover_Health", maxStat)).X + buffer));
                    }
                }

                if (buffIconsToDisplay != null && Game1.content != null)
                {
                    for (int j = 0; j < buffIconsToDisplay.Length; j++)
                    {
                        if (!string.Equals(buffIconsToDisplay[j], "0", StringComparison.Ordinal) && j <= 12)
                        {
                            width = (int)Math.Max(
                                width,
                                font.MeasureString(Game1.content.LoadString("Strings\\UI:ItemHover_Buff" + j, maxStat)).X + buffer);
                        }
                    }
                }
            }

            if (craftingIngredients != null && effectiveBoldTitle != null && Game1.dialogueFont != null && Game1.smallFont != null)
            {
                Vector2 smallTextSize = Vector2.Zero;
                if (Game1.options?.showAdvancedCraftingInformation == true)
                {
                    int craftableCount = craftingIngredients.getCraftableCount(additionalCraftMaterials);
                    if (craftableCount > 1)
                        smallTextSize = Game1.smallFont.MeasureString(" (" + craftableCount + ")");
                }

                width = (int)Math.Max(Game1.dialogueFont.MeasureString(effectiveBoldTitle).X + smallTextSize.X + 12f, 384f);
                height += craftingIngredients.getDescriptionHeight(width + 4 - 8) - 32;
                if (hoveredItem != null && string.Equals(hoveredItem.getDescription(), effectiveText.ToString(), StringComparison.Ordinal))
                    height -= (int)font.MeasureString(effectiveText.ToString()).Y;
                if (Game1.content?.GetCurrentLanguage() == LocalizedContentManager.LanguageCode.zh)
                    height += 8;
            }

            int mainHeight = boxHeightOverride != -1 ? boxHeightOverride : height;

            int minBarterBoxHeight = 96;
            ParsedItemData? drawItemData = ItemRegistry.GetDataOrErrorItem(extraItemToShowIndex);
            if (drawItemData != null && Game1.content != null)
            {
                string requirement2 = Game1.content.LoadString("Strings\\UI:ItemHover_Requirements", extraItemToShowAmount, drawItemData.DisplayName);
                minBarterBoxHeight = (int)Math.Max(font.MeasureString(requirement2).Y + 21f, 96f);
            }

            int extraY = 0;
            if (effectiveMoney > -1 &&
                ((buffIconsToDisplay != null && buffIconsToDisplay.Length > 1) || healAmountToDisplay > 0 || craftingIngredients != null))
            {
                extraY = 8;
            }

            int gap = (effectiveMoney == -1 ? 8 : extraY) + 4;
            int barterExtraHeight = gap + minBarterBoxHeight + 12;

            Rectangle safeArea = Utility.getSafeArea();
            int startX = overrideX != -1 ? overrideX : Game1.getOldMouseX() + 32 + xOffset;
            int rightEdgeShiftY = startX + width > safeArea.Right ? 16 : 0;
            int startY = Game1.getOldMouseY() + 32 + yOffset + rightEdgeShiftY;

            int clampedFinalY = ComputeClampedTooltipOverrideY(startY, mainHeight, barterExtraHeight, safeArea.Top, safeArea.Bottom);
            if (clampedFinalY != -1)
            {
                int targetOverrideY = clampedFinalY - rightEdgeShiftY;
                if (targetOverrideY == -1)
                    targetOverrideY = 0;
                overrideY = targetOverrideY;
            }
        }
        catch
        {
            // Never disrupt tooltip rendering if vanilla/mod item metadata throws while probing height.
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
                extraItemToShowIndex = NormalizeBarterItemIdForVanillaSizing(extraItemToShowIndex);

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
                RegisterBarterSubstitutionsIfNeeded(extraItemToShowIndex, extraItemToShowAmount);
                TryAdjustBarterOverrideY(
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
