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
/// Phase 3 Harmony patches covering the remaining high-visibility Stardew Valley 1.6.15 item UIs:
/// ShopMenu sell-inventory hover, list-row anti-ellipsis/price-overlap, non-Item ISalable (MovieConcession) tooltips,
/// FishingRod fish-caught popup, MasteryTrackerMenu reward titles, and PondQueryMenu Fish Pond title &amp; fetch-request text.
/// </summary>
public static class Phase3_AdditionalItemSurfacesPatch
{
    public const float FishPopupMaxWidth = 268f;
    public const float FishPopupMaxInkHeight = 46f;
    private const float FishPopupTargetCenterY = 21f;
    private const int MaxMemoEntries = 256;
    private static readonly float[] MasteryShrinkSteps = { 1f, 0.84f, 0.76f, 0.68f };
    private static readonly (float PromScale, float SubScale)[] FishOneLineRungs =
    {
        (1.00f, 1.00f),
        (0.94f, 0.90f),
        (0.88f, 0.84f)
    };
    private static readonly (float PromScale, float SubScale, float InterLinePad)[] FishTwoLineLadder =
    {
        (0.90f, 0.78f, 2f),
        (0.84f, 0.74f, 2f),
        (0.78f, 0.70f, 2f),
        (0.72f, 0.65f, 2f),
        (0.66f, 0.60f, 2f),
        (0.62f, 0.58f, 2f)
    };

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
        bool hideDuplicates)
    {
        if (string.IsNullOrWhiteSpace(hoverText) || string.IsNullOrWhiteSpace(itemDisplayName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primaryItem = itemDisplayName.Trim();
        if (primaryItem == "???")
            return null;

        string secondary = secondaryName.Trim();
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primaryItem, secondary))
            return null;

        // ShopMenu sets hoverText = i2.DisplayName + " x" + i2.Stack (+ optional "\n\n" + desc + "\n")
        if (!hoverText.StartsWith(primaryItem, StringComparison.Ordinal))
            return null;

        int firstLineEnd = hoverText.IndexOfAny(new[] { '\r', '\n' });
        string headerLine = firstLineEnd < 0 ? hoverText : hoverText[..firstLineEnd];
        string bodySuffix = firstLineEnd < 0 ? string.Empty : hoverText[firstLineEnd..];

        if (!secondaryFirst)
        {
            string fullText = string.Concat(headerLine, "\n", secondary, bodySuffix);
            int line2Start = headerLine.Length + 1;
            int suffixStart = line2Start + secondary.Length;

            var spans = new List<RoleSpan>(3)
            {
                new(0, headerLine.Length, FontRole.Primary, IsSubordinate: false),
                new(line2Start, secondary.Length, FontRole.Secondary, IsSubordinate: true)
            };
            if (bodySuffix.Length > 0)
                spans.Add(new(suffixStart, bodySuffix.Length, FontRole.Primary, IsSubordinate: false));

            return new StructuredTextComposition(fullText, spans);
        }

        string countSuffix = headerLine[primaryItem.Length..];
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

    public static StructuredTextComposition? BuildFishPopupComposition(
        string? primaryName,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        float maxWidth,
        Func<StructuredTextComposition, float>? measureWidth = null)
    {
        Func<StructuredTextComposition, float> widthFn = measureWidth ?? (static c => c.FullText.Split('\n').Max(l => l.Length * 10f));
        return BuildFishPopupComposition(
            primaryName,
            secondaryName,
            secondaryFirst,
            hideDuplicates,
            maxWidth,
            c =>
            {
                float w = widthFn(c);
                string[] lines = c.FullText.Split('\n');
                float maxScale = Math.Max(c.PrimaryScaleFactor, c.SecondaryScaleFactor);
                if (lines.Length <= 1)
                    return (w, 2f, 2f + 22f * maxScale);
                float h = (22f * c.PrimaryScaleFactor) + (c.InterLinePadOverride ?? 1f) + (22f * c.SecondaryScaleFactor);
                return (w, 2f, 2f + h);
            });
    }

    public static StructuredTextComposition? BuildFishPopupComposition(
        string? primaryName,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        float maxWidth,
        Func<StructuredTextComposition, (float Width, float VisualTop, float VisualBottom)>? measureInkBounds)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = primaryName.Trim().Normalize(NormalizationForm.FormC);
        if (primary == "???")
            return null;

        string secondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, (float Width, float VisualTop, float VisualBottom)> measureFn =
            measureInkBounds ?? (static c =>
            {
                string[] lines = c.FullText.Split('\n');
                float maxW = 0f;
                int offset = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    float w = 0f;
                    for (int ci = 0; ci < lines[i].Length; ci++)
                    {
                        float sc = c.GetRoleAt(offset + ci) == FontRole.Secondary ? c.SecondaryScaleFactor : c.PrimaryScaleFactor;
                        w += 10f * sc;
                    }
                    if (w > maxW) maxW = w;
                    offset += lines[i].Length + 1;
                }
                float h = lines.Length > 1
                    ? (22f * c.PrimaryScaleFactor) + (c.InterLinePadOverride ?? 1f) + (22f * c.SecondaryScaleFactor)
                    : 22f * Math.Max(c.PrimaryScaleFactor, c.SecondaryScaleFactor);
                return (maxW, 2f, 2f + h);
            });

        // Stage 1: Prefer clean 1-line "Main (Sub)" for short names.
        StructuredTextComposition compactBase = StructuredTextComposition.CreateCompact(string.Empty, primary, secondary, secondaryFirst);
        for (int i = 0; i < FishOneLineRungs.Length; i++)
        {
            (float promScale, float subScale) = FishOneLineRungs[i];
            float pScale = secondaryFirst ? subScale : promScale;
            float sScale = secondaryFirst ? promScale : subScale;
            var candidate = new StructuredTextComposition(compactBase.FullText, compactBase.Spans)
            {
                PrimaryScaleFactor = pScale,
                SecondaryScaleFactor = sScale,
                IsInlineSubordinate = true,
                HonorSecondaryFontSizeOnSmallSurface = true,
                MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier,
                SwapRoleProminence = secondaryFirst
            };
            (float w, float vTop, float vBot) = measureFn(candidate);
            float inkH = MathF.Max(0f, vBot - vTop);
            if (w <= maxWidth && inkH <= FishPopupMaxInkHeight)
            {
                float centeredOffsetY = Math.Clamp(MathF.Round(FishPopupTargetCenterY - ((vTop + vBot) * 0.5f)), -6f, 6f);
                return new StructuredTextComposition(compactBase.FullText, compactBase.Spans)
                {
                    PrimaryScaleFactor = pScale,
                    SecondaryScaleFactor = sScale,
                    DrawOffsetY = centeredOffsetY,
                    SwapRoleProminence = secondaryFirst,
                    IsInlineSubordinate = true,
                    HonorSecondaryFontSizeOnSmallSurface = true,
                    MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
                };
            }
        }

        // Stage 2: Hybrid 2-line scale-down ladder inside 268 x 46px box without "..." truncation.
        for (int i = 0; i < FishTwoLineLadder.Length; i++)
        {
            (float promScale, float subScale, float pad) = FishTwoLineLadder[i];
            StructuredTextComposition twoLine = CreateFishTwoLine(primary, secondary, secondaryFirst, promScale, subScale, 0f, pad);
            (float w, float vTop, float vBot) = measureFn(twoLine);
            float inkH = MathF.Max(0f, vBot - vTop);
            if (w <= maxWidth && inkH <= FishPopupMaxInkHeight)
            {
                float centeredOffsetY = Math.Clamp(MathF.Round(FishPopupTargetCenterY - ((vTop + vBot) * 0.5f)), -8f, 3f);
                if (vBot + centeredOffsetY > 48f)
                    centeredOffsetY -= (vBot + centeredOffsetY) - 48f;
                return CreateFishTwoLine(primary, secondary, secondaryFirst, promScale, subScale, centeredOffsetY, pad);
            }
        }

        // Stage 3: Anti-ellipsis UAX #14/#29 line wrapping when even the lowest scale rung overflows width.
        var floorRung = FishTwoLineLadder[^1];
        StructuredTextComposition floorBase = CreateFishTwoLine(
            primary, secondary, secondaryFirst, floorRung.PromScale, floorRung.SubScale, 0f, floorRung.InterLinePad);
        StructuredTextComposition wrapped = PipelineC_CraftingRecipePatch.WrapTwoRoleCompositionToWidth(
            floorBase,
            maxWidth,
            c => new Vector2(measureFn(c).Width, 24f));
        (float wrapWidth, float wrapTop, float wrapBot) = measureFn(wrapped);
        if (wrapWidth > maxWidth || wrapBot - wrapTop > FishPopupMaxInkHeight)
            return null;
        float wrapOffsetY = Math.Clamp(MathF.Round(FishPopupTargetCenterY - ((wrapTop + wrapBot) * 0.5f)), -16f, 2f);
        if (wrapBot + wrapOffsetY > 48f)
            wrapOffsetY = Math.Max(-24f, wrapOffsetY - ((wrapBot + wrapOffsetY) - 48f));
        return new StructuredTextComposition(wrapped.FullText, wrapped.Spans)
        {
            DrawOffsetY = wrapOffsetY,
            InterLinePadOverride = floorRung.InterLinePad,
            PrimaryScaleFactor = floorBase.PrimaryScaleFactor,
            SecondaryScaleFactor = floorBase.SecondaryScaleFactor,
            UseTightOpticalStack = true,
            SwapRoleProminence = secondaryFirst,
            HonorSecondaryFontSizeOnSmallSurface = true,
            MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
        };
    }

    private static StructuredTextComposition CreateFishTwoLine(
        string primary,
        string secondary,
        bool secondaryFirst,
        float prominentScale,
        float subordinateScale,
        float drawOffsetY,
        float interLinePad)
    {
        StructuredTextComposition baseComp = secondaryFirst
            ? StructuredTextComposition.CreateTwoLine(secondary, FontRole.Secondary, primary, FontRole.Primary)
            : StructuredTextComposition.CreateTwoLine(primary, FontRole.Primary, secondary, FontRole.Secondary);

        return new StructuredTextComposition(baseComp.FullText, baseComp.Spans)
        {
            DrawOffsetY = drawOffsetY,
            InterLinePadOverride = interLinePad,
            PrimaryScaleFactor = secondaryFirst ? subordinateScale : prominentScale,
            SecondaryScaleFactor = secondaryFirst ? prominentScale : subordinateScale,
            UseTightOpticalStack = true,
            SwapRoleProminence = secondaryFirst,
            HonorSecondaryFontSizeOnSmallSurface = true,
            MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
        };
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
        StructuredTextComposition baseTwoLine = secondaryFirst
            ? StructuredTextComposition.CreateTwoLine(secondary, FontRole.Secondary, primary, FontRole.Primary)
            : StructuredTextComposition.CreateTwoLine(primary, FontRole.Primary, secondary, FontRole.Secondary);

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
            PrimaryScaleFactor = secondaryFirst ? floorRung.SubScale : floorRung.PromScale,
            SecondaryScaleFactor = secondaryFirst ? floorRung.PromScale : floorRung.SubScale,
            SwapRoleProminence = secondaryFirst
        };
        StructuredTextComposition wrapped = PipelineC_CraftingRecipePatch.WrapTwoRoleCompositionToWidth(floorTwoLine, maxWidth, measureFn);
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

        return Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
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
        StructuredTextComposition? comp = Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            displayedStatusText,
            candidates,
            hideDuplicates,
            secondaryFirst);

        if (comp == null)
            return null;

        return Optional_QuestLogObjectivePatch.WrapQuestObjectiveComposition(comp, maxWidth, measureLineWidth);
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

                    // Case 1: Non-Item ISalable (e.g. MovieConcession or mod ISalable) — Pipeline A skips when actualItem == null
                    if (__instance.hoveredItem != null && __instance.hoveredItem is not Item)
                    {
                        string boldTitle = __instance.boldTitleText;
                        if (!string.IsNullOrWhiteSpace(boldTitle) && boldTitle.Trim() != "???")
                        {
                            string? secondary = __instance.hoveredItem is MovieConcession concession
                                ? ResolveMovieConcessionSecondary(concession, _resolver, _catalog, secondarySource, cfg.FallbackToVanillaEnglish)
                                : _resolver.ResolveById(__instance.hoveredItem.QualifiedItemId, secondarySource);

                            if (string.IsNullOrWhiteSpace(secondary) && cfg.FallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
                                secondary = _resolver.ResolveById(__instance.hoveredItem.QualifiedItemId, SourceId.VanillaEnglish);

                            if (!string.IsNullOrWhiteSpace(secondary) &&
                                (!cfg.HideDuplicateNames || !ItemNameResolver.AreEquivalentNames(boldTitle, secondary)))
                            {
                                float maxTitleW = PipelineA_TooltipPatch.ComputeMaxTooltipTitleWidth(null);
                                StructuredTextComposition? titleComp = PipelineA_TooltipPatch.BuildTooltipComposition(
                                    boldTitle,
                                    secondary,
                                    cfg.SecondaryFirst,
                                    cfg.HideDuplicateNames,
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
                                cfg.HideDuplicateNames);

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

                int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                var memoKey = new FishPopupMemoKey(
                    data.QualifiedItemId,
                    data.DisplayName,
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

                    comp = BuildFishPopupComposition(
                        data.DisplayName,
                        secondary,
                        cfg.SecondaryFirst,
                        cfg.HideDuplicateNames,
                        FishPopupMaxWidth,
                        static c => PipelineC_CraftingRecipePatch.MeasureCompositionInkBounds(Game1.smallFont, c, 10f));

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
            SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);

            for (int i = 0; i < rewards.Count; i++)
            {
                ClickableTextureComponent c = rewards[i];
                if (c == null || string.IsNullOrWhiteSpace(c.name))
                    continue;

                string? itemId = TryResolveMasteryRewardItemId(c.hoverText);
                if (string.IsNullOrWhiteSpace(itemId))
                    continue;

                string? secondary = _resolver!.ResolveById(itemId, secondarySource);
                if (string.IsNullOrWhiteSpace(secondary) && cfg.FallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
                    secondary = _resolver.ResolveById(itemId, SourceId.VanillaEnglish);

                StructuredTextComposition? comp = BuildMasteryRewardTitleComposition(
                    c.name,
                    secondary,
                    cfg.HideDuplicateNames,
                    maxWidth,
                    static compArg => PipelineC_CraftingRecipePatch.MeasureCompositionVisualSize(Game1.dialogueFont, compArg, 12f),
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
            StructuredTextComposition? titleComp = BuildPondTitleComposition(
                pondTitleKey,
                fishItem.DisplayName,
                fishPair.Secondary,
                cfg.HideDuplicateNames,
                cfg.SecondaryFirst);

            string statusKey = string.Empty;
            StructuredTextComposition? statusComp = null;

            if (!string.IsNullOrWhiteSpace(statusText))
            {
                var candidates = new List<(string Primary, string Secondary)>();
                if (neededItem != null && !string.IsNullOrWhiteSpace(neededItem.DisplayName))
                {
                    BilingualNamePair needPair = _resolver.Resolve(neededItem, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);
                    if (!string.IsNullOrWhiteSpace(needPair.Secondary))
                    {
                        candidates.Add((neededItem.DisplayName, needPair.Secondary));
                        string pluralNeeded = ItemNameResolver.LexiconPluralize(neededItem.DisplayName);
                        if (!string.Equals(pluralNeeded, neededItem.DisplayName, StringComparison.OrdinalIgnoreCase))
                            candidates.Add((pluralNeeded, needPair.Secondary));
                    }
                }

                if (!string.IsNullOrWhiteSpace(fishPair.Secondary))
                    candidates.Add((fishItem.DisplayName, fishPair.Secondary));

                if (candidates.Count > 0)
                {
                    int wrapWidth = Math.Max(1, PondQueryMenu.width - IClickableMenu.spaceToClearSideBorder * 2 - 64);
                    statusKey = Game1.parseText(statusText, Game1.smallFont, wrapWidth);
                    statusComp = BuildPondStatusComposition(
                        statusText,
                        candidates,
                        cfg.HideDuplicateNames,
                        Math.Max(1f, wrapWidth - 4f),
                        static comp => PipelineC_CraftingRecipePatch.MeasureCompositionSize(Game1.smallFont, comp, 10f).X,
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
