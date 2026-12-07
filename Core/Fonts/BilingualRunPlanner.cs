using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Xna.Framework;

namespace BilingualItems.Core.Fonts;

public sealed record FontTextRun(
    string Text,
    IBilingualFontHandle Handle,
    Vector2 Offset,
    Vector2 Size,
    float ScaleMultiplier = 1f);

public sealed record TextRunPlan(
    IReadOnlyList<FontTextRun> Runs,
    Vector2 TotalSize,
    int LineCount,
    float VisualHeight = 0f,
    float VisualTop = 0f,
    float ShiftedVisualTop = 0f,
    float ShiftedVisualBottom = 0f);

/// <summary>
/// Plans NFC-normalized, Fixed-Role text runs over abstracted <see cref="IBilingualFontHandle"/> instances
/// across .xnb and .fnt backends, with metrics-driven optical inter-line spacing,
/// bottom breathing padding, and inline midpoint alignment.
/// </summary>
public static class BilingualRunPlanner
{
    private const int MaxCacheEntries = 1024;
    private const float InterLineOpticalPad = 6f;
    private const float BottomOpticalMinSlack = 6f;
    private const float MinInterLineRatio = 0.72f;
    private const float MaxInlineShift = 22f;

    private static readonly string[] LineSplitSeparators = { "\r\n", "\r", "\n" };
    private static readonly BoundedLruCache<PlanCacheKey, TextRunPlan?> Cache = new(MaxCacheEntries);

    private readonly struct PlanCacheKey : IEquatable<PlanCacheKey>
    {
        public readonly string Text;
        public readonly IBilingualFontHandle Primary;
        public readonly IBilingualFontHandle? Secondary;
        public readonly IBilingualFontHandle? RubyPrimary;
        public readonly IBilingualFontHandle? RubySecondary;
        public readonly SecondaryFontSizeMode RubySizeMode;
        public readonly IBilingualFontHandle? PrimarySubordinate;
        public readonly int PrimarySubScaleBucket;
        public readonly int ScaleBucket;
        public readonly StructuredTextComposition? Composition;

        public PlanCacheKey(string text, StructuredTextComposition? composition, CompositionFonts fonts)
        {
            Text = text;
            Primary = fonts.Primary;
            Secondary = fonts.Secondary;
            RubyPrimary = fonts.RubyPrimary;
            RubySecondary = fonts.RubySecondary;
            RubySizeMode = fonts.RubySizeMode;
            PrimarySubordinate = fonts.PrimarySubordinate;
            PrimarySubScaleBucket = (int)MathF.Round(fonts.PrimarySubordinateScale * 100f);
            ScaleBucket = (int)MathF.Round(fonts.SecondaryScale * 100f);
            Composition = composition;
        }

        public bool Equals(PlanCacheKey other) =>
            ScaleBucket == other.ScaleBucket &&
            PrimarySubScaleBucket == other.PrimarySubScaleBucket &&
            RubySizeMode == other.RubySizeMode &&
            ReferenceEquals(Primary, other.Primary) &&
            ReferenceEquals(Secondary, other.Secondary) &&
            ReferenceEquals(PrimarySubordinate, other.PrimarySubordinate) &&
            ReferenceEquals(RubyPrimary, other.RubyPrimary) &&
            ReferenceEquals(RubySecondary, other.RubySecondary) &&
            string.Equals(Text, other.Text, StringComparison.Ordinal) &&
            CompositionsEqual(Composition, other.Composition);

        public override bool Equals(object? obj) => obj is PlanCacheKey other && Equals(other);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Text, StringComparer.Ordinal);
            hash.Add(RuntimeHelpers.GetHashCode(Primary));
            hash.Add(Secondary != null ? RuntimeHelpers.GetHashCode(Secondary) : 0);
            hash.Add(PrimarySubordinate != null ? RuntimeHelpers.GetHashCode(PrimarySubordinate) : 0);
            hash.Add(RubyPrimary != null ? RuntimeHelpers.GetHashCode(RubyPrimary) : 0);
            hash.Add(RubySecondary != null ? RuntimeHelpers.GetHashCode(RubySecondary) : 0);
            hash.Add((int)RubySizeMode);
            hash.Add(PrimarySubScaleBucket);
            hash.Add(ScaleBucket);

            if (Composition != null)
            {
                hash.Add(Composition.Spans.Count);
                hash.Add(Composition.DrawOffsetY);
                hash.Add(Composition.ExtraBottomPadding);
                hash.Add(Composition.InterLinePadOverride);
                hash.Add(Composition.PrimaryScaleFactor);
                hash.Add(Composition.SecondaryScaleFactor);
                hash.Add(Composition.SwapRoleProminence);
                hash.Add(Composition.UseExplicitDialogueSecondary);
                hash.Add(Composition.RubyMaxLineWidth);
                hash.Add(Composition.UseTightOpticalStack);
                hash.Add(Composition.HonorSecondaryFontSizeOnSmallSurface);
                hash.Add(Composition.ShadowReserveY);
                hash.Add(Composition.IsInlineSubordinate);
                hash.Add(Composition.MaxSubordinateScaleMultiplier);
                hash.Add(Composition.CenterLinesHorizontally);
                hash.Add(Composition.RubyAnnotations?.Count ?? 0);
                if (Composition.Spans.Count > 0)
                {
                    hash.Add(Composition.Spans[0]);
                    hash.Add(Composition.Spans[^1]);
                }
                if (Composition.RubyAnnotations is { Count: > 0 } rubies)
                {
                    hash.Add(rubies[0]);
                    hash.Add(rubies[^1]);
                }
            }

            return hash.ToHashCode();
        }

        private static bool CompositionsEqual(StructuredTextComposition? a, StructuredTextComposition? b)
        {
            if (ReferenceEquals(a, b))
                return true;
            if (a == null || b == null)
                return false;

            if (a.DrawOffsetY != b.DrawOffsetY ||
                a.ExtraBottomPadding != b.ExtraBottomPadding ||
                a.InterLinePadOverride != b.InterLinePadOverride ||
                a.PrimaryScaleFactor != b.PrimaryScaleFactor ||
                a.SecondaryScaleFactor != b.SecondaryScaleFactor ||
                a.SwapRoleProminence != b.SwapRoleProminence ||
                a.UseExplicitDialogueSecondary != b.UseExplicitDialogueSecondary ||
                a.RubyMaxLineWidth != b.RubyMaxLineWidth ||
                a.UseTightOpticalStack != b.UseTightOpticalStack ||
                a.HonorSecondaryFontSizeOnSmallSurface != b.HonorSecondaryFontSizeOnSmallSurface ||
                a.ShadowReserveY != b.ShadowReserveY ||
                a.IsInlineSubordinate != b.IsInlineSubordinate ||
                a.MaxSubordinateScaleMultiplier != b.MaxSubordinateScaleMultiplier ||
                a.CenterLinesHorizontally != b.CenterLinesHorizontally ||
                a.Spans.Count != b.Spans.Count ||
                (a.RubyAnnotations?.Count ?? 0) != (b.RubyAnnotations?.Count ?? 0))
            {
                return false;
            }

            for (int i = 0; i < a.Spans.Count; i++)
            {
                if (a.Spans[i] != b.Spans[i])
                    return false;
            }

            if (a.RubyAnnotations != null && b.RubyAnnotations != null)
            {
                for (int i = 0; i < a.RubyAnnotations.Count; i++)
                {
                    if (a.RubyAnnotations[i] != b.RubyAnnotations[i])
                        return false;
                }
            }
            return true;
        }
    }

    private sealed record LineBuildResult(
        List<FontTextRun> Runs,
        float LineWidth,
        float LineHeight,
        float MaxInkBottom,
        bool HasSecondaryRun,
        float MaxRubyBottom = 0f,
        float MaxRubyInkBottom = 0f,
        float MinCapTop = 0f,
        bool HasSubordinatePrimaryRun = false,
        float TightMinTop = 0f,
        float TightMaxBottom = 0f);

    public static void ClearCache() => Cache.Clear();

    public static TextRunPlan? Plan(
        string? rawText,
        IBilingualFontHandle primaryHandle,
        IBilingualFontHandle? secondaryHandle,
        float secondaryScale = 1f,
        IBilingualFontHandle? rubyPrimaryHandle = null,
        IBilingualFontHandle? rubySecondaryHandle = null,
        SecondaryFontSizeMode rubySizeMode = SecondaryFontSizeMode.Small,
        IBilingualFontHandle? primarySubordinateHandle = null,
        float primarySubordinateScale = 1f)
    {
        if (string.IsNullOrEmpty(rawText) || primaryHandle == null)
            return null;

        string resolvedText = BilingualStringTracker.ResolveEffectiveText(rawText, out StructuredTextComposition? composition);
        var fonts = new CompositionFonts(primaryHandle, secondaryHandle, secondaryScale, rubyPrimaryHandle,
            rubySecondaryHandle, rubySizeMode, primarySubordinateHandle, primarySubordinateScale);
        return PlanResolved(rawText, resolvedText, composition, fonts);
    }

    internal static TextRunPlan? PlanResolved(
        string rawText, string resolvedText, StructuredTextComposition? composition, CompositionFonts fonts)
    {
        string effectiveText;
        if (composition != null)
        {
            // Keep pre-computed RoleSpan / RubyAnnotation UTF-16 offsets intact.
            effectiveText = resolvedText;
        }
        else
        {
            effectiveText = NormalizeNfc(resolvedText);
            bool normalizedChanged = !string.Equals(rawText, effectiveText, StringComparison.Ordinal);
            if (!normalizedChanged && AllCharsSupported(effectiveText, fonts.Primary))
                return null;
        }

        return GetOrBuildPlan(effectiveText, composition, fonts);
    }

    public static TextRunPlan? PlanComposition(
        StructuredTextComposition? composition,
        IBilingualFontHandle primaryHandle,
        IBilingualFontHandle? secondaryHandle,
        float secondaryScale = 1f,
        IBilingualFontHandle? rubyPrimaryHandle = null,
        IBilingualFontHandle? rubySecondaryHandle = null,
        SecondaryFontSizeMode rubySizeMode = SecondaryFontSizeMode.Small,
        IBilingualFontHandle? primarySubordinateHandle = null,
        float primarySubordinateScale = 1f)
    {
        if (composition == null || string.IsNullOrEmpty(composition.FullText) || primaryHandle == null)
            return null;

        var fonts = new CompositionFonts(primaryHandle, secondaryHandle, secondaryScale, rubyPrimaryHandle,
            rubySecondaryHandle, rubySizeMode, primarySubordinateHandle, primarySubordinateScale);
        return GetOrBuildPlan(composition.FullText, composition, fonts);
    }

    internal static TextRunPlan? GetOrBuildPlan(
        string effectiveText, StructuredTextComposition? composition, CompositionFonts fonts)
    {
        if (effectiveText.Length == 0)
            return null;

        var cacheKey = new PlanCacheKey(effectiveText, composition, fonts);
        if (Cache.TryGetValue(cacheKey, out TextRunPlan? cached))
            return cached;

        TextRunPlan? plan = BuildPlan(effectiveText, composition, fonts);
        Cache.Set(cacheKey, plan);
        return plan;
    }

    private static string NormalizeNfc(string value) =>
        value.IsNormalized(NormalizationForm.FormC) ? value : value.Normalize(NormalizationForm.FormC);

    private static TextRunPlan? BuildPlan(string text, StructuredTextComposition? composition, CompositionFonts fonts)
    {
        bool wasMeasuring = BilingualFontRenderer.IsMeasuringActive;
        BilingualFontRenderer.IsMeasuringActive = true;
        try
        {
            string[] lines = text.Split(LineSplitSeparators, StringSplitOptions.None);
            var lineResults = new List<LineBuildResult?>(lines.Length);
            int offset = 0;

            float effectivePrimaryScale = composition?.PrimaryScaleFactor ?? 1f;
            float effectiveSecondaryScale = fonts.SecondaryScale * (composition?.SecondaryScaleFactor ?? 1f);
            float effectivePrimarySubordinateScale = fonts.PrimarySubordinateScale * (composition?.PrimaryScaleFactor ?? 1f);
            float drawOffsetY = composition?.DrawOffsetY ?? 0f;
            float extraBottomPadding = composition?.ExtraBottomPadding ?? 0f;
            float? interLinePadOverride = composition?.InterLinePadOverride;
            IReadOnlyList<RubyAnnotation>? rubyAnns = composition?.RubyAnnotations;

            for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                string line = lines[lineIdx];
                if (line.Length == 0)
                {
                    lineResults.Add(null);
                    offset += NewlineLength(text, offset);
                    continue;
                }

                List<RubyAnnotation>? lineRubies = null;
                if (rubyAnns is { Count: > 0 })
                {
                    int lineEnd = offset + line.Length;
                    for (int ri = 0; ri < rubyAnns.Count; ri++)
                    {
                        RubyAnnotation ann = rubyAnns[ri];
                        if (ann.BaseLength > 0 &&
                            ann.BaseStart >= offset &&
                            ann.BaseStart + ann.BaseLength <= lineEnd &&
                            !string.IsNullOrWhiteSpace(ann.GlossText))
                        {
                            lineRubies ??= new List<RubyAnnotation>(2);
                            lineRubies.Add(ann);
                        }
                    }
                    if (lineRubies is { Count: > 1 })
                        lineRubies.Sort(static (a, b) => a.BaseStart.CompareTo(b.BaseStart));
                }

                LineBuildResult built = lineRubies == null
                    ? BuildPlainLineResult(line, offset, fonts, effectivePrimaryScale, effectiveSecondaryScale,
                        composition, effectivePrimarySubordinateScale)
                    : BuildRubyLineResult(text, offset, offset + line.Length, lineRubies, fonts,
                        effectivePrimaryScale, effectiveSecondaryScale, composition, effectivePrimarySubordinateScale);

                lineResults.Add(built);
                offset += line.Length + NewlineLength(text, offset + line.Length);
            }

            var runs = new List<FontTextRun>();
            float currentY = 0f;
            float maxLineWidth = 0f;
            for (int i = 0; i < lineResults.Count; i++)
            {
                if (lineResults[i] is { } measuredLr && measuredLr.LineWidth > maxLineWidth)
                    maxLineWidth = measuredLr.LineWidth;
            }

            bool centerLines = composition?.CenterLinesHorizontally == true && lineResults.Count > 1;
            float maxVisualBottom = 0f;
            float firstNonEmptyVisualTop = 0f;
            bool hasFirstVisualTop = false;
            LineBuildResult? lastNonEmpty = null;
            bool tightOpticalStack = composition?.UseTightOpticalStack == true;

            for (int i = 0; i < lineResults.Count; i++)
            {
                LineBuildResult? lr = lineResults[i];
                if (lr == null)
                {
                    currentY += fonts.Primary.LineSpacing * effectivePrimaryScale;
                    continue;
                }

                if (!hasFirstVisualTop)
                {
                    hasFirstVisualTop = true;
                    firstNonEmptyVisualTop = currentY + lr.MinCapTop;
                }

                float centerOffsetX = centerLines && lr.MaxRubyBottom <= 0f && lr.LineWidth < maxLineWidth
                    ? MathF.Round((maxLineWidth - lr.LineWidth) * 0.5f)
                    : 0f;

                for (int r = 0; r < lr.Runs.Count; r++)
                {
                    FontTextRun run = lr.Runs[r];
                    float runVisualBottom = currentY + run.Offset.Y + (run.Handle.OpticalMetrics.InkBottom * run.ScaleMultiplier);
                    if (runVisualBottom > maxVisualBottom)
                        maxVisualBottom = runVisualBottom;

                    runs.Add(run with { Offset = new Vector2(run.Offset.X + centerOffsetX, run.Offset.Y + currentY + drawOffsetY) });
                }

                if (lr.TightMaxBottom > 0f && currentY + lr.TightMaxBottom > maxVisualBottom)
                    maxVisualBottom = currentY + lr.TightMaxBottom;

                if (lr.MaxRubyInkBottom > 0f && currentY + lr.MaxRubyInkBottom + 3f > maxVisualBottom)
                    maxVisualBottom = currentY + lr.MaxRubyInkBottom + 3f;

                float advanceY = ComputeLineAdvanceY(lr, i + 1 < lineResults.Count ? lineResults[i + 1] : null, tightOpticalStack, interLinePadOverride);
                currentY += advanceY;
                lastNonEmpty = lr;
            }

            if (extraBottomPadding > 0f)
            {
                currentY += extraBottomPadding;
            }
            else if (lines.Length >= 2 && lastNonEmpty is { MaxRubyBottom: 0f } &&
                     (lastNonEmpty.HasSecondaryRun || (composition?.SwapRoleProminence == true && lastNonEmpty.HasSubordinatePrimaryRun)))
            {
                // Add subtle bottom optical padding when the final line in a multi-line bilingual block uses a secondary/subordinate font
                float slack = MathF.Max(0f, lastNonEmpty.LineHeight - lastNonEmpty.MaxInkBottom);
                if (slack < BottomOpticalMinSlack)
                    currentY += Math.Clamp(BottomOpticalMinSlack - slack, 0f, BottomOpticalMinSlack);
            }

            float visualHeight = maxVisualBottom > 0f ? maxVisualBottom : currentY;
            float shadowReserveY = composition?.ShadowReserveY ?? 0f;
            float shiftedVisualTop = firstNonEmptyVisualTop + drawOffsetY;
            float shiftedVisualBottom = visualHeight + drawOffsetY + shadowReserveY;
            return new TextRunPlan(
                runs,
                new Vector2(maxLineWidth, currentY),
                lines.Length,
                visualHeight,
                firstNonEmptyVisualTop,
                shiftedVisualTop,
                shiftedVisualBottom);
        }
        finally
        {
            BilingualFontRenderer.IsMeasuringActive = wasMeasuring;
        }
    }

    private static LineBuildResult BuildPlainLineResult(
        string line,
        int offset,
        CompositionFonts fonts,
        float effectivePrimaryScale,
        float effectiveSecondaryScale,
        StructuredTextComposition? composition,
        float effectivePrimarySubordinateScale)
    {
        List<FontTextRun> lineRuns = PlanLineFontRuns(line, offset, fonts.Primary, fonts.Secondary, effectivePrimaryScale, effectiveSecondaryScale, composition, fonts.PrimarySubordinate, effectivePrimarySubordinateScale);
        IBilingualFontHandle alignmentRef = composition?.SwapRoleProminence == true && fonts.Secondary != null
            ? fonts.Secondary
            : fonts.Primary;
        ApplyInlineOpticalAlignment(lineRuns, alignmentRef, fonts.Primary);

        float lineWidth = 0f;
        float lineHeight = 0f;
        float maxInkBottom = 0f;
        float minCapTop = float.MaxValue;
        float tightMinTop = float.MaxValue;
        float tightMaxBottom = 0f;
        bool hasSecondary = false;
        bool hasSubordinatePrimary = false;

        if (composition?.SwapRoleProminence == true)
        {
            for (int c = 0; c < line.Length; c++)
            {
                (FontRole r, bool isSub) = composition.GetSpanAt(offset + c);
                if (r == FontRole.Primary && isSub)
                {
                    hasSubordinatePrimary = true;
                    break;
                }
            }
        }

        for (int i = 0; i < lineRuns.Count; i++)
        {
            FontTextRun r = lineRuns[i];
            float rightEdge = r.Offset.X + r.Size.X;
            if (rightEdge > lineWidth) lineWidth = rightEdge;
            float h = MathF.Max(r.Size.Y, r.Handle.LineSpacing * r.ScaleMultiplier);
            if (h > lineHeight) lineHeight = h;

            float inkB = r.Offset.Y + (r.Handle.OpticalMetrics.InkBottom * r.ScaleMultiplier);
            if (inkB > maxInkBottom) maxInkBottom = inkB;

            float capT = r.Offset.Y + (r.Handle.OpticalMetrics.CapTop * r.ScaleMultiplier);
            if (capT < minCapTop) minCapTop = capT;

            float runTightBottom = ContainsThaiBelowVowel(r.Text)
                ? MathF.Max(inkB, r.Offset.Y + (r.Handle.LineSpacing * 0.96f * r.ScaleMultiplier))
                : inkB;
            if (runTightBottom > tightMaxBottom) tightMaxBottom = runTightBottom;

            float runTightTop = ContainsThaiAboveMark(r.Text)
                ? MathF.Min(capT, r.Offset.Y + (r.Handle.LineSpacing * 0.04f * r.ScaleMultiplier))
                : capT;
            if (runTightTop < tightMinTop) tightMinTop = runTightTop;

            if (fonts.Secondary != null && ReferenceEquals(r.Handle, fonts.Secondary))
                hasSecondary = true;
        }

        if (lineHeight <= 0f) lineHeight = fonts.Primary.LineSpacing * effectivePrimaryScale;
        if (minCapTop == float.MaxValue) minCapTop = fonts.Primary.OpticalMetrics.CapTop * effectivePrimaryScale;
        if (tightMinTop == float.MaxValue) tightMinTop = minCapTop;
        return new LineBuildResult(lineRuns, lineWidth, lineHeight, maxInkBottom, hasSecondary, MinCapTop: minCapTop, HasSubordinatePrimaryRun: hasSubordinatePrimary, TightMinTop: tightMinTop, TightMaxBottom: tightMaxBottom);
    }

    private sealed class PlacedRubyItem
    {
        public float BaseInkLeftX { get; }
        public float BaseInkRightX { get; }
        public List<FontTextRun> Runs { get; }
        public float Width { get; private set; }
        public float RubyInkLeft { get; private set; }
        public float RubyInkRight { get; private set; }

        public PlacedRubyItem(
            float baseInkLeftX,
            float baseInkRightX,
            List<FontTextRun> runs,
            float width,
            float rubyInkLeft,
            float rubyInkRight)
        {
            BaseInkLeftX = baseInkLeftX;
            BaseInkRightX = baseInkRightX;
            Runs = runs;
            Width = width;
            RubyInkLeft = rubyInkLeft;
            RubyInkRight = rubyInkRight;
        }

        public float BaseCenterX => (BaseInkLeftX + BaseInkRightX) * 0.5f;

        public float RubyInkCenterOffset => (RubyInkLeft + RubyInkRight) * 0.5f;

        public void ScaleInPlace(float factor)
        {
            if (factor >= 0.999f || factor <= 0f)
                return;

            for (int i = 0; i < Runs.Count; i++)
            {
                FontTextRun r = Runs[i];
                Runs[i] = r with
                {
                    Offset = new Vector2(r.Offset.X * factor, r.Offset.Y * factor),
                    Size = r.Size * factor,
                    ScaleMultiplier = r.ScaleMultiplier * factor
                };
            }

            Width *= factor;
            RubyInkLeft *= factor;
            RubyInkRight *= factor;
        }
    }

    internal static float ResolveRubyScale(
        SecondaryFontSizeMode rubySizeMode,
        IBilingualFontHandle baseRefHandle,
        float baseRefScale,
        IBilingualFontHandle rubyHandle,
        float fitScale)
    {
        float baseVisualH = baseRefHandle.OpticalMetrics.EffectiveBodyHeight * baseRefScale;
        float rubyVisualH = rubyHandle.OpticalMetrics.EffectiveBodyHeight;
        float baseScale = 1f;

        if (baseVisualH > 0.5f && rubyVisualH > 0.5f)
        {
            switch (rubySizeMode)
            {
                case SecondaryFontSizeMode.Small:
                {
                    float ratio = rubyVisualH / baseVisualH;
                    baseScale = (ratio >= 0.55f && ratio <= 0.78f)
                        ? 1f
                        : Math.Clamp((baseVisualH * 0.72f) / rubyVisualH, 0.48f, 1.0f);
                    break;
                }
                case SecondaryFontSizeMode.Large:
                {
                    float ratio = rubyVisualH / baseVisualH;
                    baseScale = (ratio >= 1.15f && ratio <= 1.24f)
                        ? 1f
                        : Math.Clamp((baseVisualH * 1.18f) / rubyVisualH, 0.65f, 1.38f);
                    break;
                }
                default:
                {
                    float raw = baseVisualH / rubyVisualH;
                    baseScale = MathF.Abs(raw - 1f) <= 0.06f
                        ? 1f
                        : Math.Clamp(raw, 0.55f, 1.28f);
                    break;
                }
            }
        }
        else if (rubySizeMode == SecondaryFontSizeMode.Large)
        {
            baseScale = 1.18f;
        }

        return Math.Clamp(baseScale * fitScale, 0.35f, 1.38f);
    }

    private static LineBuildResult BuildRubyLineResult(
        string fullText,
        int lineStart,
        int lineEnd,
        List<RubyAnnotation> lineRubies,
        CompositionFonts fonts,
        float effectivePrimaryScale,
        float effectiveSecondaryScale,
        StructuredTextComposition? composition,
        float effectivePrimarySubordinateScale)
    {
        var baseRuns = new List<FontTextRun>();
        var rubyItems = new List<PlacedRubyItem>(lineRubies.Count);
        float cursorX = 0f;
        int localPos = lineStart;
        float fitScale = composition?.SecondaryScaleFactor ?? 1f;

        for (int ri = 0; ri < lineRubies.Count; ri++)
        {
            RubyAnnotation ann = lineRubies[ri];
            if (ann.BaseStart < localPos)
                continue; // skip overlapping annotation defensively

            if (ann.BaseStart > localPos)
            {
                string plainSlice = fullText.Substring(localPos, ann.BaseStart - localPos);
                List<FontTextRun> sliceRuns = PlanLineFontRuns(
                    plainSlice, localPos, fonts.Primary, fonts.Secondary,
                    effectivePrimaryScale, effectiveSecondaryScale, composition, fonts.PrimarySubordinate, effectivePrimarySubordinateScale);
                cursorX += AppendShiftedRuns(baseRuns, sliceRuns, cursorX);
            }

            string baseSlice = fullText.Substring(ann.BaseStart, ann.BaseLength);
            List<FontTextRun> annBaseRuns = PlanLineFontRuns(
                baseSlice, ann.BaseStart, fonts.Primary, fonts.Secondary,
                effectivePrimaryScale, effectiveSecondaryScale, composition, fonts.PrimarySubordinate, effectivePrimarySubordinateScale);
            float baseW = SumRunWidths(annBaseRuns);

            float baseStartX = cursorX;
            float baseEndX = cursorX + baseW;
            (float baseRelInkL, float baseRelInkR) = MeasureRunsHorizontalInkBounds(annBaseRuns, baseW);
            cursorX += AppendShiftedRuns(baseRuns, annBaseRuns, cursorX);

            IBilingualFontHandle baseRefHandle = annBaseRuns.Count > 0 ? annBaseRuns[0].Handle : fonts.Primary;
            float baseRefScale = annBaseRuns.Count > 0 ? annBaseRuns[0].ScaleMultiplier : effectivePrimaryScale;

            IBilingualFontHandle rHandle = ann.GlossRole == FontRole.Secondary
                ? (fonts.RubySecondary ?? fonts.Secondary ?? fonts.Primary)
                : (fonts.RubyPrimary ?? fonts.Primary);

            IBilingualFontHandle glossFallbackHandle = ann.GlossRole == FontRole.Secondary
                ? (fonts.Secondary ?? fonts.Primary)
                : fonts.Primary;

            float effectiveRubyScale = ResolveRubyScale(fonts.RubySizeMode, baseRefHandle, baseRefScale, rHandle, fitScale);
            float fallbackRubyScale = ResolveRubyScale(fonts.RubySizeMode, baseRefHandle, baseRefScale, glossFallbackHandle, fitScale);

            string normalizedGloss = NormalizeNfc(ann.GlossText.Trim());
            List<FontTextRun> glossRuns = PlanLineFontRuns(
                normalizedGloss, 0, rHandle, glossFallbackHandle,
                effectiveRubyScale, fallbackRubyScale, composition: null);
            float rubyW = SumRunWidths(glossRuns);
            (float rubyInkL, float rubyInkR) = MeasureRunsHorizontalInkBounds(glossRuns, rubyW);

            rubyItems.Add(new PlacedRubyItem(
                baseStartX + baseRelInkL,
                MathF.Max(baseStartX + baseRelInkL, baseStartX + baseRelInkR),
                glossRuns,
                rubyW,
                rubyInkL,
                rubyInkR));
            localPos = ann.BaseStart + ann.BaseLength;
        }

        if (localPos < lineEnd)
        {
            string tailSlice = fullText.Substring(localPos, lineEnd - localPos);
            List<FontTextRun> tailRuns = PlanLineFontRuns(
                tailSlice, localPos, fonts.Primary, fonts.Secondary,
                effectivePrimaryScale, effectiveSecondaryScale, composition, fonts.PrimarySubordinate, effectivePrimarySubordinateScale);
            cursorX += AppendShiftedRuns(baseRuns, tailRuns, cursorX);
        }

        IBilingualFontHandle alignRef = composition?.SwapRoleProminence == true && fonts.Secondary != null
            ? fonts.Secondary
            : fonts.Primary;
        ApplyInlineOpticalAlignment(baseRuns, alignRef, fonts.Primary);

        float lineWidth = cursorX;
        float lineHeight = 0f;
        float maxInkBottom = 0f;
        float minCapTop = float.MaxValue;
        bool hasSecondary = false;

        for (int i = 0; i < baseRuns.Count; i++)
        {
            FontTextRun r = baseRuns[i];
            float rightEdge = r.Offset.X + r.Size.X;
            if (rightEdge > lineWidth) lineWidth = rightEdge;

            float h = MathF.Max(r.Size.Y, r.Handle.LineSpacing * r.ScaleMultiplier);
            if (h > lineHeight) lineHeight = h;

            float inkB = r.Offset.Y + (r.Handle.OpticalMetrics.InkBottom * r.ScaleMultiplier);
            if (inkB > maxInkBottom) maxInkBottom = inkB;

            float capT = r.Offset.Y + (r.Handle.OpticalMetrics.CapTop * r.ScaleMultiplier);
            if (capT < minCapTop) minCapTop = capT;

            if (fonts.Secondary != null && ReferenceEquals(r.Handle, fonts.Secondary))
                hasSecondary = true;
        }

        if (lineHeight <= 0f) lineHeight = fonts.Primary.LineSpacing * effectivePrimaryScale;
        if (maxInkBottom <= 0f) maxInkBottom = fonts.Primary.OpticalMetrics.InkBottom * effectivePrimaryScale;
        if (minCapTop == float.MaxValue) minCapTop = fonts.Primary.OpticalMetrics.CapTop * effectivePrimaryScale;

        // True Ruby Overhang placement:
        // 1. Primary sentence runs are never shifted, stretched, or resized.
        // 2. Each 1-line ruby centers optically on its base word's horizontal glyph ink bounds.
        // 3. Left/right box edges [0, maxRight] clamp horizontally without wrapping or clipping.
        // 4. If a single ruby exceeds maxRight or adjacent rubies still collide after gentle horizontal shifting,
        //    scale down only the affected ruby/cluster locally.
        const float minRubyGap = 8f;
        float maxRight = composition?.RubyMaxLineWidth > 0f
            ? composition.RubyMaxLineWidth
            : float.PositiveInfinity;

        float[] starts = PlaceAndResolveRubyLineCollisions(rubyItems, maxRight, minRubyGap);

        float rubyTopY = MathF.Ceiling(maxInkBottom + 2f);
        float maxRubyBottom = 0f;
        float maxRubyInkBottom = 0f;

        for (int i = 0; i < rubyItems.Count; i++)
        {
            PlacedRubyItem item = rubyItems[i];
            float startX = starts[i];
            for (int r = 0; r < item.Runs.Count; r++)
            {
                FontTextRun rr = item.Runs[r];
                float runX = startX + rr.Offset.X;
                float rightEdge = runX + rr.Size.X;
                if (rightEdge > lineWidth) lineWidth = rightEdge;

                float rrInkBottom = rubyTopY + rr.Offset.Y + (rr.Handle.OpticalMetrics.InkBottom * rr.ScaleMultiplier);
                float rrLineBottom = rubyTopY + rr.Offset.Y + (rr.Handle.LineSpacing * rr.ScaleMultiplier);
                float rrBottom = MathF.Max(rrInkBottom + 3f, rrLineBottom);

                if (rrInkBottom > maxRubyInkBottom) maxRubyInkBottom = rrInkBottom;
                if (rrBottom > maxRubyBottom) maxRubyBottom = rrBottom;

                baseRuns.Add(rr with { Offset = new Vector2(runX, rr.Offset.Y + rubyTopY) });
            }
        }

        return new LineBuildResult(baseRuns, lineWidth, lineHeight, maxInkBottom, hasSecondary, maxRubyBottom, maxRubyInkBottom, minCapTop, TightMinTop: minCapTop, TightMaxBottom: maxInkBottom);
    }

    private static (float InkLeft, float InkRight) MeasureRunsHorizontalInkBounds(List<FontTextRun> runs, float totalWidth)
    {
        if (runs.Count == 0 || totalWidth <= 0f)
            return (0f, totalWidth);

        float minInk = float.MaxValue;
        float maxInk = float.MinValue;
        for (int i = 0; i < runs.Count; i++)
        {
            FontTextRun r = runs[i];
            (float relL, float relR) = r.Handle.MeasureHorizontalInkBounds(r.Text);
            if (relR > relL)
            {
                float absL = r.Offset.X + (relL * r.ScaleMultiplier);
                float absR = r.Offset.X + (relR * r.ScaleMultiplier);
                if (absL < minInk) minInk = absL;
                if (absR > maxInk) maxInk = absR;
            }
        }

        return minInk < maxInk ? (minInk, maxInk) : (0f, totalWidth);
    }

    private static float[] PlaceAndResolveRubyLineCollisions(
        List<PlacedRubyItem> rubyItems,
        float maxRight,
        float minRubyGap)
    {
        int count = rubyItems.Count;
        if (count == 0)
            return Array.Empty<float>();

        bool hasBoxBound = !float.IsPositiveInfinity(maxRight) && maxRight > 0f;
        bool hasMultiWordRuby = false;
        if (hasBoxBound && count >= 2)
        {
            for (int i = 0; i < count; i++)
            {
                for (int r = 0; r < rubyItems[i].Runs.Count; r++)
                {
                    if (rubyItems[i].Runs[r].Text.IndexOf(' ') >= 0)
                    {
                        hasMultiWordRuby = true;
                        break;
                    }
                }
                if (hasMultiWordRuby)
                    break;
            }
        }
        if (hasMultiWordRuby)
            minRubyGap = MathF.Max(minRubyGap, 18f);

        // 1. Clamp any single oversized ruby that exceeds the entire box width by locally scaling only that ruby.
        if (hasBoxBound)
        {
            for (int i = 0; i < count; i++)
            {
                if (rubyItems[i].Width > maxRight)
                    rubyItems[i].ScaleInPlace(Math.Clamp(maxRight / rubyItems[i].Width, 0.35f, 1f));
            }
        }

        // 2. If multiple rubies' combined width + gaps exceed the whole box width, scale them down proportionally first.
        if (hasBoxBound && count >= 2)
        {
            float sumW = 0f;
            for (int i = 0; i < count; i++)
                sumW += rubyItems[i].Width;
            float totalGap = (count - 1) * minRubyGap;
            if (sumW + totalGap > maxRight)
            {
                float avail = MathF.Max(16f, maxRight - totalGap);
                float lineFactor = Math.Clamp(avail / sumW, 0.35f, 1f);
                for (int i = 0; i < count; i++)
                    rubyItems[i].ScaleInPlace(lineFactor);
            }
        }

        var starts = new float[count];
        ComputeCenteredClampedStarts(rubyItems, starts, maxRight);
        if (count < 2)
            return starts;

        NudgeRubyStartsWithinEnvelope(rubyItems, starts, maxRight, minRubyGap, limitDriftToBase: hasBoxBound);

        // 3. Local collision fallback: if any contiguous cluster still overlaps (because shifting further would
        //    push rubies off their base words or out of [0, maxRight]), downscale only the colliding cluster.
        for (int pass = 0; pass < 3; pass++)
        {
            int cStart = -1;
            int cEnd = -1;
            for (int i = 1; i < count; i++)
            {
                if (starts[i] < starts[i - 1] + rubyItems[i - 1].Width + minRubyGap - 0.1f)
                {
                    if (cStart < 0) cStart = i - 1;
                    cEnd = i;
                }
                else if (cStart >= 0)
                {
                    break;
                }
            }

            if (cStart < 0)
                break;

            float leftLimit = cStart > 0
                ? starts[cStart - 1] + rubyItems[cStart - 1].Width + minRubyGap
                : (hasBoxBound ? GetMinAnchoredStart(rubyItems[cStart], maxRight) : 0f);
            float rightLimit = cEnd + 1 < count
                ? starts[cEnd + 1] - minRubyGap
                : (hasBoxBound ? GetMaxAnchoredEnd(rubyItems[cEnd], maxRight) : maxRight);

            if (!float.IsFinite(rightLimit) || rightLimit <= leftLimit)
                rightLimit = hasBoxBound ? maxRight : leftLimit + 200f;

            float clusterGaps = (cEnd - cStart) * minRubyGap;
            float availClusterWidth = MathF.Max(16f, rightLimit - leftLimit - clusterGaps);
            float clusterSumW = 0f;
            for (int k = cStart; k <= cEnd; k++)
                clusterSumW += rubyItems[k].Width;

            float clusterScale = clusterSumW > availClusterWidth
                ? Math.Clamp(availClusterWidth / clusterSumW, 0.38f, 0.94f)
                : 0.90f;

            for (int k = cStart; k <= cEnd; k++)
                rubyItems[k].ScaleInPlace(clusterScale);

            ComputeCenteredClampedStarts(rubyItems, starts, maxRight);
            NudgeRubyStartsWithinEnvelope(rubyItems, starts, maxRight, minRubyGap, limitDriftToBase: false);
        }

        return starts;
    }

    private static void ComputeCenteredClampedStarts(List<PlacedRubyItem> rubyItems, float[] starts, float maxRight)
    {
        bool hasBoxBound = !float.IsPositiveInfinity(maxRight);
        for (int i = 0; i < rubyItems.Count; i++)
        {
            PlacedRubyItem item = rubyItems[i];
            float startX = MathF.Round(item.BaseCenterX - item.RubyInkCenterOffset);
            if (startX < 0f)
                startX = 0f;
            if (hasBoxBound && startX + item.Width > maxRight)
                startX = MathF.Max(0f, maxRight - item.Width);
            starts[i] = startX;
        }
    }

    private static float GetMinAnchoredStart(PlacedRubyItem item, float maxRight)
    {
        float maxDrift = MathF.Max(40f, item.Width * 0.65f);
        float minByAnchor = item.BaseCenterX - item.Width + 4f - (maxDrift * 0.25f);
        return Math.Clamp(MathF.Min(item.BaseInkLeftX - maxDrift, minByAnchor), 0f, MathF.Max(0f, maxRight - item.Width));
    }

    private static float GetMaxAnchoredEnd(PlacedRubyItem item, float maxRight)
    {
        float maxDrift = MathF.Max(40f, item.Width * 0.65f);
        float maxByAnchor = item.BaseCenterX + item.Width - 4f + (maxDrift * 0.25f);
        return Math.Clamp(MathF.Max(item.BaseInkRightX + maxDrift, maxByAnchor), item.Width, maxRight);
    }

    private static void NudgeRubyStartsWithinEnvelope(
        List<PlacedRubyItem> rubyItems,
        float[] starts,
        float maxRight,
        float minRubyGap,
        bool limitDriftToBase)
    {
        int rubyCount = rubyItems.Count;
        bool hasBoxBound = !float.IsPositiveInfinity(maxRight);
        var minStart = new float[rubyCount];
        minStart[0] = limitDriftToBase && hasBoxBound ? GetMinAnchoredStart(rubyItems[0], maxRight) : 0f;
        for (int i = 1; i < rubyCount; i++)
        {
            float floor = minStart[i - 1] + rubyItems[i - 1].Width + minRubyGap;
            float anchorFloor = limitDriftToBase && hasBoxBound ? GetMinAnchoredStart(rubyItems[i], maxRight) : 0f;
            minStart[i] = MathF.Max(floor, anchorFloor);
        }

        for (int i = 1; i < rubyCount; i++)
        {
            float prevEnd = starts[i - 1] + rubyItems[i - 1].Width + minRubyGap;
            if (starts[i] < prevEnd)
            {
                float overlap = prevEnd - starts[i];
                float prevFloor = i >= 2
                    ? MathF.Max(minStart[i - 1], starts[i - 2] + rubyItems[i - 2].Width + minRubyGap)
                    : minStart[0];
                float leftSlack = MathF.Max(0f, starts[i - 1] - prevFloor);
                float shiftLeft = MathF.Min(leftSlack, MathF.Ceiling(overlap * 0.5f));
                starts[i - 1] -= shiftLeft;
                starts[i] += overlap - shiftLeft;

                if (limitDriftToBase && hasBoxBound)
                {
                    float maxAnchoredStart = MathF.Max(0f, GetMaxAnchoredEnd(rubyItems[i], maxRight) - rubyItems[i].Width);
                    if (starts[i] > maxAnchoredStart)
                        starts[i] = maxAnchoredStart;
                }
            }
        }

        if (hasBoxBound && starts[rubyCount - 1] + rubyItems[rubyCount - 1].Width > maxRight)
        {
            float limitRight = maxRight;
            for (int i = rubyCount - 1; i >= 0; i--)
            {
                if (starts[i] + rubyItems[i].Width > limitRight)
                    starts[i] = MathF.Max(minStart[i], limitRight - rubyItems[i].Width);
                limitRight = starts[i] - minRubyGap;
            }
        }
    }

    private static bool ContainsThaiBelowVowel(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is '\u0E38' or '\u0E39' or '\u0E3A')
                return true;
        }
        return false;
    }

    private static bool ContainsThaiAboveMark(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch is '\u0E31' or (>= '\u0E34' and <= '\u0E37') or (>= '\u0E47' and <= '\u0E4E'))
                return true;
        }
        return false;
    }

    private static float SumRunWidths(List<FontTextRun> runs) =>
        runs.Count == 0 ? 0f : runs[^1].Offset.X + runs[^1].Size.X;

    private static float AppendShiftedRuns(List<FontTextRun> target, List<FontTextRun> source, float deltaX)
    {
        for (int i = 0; i < source.Count; i++)
        {
            FontTextRun r = source[i];
            target.Add(r with { Offset = new Vector2(r.Offset.X + deltaX, r.Offset.Y) });
        }
        return SumRunWidths(source);
    }

    private static bool HasDifferentLineHandles(LineBuildResult a, LineBuildResult b)
    {
        if (a.Runs.Count == 0 || b.Runs.Count == 0)
            return false;
        return !ReferenceEquals(a.Runs[0].Handle, b.Runs[0].Handle);
    }

    private static float ComputeLineAdvanceY(
        LineBuildResult lr,
        LineBuildResult? nextNonEmpty,
        bool tightOpticalStack,
        float? interLinePadOverride)
    {
        float advanceY = lr.LineHeight;
        if (nextNonEmpty != null && tightOpticalStack)
        {
            float pad = MathF.Max(2f, interLinePadOverride ?? 2f);
            float effBottom = MathF.Max(lr.MaxInkBottom, lr.TightMaxBottom);
            float effNextTop = nextNonEmpty.TightMinTop < nextNonEmpty.MinCapTop ? nextNonEmpty.TightMinTop : nextNonEmpty.MinCapTop;
            float desired = MathF.Ceiling(effBottom - effNextTop + pad);
            float lineInkSpan = MathF.Max(8f, effBottom - MathF.Min(lr.MinCapTop, lr.TightMinTop));
            advanceY = Math.Clamp(desired, MathF.Max(8f, lineInkSpan * 0.85f), MathF.Max(lr.LineHeight, desired));
        }
        else if (nextNonEmpty != null && (HasDifferentLineHandles(lr, nextNonEmpty) || interLinePadOverride.HasValue))
        {
            float pad = interLinePadOverride ?? InterLineOpticalPad;
            float minRatio = interLinePadOverride.HasValue ? 0.50f : MinInterLineRatio;
            advanceY = Math.Clamp(
                MathF.Ceiling(lr.MaxInkBottom + pad),
                lr.LineHeight * minRatio,
                lr.LineHeight);
        }

        if (lr.MaxRubyBottom > 0f)
        {
            float rubyMinAdvance;
            if (nextNonEmpty != null)
            {
                float nextTop = MathF.Min(nextNonEmpty.MinCapTop, nextNonEmpty.TightMinTop);
                float inkClearAdvance = MathF.Ceiling(lr.MaxRubyInkBottom + 8f - MathF.Max(0f, nextTop));
                rubyMinAdvance = MathF.Max(MathF.Ceiling(lr.MaxRubyBottom + 4f), inkClearAdvance);
            }
            else
            {
                rubyMinAdvance = MathF.Max(MathF.Ceiling(lr.MaxRubyBottom), MathF.Ceiling(lr.MaxRubyInkBottom + 8f));
            }

            if (rubyMinAdvance > advanceY)
                advanceY = rubyMinAdvance;
        }

        return advanceY;
    }

    private static void ApplyInlineOpticalAlignment(
        List<FontTextRun> lineRuns,
        IBilingualFontHandle preferredRefHandle,
        IBilingualFontHandle fallbackRefHandle)
    {
        if (lineRuns.Count < 2)
            return;

        FontTextRun? refRun = null;
        bool hasDifferentHandleOrScale = false;
        for (int i = 0; i < lineRuns.Count; i++)
        {
            FontTextRun r = lineRuns[i];
            if (ReferenceEquals(r.Handle, preferredRefHandle))
                refRun ??= r;
            else
                hasDifferentHandleOrScale = true;
        }

        if (refRun == null && !ReferenceEquals(preferredRefHandle, fallbackRefHandle))
        {
            for (int i = 0; i < lineRuns.Count; i++)
            {
                FontTextRun r = lineRuns[i];
                if (ReferenceEquals(r.Handle, fallbackRefHandle))
                    refRun ??= r;
            }
        }

        if (refRun == null)
            return;

        if (!hasDifferentHandleOrScale)
        {
            for (int i = 0; i < lineRuns.Count; i++)
            {
                if (MathF.Abs(lineRuns[i].ScaleMultiplier - refRun.ScaleMultiplier) > 0.001f)
                {
                    hasDifferentHandleOrScale = true;
                    break;
                }
            }
        }

        if (!hasDifferentHandleOrScale)
            return;

        FontOpticalMetrics refMetrics = refRun.Handle.OpticalMetrics;
        float refAnchor = refMetrics.OpticalAlignmentAnchor * refRun.ScaleMultiplier;

        for (int i = 0; i < lineRuns.Count; i++)
        {
            FontTextRun run = lineRuns[i];
            if (ReferenceEquals(run.Handle, refRun.Handle) &&
                MathF.Abs(run.ScaleMultiplier - refRun.ScaleMultiplier) <= 0.001f)
                continue;

            FontOpticalMetrics m = run.Handle.OpticalMetrics;
            float runAnchor = m.OpticalAlignmentAnchor * run.ScaleMultiplier;
            float deltaY = Math.Clamp(MathF.Round(refAnchor - runAnchor), -MaxInlineShift, MaxInlineShift);
            if (MathF.Abs(deltaY) >= 0.5f)
                lineRuns[i] = run with { Offset = new Vector2(run.Offset.X, run.Offset.Y + deltaY) };
        }
    }

    private static List<FontTextRun> PlanLineFontRuns(
        string line,
        int baseOffset,
        IBilingualFontHandle primaryHandle,
        IBilingualFontHandle? secondaryHandle,
        float primaryScale,
        float secondaryScale,
        StructuredTextComposition? composition,
        IBilingualFontHandle? primarySubordinateHandle = null,
        float primarySubordinateScale = 1f)
    {
        var result = new List<FontTextRun>();
        var buffer = new StringBuilder();
        IBilingualFontHandle currentHandle = primaryHandle;
        float currentScale = primaryScale;
        float lineX = 0f;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            (FontRole role, bool isSubordinate) = composition?.GetSpanAt(baseOffset + i) ?? (FontRole.Primary, false);
            IBilingualFontHandle targetHandle;
            float targetScale;

            if (composition != null)
            {
                if (role == FontRole.Secondary && secondaryHandle != null && secondaryHandle.SupportsChar(c))
                {
                    targetHandle = secondaryHandle;
                    targetScale = secondaryScale;
                }
                else if (role == FontRole.Secondary && primaryHandle.SupportsChar(c))
                {
                    targetHandle = primaryHandle;
                    targetScale = composition.SecondaryScaleFactor;
                }
                else if (composition.SwapRoleProminence && role == FontRole.Primary && isSubordinate)
                {
                    IBilingualFontHandle subHandle = primarySubordinateHandle ?? primaryHandle;
                    if (subHandle.SupportsChar(c) || c == ' ' || c == '\t')
                    {
                        targetHandle = subHandle;
                        targetScale = primarySubordinateScale;
                    }
                    else if (primaryHandle.SupportsChar(c))
                    {
                        targetHandle = primaryHandle;
                        targetScale = primarySubordinateScale;
                    }
                    else if (secondaryHandle != null && secondaryHandle.SupportsChar(c))
                    {
                        targetHandle = secondaryHandle;
                        targetScale = secondaryScale;
                    }
                    else
                    {
                        c = ChooseSafeFallbackChar(primaryHandle, c, out bool skipChar);
                        if (skipChar)
                            continue;
                        targetHandle = primaryHandle;
                        targetScale = primarySubordinateScale;
                    }
                }
                else if (role == FontRole.Primary && (primaryHandle.SupportsChar(c) || c == ' ' || c == '\t'))
                {
                    targetHandle = primaryHandle;
                    targetScale = primaryScale;
                }
                else if (secondaryHandle != null && secondaryHandle.SupportsChar(c))
                {
                    targetHandle = secondaryHandle;
                    targetScale = secondaryScale;
                }
                else
                {
                    c = ChooseSafeFallbackChar(primaryHandle, c, out bool skipChar);
                    if (skipChar)
                        continue;
                    targetHandle = primaryHandle;
                    targetScale = primaryScale;
                }
            }
            else
            {
                bool inPrimary = primaryHandle.SupportsChar(c);
                bool inSecondary = secondaryHandle != null && secondaryHandle.SupportsChar(c);
                if (!inPrimary && inSecondary)
                {
                    targetHandle = secondaryHandle!;
                    targetScale = secondaryScale;
                }
                else if (inPrimary || c is '\r' or '\n' or '\t' or ' ')
                {
                    targetHandle = primaryHandle;
                    targetScale = primaryScale;
                }
                else
                {
                    c = ChooseSafeFallbackChar(primaryHandle, c, out bool skipChar);
                    if (skipChar)
                        continue;
                    targetHandle = primaryHandle;
                    targetScale = primaryScale;
                }
            }

            if (buffer.Length > 0 && (!ReferenceEquals(targetHandle, currentHandle) || MathF.Abs(targetScale - currentScale) > 0.001f))
            {
                FlushInlineRun(result, buffer.ToString(), currentHandle, currentScale, ref lineX);
                buffer.Clear();
            }

            currentHandle = targetHandle;
            currentScale = targetScale;
            buffer.Append(c);
        }

        if (buffer.Length > 0)
            FlushInlineRun(result, buffer.ToString(), currentHandle, currentScale, ref lineX);

        return result;
    }

    private static void FlushInlineRun(
        List<FontTextRun> result,
        string chunk,
        IBilingualFontHandle handle,
        float scale,
        ref float lineX)
    {
        Vector2 sz = handle.MeasureString(chunk) * scale;
        if (result.Count > 0)
        {
            FontTextRun prev = result[^1];
            bool prevEndsSpace = prev.Text.Length > 0 && prev.Text[^1] == ' ';
            bool currStartsSpace = chunk.Length > 0 && chunk[0] == ' ';
            if (prevEndsSpace != currStartsSpace)
            {
                float refBody = MathF.Max(
                    prev.Handle.OpticalMetrics.EffectiveBodyHeight * prev.ScaleMultiplier,
                    handle.OpticalMetrics.EffectiveBodyHeight * scale);
                float minSpace = MathF.Round(refBody * 0.42f);
                if (currStartsSpace && chunk == " ")
                {
                    if (sz.X > 0f && sz.X < minSpace)
                        sz.X = minSpace;
                }
                else
                {
                    float actualSpace = prevEndsSpace
                        ? (prev.Text == " " ? prev.Size.X : prev.Handle.MeasureString(" ").X * prev.ScaleMultiplier)
                        : handle.MeasureString(" ").X * scale;
                    if (actualSpace > 0f && actualSpace < minSpace)
                        lineX += minSpace - actualSpace;
                }
            }
        }

        result.Add(new FontTextRun(chunk, handle, new Vector2(lineX, 0f), sz, scale));
        lineX += sz.X;
    }

    private static char ChooseSafeFallbackChar(IBilingualFontHandle primaryHandle, char original, out bool skipChar)
    {
        if (primaryHandle.SupportsChar(original) || original is '\r' or '\n' or '\t' or ' ')
        {
            skipChar = false;
            return original;
        }
        if (primaryHandle.SupportsChar('?')) { skipChar = false; return '?'; }
        if (primaryHandle.SupportsChar(' ')) { skipChar = false; return ' '; }
        skipChar = true;
        return '\0';
    }

    private static bool AllCharsSupported(string text, IBilingualFontHandle handle)
    {
        foreach (char c in text)
        {
            if (c is '\r' or '\n' or '\t' or ' ')
                continue;
            if (!handle.SupportsChar(c))
                return false;
        }
        return true;
    }

    private static int NewlineLength(string text, int index)
    {
        if (index >= text.Length) return 0;
        if (text[index] == '\r')
            return index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1;
        return text[index] == '\n' ? 1 : 0;
    }
}
