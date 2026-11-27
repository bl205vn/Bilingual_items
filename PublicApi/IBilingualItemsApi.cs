using StardewValley;

namespace BilingualItems.PublicApi;

/// <summary>
/// Public SMAPI mod API exposed by Bilingual Items for external search, menu, and localization mods.
/// </summary>
public interface IBilingualItemsApi
{
    bool Matches(Item item, string query, bool? ignoreDiacritics = null);

    (string Primary, string? Secondary) GetNames(Item item);

    IReadOnlyList<string> GetSearchTerms(Item item);

    string? GetSecondaryName(string itemId, string? sourceId = null);

    IReadOnlyList<string> GetAvailableSourceIds();
}
