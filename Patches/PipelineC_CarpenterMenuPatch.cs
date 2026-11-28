using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Phase 2 Pipeline C hook for <see cref="CarpenterMenu.draw"/>.
/// Prefers full single-line compact rows when width allows, then compact 2-line rows bounded inside
/// CarpenterMenu's 68px vertical pitch (66px max height), falling back to clamped 1-line compact text.
/// </summary>
public static class PipelineC_CarpenterMenuPatch
{
    public const float DefaultMaxRowHeight = 66f;
    public const float DefaultMaxRowWidth = 340f;
    public const float CompactTwoLineOffsetY = -14f;
    public const float CompactTwoLineInterLinePad = 2f;
    public const float CompactTwoLineSecondaryScale = 0.80f;
    public const float CompactTwoLineFallbackSecondaryScale = 0.72f;
    private const int MaxMemoEntries = 128;

    private readonly record struct TwoLineRung(
        float PrimaryScale,
        float SecondaryScale,
        float DrawOffsetY,
        float InterLinePad);

    private static readonly TwoLineRung[] TwoLineLadder =
    {
        new(1.00f, CompactTwoLineSecondaryScale, CompactTwoLineOffsetY, CompactTwoLineInterLinePad),
        new(1.00f, CompactTwoLineFallbackSecondaryScale, CompactTwoLineOffsetY, 1f),
        new(0.90f, 0.72f, -12f, 1f),
        new(0.82f, 0.68f, -10f, 0f),
        new(0.74f, 0.64f, -8f, 0f)
    };

    private readonly record struct CarpenterMemoKey(
        string Primary,
        string Secondary,
        int MaxWidthRounded,
        bool SecondaryFirst,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration,
        bool IsMagical);

    private static readonly ConcurrentDictionary<CarpenterMemoKey, StructuredTextComposition?> IngredientCache = new();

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

    public static float ComputeAvailableIngredientWidth(CarpenterMenu? menu)
    {
        if (menu == null)
            return DefaultMaxRowWidth;

        string blueprintId = menu.Blueprint?.Id ?? string.Empty;
        int descriptionWidth = LocalizedContentManager.CurrentLanguageCode switch
        {
            LocalizedContentManager.LanguageCode.es => menu.maxWidthOfDescription + 64 + (blueprintId == "Deluxe Barn" ? 96 : 0),
            LocalizedContentManager.LanguageCode.it => menu.maxWidthOfDescription + 96,
            LocalizedContentManager.LanguageCode.fr => menu.maxWidthOfDescription + 96 + (blueprintId is "Slime Hutch" or "Deluxe Coop" or "Deluxe Barn" ? 72 : 0),
            LocalizedContentManager.LanguageCode.ko => menu.maxWidthOfDescription + 96 + (blueprintId == "Slime Hutch" ? 64 : blueprintId == "Deluxe Coop" ? 96 : blueprintId == "Deluxe Barn" ? 112 : blueprintId == "Big Barn" ? 64 : 0),
            _ => menu.maxWidthOfDescription + 64
        };

        return Math.Max(1f, descriptionWidth - 116f);
    }

    public static StructuredTextComposition? BuildCarpenterIngredientComposition(
        string primaryName,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        float measuredTwoLineHeight,
        float maxRowHeight = DefaultMaxRowHeight,
        float maxWidth = DefaultMaxRowWidth,
        Func<string, float>? measureWidth = null)
    {
        Func<string, float> widthFn = measureWidth ?? (static s => s.Length * 12f);
        return BuildCarpenterIngredientComposition(
            primaryName,
            secondaryName,
            secondaryFirst,
            hideDuplicates,
            c =>
            {
                if (!c.FullText.Contains('\n'))
                    return new Vector2(widthFn(c.FullText), 32f);

                string[] parts = c.FullText.Split('\n');
                float pScale = c.PrimaryScaleFactor;
                float sScale = c.SecondaryScaleFactor;
                float w0 = widthFn(parts[0]) * (parts.Length > 0 && c.GetRoleAt(0) == FontRole.Secondary ? sScale : pScale);
                float w1 = parts.Length > 1
                    ? widthFn(parts[1]) * (c.GetRoleAt(parts[0].Length + 1) == FontRole.Secondary ? sScale : pScale)
                    : 0f;
                float lineWidth = Math.Max(w0, w1);
                float baseSum = 1f + CompactTwoLineSecondaryScale;
                float scaledSum = c.PrimaryScaleFactor + c.SecondaryScaleFactor;
                float lineHeight = measuredTwoLineHeight * Math.Max(0.84f, scaledSum / baseSum);
                return new Vector2(lineWidth, lineHeight);
            },
            maxRowHeight,
            maxWidth);
    }

    public static StructuredTextComposition? BuildCarpenterIngredientComposition(
        string primaryName,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        Func<StructuredTextComposition, Vector2> measureComposition,
        float maxRowHeight = DefaultMaxRowHeight,
        float maxWidth = DefaultMaxRowWidth,
        bool isMagical = false)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = primaryName.Trim();
        primary = primary.IsNormalized(NormalizationForm.FormC) ? primary : primary.Normalize(NormalizationForm.FormC);
        if (primary == "???")
            return null;

        string secondary = secondaryName.Trim();
        secondary = secondary.IsNormalized(NormalizationForm.FormC) ? secondary : secondary.Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, Vector2> measureFn =
            measureComposition ?? (static c => new Vector2(c.FullText.Length * 12f, 32f));

        // Account for shadow clearance (+4px on Wizard MagicalConstruction draws at iconY+24, +3px standard)
        // except when caller explicitly uses a generous custom maxRowHeight without live font metrics.
        float shadowReserve = isMagical ? 4f : 0f;
        float heightBudget = Math.Max(1f, maxRowHeight - shadowReserve);

        // Uniform 2-line vertical layout without parentheses across all CarpenterMenu ingredients.
        // Pass 1: Prefer unclipped full 2-line across progressive scale rungs.
        for (int i = 0; i < TwoLineLadder.Length; i++)
        {
            TwoLineRung rung = TwoLineLadder[i];
            StructuredTextComposition candidate = CreateCompactTwoLineComposition(
                primary,
                secondary,
                secondaryFirst,
                rung.PrimaryScale,
                rung.SecondaryScale,
                rung.DrawOffsetY,
                rung.InterLinePad);

            Vector2 size = measureFn(candidate);
            if (size.Y <= heightBudget && size.X <= maxWidth)
                return candidate;
        }

        // Pass 2: If ultra-long mod names still exceed maxWidth on every height-fitting rung,
        // apply grapheme-safe "..." clamping to whichever line(s) overflow on the tightest height-fitting rung,
        // returning null (vanilla primary only, ZERO parentheses) if still unrecoverable.
        for (int i = TwoLineLadder.Length - 1; i >= 0; i--)
        {
            StructuredTextComposition? clampedTwoLine = TryBuildCompactTwoLine(
                primary,
                secondary,
                secondaryFirst,
                TwoLineLadder[i],
                measureFn,
                heightBudget,
                maxWidth);

            if (clampedTwoLine != null)
                return clampedTwoLine;
        }

        return null;
    }

    private static StructuredTextComposition CreateCompactTwoLineComposition(
        string primary,
        string secondary,
        bool secondaryFirst,
        float primaryScaleFactor,
        float secondaryScaleFactor,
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
            PrimaryScaleFactor = primaryScaleFactor,
            SecondaryScaleFactor = secondaryScaleFactor
        };
    }

    private static StructuredTextComposition? TryBuildCompactTwoLine(
        string primary,
        string secondary,
        bool secondaryFirst,
        TwoLineRung rung,
        Func<StructuredTextComposition, Vector2> measureFn,
        float maxRowHeight,
        float maxWidth)
    {
        StructuredTextComposition minimalProbe = CreateCompactTwoLineComposition(
            ".", ".", secondaryFirst, rung.PrimaryScale, rung.SecondaryScale, rung.DrawOffsetY, rung.InterLinePad);
        Vector2 minimalSize = measureFn(minimalProbe);
        if (minimalSize.Y > maxRowHeight || minimalSize.X > maxWidth)
            return null;

        // Clamp only overflowing line(s) independently at grapheme cluster boundaries.
        string fittedPrimary = FitTwoLinePartGraphemeSafe(
            primary,
            candidate =>
            {
                StructuredTextComposition c = CreateCompactTwoLineComposition(
                    candidate, ".", secondaryFirst, rung.PrimaryScale, rung.SecondaryScale, rung.DrawOffsetY, rung.InterLinePad);
                Vector2 sz = measureFn(c);
                return sz.Y <= maxRowHeight && sz.X <= maxWidth;
            }) ?? string.Empty;

        if (fittedPrimary.Length == 0)
            return null;

        string fittedSecondary = FitTwoLinePartGraphemeSafe(
            secondary,
            candidate =>
            {
                StructuredTextComposition c = CreateCompactTwoLineComposition(
                    fittedPrimary, candidate, secondaryFirst, rung.PrimaryScale, rung.SecondaryScale, rung.DrawOffsetY, rung.InterLinePad);
                Vector2 sz = measureFn(c);
                return sz.Y <= maxRowHeight && sz.X <= maxWidth;
            }) ?? string.Empty;

        if (fittedSecondary.Length == 0)
            return null;

        StructuredTextComposition finalComp = CreateCompactTwoLineComposition(
            fittedPrimary, fittedSecondary, secondaryFirst, rung.PrimaryScale, rung.SecondaryScale, rung.DrawOffsetY, rung.InterLinePad);
        Vector2 finalSize = measureFn(finalComp);
        return finalSize.X <= maxWidth && finalSize.Y <= maxRowHeight ? finalComp : null;
    }

    private static string? FitTwoLinePartGraphemeSafe(string value, Func<string, bool> fits)
    {
        if (fits(value))
            return value;

        int[] boundaries = StringInfo.ParseCombiningCharacters(value);
        if (boundaries.Length == 0)
            return null;

        int bestBoundaryIdx = -1;
        int lo = 1;
        int hi = boundaries.Length - 1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            int charEnd = boundaries[mid];
            string prefix = value[..charEnd].TrimEnd();
            if (prefix.Length == 0)
            {
                lo = mid + 1;
                continue;
            }

            if (fits(prefix + "..."))
            {
                bestBoundaryIdx = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (bestBoundaryIdx < 1)
            return null;

        string clipped = value[..boundaries[bestBoundaryIdx]].TrimEnd();
        return clipped.Length > 0 ? clipped + "..." : null;
    }

    public static class CarpenterDrawPatch
    {
        public static void Prefix(CarpenterMenu __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() || _resolver == null || _catalog == null)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || __instance.onFarm || __instance.ingredients == null || __instance.ingredients.Count == 0)
                    return;

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
                float maxWidth = ComputeAvailableIngredientWidth(__instance);
                bool isMagical = __instance.Blueprint?.MagicalConstruction == true;
                int fontGeneration = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;

                // Resolve per DisplayName and detect collisions if two distinct ingredients share a DisplayName
                // yet produce different compositions.
                var resolvedByKey = new Dictionary<string, StructuredTextComposition?>(StringComparer.Ordinal);
                var conflictedKeys = new HashSet<string>(StringComparer.Ordinal);

                foreach (Item item in __instance.ingredients)
                {
                    if (item == null)
                        continue;

                    string displayName = item.DisplayName;
                    if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim() == "???" || conflictedKeys.Contains(displayName))
                        continue;

                    StructuredTextComposition? comp = null;
                    BilingualNamePair pair = _resolver.Resolve(item, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);
                    if (!string.IsNullOrWhiteSpace(pair.Secondary))
                    {
                        string primaryName = string.IsNullOrWhiteSpace(pair.Primary) ? displayName : pair.Primary;

                        var memoKey = new CarpenterMemoKey(
                            primaryName,
                            pair.Secondary,
                            (int)MathF.Round(maxWidth),
                            cfg.SecondaryFirst,
                            cfg.HideDuplicateNames,
                            (int)cfg.SecondaryFontSize,
                            fontGeneration,
                            isMagical);

                        if (!IngredientCache.TryGetValue(memoKey, out comp))
                        {
                            // Standard rows subtract 3px for bottom shadow; Wizard MagicalConstruction subtracts its 4px once inside BuildCarpenterIngredientComposition.
                            float rowHeightBudget = isMagical ? DefaultMaxRowHeight : DefaultMaxRowHeight - 3f;
                            comp = BuildCarpenterIngredientComposition(
                                primaryName,
                                pair.Secondary,
                                cfg.SecondaryFirst,
                                cfg.HideDuplicateNames,
                                static c => PipelineC_CraftingRecipePatch.MeasureCompositionVisualSize(Game1.dialogueFont, c, 12f),
                                rowHeightBudget,
                                maxWidth,
                                isMagical);

                            if (IngredientCache.Count >= MaxMemoEntries)
                                IngredientCache.Clear();
                            IngredientCache[memoKey] = comp;
                        }
                    }

                    if (resolvedByKey.TryGetValue(displayName, out StructuredTextComposition? existing))
                    {
                        if (!string.Equals(existing?.FullText, comp?.FullText, StringComparison.Ordinal))
                        {
                            resolvedByKey.Remove(displayName);
                            conflictedKeys.Add(displayName);
                        }
                    }
                    else
                    {
                        resolvedByKey[displayName] = comp;
                    }
                }

                bool hasAny = false;
                foreach (var kvp in resolvedByKey)
                {
                    if (kvp.Value != null)
                    {
                        hasAny = true;
                        break;
                    }
                }

                if (!hasAny)
                    return;

                __state = BilingualRenderScope.Begin();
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
                    _warnOnce?.Invoke($"PipelineC CarpenterMenu.draw error: {ex.Message}");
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
