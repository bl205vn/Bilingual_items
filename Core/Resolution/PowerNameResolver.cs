using System.Text.RegularExpressions;
using BilingualItems.Core.Sources;
using StardewValley.GameData.Powers;

namespace BilingualItems.Core.Resolution;

/// <summary>
/// Resolves secondary special-power titles cleanly while enforcing LOCK-03 spoiler protection ("???").
/// </summary>
public sealed class PowerNameResolver
{
    private static readonly Regex LocalizedTokenRegex = new(
        @"\[LocalizedText\s+([^:]+):([^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Dictionary<string, (string Asset, string Key)> VanillaPowerKeys =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["ForestMagic"] = ("Strings/StringsFromCSFiles", "SkillsPage.cs.11608"),
            ["DwarvishTranslationGuide"] = ("Strings/Objects", "326_Name"),
            ["RustyKey"] = ("Strings/Objects", "424_Name"),
            ["ClubCard"] = ("Strings/Objects", "417_Name"),
            ["SpecialCharm"] = ("Strings/Objects", "787_Name"),
            ["SkullKey"] = ("Strings/Objects", "787_Name"),
            ["MagnifyingGlass"] = ("Strings/Objects", "787_Name"),
            ["DarkTalisman"] = ("Strings/Objects", "787_Name"),
            ["MagicInk"] = ("Strings/Objects", "787_Name"),
            ["BearsKnowledge"] = ("Strings/1_6_Strings", "Power_BearsKnowledge_Name"),
            ["SpringOnionMastery"] = ("Strings/1_6_Strings", "Power_SpringOnionMastery_Name"),
            ["KeyToTheTown"] = ("Strings/1_6_Strings", "Power_KeyToTheTown_Name")
        };

    private readonly ISourceCatalog _catalog;
    private readonly Func<string, PowersData?>? _powerDataOverride;

    public PowerNameResolver(ISourceCatalog catalog, Func<string, PowersData?>? powerDataOverride = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _powerDataOverride = powerDataOverride;
    }

    public string? GetSecondaryPowerName(string? powerKey, SourceId source, bool fallbackToEn = true)
    {
        if (string.IsNullOrWhiteSpace(powerKey) || powerKey.Trim() == "???")
            return null;

        string key = powerKey.Trim();
        string? name = ResolveSingleSource(key, source);
        if (string.IsNullOrWhiteSpace(name) && fallbackToEn && !source.IsBaseOrEnglish)
            name = ResolveSingleSource(key, SourceId.VanillaEnglish);

        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private string? ResolveSingleSource(string key, SourceId source)
    {
        if (_catalog.TryResolveString(source, "Power", key, out string? ext))
            return ext;

        if (_catalog.GetPatchedDisplayName(source, "Data/Powers", key) is string patched &&
            TryExpandToken(patched, source, out string? patchedVal))
            return patchedVal;

        PowersData? data = _powerDataOverride?.Invoke(key);
        if (data == null && _catalog is SourceCatalog sc)
            sc.RawProvider.TryGetPowerData(key, out data);

        if (data != null && !string.IsNullOrWhiteSpace(data.DisplayName))
        {
            if (TryExpandToken(data.DisplayName, source, out string? tokenVal))
                return tokenVal;
            if (source.IsBaseOrEnglish && !data.DisplayName.StartsWith("[", StringComparison.Ordinal))
                return data.DisplayName;
        }

        if (VanillaPowerKeys.TryGetValue(key, out var vk) &&
            _catalog.TryResolveString(source, vk.Asset, vk.Key, out string? vanillaStr))
            return vanillaStr;

        return null;
    }

    private bool TryExpandToken(string text, SourceId source, out string? resolved)
    {
        resolved = null;
        Match m = LocalizedTokenRegex.Match(text.Trim());
        if (m.Success)
        {
            string asset = m.Groups[1].Value.Trim().Replace('\\', '/');
            string k = m.Groups[2].Value.Trim();
            return _catalog.TryResolveString(source, asset, k, out resolved) && !string.IsNullOrWhiteSpace(resolved);
        }
        return false;
    }
}
