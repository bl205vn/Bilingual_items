using System.Collections.Concurrent;
using System.Text;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace BilingualItems.Patches;

/// <summary>
/// Hook for <see cref="CraftingRecipe.drawRecipeDescription"/>.
/// Registers scoped width-clamped compact bilingual ingredient substitutions without
/// mutating <see cref="CraftingRecipe"/> state or <see cref="Item.DisplayName"/> (LOCK-02).
/// </summary>
public static class CraftingRecipePatch
{
    private const int MaxMemoEntries = 512;
    private static readonly (float Primary, float Secondary)[] CompactShrinkLadder =
    {
        (1.00f, 0.85f),
        (1.00f, 0.75f),
        (0.90f, 0.75f),
        (0.84f, 0.72f),
        (0.78f, 0.68f),
        (0.74f, 0.68f)
    };
    private static readonly (float Primary, float Secondary)[] TwoLineCompactLadder =
    {
        (0.76f, 0.70f),
        (0.72f, 0.66f),
        (0.68f, 0.64f)
    };

    private static readonly Dictionary<string, string> NegativeCategoryStringKeys = new(StringComparer.Ordinal)
    {
        ["-1"] = "CraftingRecipe.cs.568",
        ["-2"] = "CraftingRecipe.cs.569",
        ["-3"] = "CraftingRecipe.cs.570",
        ["-4"] = "CraftingRecipe.cs.571",
        ["-5"] = "CraftingRecipe.cs.572",
        ["-6"] = "CraftingRecipe.cs.573",
        ["-777"] = "CraftingRecipe.cs.574"
    };

    private readonly record struct IngredientMemoKey(
        string Primary,
        string Secondary,
        int MaxWidthRounded,
        bool SecondaryFirst,
        bool IsNegativeCategory,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

    private static readonly BoundedLruCache<IngredientMemoKey, StructuredTextComposition?> IngredientCache = new(MaxMemoEntries);

    private static IItemNameResolver? _resolver;
    private static ISourceCatalog? _catalog;
    private static Func<ModConfig>? _getConfig;
    private static Func<string>? _getLiveLocale;
    private static Func<bool>? _isEnabled;
    private static Action<string>? _warnOnce;
    private static bool _loggedError;

    public static void InvalidateCaches() => IngredientCache.Clear();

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
        new("CraftingRecipe.drawRecipeDescription", typeof(CraftingRecipe), nameof(CraftingRecipe.drawRecipeDescription),
            new[] { typeof(SpriteBatch), typeof(Vector2), typeof(int), typeof(IList<Item>) },
            typeof(DrawRecipeDescriptionPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    public static bool IsNegativeCategoryKey(string? ingredientKey) =>
        !string.IsNullOrWhiteSpace(ingredientKey) && NegativeCategoryStringKeys.ContainsKey(ingredientKey.Trim());

    public static bool TrySplitTrailingParens(string text, out string root, out string parens)
    {
        root = text?.Trim() ?? string.Empty;
        parens = string.Empty;
        if (root.Length < 3)
            return false;

        char close = root[^1];
        char open;
        if (close == ')')
            open = '(';
        else if (close == '\uFF09') // fullwidth '）'
            open = '\uFF08';      // fullwidth '（'
        else
            return false;

        int openIdx = root.LastIndexOf(open);
        if (openIdx <= 0)
            return false;

        string candidateRoot = root[..openIdx].TrimEnd();
        string candidateParens = root[openIdx..].Trim();
        if (candidateRoot.Length == 0 || candidateParens.Length < 3)
            return false;

        root = candidateRoot;
        parens = candidateParens;
        return true;
    }

    public static StructuredTextComposition? BuildNegativeCategoryIngredientComposition(
        string? primaryName,
        string? secondaryName,
        float maxWidth,
        Func<StructuredTextComposition, Vector2> measureComposition,
        bool hideDuplicates,
        bool secondaryFirst = false)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = PatchHelpers.NormalizeNfc(primaryName.Trim());
        if (primary == "???")
            return null;

        string secondary = PatchHelpers.NormalizeNfc(secondaryName.Trim());
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        bool primHasParen = TrySplitTrailingParens(primary, out string primRoot, out string primParen);
        bool secHasParen = TrySplitTrailingParens(secondary, out string secRoot, out string secParen);

        bool sameRoot = ItemNameResolver.AreEquivalentNames(primRoot, secRoot);
        bool sameParen = (!primHasParen && !secHasParen) ||
                         (primHasParen && secHasParen && ItemNameResolver.AreEquivalentNames(primParen, secParen));
        if (hideDuplicates && sameRoot && sameParen)
            return null;

        Func<StructuredTextComposition, Vector2> measureFn =
            measureComposition ?? (static c => new Vector2(c.FullText.Length * 10f, 24f));

        bool shareSingleParen = primHasParen && secHasParen && (!sameRoot || sameParen);
        string sharedParenSuffix = shareSingleParen
            ? " " + (secondaryFirst ? secParen : primParen)
            : string.Empty;

        string fullProm = shareSingleParen
            ? (secondaryFirst ? secRoot : primRoot)
            : (secondaryFirst ? secondary : primary);
        string fullSub = shareSingleParen
            ? (secondaryFirst ? primRoot : secRoot)
            : (secondaryFirst ? primary : secondary);

        StructuredTextComposition fullComp = BuildNegativeCategorySlashCandidate(fullProm, fullSub, sharedParenSuffix, secondaryFirst);
        if (measureFn(fullComp).X <= maxWidth)
            return fullComp;

        for (int sIdx = 0; sIdx < CompactShrinkLadder.Length; sIdx++)
        {
            (float pScale, float sScale) = CompactShrinkLadder[sIdx];
            StructuredTextComposition shrunk = BuildNegativeCategorySlashCandidate(fullProm, fullSub, sharedParenSuffix, secondaryFirst, pScale, sScale);
            if (measureFn(shrunk).X <= maxWidth)
                return shrunk;
        }

        // Anti-ellipsis: fall back to compact 2-line (attaching shared parens to prominent line), wrapping cleanly if still wide.
        string twoLineProm = fullProm + sharedParenSuffix;
        StructuredTextComposition twoLineBase = secondaryFirst
            ? StructuredTextComposition.CreateTwoLine(twoLineProm, FontRole.Secondary, fullSub, FontRole.Primary)
            : StructuredTextComposition.CreateTwoLine(twoLineProm, FontRole.Primary, fullSub, FontRole.Secondary);

        for (int sIdx = 0; sIdx < TwoLineCompactLadder.Length; sIdx++)
        {
            (float promScale, float subScale) = TwoLineCompactLadder[sIdx];
            var cand = new StructuredTextComposition(twoLineBase.FullText, twoLineBase.Spans)
            {
                DrawOffsetY = -4f,
                InterLinePadOverride = 2f,
                UseTightOpticalStack = true,
                PrimaryScaleFactor = secondaryFirst ? subScale : promScale,
                SecondaryScaleFactor = secondaryFirst ? promScale : subScale,
                SwapRoleProminence = secondaryFirst
            };
            if (measureFn(cand).X <= maxWidth)
                return cand;
        }

        (float floorProm, float floorSub) = TwoLineCompactLadder[^1];
        var floorTwoLine = new StructuredTextComposition(twoLineBase.FullText, twoLineBase.Spans)
        {
            DrawOffsetY = -4f,
            InterLinePadOverride = 2f,
            UseTightOpticalStack = true,
            PrimaryScaleFactor = secondaryFirst ? floorSub : floorProm,
            SecondaryScaleFactor = secondaryFirst ? floorProm : floorSub,
            SwapRoleProminence = secondaryFirst
        };

        return CompositionLayout.WrapTwoRoleCompositionToWidth(floorTwoLine, maxWidth, measureFn);
    }

    private static StructuredTextComposition BuildNegativeCategorySlashCandidate(
        string fullProm,
        string subText,
        string sharedParenSuffix,
        bool secondaryFirst,
        float promScale = 1f,
        float subScale = 1f)
    {
        if (!secondaryFirst)
        {
            string left = fullProm + " / ";
            string full = left + subText + sharedParenSuffix;
            var spans = new List<RoleSpan>(3)
            {
                new(0, left.Length, FontRole.Primary, IsSubordinate: false),
                new(left.Length, subText.Length, FontRole.Secondary, IsSubordinate: true)
            };
            if (sharedParenSuffix.Length > 0)
                spans.Add(new(left.Length + subText.Length, sharedParenSuffix.Length, FontRole.Primary, IsSubordinate: false));
            return new StructuredTextComposition(full, spans)
            {
                PrimaryScaleFactor = promScale,
                SecondaryScaleFactor = subScale,
                IsInlineSubordinate = true,
                MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
            };
        }

        string swappedFull = fullProm + " / " + subText + sharedParenSuffix;
        var swappedSpans = new List<RoleSpan>(5)
        {
            new(0, fullProm.Length, FontRole.Secondary, IsSubordinate: false),
            new(fullProm.Length, 3, FontRole.Primary, IsSubordinate: false),
            new(fullProm.Length + 3, subText.Length, FontRole.Primary, IsSubordinate: true)
        };
        if (sharedParenSuffix.Length > 0)
        {
            int suffixStart = fullProm.Length + 3 + subText.Length;
            if (sharedParenSuffix[0] == ' ' && sharedParenSuffix.Length > 1)
            {
                swappedSpans.Add(new(suffixStart, 1, FontRole.Primary, IsSubordinate: false));
                swappedSpans.Add(new(suffixStart + 1, sharedParenSuffix.Length - 1, FontRole.Secondary, IsSubordinate: false));
            }
            else
            {
                swappedSpans.Add(new(suffixStart, sharedParenSuffix.Length, FontRole.Secondary, IsSubordinate: false));
            }
        }
        return new StructuredTextComposition(swappedFull, swappedSpans)
        {
            PrimaryScaleFactor = subScale,
            SecondaryScaleFactor = promScale,
            SwapRoleProminence = true,
            IsInlineSubordinate = true,
            MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
        };
    }

    public static StructuredTextComposition? BuildClampedCompactIngredient(
        string primaryName,
        string? secondaryName,
        float maxWidth,
        Func<string, float> measureWidth,
        bool hideDuplicates,
        bool secondaryFirst = false)
    {
        Func<string, float> widthFn = measureWidth ?? (static s => s.Length * 10f);
        return BuildClampedCompactComposition(
            primaryName,
            secondaryName,
            maxWidth,
            c => new Vector2(widthFn(c.FullText), 24f),
            hideDuplicates,
            secondaryFirst);
    }

    public static StructuredTextComposition? BuildClampedCompactComposition(
        string primaryName,
        string? secondaryName,
        float maxWidth,
        Func<StructuredTextComposition, Vector2> measureComposition,
        bool hideDuplicates,
        bool secondaryFirst = false)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = PatchHelpers.NormalizeNfc(primaryName.Trim());
        if (primary == "???")
            return null;

        string secondary = PatchHelpers.NormalizeNfc(secondaryName.Trim());
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, Vector2> measureFn = measureComposition ?? (static c => new Vector2(c.FullText.Length * 10f, 24f));
        StructuredTextComposition baseCompact = StructuredTextComposition.CreateCompact(string.Empty, primary, secondary, secondaryFirst);
        var fullComp = new StructuredTextComposition(baseCompact.FullText, baseCompact.Spans)
        {
            SwapRoleProminence = baseCompact.SwapRoleProminence,
            IsInlineSubordinate = true,
            MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
        };
        if (measureFn(fullComp).X <= maxWidth)
            return fullComp;

        // Prefer gentle subordinate downscaling, then subtle whole-row shrink, before switching to 2-line / wrapped fit (zero "...").
        for (int sIdx = 0; sIdx < CompactShrinkLadder.Length; sIdx++)
        {
            (float promScale, float subScale) = CompactShrinkLadder[sIdx];
            var shrunkComp = new StructuredTextComposition(fullComp.FullText, fullComp.Spans)
            {
                PrimaryScaleFactor = secondaryFirst ? subScale : promScale,
                SecondaryScaleFactor = secondaryFirst ? promScale : subScale,
                SwapRoleProminence = secondaryFirst,
                IsInlineSubordinate = true,
                MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
            };
            if (measureFn(shrunkComp).X <= maxWidth)
                return shrunkComp;
        }

        StructuredTextComposition twoLineBase = StructuredTextComposition.CreateTwoLine(primary, secondary, secondaryFirst);

        for (int sIdx = 0; sIdx < TwoLineCompactLadder.Length; sIdx++)
        {
            (float promScale, float subScale) = TwoLineCompactLadder[sIdx];
            var cand = new StructuredTextComposition(twoLineBase.FullText, twoLineBase.Spans)
            {
                DrawOffsetY = -4f,
                InterLinePadOverride = 2f,
                UseTightOpticalStack = true,
                PrimaryScaleFactor = secondaryFirst ? subScale : promScale,
                SecondaryScaleFactor = secondaryFirst ? promScale : subScale,
                SwapRoleProminence = secondaryFirst
            };
            if (measureFn(cand).X <= maxWidth)
                return cand;
        }

        (float floorProm, float floorSub) = TwoLineCompactLadder[^1];
        var floorTwoLine = new StructuredTextComposition(twoLineBase.FullText, twoLineBase.Spans)
        {
            DrawOffsetY = -4f,
            InterLinePadOverride = 2f,
            UseTightOpticalStack = true,
            PrimaryScaleFactor = secondaryFirst ? floorSub : floorProm,
            SecondaryScaleFactor = secondaryFirst ? floorProm : floorSub,
            SwapRoleProminence = secondaryFirst
        };

        return CompositionLayout.WrapTwoRoleCompositionToWidth(floorTwoLine, maxWidth, measureFn);
    }

    public static string? ResolveIngredientSecondary(
        string? ingredientKey,
        IItemNameResolver resolver,
        SourceId secondarySource,
        bool fallbackToVanillaEnglish,
        ISourceCatalog? catalog = null)
    {
        if (resolver == null || string.IsNullOrWhiteSpace(ingredientKey))
            return null;

        string trimmed = ingredientKey.Trim();
        string? secondary = resolver.ResolveById(trimmed, secondarySource);
        if (string.IsNullOrWhiteSpace(secondary) && catalog != null &&
            NegativeCategoryStringKeys.TryGetValue(trimmed, out string? csKey))
        {
            if (catalog.TryResolveString(secondarySource, "Strings/StringsFromCSFiles", csKey, out string? catResolved) &&
                !string.IsNullOrWhiteSpace(catResolved))
            {
                secondary = catResolved;
            }
            else if (fallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish &&
                     catalog.TryResolveString(SourceId.VanillaEnglish, "Strings/StringsFromCSFiles", csKey, out string? enCat) &&
                     !string.IsNullOrWhiteSpace(enCat))
            {
                secondary = enCat;
            }
        }

        if (string.IsNullOrWhiteSpace(secondary) && fallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
            secondary = resolver.ResolveById(trimmed, SourceId.VanillaEnglish);

        return string.IsNullOrWhiteSpace(secondary) ? null : secondary;
    }

    public static float ComputeMaxIngredientWidth(int recipeTooltipWidth, bool showAdvancedCraftingInformation) =>
        Math.Max(1f, recipeTooltipWidth - 48f - (showAdvancedCraftingInformation ? 88f : 24f));

    public static class DrawRecipeDescriptionPatch
    {
        public static void Prefix(CraftingRecipe __instance, int width, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() || _resolver == null || _catalog == null)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || __instance.recipeList == null || __instance.recipeList.Count == 0)
                    return;

                __state = BilingualRenderScope.Begin();

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
                float maxIngredientWidth = ComputeMaxIngredientWidth(
                    width,
                    Game1.options?.showAdvancedCraftingInformation == true);
                int fontGeneration = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;

                var resolvedByKey = new Dictionary<string, StructuredTextComposition?>(StringComparer.Ordinal);
                var conflictedKeys = new HashSet<string>(StringComparer.Ordinal);

                foreach (KeyValuePair<string, int> pair in __instance.recipeList)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key))
                        continue;

                    string primaryDisplay = __instance.getNameFromIndex(pair.Key);
                    if (string.IsNullOrWhiteSpace(primaryDisplay) || primaryDisplay.Trim() == "???" || conflictedKeys.Contains(primaryDisplay))
                        continue;

                    StructuredTextComposition? comp = null;
                    bool isNegativeCategory = IsNegativeCategoryKey(pair.Key);
                    string renderedPrimary = !isNegativeCategory &&
                        _resolver.ResolveById(pair.Key, primarySource) is { Length: > 0 } resolvedPrim
                        ? resolvedPrim
                        : primaryDisplay;
                    string? secondary = ResolveIngredientSecondary(pair.Key, _resolver, secondarySource, cfg.FallbackToVanillaEnglish, _catalog);
                    if (!string.IsNullOrWhiteSpace(secondary))
                    {
                        int fontMode = (int)cfg.SecondaryFontSize;
                        var memoKey = new IngredientMemoKey(
                            renderedPrimary,
                            secondary,
                            (int)MathF.Round(maxIngredientWidth),
                            cfg.SecondaryFirst,
                            isNegativeCategory,
                            cfg.HideDuplicateNames,
                            fontMode,
                            fontGeneration);

                        if (!IngredientCache.TryGetValue(memoKey, out comp))
                        {
                            comp = isNegativeCategory
                                ? BuildNegativeCategoryIngredientComposition(
                                    renderedPrimary,
                                    secondary,
                                    maxIngredientWidth,
                                    c => CompositionLayout.MeasureCompositionSize(Game1.smallFont, c, 10f),
                                    cfg.HideDuplicateNames,
                                    cfg.SecondaryFirst)
                                : BuildClampedCompactComposition(
                                    renderedPrimary,
                                    secondary,
                                    maxIngredientWidth,
                                    c => CompositionLayout.MeasureCompositionSize(Game1.smallFont, c, 10f),
                                    cfg.HideDuplicateNames,
                                    cfg.SecondaryFirst);

                            IngredientCache.Set(memoKey, comp);
                        }
                    }

                    if (resolvedByKey.TryGetValue(primaryDisplay, out StructuredTextComposition? existing))
                    {
                        if (!string.Equals(existing?.FullText, comp?.FullText, StringComparison.Ordinal))
                        {
                            resolvedByKey.Remove(primaryDisplay);
                            conflictedKeys.Add(primaryDisplay);
                        }
                    }
                    else
                    {
                        resolvedByKey[primaryDisplay] = comp;
                    }
                }

                foreach (var kvp in resolvedByKey)
                {
                    if (kvp.Value != null)
                        BilingualRenderScope.RegisterScopedSubstitution(kvp.Key, kvp.Value);
                }
            }
            catch (Exception ex)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    _warnOnce?.Invoke($"PipelineC CraftingRecipe.drawRecipeDescription error: {ex.Message}");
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
