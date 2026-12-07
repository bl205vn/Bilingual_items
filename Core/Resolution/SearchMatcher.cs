using System.Globalization;
using System.Text;
using BilingualItems.Core.Sources;
using StardewValley;

namespace BilingualItems.Core.Resolution;

/// <summary>
/// Provides diacritic-insensitive string matching (including Vietnamese 'đ'/'Đ' normalization),
/// search term generation, and bilingual item matching across primary, internal, resolved, and ID fields.
/// </summary>
public static class SearchMatcher
{
    /// <summary>
    /// Replaces Vietnamese 'đ'/'Đ' with 'd'/'D', decomposes with FormD,
    /// strips non-spacing marks, and normalizes back to FormC.
    /// </summary>
    public static string RemoveDiacritics(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        string replaced = text.Replace('đ', 'd').Replace('Đ', 'D');
        string decomposed = replaced.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);

        for (int i = 0; i < decomposed.Length; i++)
        {
            char c = decomposed[i];
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        }

        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Checks whether <paramref name="source"/> contains <paramref name="query"/> (case-insensitive),
    /// with optional diacritic and Vietnamese 'đ'/'Đ' insensitivity.
    /// </summary>
    public static bool MatchesText(string? source, string? query, bool ignoreDiacritics = true)
    {
        if (string.IsNullOrEmpty(source) || query == null)
            return false;

        string trimmedQuery = query.Trim();
        if (trimmedQuery.Length == 0)
            return true;

        if (ignoreDiacritics)
        {
            string cleanSource = RemoveDiacritics(source);
            string cleanQuery = RemoveDiacritics(trimmedQuery);
            return cleanSource.IndexOf(cleanQuery, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        return source.IndexOf(trimmedQuery, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// Generates distinct search terms for an item given its primary and secondary names.
    /// </summary>
    public static IReadOnlyList<string> GenerateSearchTerms(
        string? primaryName,
        string? secondaryName,
        bool includeNormalized = true)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var terms = new List<string>(4);

        AddTerms(primaryName, includeNormalized, seen, terms);
        AddTerms(secondaryName, includeNormalized, seen, terms);

        return terms;
    }

    /// <summary>
    /// Evaluates whether an item matches <paramref name="query"/> across primary display name,
    /// internal name, resolved primary/secondary names via <paramref name="resolver"/>,
    /// and unqualified/qualified item IDs.
    /// </summary>
    public static bool MatchesItem(
        Item? item,
        string? name,
        string? displayName,
        string? itemId,
        string? qualifiedId,
        string? query,
        IItemNameResolver? resolver,
        ISourceCatalog? catalog,
        ModConfig? config)
    {
        if (string.IsNullOrWhiteSpace(query))
            return true;

        string trimmed = query.Trim();
        bool ignoreDiacritics = config?.DiacriticInsensitiveSearch ?? true;

        if (!string.IsNullOrEmpty(displayName) && MatchesText(displayName, trimmed, ignoreDiacritics))
            return true;

        if (!string.IsNullOrEmpty(name) && MatchesText(name, trimmed, ignoreDiacritics))
            return true;

        if (item != null)
        {
            string? itemDisplay = TryReadItemProperty(() => item.DisplayName);
            if (!string.IsNullOrEmpty(itemDisplay) && MatchesText(itemDisplay, trimmed, ignoreDiacritics))
                return true;

            string? itemName = TryReadItemProperty(() => item.Name);
            if (!string.IsNullOrEmpty(itemName) && MatchesText(itemName, trimmed, ignoreDiacritics))
                return true;

            string? actualItemId = TryReadItemProperty(() => item.ItemId);
            if (!string.IsNullOrEmpty(actualItemId) && string.Equals(actualItemId.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                return true;

            string? actualQualifiedId = TryReadItemProperty(() => item.QualifiedItemId);
            if (!string.IsNullOrEmpty(actualQualifiedId) && string.Equals(actualQualifiedId.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        if (!string.IsNullOrEmpty(itemId) && string.Equals(itemId.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!string.IsNullOrEmpty(qualifiedId) && string.Equals(qualifiedId.Trim(), trimmed, StringComparison.OrdinalIgnoreCase))
            return true;

        if (resolver != null)
        {
            SourceId primarySource = catalog != null
                ? catalog.ResolvePrimarySource("auto", GetSafeLiveLocale())
                : SourceId.Auto;
            SourceId secondarySource = SourceId.Parse(config?.SecondaryLanguage);
            bool fallbackToEn = config?.FallbackToVanillaEnglish ?? true;

            if (item != null)
            {
                try
                {
                    BilingualNamePair pair = resolver.Resolve(item, primarySource, secondarySource, fallbackToEn, hideDuplicates: false);
                    if (MatchesText(pair.Primary, trimmed, ignoreDiacritics) ||
                        MatchesText(pair.Secondary, trimmed, ignoreDiacritics))
                    {
                        return true;
                    }
                }
                catch
                {
                    // Fall through to ID-based lookup when modded Item property getters throw.
                }
            }

            string? lookupId = !string.IsNullOrWhiteSpace(qualifiedId) ? qualifiedId
                : !string.IsNullOrWhiteSpace(itemId) ? itemId
                : item != null ? (TryReadItemProperty(() => item.QualifiedItemId) ?? TryReadItemProperty(() => item.ItemId))
                : null;
            if (!string.IsNullOrWhiteSpace(lookupId))
            {
                string? resolvedPrimary = resolver.ResolveById(lookupId, primarySource);
                if (MatchesText(resolvedPrimary, trimmed, ignoreDiacritics))
                    return true;

                string? resolvedSecondary = resolver.ResolveById(lookupId, secondarySource);
                if (string.IsNullOrWhiteSpace(resolvedSecondary) && fallbackToEn && !secondarySource.IsBaseOrEnglish)
                    resolvedSecondary = resolver.ResolveById(lookupId, SourceId.VanillaEnglish);

                if (MatchesText(resolvedSecondary, trimmed, ignoreDiacritics))
                    return true;
            }
        }

        return false;
    }

    private static void AddTerms(
        string? raw,
        bool includeNormalized,
        HashSet<string> seen,
        List<string> terms)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return;

        string trimmed = raw.Trim();
        if (seen.Add(trimmed))
            terms.Add(trimmed);

        if (includeNormalized)
        {
            string normalized = RemoveDiacritics(trimmed);
            if (!string.IsNullOrWhiteSpace(normalized) && seen.Add(normalized))
                terms.Add(normalized);
        }
    }

    private static string GetSafeLiveLocale()
    {
        try
        {
            string? live = LocalizedContentManager.CurrentLanguageString;
            if (!string.IsNullOrWhiteSpace(live))
                return live;
            return LocalizedContentManager.LanguageCodeString(LocalizedContentManager.CurrentLanguageCode);
        }
        catch
        {
            return "en";
        }
    }

    private static string? TryReadItemProperty(Func<string?> getter)
    {
        try
        {
            return getter();
        }
        catch
        {
            return null;
        }
    }
}
