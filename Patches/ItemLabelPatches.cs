using System.Text;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Menus;
using StardewValley.SpecialOrders;
using StardewValley.SpecialOrders.Rewards;
using Object = StardewValley.Object;

namespace BilingualItems.Patches;

/// <summary>
/// Direct item and recipe labels:
/// <see cref="ShippingMenu"/>, <see cref="ItemListMenu"/>, <see cref="LevelUpMenu"/>,
/// <see cref="LetterViewerMenu"/>, and <see cref="SpecialOrdersBoard"/> reward item titles.
/// Shares the <c>ShowExtraItemSurfaces</c> config toggle without mutating game/save state (LOCK-02).
/// </summary>
public static class ItemLabelPatches
{
    private const int MaxMemoEntries = 256;

    // ShippingMenu fields
    private static readonly AccessTools.FieldRef<ShippingMenu, int>? ShippingIntroTimerRef =
        TryCreateFieldRef<ShippingMenu, int>("introTimer");
    private static readonly AccessTools.FieldRef<ShippingMenu, bool>? ShippingOutroRef =
        TryCreateFieldRef<ShippingMenu, bool>("outro");
    private static readonly AccessTools.FieldRef<ShippingMenu, List<List<Item>>>? ShippingCategoryItemsRef =
        TryCreateFieldRef<ShippingMenu, List<List<Item>>>("categoryItems");
    private static readonly AccessTools.FieldRef<ShippingMenu, Dictionary<Item, int>>? ShippingSingleValuesRef =
        TryCreateFieldRef<ShippingMenu, Dictionary<Item, int>>("singleItemValues");
    private static readonly AccessTools.FieldRef<ShippingMenu, Dictionary<Item, int>>? ShippingItemValuesRef =
        TryCreateFieldRef<ShippingMenu, Dictionary<Item, int>>("itemValues");

    // ItemListMenu fields
    private static readonly AccessTools.FieldRef<ItemListMenu, List<Item>>? ItemListItemsRef =
        TryCreateFieldRef<ItemListMenu, List<Item>>("itemsToList");
    private static readonly AccessTools.FieldRef<ItemListMenu, int>? ItemListCurrentTabRef =
        TryCreateFieldRef<ItemListMenu, int>("currentTab");

    // LevelUpMenu fields
    private static readonly AccessTools.FieldRef<LevelUpMenu, List<CraftingRecipe>>? LevelUpRecipesRef =
        TryCreateFieldRef<LevelUpMenu, List<CraftingRecipe>>("newCraftingRecipes");

    internal static bool AreShippingFieldsBound =>
        ShippingIntroTimerRef != null && ShippingOutroRef != null &&
        ShippingCategoryItemsRef != null && ShippingSingleValuesRef != null && ShippingItemValuesRef != null;
    internal static bool AreItemListFieldsBound => ItemListItemsRef != null && ItemListCurrentTabRef != null;
    internal static bool AreLevelUpFieldsBound => LevelUpRecipesRef != null;

    private readonly record struct InlineRecipeMemoKey(
        string PrimaryRecipeName,
        string SecondaryName,
        string TemplateKey,
        int MaxWidthRounded,
        bool SecondaryFirst,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

    private static readonly BoundedLruCache<InlineRecipeMemoKey, StructuredTextComposition?> InlineRecipeCache = new(MaxMemoEntries);
    private static Dictionary<(bool IsCooking, string DisplayName), string>? _recipeIdByDisplayName;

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

    public static void InvalidateCaches()
    {
        InlineRecipeCache.Clear();
        _recipeIdByDisplayName = null;
    }

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("ShippingMenu.draw", typeof(ShippingMenu), nameof(ShippingMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(ShippingMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("ItemListMenu.draw", typeof(ItemListMenu), nameof(ItemListMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(ItemListMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("LevelUpMenu.draw", typeof(LevelUpMenu), nameof(LevelUpMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(LevelUpMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("LetterViewerMenu.draw", typeof(LetterViewerMenu), nameof(LetterViewerMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(LetterViewerMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("SpecialOrdersBoard.draw", typeof(SpecialOrdersBoard), nameof(SpecialOrdersBoard.draw),
            new[] { typeof(SpriteBatch) },
            typeof(SpecialOrdersBoardDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    public static StructuredTextComposition? BuildDirectRowComposition(
        string? primaryName,
        string? secondaryName,
        string trailingSuffix,
        float maxWidth,
        float maxHeight,
        Func<StructuredTextComposition, Vector2> measureComposition,
        bool hideDuplicates,
        bool secondaryFirst)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = primaryName.Trim().Normalize(NormalizationForm.FormC);
        if (primary == "???")
            return null;

        string secondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, Vector2> measureFn =
            measureComposition ?? (static c => new Vector2(c.FullText.Length * 12f, 36f));

        string suffix = trailingSuffix ?? string.Empty;
        StructuredTextComposition compact = BuildDirectCompactWithSuffix(primary, secondary, suffix, secondaryFirst);
        float[] oneLineScales = { 1.00f, 0.90f, 0.82f, 0.74f };
        for (int i = 0; i < oneLineScales.Length; i++)
        {
            float sc = oneLineScales[i];
            var cand = new StructuredTextComposition(compact.FullText, compact.Spans)
            {
                PrimaryScaleFactor = sc,
                SecondaryScaleFactor = sc,
                SwapRoleProminence = secondaryFirst,
                MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier,
                IsInlineSubordinate = true
            };
            Vector2 sz = measureFn(cand);
            if (sz.X <= maxWidth && sz.Y <= maxHeight)
                return cand;
        }

        // Switch to 2-line stacked layout without parentheses (zero "...").
        string firstLine = secondaryFirst ? secondary + suffix : primary + suffix;
        string secondLine = secondaryFirst ? primary : secondary;
        StructuredTextComposition twoLineBase = BuildDirectTwoLine(firstLine, secondLine, suffix.Length, secondaryFirst);

        (float Prom, float Sub)[] twoLineScales =
        {
            (0.84f, 0.76f),
            (0.76f, 0.68f),
            (0.68f, 0.62f)
        };
        for (int i = 0; i < twoLineScales.Length; i++)
        {
            (float prom, float sub) = twoLineScales[i];
            var cand = new StructuredTextComposition(twoLineBase.FullText, twoLineBase.Spans)
            {
                InterLinePadOverride = 2f,
                UseTightOpticalStack = true,
                PrimaryScaleFactor = secondaryFirst ? sub : prom,
                SecondaryScaleFactor = secondaryFirst ? prom : sub,
                SwapRoleProminence = secondaryFirst,
                MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
            };
            Vector2 sz = measureFn(cand);
            if (sz.X <= maxWidth && sz.Y <= maxHeight)
                return cand;
        }

        (float fProm, float fSub) = twoLineScales[^1];
        var floorTwoLine = new StructuredTextComposition(twoLineBase.FullText, twoLineBase.Spans)
        {
            InterLinePadOverride = 2f,
            UseTightOpticalStack = true,
            PrimaryScaleFactor = secondaryFirst ? fSub : fProm,
            SecondaryScaleFactor = secondaryFirst ? fProm : fSub,
            SwapRoleProminence = secondaryFirst,
            MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
        };

        StructuredTextComposition wrapped = CompositionLayout.WrapTwoRoleCompositionToWidth(floorTwoLine, maxWidth, measureFn);
        Vector2 wrappedSize = measureFn(wrapped);
        return wrappedSize.X <= maxWidth && wrappedSize.Y <= maxHeight ? wrapped : null;
    }

    public static StructuredTextComposition? BuildInlineRecipeSentenceComposition(
        string? fullSentence,
        string? primaryRecipeName,
        string? secondaryName,
        float maxWidth,
        Func<StructuredTextComposition, Vector2> measureComposition,
        bool hideDuplicates,
        bool secondaryFirst,
        string? overridePrimaryRecipeName = null)
    {
        if (string.IsNullOrEmpty(fullSentence) || string.IsNullOrWhiteSpace(primaryRecipeName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string normSentence = fullSentence.Normalize(NormalizationForm.FormC);
        string normMatchPrimary = primaryRecipeName.Trim().Normalize(NormalizationForm.FormC);
        string normRenderedPrimary = !string.IsNullOrWhiteSpace(overridePrimaryRecipeName)
            ? overridePrimaryRecipeName.Trim().Normalize(NormalizationForm.FormC)
            : normMatchPrimary;
        string normSecondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(normRenderedPrimary, normSecondary))
            return null;

        int idx = normSentence.IndexOf(normMatchPrimary, StringComparison.Ordinal);
        if (idx < 0)
            idx = normSentence.IndexOf(normMatchPrimary, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return null;

        string before = normSentence[..idx];
        string matchedPrimary = !string.IsNullOrWhiteSpace(overridePrimaryRecipeName)
            ? normRenderedPrimary
            : normSentence.Substring(idx, normMatchPrimary.Length);
        string after = normSentence[(idx + normMatchPrimary.Length)..];

        StructuredTextComposition compact = StructuredTextComposition.CreateCompact(before, matchedPrimary, normSecondary, secondaryFirst);
        string finalFullText = compact.FullText + after;
        var finalSpans = new List<RoleSpan>(compact.Spans.Count + 1);
        finalSpans.AddRange(compact.Spans);
        if (after.Length > 0)
            finalSpans.Add(new RoleSpan(compact.FullText.Length, after.Length, FontRole.Primary, IsSubordinate: false));

        var baseComp = new StructuredTextComposition(finalFullText, finalSpans)
        {
            SwapRoleProminence = secondaryFirst,
            InterLinePadOverride = 2f,
            IsInlineSubordinate = true
        };

        Func<StructuredTextComposition, Vector2> measureFn =
            measureComposition ?? (static c => new Vector2(c.FullText.Length * 10f, 28f));

        float[] scales = { 1.00f, 0.90f, 0.82f };
        for (int i = 0; i < scales.Length; i++)
        {
            float sc = scales[i];
            var cand = new StructuredTextComposition(baseComp.FullText, baseComp.Spans)
            {
                PrimaryScaleFactor = sc,
                SecondaryScaleFactor = sc,
                SwapRoleProminence = secondaryFirst,
                InterLinePadOverride = 2f,
                IsInlineSubordinate = true
            };
            if (measureFn(cand).X <= maxWidth)
                return cand;
        }

        var scaledForWrap = new StructuredTextComposition(baseComp.FullText, baseComp.Spans)
        {
            PrimaryScaleFactor = 0.86f,
            SecondaryScaleFactor = 0.86f,
            SwapRoleProminence = secondaryFirst,
            InterLinePadOverride = 2f,
            UseTightOpticalStack = true,
            IsInlineSubordinate = true
        };
        return CompositionLayout.WrapTwoRoleCompositionToWidth(scaledForWrap, maxWidth, measureFn);
    }

    public static StructuredTextComposition? BuildSpecialOrderRewardComposition(
        string? primaryName,
        string? secondaryName,
        float maxWidth,
        Func<StructuredTextComposition, Vector2> measureComposition,
        bool hideDuplicates,
        bool secondaryFirst)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = primaryName.Trim().Normalize(NormalizationForm.FormC);
        string secondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, Vector2> measureFn =
            measureComposition ?? (static c => new Vector2(c.FullText.Length * 12f, 36f));

        StructuredTextComposition compact = StructuredTextComposition.CreateCompact(string.Empty, primary, secondary, secondaryFirst);
        if (measureFn(compact).X <= maxWidth)
            return compact;

        StructuredTextComposition twoLine = StructuredTextComposition.CreateTwoLine(primary, secondary, secondaryFirst);

        float[] scales = { 0.86f, 0.76f, 0.68f };
        for (int i = 0; i < scales.Length; i++)
        {
            float sc = scales[i];
            var cand = new StructuredTextComposition(twoLine.FullText, twoLine.Spans)
            {
                DrawOffsetY = -24f,
                InterLinePadOverride = 2f,
                UseTightOpticalStack = true,
                CenterLinesHorizontally = true,
                PrimaryScaleFactor = sc,
                SecondaryScaleFactor = sc,
                SwapRoleProminence = secondaryFirst,
                MaxSubordinateScaleMultiplier = 1.0f
            };
            if (measureFn(cand).X <= maxWidth)
                return cand;
        }

        var floor = new StructuredTextComposition(twoLine.FullText, twoLine.Spans)
        {
            DrawOffsetY = -28f,
            InterLinePadOverride = 2f,
            UseTightOpticalStack = true,
            CenterLinesHorizontally = true,
            PrimaryScaleFactor = scales[^1],
            SecondaryScaleFactor = scales[^1],
            SwapRoleProminence = secondaryFirst,
            MaxSubordinateScaleMultiplier = 1.0f
        };
        return CompositionLayout.WrapTwoRoleCompositionToWidth(floor, maxWidth, measureFn);
    }

    private static StructuredTextComposition BuildDirectCompactWithSuffix(
        string primary,
        string secondary,
        string suffix,
        bool secondaryFirst)
    {
        if (!secondaryFirst)
        {
            string left = $"{primary} ";
            string secChunk = $"({secondary})";
            string full = string.Concat(left, secChunk, suffix);
            var spans = new List<RoleSpan>(3)
            {
                new(0, left.Length, FontRole.Primary, IsSubordinate: false),
                new(left.Length, secChunk.Length, FontRole.Secondary, IsSubordinate: true)
            };
            if (suffix.Length > 0)
                spans.Add(new RoleSpan(left.Length + secChunk.Length, suffix.Length, FontRole.Primary, IsSubordinate: false));
            return new StructuredTextComposition(full, spans)
            {
                IsInlineSubordinate = true
            };
        }

        string primChunk = $"({primary})";
        string swappedFull = string.Concat(secondary, " ", primChunk, suffix);
        var swappedSpans = new List<RoleSpan>(4)
        {
            new(0, secondary.Length, FontRole.Secondary, IsSubordinate: false),
            new(secondary.Length, 1, FontRole.Primary, IsSubordinate: false),
            new(secondary.Length + 1, primChunk.Length, FontRole.Primary, IsSubordinate: true)
        };
        if (suffix.Length > 0)
            swappedSpans.Add(new RoleSpan(secondary.Length + 1 + primChunk.Length, suffix.Length, FontRole.Primary, IsSubordinate: false));
        return new StructuredTextComposition(swappedFull, swappedSpans)
        {
            SwapRoleProminence = true,
            IsInlineSubordinate = true
        };
    }

    private static StructuredTextComposition BuildDirectTwoLine(
        string firstLine,
        string secondLine,
        int suffixLen,
        bool secondaryFirst)
    {
        string full = string.Concat(firstLine, "\n", secondLine);
        var spans = new List<RoleSpan>(3);
        if (!secondaryFirst)
        {
            spans.Add(new RoleSpan(0, firstLine.Length, FontRole.Primary, IsSubordinate: false));
            spans.Add(new RoleSpan(firstLine.Length + 1, secondLine.Length, FontRole.Secondary, IsSubordinate: true));
            return new StructuredTextComposition(full, spans);
        }

        int secLen = Math.Max(0, firstLine.Length - suffixLen);
        if (secLen > 0)
            spans.Add(new RoleSpan(0, secLen, FontRole.Secondary, IsSubordinate: false));
        if (suffixLen > 0)
            spans.Add(new RoleSpan(secLen, suffixLen, FontRole.Primary, IsSubordinate: false));
        spans.Add(new RoleSpan(firstLine.Length + 1, secondLine.Length, FontRole.Primary, IsSubordinate: true));
        return new StructuredTextComposition(full, spans)
        {
            SwapRoleProminence = true
        };
    }

    private static bool TryResolveItemPair(Item item, ModConfig cfg, out BilingualNamePair? pair)
    {
        pair = null;
        if (_resolver == null || _catalog == null)
            return false;

        string liveLocale = _getLiveLocale?.Invoke() ?? "en";
        SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
        SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
        pair = _resolver.Resolve(item, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);
        return !string.IsNullOrWhiteSpace(pair.Secondary);
    }

    private static string? TryResolveRecipePrimary(string qualifiedId)
    {
        if (_resolver == null || _catalog == null || string.IsNullOrWhiteSpace(qualifiedId))
            return null;

        string liveLocale = _getLiveLocale?.Invoke() ?? "en";
        SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
        string? prim = _resolver.ResolveById(qualifiedId, primarySource);
        return string.IsNullOrWhiteSpace(prim) ? null : prim;
    }

    private static string? TryResolveRecipeSecondary(string qualifiedId, ModConfig cfg)
    {
        if (_resolver == null || string.IsNullOrWhiteSpace(qualifiedId))
            return null;

        SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
        string? sec = _resolver.ResolveById(qualifiedId, secondarySource);
        if (string.IsNullOrWhiteSpace(sec) && cfg.FallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
            sec = _resolver.ResolveById(qualifiedId, SourceId.VanillaEnglish);
        return string.IsNullOrWhiteSpace(sec) ? null : sec;
    }

    private static string? LookupRecipeItemIdByDisplayName(bool isCooking, string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            return null;

        _recipeIdByDisplayName ??= BuildRecipeDisplayNameLookup();
        if (_recipeIdByDisplayName.TryGetValue((isCooking, displayName.Trim()), out string? exact))
            return exact;

        return _recipeIdByDisplayName.TryGetValue((!isCooking, displayName.Trim()), out string? alt) ? alt : null;
    }

    private static Dictionary<(bool IsCooking, string DisplayName), string> BuildRecipeDisplayNameLookup()
    {
        var map = new Dictionary<(bool IsCooking, string DisplayName), string>();
        try
        {
            foreach (string key in CraftingRecipe.cookingRecipes.Keys)
            {
                var r = new CraftingRecipe(key, isCookingRecipe: true);
                string? qid = r.GetItemData(useFirst: true)?.QualifiedItemId;
                if (!string.IsNullOrWhiteSpace(r.DisplayName) && !string.IsNullOrWhiteSpace(qid))
                    map.TryAdd((true, r.DisplayName.Trim()), qid);
            }
            foreach (string key in CraftingRecipe.craftingRecipes.Keys)
            {
                var r = new CraftingRecipe(key, isCookingRecipe: false);
                string? qid = r.GetItemData(useFirst: true)?.QualifiedItemId;
                if (!string.IsNullOrWhiteSpace(r.DisplayName) && !string.IsNullOrWhiteSpace(qid))
                    map.TryAdd((false, r.DisplayName.Trim()), qid);
            }
        }
        catch
        {
            // Ignore headless initialization gaps
        }
        return map;
    }

    private static void DrawCompositionAt(
        SpriteBatch b,
        SpriteFont font,
        StructuredTextComposition comp,
        Vector2 pos,
        Color? rawColor,
        float alpha,
        float layerDepth)
    {
        using (BilingualRenderScope.Begin())
        {
            BilingualRenderScope.RegisterScopedSubstitution(comp.FullText, comp);
            SpriteTextInterceptContext.DrawSpriteFontWithSpriteTextStyle(
                b,
                font,
                comp.FullText,
                pos,
                rawColor,
                alpha,
                scale: 1f,
                layerDepth);
        }
    }

    private static Vector2 MeasureCompositionWithDialogueFont(StructuredTextComposition comp) =>
        CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, comp, 12f);

    private static Vector2 MeasureCompositionWithSmallFont(StructuredTextComposition comp) =>
        CompositionLayout.MeasureCompositionSize(Game1.smallFont, comp, 10f);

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
        if (_loggedError)
            return;
        _loggedError = true;
        _warnOnce?.Invoke(message);
    }

    public static class ShippingMenuDrawPatch
    {
        public static void Prefix(ShippingMenu __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() || !AreShippingFieldsBound ||
                    __instance.currentPage < 0 || ShippingOutroRef!(__instance) || ShippingIntroTimerRef!(__instance) > 0)
                {
                    return;
                }

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || Game1.dialogueFont == null)
                    return;

                List<List<Item>> categories = ShippingCategoryItemsRef!(__instance);
                if (__instance.currentPage >= categories.Count)
                    return;

                List<Item> pageItems = categories[__instance.currentPage];
                Dictionary<Item, int> singleValues = ShippingSingleValuesRef!(__instance);
                Dictionary<Item, int> itemValues = ShippingItemValuesRef!(__instance);

                int boxwidth = Math.Min(__instance.width, 1280);
                int boxheight = Math.Min(__instance.height, 920);
                int xPos = Game1.uiViewport.Width / 2 - boxwidth / 2;
                int yPos = Game1.uiViewport.Height / 2 - boxheight / 2;
                Vector2 position = new(xPos + 32, yPos + 32);

                var entries = new List<SpriteTextInterceptContext.InterceptEntry>();
                int start = __instance.currentTab * __instance.itemsPerCategoryPage;
                int end = start + __instance.itemsPerCategoryPage;
                for (int n = start; n < end && n < pageItems.Count; n++)
                {
                    Item item = pageItems[n];
                    if (item == null || !singleValues.TryGetValue(item, out int singleVal) || !itemValues.TryGetValue(item, out int totalVal))
                        continue;

                    if (!TryResolveItemPair(item, cfg, out BilingualNamePair? pair) || pair?.Secondary == null)
                    {
                        position.Y += 68f;
                        continue;
                    }

                    string singlePriceText = Game1.content.LoadString("Strings\\StringsFromCSFiles:LoadGameMenu.cs.11020", singleVal);
                    string totalStr = Game1.content.LoadString("Strings\\StringsFromCSFiles:LoadGameMenu.cs.11020", Utility.getNumberWithCommas(totalVal));
                    string expectedPrefix = $"{item.DisplayName} x{singlePriceText}";
                    int totalPosX = (int)position.X + boxwidth - 64 - SpriteText.getWidthOfString(totalStr);
                    int textX = (int)position.X + 76;
                    int textY = (int)position.Y + 12;
                    float availWidth = Math.Max(120f, totalPosX - textX - 18f);

                    string renderedPrimary = !string.IsNullOrWhiteSpace(pair.Primary) ? pair.Primary : item.DisplayName;
                    StructuredTextComposition? comp = BuildDirectRowComposition(
                        renderedPrimary,
                        pair.Secondary,
                        " x" + singlePriceText,
                        availWidth,
                        58f,
                        MeasureCompositionWithDialogueFont,
                        cfg.HideDuplicateNames,
                        cfg.SecondaryFirst);

                    if (comp != null)
                    {
                        float rowCenterY = position.Y + 32f;
                        int capturedTotalPosX = totalPosX;
                        entries.Add(new SpriteTextInterceptContext.InterceptEntry(
                            expectedPrefix,
                            PrefixMatch: true,
                            textX,
                            textY,
                            IgnoreCoordinates: false,
                            (b, _, drawX, _, alpha, layerDepth, color, _) =>
                            {
                                Vector2 sz = MeasureCompositionWithDialogueFont(comp);
                                float drawY = MathF.Round(rowCenterY - (sz.Y * 0.5f));
                                DrawCompositionAt(b, Game1.dialogueFont, comp, new Vector2(drawX, drawY), color, alpha, layerDepth);

                                int dotStartX = (int)MathF.Ceiling(drawX + sz.X + 12f);
                                int dotEndX = capturedTotalPosX - 24;
                                if (dotEndX - dotStartX >= 28)
                                {
                                    string dots = string.Empty;
                                    while (SpriteText.getWidthOfString(dots + " .") <= dotEndX - dotStartX)
                                        dots += " .";
                                    if (dots.Length > 0)
                                        SpriteText.drawString(b, dots, dotStartX, textY, 999999, -1, 999999, alpha, layerDepth, false, -1, "", color);
                                }
                                return true;
                            }));
                    }

                    position.Y += 68f;
                }

                if (entries.Count > 0)
                    __state = SpriteTextInterceptContext.BeginScope(entries);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase4 ShippingMenu.draw error: {ex.Message}");
            }
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    public static class ItemListMenuDrawPatch
    {
        public static void Prefix(ItemListMenu __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() || !AreItemListFieldsBound)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || Game1.dialogueFont == null)
                    return;

                List<Item> items = ItemListItemsRef!(__instance);
                int currentTab = ItemListCurrentTabRef!(__instance);
                Vector2 position = new(__instance.xPositionOnScreen + 32, __instance.yPositionOnScreen + 96 + 4);
                float availWidth = Math.Max(140f, __instance.width - 140f);

                var entries = new List<SpriteTextInterceptContext.InterceptEntry>();
                int start = currentTab * __instance.itemsPerCategoryPage;
                int end = start + __instance.itemsPerCategoryPage;
                for (int i = start; i < end && i < items.Count; i++)
                {
                    Item? item = items[i];
                    if (item == null)
                        continue;

                    if (TryResolveItemPair(item, cfg, out BilingualNamePair? pair) && pair?.Secondary != null)
                    {
                        string renderedPrimary = !string.IsNullOrWhiteSpace(pair.Primary) ? pair.Primary : item.DisplayName;
                        StructuredTextComposition? comp = BuildDirectRowComposition(
                            renderedPrimary,
                            pair.Secondary,
                            string.Empty,
                            availWidth,
                            60f,
                            MeasureCompositionWithDialogueFont,
                            cfg.HideDuplicateNames,
                            cfg.SecondaryFirst);

                        if (comp != null)
                        {
                            float rowCenterY = position.Y + 32f;
                            int textX = (int)position.X + 76;
                            int textY = (int)position.Y + 12;
                            entries.Add(new SpriteTextInterceptContext.InterceptEntry(
                                item.DisplayName,
                                PrefixMatch: false,
                                textX,
                                textY,
                                IgnoreCoordinates: false,
                                (b, _, drawX, _, alpha, layerDepth, color, _) =>
                                {
                                    Vector2 sz = MeasureCompositionWithDialogueFont(comp);
                                    float drawY = MathF.Round(rowCenterY - (sz.Y * 0.5f));
                                    DrawCompositionAt(b, Game1.dialogueFont, comp, new Vector2(drawX, drawY), color, alpha, layerDepth);
                                    return true;
                                }));
                        }
                    }

                    position.Y += 68f;
                }

                if (entries.Count > 0)
                    __state = SpriteTextInterceptContext.BeginScope(entries);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase4 ItemListMenu.draw error: {ex.Message}");
            }
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    public static class LevelUpMenuDrawPatch
    {
        public static void Prefix(LevelUpMenu __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || !__instance.informationUp || __instance.isProfessionChooser ||
                    _isEnabled == null || !_isEnabled() || !AreLevelUpFieldsBound)
                {
                    return;
                }

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip)
                    return;

                List<CraftingRecipe> recipes = LevelUpRecipesRef!(__instance);
                if (recipes == null || recipes.Count == 0)
                    return;

                float maxWidth = Math.Max(220f, __instance.width - 192f);
                int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                var scoped = new List<(string VanillaMsg, StructuredTextComposition Comp)>(recipes.Count);

                foreach (CraftingRecipe recipe in recipes)
                {
                    if (recipe == null || string.IsNullOrWhiteSpace(recipe.DisplayName))
                        continue;

                    string? qid = recipe.GetItemData(useFirst: true)?.QualifiedItemId;
                    if (string.IsNullOrWhiteSpace(qid))
                        continue;

                    string? primaryOverride = TryResolveRecipePrimary(qid);
                    string? secondary = TryResolveRecipeSecondary(qid, cfg);
                    if (string.IsNullOrWhiteSpace(secondary))
                        continue;

                    string kindKey = recipe.isCookingRecipe ? "cooking" : "crafting";
                    string cookingOrCrafting = Game1.content.LoadString("Strings\\UI:LearnedRecipe_" + kindKey);
                    string vanillaMsg = Game1.content.LoadString("Strings\\UI:LevelUp_NewRecipe", cookingOrCrafting, recipe.DisplayName);

                    var key = new InlineRecipeMemoKey(
                        primaryOverride ?? recipe.DisplayName,
                        secondary,
                        vanillaMsg,
                        (int)MathF.Round(maxWidth),
                        cfg.SecondaryFirst,
                        cfg.HideDuplicateNames,
                        (int)cfg.SecondaryFontSize,
                        fontGen);

                    if (!InlineRecipeCache.TryGetValue(key, out StructuredTextComposition? comp))
                    {
                        comp = BuildInlineRecipeSentenceComposition(
                            vanillaMsg,
                            recipe.DisplayName,
                            secondary,
                            maxWidth,
                            MeasureCompositionWithSmallFont,
                            cfg.HideDuplicateNames,
                            cfg.SecondaryFirst,
                            primaryOverride);
                        InlineRecipeCache.Set(key, comp);
                    }

                    if (comp != null)
                        scoped.Add((vanillaMsg, comp));
                }

                if (scoped.Count == 0)
                    return;

                __state = BilingualRenderScope.Begin();
                for (int i = 0; i < scoped.Count; i++)
                    BilingualRenderScope.RegisterScopedSubstitution(scoped[i].VanillaMsg, scoped[i].Comp);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase4 LevelUpMenu.draw error: {ex.Message}");
            }
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    public static class LetterViewerMenuDrawPatch
    {
        public static void Prefix(LetterViewerMenu __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || __instance.moneyIncluded > 0 || string.IsNullOrWhiteSpace(__instance.learnedRecipe) ||
                    _isEnabled == null || !_isEnabled())
                {
                    return;
                }

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || Game1.dialogueFont == null)
                    return;

                bool isCooking = string.Equals(
                    __instance.cookingOrCrafting,
                    Game1.content.LoadString("Strings\\UI:LearnedRecipe_cooking"),
                    StringComparison.OrdinalIgnoreCase);

                string? qid = LookupRecipeItemIdByDisplayName(isCooking, __instance.learnedRecipe);
                if (string.IsNullOrWhiteSpace(qid))
                    return;

                string? primaryOverride = TryResolveRecipePrimary(qid);
                string? secondary = TryResolveRecipeSecondary(qid, cfg);
                if (string.IsNullOrWhiteSpace(secondary))
                    return;

                string expectedFooter = Game1.content.LoadString("Strings\\UI:LetterViewer_LearnedRecipeName", __instance.learnedRecipe);
                float maxWidth = Math.Max(200f, __instance.width - 96f);
                int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;

                var key = new InlineRecipeMemoKey(
                    primaryOverride ?? __instance.learnedRecipe,
                    secondary,
                    expectedFooter,
                    (int)MathF.Round(maxWidth),
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    (int)cfg.SecondaryFontSize,
                    fontGen);

                if (!InlineRecipeCache.TryGetValue(key, out StructuredTextComposition? comp))
                {
                    comp = BuildInlineRecipeSentenceComposition(
                        expectedFooter,
                        __instance.learnedRecipe,
                        secondary,
                        maxWidth,
                        MeasureCompositionWithDialogueFont,
                        cfg.HideDuplicateNames,
                        cfg.SecondaryFirst,
                        primaryOverride);
                    InlineRecipeCache.Set(key, comp);
                }

                if (comp == null)
                    return;

                int centerX = __instance.xPositionOnScreen + __instance.width / 2;
                var entry = new SpriteTextInterceptContext.InterceptEntry(
                    expectedFooter,
                    PrefixMatch: false,
                    MatchX: 0,
                    MatchY: 0,
                    IgnoreCoordinates: true,
                    (b, _, _, drawY, alpha, layerDepth, color, _) =>
                    {
                        Vector2 sz = MeasureCompositionWithDialogueFont(comp);
                        float drawX = MathF.Round(centerX - (sz.X * 0.5f));
                        float clampedY = Math.Min(drawY, __instance.yPositionOnScreen + __instance.height - 18f - sz.Y);
                        DrawCompositionAt(b, Game1.dialogueFont, comp, new Vector2(drawX, clampedY), color, alpha, layerDepth);
                        return true;
                    });

                __state = SpriteTextInterceptContext.BeginScope(new[] { entry });
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase4 LetterViewerMenu.draw error: {ex.Message}");
            }
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    public static class SpecialOrdersBoardDrawPatch
    {
        public static void Prefix(SpecialOrdersBoard __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || __instance.boardType == "Qi" || _isEnabled == null || !_isEnabled())
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || Game1.dialogueFont == null)
                    return;

                var entries = new List<(string Key, StructuredTextComposition Comp)>(4);
                CollectOrderRewardSubstitutions(__instance.leftOrder, __instance.width, cfg, entries);
                CollectOrderRewardSubstitutions(__instance.rightOrder, __instance.width, cfg, entries);

                if (entries.Count == 0)
                    return;

                __state = BilingualRenderScope.Begin();
                for (int i = 0; i < entries.Count; i++)
                    BilingualRenderScope.RegisterScopedSubstitution(entries[i].Key, entries[i].Comp);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase4 SpecialOrdersBoard.draw error: {ex.Message}");
            }
        }

        private static void CollectOrderRewardSubstitutions(
            SpecialOrder? order,
            int menuWidth,
            ModConfig cfg,
            List<(string Key, StructuredTextComposition Comp)> target)
        {
            if (order?.rewards == null)
                return;

            Object? rewardObj = null;
            foreach (OrderReward reward in order.rewards)
            {
                if (reward is ObjectReward objReward && objReward.objectInstance != null)
                {
                    rewardObj = objReward.objectInstance;
                    break;
                }
            }

            if (rewardObj == null)
                return;

            ParsedItemData data = ItemRegistry.GetDataOrErrorItem(rewardObj.QualifiedItemId);
            if (data == null || data.IsErrorItem || string.IsNullOrWhiteSpace(data.DisplayName))
                return;

            if (!TryResolveItemPair(rewardObj, cfg, out BilingualNamePair? pair) || pair?.Secondary == null)
                return;

            string renderedPrimary = !string.IsNullOrWhiteSpace(pair.Primary) ? pair.Primary : data.DisplayName;
            StructuredTextComposition? comp = BuildSpecialOrderRewardComposition(
                renderedPrimary,
                pair.Secondary,
                maxWidth: 360f,
                MeasureCompositionWithDialogueFont,
                cfg.HideDuplicateNames,
                cfg.SecondaryFirst);

            if (comp == null)
                return;

            target.Add((data.DisplayName, comp));
            string vanillaParsed = Game1.parseText(data.DisplayName, Game1.dialogueFont, menuWidth - 128);
            if (!string.IsNullOrEmpty(vanillaParsed) && !string.Equals(vanillaParsed, data.DisplayName, StringComparison.Ordinal))
                target.Add((vanillaParsed, comp));
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }
}
