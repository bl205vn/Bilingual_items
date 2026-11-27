using StardewValley;

namespace BilingualItems.Core.Resolution;

/// <summary>
/// Composite cache key distinguishing flavored variants, displayNameFormat overrides,
/// trinket variant templates, tool upgrade tiers, and source IDs.
/// </summary>
public readonly record struct ItemCacheKey(
    string SourceKey,
    string QualifiedItemId,
    StardewValley.Object.PreserveType? PreserveType,
    string? PreservedId,
    string? DisplayNameFormat,
    int? UpgradeLevel)
{
    public static ItemCacheKey FromItem(Item item, string sourceKey)
    {
        if (item is StardewValley.Objects.Trinkets.Trinket trinket)
        {
            return new ItemCacheKey(
                sourceKey,
                item.QualifiedItemId,
                null,
                null,
                trinket.displayNameOverrideTemplate.Value,
                null);
        }

        if (item is StardewValley.Object obj)
        {
            return new ItemCacheKey(
                sourceKey,
                item.QualifiedItemId,
                obj.preserve.Value,
                obj.preservedParentSheetIndex.Value,
                obj.displayNameFormat,
                null);
        }

        if (item is Tool tool)
        {
            return new ItemCacheKey(
                sourceKey,
                item.QualifiedItemId,
                null,
                null,
                null,
                tool.UpgradeLevel);
        }

        return new ItemCacheKey(sourceKey, item.QualifiedItemId, null, null, null, null);
    }
}
