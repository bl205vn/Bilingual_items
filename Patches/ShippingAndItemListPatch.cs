using System.Text;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Direct item row label hooks for <see cref="ShippingMenu"/> and <see cref="ItemListMenu"/>.
/// Shares the <c>ShowExtraItemSurfaces</c> config toggle without mutating game/save state (LOCK-02).
/// </summary>
public static class ShippingAndItemListPatch
{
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

    internal static bool AreShippingFieldsBound =>
        ShippingIntroTimerRef != null && ShippingOutroRef != null &&
        ShippingCategoryItemsRef != null && ShippingSingleValuesRef != null && ShippingItemValuesRef != null;
    internal static bool AreItemListFieldsBound => ItemListItemsRef != null && ItemListCurrentTabRef != null;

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

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("ShippingMenu.draw", typeof(ShippingMenu), nameof(ShippingMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(ShippingMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("ItemListMenu.draw", typeof(ItemListMenu), nameof(ItemListMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(ItemListMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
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

    private static Vector2 MeasureCompositionWithDialogueFont(StructuredTextComposition comp) =>
        CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, comp, 12f);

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
                                SpriteTextInterceptContext.DrawCompositionAt(b, Game1.dialogueFont, comp, new Vector2(drawX, drawY), color, alpha, layerDepth);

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
                                    SpriteTextInterceptContext.DrawCompositionAt(b, Game1.dialogueFont, comp, new Vector2(drawX, drawY), color, alpha, layerDepth);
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
}
