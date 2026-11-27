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

    private static Dictionary<string, List<string>>? _itemNameTagIndex;
    private static IQuest? _cachedQuest;
    private static int _cachedWrapWidth;
    private static string _cachedSecondaryLang = string.Empty;
    private static bool _cachedHideDuplicates;
    private static SecondaryFontSizeMode _cachedFontMode;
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

    /// <summary>
    /// Builds a <see cref="StructuredTextComposition"/> for a quest objective line by appending
    /// <c> ({Secondary})</c> after matched primary item names in a single non-overlapping pass,
    /// preferring the longest primary match at each position and preventing duplicate appends.
    /// </summary>
    public static StructuredTextComposition? BuildQuestObjectiveComposition(
        string? objectiveText,
        IReadOnlyList<(string Primary, string Secondary)> candidates,
        bool hideDuplicates)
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

            // Primary segment covers everything up to matchEnd plus the separating space " "
            // (matching StructuredTextComposition.CreateCompact).
            int atomicStart = sb.Length + (bestIndex - cursor);
            string beforeAndMatch = objectiveText.Substring(cursor, matchEnd - cursor) + " ";
            AppendSpan(sb, spans, beforeAndMatch, FontRole.Primary);
            AppendSpan(sb, spans, suffixChunk, FontRole.Secondary);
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
            AtomicPhraseRanges = atomicRanges.Count > 0 ? atomicRanges : null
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
        var outLines = new List<List<(string Text, FontRole Role)>>();
        bool anyWrapped = false;

        int pos = 0;
        while (pos <= text.Length)
        {
            int nl = text.IndexOfAny(LineBreakChars, pos);
            int lineEnd = nl < 0 ? text.Length : nl;
            int lineLen = lineEnd - pos;

            var lineSegments = new List<(string Text, FontRole Role)>();
            AppendRangeAsSegments(text, composition, pos, lineLen, lineSegments);
            StructuredTextComposition lineComp = BuildCompositionFromSegments(lineSegments, composition);

            if (lineLen == 0 || measureLineWidth(lineComp) <= maxWidth)
            {
                outLines.Add(lineSegments);
            }
            else
            {
                List<List<(char Ch, FontRole Role)>> tokens = TokenizeLinePreservingSecondary(text, composition, pos, lineLen);
                List<List<(char Ch, FontRole Role)>> expandedTokens = ExpandOversizedTokens(tokens, maxWidth, measureLineWidth, composition);

                if (expandedTokens.Count <= 1)
                {
                    outLines.Add(lineSegments);
                }
                else
                {
                    var currentLine = new List<(char Ch, FontRole Role)>();
                    foreach (List<(char Ch, FontRole Role)> token in expandedTokens)
                    {
                        if (currentLine.Count == 0)
                        {
                            currentLine.AddRange(token);
                            continue;
                        }

                        var candidate = new List<(char Ch, FontRole Role)>(currentLine.Count + 1 + token.Count);
                        candidate.AddRange(currentLine);
                        candidate.Add((' ', FontRole.Primary));
                        candidate.AddRange(token);

                        if (measureLineWidth(BuildCompositionFromChars(candidate, composition)) <= maxWidth)
                        {
                            currentLine = candidate;
                        }
                        else
                        {
                            outLines.Add(CharsToSegments(currentLine));
                            currentLine = new List<(char Ch, FontRole Role)>(token);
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

            foreach ((string segText, FontRole role) in outLines[i])
                AppendSpan(finalSb, finalSpans, segText, role);
        }

        return new StructuredTextComposition(finalSb.ToString(), finalSpans)
        {
            DrawOffsetY = composition.DrawOffsetY,
            ExtraBottomPadding = composition.ExtraBottomPadding,
            InterLinePadOverride = composition.InterLinePadOverride,
            SecondaryScaleFactor = composition.SecondaryScaleFactor
        };
    }

    private static List<List<(char Ch, FontRole Role)>> TokenizeLinePreservingSecondary(
        string text,
        StructuredTextComposition comp,
        int start,
        int length)
    {
        var tokens = new List<List<(char Ch, FontRole Role)>>();
        int end = start + length;
        int i = start;

        while (i < end)
        {
            while (i < end && (text[i] == ' ' || text[i] == '\t'))
                i++;

            if (i >= end)
                break;

            var token = new List<(char Ch, FontRole Role)>();
            if (TryFindAtomicRangeStartingAt(comp.AtomicPhraseRanges, i, end, out int atomicEnd))
            {
                while (i < atomicEnd)
                {
                    token.Add((text[i], comp.GetRoleAt(i)));
                    i++;
                }

                while (i < end && comp.GetRoleAt(i) != FontRole.Secondary && IsTrailingPunctuation(text[i]))
                {
                    token.Add((text[i], comp.GetRoleAt(i)));
                    i++;
                }

                tokens.Add(token);
                continue;
            }

            while (i < end)
            {
                char ch = text[i];
                FontRole role = comp.GetRoleAt(i);
                if (role == FontRole.Secondary)
                {
                    while (i < end && comp.GetRoleAt(i) == FontRole.Secondary)
                    {
                        token.Add((text[i], FontRole.Secondary));
                        i++;
                    }

                    // Attach immediate trailing punctuation (e.g. "(Potato).") to the same token.
                    while (i < end && comp.GetRoleAt(i) != FontRole.Secondary && IsTrailingPunctuation(text[i]))
                    {
                        token.Add((text[i], comp.GetRoleAt(i)));
                        i++;
                    }

                    if (i >= end || text[i] == ' ' || text[i] == '\t')
                        break;
                }
                else
                {
                    if (ch == ' ' || ch == '\t')
                        break;

                    token.Add((ch, role));
                    i++;
                }
            }

            if (token.Count > 0)
                tokens.Add(token);
        }

        return tokens;
    }

    private static List<List<(char Ch, FontRole Role)>> ExpandOversizedTokens(
        List<List<(char Ch, FontRole Role)>> tokens,
        float maxWidth,
        Func<StructuredTextComposition, float> measureLineWidth,
        StructuredTextComposition template)
    {
        var result = new List<List<(char Ch, FontRole Role)>>(tokens.Count);
        foreach (List<(char Ch, FontRole Role)> token in tokens)
        {
            if (token.Any(c => c.Ch == ' ' || c.Ch == '\t') &&
                measureLineWidth(BuildCompositionFromChars(token, template)) > maxWidth)
            {
                var sub = new List<(char Ch, FontRole Role)>();
                foreach ((char Ch, FontRole Role) item in token)
                {
                    if (item.Ch == ' ' || item.Ch == '\t')
                    {
                        if (sub.Count > 0)
                        {
                            result.Add(sub);
                            sub = new List<(char Ch, FontRole Role)>();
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
        ch is '.' or ',' or '!' or '?' or ':' or ';';

    private static void AppendRangeAsSegments(
        string text,
        StructuredTextComposition comp,
        int start,
        int length,
        List<(string Text, FontRole Role)> output)
    {
        if (length <= 0)
            return;

        FontRole currentRole = comp.GetRoleAt(start);
        int runStart = start;
        int end = start + length;
        for (int i = start + 1; i < end; i++)
        {
            FontRole role = comp.GetRoleAt(i);
            if (role != currentRole)
            {
                output.Add((text[runStart..i], currentRole));
                runStart = i;
                currentRole = role;
            }
        }
        output.Add((text[runStart..end], currentRole));
    }

    private static List<(string Text, FontRole Role)> CharsToSegments(List<(char Ch, FontRole Role)> chars)
    {
        var output = new List<(string Text, FontRole Role)>();
        if (chars.Count == 0)
            return output;

        var sb = new StringBuilder();
        FontRole currentRole = chars[0].Role;
        for (int i = 0; i < chars.Count; i++)
        {
            if (chars[i].Role != currentRole)
            {
                output.Add((sb.ToString(), currentRole));
                sb.Clear();
                currentRole = chars[i].Role;
            }
            sb.Append(chars[i].Ch);
        }
        if (sb.Length > 0)
            output.Add((sb.ToString(), currentRole));
        return output;
    }

    private static StructuredTextComposition BuildCompositionFromChars(
        List<(char Ch, FontRole Role)> chars,
        StructuredTextComposition template) =>
        BuildCompositionFromSegments(CharsToSegments(chars), template);

    private static StructuredTextComposition BuildCompositionFromSegments(
        List<(string Text, FontRole Role)> segments,
        StructuredTextComposition template)
    {
        var sb = new StringBuilder();
        var spans = new List<RoleSpan>(segments.Count);
        foreach ((string segText, FontRole role) in segments)
            AppendSpan(sb, spans, segText, role);

        return new StructuredTextComposition(sb.ToString(), spans)
        {
            DrawOffsetY = template.DrawOffsetY,
            ExtraBottomPadding = template.ExtraBottomPadding,
            InterLinePadOverride = template.InterLinePadOverride,
            SecondaryScaleFactor = template.SecondaryScaleFactor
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
                if (order.preSelectedItems != null)
                {
                    foreach (string val in order.preSelectedItems.Values)
                        AddItemId(val, seen, ids);
                }

                AddItemId(order.itemToRemoveOnEnd?.Value, seen, ids);

                if (order.objectives != null)
                {
                    foreach (OrderObjective objective in order.objectives)
                        ExtractContextTagsFromObjective(objective, seen, ids);
                }
                break;
        }

        if (quest is Quest baseQuest && ids.Count == 0 && !string.IsNullOrWhiteSpace(baseQuest.id?.Value))
            TryExtractItemIdsFromRawQuestData(baseQuest.id.Value, seen, ids);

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
        int wrapWidth = 600)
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
        var candidates = BuildCandidates(itemIds, resolver, primarySource, secondarySource, cfg.FallbackToVanillaEnglish);

        var results = new List<(string Raw, string Bilingual)>(objectiveLines.Count);
        foreach (string line in objectiveLines)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;

            StructuredTextComposition? comp = candidates.Count > 0
                ? BuildQuestObjectiveComposition(line, candidates, cfg.HideDuplicateNames)
                : null;
            if (comp != null)
            {
                comp = WrapQuestObjectiveComposition(
                    comp,
                    Math.Max(1f, wrapWidth - 8f),
                    static c => PipelineC_CraftingRecipePatch.MeasureCompositionSize(Game1.dialogueFont, c, 12f).X);
                results.Add((line, comp.FullText.Replace("\n", " | ")));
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
        bool fallbackToVanillaEnglish)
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
                string pluralPrimary = ItemNameResolver.LexiconPluralize(primary);
                if (!string.Equals(pluralPrimary, primary, StringComparison.OrdinalIgnoreCase))
                    candidates.Add((pluralPrimary, secondary));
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

    private static bool IsWordBoundaryMatch(string text, int start, int length, string pattern)
    {
        if (pattern.Length == 0 || length <= 0)
            return false;

        if (char.IsLetterOrDigit(pattern[0]) && start > 0 && char.IsLetterOrDigit(text[start - 1]))
            return false;

        int end = start + length;
        if (char.IsLetterOrDigit(pattern[^1]) && end < text.Length && char.IsLetterOrDigit(text[end]))
            return false;

        return true;
    }

    private static void AppendSpan(StringBuilder sb, List<RoleSpan> spans, string text, FontRole role)
    {
        if (text.Length == 0)
            return;

        int start = sb.Length;
        sb.Append(text);

        if (spans.Count > 0 && spans[^1].Role == role && spans[^1].Start + spans[^1].Length == start)
        {
            RoleSpan prev = spans[^1];
            spans[^1] = new RoleSpan(prev.Start, prev.Length + text.Length, role);
        }
        else
        {
            spans.Add(new RoleSpan(start, text.Length, role));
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
                SecondaryFontSizeMode fontMode = cfg.SecondaryFontSize;
                bool hideDuplicates = cfg.HideDuplicateNames;

                List<(string VanillaKey, StructuredTextComposition Composition)>? entries = null;
                lock (CacheSync)
                {
                    if (ReferenceEquals(_cachedQuest, shownQuest) &&
                        _cachedWrapWidth == wrapWidth &&
                        string.Equals(_cachedSecondaryLang, secondaryLang, StringComparison.Ordinal) &&
                        _cachedHideDuplicates == hideDuplicates &&
                        _cachedFontMode == fontMode &&
                        MatchesObjectiveSnapshot(objectiveLines, _cachedObjectiveSnapshot))
                    {
                        entries = _cachedEntries;
                    }
                }

                if (entries == null)
                {
                    entries = BuildEntriesForQuest(__instance, shownQuest, objectiveLines, wrapWidth, cfg);
                    lock (CacheSync)
                    {
                        _cachedQuest = shownQuest;
                        _cachedWrapWidth = wrapWidth;
                        _cachedSecondaryLang = secondaryLang;
                        _cachedHideDuplicates = hideDuplicates;
                        _cachedFontMode = fontMode;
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

        private static List<(string VanillaKey, StructuredTextComposition Composition)> BuildEntriesForQuest(
            QuestLog instance,
            IQuest shownQuest,
            List<string> objectiveLines,
            int wrapWidth,
            ModConfig cfg)
        {
            var entries = new List<(string VanillaKey, StructuredTextComposition Composition)>();

            IReadOnlyList<string> itemIds = ExtractQuestItemIds(shownQuest);
            if (itemIds.Count == 0)
                return entries;

            string liveLocale = _getLiveLocale?.Invoke() ?? "en";
            SourceId primarySource = _catalog!.ResolvePrimarySource("auto", liveLocale);
            SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
            List<(string Primary, string Secondary)> candidates = BuildCandidates(
                itemIds,
                _resolver!,
                primarySource,
                secondarySource,
                cfg.FallbackToVanillaEnglish);

            if (candidates.Count == 0)
                return entries;

            string? questTitle = TrySafeRead(() => shownQuest.GetName());
            string? questDesc = TrySafeRead(() => shownQuest.GetDescription());
            int descWrapWidth = Math.Max(1, instance.width - 128);
            string? parsedDesc = !string.IsNullOrWhiteSpace(questDesc)
                ? TrySafeRead(() => Game1.parseText(questDesc, Game1.dialogueFont, descWrapWidth))
                : null;

            float objectiveMaxWidth = Math.Max(1f, wrapWidth - 8f);
            static float MeasureObjectiveLineWidth(StructuredTextComposition comp) =>
                PipelineC_CraftingRecipePatch.MeasureCompositionSize(Game1.dialogueFont, comp, 12f).X;

            for (int i = 0; i < objectiveLines.Count; i++)
            {
                string rawLine = objectiveLines[i];
                if (string.IsNullOrWhiteSpace(rawLine))
                    continue;

                string parsedText = Game1.parseText(rawLine, Game1.dialogueFont, wrapWidth);
                if (!MatchesTitleOrProse(parsedText, questTitle, questDesc, parsedDesc))
                {
                    StructuredTextComposition? parsedComp = BuildQuestObjectiveComposition(
                        parsedText,
                        candidates,
                        cfg.HideDuplicateNames);

                    if (parsedComp != null)
                    {
                        parsedComp = WrapQuestObjectiveComposition(parsedComp, objectiveMaxWidth, MeasureObjectiveLineWidth);
                        entries.Add((parsedText, parsedComp));
                    }
                }

                if (!string.Equals(rawLine, parsedText, StringComparison.Ordinal) &&
                    !MatchesTitleOrProse(rawLine, questTitle, questDesc, parsedDesc))
                {
                    StructuredTextComposition? rawComp = BuildQuestObjectiveComposition(
                        rawLine,
                        candidates,
                        cfg.HideDuplicateNames);

                    if (rawComp != null)
                    {
                        rawComp = WrapQuestObjectiveComposition(rawComp, objectiveMaxWidth, MeasureObjectiveLineWidth);
                        entries.Add((rawLine, rawComp));
                    }
                }
            }

            return entries;
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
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
