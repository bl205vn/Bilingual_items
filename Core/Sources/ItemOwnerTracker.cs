using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace BilingualItems.Core.Sources;

/// <summary>
/// Clean-room Tier 2b owner tracker mapping mod-added item IDs to their owning mod UniqueID
/// and resolving translations from the owner mod's i18n JSONC files (without MPL-2.0 code or Krafs.Publicizer).
/// </summary>
public sealed class ItemOwnerTracker : IItemOwnerTracker
{
    private static readonly Regex I18nTokenRegex = new(
        @"\{\{\s*i18n\s*:\s*([^{}|]+?)\s*\}\}",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly object _sync = new();
    private readonly Dictionary<string, string> _explicitOwners = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _modDirectories = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Dictionary<string, string>?> _i18nCache = new(StringComparer.OrdinalIgnoreCase);
    private string[] _sortedModIds = Array.Empty<string>();

    public void RegisterModDirectories(IEnumerable<(string UniqueId, string DirectoryPath)> mods)
    {
        lock (_sync)
        {
            foreach (var (uid, dir) in mods)
            {
                if (!string.IsNullOrWhiteSpace(uid) && !string.IsNullOrWhiteSpace(dir))
                    _modDirectories[uid.Trim()] = dir;
            }
            _sortedModIds = _modDirectories.Keys
                .OrderByDescending(id => id.Length)
                .ToArray();
        }
        _i18nCache.Clear();
    }

    public void RegisterItemOwner(string qualifiedOrRawId, string ownerModId)
    {
        if (string.IsNullOrWhiteSpace(qualifiedOrRawId) || string.IsNullOrWhiteSpace(ownerModId))
            return;

        lock (_sync)
        {
            _explicitOwners[qualifiedOrRawId.Trim()] = ownerModId.Trim();
        }
    }

    public string? GetOwnerModId(string qualifiedItemId)
    {
        if (string.IsNullOrWhiteSpace(qualifiedItemId))
            return null;

        string trimmed = qualifiedItemId.Trim();
        string unqualified = StripTypePrefix(trimmed);

        lock (_sync)
        {
            if (_explicitOwners.TryGetValue(trimmed, out string? exact) ||
                _explicitOwners.TryGetValue(unqualified, out exact))
                return exact;

            foreach (string modId in _sortedModIds)
            {
                if (unqualified.StartsWith(modId + "_", StringComparison.OrdinalIgnoreCase))
                    return modId;
            }
        }

        return null;
    }

    public bool TryResolveOwnerTranslation(string qualifiedItemId, string languageCode, string? displayNameTemplate, out string? value)
    {
        value = null;
        string? ownerModId = GetOwnerModId(qualifiedItemId);
        if (string.IsNullOrWhiteSpace(ownerModId))
            return false;

        string? modDir;
        lock (_sync)
        {
            if (!_modDirectories.TryGetValue(ownerModId, out modDir) || string.IsNullOrWhiteSpace(modDir))
                return false;
        }

        string canonical = SourceId.CanonicalizeLanguageCode(languageCode);
        var candidateKeys = BuildCandidateKeys(qualifiedItemId, ownerModId, displayNameTemplate);
        if (candidateKeys.Count == 0)
            return false;

        foreach (string loc in GetLocaleProbeOrder(canonical))
        {
            Dictionary<string, string>? dict = GetOrLoadI18n(modDir, loc);
            if (dict == null)
                continue;

            foreach (string key in candidateKeys)
            {
                if (dict.TryGetValue(key, out string? translated) && !string.IsNullOrWhiteSpace(translated))
                {
                    value = translated;
                    return true;
                }
            }
        }

        return false;
    }

    public void Clear()
    {
        lock (_sync)
        {
            _explicitOwners.Clear();
        }
        _i18nCache.Clear();
    }

    private Dictionary<string, string>? GetOrLoadI18n(string modDir, string locale)
    {
        if (!PathContainmentGuard.TryResolveWithinRoot(modDir, $"i18n/{locale}.json", out string path))
            return null;

        return _i18nCache.GetOrAdd(path, p =>
        {
            if (!File.Exists(p))
                return null;
            try
            {
                string raw = File.ReadAllText(p);
                var obj = JsonNode.Parse(raw, new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject;
                if (obj == null)
                    return null;

                var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in obj)
                {
                    if (kvp.Value is JsonValue val && val.TryGetValue<string>(out string? str))
                        result[kvp.Key] = str;
                }
                return result;
            }
            catch
            {
                return null;
            }
        });
    }

    private static List<string> BuildCandidateKeys(string qualifiedItemId, string ownerModId, string? displayNameTemplate)
    {
        var keys = new List<string>();
        if (!string.IsNullOrWhiteSpace(displayNameTemplate))
        {
            foreach (Match m in I18nTokenRegex.Matches(displayNameTemplate))
                keys.Add(m.Groups[1].Value.Trim());
        }

        string unq = StripTypePrefix(qualifiedItemId);
        string shortId = unq.StartsWith(ownerModId + "_", StringComparison.OrdinalIgnoreCase)
            ? unq[(ownerModId.Length + 1)..]
            : unq;

        keys.Add($"{unq}.name");
        keys.Add($"{shortId}.name");
        keys.Add($"{unq}_Name");
        keys.Add($"{shortId}_Name");
        keys.Add(unq);
        keys.Add(shortId);
        return keys;
    }

    private static IEnumerable<string> GetLocaleProbeOrder(string canonical)
    {
        yield return canonical;
        string? xnb = SourceId.GetVanillaXnbSuffix(canonical);
        if (!string.IsNullOrEmpty(xnb))
            yield return xnb;
        if (canonical == "vi")
            yield return "vi-VN";
        if (canonical.Equals("default", StringComparison.OrdinalIgnoreCase) || canonical.Equals("en", StringComparison.OrdinalIgnoreCase))
            yield return "default";
    }

    private static string StripTypePrefix(string id)
    {
        int close = id.IndexOf(')');
        return id.StartsWith("(", StringComparison.Ordinal) && close > 0 && close + 1 < id.Length
            ? id[(close + 1)..]
            : id;
    }
}
