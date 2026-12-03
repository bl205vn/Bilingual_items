using System.Globalization;
using System.Text;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Unicode UAX #29 (grapheme-cluster) and UAX #14 (line-break) wrapping helpers that fit
/// bilingual compositions into bounded widths without emitting "..." ellipsis truncation.
/// </summary>
public static class TextLayoutWrapHelper
{
    public const float DefaultMinReadableUiPixelHeight = 13f;

    public static float ComputeEffectiveMinScaleFloor(
        IBilingualFontHandle? handle,
        float uiScale = 1f,
        float targetMinPixelHeight = DefaultMinReadableUiPixelHeight)
    {
        if (handle == null)
            return 0.62f;

        float visualH = handle.OpticalMetrics.VisualHeight;
        if (visualH <= 0.5f)
            visualH = handle.LineSpacing;
        if (visualH <= 0.5f)
            return 0.62f;

        float safeUiScale = uiScale > 0.1f ? uiScale : 1f;
        float ratio = targetMinPixelHeight / (visualH * safeUiScale);
        return Math.Clamp(ratio, 0.58f, 0.85f);
    }

    public static int SnapLengthToGraphemeBoundary(string text, int rawLength)
    {
        if (string.IsNullOrEmpty(text) || rawLength <= 0)
            return 0;
        if (rawLength >= text.Length)
            return text.Length;

        int[] boundaries = StringInfo.ParseCombiningCharacters(text);
        if (boundaries.Length == 0)
            return rawLength;

        int best = 0;
        for (int i = 0; i < boundaries.Length; i++)
        {
            int start = boundaries[i];
            if (start <= rawLength)
                best = start;
            else
                break;
        }

        // Return end of the last complete grapheme cluster that fits within rawLength.
        return best > 0 ? best : (boundaries.Length > 1 ? boundaries[1] : text.Length);
    }

    public static IReadOnlyList<string> WrapPlainSegment(
        string? text,
        float maxWidth,
        Func<string, float> measureWidth)
    {
        if (string.IsNullOrEmpty(text))
            return Array.Empty<string>();

        Func<string, float> widthFn = measureWidth ?? (static s => s.Length * 10f);
        if (maxWidth <= 0f || widthFn(text) <= maxWidth)
            return new[] { text };

        int[] boundaries = StringInfo.ParseCombiningCharacters(text);
        if (boundaries.Length <= 1)
            return new[] { text };

        var lines = new List<string>(2);
        int lineStartGrapheme = 0;

        while (lineStartGrapheme < boundaries.Length)
        {
            int lineStartChar = boundaries[lineStartGrapheme];
            int remainingStart = lineStartChar;
            string remaining = text[remainingStart..];
            if (widthFn(remaining) <= maxWidth)
            {
                string trimmedTail = remaining.TrimStart();
                if (trimmedTail.Length > 0)
                    lines.Add(trimmedTail);
                else if (lines.Count == 0)
                    lines.Add(remaining);
                break;
            }

            // Skip leading spaces on wrapped continuation lines.
            while (lineStartGrapheme < boundaries.Length &&
                   IsBreakWhitespace(text, boundaries[lineStartGrapheme], GetGraphemeEnd(text, boundaries, lineStartGrapheme)))
            {
                lineStartGrapheme++;
            }

            if (lineStartGrapheme >= boundaries.Length)
                break;

            lineStartChar = boundaries[lineStartGrapheme];
            int bestFitEndGrapheme = FindLongestFittingGraphemeEnd(text, boundaries, lineStartGrapheme, maxWidth, widthFn);
            if (bestFitEndGrapheme <= lineStartGrapheme)
                bestFitEndGrapheme = lineStartGrapheme + 1;

            int breakEndGrapheme = FindPreferredBreakEnd(text, boundaries, lineStartGrapheme, bestFitEndGrapheme);
            int charEnd = breakEndGrapheme < boundaries.Length ? boundaries[breakEndGrapheme] : text.Length;
            string slice = text[lineStartChar..charEnd].TrimEnd();

            if (slice.Length == 0)
            {
                int forcedEnd = bestFitEndGrapheme < boundaries.Length ? boundaries[bestFitEndGrapheme] : text.Length;
                slice = text[lineStartChar..forcedEnd];
                breakEndGrapheme = bestFitEndGrapheme;
            }

            lines.Add(slice);
            lineStartGrapheme = breakEndGrapheme;
        }

        BalanceTrailingOrphanLine(lines, maxWidth, widthFn);
        return lines.Count > 0 ? lines : new[] { text };
    }

    private static void BalanceTrailingOrphanLine(
        List<string> lines,
        float maxWidth,
        Func<string, float> widthFn)
    {
        if (lines.Count < 2)
            return;

        string prev = lines[^2];
        string last = lines[^1];
        if (string.IsNullOrWhiteSpace(prev) || string.IsNullOrWhiteSpace(last))
            return;

        // Only balance whitespace-separated prose/title lines (never touch space-free CJK/NFD tokens).
        int prevLastSpace = prev.LastIndexOf(' ');
        if (prevLastSpace <= 0)
            return;

        bool lastIsSingleWord = last.IndexOf(' ') < 0;
        float lastWidth = widthFn(last);
        if (!lastIsSingleWord && lastWidth >= maxWidth * 0.34f)
            return;

        string movedWord = prev[(prevLastSpace + 1)..];
        string newPrev = prev[..prevLastSpace].TrimEnd();
        string newLast = string.Concat(movedWord, " ", last);
        if (newPrev.Length == 0)
            return;

        float prevWidth = widthFn(prev);
        float newLastWidth = widthFn(newLast);
        if (newLastWidth <= maxWidth && newLastWidth <= prevWidth)
        {
            lines[^2] = newPrev;
            lines[^1] = newLast;
        }
    }

    public static StructuredTextComposition WrapTwoRoleLines(
        StructuredTextComposition source,
        float maxWidth,
        Func<string, FontRole, bool, float> measureLineWidth)
    {
        if (source == null || string.IsNullOrEmpty(source.FullText) || maxWidth <= 0f)
            return source!;

        string[] rawLines = source.FullText.Split('\n');
        var outTexts = new List<string>(rawLines.Length + 1);
        var outSpans = new List<RoleSpan>(source.Spans.Count + 2);
        int srcOffset = 0;
        int outOffset = 0;

        for (int li = 0; li < rawLines.Length; li++)
        {
            string line = rawLines[li];
            if (li > 0)
            {
                outOffset++; // '\n'
            }

            if (line.Length == 0)
            {
                outTexts.Add(string.Empty);
                srcOffset += 1;
                continue;
            }

            (FontRole dominantRole, bool dominantSub) = GetDominantSpan(source, srcOffset, line.Length);
            IReadOnlyList<string> wrapped = WrapPlainSegment(
                line,
                maxWidth,
                s => measureLineWidth(s, dominantRole, dominantSub));

            if (wrapped.Count <= 1)
            {
                outTexts.Add(line);
                AppendProjectedLineSpans(source, srcOffset, 0, line.Length, outOffset, outSpans);
                outOffset += line.Length;
            }
            else
            {
                int searchFrom = 0;
                for (int wi = 0; wi < wrapped.Count; wi++)
                {
                    string chunk = wrapped[wi];
                    if (wi > 0)
                        outOffset++; // '\n'

                    int localMatch = line.IndexOf(chunk, searchFrom, StringComparison.Ordinal);
                    if (localMatch < 0)
                        localMatch = searchFrom;

                    outTexts.Add(chunk);
                    AppendProjectedLineSpans(source, srcOffset, localMatch, chunk.Length, outOffset, outSpans);
                    outOffset += chunk.Length;
                    searchFrom = Math.Min(line.Length, localMatch + chunk.Length);
                }
            }

            srcOffset += line.Length + 1;
        }

        string joined = string.Join("\n", outTexts);
        return new StructuredTextComposition(joined, outSpans)
        {
            DrawOffsetY = source.DrawOffsetY,
            ExtraBottomPadding = source.ExtraBottomPadding,
            InterLinePadOverride = source.InterLinePadOverride,
            PrimaryScaleFactor = source.PrimaryScaleFactor,
            SecondaryScaleFactor = source.SecondaryScaleFactor,
            SwapRoleProminence = source.SwapRoleProminence,
            AtomicPhraseRanges = null,
            RubyAnnotations = null,
            UseExplicitDialogueSecondary = source.UseExplicitDialogueSecondary,
            RubyMaxLineWidth = source.RubyMaxLineWidth,
            UseTightOpticalStack = source.UseTightOpticalStack,
            HonorSecondaryFontSizeOnSmallSurface = source.HonorSecondaryFontSizeOnSmallSurface,
            ShadowReserveY = source.ShadowReserveY,
            IsInlineSubordinate = source.IsInlineSubordinate,
            MaxSubordinateScaleMultiplier = source.MaxSubordinateScaleMultiplier
        };
    }

    private static (FontRole Role, bool IsSubordinate) GetDominantSpan(StructuredTextComposition source, int start, int length)
    {
        for (int i = 0; i < length; i++)
        {
            (FontRole role, bool isSub) = source.GetSpanAt(start + i);
            if (role == FontRole.Secondary || isSub)
                return (role, isSub);
        }
        return source.GetSpanAt(start);
    }

    private static void AppendProjectedLineSpans(
        StructuredTextComposition source,
        int lineSrcStart,
        int chunkLocalStart,
        int chunkLength,
        int outStart,
        List<RoleSpan> target)
    {
        if (chunkLength <= 0)
            return;

        int absStart = lineSrcStart + chunkLocalStart;
        (FontRole curRole, bool curSub) = source.GetSpanAt(absStart);
        int runStart = 0;

        for (int i = 1; i < chunkLength; i++)
        {
            (FontRole r, bool sub) = source.GetSpanAt(absStart + i);
            if (r != curRole || sub != curSub)
            {
                target.Add(new RoleSpan(outStart + runStart, i - runStart, curRole, curSub));
                curRole = r;
                curSub = sub;
                runStart = i;
            }
        }

        target.Add(new RoleSpan(outStart + runStart, chunkLength - runStart, curRole, curSub));
    }

    private static int FindLongestFittingGraphemeEnd(
        string text,
        int[] boundaries,
        int startGrapheme,
        float maxWidth,
        Func<string, float> measureWidth)
    {
        int startChar = boundaries[startGrapheme];
        int lo = startGrapheme + 1;
        int hi = boundaries.Length;
        int best = startGrapheme + 1;

        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) / 2);
            int endChar = mid < boundaries.Length ? boundaries[mid] : text.Length;
            string candidate = text[startChar..endChar].TrimEnd();
            if (candidate.Length == 0 || measureWidth(candidate) <= maxWidth)
            {
                best = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return best;
    }

    private static int FindPreferredBreakEnd(
        string text,
        int[] boundaries,
        int startGrapheme,
        int maxFitEndGrapheme)
    {
        if (maxFitEndGrapheme >= boundaries.Length)
            return boundaries.Length;

        for (int g = maxFitEndGrapheme; g > startGrapheme; g--)
        {
            int prevStart = boundaries[g - 1];
            int prevEnd = GetGraphemeEnd(text, boundaries, g - 1);
            if (IsBreakOpportunityAfter(text, prevStart, prevEnd))
            {
                if (g - 1 > startGrapheme || !IsBreakWhitespace(text, prevStart, prevEnd))
                    return g;
            }
        }

        return maxFitEndGrapheme;
    }

    private static int GetGraphemeEnd(string text, int[] boundaries, int graphemeIndex) =>
        graphemeIndex + 1 < boundaries.Length ? boundaries[graphemeIndex + 1] : text.Length;

    private static bool IsBreakWhitespace(string text, int start, int end) =>
        end - start == 1 && char.IsWhiteSpace(text[start]);

    private static bool IsBreakOpportunityAfter(string text, int start, int end)
    {
        if (end <= start)
            return false;

        if (end - start == 1)
        {
            char ch = text[start];
            if (char.IsWhiteSpace(ch) || ch is '-' or '/' or '\u2014' or '\u2013' or '\u3001' or '\u3002' or '\uFF0C')
                return true;
        }

        if (Rune.DecodeFromUtf16(text.AsSpan(start, end - start), out Rune rune, out _) == System.Buffers.OperationStatus.Done)
            return IsCjkOrSouthEastAsianBreakable(rune);

        return false;
    }

    private static bool IsCjkOrSouthEastAsianBreakable(Rune rune)
    {
        int cp = rune.Value;
        return (cp >= 0x3040 && cp <= 0x30FF) ||   // Hiragana & Katakana
               (cp >= 0x4E00 && cp <= 0x9FFF) ||   // CJK Unified Ideographs
               (cp >= 0x3400 && cp <= 0x4DBF) ||   // CJK Extension A
               (cp >= 0xAC00 && cp <= 0xD7AF) ||   // Hangul Syllables
               (cp >= 0x0E00 && cp <= 0x0E7F);     // Thai
    }
}
