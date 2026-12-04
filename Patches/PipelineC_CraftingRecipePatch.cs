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
/// Phase 2 Pipeline C hook for <see cref="CraftingRecipe.drawRecipeDescription"/>.
/// Registers scoped width-clamped compact bilingual ingredient substitutions without
/// mutating <see cref="CraftingRecipe"/> state or <see cref="Item.DisplayName"/> (LOCK-02).
/// </summary>
public static class PipelineC_CraftingRecipePatch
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
    private static Func<bool>? _isEnabled;
    private static Action<string>? _warnOnce;
    private static bool _loggedError;

    public static void InvalidateCaches() => IngredientCache.Clear();

    public static void Configure(
        IItemNameResolver resolver,
        ISourceCatalog catalog,
        Func<ModConfig> getConfig,
        Func<bool> isEnabled,
        Action<string>? warnOnce = null)
    {
        _resolver = resolver;
        _catalog = catalog;
        _getConfig = getConfig;
        _isEnabled = isEnabled;
        _warnOnce = warnOnce;
        _loggedError = false;
    }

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

        string primary = primaryName.Trim().Normalize(NormalizationForm.FormC);
        if (primary == "???")
            return null;

        string secondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        bool primHasParen = TrySplitTrailingParens(primary, out string primRoot, out string primParen);
        bool secHasParen = TrySplitTrailingParens(secondary, out string secRoot, out string secParen);

        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primRoot, secRoot))
            return null;

        Func<StructuredTextComposition, Vector2> measureFn =
            measureComposition ?? (static c => new Vector2(c.FullText.Length * 10f, 24f));

        bool shareSingleParen = primHasParen && secHasParen;
        string sharedParenSuffix = shareSingleParen
            ? " " + (secondaryFirst ? secParen : primParen)
            : string.Empty;

        string fullProm = shareSingleParen
            ? (secondaryFirst ? secRoot : primRoot)
            : (secondaryFirst ? secondary : primary);
        string fullSub = shareSingleParen
            ? (secondaryFirst ? primRoot : secRoot)
            : (secondaryFirst ? primary : secondary);

        StructuredTextComposition BuildSlashCandidate(string subText, float promScale = 1f, float subScale = 1f)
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
                    IsInlineSubordinate = true
                };
            }
            else
            {
                string full = fullProm + " / " + subText + sharedParenSuffix;
                var spans = new List<RoleSpan>(4)
                {
                    new(0, fullProm.Length, FontRole.Secondary, IsSubordinate: false),
                    new(fullProm.Length, 3, FontRole.Primary, IsSubordinate: false),
                    new(fullProm.Length + 3, subText.Length, FontRole.Primary, IsSubordinate: true)
                };
                if (sharedParenSuffix.Length > 0)
                    spans.Add(new(fullProm.Length + 3 + subText.Length, sharedParenSuffix.Length, FontRole.Secondary, IsSubordinate: false));
                return new StructuredTextComposition(full, spans)
                {
                    PrimaryScaleFactor = subScale,
                    SecondaryScaleFactor = promScale,
                    SwapRoleProminence = true,
                    IsInlineSubordinate = true
                };
            }
        }

        StructuredTextComposition fullComp = BuildSlashCandidate(fullSub);
        if (measureFn(fullComp).X <= maxWidth)
            return fullComp;

        for (int sIdx = 0; sIdx < CompactShrinkLadder.Length; sIdx++)
        {
            (float pScale, float sScale) = CompactShrinkLadder[sIdx];
            StructuredTextComposition shrunk = BuildSlashCandidate(fullSub, pScale, sScale);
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

        return WrapTwoRoleCompositionToWidth(floorTwoLine, maxWidth, measureFn);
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

        string primary = primaryName.Trim().Normalize(NormalizationForm.FormC);
        if (primary == "???")
            return null;

        string secondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, Vector2> measureFn = measureComposition ?? (static c => new Vector2(c.FullText.Length * 10f, 24f));
        StructuredTextComposition fullComp = StructuredTextComposition.CreateCompact(string.Empty, primary, secondary, secondaryFirst);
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
                IsInlineSubordinate = true
            };
            if (measureFn(shrunkComp).X <= maxWidth)
                return shrunkComp;
        }

        StructuredTextComposition twoLineBase = secondaryFirst
            ? StructuredTextComposition.CreateTwoLine(secondary, FontRole.Secondary, primary, FontRole.Primary)
            : StructuredTextComposition.CreateTwoLine(primary, FontRole.Primary, secondary, FontRole.Secondary);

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

        return WrapTwoRoleCompositionToWidth(floorTwoLine, maxWidth, measureFn);
    }

    internal static StructuredTextComposition WrapTwoRoleCompositionToWidth(
        StructuredTextComposition source,
        float maxWidth,
        Func<StructuredTextComposition, Vector2> measureFn)
    {
        return TextLayoutWrapHelper.WrapTwoRoleLines(
            source,
            maxWidth,
            (slice, role, isSub) =>
            {
                var probe = new StructuredTextComposition(
                    slice,
                    new[] { new RoleSpan(0, slice.Length, role, isSub) })
                {
                    PrimaryScaleFactor = source.PrimaryScaleFactor,
                    SecondaryScaleFactor = source.SecondaryScaleFactor,
                    SwapRoleProminence = source.SwapRoleProminence,
                    UseExplicitDialogueSecondary = source.UseExplicitDialogueSecondary,
                    HonorSecondaryFontSizeOnSmallSurface = source.HonorSecondaryFontSizeOnSmallSurface,
                    IsInlineSubordinate = source.IsInlineSubordinate,
                    MaxSubordinateScaleMultiplier = source.MaxSubordinateScaleMultiplier
                };
                return measureFn(probe).X;
            });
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

    internal static Vector2 MeasureCompositionSize(SpriteFont? font, StructuredTextComposition composition, float fallbackCharWidth) =>
        MeasureCompositionCore(font, composition, fallbackCharWidth, useVisualHeight: false);

    internal static Vector2 MeasureCompositionVisualSize(SpriteFont? font, StructuredTextComposition composition, float fallbackCharWidth) =>
        MeasureCompositionCore(font, composition, fallbackCharWidth, useVisualHeight: true);

    internal static (float Width, float VisualTop, float VisualBottom) MeasureCompositionInkBounds(
        SpriteFont? font,
        StructuredTextComposition composition,
        float fallbackCharWidth,
        SecondaryFontSizeMode? sizeOverride = null)
    {
        BilingualFontManager? manager = BilingualFontManager.Instance;
        manager?.FlushPendingInvalidationIfSafe();

        bool prevMeasure = BilingualFontRenderer.IsMeasuringActive;
        BilingualFontRenderer.IsMeasuringActive = true;
        try
        {
            if (manager != null && font != null)
            {
                BilingualFontRenderer.ResolveHandlesForComposition(
                    manager,
                    font,
                    composition,
                    out IBilingualFontHandle primaryHandle,
                    out IBilingualFontHandle? secondaryHandle,
                    out float secondaryScale,
                    out IBilingualFontHandle? primarySubordinate,
                    out float primarySubordinateScale,
                    out IBilingualFontHandle? rubyPrimary,
                    out IBilingualFontHandle? rubySecondary,
                    out SecondaryFontSizeMode rubySizeMode,
                    sizeOverride);
                TextRunPlan? plan = BilingualRunPlanner.PlanComposition(
                    composition,
                    primaryHandle,
                    secondaryHandle,
                    secondaryScale,
                    rubyPrimary,
                    rubySecondary,
                    rubySizeMode,
                    primarySubordinate,
                    primarySubordinateScale);
                if (plan != null)
                {
                    float bottom = plan.ShiftedVisualBottom > 0f || plan.ShiftedVisualTop != 0f
                        ? plan.ShiftedVisualBottom
                        : (plan.VisualHeight > 0f ? plan.VisualHeight : plan.TotalSize.Y);
                    return (plan.TotalSize.X, plan.ShiftedVisualTop, bottom);
                }

                Vector2 fallback = primaryHandle.MeasureString(composition.FullText);
                return (fallback.X, primaryHandle.OpticalMetrics.CapTop, fallback.Y);
            }

            if (font != null)
            {
                Vector2 sz = font.MeasureString(composition.FullText);
                return (sz.X, 0f, sz.Y);
            }

            string[] lines = composition.FullText.Split('\n');
            float maxW = 0f;
            foreach (string l in lines)
            {
                float w = l.Length * fallbackCharWidth;
                if (w > maxW) maxW = w;
            }
            return (maxW, 0f, lines.Length * fallbackCharWidth * 2f);
        }
        finally
        {
            BilingualFontRenderer.IsMeasuringActive = prevMeasure;
        }
    }

    private static Vector2 MeasureCompositionCore(
        SpriteFont? font,
        StructuredTextComposition composition,
        float fallbackCharWidth,
        bool useVisualHeight)
    {
        BilingualFontManager? manager = BilingualFontManager.Instance;
        manager?.FlushPendingInvalidationIfSafe();

        bool prevMeasure = BilingualFontRenderer.IsMeasuringActive;
        BilingualFontRenderer.IsMeasuringActive = true;
        try
        {
            if (manager != null && font != null)
            {
                BilingualFontRenderer.ResolveHandlesForComposition(
                    manager,
                    font,
                    composition,
                    out IBilingualFontHandle primaryHandle,
                    out IBilingualFontHandle? secondaryHandle,
                    out float secondaryScale,
                    out IBilingualFontHandle? primarySubordinate,
                    out float primarySubordinateScale,
                    out IBilingualFontHandle? rubyPrimary,
                    out IBilingualFontHandle? rubySecondary,
                    out SecondaryFontSizeMode rubySizeMode);
                TextRunPlan? plan = BilingualRunPlanner.PlanComposition(
                    composition,
                    primaryHandle,
                    secondaryHandle,
                    secondaryScale,
                    rubyPrimary,
                    rubySecondary,
                    rubySizeMode,
                    primarySubordinate,
                    primarySubordinateScale);
                if (plan != null)
                {
                    float h = useVisualHeight && plan.VisualHeight > 0f ? plan.VisualHeight : plan.TotalSize.Y;
                    return new Vector2(plan.TotalSize.X, h);
                }

                return primaryHandle.MeasureString(composition.FullText);
            }

            if (font != null)
                return font.MeasureString(composition.FullText);

            return new Vector2(composition.FullText.Length * fallbackCharWidth, fallbackCharWidth * 2f);
        }
        finally
        {
            BilingualFontRenderer.IsMeasuringActive = prevMeasure;
        }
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
                    string? secondary = ResolveIngredientSecondary(pair.Key, _resolver, secondarySource, cfg.FallbackToVanillaEnglish, _catalog);
                    if (!string.IsNullOrWhiteSpace(secondary))
                    {
                        int fontMode = (int)cfg.SecondaryFontSize;
                        var memoKey = new IngredientMemoKey(
                            primaryDisplay,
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
                                    primaryDisplay,
                                    secondary,
                                    maxIngredientWidth,
                                    c => MeasureCompositionSize(Game1.smallFont, c, 10f),
                                    cfg.HideDuplicateNames,
                                    cfg.SecondaryFirst)
                                : BuildClampedCompactComposition(
                                    primaryDisplay,
                                    secondary,
                                    maxIngredientWidth,
                                    c => MeasureCompositionSize(Game1.smallFont, c, 10f),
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
