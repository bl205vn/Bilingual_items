using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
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
/// Harmony patch on <see cref="QuestLog.draw"/> that attaches compact bilingual
/// secondary item names strictly to QuestLog objective lines (<c>_objectiveText</c>),
/// leaving quest titles and narrative prose untouched and never mutating quest data (LOCK-02).
/// </summary>
public static class QuestLogObjectivePatch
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
    private static readonly Dictionary<string, string> VanillaBasicQuestItemIds = new(StringComparer.Ordinal)
    {
        ["2"] = "(O)394", // Mysterious Qi: Rainbow Shell in railroad box (GameLocation.cs:9317)
        ["3"] = "(O)284"  // Mysterious Qi: 10 Beets in Mayor Lewis's fridge (ManorHouse.cs:41)
    };

    private static Dictionary<string, List<string>>? _itemNameTagIndex;
    private static IQuest? _cachedQuest;
    private readonly record struct ObjectiveLayoutKey(
        int WrapWidth, bool SecondaryFirst, string SecondaryLanguage, string LiveLocale,
        bool FallbackToEnglish, bool HideDuplicates, SecondaryFontSizeMode FontSize,
        int FontGeneration, Gender PlayerGender);

    private static ObjectiveLayoutKey _cachedLayout;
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
        var questWideCandidates = BuildCandidates(itemIds, resolver, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, isEnglishPrimary, out var questWideLiveAliases);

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
                    var objCandidates = BuildCandidates(perObjIds, resolver, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, isEnglishPrimary, out var objLiveAliases);
                    string preparedLine = NormalizeObjectiveForLocalizedPrimary(line, objCandidates, objLiveAliases, cfg.SecondaryFirst, out var filteredObjCandidates);
                    comp = ItemNameInTextLayout.BuildQuestRubyObjectiveComposition(
                        preparedLine,
                        filteredObjCandidates,
                        cfg.SecondaryFirst,
                        cfg.HideDuplicateNames,
                        Math.Max(1f, wrapWidth),
                        static c => CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, c, 12f).X);
                }
            }

            if (comp == null && questWideCandidates.Count > 0)
            {
                string preparedLine = NormalizeObjectiveForLocalizedPrimary(line, questWideCandidates, questWideLiveAliases, cfg.SecondaryFirst, out var filteredWideCandidates);
                comp = ItemNameInTextLayout.BuildQuestRubyObjectiveComposition(
                    preparedLine,
                    filteredWideCandidates,
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    Math.Max(1f, wrapWidth),
                    static c => CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, c, 12f).X);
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
        bool isEnglishPrimary,
        out List<(string LiveDisplay, string LocalizedPrimary, string Secondary)> liveAliases)
    {
        var candidates = new List<(string Primary, string Secondary)>();
        liveAliases = new List<(string LiveDisplay, string LocalizedPrimary, string Secondary)>();
        foreach (string id in itemIds)
        {
            string? resolvedPrimary = resolver.ResolveById(id, primarySource);
            string? liveDisplay = TryGetFallbackLiveDisplayName(id);
            string? primary = resolvedPrimary ?? liveDisplay;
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

                if (!string.IsNullOrWhiteSpace(liveDisplay) &&
                    !ItemNameResolver.AreEquivalentNames(primary, liveDisplay))
                {
                    liveAliases.Add((liveDisplay, primary, secondary));
                }
            }
        }
        return candidates;
    }

    internal static string NormalizeObjectiveForLocalizedPrimary(
        string rawLine,
        IReadOnlyList<(string Primary, string Secondary)> baseCandidates,
        IReadOnlyList<(string LiveDisplay, string LocalizedPrimary, string Secondary)> liveAliases,
        bool secondaryFirst,
        out IReadOnlyList<(string Primary, string Secondary)> effectiveCandidates)
    {
        if (string.IsNullOrWhiteSpace(rawLine) || (liveAliases.Count == 0 && baseCandidates.Count == 0))
        {
            effectiveCandidates = baseCandidates;
            return rawLine;
        }

        string line = rawLine;
        var extraCandidates = new List<(string Primary, string Secondary)>(baseCandidates.Count + liveAliases.Count);

        // Filter out static-quest candidates that already include an explicit inline "(Secondary)" right after Primary
        // when SecondaryFirst is false (e.g. Thai static quest "ประดิษฐ์หุ่นไล่กา (Scarecrow)" on th <-> en).
        for (int i = 0; i < baseCandidates.Count; i++)
        {
            (string prim, string sec) = baseCandidates[i];
            if (!secondaryFirst &&
                line.IndexOf($"{prim} ({sec})", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                continue;
            }
            extraCandidates.Add((prim, sec));
        }

        for (int i = 0; i < liveAliases.Count; i++)
        {
            (string live, string locPrim, string sec) = liveAliases[i];
            string parenLive = $"({live})";
            if (line.IndexOf(parenLive, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                // Static quest with "(EnglishName)" already present: if secondary is a third language (e.g. th <-> vi),
                // allow matching the parenthesized English alias when LocalizedPrimary itself didn't appear verbatim.
                if (!ItemNameResolver.AreEquivalentNames(live, sec) &&
                    line.IndexOf(locPrim, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    extraCandidates.Add((live, sec));
                }
                continue;
            }

            // Procedural quest where SDV formatted live DisplayName (ASCII English) into a localized sentence:
            // restore the pack's localized primary name so ruby placement works identically to native localized packs.
            int idx = line.IndexOf(live, StringComparison.Ordinal);
            if (idx >= 0)
            {
                line = string.Concat(line[..idx], locPrim, line[(idx + live.Length)..]);
            }
        }

        effectiveCandidates = extraCandidates;
        return line;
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
                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                int fontGeneration = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                Gender playerGender = TryGetPlayerGender();
                var layout = new ObjectiveLayoutKey(
                    wrapWidth, cfg.SecondaryFirst, cfg.SecondaryLanguage ?? string.Empty, liveLocale,
                    cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames, cfg.SecondaryFontSize,
                    fontGeneration, playerGender);

                List<(string VanillaKey, StructuredTextComposition Composition)>? entries = null;
                lock (CacheSync)
                {
                    if (ReferenceEquals(_cachedQuest, shownQuest) &&
                        _cachedLayout == layout &&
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
                        _cachedLayout = layout;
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
            List<(string LiveDisplay, string LocalizedPrimary, string Secondary)> questWideAliases = new();
            List<(string Primary, string Secondary)> questWideCandidates = questWideIds.Count > 0
                ? BuildCandidates(questWideIds, _resolver!, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, isEnglishPrimary, out questWideAliases)
                : new List<(string Primary, string Secondary)>();

            string? questTitle = TrySafeRead(() => shownQuest.GetName());
            string? questDesc = TrySafeRead(() => shownQuest.GetDescription());
            int descWrapWidth = Math.Max(1, instance.width - 128);
            string? parsedDesc = !string.IsNullOrWhiteSpace(questDesc)
                ? TrySafeRead(() => Game1.parseText(questDesc, Game1.dialogueFont, descWrapWidth))
                : null;

            float objectiveMaxWidth = Math.Max(1f, wrapWidth);
            static float MeasureObjectiveLineWidth(StructuredTextComposition comp) =>
                CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, comp, 12f).X;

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
                            isEnglishPrimary,
                            out var perObjAliases);
                        string preparedPerObjLine = NormalizeObjectiveForLocalizedPrimary(
                            genderRawLine,
                            perObjCandidates,
                            perObjAliases,
                            cfg.SecondaryFirst,
                            out var filteredPerObjCandidates);

                        rubyComp = ItemNameInTextLayout.BuildQuestRubyObjectiveComposition(
                            preparedPerObjLine,
                            filteredPerObjCandidates,
                            cfg.SecondaryFirst,
                            cfg.HideDuplicateNames,
                            objectiveMaxWidth,
                            MeasureObjectiveLineWidth);
                    }
                }

                if (rubyComp == null && (questWideCandidates.Count > 0 || questWideAliases.Count > 0))
                {
                    string preparedWideLine = NormalizeObjectiveForLocalizedPrimary(
                        genderRawLine,
                        questWideCandidates,
                        questWideAliases,
                        cfg.SecondaryFirst,
                        out var filteredWideCandidates);
                    rubyComp = ItemNameInTextLayout.BuildQuestRubyObjectiveComposition(
                        preparedWideLine,
                        filteredWideCandidates,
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
