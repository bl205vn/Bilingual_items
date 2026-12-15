using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.GameData.Movies;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Hooks for <see cref="ShopMenu"/> sell-inventory hover, list-row anti-ellipsis/price-overlap,
/// and non-Item <see cref="ISalable"/> (<see cref="MovieConcession"/>) tooltips.
/// </summary>
public static class ShopMenuPatch
{
    private static readonly Regex LocalizedTokenRegex = new(
        @"\[LocalizedText\s+([^:]+):([^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly ConditionalWeakTable<ShopMenu, Item> TrackedShopSellItems = new();

    private static readonly AccessTools.FieldRef<ShopMenu, bool>? ShopIsStorageRef =
        TryCreateFieldRef<ShopMenu, bool>("_isStorageShop");
    private static readonly AccessTools.FieldRef<MovieConcession, ConcessionItemData>? ConcessionDataRef =
        TryCreateFieldRef<MovieConcession, ConcessionItemData>("Data");

    internal static bool IsShopStorageBound => ShopIsStorageRef != null;
    internal static bool IsConcessionDataBound => ConcessionDataRef != null;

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
        new("ShopMenu.performHoverAction", typeof(ShopMenu), nameof(ShopMenu.performHoverAction),
            new[] { typeof(int), typeof(int) },
            typeof(ShopMenuHoverPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false),

        new("ShopMenu.draw", typeof(ShopMenu), nameof(ShopMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(ShopMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    public static StructuredTextComposition? BuildShopSellHoverComposition(
        string? hoverText,
        string? itemDisplayName,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        string? overridePrimaryName = null)
    {
        if (string.IsNullOrWhiteSpace(hoverText) || string.IsNullOrWhiteSpace(itemDisplayName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string liveItem = itemDisplayName.Trim();
        if (liveItem == "???")
            return null;

        string primaryItem = !string.IsNullOrWhiteSpace(overridePrimaryName) ? overridePrimaryName.Trim() : liveItem;
        string secondary = secondaryName.Trim();
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primaryItem, secondary))
            return null;

        // ShopMenu sets hoverText = i2.DisplayName + " x" + i2.Stack (+ optional "\n\n" + desc + "\n")
        if (!hoverText.StartsWith(liveItem, StringComparison.Ordinal))
            return null;

        int firstLineEnd = hoverText.IndexOfAny(new[] { '\r', '\n' });
        string headerLine = firstLineEnd < 0 ? hoverText : hoverText[..firstLineEnd];
        string countSuffix = headerLine[liveItem.Length..];
        string renderedHeaderLine = string.Concat(primaryItem, countSuffix);
        string bodySuffix = firstLineEnd < 0 ? string.Empty : hoverText[firstLineEnd..];

        if (!secondaryFirst)
        {
            string fullText = string.Concat(renderedHeaderLine, "\n", secondary, bodySuffix);
            int line2Start = renderedHeaderLine.Length + 1;
            int suffixStart = line2Start + secondary.Length;

            var spans = new List<RoleSpan>(3)
            {
                new(0, renderedHeaderLine.Length, FontRole.Primary, IsSubordinate: false),
                new(line2Start, secondary.Length, FontRole.Secondary, IsSubordinate: true)
            };
            if (bodySuffix.Length > 0)
                spans.Add(new(suffixStart, bodySuffix.Length, FontRole.Primary, IsSubordinate: false));

            return new StructuredTextComposition(fullText, spans);
        }

        string line1 = string.Concat(secondary, countSuffix);
        string swappedText = string.Concat(line1, "\n", primaryItem, bodySuffix);
        var swappedSpans = new List<RoleSpan>(4);

        if (IsAllAscii(countSuffix))
        {
            swappedSpans.Add(new(0, line1.Length, FontRole.Secondary, IsSubordinate: false));
        }
        else
        {
            swappedSpans.Add(new(0, secondary.Length, FontRole.Secondary, IsSubordinate: false));
            swappedSpans.Add(new(secondary.Length, countSuffix.Length, FontRole.Primary, IsSubordinate: false));
        }

        int primStart = line1.Length + 1;
        swappedSpans.Add(new(primStart, primaryItem.Length, FontRole.Primary, IsSubordinate: true));
        if (bodySuffix.Length > 0)
            swappedSpans.Add(new(primStart + primaryItem.Length, bodySuffix.Length, FontRole.Primary, IsSubordinate: false));

        return new StructuredTextComposition(swappedText, swappedSpans)
        {
            SwapRoleProminence = true
        };
    }

    private static bool IsAllAscii(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] > 127)
                return false;
        }
        return true;
    }

    private static string? ResolveMovieConcessionSecondary(
        MovieConcession concession,
        IItemNameResolver resolver,
        ISourceCatalog catalog,
        SourceId secondarySource,
        bool fallbackToEn)
    {
        string? direct = resolver.ResolveById(concession.QualifiedItemId, secondarySource);
        if (!string.IsNullOrWhiteSpace(direct))
            return direct;

        ConcessionItemData? data = ConcessionDataRef?.Invoke(concession);
        string? token = data?.DisplayName;
        if (!string.IsNullOrWhiteSpace(token))
        {
            Match m = LocalizedTokenRegex.Match(token);
            if (m.Success)
            {
                string asset = m.Groups[1].Value.Trim().Replace('\\', '/');
                string key = m.Groups[2].Value.Trim();
                if (catalog.TryResolveString(secondarySource, asset, key, out string? resolved) &&
                    !string.IsNullOrWhiteSpace(resolved))
                {
                    return resolved;
                }

                if (fallbackToEn && !secondarySource.IsBaseOrEnglish &&
                    catalog.TryResolveString(SourceId.VanillaEnglish, asset, key, out string? enFallback) &&
                    !string.IsNullOrWhiteSpace(enFallback))
                {
                    return enFallback;
                }
            }
        }

        if ((secondarySource.IsBaseOrEnglish || fallbackToEn) && !string.IsNullOrWhiteSpace(concession.Name))
            return concession.Name;

        return null;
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

    public static class ShopMenuHoverPatch
    {
        public static void Postfix(ShopMenu __instance, int x, int y)
        {
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled())
                    return;

                bool isStorage = ShopIsStorageRef != null && ShopIsStorageRef(__instance);
                if (isStorage || __instance.heldItem != null || __instance.hoveredItem != null || __instance.inventory == null)
                {
                    TrackedShopSellItems.Remove(__instance);
                    return;
                }

                Item? hoveredSell = null;
                foreach (ClickableComponent c in __instance.inventory.inventory)
                {
                    if (c == null || !c.containsPoint(x, y))
                        continue;

                    Item? candidate = __instance.inventory.getItemFromClickableComponent(c);
                    if (candidate != null &&
                        (__instance.inventory.highlightMethod == null || __instance.inventory.highlightMethod(candidate)))
                    {
                        hoveredSell = candidate;
                    }
                    break;
                }

                if (hoveredSell != null)
                    TrackedShopSellItems.AddOrUpdate(__instance, hoveredSell);
                else
                    TrackedShopSellItems.Remove(__instance);
            }
            catch (Exception ex)
            {
                WarnOnce($"Phase3 ShopMenu.performHoverAction error: {ex.Message}");
            }
        }
    }

    public static class ShopMenuDrawPatch
    {
        public static void Prefix(ShopMenu __instance, out IDisposable? __state)
        {
            __state = null;
            IDisposable? rowInterceptScope = null;
            IDisposable? renderScope = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() || _resolver == null || _catalog == null)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null)
                    return;

                List<SpriteTextInterceptContext.InterceptEntry>? rowEntries = BuildShopRowInterceptions(__instance);
                if (rowEntries is { Count: > 0 })
                    rowInterceptScope = SpriteTextInterceptContext.BeginScope(rowEntries);

                if (cfg.ShowSecondaryInTooltip && !string.IsNullOrEmpty(__instance.hoverText))
                {
                    string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                    SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                    SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);

                    // Case 1: Non-Item ISalable (e.g. MovieConcession or mod ISalable) — the tooltip patch skips when actualItem == null
                    if (__instance.hoveredItem != null && __instance.hoveredItem is not Item)
                    {
                        string boldTitle = __instance.boldTitleText;
                        if (!string.IsNullOrWhiteSpace(boldTitle) && boldTitle.Trim() != "???")
                        {
                            string? primarySalable = __instance.hoveredItem is MovieConcession mcPrim
                                ? ResolveMovieConcessionSecondary(mcPrim, _resolver, _catalog, primarySource, fallbackToEn: false)
                                : _resolver.ResolveById(__instance.hoveredItem.QualifiedItemId, primarySource);
                            string? secondary = __instance.hoveredItem is MovieConcession concession
                                ? ResolveMovieConcessionSecondary(concession, _resolver, _catalog, secondarySource, cfg.FallbackToVanillaEnglish)
                                : _resolver.ResolveById(__instance.hoveredItem.QualifiedItemId, secondarySource);

                            if (string.IsNullOrWhiteSpace(secondary) && cfg.FallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
                                secondary = _resolver.ResolveById(__instance.hoveredItem.QualifiedItemId, SourceId.VanillaEnglish);

                            string effectiveTitle = !string.IsNullOrWhiteSpace(primarySalable) ? primarySalable : boldTitle;
                            if (!string.IsNullOrWhiteSpace(secondary) &&
                                (!cfg.HideDuplicateNames || !ItemNameResolver.AreEquivalentNames(effectiveTitle, secondary)))
                            {
                                float maxTitleW = TooltipPatch.ComputeMaxTooltipTitleWidth(null);
                                StructuredTextComposition? titleComp = TooltipPatch.BuildTooltipComposition(
                                    boldTitle,
                                    secondary,
                                    cfg.SecondaryFirst,
                                    cfg.HideDuplicateNames,
                                    overridePrimaryName: primarySalable,
                                    maxTitleWidth: maxTitleW);

                                if (titleComp != null)
                                {
                                    renderScope = BilingualRenderScope.Begin();
                                    BilingualRenderScope.RegisterScopedSubstitution(boldTitle, titleComp);
                                }
                            }
                        }
                    }
                    else
                    {
                        // Case 2: Player inventory sell hover in non-storage ShopMenu (hoveredItem == null, hoverText = DisplayName + " xN")
                        bool isStorage = ShopIsStorageRef != null && ShopIsStorageRef(__instance);
                        if (!isStorage && __instance.hoveredItem == null &&
                            TrackedShopSellItems.TryGetValue(__instance, out Item? sellItem))
                        {
                            BilingualNamePair pair = _resolver.Resolve(sellItem, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);
                            StructuredTextComposition? sellComp = BuildShopSellHoverComposition(
                                __instance.hoverText,
                                sellItem.DisplayName,
                                pair.Secondary,
                                cfg.SecondaryFirst,
                                cfg.HideDuplicateNames,
                                pair.Primary);

                            if (sellComp != null)
                            {
                                renderScope = BilingualRenderScope.Begin();
                                BilingualRenderScope.RegisterScopedSubstitution(__instance.hoverText, sellComp);
                            }
                        }
                    }
                }

                if (renderScope == null && rowInterceptScope != null)
                    renderScope = BilingualRenderScope.Begin();

                if (renderScope != null || rowInterceptScope != null)
                    __state = new CombinedScope(renderScope, rowInterceptScope);
            }
            catch (Exception ex)
            {
                rowInterceptScope?.Dispose();
                renderScope?.Dispose();
                __state = null;
                WarnOnce($"Phase3 ShopMenu.draw error: {ex.Message}");
            }
        }

        private static List<SpriteTextInterceptContext.InterceptEntry>? BuildShopRowInterceptions(ShopMenu shop)
        {
            if (shop.forSale == null || shop.forSaleButtons == null || shop.itemPriceAndStock == null ||
                shop.forSale.Count == 0 || shop.forSaleButtons.Count == 0)
            {
                return null;
            }

            List<SpriteTextInterceptContext.InterceptEntry>? entries = null;

            for (int i = 0; i < shop.forSaleButtons.Count; i++)
            {
                int itemIndex = shop.currentItemIndex + i;
                if (itemIndex < 0 || itemIndex >= shop.forSale.Count)
                    continue;

                ISalable item = shop.forSale[itemIndex];
                if (item == null || !shop.itemPriceAndStock.TryGetValue(item, out ItemStockInformation? stock) || stock == null)
                    continue;

                ClickableComponent btn = shop.forSaleButtons[i];
                string fullDisplayName = item.Stack > 1 ? $"{item.DisplayName} x{item.Stack}" : item.DisplayName;
                if (string.IsNullOrWhiteSpace(fullDisplayName))
                    continue;

                bool hasIcon = item.ShouldDrawIcon();
                string formattedDisplayName = fullDisplayName;
                if (hasIcon)
                {
                    bool hasPrice = stock.Price > 0;
                    int vanillaThreshold = shop.width - (hasPrice ? (150 + SpriteText.getWidthOfString(stock.Price + " ")) : 100);
                    int charLimit = hasPrice ? 27 : 37;
                    if (SpriteText.getWidthOfString(formattedDisplayName) > vanillaThreshold && formattedDisplayName.Length > charLimit)
                        formattedDisplayName = formattedDisplayName[..charLimit] + "...";
                }

                int right = btn.bounds.Right;
                int rightLimitX = right - 24;
                if (stock.Price > 0)
                {
                    int priceWidth = SpriteText.getWidthOfString(stock.Price + " ");
                    rightLimitX = Math.Min(rightLimitX, right - priceWidth - 72);
                    right -= priceWidth + 96;
                }

                if (stock.TradeItem != null)
                {
                    int requiredCount = stock.TradeItemCount ?? 5;
                    float countWidth = SpriteText.getWidthOfString("x" + requiredCount);
                    rightLimitX = Math.Min(rightLimitX, (int)(right - 88 - countWidth) - 10);
                }

                int textX = btn.bounds.X + (hasIcon ? 104 : 40);
                int textY = btn.bounds.Y + 28;
                float maxRowWidth = Math.Max(80f, rightLimitX - textX);

                bool vanillaTruncated = !string.Equals(formattedDisplayName, fullDisplayName, StringComparison.Ordinal);
                bool overflowsRightContent = SpriteText.getWidthOfString(fullDisplayName) > maxRowWidth;
                if (!vanillaTruncated && !overflowsRightContent)
                    continue;

                entries ??= new List<SpriteTextInterceptContext.InterceptEntry>(shop.forSaleButtons.Count);
                Rectangle capturedBounds = btn.bounds;
                string capturedFull = fullDisplayName;
                entries.Add(new SpriteTextInterceptContext.InterceptEntry(
                    formattedDisplayName,
                    PrefixMatch: false,
                    textX,
                    textY,
                    IgnoreCoordinates: false,
                    (b, _, drawX, _, alpha, layerDepth, color, _) =>
                        DrawShopRowFullPrimaryName(b, capturedFull, drawX, capturedBounds, maxRowWidth, alpha, layerDepth, color)));
            }

            return entries;
        }

        private static bool DrawShopRowFullPrimaryName(
            SpriteBatch b,
            string fullName,
            int drawX,
            Rectangle rowBounds,
            float maxWidth,
            float alpha,
            float layerDepth,
            Color? color)
        {
            SpriteFont? dialogueFont = Game1.dialogueFont;
            SpriteFont? smallFont = Game1.smallFont ?? dialogueFont;
            if (dialogueFont == null || smallFont == null)
                return false;

            float[] singleScales = { 1.0f, 0.90f, 0.82f, 0.76f };
            for (int si = 0; si < singleScales.Length; si++)
            {
                float sc = singleScales[si];
                Vector2 sz = MeasureStyledText(dialogueFont, fullName) * sc;
                if (sz.X <= maxWidth)
                {
                    float y = MathF.Round(rowBounds.Center.Y - (sz.Y * 0.5f));
                    SpriteTextInterceptContext.DrawSpriteFontWithSpriteTextStyle(
                        b, dialogueFont, fullName, new Vector2(drawX, y), color, alpha, sc, layerDepth);
                    return true;
                }
            }

            // Wrap onto 2+ lines using SmallFont cleanly centered inside rowBounds without "..." or price overlap.
            float wrapScale = 1.0f;
            IReadOnlyList<string> lines = TextLayoutWrapHelper.WrapPlainSegment(
                fullName,
                maxWidth,
                s => MeasureStyledText(smallFont, s).X * wrapScale);

            if (lines.Count > 2)
            {
                wrapScale = 0.88f;
                lines = TextLayoutWrapHelper.WrapPlainSegment(
                    fullName,
                    maxWidth,
                    s => MeasureStyledText(smallFont, s).X * wrapScale);
            }

            float lineStep = MathF.Max(18f, (smallFont.LineSpacing - 4f) * wrapScale);
            float totalH = lines.Count * lineStep;
            float startY = MathF.Round(rowBounds.Center.Y - (totalH * 0.5f));
            for (int li = 0; li < lines.Count; li++)
            {
                SpriteTextInterceptContext.DrawSpriteFontWithSpriteTextStyle(
                    b, smallFont, lines[li], new Vector2(drawX, startY + li * lineStep), color, alpha, wrapScale, layerDepth);
            }

            return true;
        }

        private static Vector2 MeasureStyledText(SpriteFont font, string text)
        {
            if (BilingualFontRenderer.TryMeasureString(font, text, out Vector2 measured))
                return measured;
            return font.MeasureString(text);
        }

        private sealed class CombinedScope : IDisposable
        {
            private IDisposable? _first;
            private IDisposable? _second;

            public CombinedScope(IDisposable? first, IDisposable? second)
            {
                _first = first;
                _second = second;
            }

            public void Dispose()
            {
                Interlocked.Exchange(ref _second, null)?.Dispose();
                Interlocked.Exchange(ref _first, null)?.Dispose();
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
