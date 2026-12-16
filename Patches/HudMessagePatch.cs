using System.Text;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace BilingualItems.Patches;

/// <summary>
/// Hook for <see cref="HUDMessage.draw"/>.
/// Renders item-gained pickup toasts as vertical bilingual blocks inside vanilla's ribbon,
/// optically centered and wrapping cleanly without "..." truncation (LOCK-02).
/// </summary>
public static class HudMessagePatch
{
    public const float DefaultMaxWidth = 420f;
    public const float DefaultMaxInkHeight = 63f;
    public const float TextOriginToRibbonCenterY = 14f;
    private const int MaxMemoEntries = 256;

    private readonly record struct ToastRung(float Scale, float InterLinePad);

    private static readonly ToastRung[] ToastLadder =
    {
        new(1.00f, 3f),
        new(0.92f, 2f),
        new(0.84f, 2f),
        new(0.76f, 2f),
        new(0.68f, 2f)
    };

    private readonly record struct HudMemoKey(
        string MessageText,
        string Secondary,
        int MaxWidthRounded,
        bool SecondaryFirst,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

    private static readonly BoundedLruCache<HudMemoKey, StructuredTextComposition?> ToastCache = new(MaxMemoEntries);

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

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("HUDMessage.draw", typeof(HUDMessage), nameof(HUDMessage.draw),
            new[] { typeof(SpriteBatch), typeof(int), typeof(int).MakeByRefType() },
            typeof(HudMessageDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    public static float ComputeAvailableToastWidth()
    {
        try
        {
            int safeW = Utility.getSafeArea().Width;
            if (safeW > 0)
                return Math.Clamp(safeW - 180f, 320f, 640f);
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

        string primary = PatchHelpers.NormalizeNfc(messageText.Trim());
        if (primary == "???")
            return null;

        string secondary = PatchHelpers.NormalizeNfc(secondaryName.Trim());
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

        // Pass 2: Grapheme/UAX14-safe wrapping for ultra-long names that still exceed maxWidth (zero "...").
        float wrappedInkBudget = Math.Max(maxInkHeight, 72f);
        for (int i = ToastLadder.Length - 1; i >= 0; i--)
        {
            StructuredTextComposition? wrapped = TryBuildWrappedVerticalToast(
                primary,
                secondary,
                secondaryFirst,
                ToastLadder[i],
                measureFn,
                wrappedInkBudget,
                maxWidth);
            if (wrapped != null)
                return wrapped;
        }

        ToastRung floorRung = ToastLadder[^1];
        StructuredTextComposition floorBase = CreateVerticalToastComposition(
            primary, secondary, secondaryFirst, floorRung.Scale, floorRung.Scale, 0f, floorRung.InterLinePad);
        StructuredTextComposition forcedWrapped = CompositionLayout.WrapTwoRoleCompositionToWidth(
            floorBase,
            maxWidth,
            c => new Vector2(measureFn(c).Width, 24f));
        (_, float fTop, float fBot) = measureFn(forcedWrapped);
        float forcedOffsetY = MathF.Round(TextOriginToRibbonCenterY - ((fTop + fBot) * 0.5f));
        return new StructuredTextComposition(forcedWrapped.FullText, forcedWrapped.Spans)
        {
            DrawOffsetY = forcedOffsetY,
            InterLinePadOverride = floorRung.InterLinePad,
            PrimaryScaleFactor = floorRung.Scale,
            SecondaryScaleFactor = floorRung.Scale,
            UseTightOpticalStack = true,
            HonorSecondaryFontSizeOnSmallSurface = true,
            SwapRoleProminence = secondaryFirst
        };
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
        StructuredTextComposition baseComp = StructuredTextComposition.CreateTwoLine(primary, secondary, secondaryFirst);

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

    private static StructuredTextComposition? TryBuildWrappedVerticalToast(
        string primary,
        string secondary,
        bool secondaryFirst,
        ToastRung rung,
        Func<StructuredTextComposition, (float Width, float VisualTop, float VisualBottom)> measureFn,
        float maxInkHeight,
        float maxWidth)
    {
        StructuredTextComposition baseProbe = CreateVerticalToastComposition(
            primary, secondary, secondaryFirst, rung.Scale, rung.Scale, 0f, rung.InterLinePad);
        StructuredTextComposition wrapped = CompositionLayout.WrapTwoRoleCompositionToWidth(
            baseProbe,
            maxWidth,
            c => new Vector2(measureFn(c).Width, 24f));

        (float finalW, float finalTop, float finalBot) = measureFn(wrapped);
        if (finalW > maxWidth || MathF.Max(0f, finalBot - finalTop) > maxInkHeight)
            return null;

        float centeredOffsetY = MathF.Round(TextOriginToRibbonCenterY - ((finalTop + finalBot) * 0.5f));
        return new StructuredTextComposition(wrapped.FullText, wrapped.Spans)
        {
            DrawOffsetY = centeredOffsetY,
            InterLinePadOverride = rung.InterLinePad,
            PrimaryScaleFactor = rung.Scale,
            SecondaryScaleFactor = rung.Scale,
            UseTightOpticalStack = true,
            HonorSecondaryFontSizeOnSmallSurface = true,
            SwapRoleProminence = secondaryFirst
        };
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

                string renderedPrimary = !string.IsNullOrWhiteSpace(pair.Primary) &&
                    ItemNameResolver.AreEquivalentNames(messageText, __instance.messageSubject.DisplayName)
                    ? pair.Primary
                    : messageText;

                float maxWidth = ComputeAvailableToastWidth();
                int fontGeneration = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                var memoKey = new HudMemoKey(
                    renderedPrimary,
                    pair.Secondary,
                    (int)MathF.Round(maxWidth),
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    (int)cfg.SecondaryFontSize,
                    fontGeneration);

                if (!ToastCache.TryGetValue(memoKey, out StructuredTextComposition? comp))
                {
                    comp = BuildHudMessageComposition(
                        renderedPrimary,
                        pair.Secondary,
                        cfg.SecondaryFirst,
                        cfg.HideDuplicateNames,
                        static c => CompositionLayout.MeasureCompositionInkBounds(Game1.smallFont, c, 10f),
                        DefaultMaxInkHeight,
                        maxWidth);

                    ToastCache.Set(memoKey, comp);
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
