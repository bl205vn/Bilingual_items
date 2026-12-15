using System.Runtime.CompilerServices;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Locations;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Hooks for the <see cref="LibraryMuseum"/> shelf plaque <see cref="DialogueBox"/>
/// typewriter header formatting and slicing.
/// </summary>
public static class MuseumPlaquePatch
{
    public readonly record struct PlaqueSplitResult(
        string FirstLine,
        string VisibleHeader,
        string RemainingText,
        int RemainingCharacterPosition);

    public sealed record PlaqueBinding(string VanillaHeader, StructuredTextComposition Composition);

    private static readonly ConditionalWeakTable<DialogueBox, PlaqueBinding> PlaqueDialogues = new();
    private static readonly char[] PlaqueSeparators = { '\r', '\n', '^' };

    [ThreadStatic]
    private static PlaqueBinding? _activePlaque;

    private static IItemNameResolver? _resolver;
    private static ISourceCatalog? _catalog;
    private static Func<ModConfig>? _getConfig;
    private static Func<string>? _getLiveLocale;
    private static Func<bool>? _isEnabled;
    private static Action<string>? _warnOnce;
    private static bool _loggedError;

    internal static PlaqueBinding? ActivePlaque
    {
        get => _activePlaque;
        set => _activePlaque = value;
    }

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
        new("LibraryMuseum.checkAction", typeof(LibraryMuseum), nameof(LibraryMuseum.checkAction),
            new[] { typeof(xTile.Dimensions.Location), typeof(xTile.Dimensions.Rectangle), typeof(Farmer) },
            typeof(LibraryMuseumCheckActionPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false),

        new("DialogueBox.draw", typeof(DialogueBox), nameof(DialogueBox.draw),
            new[] { typeof(SpriteBatch) },
            typeof(DialogueBoxDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    public static StructuredTextComposition? BuildMuseumPlaqueComposition(
        string primary,
        string? secondary,
        bool hideDuplicates,
        bool secondaryFirst = false)
    {
        if (string.IsNullOrWhiteSpace(primary) || string.IsNullOrWhiteSpace(secondary))
            return null;

        string trimmedPrimary = primary.Trim();
        string trimmedSecondary = secondary.Trim();
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(trimmedPrimary, trimmedSecondary))
            return null;

        const string lead = " - ";
        const string mid = " - ";
        const string trailing = " - ";

        if (!secondaryFirst)
        {
            string prefix = lead + trimmedPrimary + mid;
            string fullText = prefix + trimmedSecondary + trailing;
            var spans = new RoleSpan[]
            {
                new(0, prefix.Length, FontRole.Primary),
                new(prefix.Length, trimmedSecondary.Length, FontRole.Secondary),
                new(prefix.Length + trimmedSecondary.Length, trailing.Length, FontRole.Primary)
            };
            return new StructuredTextComposition(fullText, spans)
            {
                IsInlineSubordinate = true
            };
        }

        string swappedFull = string.Concat(lead, trimmedSecondary, mid, trimmedPrimary, trailing);
        int secStart = lead.Length;
        int midStart = secStart + trimmedSecondary.Length;
        int primStart = midStart + mid.Length;
        int trailStart = primStart + trimmedPrimary.Length;
        var swappedSpans = new RoleSpan[]
        {
            new(0, lead.Length, FontRole.Primary, IsSubordinate: false),
            new(secStart, trimmedSecondary.Length, FontRole.Secondary, IsSubordinate: false),
            new(midStart, mid.Length, FontRole.Primary, IsSubordinate: false),
            new(primStart, trimmedPrimary.Length, FontRole.Primary, IsSubordinate: true),
            new(trailStart, trailing.Length, FontRole.Primary, IsSubordinate: false)
        };
        return new StructuredTextComposition(swappedFull, swappedSpans)
        {
            SwapRoleProminence = true,
            IsInlineSubordinate = true
        };
    }

    public static StructuredTextComposition? SlicePlaqueComposition(StructuredTextComposition? composition, int visibleLength)
    {
        if (composition == null || visibleLength <= 0 || string.IsNullOrEmpty(composition.FullText))
            return null;

        if (visibleLength >= composition.FullText.Length)
            return composition;

        int safeLength = TextLayoutWrapHelper.SnapLengthToGraphemeBoundary(composition.FullText, visibleLength);
        if (safeLength <= 0)
            return null;
        if (safeLength >= composition.FullText.Length)
            return composition;

        string sliced = composition.FullText[..safeLength];
        var spans = new List<RoleSpan>(composition.Spans.Count);
        for (int i = 0; i < composition.Spans.Count; i++)
        {
            RoleSpan span = composition.Spans[i];
            if (span.Start >= safeLength)
                break;

            int clippedLen = Math.Min(span.Length, safeLength - span.Start);
            if (clippedLen > 0)
                spans.Add(new RoleSpan(span.Start, clippedLen, span.Role, span.IsSubordinate));
        }

        return new StructuredTextComposition(sliced, spans)
        {
            DrawOffsetY = composition.DrawOffsetY,
            ExtraBottomPadding = composition.ExtraBottomPadding,
            InterLinePadOverride = composition.InterLinePadOverride,
            PrimaryScaleFactor = composition.PrimaryScaleFactor,
            SecondaryScaleFactor = composition.SecondaryScaleFactor,
            SwapRoleProminence = composition.SwapRoleProminence,
            UseTightOpticalStack = composition.UseTightOpticalStack,
            IsInlineSubordinate = composition.IsInlineSubordinate,
            MaxSubordinateScaleMultiplier = composition.MaxSubordinateScaleMultiplier
        };
    }

    public static bool SplitPlaqueText(
        string? text,
        string? expectedHeader,
        int characterPosition,
        out PlaqueSplitResult result)
    {
        result = default;
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(expectedHeader))
            return false;

        if (!TryMatchWrappedHeaderLength(text, expectedHeader, out int headerEnd))
            return false;

        int sepIndex = text.IndexOfAny(PlaqueSeparators, headerEnd);
        if (sepIndex < 0)
        {
            int visLen = Math.Clamp(characterPosition, 0, text.Length);
            result = new PlaqueSplitResult(text, text[..visLen], string.Empty, 0);
            return true;
        }

        string firstLine = text[..sepIndex];
        int newlineLen = 1;
        if (text[sepIndex] == '\r' && sepIndex + 1 < text.Length && text[sepIndex + 1] == '\n')
            newlineLen = 2;

        // If a newline is immediately followed by Stardew's '^' line break marker, consume it as part of the header break.
        if (text[sepIndex] != '^' && sepIndex + newlineLen < text.Length && text[sepIndex + newlineLen] == '^')
            newlineLen++;

        int bodyStart = sepIndex + newlineLen;
        int visibleHeaderLen = Math.Clamp(characterPosition, 0, firstLine.Length);
        string visibleHeader = firstLine[..visibleHeaderLen];

        bool hasRemaining = characterPosition > bodyStart && bodyStart < text.Length;
        string remainingText = hasRemaining ? text[bodyStart..] : string.Empty;
        int remainingCharPos = hasRemaining ? characterPosition - bodyStart : 0;

        result = new PlaqueSplitResult(firstLine, visibleHeader, remainingText, remainingCharPos);
        return true;
    }

    internal static StructuredTextComposition TrimLeadingSpace(StructuredTextComposition composition)
    {
        if (composition == null || string.IsNullOrEmpty(composition.FullText) || !composition.FullText.StartsWith(' '))
            return composition!;

        var adjustedSpans = new List<RoleSpan>(composition.Spans.Count);
        for (int i = 0; i < composition.Spans.Count; i++)
        {
            RoleSpan span = composition.Spans[i];
            if (span.Start == 0)
            {
                if (span.Length > 1)
                    adjustedSpans.Add(new RoleSpan(0, span.Length - 1, span.Role, span.IsSubordinate));
            }
            else
            {
                adjustedSpans.Add(new RoleSpan(span.Start - 1, span.Length, span.Role, span.IsSubordinate));
            }
        }

        return new StructuredTextComposition(composition.FullText[1..], adjustedSpans)
        {
            DrawOffsetY = composition.DrawOffsetY,
            ExtraBottomPadding = composition.ExtraBottomPadding,
            InterLinePadOverride = composition.InterLinePadOverride,
            PrimaryScaleFactor = composition.PrimaryScaleFactor,
            SecondaryScaleFactor = composition.SecondaryScaleFactor,
            SwapRoleProminence = composition.SwapRoleProminence,
            UseTightOpticalStack = composition.UseTightOpticalStack,
            IsInlineSubordinate = composition.IsInlineSubordinate,
            MaxSubordinateScaleMultiplier = composition.MaxSubordinateScaleMultiplier
        };
    }

    internal static bool TryDrawActivePlaque(
        SpriteBatch b,
        string s,
        int x,
        int y,
        int characterPosition,
        int width,
        int height,
        float alpha,
        float layerDepth,
        bool junimoText,
        int drawBGScroll,
        string placeHolderScrollWidthText,
        Color? color,
        SpriteText.ScrollTextAlignment scrollTextAlignment)
    {
        PlaqueBinding? binding = _activePlaque;
        if (binding == null || string.IsNullOrEmpty(s))
            return false;

        if (!SplitPlaqueText(s, binding.VanillaHeader, characterPosition, out PlaqueSplitResult split))
            return false;

        if (characterPosition <= 0)
            return true;

        try
        {
            int effectiveWidth = width > 0 ? width : 1180;
            int reservedHeight = DrawPlaqueHeader(b, binding, split, x, y, characterPosition, effectiveWidth, alpha, layerDepth, color);

            if (!string.IsNullOrEmpty(split.RemainingText) && split.RemainingCharacterPosition > 0)
            {
                PlaqueBinding? prev = _activePlaque;
                _activePlaque = null;
                try
                {
                    int remainingHeight = height == 999999 || height <= 0
                        ? height
                        : Math.Max(1, height - reservedHeight);

                    SpriteText.drawString(
                        b,
                        split.RemainingText,
                        x,
                        y + reservedHeight,
                        split.RemainingCharacterPosition,
                        width,
                        remainingHeight,
                        alpha,
                        layerDepth,
                        junimoText,
                        drawBGScroll,
                        placeHolderScrollWidthText,
                        color,
                        scrollTextAlignment);
                }
                finally
                {
                    _activePlaque = prev;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            WarnOnce($"PipelineB SpriteText.drawString plaque error: {ex.Message}");
            return false;
        }
    }

    private static int DrawPlaqueHeader(
        SpriteBatch? b,
        PlaqueBinding binding,
        in PlaqueSplitResult split,
        int x,
        int y,
        int characterPosition,
        int effectiveWidth,
        float alpha,
        float layerDepth,
        Color? color)
    {
        StructuredTextComposition bilingualComp = binding.Composition;
        if (!split.FirstLine.StartsWith(' ') && bilingualComp.FullText.StartsWith(' '))
            bilingualComp = TrimLeadingSpace(bilingualComp);

        if (Game1.dialogueFont == null || b == null)
            return 40;

        int vanillaHeaderHeight = SpriteText.getHeightOfString(split.FirstLine, effectiveWidth);
        Vector2 compSize = CompositionLayout.MeasureCompositionSize(
            Game1.dialogueFont,
            bilingualComp,
            12f);

        float availableWidth = Math.Max(64f, effectiveWidth - 16f);
        float fitScale = compSize.X > availableWidth
            ? Math.Clamp(availableWidth / compSize.X, 0.70f, 1f)
            : 1f;

        int reservedHeight = Math.Max(
            Math.Max(Game1.dialogueFont.LineSpacing, vanillaHeaderHeight),
            (int)MathF.Ceiling(compSize.Y * fitScale) + 6);

        int visibleCount = characterPosition >= split.FirstLine.Length
            ? bilingualComp.FullText.Length
            : (int)Math.Ceiling(bilingualComp.FullText.Length * ((double)characterPosition / Math.Max(1, split.FirstLine.Length)));

        StructuredTextComposition? visibleComp = SlicePlaqueComposition(bilingualComp, Math.Max(1, visibleCount));
        if (visibleComp != null)
        {
            using (BilingualRenderScope.Begin())
            {
                BilingualRenderScope.RegisterScopedSubstitution(split.FirstLine, bilingualComp);
                BilingualRenderScope.RegisterScopedSubstitution(visibleComp.FullText, visibleComp);

                Vector2 headerPos = new(x, y);
                SpriteTextInterceptContext.DrawSpriteFontWithSpriteTextStyle(
                    b,
                    Game1.dialogueFont,
                    visibleComp.FullText,
                    headerPos,
                    color,
                    alpha,
                    fitScale,
                    layerDepth);
            }
        }

        return reservedHeight;
    }

    private static bool TryMatchWrappedHeaderLength(string text, string expectedHeader, out int consumedLength)
    {
        consumedLength = 0;
        if (text.StartsWith(expectedHeader, StringComparison.Ordinal))
        {
            consumedLength = expectedHeader.Length;
            return true;
        }

        int ti = 0;
        int ei = 0;

        // Game1.parseText strips leading spaces or inserts leading CR/LF when dialogueWidth == 0.
        while (ti < text.Length && text[ti] is ' ' or '\r' or '\n')
            ti++;
        while (ei < expectedHeader.Length && expectedHeader[ei] == ' ')
            ei++;

        while (ei < expectedHeader.Length && ti < text.Length)
        {
            if (text[ti] is '\r' or '\n')
            {
                while (ti < text.Length && text[ti] is '\r' or '\n')
                    ti++;
                if (expectedHeader[ei] == ' ')
                    ei++;
                continue;
            }

            if (text[ti] == expectedHeader[ei])
            {
                ti++;
                ei++;
            }
            else if (expectedHeader[ei] == ' ' && ei + 1 < expectedHeader.Length && text[ti] == expectedHeader[ei + 1])
            {
                // DialogueBox.getCurrentString strips Environment.NewLine after parseText wrapped on a space boundary.
                ei++;
            }
            else
            {
                break;
            }
        }

        // Allow optional trailing spaces before line breaks or end of header.
        if (ti >= text.Length || text[ti] is '\r' or '\n' or '^')
        {
            while (ei < expectedHeader.Length && expectedHeader[ei] == ' ')
                ei++;
        }

        if (ei != expectedHeader.Length)
            return false;

        consumedLength = ti;
        return true;
    }

    private static void WarnOnce(string message)
    {
        if (_loggedError)
            return;
        _loggedError = true;
        _warnOnce?.Invoke(message);
    }

    public static class LibraryMuseumCheckActionPatch
    {
        public static void Postfix(
            LibraryMuseum __instance,
            xTile.Dimensions.Location tileLocation,
            bool __result)
        {
            try
            {
                if (!__result || __instance == null || _isEnabled == null || !_isEnabled() ||
                    _resolver == null || _catalog == null)
                {
                    return;
                }

                if (Game1.activeClickableMenu is not DialogueBox dialogueBox || dialogueBox.dialogues.Count == 0)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null)
                    return;

                if (!__instance.museumPieces.TryGetValue(new Vector2(tileLocation.X, tileLocation.Y), out string? itemId) &&
                    !__instance.museumPieces.TryGetValue(new Vector2(tileLocation.X, tileLocation.Y - 1), out itemId))
                {
                    return;
                }

                if (string.IsNullOrWhiteSpace(itemId))
                    return;

                string qualifiedId = itemId.StartsWith("(", StringComparison.Ordinal) ? itemId : "(O)" + itemId;
                ParsedItemData data = ItemRegistry.GetDataOrErrorItem(qualifiedId);
                if (data == null || data.IsErrorItem || string.IsNullOrWhiteSpace(data.DisplayName))
                    return;

                string vanillaHeader = " - " + data.DisplayName + " - ";
                if (!TryMatchWrappedHeaderLength(dialogueBox.dialogues[0], vanillaHeader, out _))
                    return;

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
                string primaryPlaqueName = _resolver.ResolveById(data.QualifiedItemId, primarySource) ?? data.DisplayName;
                string? secondary = _resolver.ResolveById(data.QualifiedItemId, secondarySource);
                if (string.IsNullOrWhiteSpace(secondary) && cfg.FallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
                    secondary = _resolver.ResolveById(data.QualifiedItemId, SourceId.VanillaEnglish);

                StructuredTextComposition? comp = BuildMuseumPlaqueComposition(primaryPlaqueName, secondary, cfg.HideDuplicateNames, cfg.SecondaryFirst);
                if (comp == null)
                    return;

                float availableWidth = Math.Max(320f, dialogueBox.width - 36f);
                if (Game1.dialogueFont != null)
                {
                    float singleW = CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, comp, 12f).X;
                    if (singleW > availableWidth)
                        comp = CompositionLayout.WrapTwoRoleCompositionToWidth(
                            comp,
                            availableWidth,
                            c => CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, c, 12f));

                    int vanillaHeaderH = SpriteText.getHeightOfString(vanillaHeader.Trim(), Math.Max(320, dialogueBox.width - 20));
                    int bilingualHeaderH = Math.Max(Game1.dialogueFont.LineSpacing, (int)MathF.Ceiling(CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, comp, 12f).Y) + 6);
                    int extraH = Math.Max(0, bilingualHeaderH - vanillaHeaderH);
                    if (extraH > 0)
                    {
                        dialogueBox.height += extraH;
                        dialogueBox.y = Math.Max(16, dialogueBox.y - extraH);
                    }
                }

                PlaqueDialogues.AddOrUpdate(dialogueBox, new PlaqueBinding(vanillaHeader, comp));
            }
            catch (Exception ex)
            {
                WarnOnce($"PipelineB LibraryMuseum.checkAction error: {ex.Message}");
            }
        }
    }

    public static class DialogueBoxDrawPatch
    {
        public static void Prefix(DialogueBox __instance, out PlaqueBinding? __state)
        {
            __state = _activePlaque;
            if (__instance != null && PlaqueDialogues.TryGetValue(__instance, out PlaqueBinding? binding))
                _activePlaque = binding;
            else
                _activePlaque = null;
        }

        public static void Postfix(PlaqueBinding? __state) => _activePlaque = __state;

        public static Exception? Finalizer(PlaqueBinding? __state, Exception? __exception)
        {
            _activePlaque = __state;
            return __exception;
        }
    }
}
