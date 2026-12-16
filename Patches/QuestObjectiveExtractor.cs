using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using StardewValley;
using StardewValley.Quests;
using StardewValley.SpecialOrders;
using StardewValley.SpecialOrders.Objectives;

namespace BilingualItems.Patches;

/// <summary>
/// Read-only item ID extractor for standard <see cref="Quest"/> subclasses and <see cref="SpecialOrder"/>
/// context tags (used by <see cref="QuestLogObjectivePatch"/> without mutating quest state).
/// </summary>
public static class QuestObjectiveExtractor
{
    private static readonly ConcurrentDictionary<Type, FieldInfo?> ContextTagSetsFields = new();
    private static readonly char[] TagSeparators = { ',', ' ', '\t' };
    private static readonly Dictionary<string, string> VanillaBasicQuestItemIds = new(StringComparer.Ordinal)
    {
        ["2"] = "(O)394", // Mysterious Qi: Rainbow Shell in railroad box (GameLocation.cs:9317)
        ["3"] = "(O)284"  // Mysterious Qi: 10 Beets in Mayor Lewis's fridge (ManorHouse.cs:41)
    };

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

    private static readonly object IndexSync = new();
    private static Dictionary<string, List<string>>? _itemNameTagIndex;

    public static void InvalidateCache()
    {
        lock (IndexSync)
        {
            _itemNameTagIndex = null;
        }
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

                lock (IndexSync)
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
}
