using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Quests;
using StardewValley.SpecialOrders;

namespace BilingualItems.Patches;

/// <summary>
/// Harmony patch on <see cref="QuestLog.draw"/> that attaches compact bilingual
/// secondary item names strictly to QuestLog objective lines (<c>_objectiveText</c>),
/// leaving quest titles and narrative prose untouched and never mutating quest data (LOCK-02).
/// </summary>
public static class QuestLogObjectivePatch
{
    private static readonly AccessTools.FieldRef<QuestLog, int>? QuestPageRef =
        PatchHelpers.TryCreateFieldRef<QuestLog, int>("questPage");
    private static readonly AccessTools.FieldRef<QuestLog, IQuest?>? ShownQuestRef =
        PatchHelpers.TryCreateFieldRef<QuestLog, IQuest?>("_shownQuest");
    private static readonly AccessTools.FieldRef<QuestLog, List<string>?>? ObjectiveTextRef =
        PatchHelpers.TryCreateFieldRef<QuestLog, List<string>?>("_objectiveText");

    internal static bool IsQuestPageBound => QuestPageRef != null;
    internal static bool IsShownQuestBound => ShownQuestRef != null;
    internal static bool IsObjectiveTextBound => ObjectiveTextRef != null;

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
        QuestObjectiveExtractor.InvalidateCache();
        lock (CacheSync)
        {
            _cachedQuest = null;
            _cachedObjectiveSnapshot = null;
            _cachedEntries = null;
        }
    }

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

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("QuestLog.draw", typeof(QuestLog), nameof(QuestLog.draw),
            new[] { typeof(SpriteBatch) },
            typeof(QuestLogDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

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
        IReadOnlyList<string> itemIds = QuestObjectiveExtractor.ExtractQuestItemIds(quest);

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

            StructuredTextComposition? comp = BuildObjectiveRubyComposition(
                line,
                order,
                i,
                resolver,
                primarySource,
                secondarySource,
                cfg,
                isEnglishPrimary,
                questWideCandidates,
                questWideLiveAliases,
                Math.Max(1f, wrapWidth),
                MeasureObjectiveLineWidth);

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

    private static float MeasureObjectiveLineWidth(StructuredTextComposition comp) =>
        PatchHelpers.MeasureDialogueFontOrEstimate(comp).X;

    private static StructuredTextComposition? BuildObjectiveRubyComposition(
        string objectiveLine,
        SpecialOrder? specialOrder,
        int objectiveIndex,
        IItemNameResolver resolver,
        SourceId primarySource,
        SourceId secondarySource,
        ModConfig cfg,
        bool isEnglishPrimary,
        IReadOnlyList<(string Primary, string Secondary)> questWideCandidates,
        IReadOnlyList<(string LiveDisplay, string LocalizedPrimary, string Secondary)> questWideAliases,
        float maxWidth,
        Func<StructuredTextComposition, float> measureLineWidth)
    {
        StructuredTextComposition? comp = null;

        if (specialOrder?.objectives != null && objectiveIndex < specialOrder.objectives.Count)
        {
            IReadOnlyList<string> perObjIds = QuestObjectiveExtractor.ExtractObjectiveItemIds(specialOrder.objectives[objectiveIndex]);
            if (perObjIds.Count > 0)
            {
                var perObjCandidates = BuildCandidates(
                    perObjIds,
                    resolver,
                    primarySource,
                    secondarySource,
                    cfg.FallbackToVanillaEnglish,
                    isEnglishPrimary,
                    out var perObjAliases);
                string preparedPerObjLine = NormalizeObjectiveForLocalizedPrimary(
                    objectiveLine,
                    perObjCandidates,
                    perObjAliases,
                    cfg.SecondaryFirst,
                    out var filteredPerObjCandidates);

                comp = QuestRubyTextLayout.BuildQuestRubyObjectiveComposition(
                    preparedPerObjLine,
                    filteredPerObjCandidates,
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    maxWidth,
                    measureLineWidth);
            }
        }

        if (comp == null && (questWideCandidates.Count > 0 || questWideAliases.Count > 0))
        {
            string preparedWideLine = NormalizeObjectiveForLocalizedPrimary(
                objectiveLine,
                questWideCandidates,
                questWideAliases,
                cfg.SecondaryFirst,
                out var filteredWideCandidates);

            comp = QuestRubyTextLayout.BuildQuestRubyObjectiveComposition(
                preparedWideLine,
                filteredWideCandidates,
                cfg.SecondaryFirst,
                cfg.HideDuplicateNames,
                maxWidth,
                measureLineWidth);
        }

        return comp;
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

    private static string? TrySafeReadString(Func<string?> getter)
    {
        try { return getter(); }
        catch { return null; }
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

            IReadOnlyList<string> questWideIds = QuestObjectiveExtractor.ExtractQuestItemIds(shownQuest);
            SourceId primarySource = _catalog!.ResolvePrimarySource("auto", liveLocale);
            SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
            bool isEnglishPrimary = primarySource.IsBaseOrEnglish;
            List<(string LiveDisplay, string LocalizedPrimary, string Secondary)> questWideAliases = new();
            List<(string Primary, string Secondary)> questWideCandidates = questWideIds.Count > 0
                ? BuildCandidates(questWideIds, _resolver!, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, isEnglishPrimary, out questWideAliases)
                : new List<(string Primary, string Secondary)>();

            string? questTitle = TrySafeReadString(() => shownQuest.GetName());
            string? questDesc = TrySafeReadString(() => shownQuest.GetDescription());
            int descWrapWidth = Math.Max(1, instance.width - 128);
            string? parsedDesc = !string.IsNullOrWhiteSpace(questDesc)
                ? TrySafeReadString(() => Game1.parseText(questDesc, Game1.dialogueFont, descWrapWidth))
                : null;

            float objectiveMaxWidth = Math.Max(1f, wrapWidth);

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
                StructuredTextComposition? rubyComp = BuildObjectiveRubyComposition(
                    genderRawLine,
                    specialOrder,
                    i,
                    _resolver!,
                    primarySource,
                    secondarySource,
                    cfg,
                    isEnglishPrimary,
                    questWideCandidates,
                    questWideAliases,
                    objectiveMaxWidth,
                    MeasureObjectiveLineWidth);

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
    }
}
