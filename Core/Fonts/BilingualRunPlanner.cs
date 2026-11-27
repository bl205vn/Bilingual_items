using System.Collections.Concurrent;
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
    float VisualHeight = 0f);

/// <summary>
/// Plans NFC-normalized, Fixed-Role text runs over abstracted <see cref="IBilingualFontHandle"/> instances
/// across .xnb, .fnt, and .ttf backends, with metrics-driven optical inter-line spacing,
/// bottom breathing padding, and inline midpoint alignment.
/// </summary>
public static class BilingualRunPlanner
{
    private const int MaxCacheEntries = 512;
    private const float InterLineOpticalPad = 6f;
    private const float BottomOpticalMinSlack = 6f;
    private const float MinInterLineRatio = 0.72f;
    private const float MaxInlineShift = 8f;

    private static readonly string[] LineSplitSeparators = { "\r\n", "\r", "\n" };
    private static readonly ConcurrentDictionary<PlanCacheKey, TextRunPlan?> Cache = new();

    private readonly struct PlanCacheKey : IEquatable<PlanCacheKey>
    {
        public readonly string Text;
        public readonly IBilingualFontHandle Primary;
        public readonly IBilingualFontHandle? Secondary;
        public readonly IBilingualFontHandle? RubyPrimary;
        public readonly IBilingualFontHandle? RubySecondary;
        public readonly int ScaleBucket;
        public readonly StructuredTextComposition? Composition;

        public PlanCacheKey(
            string text,
            IBilingualFontHandle primary,
            IBilingualFontHandle? secondary,
            IBilingualFontHandle? rubyPrimary,
            IBilingualFontHandle? rubySecondary,
            float scale,
            StructuredTextComposition? composition)
        {
            Text = text;
            Primary = primary;
            Secondary = secondary;
            RubyPrimary = rubyPrimary;
            RubySecondary = rubySecondary;
            ScaleBucket = (int)MathF.Round(scale * 100f);
            Composition = composition;
        }

        public bool Equals(PlanCacheKey other) =>
            ScaleBucket == other.ScaleBucket &&
            ReferenceEquals(Primary, other.Primary) &&
            ReferenceEquals(Secondary, other.Secondary) &&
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
            hash.Add(RubyPrimary != null ? RuntimeHelpers.GetHashCode(RubyPrimary) : 0);
            hash.Add(RubySecondary != null ? RuntimeHelpers.GetHashCode(RubySecondary) : 0);
            hash.Add(ScaleBucket);

            if (Composition != null)
            {
                hash.Add(Composition.Spans.Count);
                hash.Add(Composition.DrawOffsetY);
                hash.Add(Composition.ExtraBottomPadding);
                hash.Add(Composition.InterLinePadOverride);
                hash.Add(Composition.PrimaryScaleFactor);
                hash.Add(Composition.SecondaryScaleFactor);
                hash.Add(Composition.UseExplicitDialogueSecondary);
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
                a.UseExplicitDialogueSecondary != b.UseExplicitDialogueSecondary ||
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
        float MaxRubyInkBottom = 0f);

    public static void ClearCache() => Cache.Clear();

    public static TextRunPlan? Plan(
        string? rawText,
        IBilingualFontHandle primaryHandle,
        IBilingualFontHandle? secondaryHandle,
        float secondaryScale = 1f,
        IBilingualFontHandle? rubyPrimaryHandle = null,
        IBilingualFontHandle? rubySecondaryHandle = null)
    {
        if (string.IsNullOrEmpty(rawText) || primaryHandle == null)
            return null;

        string resolvedText = BilingualStringTracker.ResolveEffectiveText(rawText, out StructuredTextComposition? composition);
        string nfcText = NormalizeNfc(resolvedText);
        bool normalizedChanged = !string.Equals(rawText, nfcText, StringComparison.Ordinal);

        if (composition == null && !normalizedChanged)
        {
            if (AllCharsSupported(nfcText, primaryHandle))
                return null;
        }

        var cacheKey = new PlanCacheKey(nfcText, primaryHandle, secondaryHandle, rubyPrimaryHandle, rubySecondaryHandle, secondaryScale, composition);
        if (Cache.TryGetValue(cacheKey, out TextRunPlan? cached))
            return cached;

        TextRunPlan? plan = BuildPlan(nfcText, primaryHandle, secondaryHandle, secondaryScale, composition, rubyPrimaryHandle, rubySecondaryHandle);
        if (Cache.Count >= MaxCacheEntries)
            Cache.Clear();
        Cache[cacheKey] = plan;
        return plan;
    }

    public static TextRunPlan? PlanComposition(
        StructuredTextComposition? composition,
        IBilingualFontHandle primaryHandle,
        IBilingualFontHandle? secondaryHandle,
        float secondaryScale = 1f,
        IBilingualFontHandle? rubyPrimaryHandle = null,
        IBilingualFontHandle? rubySecondaryHandle = null)
    {
        if (composition == null || string.IsNullOrEmpty(composition.FullText) || primaryHandle == null)
            return null;

        string nfcText = NormalizeNfc(composition.FullText);
        var cacheKey = new PlanCacheKey(nfcText, primaryHandle, secondaryHandle, rubyPrimaryHandle, rubySecondaryHandle, secondaryScale, composition);
        if (Cache.TryGetValue(cacheKey, out TextRunPlan? cached))
            return cached;

        TextRunPlan? plan = BuildPlan(nfcText, primaryHandle, secondaryHandle, secondaryScale, composition, rubyPrimaryHandle, rubySecondaryHandle);
        if (Cache.Count >= MaxCacheEntries)
            Cache.Clear();
        Cache[cacheKey] = plan;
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
        IBilingualFontHandle? rubySecondaryHandle = null)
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
                    ? BuildPlainLineResult(line, offset, primaryHandle, secondaryHandle, effectivePrimaryScale, effectiveSecondaryScale, composition)
                    : BuildRubyLineResult(text, offset, offset + line.Length, lineRubies, primaryHandle, secondaryHandle, rubyPrimaryHandle, rubySecondaryHandle, effectivePrimaryScale, effectiveSecondaryScale, composition);

                lineResults.Add(built);
                offset += line.Length + NewlineLength(text, offset + line.Length);
            }

            var runs = new List<FontTextRun>();
            float currentY = 0f;
            float maxLineWidth = 0f;
            float maxVisualBottom = 0f;
            LineBuildResult? lastNonEmpty = null;

            for (int i = 0; i < lineResults.Count; i++)
            {
                LineBuildResult? lr = lineResults[i];
                if (lr == null)
                {
                    currentY += primaryHandle.LineSpacing * effectivePrimaryScale;
                    continue;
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
                if (nextNonEmpty != null && (HasDifferentLineHandles(lr, nextNonEmpty) || interLinePadOverride.HasValue))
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
            else if (lines.Length >= 2 && lastNonEmpty is { HasSecondaryRun: true, MaxRubyBottom: 0f })
            {
                // Add subtle bottom optical padding when the final line in a multi-line bilingual block uses a secondary font
                float slack = MathF.Max(0f, lastNonEmpty.LineHeight - lastNonEmpty.MaxInkBottom);
                if (slack < BottomOpticalMinSlack)
                    currentY += Math.Clamp(BottomOpticalMinSlack - slack, 0f, BottomOpticalMinSlack);
            }

            float visualHeight = maxVisualBottom > 0f ? maxVisualBottom : currentY;
            return new TextRunPlan(runs, new Vector2(maxLineWidth, currentY), lines.Length, visualHeight);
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
        StructuredTextComposition? composition)
    {
        List<FontTextRun> lineRuns = PlanLine(line, offset, 0f, primaryHandle, secondaryHandle, effectivePrimaryScale, effectiveSecondaryScale, composition);
        ApplyInlineOpticalAlignment(lineRuns, primaryHandle);

        float lineWidth = 0f;
        float lineHeight = 0f;
        float maxInkBottom = 0f;
        bool hasSecondary = false;

        for (int i = 0; i < lineRuns.Count; i++)
        {
            FontTextRun r = lineRuns[i];
            lineWidth += r.Size.X;
            float h = MathF.Max(r.Size.Y, r.Handle.LineSpacing * r.ScaleMultiplier);
            if (h > lineHeight) lineHeight = h;

            float inkB = r.Handle.OpticalMetrics.InkBottom * r.ScaleMultiplier;
            if (inkB > maxInkBottom) maxInkBottom = inkB;

            if (secondaryHandle != null && ReferenceEquals(r.Handle, secondaryHandle))
                hasSecondary = true;
        }

        if (lineHeight <= 0f) lineHeight = primaryHandle.LineSpacing * effectivePrimaryScale;
        return new LineBuildResult(lineRuns, lineWidth, lineHeight, maxInkBottom, hasSecondary);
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
        float effectivePrimaryScale,
        float effectiveSecondaryScale,
        StructuredTextComposition? composition)
    {
        var baseRuns = new List<FontTextRun>();
        var pendingRubies = new List<FontTextRun>();
        float cursorX = 0f;
        int localPos = lineStart;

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
                    effectivePrimaryScale, effectiveSecondaryScale, composition);
                cursorX += AppendShiftedRuns(baseRuns, sliceRuns, cursorX);
            }

            string baseSlice = fullText.Substring(ann.BaseStart, ann.BaseLength);
            List<FontTextRun> annBaseRuns = PlanLine(
                baseSlice, ann.BaseStart, 0f, primaryHandle, secondaryHandle,
                effectivePrimaryScale, effectiveSecondaryScale, composition);
            float baseW = SumRunWidths(annBaseRuns);

            IBilingualFontHandle rHandle = ann.GlossRole == FontRole.Secondary
                ? (rubySecondaryHandle ?? secondaryHandle ?? primaryHandle)
                : (rubyPrimaryHandle ?? primaryHandle);

            float baseRubyScale = rHandle.LineSpacing >= 36 ? 0.72f : 1.0f;
            float effectiveRubyScale = Math.Clamp(baseRubyScale * (composition?.SecondaryScaleFactor ?? 1f), 0.70f, 1.10f);

            string normalizedGloss = NormalizeNfc(ann.GlossText.Trim());
            List<FontTextRun> glossRuns = PlanLine(
                normalizedGloss, 0, 0f, rHandle, secondaryHandle,
                effectiveRubyScale, effectiveRubyScale, composition: null);
            float rubyW = SumRunWidths(glossRuns);

            float slotW = MathF.Max(baseW, rubyW);
            float baseShiftX = MathF.Round((slotW - baseW) * 0.5f);
            float rubyStartX = MathF.Max(0f, cursorX + MathF.Round((slotW - rubyW) * 0.5f));

            AppendShiftedRuns(baseRuns, annBaseRuns, cursorX + baseShiftX);
            AppendShiftedRuns(pendingRubies, glossRuns, rubyStartX);

            cursorX += slotW;
            localPos = ann.BaseStart + ann.BaseLength;
        }

        if (localPos < lineEnd)
        {
            string tailSlice = fullText.Substring(localPos, lineEnd - localPos);
            List<FontTextRun> tailRuns = PlanLine(
                tailSlice, localPos, 0f, primaryHandle, secondaryHandle,
                effectivePrimaryScale, effectiveSecondaryScale, composition);
            cursorX += AppendShiftedRuns(baseRuns, tailRuns, cursorX);
        }

        ApplyInlineOpticalAlignment(baseRuns, primaryHandle);

        float lineWidth = cursorX;
        float lineHeight = 0f;
        float maxInkBottom = 0f;
        bool hasSecondary = false;

        for (int i = 0; i < baseRuns.Count; i++)
        {
            FontTextRun r = baseRuns[i];
            float rightEdge = r.Offset.X + r.Size.X;
            if (rightEdge > lineWidth) lineWidth = rightEdge;

            float h = MathF.Max(r.Size.Y, r.Handle.LineSpacing * r.ScaleMultiplier);
            if (h > lineHeight) lineHeight = h;

            float inkB = r.Handle.OpticalMetrics.InkBottom * r.ScaleMultiplier;
            if (inkB > maxInkBottom) maxInkBottom = inkB;

            if (secondaryHandle != null && ReferenceEquals(r.Handle, secondaryHandle))
                hasSecondary = true;
        }

        if (lineHeight <= 0f) lineHeight = primaryHandle.LineSpacing * effectivePrimaryScale;
        if (maxInkBottom <= 0f) maxInkBottom = primaryHandle.OpticalMetrics.InkBottom * effectivePrimaryScale;

        float rubyTopY = MathF.Ceiling(maxInkBottom + 2f);
        float maxRubyBottom = 0f;
        float maxRubyInkBottom = 0f;

        for (int i = 0; i < pendingRubies.Count; i++)
        {
            FontTextRun rr = pendingRubies[i];
            float rightEdge = rr.Offset.X + rr.Size.X;
            if (rightEdge > lineWidth) lineWidth = rightEdge;

            float rrInkBottom = rubyTopY + (rr.Handle.OpticalMetrics.InkBottom * rr.ScaleMultiplier);
            float rrLineBottom = rubyTopY + (rr.Handle.LineSpacing * rr.ScaleMultiplier);
            float rrBottom = MathF.Max(rrInkBottom + 3f, rrLineBottom);

            if (rrInkBottom > maxRubyInkBottom) maxRubyInkBottom = rrInkBottom;
            if (rrBottom > maxRubyBottom) maxRubyBottom = rrBottom;

            baseRuns.Add(rr with { Offset = new Vector2(rr.Offset.X, rr.Offset.Y + rubyTopY) });
        }

        return new LineBuildResult(baseRuns, lineWidth, lineHeight, maxInkBottom, hasSecondary, maxRubyBottom, maxRubyInkBottom);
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

    private static void ApplyInlineOpticalAlignment(List<FontTextRun> lineRuns, IBilingualFontHandle primaryHandle)
    {
        if (lineRuns.Count < 2)
            return;

        FontTextRun? refRun = null;
        bool hasDifferentHandle = false;
        for (int i = 0; i < lineRuns.Count; i++)
        {
            FontTextRun r = lineRuns[i];
            if (ReferenceEquals(r.Handle, primaryHandle))
                refRun ??= r;
            else
                hasDifferentHandle = true;
        }

        if (refRun == null || !hasDifferentHandle)
            return;

        FontOpticalMetrics refMetrics = refRun.Handle.OpticalMetrics;
        float refMid = (refMetrics.CapTop + refMetrics.VisualHeight * 0.5f) * refRun.ScaleMultiplier;

        for (int i = 0; i < lineRuns.Count; i++)
        {
            FontTextRun run = lineRuns[i];
            if (ReferenceEquals(run.Handle, refRun.Handle))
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
        StructuredTextComposition? composition)
    {
        var result = new List<FontTextRun>();
        var buffer = new StringBuilder();
        IBilingualFontHandle currentHandle = primaryHandle;
        float currentScale = primaryScale;
        float lineX = 0f;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            FontRole role = composition?.GetRoleAt(baseOffset + i) ?? FontRole.Primary;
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
