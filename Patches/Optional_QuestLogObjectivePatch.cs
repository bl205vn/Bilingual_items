using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Quests;
using StardewValley.SpecialOrders;
using StardewValley.SpecialOrders.Objectives;

namespace BilingualItems.Patches;

/// <summary>
/// Phase 2 optional Harmony patch on <see cref="QuestLog.draw"/> that attaches compact bilingual
/// secondary item names strictly to QuestLog objective lines (<c>_objectiveText</c>),
/// leaving quest titles and narrative prose untouched and never mutating quest data (LOCK-02).
/// </summary>
public static class Optional_QuestLogObjectivePatch
{
    private static readonly AccessTools.FieldRef<QuestLog, int>? QuestPageRef =
        TryCreateFieldRef<QuestLog, int>("questPage");
    private static readonly AccessTools.FieldRef<QuestLog, IQuest?>? ShownQuestRef =
        TryCreateFieldRef<QuestLog, IQuest?>("_shownQuest");
    private static readonly AccessTools.FieldRef<QuestLog, List<string>?>? ObjectiveTextRef =
        TryCreateFieldRef<QuestLog, List<string>?>("_objectiveText");

    internal static bool IsQuestPageBound => QuestPageRef != null;
    internal static bool IsShownQuestBound => ShownQuestRef != null;
    internal static bool IsObjectiveTextBound => ObjectiveTextRef != null;

    private static readonly ConcurrentDictionary<Type, FieldInfo?> ContextTagSetsFields = new();
    private static readonly char[] TagSeparators = { ',', ' ', '\t' };
    private static readonly char[] LineBreakChars = { '\r', '\n' };
    private static readonly Dictionary<string, string> VanillaBasicQuestItemIds = new(StringComparer.Ordinal)
    {
        ["2"] = "(O)394", // Mysterious Qi: Rainbow Shell in railroad box (GameLocation.cs:9317)
        ["3"] = "(O)284"  // Mysterious Qi: 10 Beets in Mayor Lewis's fridge (ManorHouse.cs:41)
    };

    private static Dictionary<string, List<string>>? _itemNameTagIndex;
    private static IQuest? _cachedQuest;
    private static int _cachedWrapWidth;
    private static bool _cachedSecondaryFirst;
    private static string _cachedSecondaryLang = string.Empty;
    private static string _cachedLiveLocale = string.Empty;
    private static bool _cachedFallbackToEn;
    private static bool _cachedHideDuplicates;
    private static SecondaryFontSizeMode _cachedFontMode;
    private static int _cachedFontGeneration;
    private static Gender _cachedGender;
    private static string[]? _cachedObjectiveSnapshot;
    private static List<(string VanillaKey, StructuredTextComposition Composition)>? _cachedEntries;
    private static readonly object CacheSync = new();

    public static void InvalidateCaches()
    {
        lock (CacheSync)
        {
            _itemNameTagIndex = null;
            _cachedQuest = null;
            _cachedObjectiveSnapshot = null;
            _cachedEntries = null;
        }
    }

    private static AccessTools.FieldRef<TOwner, TField>? TryCreateFieldRef<TOwner, TField>(string fieldName)
    {
        try
        {
            return AccessTools.FieldRefAccess<TOwner, TField>(fieldName);
        }
        catch
        {
            return null;
        }
    }

    private static readonly Dictionary<string, string> ContextIdPrefixMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["o"] = "(O)",
        ["bc"] = "(BC)",
        ["bo"] = "(BC)",
        ["f"] = "(F)",
        ["w"] = "(W)",
        ["h"] = "(H)",
        ["b"] = "(B)",
        ["s"] = "(S)",
        ["p"] = "(P)",
        ["t"] = "(T)",
        ["tr"] = "(TR)",
        ["m"] = "(M)"
    };

    private static IItemNameResolver? _resolver;
    private static ISourceCatalog? _catalog;
    private static Func<ModConfig>? _getConfig;
    private static Func<string>? _getLiveLocale;
    private static Func<bool>? _isEnabled;
    private static Action<string>? _warnOnce;
    private static bool _loggedError;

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

    private sealed class RubyWrapToken
    {
        public string Text { get; }
        public FontRole Role { get; }
        public string TrailingPunct { get; }
        public string? GlossText { get; }
        public FontRole GlossRole { get; }
        public bool JoinWithoutSpaceBefore { get; }
        public string FallbackPrimaryText { get; }
        public float RubyScaleOverride { get; set; } = 1f;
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

        public RubyWrapToken WithoutRuby() =>
            new(FallbackPrimaryText, FontRole.Primary, TrailingPunct, null, GlossRole, JoinWithoutSpaceBefore, FallbackPrimaryText);
    }

    /// <summary>
    /// Builds a True Ruby Text <see cref="StructuredTextComposition"/> from raw quest objective text
    /// (preserving explicit newlines without vanilla mid-item line-splits), centering the gloss directly
    /// beneath each matched item and atomically wrapping within <paramref name="maxWidth"/>.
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

        List<(string Primary, string Secondary)> validCandidates = PrepareValidCandidates(candidates, hideDuplicates);
        if (validCandidates.Count == 0)
            return null;

        var regexes = new List<Regex>(validCandidates.Count);
        for (int i = 0; i < validCandidates.Count; i++)
            regexes.Add(BuildFlexibleWhitespaceRegex(validCandidates[i].Primary));

        string[] explicitLines = normalizedInput.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
        var wrappedLineTokenLists = new List<(List<RubyWrapToken> Tokens, float Scale)>(explicitLines.Length);
        bool anyRubyToken = false;

        for (int li = 0; li < explicitLines.Length; li++)
        {
            string line = explicitLines[li];
            if (line.Length == 0)
            {
                wrappedLineTokenLists.Add((new List<RubyWrapToken>(0), 1f));
                continue;
            }

            List<RubyWrapToken> lineTokens = TokenizeLineForRuby(line, validCandidates, regexes, secondaryFirst, out bool lineHasRuby);
            if (lineHasRuby)
                anyRubyToken = true;

            if (lineTokens.Count == 0)
            {
                wrappedLineTokenLists.Add((lineTokens, 1f));
                continue;
            }

            StructuredTextComposition fullComp = BuildCompositionFromRubyTokens(lineTokens, 1f, secondaryFirst, maxWidth);
            if (measureLineWidth(fullComp) <= maxWidth)
            {
                wrappedLineTokenLists.Add((lineTokens, 1f));
                continue;
            }

            var currentLine = new List<RubyWrapToken>();
            float currentScale = 1f;
            for (int ti = 0; ti < lineTokens.Count; ti++)
            {
                RubyWrapToken tok = lineTokens[ti];
                if (currentLine.Count == 0)
                {
                    if (tok.HasRuby)
                    {
                        if (!TryFitSingleRubyToken(tok, secondaryFirst, maxWidth, measureLineWidth, out float fittedScale, out RubyWrapToken fittedTok))
                        {
                            AppendFallbackPlainTokens(
                                currentLine,
                                ref currentScale,
                                tok,
                                tok.JoinWithoutSpaceBefore,
                                secondaryFirst,
                                maxWidth,
                                measureLineWidth,
                                wrappedLineTokenLists);
                            continue;
                        }

                        tok = fittedTok;
                        currentScale = Math.Min(currentScale, fittedScale);
                    }

                    currentLine.Add(tok);
                    continue;
                }

                currentLine.Add(tok);
                float candScale = Math.Min(currentScale, tok.RubyScaleOverride);
                if (measureLineWidth(BuildCompositionFromRubyTokens(currentLine, candScale, secondaryFirst, maxWidth)) <= maxWidth)
                {
                    currentScale = candScale;
                }
                else
                {
                    currentLine.RemoveAt(currentLine.Count - 1);
                    wrappedLineTokenLists.Add((currentLine, currentScale));
                    currentLine = new List<RubyWrapToken>();
                    currentScale = 1f;

                    if (tok.HasRuby)
                    {
                        if (!TryFitSingleRubyToken(tok, secondaryFirst, maxWidth, measureLineWidth, out float newFittedScale, out RubyWrapToken newFittedTok))
                        {
                            AppendFallbackPlainTokens(
                                currentLine,
                                ref currentScale,
                                tok,
                                false,
                                secondaryFirst,
                                maxWidth,
                                measureLineWidth,
                                wrappedLineTokenLists);
                        }
                        else
                        {
                            currentScale = newFittedScale;
                            currentLine.Add(newFittedTok);
                        }
                    }
                    else
                    {
                        currentLine.Add(tok);
                    }
                }
            }

            if (currentLine.Count > 0)
                wrappedLineTokenLists.Add((currentLine, currentScale));
        }

        if (!anyRubyToken)
            return null;

        var finalSb = new StringBuilder(normalizedInput.Length + 32);
        var finalSpans = new List<RoleSpan>();
        var finalRubies = new List<RubyAnnotation>();
        float finalMinScale = 1f;
        bool hasAnyFinalRuby = false;

        for (int i = 0; i < wrappedLineTokenLists.Count; i++)
        {
            if (i > 0)
                AppendSpan(finalSb, finalSpans, "\n", FontRole.Primary);

            (List<RubyWrapToken> tokens, float lineScale) = wrappedLineTokenLists[i];
            if (lineScale < finalMinScale)
                finalMinScale = lineScale;

            if (tokens.Count > 0)
            {
                AppendRubyTokensToComposition(tokens, finalSb, finalSpans, finalRubies);
                for (int t = 0; t < tokens.Count; t++)
                {
                    if (tokens[t].HasRuby)
                    {
                        hasAnyFinalRuby = true;
                        break;
                    }
                }
            }
        }

        if (!hasAnyFinalRuby)
            return null;

        return new StructuredTextComposition(finalSb.ToString(), finalSpans)
        {
            RubyAnnotations = finalRubies.Count > 0 ? finalRubies : null,
            UseExplicitDialogueSecondary = secondaryFirst,
            SecondaryScaleFactor = finalMinScale,
            RubyMaxLineWidth = maxWidth
        };
    }

    private static void AppendFallbackPlainTokens(
        List<RubyWrapToken> currentLine,
        ref float currentScale,
        RubyWrapToken rubyTok,
        bool joinFirstWithoutSpace,
        bool secondaryFirst,
        float maxWidth,
        Func<StructuredTextComposition, float> measureLineWidth,
        List<(List<RubyWrapToken> Tokens, float Scale)> wrappedLineTokenLists)
    {
        List<RubyWrapToken> fallbackTokens = SplitPlainIntoTokens(rubyTok.FallbackPrimaryText + rubyTok.TrailingPunct, joinFirstWithoutSpace);
        for (int fi = 0; fi < fallbackTokens.Count; fi++)
        {
            RubyWrapToken fallbackTok = fallbackTokens[fi];
            if (currentLine.Count == 0)
            {
                currentLine.Add(fallbackTok);
                continue;
            }

            currentLine.Add(fallbackTok);
            if (measureLineWidth(BuildCompositionFromRubyTokens(currentLine, currentScale, secondaryFirst, maxWidth)) > maxWidth)
            {
                currentLine.RemoveAt(currentLine.Count - 1);
                wrappedLineTokenLists.Add((currentLine, currentScale));
                currentLine = new List<RubyWrapToken> { fallbackTok };
                currentScale = 1f;
            }
        }
    }

    private static List<(string Primary, string Secondary)> PrepareValidCandidates(
        IReadOnlyList<(string Primary, string Secondary)> candidates,
        bool hideDuplicates)
    {
        var validCandidates = new List<(string Primary, string Secondary)>();
        var seenPrimaries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach ((string rawPrimary, string rawSecondary) in candidates)
        {
            if (string.IsNullOrWhiteSpace(rawPrimary) || string.IsNullOrWhiteSpace(rawSecondary))
                continue;

            string primary = rawPrimary.Trim();
            primary = primary.IsNormalized(NormalizationForm.FormC) ? primary : primary.Normalize(NormalizationForm.FormC);
            if (primary == "???")
                continue;

            string secondary = rawSecondary.Trim();
            secondary = secondary.IsNormalized(NormalizationForm.FormC) ? secondary : secondary.Normalize(NormalizationForm.FormC);

            if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
                continue;

            if (seenPrimaries.Add(primary))
                validCandidates.Add((primary, secondary));
        }

        validCandidates.Sort((a, b) => b.Primary.Length.CompareTo(a.Primary.Length));
        return validCandidates;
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

            if (bestIndex < 0)
                break;

            if (bestIndex > cursor)
            {
                string beforeChunk = line.Substring(cursor, bestIndex - cursor);
                bool endsWithWhitespace = IsBreakableSpace(beforeChunk[^1]);
                foreach (RubyWrapToken pt in SplitPlainIntoTokens(beforeChunk, nextJoinsWithoutSpace))
                    tokens.Add(pt);
                nextJoinsWithoutSpace = !endsWithWhitespace;
            }

            int matchEnd = bestIndex + bestMatchLen;
            string matchedPrimary = line.Substring(bestIndex, bestMatchLen);
            int punctEnd = matchEnd;
            while (punctEnd < line.Length && IsTrailingPunctuation(line[punctEnd]))
                punctEnd++;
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
            nextJoinsWithoutSpace = cursor < line.Length && !IsBreakableSpace(line[cursor]);
        }

        if (cursor < line.Length)
        {
            string tail = line[cursor..];
            foreach (RubyWrapToken pt in SplitPlainIntoTokens(tail, nextJoinsWithoutSpace))
                tokens.Add(pt);
        }

        return tokens;
    }

    private static bool IsBreakableSpace(char ch) => ch is ' ' or '\t';

    private static List<RubyWrapToken> SplitPlainIntoTokens(string text, bool firstJoinsWithoutSpace)
    {
        var result = new List<RubyWrapToken>();
        int i = 0;
        bool isFirst = true;

        while (i < text.Length)
        {
            bool hadSpace = false;
            while (i < text.Length && IsBreakableSpace(text[i]))
            {
                hadSpace = true;
                i++;
            }

            if (i >= text.Length)
                break;

            int wordStart = i;
            while (i < text.Length && !IsBreakableSpace(text[i]))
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
                    if (IsCjkOrKana(word[wi]))
                    {
                        wi++;
                        while (wi < word.Length && IsTrailingPunctuation(word[wi]))
                            wi++;
                    }
                    else
                    {
                        while (wi < word.Length && !IsCjkOrKana(word[wi]))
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
            if (IsCjkOrKana(s[i]))
                return true;
        }
        return false;
    }

    private static bool TryFitSingleRubyToken(
        RubyWrapToken token,
        bool secondaryFirst,
        float maxWidth,
        Func<StructuredTextComposition, float> measureLineWidth,
        out float fittedScale,
        out RubyWrapToken fittedToken)
    {
        float[] candidateScales = { 1f, 0.80f, 0.72f };
        for (int i = 0; i < candidateScales.Length; i++)
        {
            float sc = candidateScales[i];
            var testList = new List<RubyWrapToken>(1) { token };
            StructuredTextComposition comp = BuildCompositionFromRubyTokens(testList, sc, secondaryFirst, maxWidth);
            if (measureLineWidth(comp) <= maxWidth)
            {
                fittedScale = sc;
                fittedToken = new RubyWrapToken(
                    token.Text,
                    token.Role,
                    token.TrailingPunct,
                    token.GlossText,
                    token.GlossRole,
                    token.JoinWithoutSpaceBefore,
                    token.FallbackPrimaryText)
                {
                    RubyScaleOverride = sc
                };
                return true;
            }
        }

        fittedScale = 1f;
        fittedToken = token.WithoutRuby();
        return false;
    }

    private static StructuredTextComposition BuildCompositionFromRubyTokens(
        List<RubyWrapToken> tokens,
        float secondaryScaleFactor,
        bool secondaryFirst,
        float maxWidth = 0f)
    {
        var sb = new StringBuilder();
        var spans = new List<RoleSpan>(tokens.Count * 2);
        var rubies = new List<RubyAnnotation>(2);
        AppendRubyTokensToComposition(tokens, sb, spans, rubies);

        return new StructuredTextComposition(sb.ToString(), spans)
        {
            RubyAnnotations = rubies.Count > 0 ? rubies : null,
            UseExplicitDialogueSecondary = secondaryFirst,
            SecondaryScaleFactor = secondaryScaleFactor,
            RubyMaxLineWidth = maxWidth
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
                AppendSpan(sb, spans, " ", FontRole.Primary);

            int baseStart = sb.Length;
            AppendSpan(sb, spans, tok.Text, tok.Role);
            if (tok.HasRuby)
                rubies.Add(new RubyAnnotation(baseStart, tok.Text.Length, tok.GlossText!, tok.GlossRole));

            if (!string.IsNullOrEmpty(tok.TrailingPunct))
                AppendSpan(sb, spans, tok.TrailingPunct, FontRole.Primary);
        }
    }

    /// <summary>
    /// Builds a <see cref="StructuredTextComposition"/> for a quest objective line by appending
    /// <c> ({Secondary})</c> after matched primary item names in a single non-overlapping pass,
    /// preferring the longest primary match at each position and preventing duplicate appends.
    /// </summary>
    public static StructuredTextComposition? BuildQuestObjectiveComposition(
        string? objectiveText,
        IReadOnlyList<(string Primary, string Secondary)> candidates,
        bool hideDuplicates,
        bool secondaryFirst = false)
    {
        if (string.IsNullOrWhiteSpace(objectiveText) || candidates == null || candidates.Count == 0)
            return null;

        var validCandidates = new List<(string Primary, string Secondary)>();
        var seenPrimaries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach ((string rawPrimary, string rawSecondary) in candidates)
        {
            if (string.IsNullOrWhiteSpace(rawPrimary) || string.IsNullOrWhiteSpace(rawSecondary))
                continue;

            string primary = rawPrimary.Trim();
            string secondary = rawSecondary.Trim();

            if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
                continue;

            if (seenPrimaries.Add(primary))
                validCandidates.Add((primary, secondary));
        }

        if (validCandidates.Count == 0)
            return null;

        // Longest Primary first so tie-breaks at the same index favor longer item names.
        validCandidates.Sort((a, b) => b.Primary.Length.CompareTo(a.Primary.Length));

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
            int bestIndex = -1;
            int bestMatchLen = 0;
            string bestSecondary = string.Empty;

            for (int i = 0; i < validCandidates.Count; i++)
            {
                Match m = regexes[i].Match(objectiveText, cursor);
                while (m.Success && !IsWordBoundaryMatch(objectiveText, m.Index, m.Length, validCandidates[i].Primary))
                    m = regexes[i].Match(objectiveText, m.Index + 1);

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
    public static StructuredTextComposition WrapQuestObjectiveComposition(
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

    private static bool IsTrailingPunctuation(char ch) =>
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

    /// <summary>
    /// Extracts referenced item IDs from standard <see cref="Quest"/> subclasses and <see cref="SpecialOrder"/>s
    /// without mutating any quest or order state.
    /// </summary>
    public static IReadOnlyList<string> ExtractQuestItemIds(object? quest)
    {
        if (quest == null)
            return Array.Empty<string>();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new List<string>();

        switch (quest)
        {
            case FishingQuest fq:
                AddItemId(fq.ItemId?.Value, seen, ids);
                break;
            case ItemDeliveryQuest dq:
                AddItemId(dq.ItemId?.Value, seen, ids);
                break;
            case ResourceCollectionQuest rq:
                AddItemId(rq.ItemId?.Value, seen, ids);
                break;
            case ItemHarvestQuest hq:
                AddItemId(hq.ItemId?.Value, seen, ids);
                break;
            case CraftingQuest cq:
                AddItemId(cq.ItemId?.Value, seen, ids);
                break;
            case LostItemQuest lq:
                AddItemId(lq.ItemId?.Value, seen, ids);
                break;
            case SecretLostItemQuest slq:
                AddItemId(slq.ItemId?.Value, seen, ids);
                break;
            case SpecialOrder order:
                if (order.objectives != null)
                {
                    foreach (OrderObjective objective in order.objectives)
                        ExtractContextTagsFromObjective(objective, seen, ids);
                }

                if (order.preSelectedItems != null)
                {
                    foreach (string val in order.preSelectedItems.Values)
                        AddItemId(val, seen, ids);
                }

                AddItemId(order.itemToRemoveOnEnd?.Value, seen, ids);
                break;
        }

        if (quest is Quest baseQuest && ids.Count == 0 && !string.IsNullOrWhiteSpace(baseQuest.id?.Value))
        {
            TryExtractItemIdsFromRawQuestData(baseQuest.id.Value, seen, ids);
            if (ids.Count == 0 && VanillaBasicQuestItemIds.TryGetValue(baseQuest.id.Value, out string? basicItemId))
                AddItemId(basicItemId, seen, ids);
        }

        return ids;
    }

    public static IReadOnlyList<string> ExtractObjectiveItemIds(OrderObjective? objective)
    {
        if (objective == null)
            return Array.Empty<string>();

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new List<string>();
        ExtractContextTagsFromObjective(objective, seen, ids);
        return ids;
    }

    public sealed record QuestAuditPreview(
        string Summary,
        IReadOnlyList<string> ItemIds,
        IReadOnlyList<(string Raw, string Bilingual)> Objectives);

    public static QuestAuditPreview PreviewQuestBilingualObjectives(
        IQuest quest,
        IItemNameResolver resolver,
        ISourceCatalog catalog,
        ModConfig cfg,
        string liveLocale,
        int wrapWidth = 640)
    {
        if (quest == null || resolver == null || catalog == null || cfg == null)
            return new QuestAuditPreview("<null>", Array.Empty<string>(), Array.Empty<(string, string)>());

        string name = TrySafeReadString(() => quest.GetName()) ?? quest.GetType().Name;
        string summary = $"{quest.GetType().Name}: {name}";
        IReadOnlyList<string> itemIds = ExtractQuestItemIds(quest);

        List<string>? objectiveLines = null;
        try { objectiveLines = quest.GetObjectiveDescriptions(); }
        catch { objectiveLines = null; }

        if (objectiveLines == null || objectiveLines.Count == 0)
            return new QuestAuditPreview(summary, itemIds, Array.Empty<(string, string)>());

        SourceId primarySource = catalog.ResolvePrimarySource("auto", liveLocale);
        SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
        bool isEnglishPrimary = primarySource.IsBaseOrEnglish;
        var questWideCandidates = BuildCandidates(itemIds, resolver, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, isEnglishPrimary);

        var results = new List<(string Raw, string Bilingual)>(objectiveLines.Count);
        SpecialOrder? order = quest as SpecialOrder;
        for (int i = 0; i < objectiveLines.Count; i++)
        {
            string line = objectiveLines[i];
            if (string.IsNullOrWhiteSpace(line))
                continue;

            StructuredTextComposition? comp = null;
            if (order?.objectives != null && i < order.objectives.Count)
            {
                IReadOnlyList<string> perObjIds = ExtractObjectiveItemIds(order.objectives[i]);
                if (perObjIds.Count > 0)
                {
                    var objCandidates = BuildCandidates(perObjIds, resolver, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, isEnglishPrimary);
                    comp = BuildQuestRubyObjectiveComposition(
                        line,
                        objCandidates,
                        cfg.SecondaryFirst,
                        cfg.HideDuplicateNames,
                        Math.Max(1f, wrapWidth),
                        static c => PipelineC_CraftingRecipePatch.MeasureCompositionSize(Game1.dialogueFont, c, 12f).X);
                }
            }

            if (comp == null && questWideCandidates.Count > 0)
            {
                comp = BuildQuestRubyObjectiveComposition(
                    line,
                    questWideCandidates,
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    Math.Max(1f, wrapWidth),
                    static c => PipelineC_CraftingRecipePatch.MeasureCompositionSize(Game1.dialogueFont, c, 12f).X);
            }

            if (comp != null)
            {
                string rubySummary = comp.RubyAnnotations is { Count: > 0 } rubies
                    ? " [ruby: " + string.Join(", ", rubies.Select(r => $"{comp.FullText.Substring(r.BaseStart, r.BaseLength)} -> {r.GlossText}")) + "]"
                    : string.Empty;
                results.Add((line, comp.FullText.Replace("\n", " | ") + rubySummary));
            }
            else
            {
                results.Add((line, "<unchanged>"));
            }
        }

        return new QuestAuditPreview(summary, itemIds, results);
    }

    private static List<(string Primary, string Secondary)> BuildCandidates(
        IReadOnlyList<string> itemIds,
        IItemNameResolver resolver,
        SourceId primarySource,
        SourceId secondarySource,
        bool fallbackToVanillaEnglish,
        bool isEnglishPrimary = true)
    {
        var candidates = new List<(string Primary, string Secondary)>();
        foreach (string id in itemIds)
        {
            string? primary = resolver.ResolveById(id, primarySource) ?? TryGetFallbackLiveDisplayName(id);
            string? secondary = resolver.ResolveById(id, secondarySource);
            if (string.IsNullOrWhiteSpace(secondary) && fallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
                secondary = resolver.ResolveById(id, SourceId.VanillaEnglish);

            if (!string.IsNullOrWhiteSpace(primary) && !string.IsNullOrWhiteSpace(secondary))
            {
                candidates.Add((primary, secondary));
                if (isEnglishPrimary)
                {
                    string pluralPrimary = ItemNameResolver.LexiconPluralize(primary);
                    if (!string.Equals(pluralPrimary, primary, StringComparison.OrdinalIgnoreCase))
                        candidates.Add((pluralPrimary, secondary));
                }
            }
        }
        return candidates;
    }

    private static void TryExtractItemIdsFromRawQuestData(string questId, HashSet<string> seen, List<string> ids)
    {
        try
        {
            string[]? fields = Quest.GetRawQuestFields(questId);
            if (fields == null || fields.Length < 5)
                return;

            string questType = fields[0]?.Trim() ?? string.Empty;
            string[] conditions = ArgUtility.SplitBySpace(fields[4]);
            if (conditions.Length == 0)
                return;

            switch (questType)
            {
                case "ItemDelivery":
                case "LostItem":
                case "SecretLostItem":
                    if (conditions.Length > 1)
                        AddItemId(conditions[1], seen, ids);
                    break;
                case "Crafting":
                case "ItemHarvest":
                    AddItemId(conditions[0], seen, ids);
                    break;
                default:
                    for (int i = 0; i < conditions.Length; i++)
                    {
                        if (ItemRegistry.IsQualifiedItemId(conditions[i]))
                            AddItemId(conditions[i], seen, ids);
                    }
                    break;
            }
        }
        catch
        {
            // Safe no-op when Quest content database is uninitialized.
        }
    }

    private static string? TrySafeReadString(Func<string?> getter)
    {
        try { return getter(); }
        catch { return null; }
    }

    private static Regex BuildFlexibleWhitespaceRegex(string primary)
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

    private static bool IsCjkOrKana(char ch) =>
        (ch >= '\u3040' && ch <= '\u30FF') || // Hiragana + Katakana
        (ch >= '\u3400' && ch <= '\u4DBF') || // CJK Unified Ideographs Extension A
        (ch >= '\u4E00' && ch <= '\u9FFF') || // CJK Unified Ideographs
        (ch >= '\uFF00' && ch <= '\uFFEF');   // Fullwidth / Halfwidth forms

    private static void AppendSpan(StringBuilder sb, List<RoleSpan> spans, string text, FontRole role, bool isSubordinate = false)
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

    private static void AddItemId(string? rawId, HashSet<string> seen, List<string> ids)
    {
        if (string.IsNullOrWhiteSpace(rawId))
            return;

        string trimmed = rawId.Trim();
        // Skip negative category IDs (e.g. "-75" in ItemHarvestQuest)
        if (trimmed.StartsWith("-", StringComparison.Ordinal))
            return;

        if (seen.Add(trimmed))
            ids.Add(trimmed);
    }

    private static void ExtractContextTagsFromObjective(OrderObjective? objective, HashSet<string> seen, List<string> ids)
    {
        if (objective == null)
            return;

        FieldInfo? field = ContextTagSetsFields.GetOrAdd(
            objective.GetType(),
            static t => t.GetField("acceptableContextTagSets", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));

        if (field?.GetValue(objective) is not IEnumerable tagSets)
            return;

        foreach (object? entry in tagSets)
        {
            if (entry is not string tagSet || string.IsNullOrWhiteSpace(tagSet))
                continue;

            string[] tokens = tagSet.Split(TagSeparators, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawToken in tokens)
            {
                string token = rawToken.Trim();
                if (token.StartsWith("!", StringComparison.Ordinal))
                    continue;

                if (token.StartsWith("id_", StringComparison.OrdinalIgnoreCase))
                {
                    TryExtractFromIdTag(token[3..], seen, ids);
                }
                else if (token.StartsWith("item_", StringComparison.OrdinalIgnoreCase))
                {
                    TryExtractFromItemNameTag(token[5..], seen, ids);
                }
            }
        }
    }

    private static void TryExtractFromIdTag(string remainder, HashSet<string> seen, List<string> ids)
    {
        if (string.IsNullOrWhiteSpace(remainder))
            return;

        int underscore = remainder.IndexOf('_');
        if (underscore > 0 && underscore < remainder.Length - 1)
        {
            string typeCode = remainder[..underscore];
            string itemPart = remainder[(underscore + 1)..];
            if (ContextIdPrefixMap.TryGetValue(typeCode, out string? prefix))
            {
                AddItemId(prefix + itemPart, seen, ids);
                return;
            }
        }

        AddItemId(remainder, seen, ids);
    }

    private static void TryExtractFromItemNameTag(string sanitizedName, HashSet<string> seen, List<string> ids)
    {
        if (string.IsNullOrWhiteSpace(sanitizedName))
            return;

        try
        {
            Dictionary<string, List<string>>? index = _itemNameTagIndex;
            if (index == null)
            {
                if (Game1.objectData == null)
                    return;

                var built = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in Game1.objectData)
                {
                    string? internalName = kvp.Value?.Name;
                    if (string.IsNullOrWhiteSpace(internalName))
                        continue;

                    string candidateTag = ItemContextTagManager.SanitizeContextTag(internalName);
                    if (!built.TryGetValue(candidateTag, out List<string>? list))
                    {
                        list = new List<string>(1);
                        built[candidateTag] = list;
                    }
                    list.Add("(O)" + kvp.Key);
                }

                lock (CacheSync)
                {
                    _itemNameTagIndex ??= built;
                    index = _itemNameTagIndex;
                }
            }

            if (index.TryGetValue(sanitizedName, out List<string>? matchedIds))
            {
                for (int i = 0; i < matchedIds.Count; i++)
                    AddItemId(matchedIds[i], seen, ids);
            }
        }
        catch
        {
            // Safe no-op in headless unit tests where Game1.objectData is uninitialized.
        }
    }

    private static string? TryGetFallbackLiveDisplayName(string itemId)
    {
        try
        {
            var data = ItemRegistry.GetData(itemId);
            return data != null && !data.IsErrorItem ? data.DisplayName : null;
        }
        catch
        {
            return null;
        }
    }

    internal static class QuestLogDrawPatch
    {
        public static void Prefix(QuestLog __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (_isEnabled == null || !_isEnabled())
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || _resolver == null || _catalog == null)
                    return;

                if (QuestPageRef == null || ShownQuestRef == null || ObjectiveTextRef == null)
                    return;

                int questPage = QuestPageRef(__instance);
                if (questPage == -1)
                    return;

                IQuest? shownQuest = ShownQuestRef(__instance);
                if (shownQuest == null || shownQuest.ShouldDisplayAsComplete())
                    return;

                List<string>? objectiveLines = ObjectiveTextRef(__instance);
                if (objectiveLines == null || objectiveLines.Count == 0)
                    return;

                int wrapWidth = Math.Max(1, __instance.width - 192);
                string secondaryLang = cfg.SecondaryLanguage ?? string.Empty;
                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                bool secondaryFirst = cfg.SecondaryFirst;
                bool fallbackToEn = cfg.FallbackToVanillaEnglish;
                SecondaryFontSizeMode fontMode = cfg.SecondaryFontSize;
                bool hideDuplicates = cfg.HideDuplicateNames;
                int fontGeneration = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                Gender playerGender = TryGetPlayerGender();

                List<(string VanillaKey, StructuredTextComposition Composition)>? entries = null;
                lock (CacheSync)
                {
                    if (ReferenceEquals(_cachedQuest, shownQuest) &&
                        _cachedWrapWidth == wrapWidth &&
                        _cachedSecondaryFirst == secondaryFirst &&
                        string.Equals(_cachedSecondaryLang, secondaryLang, StringComparison.Ordinal) &&
                        string.Equals(_cachedLiveLocale, liveLocale, StringComparison.Ordinal) &&
                        _cachedFallbackToEn == fallbackToEn &&
                        _cachedHideDuplicates == hideDuplicates &&
                        _cachedFontMode == fontMode &&
                        _cachedFontGeneration == fontGeneration &&
                        _cachedGender == playerGender &&
                        MatchesObjectiveSnapshot(objectiveLines, _cachedObjectiveSnapshot))
                    {
                        entries = _cachedEntries;
                    }
                }

                if (entries == null)
                {
                    entries = BuildEntriesForQuest(__instance, shownQuest, objectiveLines, wrapWidth, cfg, liveLocale, playerGender);
                    lock (CacheSync)
                    {
                        _cachedQuest = shownQuest;
                        _cachedWrapWidth = wrapWidth;
                        _cachedSecondaryFirst = secondaryFirst;
                        _cachedSecondaryLang = secondaryLang;
                        _cachedLiveLocale = liveLocale;
                        _cachedFallbackToEn = fallbackToEn;
                        _cachedHideDuplicates = hideDuplicates;
                        _cachedFontMode = fontMode;
                        _cachedFontGeneration = fontGeneration;
                        _cachedGender = playerGender;
                        _cachedObjectiveSnapshot = objectiveLines.ToArray();
                        _cachedEntries = entries;
                    }
                }

                if (entries.Count == 0)
                    return;

                __state = BilingualRenderScope.Begin();
                for (int i = 0; i < entries.Count; i++)
                    BilingualRenderScope.RegisterScopedSubstitution(entries[i].VanillaKey, entries[i].Composition);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                if (!_loggedError)
                {
                    _loggedError = true;
                    _warnOnce?.Invoke($"Optional QuestLog.draw error: {ex.Message}");
                }
            }
        }

        private static bool MatchesObjectiveSnapshot(List<string> lines, string[]? snapshot)
        {
            if (snapshot == null || lines.Count != snapshot.Length)
                return false;
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (!string.Equals(lines[i], snapshot[i], StringComparison.Ordinal))
                    return false;
            }
            return true;
        }

        private static Gender TryGetPlayerGender()
        {
            try { return Game1.player?.Gender ?? Gender.Male; }
            catch { return Gender.Male; }
        }

        private static string ApplyGenderSwitchSafe(Gender gender, string rawLine)
        {
            try { return Dialogue.applyGenderSwitchBlocks(gender, rawLine); }
            catch { return rawLine; }
        }

        private static List<(string VanillaKey, StructuredTextComposition Composition)> BuildEntriesForQuest(
            QuestLog instance,
            IQuest shownQuest,
            List<string> objectiveLines,
            int wrapWidth,
            ModConfig cfg,
            string liveLocale,
            Gender playerGender)
        {
            var entries = new List<(string VanillaKey, StructuredTextComposition Composition)>();

            IReadOnlyList<string> questWideIds = ExtractQuestItemIds(shownQuest);
            SourceId primarySource = _catalog!.ResolvePrimarySource("auto", liveLocale);
            SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
            bool isEnglishPrimary = primarySource.IsBaseOrEnglish;
            List<(string Primary, string Secondary)> questWideCandidates = questWideIds.Count > 0
                ? BuildCandidates(questWideIds, _resolver!, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, isEnglishPrimary)
                : new List<(string Primary, string Secondary)>();

            string? questTitle = TrySafeRead(() => shownQuest.GetName());
            string? questDesc = TrySafeRead(() => shownQuest.GetDescription());
            int descWrapWidth = Math.Max(1, instance.width - 128);
            string? parsedDesc = !string.IsNullOrWhiteSpace(questDesc)
                ? TrySafeRead(() => Game1.parseText(questDesc, Game1.dialogueFont, descWrapWidth))
                : null;

            float objectiveMaxWidth = Math.Max(1f, wrapWidth);
            static float MeasureObjectiveLineWidth(StructuredTextComposition comp) =>
                PipelineC_CraftingRecipePatch.MeasureCompositionSize(Game1.dialogueFont, comp, 12f).X;

            var byKey = new Dictionary<string, StructuredTextComposition?>(StringComparer.Ordinal);
            var conflicts = new HashSet<string>(StringComparer.Ordinal);
            SpecialOrder? specialOrder = shownQuest as SpecialOrder;

            for (int i = 0; i < objectiveLines.Count; i++)
            {
                string rawLine = objectiveLines[i];
                if (string.IsNullOrWhiteSpace(rawLine))
                    continue;

                string parsedText = Game1.parseText(rawLine, Game1.dialogueFont, wrapWidth);
                if (conflicts.Contains(parsedText) || MatchesTitleOrProse(parsedText, questTitle, questDesc, parsedDesc))
                    continue;

                string genderRawLine = ApplyGenderSwitchSafe(playerGender, rawLine);
                StructuredTextComposition? rubyComp = null;

                if (specialOrder?.objectives != null && i < specialOrder.objectives.Count)
                {
                    IReadOnlyList<string> perObjIds = ExtractObjectiveItemIds(specialOrder.objectives[i]);
                    if (perObjIds.Count > 0)
                    {
                        var perObjCandidates = BuildCandidates(
                            perObjIds,
                            _resolver!,
                            primarySource,
                            secondarySource,
                            cfg.FallbackToVanillaEnglish,
                            isEnglishPrimary);

                        rubyComp = BuildQuestRubyObjectiveComposition(
                            genderRawLine,
                            perObjCandidates,
                            cfg.SecondaryFirst,
                            cfg.HideDuplicateNames,
                            objectiveMaxWidth,
                            MeasureObjectiveLineWidth);
                    }
                }

                if (rubyComp == null && questWideCandidates.Count > 0)
                {
                    rubyComp = BuildQuestRubyObjectiveComposition(
                        genderRawLine,
                        questWideCandidates,
                        cfg.SecondaryFirst,
                        cfg.HideDuplicateNames,
                        objectiveMaxWidth,
                        MeasureObjectiveLineWidth);
                }

                if (byKey.TryGetValue(parsedText, out StructuredTextComposition? existing))
                {
                    if (!AreCompositionsEquivalent(existing, rubyComp))
                    {
                        byKey.Remove(parsedText);
                        conflicts.Add(parsedText);
                    }
                }
                else
                {
                    byKey[parsedText] = rubyComp;
                }
            }

            foreach (var kvp in byKey)
            {
                if (kvp.Value != null)
                    entries.Add((kvp.Key, kvp.Value));
            }

            return entries;
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }

        internal static bool AreCompositionsEquivalent(StructuredTextComposition? a, StructuredTextComposition? b)
        {
            if (ReferenceEquals(a, b))
                return true;
            if (a == null || b == null)
                return false;
            if (!string.Equals(a.FullText, b.FullText, StringComparison.Ordinal))
                return false;

            int countA = a.RubyAnnotations?.Count ?? 0;
            int countB = b.RubyAnnotations?.Count ?? 0;
            if (countA != countB)
                return false;

            if (a.RubyAnnotations != null && b.RubyAnnotations != null)
            {
                for (int i = 0; i < countA; i++)
                {
                    if (a.RubyAnnotations[i] != b.RubyAnnotations[i])
                        return false;
                }
            }

            return true;
        }

        private static bool MatchesTitleOrProse(string text, string? title, string? desc, string? parsedDesc) =>
            string.Equals(text, title, StringComparison.Ordinal) ||
            string.Equals(text, desc, StringComparison.Ordinal) ||
            string.Equals(text, parsedDesc, StringComparison.Ordinal);

        private static string? TrySafeRead(Func<string?> getter)
        {
            try { return getter(); }
            catch { return null; }
        }
    }
}
