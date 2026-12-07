using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Buildings;
using StardewValley.GameData.Movies;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Menus;
using StardewValley.Tools;

namespace BilingualItems.Patches;

/// <summary>
/// Item hover and popup hooks:
/// ShopMenu sell-inventory hover, list-row anti-ellipsis/price-overlap, non-Item ISalable (MovieConcession) tooltips,
/// FishingRod fish-caught popup, MasteryTrackerMenu reward titles, and PondQueryMenu Fish Pond title &amp; fetch-request text.
/// </summary>
public static class ItemHoverPatches
{
    private const int MaxMemoEntries = 256;
    private static readonly float[] MasteryShrinkSteps = { 1f, 0.84f, 0.76f, 0.68f };
    private static readonly Regex LocalizedTokenRegex = new(
        @"\[LocalizedText\s+([^:]+):([^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Dictionary<string, string> MasteryRewardIdMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["(W)66"] = "(W)66",
        ["Statue Of Blessings"] = "(BC)StatueOfBlessings",
        ["Statue Of The Dwarf King"] = "(BC)StatueOfTheDwarfKing",
        ["Heavy Furnace"] = "(BC)HeavyFurnace",
        ["(T)AdvancedIridiumRod"] = "(T)AdvancedIridiumRod",
        ["Challenge Bait"] = "(O)ChallengeBait",
        ["Mystic Tree Seed"] = "(O)MysticTreeSeed",
        ["Treasure Totem"] = "(O)TreasureTotem",
        ["Anvil"] = "(BC)Anvil",
        ["Mini-Forge"] = "(BC)MiniForge"
    };

    private static readonly ConditionalWeakTable<ShopMenu, Item> TrackedShopSellItems = new();

    private static readonly AccessTools.FieldRef<ShopMenu, bool>? ShopIsStorageRef =
        TryCreateFieldRef<ShopMenu, bool>("_isStorageShop");
    private static readonly AccessTools.FieldRef<MovieConcession, ConcessionItemData>? ConcessionDataRef =
        TryCreateFieldRef<MovieConcession, ConcessionItemData>("Data");
    private static readonly AccessTools.FieldRef<MasteryTrackerMenu, int>? MasteryWhichRef =
        TryCreateFieldRef<MasteryTrackerMenu, int>("which");
    private static readonly AccessTools.FieldRef<MasteryTrackerMenu, List<ClickableTextureComponent>>? MasteryRewardsRef =
        TryCreateFieldRef<MasteryTrackerMenu, List<ClickableTextureComponent>>("rewards");
    private static readonly AccessTools.FieldRef<PondQueryMenu, FishPond?>? PondRef =
        TryCreateFieldRef<PondQueryMenu, FishPond?>("_pond");
    private static readonly AccessTools.FieldRef<PondQueryMenu, StardewValley.Object?>? PondFishItemRef =
        TryCreateFieldRef<PondQueryMenu, StardewValley.Object?>("_fishItem");
    private static readonly AccessTools.FieldRef<PondQueryMenu, string?>? PondStatusTextRef =
        TryCreateFieldRef<PondQueryMenu, string?>("_statusText");

    internal static bool IsShopStorageBound => ShopIsStorageRef != null;
    internal static bool IsConcessionDataBound => ConcessionDataRef != null;
    internal static bool AreMasteryFieldsBound => MasteryWhichRef != null && MasteryRewardsRef != null;
    internal static bool ArePondFieldsBound => PondRef != null && PondFishItemRef != null && PondStatusTextRef != null;

    private readonly record struct MasteryMemoKey(
        int WhichSkill,
        int MaxWidthRounded,
        string SecondaryLang,
        bool SecondaryFirst,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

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

    private readonly record struct FishPopupMemoKey(
        string QualifiedItemId,
        string PrimaryName,
        string SecondaryLang,
        bool SecondaryFirst,
        bool FallbackToEn,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

    private static readonly BoundedLruCache<MasteryMemoKey, List<(string VanillaKey, StructuredTextComposition Comp)>> MasteryCache = new(MaxMemoEntries);
    private static readonly BoundedLruCache<PondMemoKey, PondCachedSubstitutions> PondCache = new(MaxMemoEntries);
    private static readonly BoundedLruCache<FishPopupMemoKey, StructuredTextComposition?> FishPopupCache = new(MaxMemoEntries);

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
        MasteryCache.Clear();
        PondCache.Clear();
        FishPopupCache.Clear();
    }

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("ShopMenu.performHoverAction", typeof(ShopMenu), nameof(ShopMenu.performHoverAction),
            new[] { typeof(int), typeof(int) },
            typeof(ShopMenuHoverPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false),

        new("ShopMenu.draw", typeof(ShopMenu), nameof(ShopMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(ShopMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("FishingRod.draw", typeof(FishingRod), nameof(FishingRod.draw),
            new[] { typeof(SpriteBatch) },
            typeof(FishingRodDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("MasteryTrackerMenu.draw", typeof(MasteryTrackerMenu), nameof(MasteryTrackerMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(MasteryTrackerMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("PondQueryMenu.draw", typeof(PondQueryMenu), nameof(PondQueryMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(PondQueryMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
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

    public static string? TryResolveMasteryRewardItemId(string? hoverText)
    {
        if (string.IsNullOrWhiteSpace(hoverText))
            return null;

        string trimmed = hoverText.Trim();
        if (MasteryRewardIdMap.TryGetValue(trimmed, out string? mapped))
            return mapped;

        if (trimmed.StartsWith("(", StringComparison.Ordinal) && trimmed.IndexOf(')') > 1)
            return trimmed;

        return null;
    }

    public static StructuredTextComposition? BuildMasteryRewardTitleComposition(
        string? primaryName,
        string? secondaryName,
        bool hideDuplicates,
        float maxWidth,
        Func<StructuredTextComposition, Vector2>? measureComposition = null,
        bool secondaryFirst = false)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = primaryName.Trim();
        if (primary == "???")
            return null;

        string secondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, Vector2> measureFn =
            measureComposition ?? (static c => new Vector2(c.FullText.Length * 12f, 32f));

        // Step A: Full 1-line compact "Main (Sub)", trying gentle subordinate scale-to-fit before wrapping/truncation.
        StructuredTextComposition fullCompact = StructuredTextComposition.CreateCompact(string.Empty, primary, secondary, secondaryFirst);
        // Vanilla draws the reward description 48px below the title origin.
        bool Fits(StructuredTextComposition title)
        {
            Vector2 size = measureFn(title);
            return size.X <= maxWidth && size.Y + title.DrawOffsetY <= 48f;
        }
        for (int i = 0; i < MasteryShrinkSteps.Length; i++)
        {
            var shrunk = new StructuredTextComposition(fullCompact.FullText, fullCompact.Spans)
            {
                PrimaryScaleFactor = secondaryFirst ? MasteryShrinkSteps[i] : 1f,
                SecondaryScaleFactor = secondaryFirst ? 1f : MasteryShrinkSteps[i],
                SwapRoleProminence = secondaryFirst,
                IsInlineSubordinate = true,
                MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
            };
            if (Fits(shrunk))
                return shrunk;
        }

        // Step B: Compact 2-line without parentheses anchored cleanly above c.label (Y + 48).
        StructuredTextComposition baseTwoLine = StructuredTextComposition.CreateTwoLine(primary, secondary, secondaryFirst);

        (float PromScale, float SubScale, float OffsetY, float Pad)[] twoLineRungs =
        {
            (1.00f, 0.70f, -14f, 2f),
            (0.86f, 0.66f, -10f, 2f),
            (0.76f, 0.62f, -10f, 2f)
        };

        for (int i = 0; i < twoLineRungs.Length; i++)
        {
            var rung = twoLineRungs[i];
            var twoLine = new StructuredTextComposition(baseTwoLine.FullText, baseTwoLine.Spans)
            {
                DrawOffsetY = rung.OffsetY,
                InterLinePadOverride = rung.Pad,
                UseTightOpticalStack = true,
                CenterLinesHorizontally = true,
                PrimaryScaleFactor = secondaryFirst ? rung.SubScale : rung.PromScale,
                SecondaryScaleFactor = secondaryFirst ? rung.PromScale : rung.SubScale,
                SwapRoleProminence = secondaryFirst
            };
            if (Fits(twoLine))
                return twoLine;
        }

        // Step C: Anti-ellipsis UAX #14/#29 wrapped 2+ line title cleanly centered above c.label.
        var floorRung = twoLineRungs[^1];
        var floorTwoLine = new StructuredTextComposition(baseTwoLine.FullText, baseTwoLine.Spans)
        {
            DrawOffsetY = floorRung.OffsetY,
            InterLinePadOverride = floorRung.Pad,
            UseTightOpticalStack = true,
            CenterLinesHorizontally = true,
            PrimaryScaleFactor = secondaryFirst ? floorRung.SubScale : floorRung.PromScale,
            SecondaryScaleFactor = secondaryFirst ? floorRung.PromScale : floorRung.SubScale,
            SwapRoleProminence = secondaryFirst
        };
        StructuredTextComposition wrapped = CompositionLayout.WrapTwoRoleCompositionToWidth(floorTwoLine, maxWidth, measureFn);
        return Fits(wrapped) ? wrapped : null;
    }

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

    public static class FishingRodDrawPatch
    {
        public static void Prefix(FishingRod __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || !__instance.fishCaught || __instance.whichFish == null ||
                    __instance.whichFish.TypeIdentifier != "(O)" ||
                    _isEnabled == null || !_isEnabled() || _resolver == null || _catalog == null)
                {
                    return;
                }

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip)
                    return;

                ParsedItemData data = __instance.whichFish.GetParsedOrErrorData();
                if (data == null || data.IsErrorItem || string.IsNullOrWhiteSpace(data.DisplayName))
                    return;

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                string renderedPrimary = _resolver.ResolveById(data.QualifiedItemId, primarySource) ?? data.DisplayName;
                int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                var memoKey = new FishPopupMemoKey(
                    data.QualifiedItemId,
                    renderedPrimary,
                    cfg.SecondaryLanguage ?? string.Empty,
                    cfg.SecondaryFirst,
                    cfg.FallbackToVanillaEnglish,
                    cfg.HideDuplicateNames,
                    (int)cfg.SecondaryFontSize,
                    fontGen);

                if (!FishPopupCache.TryGetValue(memoKey, out StructuredTextComposition? comp))
                {
                    SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
                    string? secondary = _resolver.ResolveById(data.QualifiedItemId, secondarySource);
                    if (string.IsNullOrWhiteSpace(secondary) && cfg.FallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
                        secondary = _resolver.ResolveById(data.QualifiedItemId, SourceId.VanillaEnglish);

                    comp = FishingCatchLayout.BuildFishPopupComposition(
                        renderedPrimary,
                        secondary,
                        cfg.SecondaryFirst,
                        cfg.HideDuplicateNames,
                        FishingCatchLayout.FishPopupMaxWidth,
                        static c => CompositionLayout.MeasureCompositionInkBounds(Game1.smallFont, c, 10f));

                    FishPopupCache.Set(memoKey, comp);
                }

                if (comp == null)
                    return;

                __state = BilingualRenderScope.Begin();
                BilingualRenderScope.RegisterScopedSubstitution(data.DisplayName, comp);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase3 FishingRod.draw error: {ex.Message}");
            }
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    public static int ComputeMasteryTitleMaxWidth(int menuWidth) =>
        (int)Math.Max(120f, menuWidth - 200f);

    public static class MasteryTrackerMenuDrawPatch
    {
        public static void Prefix(MasteryTrackerMenu __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() || _resolver == null || _catalog == null)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || MasteryWhichRef == null || MasteryRewardsRef == null)
                    return;

                int which = MasteryWhichRef(__instance);
                if (which == -1)
                    return;

                List<ClickableTextureComponent>? rewards = MasteryRewardsRef(__instance);
                if (rewards == null || rewards.Count == 0)
                    return;

                int maxWidthInt = ComputeMasteryTitleMaxWidth(__instance.width);
                int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                var memoKey = new MasteryMemoKey(
                    which,
                    maxWidthInt,
                    cfg.SecondaryLanguage ?? string.Empty,
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    (int)cfg.SecondaryFontSize,
                    fontGen);

                if (!MasteryCache.TryGetValue(memoKey, out List<(string VanillaKey, StructuredTextComposition Comp)>? entries))
                {
                    entries = BuildMasteryEntries(rewards, maxWidthInt, cfg);
                    MasteryCache.Set(memoKey, entries);
                }

                if (entries.Count == 0)
                    return;

                __state = BilingualRenderScope.Begin();
                for (int i = 0; i < entries.Count; i++)
                    BilingualRenderScope.RegisterScopedSubstitution(entries[i].VanillaKey, entries[i].Comp);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase3 MasteryTrackerMenu.draw error: {ex.Message}");
            }
        }

        private static List<(string VanillaKey, StructuredTextComposition Comp)> BuildMasteryEntries(
            List<ClickableTextureComponent> rewards,
            float maxWidth,
            ModConfig cfg)
        {
            var list = new List<(string VanillaKey, StructuredTextComposition Comp)>();
            string liveLocale = _getLiveLocale?.Invoke() ?? "en";
            SourceId primarySource = _catalog!.ResolvePrimarySource("auto", liveLocale);
            SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);

            for (int i = 0; i < rewards.Count; i++)
            {
                ClickableTextureComponent c = rewards[i];
                if (c == null || string.IsNullOrWhiteSpace(c.name))
                    continue;

                string? itemId = TryResolveMasteryRewardItemId(c.hoverText);
                if (string.IsNullOrWhiteSpace(itemId))
                    continue;

                string renderedPrimary = _resolver!.ResolveById(itemId, primarySource) ?? c.name;
                string? secondary = _resolver.ResolveById(itemId, secondarySource);
                if (string.IsNullOrWhiteSpace(secondary) && cfg.FallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
                    secondary = _resolver.ResolveById(itemId, SourceId.VanillaEnglish);

                StructuredTextComposition? comp = BuildMasteryRewardTitleComposition(
                    renderedPrimary,
                    secondary,
                    cfg.HideDuplicateNames,
                    maxWidth,
                    static compArg => CompositionLayout.MeasureCompositionVisualSize(Game1.dialogueFont, compArg, 12f),
                    cfg.SecondaryFirst);

                if (comp != null)
                    list.Add((c.name, comp));
            }

            return list;
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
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
