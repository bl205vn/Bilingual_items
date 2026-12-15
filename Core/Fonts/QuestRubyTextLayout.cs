using System.Text;
using System.Text.RegularExpressions;

namespace BilingualItems.Core.Fonts;

internal static class QuestRubyTextLayout
{
    private sealed class RubyWrapToken
    {
        public string Text { get; }
        public FontRole Role { get; }
        public string TrailingPunct { get; }
        public string? GlossText { get; }
        public FontRole GlossRole { get; }
        public bool JoinWithoutSpaceBefore { get; }
        public string FallbackPrimaryText { get; }
        public bool HasRuby => !string.IsNullOrEmpty(GlossText);

        public RubyWrapToken(
            string text,
            FontRole role,
            string trailingPunct,
            string? glossText,
            FontRole glossRole,
            bool joinWithoutSpaceBefore,
            string fallbackPrimaryText)
        {
            Text = text;
            Role = role;
            TrailingPunct = trailingPunct;
            GlossText = glossText;
            GlossRole = glossRole;
            JoinWithoutSpaceBefore = joinWithoutSpaceBefore;
            FallbackPrimaryText = fallbackPrimaryText;
        }
    }

    /// <summary>
    /// Builds a True Ruby Text <see cref="StructuredTextComposition"/> from raw quest objective text.
    /// Stage 1 lays out and wraps the primary sentence completely independently (with zero ruby annotations
    /// participating in word widths, word spacing, or line breaks). Stage 2 attaches 1-line ruby glosses
    /// to each matched base word/phrase for glyph-bound optical placement, edge clamping, and local collision handling.
    /// </summary>
    public static StructuredTextComposition? BuildQuestRubyObjectiveComposition(
        string? rawObjectiveText,
        IReadOnlyList<(string Primary, string Secondary)> candidates,
        bool secondaryFirst,
        bool hideDuplicates,
        float maxWidth,
        Func<StructuredTextComposition, float> measureLineWidth)
    {
        if (string.IsNullOrWhiteSpace(rawObjectiveText) || candidates == null || candidates.Count == 0 || maxWidth <= 0f || measureLineWidth == null)
            return null;

        string normalizedInput = rawObjectiveText.IsNormalized(NormalizationForm.FormC)
            ? rawObjectiveText
            : rawObjectiveText.Normalize(NormalizationForm.FormC);

        List<(string Primary, string Secondary)> validCandidates = ItemNameInTextLayout.PrepareValidCandidates(
            candidates,
            hideDuplicates,
            normalizeNfc: true,
            skipUnknownPlaceholder: true);
        if (validCandidates.Count == 0)
            return null;

        var regexes = new List<Regex>(validCandidates.Count);
        for (int i = 0; i < validCandidates.Count; i++)
            regexes.Add(ItemNameInTextLayout.BuildFlexibleWhitespaceRegex(validCandidates[i].Primary));

        string[] explicitLines = normalizedInput.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        var wrappedLines = new List<List<RubyWrapToken>>(explicitLines.Length);
        bool anyRubyToken = false;

        for (int li = 0; li < explicitLines.Length; li++)
        {
            string line = explicitLines[li];
            if (line.Length == 0)
            {
                wrappedLines.Add(new List<RubyWrapToken>(0));
                continue;
            }

            List<RubyWrapToken> lineTokens = TokenizeLineForRuby(line, validCandidates, regexes, secondaryFirst, out bool lineHasRuby);
            if (lineHasRuby)
                anyRubyToken = true;

            if (lineTokens.Count == 0 || measureLineWidth(BuildBaseOnlyComposition(lineTokens, secondaryFirst)) <= maxWidth)
            {
                wrappedLines.Add(lineTokens);
                continue;
            }

            var currentLine = new List<RubyWrapToken>();
            for (int ti = 0; ti < lineTokens.Count; ti++)
            {
                AppendTokenIndependentlyByBaseWidth(
                    lineTokens[ti],
                    currentLine,
                    wrappedLines,
                    secondaryFirst,
                    maxWidth,
                    measureLineWidth);
            }

            if (currentLine.Count > 0)
                wrappedLines.Add(currentLine);
        }

        if (!anyRubyToken)
            return null;

        var finalSb = new StringBuilder(normalizedInput.Length + 32);
        var finalSpans = new List<RoleSpan>();
        var finalRubies = new List<RubyAnnotation>();

        for (int i = 0; i < wrappedLines.Count; i++)
        {
            if (i > 0)
                ItemNameInTextLayout.AppendSpan(finalSb, finalSpans, "\n", FontRole.Primary);

            List<RubyWrapToken> tokens = wrappedLines[i];
            if (tokens.Count > 0)
                AppendRubyTokensToComposition(tokens, finalSb, finalSpans, finalRubies);
        }

        if (finalRubies.Count == 0)
            return null;

        return new StructuredTextComposition(finalSb.ToString(), finalSpans)
        {
            RubyAnnotations = finalRubies,
            UseExplicitDialogueSecondary = secondaryFirst,
            SecondaryScaleFactor = 1f,
            RubyMaxLineWidth = maxWidth
        };
    }

    private static void AppendTokenIndependentlyByBaseWidth(
        RubyWrapToken tok,
        List<RubyWrapToken> currentLine,
        List<List<RubyWrapToken>> wrappedLines,
        bool secondaryFirst,
        float maxWidth,
        Func<StructuredTextComposition, float> measureLineWidth)
    {
        if (currentLine.Count > 0)
        {
            currentLine.Add(tok);
            if (measureLineWidth(BuildBaseOnlyComposition(currentLine, secondaryFirst)) <= maxWidth)
                return;

            currentLine.RemoveAt(currentLine.Count - 1);
            wrappedLines.Add(new List<RubyWrapToken>(currentLine));
            currentLine.Clear();
        }

        var singleProbe = new List<RubyWrapToken>(1) { tok };
        if (!tok.HasRuby || measureLineWidth(BuildBaseOnlyComposition(singleProbe, secondaryFirst)) <= maxWidth)
        {
            currentLine.Add(tok);
            return;
        }

        // Base item phrase itself exceeds maxWidth on an empty line: split base phrase into word/CJK segments
        // while keeping the ruby annotation attached to its primary segment so no ruby is dropped.
        List<RubyWrapToken> baseSubTokens = SplitOversizedBaseTokenPreservingRuby(tok);
        for (int si = 0; si < baseSubTokens.Count; si++)
        {
            RubyWrapToken subTok = baseSubTokens[si];
            if (currentLine.Count == 0)
            {
                currentLine.Add(subTok);
                continue;
            }

            currentLine.Add(subTok);
            if (measureLineWidth(BuildBaseOnlyComposition(currentLine, secondaryFirst)) > maxWidth)
            {
                currentLine.RemoveAt(currentLine.Count - 1);
                wrappedLines.Add(new List<RubyWrapToken>(currentLine));
                currentLine.Clear();
                currentLine.Add(subTok);
            }
        }
    }

    private static List<RubyWrapToken> SplitOversizedBaseTokenPreservingRuby(RubyWrapToken tok)
    {
        List<RubyWrapToken> rawParts = SplitPlainIntoTokens(tok.Text, firstJoinsWithoutSpace: false);
        if (rawParts.Count <= 1)
            return new List<RubyWrapToken>(1) { tok };

        int anchorIdx = 0;
        for (int i = 1; i < rawParts.Count; i++)
        {
            if (rawParts[i].Text.Length > rawParts[anchorIdx].Text.Length)
                anchorIdx = i;
        }

        var result = new List<RubyWrapToken>(rawParts.Count);
        for (int i = 0; i < rawParts.Count; i++)
        {
            RubyWrapToken p = rawParts[i];
            bool isLast = i == rawParts.Count - 1;
            bool isAnchor = i == anchorIdx;
            result.Add(new RubyWrapToken(
                p.Text,
                tok.Role,
                isLast ? tok.TrailingPunct : string.Empty,
                isAnchor ? tok.GlossText : null,
                tok.GlossRole,
                i == 0 ? tok.JoinWithoutSpaceBefore : p.JoinWithoutSpaceBefore,
                p.Text));
        }

        return result;
    }

    private static List<RubyWrapToken> TokenizeLineForRuby(
        string line,
        List<(string Primary, string Secondary)> validCandidates,
        List<Regex> regexes,
        bool secondaryFirst,
        out bool anyRubyToken)
    {
        var tokens = new List<RubyWrapToken>();
        anyRubyToken = false;
        int cursor = 0;
        bool nextJoinsWithoutSpace = false;

        while (cursor < line.Length)
        {
            var (bestIndex, bestMatchLen, bestSecondary) = ItemNameInTextLayout.FindNextItemName(line, cursor, validCandidates, regexes);
            if (bestIndex < 0)
                break;

            if (bestIndex > cursor)
            {
                string beforeChunk = line.Substring(cursor, bestIndex - cursor);
                bool endsWithWhitespace = ItemNameInTextLayout.IsBreakableSpace(beforeChunk[^1]);
                foreach (RubyWrapToken pt in SplitPlainIntoTokens(beforeChunk, nextJoinsWithoutSpace))
                    tokens.Add(pt);
                nextJoinsWithoutSpace = !endsWithWhitespace;
            }

            int matchEnd = bestIndex + bestMatchLen;
            string matchedPrimary = line.Substring(bestIndex, bestMatchLen);
            int punctEnd = matchEnd;
            while (punctEnd < line.Length && ItemNameInTextLayout.IsTrailingPunctuation(line[punctEnd]))
                punctEnd++;
            if (punctEnd == matchEnd && punctEnd < line.Length && line[punctEnd] is '-' or '\'' or '\u2019')
            {
                int cliticEnd = punctEnd + 1;
                while (cliticEnd < line.Length && !ItemNameInTextLayout.IsBreakableSpace(line[cliticEnd]) && !ItemNameInTextLayout.IsCjkOrKana(line[cliticEnd]))
                    cliticEnd++;
                if (cliticEnd - punctEnd <= 8)
                {
                    var (nextMatchIdx, _, _) = ItemNameInTextLayout.FindNextItemName(line, punctEnd, validCandidates, regexes);
                    if (nextMatchIdx < 0 || nextMatchIdx >= cliticEnd)
                        punctEnd = cliticEnd;
                }
            }
            string trailingPunct = punctEnd > matchEnd ? line.Substring(matchEnd, punctEnd - matchEnd) : string.Empty;

            string baseText = secondaryFirst ? bestSecondary : matchedPrimary;
            string glossText = secondaryFirst ? matchedPrimary : bestSecondary;
            FontRole baseRole = secondaryFirst ? FontRole.Secondary : FontRole.Primary;
            FontRole glossRole = secondaryFirst ? FontRole.Primary : FontRole.Secondary;

            tokens.Add(new RubyWrapToken(
                baseText,
                baseRole,
                trailingPunct,
                glossText,
                glossRole,
                nextJoinsWithoutSpace,
                matchedPrimary));
            anyRubyToken = true;

            cursor = punctEnd;
            nextJoinsWithoutSpace = cursor < line.Length && !ItemNameInTextLayout.IsBreakableSpace(line[cursor]);
        }

        if (cursor < line.Length)
        {
            string tail = line[cursor..];
            foreach (RubyWrapToken pt in SplitPlainIntoTokens(tail, nextJoinsWithoutSpace))
                tokens.Add(pt);
        }

        return tokens;
    }

    private static List<RubyWrapToken> SplitPlainIntoTokens(string text, bool firstJoinsWithoutSpace)
    {
        var result = new List<RubyWrapToken>();
        int i = 0;
        bool isFirst = true;

        while (i < text.Length)
        {
            bool hadSpace = false;
            while (i < text.Length && ItemNameInTextLayout.IsBreakableSpace(text[i]))
            {
                hadSpace = true;
                i++;
            }

            if (i >= text.Length)
                break;

            int wordStart = i;
            while (i < text.Length && !ItemNameInTextLayout.IsBreakableSpace(text[i]))
                i++;

            string word = text.Substring(wordStart, i - wordStart);
            bool joinFirst = isFirst && firstJoinsWithoutSpace && !hadSpace;
            isFirst = false;

            if (!ContainsCjkOrKana(word))
            {
                result.Add(new RubyWrapToken(word, FontRole.Primary, string.Empty, null, FontRole.Secondary, joinFirst, word));
            }
            else
            {
                // Split CJK/Kana strings smoothly so Japanese/Chinese text wraps without relying on spaces.
                int wi = 0;
                bool firstSub = true;
                while (wi < word.Length)
                {
                    int subStart = wi;
                    if (ItemNameInTextLayout.IsCjkOrKana(word[wi]))
                    {
                        wi++;
                        while (wi < word.Length && ItemNameInTextLayout.IsTrailingPunctuation(word[wi]))
                            wi++;
                    }
                    else
                    {
                        while (wi < word.Length && !ItemNameInTextLayout.IsCjkOrKana(word[wi]))
                            wi++;
                    }

                    string sub = word.Substring(subStart, wi - subStart);
                    bool join = firstSub ? joinFirst : true;
                    firstSub = false;
                    result.Add(new RubyWrapToken(sub, FontRole.Primary, string.Empty, null, FontRole.Secondary, join, sub));
                }
            }
        }

        return result;
    }

    private static bool ContainsCjkOrKana(string s)
    {
        for (int i = 0; i < s.Length; i++)
        {
            if (ItemNameInTextLayout.IsCjkOrKana(s[i]))
                return true;
        }
        return false;
    }

    private static StructuredTextComposition BuildBaseOnlyComposition(
        List<RubyWrapToken> tokens,
        bool secondaryFirst)
    {
        var sb = new StringBuilder();
        var spans = new List<RoleSpan>(tokens.Count * 2);
        for (int i = 0; i < tokens.Count; i++)
        {
            RubyWrapToken tok = tokens[i];
            if (i > 0 && !tok.JoinWithoutSpaceBefore)
                ItemNameInTextLayout.AppendSpan(sb, spans, " ", FontRole.Primary);

            ItemNameInTextLayout.AppendSpan(sb, spans, tok.Text, tok.Role);
            if (!string.IsNullOrEmpty(tok.TrailingPunct))
                ItemNameInTextLayout.AppendSpan(sb, spans, tok.TrailingPunct, FontRole.Primary);
        }

        return new StructuredTextComposition(sb.ToString(), spans)
        {
            UseExplicitDialogueSecondary = secondaryFirst
        };
    }

    private static void AppendRubyTokensToComposition(
        List<RubyWrapToken> tokens,
        StringBuilder sb,
        List<RoleSpan> spans,
        List<RubyAnnotation> rubies)
    {
        for (int i = 0; i < tokens.Count; i++)
        {
            RubyWrapToken tok = tokens[i];
            if (i > 0 && !tok.JoinWithoutSpaceBefore)
                ItemNameInTextLayout.AppendSpan(sb, spans, " ", FontRole.Primary);

            int baseStart = sb.Length;
            ItemNameInTextLayout.AppendSpan(sb, spans, tok.Text, tok.Role);
            if (tok.HasRuby)
                rubies.Add(new RubyAnnotation(baseStart, tok.Text.Length, tok.GlossText!, tok.GlossRole));

            if (!string.IsNullOrEmpty(tok.TrailingPunct))
                ItemNameInTextLayout.AppendSpan(sb, spans, tok.TrailingPunct, FontRole.Primary);
        }
    }
}
