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
/// across .xnb, .fnt, and .ttf backends, with metrics-driven optical inter-line spacing,
/// bottom breathing padding, and inline midpoint alignment.
/// </summary>
public static class BilingualRunPlanner
{
    private const int MaxCacheEntries = 1024;
    private const float InterLineOpticalPad = 6f;
    private const float BottomOpticalMinSlack = 6f;
    private const float MinInterLineRatio = 0.72f;
    private const float MaxInlineShift = 8f;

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

        public PlanCacheKey(
            string text,
            IBilingualFontHandle primary,
            IBilingualFontHandle? secondary,
            IBilingualFontHandle? rubyPrimary,
            IBilingualFontHandle? rubySecondary,
            SecondaryFontSizeMode rubySizeMode,
            float scale,
            StructuredTextComposition? composition,
            IBilingualFontHandle? primarySubordinate = null,
            float primarySubordinateScale = 1f)
        {
            Text = text;
            Primary = primary;
            Secondary = secondary;
            RubyPrimary = rubyPrimary;
            RubySecondary = rubySecondary;
            RubySizeMode = rubySizeMode;
            PrimarySubordinate = primarySubordinate;
            PrimarySubScaleBucket = (int)MathF.Round(primarySubordinateScale * 100f);
            ScaleBucket = (int)MathF.Round(scale * 100f);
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
            if (!normalizedChanged && AllCharsSupported(effectiveText, primaryHandle))
                return null;
        }

        var cacheKey = new PlanCacheKey(effectiveText, primaryHandle, secondaryHandle, rubyPrimaryHandle, rubySecondaryHandle, rubySizeMode, secondaryScale, composition, primarySubordinateHandle, primarySubordinateScale);
        if (Cache.TryGetValue(cacheKey, out TextRunPlan? cached))
            return cached;

        TextRunPlan? plan = BuildPlan(effectiveText, primaryHandle, secondaryHandle, secondaryScale, composition, rubyPrimaryHandle, rubySecondaryHandle, rubySizeMode, primarySubordinateHandle, primarySubordinateScale);
        Cache.Set(cacheKey, plan);
        return plan;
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

        string effectiveText = composition.FullText;
        var cacheKey = new PlanCacheKey(effectiveText, primaryHandle, secondaryHandle, rubyPrimaryHandle, rubySecondaryHandle, rubySizeMode, secondaryScale, composition, primarySubordinateHandle, primarySubordinateScale);
        if (Cache.TryGetValue(cacheKey, out TextRunPlan? cached))
            return cached;

        TextRunPlan? plan = BuildPlan(effectiveText, primaryHandle, secondaryHandle, secondaryScale, composition, rubyPrimaryHandle, rubySecondaryHandle, rubySizeMode, primarySubordinateHandle, primarySubordinateScale);
        Cache.Set(cacheKey, plan);
        return plan;
    }

    private static string NormalizeNfc(string value) =>
        value.IsNormalized(NormalizationForm.FormC) ? value : value.Normalize(NormalizationForm.FormC);

    private static TextRunPlan? BuildPlan(
        string text,
        IBilingualFontHandle primaryHandle,
        IBilingualFontHandle? secondaryHandle,
        float secondaryScale,
        StructuredTextComposition? composition,
        IBilingualFontHandle? rubyPrimaryHandle = null,
        IBilingualFontHandle? rubySecondaryHandle = null,
        SecondaryFontSizeMode rubySizeMode = SecondaryFontSizeMode.Small,
        IBilingualFontHandle? primarySubordinateHandle = null,
        float primarySubordinateScale = 1f)
    {
        bool wasMeasuring = BilingualFontRenderer.IsMeasuringActive;
        BilingualFontRenderer.IsMeasuringActive = true;
        try
        {
            string[] lines = text.Split(LineSplitSeparators, StringSplitOptions.None);
            var lineResults = new List<LineBuildResult?>(lines.Length);
            int offset = 0;

            float effectivePrimaryScale = composition?.PrimaryScaleFactor ?? 1f;
            float effectiveSecondaryScale = secondaryScale * (composition?.SecondaryScaleFactor ?? 1f);
            float effectivePrimarySubordinateScale = primarySubordinateScale * (composition?.PrimaryScaleFactor ?? 1f);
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
                    ? BuildPlainLineResult(line, offset, primaryHandle, secondaryHandle, effectivePrimaryScale, effectiveSecondaryScale, composition, primarySubordinateHandle, effectivePrimarySubordinateScale)
                    : BuildRubyLineResult(text, offset, offset + line.Length, lineRubies, primaryHandle, secondaryHandle, rubyPrimaryHandle, rubySecondaryHandle, rubySizeMode, effectivePrimaryScale, effectiveSecondaryScale, composition, primarySubordinateHandle, effectivePrimarySubordinateScale);

                lineResults.Add(built);
                offset += line.Length + NewlineLength(text, offset + line.Length);
            }

            var runs = new List<FontTextRun>();
            float currentY = 0f;
            float maxLineWidth = 0f;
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
                    currentY += primaryHandle.LineSpacing * effectivePrimaryScale;
                    continue;
                }

                if (!hasFirstVisualTop)
                {
                    hasFirstVisualTop = true;
                    firstNonEmptyVisualTop = currentY + lr.MinCapTop;
                }

                for (int r = 0; r < lr.Runs.Count; r++)
                {
                    FontTextRun run = lr.Runs[r];
                    float runVisualBottom = currentY + run.Offset.Y + (run.Handle.OpticalMetrics.InkBottom * run.ScaleMultiplier);
                    if (runVisualBottom > maxVisualBottom)
                        maxVisualBottom = runVisualBottom;

                    runs.Add(run with { Offset = new Vector2(run.Offset.X, run.Offset.Y + currentY + drawOffsetY) });
                }

                if (lr.MaxRubyInkBottom > 0f && currentY + lr.MaxRubyInkBottom + 3f > maxVisualBottom)
                    maxVisualBottom = currentY + lr.MaxRubyInkBottom + 3f;

                if (lr.LineWidth > maxLineWidth)
                    maxLineWidth = lr.LineWidth;

                float advanceY = lr.LineHeight;
                LineBuildResult? nextNonEmpty = i + 1 < lineResults.Count ? lineResults[i + 1] : null;
                if (nextNonEmpty != null && tightOpticalStack)
                {
                    float pad = MathF.Max(2f, interLinePadOverride ?? 2f);
                    float effBottom = MathF.Max(lr.MaxInkBottom, lr.TightMaxBottom);
                    float effNextTop = nextNonEmpty.TightMinTop < nextNonEmpty.MinCapTop ? nextNonEmpty.TightMinTop : nextNonEmpty.MinCapTop;
                    float desired = MathF.Ceiling(effBottom - effNextTop + pad);
                    float lineInkSpan = MathF.Max(8f, effBottom - MathF.Min(lr.MinCapTop, lr.TightMinTop));
                    advanceY = Math.Clamp(desired, MathF.Max(8f, lineInkSpan * 0.85f), lr.LineHeight);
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
                    float rubyMinAdvance = nextNonEmpty != null
                        ? MathF.Ceiling(lr.MaxRubyBottom + 4f)
                        : MathF.Ceiling(lr.MaxRubyBottom);
                    if (rubyMinAdvance > advanceY)
                        advanceY = rubyMinAdvance;
                }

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
        IBilingualFontHandle primaryHandle,
        IBilingualFontHandle? secondaryHandle,
        float effectivePrimaryScale,
        float effectiveSecondaryScale,
        StructuredTextComposition? composition,
        IBilingualFontHandle? primarySubordinateHandle = null,
        float effectivePrimarySubordinateScale = 1f)
    {
        List<FontTextRun> lineRuns = PlanLine(line, offset, 0f, primaryHandle, secondaryHandle, effectivePrimaryScale, effectiveSecondaryScale, composition, primarySubordinateHandle, effectivePrimarySubordinateScale);
        IBilingualFontHandle alignmentRef = composition?.SwapRoleProminence == true && secondaryHandle != null
            ? secondaryHandle
            : primaryHandle;
        ApplyInlineOpticalAlignment(lineRuns, alignmentRef, primaryHandle);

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
            lineWidth += r.Size.X;
            float h = MathF.Max(r.Size.Y, r.Handle.LineSpacing * r.ScaleMultiplier);
            if (h > lineHeight) lineHeight = h;

            float inkB = r.Offset.Y + (r.Handle.OpticalMetrics.InkBottom * r.ScaleMultiplier);
            if (inkB > maxInkBottom) maxInkBottom = inkB;

            float capT = r.Offset.Y + (r.Handle.OpticalMetrics.CapTop * r.ScaleMultiplier);
            if (capT < minCapTop) minCapTop = capT;

            float runTightBottom = ContainsThaiBelowVowel(r.Text)
                ? MathF.Max(inkB, r.Offset.Y + (r.Handle.LineSpacing * 0.92f * r.ScaleMultiplier))
                : inkB;
            if (runTightBottom > tightMaxBottom) tightMaxBottom = runTightBottom;

            float runTightTop = ContainsThaiAboveMark(r.Text)
                ? MathF.Min(capT, r.Offset.Y + (r.Handle.LineSpacing * 0.04f * r.ScaleMultiplier))
                : capT;
            if (runTightTop < tightMinTop) tightMinTop = runTightTop;

            if (secondaryHandle != null && ReferenceEquals(r.Handle, secondaryHandle))
                hasSecondary = true;
        }

        if (lineHeight <= 0f) lineHeight = primaryHandle.LineSpacing * effectivePrimaryScale;
        if (minCapTop == float.MaxValue) minCapTop = primaryHandle.OpticalMetrics.CapTop * effectivePrimaryScale;
        if (tightMinTop == float.MaxValue) tightMinTop = minCapTop;
        return new LineBuildResult(lineRuns, lineWidth, lineHeight, maxInkBottom, hasSecondary, MinCapTop: minCapTop, HasSubordinatePrimaryRun: hasSubordinatePrimary, TightMinTop: tightMinTop, TightMaxBottom: tightMaxBottom);
    }

    private sealed class PlacedRubyItem
    {
        public float BaseStartX { get; }
        public float BaseEndX { get; }
        public List<FontTextRun> Runs { get; }
        public float Width { get; }

        public PlacedRubyItem(float baseStartX, float baseEndX, List<FontTextRun> runs, float width)
        {
            BaseStartX = baseStartX;
            BaseEndX = baseEndX;
            Runs = runs;
            Width = width;
        }
    }

    private static float ResolveRubyScale(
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
            if (rubySizeMode == SecondaryFontSizeMode.Small)
            {
                float ratio = rubyVisualH / baseVisualH;
                baseScale = (ratio >= 0.68f && ratio <= 0.86f)
                    ? 1f
                    : Math.Clamp((baseVisualH * 0.78f) / rubyVisualH, 0.55f, 1.0f);
            }
            else
            {
                float raw = baseVisualH / rubyVisualH;
                baseScale = MathF.Abs(raw - 1f) <= 0.06f
                    ? 1f
                    : Math.Clamp(raw, 0.72f, 1.28f);
            }
        }

        return Math.Clamp(baseScale * fitScale, 0.50f, 1.28f);
    }

    private static LineBuildResult BuildRubyLineResult(
        string fullText,
        int lineStart,
        int lineEnd,
        List<RubyAnnotation> lineRubies,
        IBilingualFontHandle primaryHandle,
        IBilingualFontHandle? secondaryHandle,
        IBilingualFontHandle? rubyPrimaryHandle,
        IBilingualFontHandle? rubySecondaryHandle,
        SecondaryFontSizeMode rubySizeMode,
        float effectivePrimaryScale,
        float effectiveSecondaryScale,
        StructuredTextComposition? composition,
        IBilingualFontHandle? primarySubordinateHandle = null,
        float effectivePrimarySubordinateScale = 1f)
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
                List<FontTextRun> sliceRuns = PlanLine(
                    plainSlice, localPos, 0f, primaryHandle, secondaryHandle,
                    effectivePrimaryScale, effectiveSecondaryScale, composition, primarySubordinateHandle, effectivePrimarySubordinateScale);
                cursorX += AppendShiftedRuns(baseRuns, sliceRuns, cursorX);
            }

            string baseSlice = fullText.Substring(ann.BaseStart, ann.BaseLength);
            List<FontTextRun> annBaseRuns = PlanLine(
                baseSlice, ann.BaseStart, 0f, primaryHandle, secondaryHandle,
                effectivePrimaryScale, effectiveSecondaryScale, composition, primarySubordinateHandle, effectivePrimarySubordinateScale);
            float baseW = SumRunWidths(annBaseRuns);

            float baseStartX = cursorX;
            float baseEndX = cursorX + baseW;
            cursorX += AppendShiftedRuns(baseRuns, annBaseRuns, cursorX);

            IBilingualFontHandle baseRefHandle = annBaseRuns.Count > 0 ? annBaseRuns[0].Handle : primaryHandle;
            float baseRefScale = annBaseRuns.Count > 0 ? annBaseRuns[0].ScaleMultiplier : effectivePrimaryScale;

            IBilingualFontHandle rHandle = ann.GlossRole == FontRole.Secondary
                ? (rubySecondaryHandle ?? secondaryHandle ?? primaryHandle)
                : (rubyPrimaryHandle ?? primaryHandle);

            IBilingualFontHandle glossFallbackHandle = ann.GlossRole == FontRole.Secondary
                ? (secondaryHandle ?? primaryHandle)
                : primaryHandle;

            float effectiveRubyScale = ResolveRubyScale(rubySizeMode, baseRefHandle, baseRefScale, rHandle, fitScale);
            float fallbackRubyScale = ResolveRubyScale(rubySizeMode, baseRefHandle, baseRefScale, glossFallbackHandle, fitScale);

            string normalizedGloss = NormalizeNfc(ann.GlossText.Trim());
            List<FontTextRun> glossRuns = PlanLine(
                normalizedGloss, 0, 0f, rHandle, glossFallbackHandle,
                effectiveRubyScale, fallbackRubyScale, composition: null);
            float rubyW = SumRunWidths(glossRuns);

            rubyItems.Add(new PlacedRubyItem(baseStartX, baseEndX, glossRuns, rubyW));
            localPos = ann.BaseStart + ann.BaseLength;
        }

        if (localPos < lineEnd)
        {
            string tailSlice = fullText.Substring(localPos, lineEnd - localPos);
            List<FontTextRun> tailRuns = PlanLine(
                tailSlice, localPos, 0f, primaryHandle, secondaryHandle,
                effectivePrimaryScale, effectiveSecondaryScale, composition, primarySubordinateHandle, effectivePrimarySubordinateScale);
            cursorX += AppendShiftedRuns(baseRuns, tailRuns, cursorX);
        }

        IBilingualFontHandle alignRef = composition?.SwapRoleProminence == true && secondaryHandle != null
            ? secondaryHandle
            : primaryHandle;
        ApplyInlineOpticalAlignment(baseRuns, alignRef, primaryHandle);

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

            if (secondaryHandle != null && ReferenceEquals(r.Handle, secondaryHandle))
                hasSecondary = true;
        }

        if (lineHeight <= 0f) lineHeight = primaryHandle.LineSpacing * effectivePrimaryScale;
        if (maxInkBottom <= 0f) maxInkBottom = primaryHandle.OpticalMetrics.InkBottom * effectivePrimaryScale;
        if (minCapTop == float.MaxValue) minCapTop = primaryHandle.OpticalMetrics.CapTop * effectivePrimaryScale;

        // True Ruby Overhang placement: base sentence runs uninterrupted; ruby centers under base,
        // overhangs neighboring plain text inside [0, maxRight], and nudges apart if multiple rubies crowd.
        const float minRubyGap = 8f;
        float maxRight = composition?.RubyMaxLineWidth > 0f
            ? MathF.Max(composition.RubyMaxLineWidth, cursorX)
            : float.PositiveInfinity;

        int rubyCount = rubyItems.Count;
        float[] starts = rubyCount > 0 ? new float[rubyCount] : Array.Empty<float>();
        for (int i = 0; i < rubyCount; i++)
        {
            PlacedRubyItem item = rubyItems[i];
            float centerX = (item.BaseStartX + item.BaseEndX) * 0.5f;
            float startX = MathF.Round(centerX - (item.Width * 0.5f));
            if (startX < 0f)
                startX = 0f;
            if (!float.IsPositiveInfinity(maxRight) && startX + item.Width > maxRight)
                startX = MathF.Max(0f, maxRight - item.Width);
            starts[i] = startX;
        }

        if (rubyCount >= 2)
        {
            float[] minStart = new float[rubyCount];
            for (int i = 1; i < rubyCount; i++)
                minStart[i] = minStart[i - 1] + rubyItems[i - 1].Width + minRubyGap;

            for (int i = 1; i < rubyCount; i++)
            {
                float prevEnd = starts[i - 1] + rubyItems[i - 1].Width + minRubyGap;
                if (starts[i] < prevEnd)
                {
                    float overlap = prevEnd - starts[i];
                    float leftBound = i >= 2 ? starts[i - 2] + rubyItems[i - 2].Width + minRubyGap : 0f;
                    float leftSlack = MathF.Max(0f, starts[i - 1] - leftBound);
                    float shiftLeft = MathF.Min(leftSlack, MathF.Ceiling(overlap * 0.5f));
                    starts[i - 1] -= shiftLeft;
                    starts[i] += overlap - shiftLeft;
                }
            }

            if (!float.IsPositiveInfinity(maxRight) && starts[rubyCount - 1] + rubyItems[rubyCount - 1].Width > maxRight)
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

        float rubyTopY = MathF.Ceiling(maxInkBottom + 2f);
        float maxRubyBottom = 0f;
        float maxRubyInkBottom = 0f;

        for (int i = 0; i < rubyCount; i++)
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

    private static float SumRunWidths(List<FontTextRun> runs)
    {
        float w = 0f;
        for (int i = 0; i < runs.Count; i++)
            w += runs[i].Size.X;
        return w;
    }

    private static float AppendShiftedRuns(List<FontTextRun> target, List<FontTextRun> source, float deltaX)
    {
        float addedWidth = 0f;
        for (int i = 0; i < source.Count; i++)
        {
            FontTextRun r = source[i];
            target.Add(r with { Offset = new Vector2(r.Offset.X + deltaX, r.Offset.Y) });
            addedWidth += r.Size.X;
        }
        return addedWidth;
    }

    private static bool HasDifferentLineHandles(LineBuildResult a, LineBuildResult b)
    {
        if (a.Runs.Count == 0 || b.Runs.Count == 0)
            return false;
        return !ReferenceEquals(a.Runs[0].Handle, b.Runs[0].Handle);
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
        float refMid = (refMetrics.CapTop + refMetrics.VisualHeight * 0.5f) * refRun.ScaleMultiplier;

        for (int i = 0; i < lineRuns.Count; i++)
        {
            FontTextRun run = lineRuns[i];
            if (ReferenceEquals(run.Handle, refRun.Handle) &&
                MathF.Abs(run.ScaleMultiplier - refRun.ScaleMultiplier) <= 0.001f)
                continue;

            FontOpticalMetrics m = run.Handle.OpticalMetrics;
            float runMid = (m.CapTop + m.VisualHeight * 0.5f) * run.ScaleMultiplier;
            float deltaY = Math.Clamp(MathF.Round(refMid - runMid), -MaxInlineShift, MaxInlineShift);
            if (MathF.Abs(deltaY) >= 0.5f)
                lineRuns[i] = run with { Offset = new Vector2(run.Offset.X, run.Offset.Y + deltaY) };
        }
    }

    private static List<FontTextRun> PlanLine(
        string line,
        int baseOffset,
        float currentY,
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
                string chunk = buffer.ToString();
                Vector2 sz = currentHandle.MeasureString(chunk) * currentScale;
                result.Add(new FontTextRun(chunk, currentHandle, new Vector2(lineX, currentY), sz, currentScale));
                lineX += sz.X;
                buffer.Clear();
            }

            currentHandle = targetHandle;
            currentScale = targetScale;
            buffer.Append(c);
        }

        if (buffer.Length > 0)
        {
            string chunk = buffer.ToString();
            Vector2 sz = currentHandle.MeasureString(chunk) * currentScale;
            result.Add(new FontTextRun(chunk, currentHandle, new Vector2(lineX, currentY), sz, currentScale));
        }

        return result;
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
