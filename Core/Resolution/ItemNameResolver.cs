using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using BilingualItems.Core.Sources;
using StardewValley;
using StardewValley.GameData;
using StardewValley.GameData.BigCraftables;
using StardewValley.GameData.Objects;
using StardewValley.GameData.Pants;
using StardewValley.GameData.Shirts;
using StardewValley.GameData.Tools;
using StardewValley.GameData.Weapons;
using StardewValley.ItemTypeDefinitions;

namespace BilingualItems.Core.Resolution;

public sealed record BilingualNamePair(string Primary, string? Secondary);

public interface IItemNameResolver : IDisposable
{
    BilingualNamePair Resolve(Item item, SourceId primarySource, SourceId secondarySource, bool fallbackToEn, bool hideDuplicates);

    string? ResolveById(string itemId, SourceId source, int? upgradeLevel = null);

    void InvalidateCache();
}

/// <summary>
/// Resolves primary and secondary display names across all 13 Stardew Valley 1.6 item prefixes,
/// flavored objects, upgraded tools, dynamic trinkets, Wallpaper/Flooring, and custom mod items
/// without ever mutating <see cref="LocalizedContentManager.CurrentLanguageCode"/> or <see cref="Item.DisplayName"/> (LOCK-01/02).
/// </summary>
public sealed class ItemNameResolver : IItemNameResolver
{
    private static readonly Regex LocalizedTokenRegex = new(
        @"\[LocalizedText\s+([^:]+):([^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex ExactLocalizedTokenRegex = new(
        @"^\[LocalizedText\s+([^:]+):([^\]]+)\]$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly ISourceCatalog _catalog;
    private readonly IItemOwnerTracker? _ownerTracker;
    private readonly Func<string, TrinketData?>? _trinketDataOverride;
    private readonly ConcurrentDictionary<ItemCacheKey, string?> _cache = new();
    private bool _disposed;

    public ItemNameResolver(
        ISourceCatalog catalog,
        IItemOwnerTracker? ownerTracker = null,
        Func<string, TrinketData?>? trinketDataOverride = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _ownerTracker = ownerTracker;
        _trinketDataOverride = trinketDataOverride;
        _catalog.OnChanged += InvalidateCache;
    }

    public void InvalidateCache() => _cache.Clear();

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _catalog.OnChanged -= InvalidateCache;
        _cache.Clear();
    }

    public BilingualNamePair Resolve(
        Item item,
        SourceId primarySource,
        SourceId secondarySource,
        bool fallbackToEn,
        bool hideDuplicates)
    {
        if (item == null)
            return new BilingualNamePair(string.Empty, null);

        string primary = ResolveForItem(item, primarySource) ?? item.DisplayName;
        string? secondary = ResolveForItem(item, secondarySource);

        if (string.IsNullOrWhiteSpace(secondary) && fallbackToEn && !secondarySource.IsBaseOrEnglish)
            secondary = ResolveForItem(item, SourceId.VanillaEnglish);

        if (hideDuplicates && !string.IsNullOrWhiteSpace(secondary) && AreEquivalentNames(primary, secondary))
            secondary = null;

        return new BilingualNamePair(primary, string.IsNullOrWhiteSpace(secondary) ? null : secondary);
    }

    public string? ResolveForItem(Item item, SourceId source)
    {
        if (item == null)
            return null;

        var key = ItemCacheKey.FromItem(item, source.Value);
        if (_cache.TryGetValue(key, out string? cached))
            return cached;

        string? resolved = ResolveUncached(item, source);
        _cache[key] = resolved;
        return resolved;
    }

    public string? ResolveById(string itemId, SourceId source, int? upgradeLevel = null)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return null;

        string trimmed = itemId.Trim();
        string qualifiedId = SafeQualifyId(trimmed);
        var key = new ItemCacheKey(source.Value, qualifiedId, null, null, null, upgradeLevel);
        if (_cache.TryGetValue(key, out string? cached))
            return cached;

        string? resolved = ResolveByIdUncached(trimmed, qualifiedId, source, upgradeLevel);
        _cache[key] = resolved;
        return resolved;
    }

    private string? ResolveUncached(Item item, SourceId source)
    {
        // Dynamic Trinket variants (8 FrogEgg colors, IceRod/PerfectIceRod, Quiver prefixes):
        // resolve same variant template strictly in requested source before ever falling back to generic name.
        if (item is StardewValley.Objects.Trinkets.Trinket trinket &&
            !string.IsNullOrWhiteSpace(trinket.displayNameOverrideTemplate.Value))
        {
            return ResolveTokenOrLiteral(trinket.displayNameOverrideTemplate.Value, source, item.QualifiedItemId);
        }

        // Wallpaper / Flooring (ParsedItemData.RawData is null by vanilla design)
        if (item is StardewValley.Objects.Wallpaper wp)
        {
            string csKey = wp.isFloor.Value ? "Wallpaper.cs.13203" : "Wallpaper.cs.13204";
            if (_catalog.TryResolveString(source, "Strings/StringsFromCSFiles", csKey, out string? wpName))
                return wpName;
            return source.IsBaseOrEnglish ? (wp.isFloor.Value ? "Flooring" : "Wallpaper") : null;
        }

        // Stardew 1.6 prioritizes displayNameFormat over preserveType
        if (item is StardewValley.Object fmtObj && !string.IsNullOrEmpty(fmtObj.displayNameFormat))
        {
            string? formatted = ResolveDisplayNameFormat(
                fmtObj.QualifiedItemId,
                fmtObj.GetPreservedItemId(),
                fmtObj.displayNameFormat,
                source);
            if (!string.IsNullOrWhiteSpace(formatted))
                return formatted;
        }

        // Flavored / Preserved objects (11 PreserveTypes)
        if (item is StardewValley.Object obj && obj.preserve.Value.HasValue)
        {
            return ResolveFlavoredObject(
                obj.QualifiedItemId,
                obj.preserve.Value.Value,
                obj.preservedParentSheetIndex.Value,
                source);
        }

        int? upgrade = item is Tool t && t.UpgradeLevel > 0 ? t.UpgradeLevel : null;
        return ResolveByIdUncached(item.ItemId, item.QualifiedItemId, source, upgrade);
    }

    private string? ResolveByIdUncached(string rawId, string qualifiedId, SourceId source, int? upgradeLevel)
    {
        // Tier 3 external explicit ID mapping
        if (_catalog.TryResolveString(source, "Item", qualifiedId, out string? extQualified))
            return extQualified;

        // Game ItemRegistry metadata when live registry is loaded
        ParsedItemData? parsed = TryGetParsedData(qualifiedId);
        if (parsed != null)
        {
            string? fromParsed = ResolveFromParsedData(parsed, source, upgradeLevel);
            if (!string.IsNullOrWhiteSpace(fromParsed))
                return fromParsed;
        }

        // Direct category resolution (also supports headless tests where ItemRegistry is uninitialized)
        string prefix = ExtractPrefix(qualifiedId);
        string unq = StripPrefix(qualifiedId);

        switch (prefix)
        {
            case "(WP)":
                if (_catalog.TryResolveString(source, "Strings/StringsFromCSFiles", "Wallpaper.cs.13204", out string? wp))
                    return wp;
                return source.IsBaseOrEnglish ? "Wallpaper" : null;

            case "(FL)":
                if (_catalog.TryResolveString(source, "Strings/StringsFromCSFiles", "Wallpaper.cs.13203", out string? fl))
                    return fl;
                return source.IsBaseOrEnglish ? "Flooring" : null;

            case "(BC)":
                if (_catalog.TryResolveString(source, "Strings/BigCraftables", $"{unq}_Name", out string? bc))
                    return bc;
                break;

            case "(W)":
                if (_catalog.TryResolveString(source, "Strings/Weapons", $"{unq}_Name", out string? w))
                    return w;
                break;

            case "(T)":
                string toolId = upgradeLevel is > 0 ? GetUpgradedToolId(unq, upgradeLevel.Value) ?? unq : unq;
                if (_catalog.TryResolveString(source, "Strings/Tools", $"{toolId}_Name", out string? tName))
                    return tName;
                break;

            case "(TR)":
                if (_catalog.TryResolveString(source, "Strings/1_6_Strings", $"{unq}_Name", out string? tr))
                    return tr;
                break;

            case "(M)":
                if (_catalog.TryResolveString(source, "Strings/1_6_Strings", $"{unq}_Name", out string? m))
                    return m;
                break;

            case "(P)":
                if (_catalog.TryResolveString(source, "Strings/Pants", $"{unq}_Name", out string? p))
                    return p;
                break;

            case "(S)":
                if (_catalog.TryResolveString(source, "Strings/Shirts", $"{unq}_Name", out string? s))
                    return s;
                break;

            case "(B)":
                if (_catalog.TryResolveString(source, "Data/Boots", unq, out string? bRow) && !string.IsNullOrEmpty(bRow))
                {
                    string[] cols = bRow.Split('/');
                    string? bn = source.IsBaseOrEnglish ? GetArrayItem(cols, 0) : GetArrayItem(cols, 6);
                    if (!string.IsNullOrWhiteSpace(bn)) return bn;
                }
                break;

            case "(H)":
                if (_catalog.TryResolveString(source, "Data/hats", unq, out string? hRow) && !string.IsNullOrEmpty(hRow))
                {
                    string[] cols = hRow.Split('/');
                    string? hn = source.IsBaseOrEnglish ? GetArrayItem(cols, 0) : GetArrayItem(cols, 5);
                    if (!string.IsNullOrWhiteSpace(hn)) return hn;
                }
                break;

            case "(F)":
                if (_catalog.TryResolveString(source, "Strings/Furniture", $"{unq}_Name", out string? fn))
                    return fn;
                break;
        }

        if (prefix == "(O)")
        {
            if (_catalog.TryResolveString(source, "Strings/Objects", $"{unq}_Name", out string? objName))
                return objName;
        }

        // Tier 2b clean-room owner mod i18n lookup
        if (_ownerTracker != null &&
            _ownerTracker.TryResolveOwnerTranslation(qualifiedId, source.LanguageCode, parsed?.DisplayName, out string? ownerVal))
        {
            return ownerVal;
        }

        // Offline raw ObjectData lookup strictly for (O) items
        if (prefix == "(O)" && _catalog is SourceCatalog sc &&
            sc.RawProvider.TryGetObjectData(unq, out ObjectData? rawObj) && rawObj != null)
        {
            return ResolveTokenOrLiteral(rawObj.DisplayName, source, qualifiedId);
        }

        return null;
    }

    public string? ResolveFromParsedData(ParsedItemData data, SourceId source, int? upgradeLevel = null)
    {
        string typeId = data.ItemType?.Identifier ?? ExtractPrefix(data.QualifiedItemId);
        string? sheetAsset = typeId switch
        {
            "(O)" => "Data/Objects",
            "(BC)" => "Data/BigCraftables",
            "(W)" => "Data/Weapons",
            "(T)" => "Data/Tools",
            "(TR)" => "Data/Trinkets",
            "(P)" => "Data/Pants",
            "(S)" => "Data/Shirts",
            _ => null
        };

        if (sheetAsset != null && _catalog.GetPatchedDisplayName(source, sheetAsset, data.ItemId) is string patched)
        {
            string? expanded = ResolveTokenOrLiteral(patched, source, data.QualifiedItemId);
            if (!string.IsNullOrWhiteSpace(expanded))
                return expanded;
        }

        object? raw = data.RawData;
        if (raw is ObjectData od)
            return ResolveTokenOrFallback(od.DisplayName, "Strings/Objects", $"{data.ItemId}_Name", source, data.QualifiedItemId);

        if (raw is BigCraftableData bc)
            return ResolveTokenOrFallback(bc.DisplayName, "Strings/BigCraftables", $"{data.ItemId}_Name", source, data.QualifiedItemId);

        if (raw is WeaponData wd)
            return ResolveTokenOrFallback(wd.DisplayName, "Strings/Weapons", $"{data.ItemId}_Name", source, data.QualifiedItemId);

        if (raw is ToolData td)
        {
            string targetToolId = data.ItemId;
            if (upgradeLevel is > 0 && GetUpgradedToolId(data.ItemId, upgradeLevel.Value) is string upgId)
            {
                ParsedItemData? upgData = TryGetParsedData($"(T){upgId}");
                if (upgData?.RawData is ToolData upgTd)
                {
                    targetToolId = upgId;
                    td = upgTd;
                }
            }
            return ResolveTokenOrFallback(td.DisplayName, "Strings/Tools", $"{targetToolId}_Name", source, data.QualifiedItemId)
                ?? (!string.IsNullOrEmpty(td.Name) && _catalog.TryResolveString(source, "Strings/Tools", $"{td.Name}_Name", out string? byName) ? byName : null);
        }

        if (raw is string[] fields && fields.Length > 0)
        {
            if (typeId == "(B)")
            {
                if (source.IsBaseOrEnglish) return GetArrayItem(fields, 0);
                if (_catalog.TryResolveString(source, "Data/Boots", data.ItemId, out string? row) && row != null)
                    return GetArrayItem(row.Split('/'), 6);
                return null;
            }
            if (typeId == "(H)")
            {
                if (source.IsBaseOrEnglish) return GetArrayItem(fields, 0);
                if (_catalog.TryResolveString(source, "Data/hats", data.ItemId, out string? row) && row != null)
                    return GetArrayItem(row.Split('/'), 5);
                return null;
            }
            if (typeId == "(F)")
            {
                string? locCol = GetArrayItem(fields, 7);
                string? tok = ResolveTokenOrLiteral(locCol, source, data.QualifiedItemId);
                if (!string.IsNullOrWhiteSpace(tok)) return tok;
                return source.IsBaseOrEnglish ? GetArrayItem(fields, 0) : null;
            }
            return source.IsBaseOrEnglish ? GetArrayItem(fields, 0) : null;
        }

        if (typeId == "(TR)" || raw is TrinketData)
        {
            TrinketData? tdRaw = raw as TrinketData ?? _trinketDataOverride?.Invoke(data.ItemId);
            if (tdRaw == null && _catalog is SourceCatalog sc)
                sc.RawProvider.TryGetTrinketData(data.ItemId, out tdRaw);

            if (tdRaw != null)
            {
                string? res = ResolveTokenOrLiteral(tdRaw.DisplayName, source, data.QualifiedItemId);
                if (!string.IsNullOrWhiteSpace(res)) return res;
            }
            if (_catalog.TryResolveString(source, "Strings/1_6_Strings", $"{data.ItemId}_Name", out string? trStr))
                return trStr;
        }

        if (raw is PantsData pd)
            return ResolveTokenOrLiteral(pd.DisplayName, source, data.QualifiedItemId);
        if (raw is ShirtData sd)
            return ResolveTokenOrLiteral(sd.DisplayName, source, data.QualifiedItemId);

        if (typeId == "(M)" && _catalog.TryResolveString(source, "Strings/1_6_Strings", $"{data.ItemId}_Name", out string? mStr))
            return mStr;

        if (typeId == "(WP)")
            return _catalog.TryResolveString(source, "Strings/StringsFromCSFiles", "Wallpaper.cs.13204", out string? wp) ? wp
                : (source.IsBaseOrEnglish ? "Wallpaper" : null);

        if (typeId == "(FL)")
            return _catalog.TryResolveString(source, "Strings/StringsFromCSFiles", "Wallpaper.cs.13203", out string? fl) ? fl
                : (source.IsBaseOrEnglish ? "Flooring" : null);

        return source.IsBaseOrEnglish && IsHumanReadableInternal(data.InternalName, data.ItemId)
            ? data.InternalName
            : null;
    }

    public string? ResolveFlavoredObject(
        string qualifiedItemId,
        StardewValley.Object.PreserveType preserveType,
        string? preservedId,
        SourceId source,
        string? defaultBaseName = null,
        string? defaultPreservedName = null)
    {
        if (preserveType == StardewValley.Object.PreserveType.Honey && preservedId == "-1")
            return _catalog.TryResolveString(source, "Strings/Objects", "Honey_Wild_Name", out string? wild) ? wild : (source.IsBaseOrEnglish ? "Wild Honey" : null);

        string? preservedItemId = StardewValley.Object.GetPreservedItemId(preserveType, preservedId) ?? preservedId;
        string? qualifiedPreserved = preservedItemId != null ? SafeQualifyId(preservedItemId) : null;
        string? prefix = MapPreservePrefix(preserveType);

        string? preservedName = preservedItemId != null ? (ResolveById(preservedItemId, source) ?? defaultPreservedName) : null;
        string? baseName = ResolveById(qualifiedItemId, source) ?? defaultBaseName;

        if (prefix != null && qualifiedPreserved != null &&
            _catalog.TryResolveString(source, "Strings/Objects", $"{prefix}_Flavored_{qualifiedPreserved}_Name", out string? specific) &&
            !string.IsNullOrWhiteSpace(specific))
        {
            if (specific.Contains("{0}", StringComparison.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(preservedName))
                    return null;
                if (!source.IsBaseOrEnglish && IsPureAscii(specific) &&
                    !string.IsNullOrWhiteSpace(baseName) && ContainsNonLatinLetter(baseName) && ContainsNonLatinLetter(preservedName))
                {
                    return $"{baseName} ({preservedName})";
                }
                try { return string.Format(specific, preservedName, preservedName.ToLowerInvariant()); }
                catch (FormatException) { return specific; }
            }

            if (source.IsBaseOrEnglish || !IsPureAscii(specific) ||
                string.IsNullOrWhiteSpace(baseName) || string.IsNullOrWhiteSpace(preservedName) ||
                !ContainsNonLatinLetter(baseName) || !ContainsNonLatinLetter(preservedName))
            {
                return specific;
            }
        }

        if (string.IsNullOrWhiteSpace(preservedName) || prefix == null)
            return baseName;

        string lower = preservedName.ToLowerInvariant();
        if (!_catalog.TryResolveString(source, "Strings/Objects", $"{prefix}_Flavored_Name", out string? template) || string.IsNullOrWhiteSpace(template))
        {
            if (!source.IsBaseOrEnglish)
                return null;
            template = DefaultFlavoredTemplate(preserveType);
        }

        if (!source.IsBaseOrEnglish &&
            string.Equals(template.Trim(), DefaultFlavoredTemplate(preserveType), StringComparison.Ordinal) &&
            !string.IsNullOrWhiteSpace(baseName) &&
            ContainsNonLatinLetter(baseName) &&
            ContainsNonLatinLetter(preservedName))
        {
            return $"{baseName} ({preservedName})";
        }

        string formatted;
        try { formatted = string.Format(template, preservedName, lower); }
        catch (FormatException) { formatted = $"{preservedName} {prefix}"; }

        if (preserveType is StardewValley.Object.PreserveType.DriedFruit or StardewValley.Object.PreserveType.DriedMushroom &&
            source.IsBaseOrEnglish)
        {
            formatted = LexiconPluralize(formatted);
        }

        return formatted;
    }

    public string? ResolveDisplayNameFormat(string qualifiedItemId, string? preservedItemId, string displayNameFormat, SourceId source)
    {
        if (string.IsNullOrWhiteSpace(displayNameFormat))
            return null;

        string baseName = ResolveById(qualifiedItemId, source) ?? qualifiedItemId;
        string? preservedName = preservedItemId != null ? ResolveById(preservedItemId, source) : null;

        string parsed = ResolveLocalizedTokens(displayNameFormat, source);
        if (LocalizedTokenRegex.IsMatch(parsed))
            return null;

        if (parsed.Contains('%'))
        {
            parsed = parsed
                .Replace("%DISPLAY_NAME_LOWERCASE", baseName.ToLowerInvariant())
                .Replace("%DISPLAY_NAME", baseName);
            if (preservedName != null)
            {
                parsed = parsed
                    .Replace("%PRESERVED_DISPLAY_NAME_LOWERCASE", preservedName.ToLowerInvariant())
                    .Replace("%PRESERVED_DISPLAY_NAME", preservedName);
            }
        }
        return parsed;
    }

    public static bool AreEquivalentNames(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
            return false;
        return string.Equals(
            a.Normalize(NormalizationForm.FormC).Trim(),
            b.Normalize(NormalizationForm.FormC).Trim(),
            StringComparison.OrdinalIgnoreCase);
    }

    public static string LexiconPluralize(string word)
    {
        if (string.IsNullOrEmpty(word))
            return word;

        return word switch
        {
            "Dragon Tooth" => "Dragon Teeth",
            "Jelly" => "Jellies",
            "Dried Cranberries" or "Dried Sunflowers" or "Pickles" => word,
            _ when word.EndsWith("y", StringComparison.Ordinal) => word[..^1] + "ies",
            _ when word.EndsWith("s", StringComparison.Ordinal) && !word.EndsWith(" Peach", StringComparison.Ordinal) => word + "es",
            _ when word.EndsWith("x", StringComparison.Ordinal) || word.EndsWith("z", StringComparison.Ordinal) ||
                   word.EndsWith("sh", StringComparison.Ordinal) || word.EndsWith("ch", StringComparison.Ordinal) => word + "es",
            _ => word + "s"
        };
    }

    private string? ResolveTokenOrFallback(string? displayNameToken, string asset, string idKey, SourceId source, string qid)
    {
        if (TryParseLocalizedToken(displayNameToken, out string tokAsset, out string tokKey) &&
            _catalog.TryResolveString(source, tokAsset, tokKey, out string? val))
            return val;

        if (_catalog.TryResolveString(source, asset, idKey, out string? byId))
            return byId;

        if (_ownerTracker != null &&
            _ownerTracker.TryResolveOwnerTranslation(qid, source.LanguageCode, displayNameToken, out string? ownerVal))
            return ownerVal;

        return source.IsBaseOrEnglish && IsUsableLiteral(displayNameToken) ? displayNameToken : null;
    }

    private string? ResolveTokenOrLiteral(string? template, SourceId source, string qualifiedId)
    {
        if (string.IsNullOrWhiteSpace(template))
            return null;

        if (TryParseLocalizedToken(template, out string asset, out string key) &&
            _catalog.TryResolveString(source, asset, key, out string? val))
            return val;

        string replaced = ResolveLocalizedTokens(template, source);
        if (!string.Equals(replaced, template, StringComparison.Ordinal) && !LocalizedTokenRegex.IsMatch(replaced))
            return replaced;

        if (_ownerTracker != null &&
            _ownerTracker.TryResolveOwnerTranslation(qualifiedId, source.LanguageCode, template, out string? ownerVal))
            return ownerVal;

        return source.IsBaseOrEnglish && IsUsableLiteral(template) ? template : null;
    }

    private string ResolveLocalizedTokens(string text, SourceId source) =>
        LocalizedTokenRegex.Replace(text, m =>
        {
            string a = m.Groups[1].Value.Trim().Replace('\\', '/');
            string k = m.Groups[2].Value.Trim();
            return _catalog.TryResolveString(source, a, k, out string? v) && v != null ? v : m.Value;
        });

    private static bool TryParseLocalizedToken(string? text, out string asset, out string key)
    {
        asset = string.Empty;
        key = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        Match m = ExactLocalizedTokenRegex.Match(text.Trim());
        if (m.Success)
        {
            asset = m.Groups[1].Value.Trim().Replace('\\', '/');
            key = m.Groups[2].Value.Trim();
            return true;
        }
        return false;
    }

    private static string SafeQualifyId(string id)
    {
        try
        {
            string? q = ItemRegistry.QualifyItemId(id);
            if (!string.IsNullOrEmpty(q))
                return q;
        }
        catch { /* headless tests */ }
        return id.StartsWith("(", StringComparison.Ordinal) ? id : $"(O){id}";
    }

    private static ParsedItemData? TryGetParsedData(string qualifiedId)
    {
        try { return ItemRegistry.GetData(qualifiedId); }
        catch { return null; }
    }

    private static string ExtractPrefix(string qid)
    {
        int close = qid.IndexOf(')');
        return qid.StartsWith("(", StringComparison.Ordinal) && close > 0 ? qid[..(close + 1)] : "(O)";
    }

    private static string StripPrefix(string qid)
    {
        int close = qid.IndexOf(')');
        return qid.StartsWith("(", StringComparison.Ordinal) && close > 0 && close + 1 < qid.Length ? qid[(close + 1)..] : qid;
    }

    private static string? GetUpgradedToolId(string baseToolId, int level)
    {
        string prefix = level switch { 1 => "Copper", 2 => "Steel", 3 => "Gold", 4 => "Iridium", _ => string.Empty };
        if (string.IsNullOrEmpty(prefix)) return null;
        return baseToolId is "Axe" or "Pickaxe" or "Hoe" or "WateringCan" or "Pan" or "TrashCan"
            ? prefix + baseToolId
            : null;
    }

    private static string? MapPreservePrefix(StardewValley.Object.PreserveType pt) => pt switch
    {
        StardewValley.Object.PreserveType.Honey => "Honey",
        StardewValley.Object.PreserveType.Wine => "Wine",
        StardewValley.Object.PreserveType.Jelly => "Jelly",
        StardewValley.Object.PreserveType.Pickle => "Pickles",
        StardewValley.Object.PreserveType.Juice => "Juice",
        StardewValley.Object.PreserveType.Roe => "Roe",
        StardewValley.Object.PreserveType.AgedRoe => "AgedRoe",
        StardewValley.Object.PreserveType.Bait => "SpecificBait",
        StardewValley.Object.PreserveType.DriedFruit => "DriedFruit",
        StardewValley.Object.PreserveType.DriedMushroom => "DriedFruit",
        StardewValley.Object.PreserveType.SmokedFish => "SmokedFish",
        _ => null
    };

    private static string DefaultFlavoredTemplate(StardewValley.Object.PreserveType pt) => pt switch
    {
        StardewValley.Object.PreserveType.Honey => "{0} Honey",
        StardewValley.Object.PreserveType.Wine => "{0} Wine",
        StardewValley.Object.PreserveType.Jelly => "{0} Jelly",
        StardewValley.Object.PreserveType.Pickle => "Pickled {0}",
        StardewValley.Object.PreserveType.Juice => "{0} Juice",
        StardewValley.Object.PreserveType.Roe => "{0} Roe",
        StardewValley.Object.PreserveType.AgedRoe => "Aged {0} Roe",
        StardewValley.Object.PreserveType.Bait => "{0} Bait",
        StardewValley.Object.PreserveType.DriedFruit or StardewValley.Object.PreserveType.DriedMushroom => "Dried {0}",
        StardewValley.Object.PreserveType.SmokedFish => "Smoked {0}",
        _ => "{0}"
    };

    private static string? GetArrayItem(string[] arr, int idx) =>
        idx >= 0 && idx < arr.Length ? arr[idx] : null;

    private static bool IsUsableLiteral(string? text) =>
        !string.IsNullOrWhiteSpace(text) && !text.StartsWith("[", StringComparison.Ordinal);

    private static bool IsHumanReadableInternal(string? internalName, string? itemId) =>
        !string.IsNullOrWhiteSpace(internalName) &&
        !string.Equals(internalName, itemId, StringComparison.OrdinalIgnoreCase) &&
        !int.TryParse(internalName, out _);

    private static bool IsPureAscii(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] > 127)
                return false;
        }
        return true;
    }

    private static bool ContainsNonLatinLetter(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c > 0x024F && char.IsLetter(c))
                return true;
        }
        return false;
    }
}
