using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using StardewValley;

namespace BilingualItems.Patches;

/// <summary>
/// Phase 2 Pipeline C hook for <see cref="HUDMessage.draw"/>.
/// Renders item-gained pickup toasts as vertical 2-line bilingual blocks inside vanilla's 96px ribbon,
/// optically centered and respecting SecondaryFontSize (Small / MatchPrimary / Large) and SecondaryFirst
/// without mutating <see cref="HUDMessage.message"/> or <see cref="HUDMessage.type"/> (LOCK-02).
/// </summary>
public static class PipelineC_HudMessagePatch
{
    public const float DefaultMaxWidth = 420f;
    public const float DefaultMaxInkHeight = 60f;
    public const float TextOriginToRibbonCenterY = 14f;
    private const int MaxMemoEntries = 128;

    private readonly record struct ToastRung(float Scale, float InterLinePad);

    private static readonly ToastRung[] ToastLadder =
    {
        new(1.00f, 2f),
        new(0.92f, 2f),
        new(0.84f, 1f),
        new(0.76f, 1f),
        new(0.68f, 0f)
    };

    private readonly record struct HudMemoKey(
        string MessageText,
        string Secondary,
        int MaxWidthRounded,
        bool SecondaryFirst,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

    private static readonly ConcurrentDictionary<HudMemoKey, StructuredTextComposition?> ToastCache = new();

    private static IItemNameResolver? _resolver;
    private static ISourceCatalog? _catalog;
    private static Func<ModConfig>? _getConfig;
    private static Func<string>? _getLiveLocale;
    private static Func<bool>? _isEnabled;
    private static Action<string>? _warnOnce;
    private static bool _loggedError;

    public static void InvalidateCaches() => ToastCache.Clear();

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

    public static float ComputeAvailableToastWidth()
    {
        try
        {
            int vw = Game1.uiViewport.Width;
            if (vw > 0)
                return Math.Clamp(vw - 220f, 320f, 640f);
        }
        catch
        {
            // Headless unit test fallback
        }
        return DefaultMaxWidth;
    }

    public static StructuredTextComposition? BuildHudMessageComposition(
        string? messageText,
        string? secondaryName,
        bool hideDuplicates,
        float maxWidth = DefaultMaxWidth,
        Func<string, float>? measureWidth = null)
    {
        Func<string, float> widthFn = measureWidth ?? (static s => s.Length * 10f);
        return BuildHudMessageComposition(
            messageText,
            secondaryName,
            secondaryFirst: false,
            hideDuplicates,
            c =>
            {
                string[] parts = c.FullText.Split('\n');
                float maxW = 0f;
                int offset = 0;
                for (int i = 0; i < parts.Length; i++)
                {
                    float scale = parts[i].Length > 0 && c.GetRoleAt(offset) == FontRole.Secondary
                        ? c.SecondaryScaleFactor
                        : c.PrimaryScaleFactor;
                    float w = widthFn(parts[i]) * scale;
                    if (w > maxW) maxW = w;
                    offset += parts[i].Length + 1;
                }
                float h = parts.Length * 22f * Math.Max(c.PrimaryScaleFactor, c.SecondaryScaleFactor) +
                          (parts.Length > 1 ? (c.InterLinePadOverride ?? 2f) : 0f);
                return (maxW, 2f, 2f + h);
            },
            DefaultMaxInkHeight,
            maxWidth);
    }

    public static StructuredTextComposition? BuildHudMessageComposition(
        string? messageText,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        Func<StructuredTextComposition, (float Width, float VisualTop, float VisualBottom)> measureInkBounds,
        float maxInkHeight = DefaultMaxInkHeight,
        float maxWidth = DefaultMaxWidth)
    {
        if (string.IsNullOrWhiteSpace(messageText) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = messageText.Trim();
        primary = primary.IsNormalized(NormalizationForm.FormC) ? primary : primary.Normalize(NormalizationForm.FormC);
        if (primary == "???")
            return null;

        string secondary = secondaryName.Trim();
        secondary = secondary.IsNormalized(NormalizationForm.FormC) ? secondary : secondary.Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, (float Width, float VisualTop, float VisualBottom)> measureFn =
            measureInkBounds ?? (static c => (c.FullText.Length * 10f, 0f, 32f));

        // Pass 1: Proportional vertical 2-line ladder preserving Small / MatchPrimary / Large differentiation.
        for (int i = 0; i < ToastLadder.Length; i++)
        {
            ToastRung rung = ToastLadder[i];
            StructuredTextComposition probe = CreateVerticalToastComposition(
                primary,
                secondary,
                secondaryFirst,
                rung.Scale,
                rung.Scale,
                0f,
                rung.InterLinePad);

            (float width, float visualTop, float visualBottom) = measureFn(probe);
            float inkHeight = MathF.Max(0f, visualBottom - visualTop);
            if (inkHeight <= maxInkHeight && width <= maxWidth)
            {
                float centeredOffsetY = MathF.Round(TextOriginToRibbonCenterY - ((visualTop + visualBottom) * 0.5f));
                return CreateVerticalToastComposition(
                    primary,
                    secondary,
                    secondaryFirst,
                    rung.Scale,
                    rung.Scale,
                    centeredOffsetY,
                    rung.InterLinePad);
            }
        }

        // Pass 2: Grapheme-safe clamping for ultra-long names that still exceed maxWidth.
        for (int i = 0; i < ToastLadder.Length; i++)
        {
            StructuredTextComposition? clamped = TryBuildClampedVerticalToast(
                primary,
                secondary,
                secondaryFirst,
                ToastLadder[i],
                measureFn,
                maxInkHeight,
                maxWidth);
            if (clamped != null)
                return clamped;
        }

        return null;
    }

    private static StructuredTextComposition CreateVerticalToastComposition(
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
            SecondaryScaleFactor = secondaryScaleFactor,
            UseTightOpticalStack = true,
            HonorSecondaryFontSizeOnSmallSurface = true,
            SwapRoleProminence = secondaryFirst
        };
    }

    private static StructuredTextComposition? TryBuildClampedVerticalToast(
        string primary,
        string secondary,
        bool secondaryFirst,
        ToastRung rung,
        Func<StructuredTextComposition, (float Width, float VisualTop, float VisualBottom)> measureFn,
        float maxInkHeight,
        float maxWidth)
    {
        StructuredTextComposition minimalProbe = CreateVerticalToastComposition(
            ".", ".", secondaryFirst, rung.Scale, rung.Scale, 0f, rung.InterLinePad);
        (float minW, float minTop, float minBot) = measureFn(minimalProbe);
        if (MathF.Max(0f, minBot - minTop) > maxInkHeight || minW > maxWidth)
            return null;

        string fittedPrimary = FitToastPartGraphemeSafe(
            primary,
            candidate =>
            {
                StructuredTextComposition c = CreateVerticalToastComposition(
                    candidate, ".", secondaryFirst, rung.Scale, rung.Scale, 0f, rung.InterLinePad);
                (float w, float top, float bot) = measureFn(c);
                return MathF.Max(0f, bot - top) <= maxInkHeight && w <= maxWidth;
            }) ?? string.Empty;

        if (fittedPrimary.Length == 0)
            return null;

        string fittedSecondary = FitToastPartGraphemeSafe(
            secondary,
            candidate =>
            {
                StructuredTextComposition c = CreateVerticalToastComposition(
                    fittedPrimary, candidate, secondaryFirst, rung.Scale, rung.Scale, 0f, rung.InterLinePad);
                (float w, float top, float bot) = measureFn(c);
                return MathF.Max(0f, bot - top) <= maxInkHeight && w <= maxWidth;
            }) ?? string.Empty;

        if (fittedSecondary.Length == 0)
            return null;

        StructuredTextComposition probeFinal = CreateVerticalToastComposition(
            fittedPrimary, fittedSecondary, secondaryFirst, rung.Scale, rung.Scale, 0f, rung.InterLinePad);
        (float finalW, float finalTop, float finalBot) = measureFn(probeFinal);
        if (finalW > maxWidth || MathF.Max(0f, finalBot - finalTop) > maxInkHeight)
            return null;

        float centeredOffsetY = MathF.Round(TextOriginToRibbonCenterY - ((finalTop + finalBot) * 0.5f));
        return CreateVerticalToastComposition(
            fittedPrimary, fittedSecondary, secondaryFirst, rung.Scale, rung.Scale, centeredOffsetY, rung.InterLinePad);
    }

    private static string? FitToastPartGraphemeSafe(string value, Func<string, bool> fits)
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
            string prefix = value[..boundaries[mid]].TrimEnd();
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

    public static class HudMessageDrawPatch
    {
        public static void Prefix(HUDMessage __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() || _resolver == null || _catalog == null)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || __instance.noIcon || __instance.messageSubject == null)
                    return;

                string? messageText = __instance.message;
                if (string.IsNullOrWhiteSpace(messageText))
                    return;

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);

                BilingualNamePair pair = _resolver.Resolve(
                    __instance.messageSubject,
                    primarySource,
                    secondarySource,
                    cfg.FallbackToVanillaEnglish,
                    cfg.HideDuplicateNames);

                if (string.IsNullOrWhiteSpace(pair.Secondary))
                    return;

                float maxWidth = ComputeAvailableToastWidth();
                int fontGeneration = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                var memoKey = new HudMemoKey(
                    messageText,
                    pair.Secondary,
                    (int)MathF.Round(maxWidth),
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    (int)cfg.SecondaryFontSize,
                    fontGeneration);

                if (!ToastCache.TryGetValue(memoKey, out StructuredTextComposition? comp))
                {
                    comp = BuildHudMessageComposition(
                        messageText,
                        pair.Secondary,
                        cfg.SecondaryFirst,
                        cfg.HideDuplicateNames,
                        static c => PipelineC_CraftingRecipePatch.MeasureCompositionInkBounds(Game1.smallFont, c, 10f),
                        DefaultMaxInkHeight,
                        maxWidth);

                    if (ToastCache.Count >= MaxMemoEntries)
                        ToastCache.Clear();
                    ToastCache[memoKey] = comp;
                }

                if (comp == null)
                    return;

                __state = BilingualRenderScope.Begin();
                BilingualRenderScope.RegisterScopedSubstitution(messageText, comp);
            }
            catch (Exception ex)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    _warnOnce?.Invoke($"PipelineC HUDMessage.draw error: {ex.Message}");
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
