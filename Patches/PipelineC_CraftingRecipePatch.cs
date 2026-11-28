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
    private const int MaxMemoEntries = 128;
    private static readonly (float Primary, float Secondary)[] CompactShrinkLadder =
    {
        (1.00f, 0.85f),
        (1.00f, 0.75f),
        (0.90f, 0.75f),
        (0.84f, 0.72f),
        (0.78f, 0.68f)
    };

    private readonly record struct IngredientMemoKey(
        string Primary,
        string Secondary,
        int MaxWidthRounded,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

    private static readonly ConcurrentDictionary<IngredientMemoKey, StructuredTextComposition?> IngredientCache = new();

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

    public static StructuredTextComposition? BuildClampedCompactIngredient(
        string primaryName,
        string? secondaryName,
        float maxWidth,
        Func<string, float> measureWidth,
        bool hideDuplicates)
    {
        Func<string, float> widthFn = measureWidth ?? (static s => s.Length * 10f);
        return BuildClampedCompactComposition(
            primaryName,
            secondaryName,
            maxWidth,
            c => new Vector2(widthFn(c.FullText), 24f),
            hideDuplicates);
    }

    public static StructuredTextComposition? BuildClampedCompactComposition(
        string primaryName,
        string? secondaryName,
        float maxWidth,
        Func<StructuredTextComposition, Vector2> measureComposition,
        bool hideDuplicates)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = primaryName.Trim();
        if (primary == "???")
            return null;

        string secondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, Vector2> measureFn = measureComposition ?? (static c => new Vector2(c.FullText.Length * 10f, 24f));
        StructuredTextComposition fullComp = StructuredTextComposition.CreateCompact(string.Empty, primary, secondary);
        if (measureFn(fullComp).X <= maxWidth)
            return fullComp;

        // Prefer gentle secondary downscaling, then subtle whole-row shrink, before resorting to "..." truncation.
        for (int sIdx = 0; sIdx < CompactShrinkLadder.Length; sIdx++)
        {
            (float pScale, float sScale) = CompactShrinkLadder[sIdx];
            var shrunkComp = new StructuredTextComposition(fullComp.FullText, fullComp.Spans)
            {
                PrimaryScaleFactor = pScale,
                SecondaryScaleFactor = sScale
            };
            if (measureFn(shrunkComp).X <= maxWidth)
                return shrunkComp;
        }

        int bestLen = 0;
        int lo = 1;
        int hi = secondary.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            // Avoid splitting UTF-16 surrogate pairs when clamping.
            if (mid < secondary.Length && char.IsHighSurrogate(secondary[mid - 1]) && char.IsLowSurrogate(secondary[mid]))
            {
                if (mid + 1 <= hi)
                    mid++;
                else if (mid - 1 >= lo)
                    mid--;
                else
                    break;
            }

            string prefix = secondary[..mid].TrimEnd();
            if (prefix.Length == 0)
            {
                lo = mid + 1;
                continue;
            }

            StructuredTextComposition baseCandidate = StructuredTextComposition.CreateCompact(string.Empty, primary, prefix + "...");
            var candidate = new StructuredTextComposition(baseCandidate.FullText, baseCandidate.Spans)
            {
                PrimaryScaleFactor = 0.84f,
                SecondaryScaleFactor = 0.75f
            };
            if (measureFn(candidate).X <= maxWidth)
            {
                bestLen = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (bestLen < 1)
            return null;

        string shortSec = secondary[..bestLen].TrimEnd();
        if (shortSec.Length == 0)
            return null;

        StructuredTextComposition finalBase = StructuredTextComposition.CreateCompact(string.Empty, primary, shortSec + "...");
        return new StructuredTextComposition(finalBase.FullText, finalBase.Spans)
        {
            PrimaryScaleFactor = 0.84f,
            SecondaryScaleFactor = 0.75f
        };
    }

    public static string? ResolveIngredientSecondary(
        string? ingredientKey,
        IItemNameResolver resolver,
        SourceId secondarySource,
        bool fallbackToVanillaEnglish)
    {
        if (resolver == null || string.IsNullOrWhiteSpace(ingredientKey))
            return null;

        string trimmed = ingredientKey.Trim();
        string? secondary = resolver.ResolveById(trimmed, secondarySource);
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
        float fallbackCharWidth)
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
                    rubySizeMode);
                if (plan != null)
                {
                    float bottom = plan.VisualHeight > 0f ? plan.VisualHeight : plan.TotalSize.Y;
                    return (plan.TotalSize.X, plan.VisualTop, bottom);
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
                    rubySizeMode);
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
                float maxIngredientWidth = Math.Max(
                    1f,
                    width - 48f - (Game1.options?.showAdvancedCraftingInformation == true ? 88f : 12f));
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
                    string? secondary = ResolveIngredientSecondary(pair.Key, _resolver, secondarySource, cfg.FallbackToVanillaEnglish);
                    if (!string.IsNullOrWhiteSpace(secondary))
                    {
                        int fontMode = (int)cfg.SecondaryFontSize;
                        var memoKey = new IngredientMemoKey(
                            primaryDisplay,
                            secondary,
                            (int)MathF.Round(maxIngredientWidth),
                            cfg.HideDuplicateNames,
                            fontMode,
                            fontGeneration);

                        if (!IngredientCache.TryGetValue(memoKey, out comp))
                        {
                            comp = BuildClampedCompactComposition(
                                primaryDisplay,
                                secondary,
                                maxIngredientWidth,
                                c => MeasureCompositionSize(Game1.smallFont, c, 10f),
                                cfg.HideDuplicateNames);

                            if (IngredientCache.Count >= MaxMemoEntries)
                                IngredientCache.Clear();
                            IngredientCache[memoKey] = comp;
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
