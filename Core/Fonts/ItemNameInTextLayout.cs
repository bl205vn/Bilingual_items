using System.Text;
using System.Text.RegularExpressions;
using BilingualItems.Core.Resolution;

namespace BilingualItems.Core.Fonts;

internal static class ItemNameInTextLayout
{
    private static readonly char[] LineBreakChars = { '\r', '\n' };

    /// <summary>
    /// Builds a <see cref="StructuredTextComposition"/> for a fish pond title or request by appending
    /// <c> ({Secondary})</c> after matched primary item names in a single non-overlapping pass,
    /// preferring the longest primary match at each position and preventing duplicate appends.
    /// </summary>
    public static StructuredTextComposition? BuildInlineItemNames(
        string? objectiveText,
        IReadOnlyList<(string Primary, string Secondary)> candidates,
        bool hideDuplicates,
        bool secondaryFirst = false)
    {
        if (string.IsNullOrWhiteSpace(objectiveText) || candidates == null || candidates.Count == 0)
            return null;

        List<(string Primary, string Secondary)> validCandidates = PrepareValidCandidates(candidates, hideDuplicates);
        if (validCandidates.Count == 0)
            return null;

        var regexes = new List<Regex>(validCandidates.Count);
        for (int i = 0; i < validCandidates.Count; i++)
            regexes.Add(BuildFlexibleWhitespaceRegex(validCandidates[i].Primary));

        var sb = new StringBuilder(objectiveText.Length + 32);
        var spans = new List<RoleSpan>();
        var atomicRanges = new List<(int Start, int Length)>();
        int cursor = 0;
        bool modified = false;

        while (cursor < objectiveText.Length)
        {
            var (bestIndex, bestMatchLen, bestSecondary) = FindNextItemName(objectiveText, cursor, validCandidates, regexes);
            if (bestIndex < 0)
                break;

            int matchEnd = bestIndex + bestMatchLen;
            string matchedText = objectiveText.Substring(bestIndex, bestMatchLen);
            string suffixChunk = $"({bestSecondary})";
            string alreadyAppended = " " + suffixChunk;

            bool isAlreadyFollowed = matchEnd + alreadyAppended.Length <= objectiveText.Length &&
                objectiveText.AsSpan(matchEnd, alreadyAppended.Length)
                    .Equals(alreadyAppended.AsSpan(), StringComparison.OrdinalIgnoreCase);

            if (isAlreadyFollowed)
            {
                int phraseStart = sb.Length + (bestIndex - cursor);
                int copyEnd = matchEnd + alreadyAppended.Length;
                AppendSpan(sb, spans, objectiveText.Substring(cursor, copyEnd - cursor), FontRole.Primary);
                atomicRanges.Add((phraseStart, sb.Length - phraseStart));
                cursor = copyEnd;
                continue;
            }

            int atomicStart = sb.Length + (bestIndex - cursor);
            if (!secondaryFirst)
            {
                // Primary segment covers everything up to matchEnd plus the separating space " "
                // (matching StructuredTextComposition.CreateCompact).
                string beforeAndMatch = objectiveText.Substring(cursor, matchEnd - cursor) + " ";
                AppendSpan(sb, spans, beforeAndMatch, FontRole.Primary);
                AppendSpan(sb, spans, suffixChunk, FontRole.Secondary, isSubordinate: true);
            }
            else
            {
                if (bestIndex > cursor)
                    AppendSpan(sb, spans, objectiveText.Substring(cursor, bestIndex - cursor), FontRole.Primary);
                AppendSpan(sb, spans, bestSecondary, FontRole.Secondary, isSubordinate: false);
                AppendSpan(sb, spans, " ", FontRole.Primary, isSubordinate: false);
                AppendSpan(sb, spans, $"({matchedText})", FontRole.Primary, isSubordinate: true);
            }

            atomicRanges.Add((atomicStart, sb.Length - atomicStart));
            modified = true;
            cursor = matchEnd;
        }

        if (!modified)
            return null;

        if (cursor < objectiveText.Length)
            AppendSpan(sb, spans, objectiveText[cursor..], FontRole.Primary);

        return new StructuredTextComposition(sb.ToString(), spans)
        {
            AtomicPhraseRanges = atomicRanges.Count > 0 ? atomicRanges : null,
            SwapRoleProminence = secondaryFirst,
            IsInlineSubordinate = true
        };
    }

    /// <summary>
    /// Wraps overflowing bilingual quest objective lines to fit within <paramref name="maxWidth"/>
    /// while preserving exact <see cref="RoleSpan"/> boundaries and keeping <c>(Secondary)</c> chunks
    /// with any trailing punctuation intact when they fit on a single line.
    /// </summary>
    public static StructuredTextComposition WrapInlineItemNames(
        StructuredTextComposition composition,
        float maxWidth,
        Func<StructuredTextComposition, float> measureLineWidth)
    {
        if (composition == null || string.IsNullOrEmpty(composition.FullText) || maxWidth <= 0f || measureLineWidth == null)
            return composition!;

        string text = composition.FullText;
        var outLines = new List<List<(string Text, FontRole Role, bool IsSubordinate)>>();
        bool anyWrapped = false;

        int pos = 0;
        while (pos <= text.Length)
        {
            int nl = text.IndexOfAny(LineBreakChars, pos);
            int lineEnd = nl < 0 ? text.Length : nl;
            int lineLen = lineEnd - pos;

            var lineSegments = new List<(string Text, FontRole Role, bool IsSubordinate)>();
            AppendRangeAsSegments(text, composition, pos, lineLen, lineSegments);
            StructuredTextComposition lineComp = BuildCompositionFromSegments(lineSegments, composition);

            if (lineLen == 0 || measureLineWidth(lineComp) <= maxWidth)
            {
                outLines.Add(lineSegments);
            }
            else
            {
                List<List<(char Ch, FontRole Role, bool IsSubordinate)>> tokens = TokenizeLinePreservingSecondary(text, composition, pos, lineLen);
                List<List<(char Ch, FontRole Role, bool IsSubordinate)>> expandedTokens = ExpandOversizedTokens(tokens, maxWidth, measureLineWidth, composition);

                if (expandedTokens.Count <= 1)
                {
                    outLines.Add(lineSegments);
                }
                else
                {
                    var currentLine = new List<(char Ch, FontRole Role, bool IsSubordinate)>();
                    foreach (List<(char Ch, FontRole Role, bool IsSubordinate)> token in expandedTokens)
                    {
                        if (currentLine.Count == 0)
                        {
                            currentLine.AddRange(token);
                            continue;
                        }

                        var candidate = new List<(char Ch, FontRole Role, bool IsSubordinate)>(currentLine.Count + 1 + token.Count);
                        candidate.AddRange(currentLine);
                        candidate.Add((' ', FontRole.Primary, false));
                        candidate.AddRange(token);

                        if (measureLineWidth(BuildCompositionFromChars(candidate, composition)) <= maxWidth)
                        {
                            currentLine = candidate;
                        }
                        else
                        {
                            outLines.Add(CharsToSegments(currentLine));
                            currentLine = new List<(char Ch, FontRole Role, bool IsSubordinate)>(token);
                            anyWrapped = true;
                        }
                    }

                    if (currentLine.Count > 0)
                        outLines.Add(CharsToSegments(currentLine));
                }
            }

            if (nl < 0)
                break;

            pos = nl + 1;
            if (text[nl] == '\r' && pos < text.Length && text[pos] == '\n')
                pos++;
        }

        if (!anyWrapped)
            return composition;

        var finalSb = new StringBuilder(text.Length + outLines.Count);
        var finalSpans = new List<RoleSpan>();
        for (int i = 0; i < outLines.Count; i++)
        {
            if (i > 0)
                AppendSpan(finalSb, finalSpans, "\n", FontRole.Primary);

            foreach ((string segText, FontRole role, bool isSub) in outLines[i])
                AppendSpan(finalSb, finalSpans, segText, role, isSub);
        }

        return new StructuredTextComposition(finalSb.ToString(), finalSpans)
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

    private static List<List<(char Ch, FontRole Role, bool IsSubordinate)>> TokenizeLinePreservingSecondary(
        string text,
        StructuredTextComposition comp,
        int start,
        int length)
    {
        var tokens = new List<List<(char Ch, FontRole Role, bool IsSubordinate)>>();
        int end = start + length;
        int i = start;

        while (i < end)
        {
            while (i < end && (text[i] == ' ' || text[i] == '\t'))
                i++;

            if (i >= end)
                break;

            var token = new List<(char Ch, FontRole Role, bool IsSubordinate)>();
            if (TryFindAtomicRangeStartingAt(comp.AtomicPhraseRanges, i, end, out int atomicEnd))
            {
                while (i < atomicEnd)
                {
                    (FontRole r, bool sub) = comp.GetSpanAt(i);
                    token.Add((text[i], r, sub));
                    i++;
                }

                while (i < end && comp.GetRoleAt(i) != FontRole.Secondary && IsTrailingPunctuation(text[i]))
                {
                    (FontRole r, bool sub) = comp.GetSpanAt(i);
                    token.Add((text[i], r, sub));
                    i++;
                }

                tokens.Add(token);
                continue;
            }

            while (i < end)
            {
                char ch = text[i];
                (FontRole role, bool isSub) = comp.GetSpanAt(i);
                if (role == FontRole.Secondary || isSub)
                {
                    bool targetSub = isSub;
                    FontRole targetRole = role;
                    while (i < end)
                    {
                        (FontRole curR, bool curSub) = comp.GetSpanAt(i);
                        if (curR != targetRole || curSub != targetSub)
                            break;
                        token.Add((text[i], curR, curSub));
                        i++;
                    }

                    // Attach immediate trailing punctuation (e.g. "(Potato).") to the same token.
                    while (i < end && comp.GetSpanAt(i) is { Role: FontRole.Primary, IsSubordinate: false } && IsTrailingPunctuation(text[i]))
                    {
                        token.Add((text[i], FontRole.Primary, false));
                        i++;
                    }

                    if (i >= end || text[i] == ' ' || text[i] == '\t')
                        break;
                }
                else
                {
                    if (ch == ' ' || ch == '\t')
                        break;

                    token.Add((ch, role, isSub));
                    i++;
                }
            }

            if (token.Count > 0)
                tokens.Add(token);
        }

        return tokens;
    }

    private static List<List<(char Ch, FontRole Role, bool IsSubordinate)>> ExpandOversizedTokens(
        List<List<(char Ch, FontRole Role, bool IsSubordinate)>> tokens,
        float maxWidth,
        Func<StructuredTextComposition, float> measureLineWidth,
        StructuredTextComposition template)
    {
        var result = new List<List<(char Ch, FontRole Role, bool IsSubordinate)>>(tokens.Count);
        foreach (List<(char Ch, FontRole Role, bool IsSubordinate)> token in tokens)
        {
            if (token.Any(c => c.Ch == ' ' || c.Ch == '\t') &&
                measureLineWidth(BuildCompositionFromChars(token, template)) > maxWidth)
            {
                var sub = new List<(char Ch, FontRole Role, bool IsSubordinate)>();
                foreach ((char Ch, FontRole Role, bool IsSubordinate) item in token)
                {
                    if (item.Ch == ' ' || item.Ch == '\t')
                    {
                        if (sub.Count > 0)
                        {
                            result.Add(sub);
                            sub = new List<(char Ch, FontRole Role, bool IsSubordinate)>();
                        }
                    }
                    else
                    {
                        sub.Add(item);
                    }
                }
                if (sub.Count > 0)
                    result.Add(sub);
            }
            else
            {
                result.Add(token);
            }
        }
        return result;
    }

    private static bool TryFindAtomicRangeStartingAt(
        IReadOnlyList<(int Start, int Length)>? ranges,
        int index,
        int lineEnd,
        out int atomicEnd)
    {
        if (ranges != null)
        {
            for (int r = 0; r < ranges.Count; r++)
            {
                int rStart = ranges[r].Start;
                int rEnd = rStart + ranges[r].Length;
                if (rStart == index && rEnd > index && rEnd <= lineEnd)
                {
                    atomicEnd = rEnd;
                    return true;
                }
            }
        }

        atomicEnd = 0;
        return false;
    }

    internal static List<(string Primary, string Secondary)> PrepareValidCandidates(
        IReadOnlyList<(string Primary, string Secondary)> candidates,
        bool hideDuplicates,
        bool normalizeNfc = false,
        bool skipUnknownPlaceholder = false)
    {
        var validCandidates = new List<(string Primary, string Secondary)>();
        var seenPrimaries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach ((string rawPrimary, string rawSecondary) in candidates)
        {
            if (string.IsNullOrWhiteSpace(rawPrimary) || string.IsNullOrWhiteSpace(rawSecondary))
                continue;

            string primary = rawPrimary.Trim();
            if (normalizeNfc && !primary.IsNormalized(NormalizationForm.FormC))
                primary = primary.Normalize(NormalizationForm.FormC);
            if (skipUnknownPlaceholder && primary == "???")
                continue;

            string secondary = rawSecondary.Trim();
            if (normalizeNfc && !secondary.IsNormalized(NormalizationForm.FormC))
                secondary = secondary.Normalize(NormalizationForm.FormC);

            if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
                continue;

            if (seenPrimaries.Add(primary))
                validCandidates.Add((primary, secondary));
        }

        // Longest Primary first so tie-breaks at the same index favor longer item names.
        validCandidates.Sort((a, b) => b.Primary.Length.CompareTo(a.Primary.Length));
        return validCandidates;
    }

    internal static bool IsBreakableSpace(char ch) => ch is ' ' or '\t';

    internal static bool IsTrailingPunctuation(char ch) =>
        ch is '.' or ',' or '!' or '?' or ':' or ';' or '。' or '、' or '！' or '？';

    private static void AppendRangeAsSegments(
        string text,
        StructuredTextComposition comp,
        int start,
        int length,
        List<(string Text, FontRole Role, bool IsSubordinate)> output)
    {
        if (length <= 0)
            return;

        (FontRole currentRole, bool currentSub) = comp.GetSpanAt(start);
        int runStart = start;
        int end = start + length;
        for (int i = start + 1; i < end; i++)
        {
            (FontRole role, bool isSub) = comp.GetSpanAt(i);
            if (role != currentRole || isSub != currentSub)
            {
                output.Add((text[runStart..i], currentRole, currentSub));
                runStart = i;
                currentRole = role;
                currentSub = isSub;
            }
        }
        output.Add((text[runStart..end], currentRole, currentSub));
    }

    private static List<(string Text, FontRole Role, bool IsSubordinate)> CharsToSegments(List<(char Ch, FontRole Role, bool IsSubordinate)> chars)
    {
        var output = new List<(string Text, FontRole Role, bool IsSubordinate)>();
        if (chars.Count == 0)
            return output;

        var sb = new StringBuilder();
        FontRole currentRole = chars[0].Role;
        bool currentSub = chars[0].IsSubordinate;
        for (int i = 0; i < chars.Count; i++)
        {
            if (chars[i].Role != currentRole || chars[i].IsSubordinate != currentSub)
            {
                output.Add((sb.ToString(), currentRole, currentSub));
                sb.Clear();
                currentRole = chars[i].Role;
                currentSub = chars[i].IsSubordinate;
            }
            sb.Append(chars[i].Ch);
        }
        if (sb.Length > 0)
            output.Add((sb.ToString(), currentRole, currentSub));
        return output;
    }

    private static StructuredTextComposition BuildCompositionFromChars(
        List<(char Ch, FontRole Role, bool IsSubordinate)> chars,
        StructuredTextComposition template) =>
        BuildCompositionFromSegments(CharsToSegments(chars), template);

    private static StructuredTextComposition BuildCompositionFromSegments(
        List<(string Text, FontRole Role, bool IsSubordinate)> segments,
        StructuredTextComposition template)
    {
        var sb = new StringBuilder();
        var spans = new List<RoleSpan>(segments.Count);
        foreach ((string segText, FontRole role, bool isSub) in segments)
            AppendSpan(sb, spans, segText, role, isSub);

        return new StructuredTextComposition(sb.ToString(), spans)
        {
            DrawOffsetY = template.DrawOffsetY,
            ExtraBottomPadding = template.ExtraBottomPadding,
            InterLinePadOverride = template.InterLinePadOverride,
            PrimaryScaleFactor = template.PrimaryScaleFactor,
            SecondaryScaleFactor = template.SecondaryScaleFactor,
            SwapRoleProminence = template.SwapRoleProminence
        };
    }

    internal static Regex BuildFlexibleWhitespaceRegex(string primary)
    {
        string[] parts = Regex.Split(primary.Trim(), @"\s+");
        string pattern = string.Join(@"\s+", parts.Where(p => p.Length > 0).Select(Regex.Escape));
        return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static readonly string[] KoreanRightParticles =
    {
        "으로", "에서", "에게", "한테", "까지", "부터",
        "을", "를", "은", "는", "이", "가", "의", "와", "과", "도", "만", "에", "로"
    };

    private static bool IsHangulSyllable(char ch) => ch >= '\uAC00' && ch <= '\uD7A3';

    private static bool IsKoreanParticleBoundary(string text, int matchEnd)
    {
        ReadOnlySpan<char> rest = text.AsSpan(matchEnd);
        for (int i = 0; i < KoreanRightParticles.Length; i++)
        {
            string particle = KoreanRightParticles[i];
            if (rest.StartsWith(particle, StringComparison.Ordinal))
            {
                int afterIdx = matchEnd + particle.Length;
                if (afterIdx >= text.Length || IsBreakableSpace(text[afterIdx]) || !char.IsLetterOrDigit(text[afterIdx]))
                    return true;
            }
        }
        return false;
    }

    private static bool IsWordBoundaryMatch(string text, int start, int length, string pattern)
    {
        if (pattern.Length == 0 || length <= 0)
            return false;

        if (start > 0 && !IsCjkOrKana(pattern[0]) && !IsCjkOrKana(text[start - 1]) &&
            char.IsLetterOrDigit(pattern[0]) && char.IsLetterOrDigit(text[start - 1]))
        {
            return false;
        }

        int end = start + length;
        if (end < text.Length && !IsCjkOrKana(pattern[^1]) && !IsCjkOrKana(text[end]) &&
            char.IsLetterOrDigit(pattern[^1]) && char.IsLetterOrDigit(text[end]))
        {
            if (IsHangulSyllable(pattern[^1]) && IsHangulSyllable(text[end]) && IsKoreanParticleBoundary(text, end))
                return true;
            return false;
        }

        return true;
    }

    internal static bool IsCjkOrKana(char ch) =>
        (ch >= '\u3040' && ch <= '\u30FF') || // Hiragana + Katakana
        (ch >= '\u3400' && ch <= '\u4DBF') || // CJK Unified Ideographs Extension A
        (ch >= '\u4E00' && ch <= '\u9FFF') || // CJK Unified Ideographs
        (ch >= '\uFF00' && ch <= '\uFFEF');   // Fullwidth / Halfwidth forms

    internal static void AppendSpan(StringBuilder sb, List<RoleSpan> spans, string text, FontRole role, bool isSubordinate = false)
    {
        if (text.Length == 0)
            return;

        int start = sb.Length;
        sb.Append(text);

        if (spans.Count > 0 && spans[^1].Role == role && spans[^1].IsSubordinate == isSubordinate && spans[^1].Start + spans[^1].Length == start)
        {
            RoleSpan prev = spans[^1];
            spans[^1] = new RoleSpan(prev.Start, prev.Length + text.Length, role, isSubordinate);
        }
        else
        {
            spans.Add(new RoleSpan(start, text.Length, role, isSubordinate));
        }
    }

    // Both pond text and quest ruby choose the earliest valid match, then the longest at that position.
    internal static (int Index, int Length, string Secondary) FindNextItemName(
        string line, int cursor, List<(string Primary, string Secondary)> validCandidates, List<Regex> regexes)
    {
        int bestIndex = -1;
        int bestMatchLen = 0;
        string bestSecondary = string.Empty;

        for (int i = 0; i < validCandidates.Count; i++)
        {
            Match m = regexes[i].Match(line, cursor);
            while (m.Success && !IsWordBoundaryMatch(line, m.Index, m.Length, validCandidates[i].Primary))
                m = regexes[i].Match(line, m.Index + 1);

            if (!m.Success)
                continue;

            if (bestIndex < 0 || m.Index < bestIndex ||
                (m.Index == bestIndex && m.Length > bestMatchLen))
            {
                bestIndex = m.Index;
                bestMatchLen = m.Length;
                bestSecondary = validCandidates[i].Secondary;
            }
        }

        return (bestIndex, bestMatchLen, bestSecondary);
    }
}
