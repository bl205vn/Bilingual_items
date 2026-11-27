using System.Collections.Concurrent;
using Microsoft.Xna.Framework.Content;

namespace BilingualItems.Core.Sources;

/// <summary>
/// Thread-safe registry for external language pack metadata or in-memory C# API translations (Tier 3).
/// Supports deterministic latest-wins priority and instant invalidation signals.
/// </summary>
public sealed class ExternalSourceRegistry
{
    private sealed class RegistrationToken : IDisposable
    {
        private readonly ExternalSourceRegistry _owner;
        private readonly string _modId;
        private readonly long _generation;
        private int _disposed;

        public RegistrationToken(ExternalSourceRegistry owner, string modId, long generation)
        {
            _owner = owner;
            _modId = modId;
            _generation = generation;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _owner.RemoveRegistration(_modId, _generation);
            }
        }
    }

    private sealed record ModEntry(
        long Generation,
        string ModId,
        Dictionary<string, string> Translations,
        SourceDescriptor? Descriptor);

    private readonly object _lock = new();
    private readonly Dictionary<string, ModEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private ModEntry[] _ordered = Array.Empty<ModEntry>();
    private long _generationCounter;
    private readonly ConcurrentDictionary<string, string?> _lookupCache = new(StringComparer.OrdinalIgnoreCase);

    public event Action? OnChanged;

    public IDisposable RegisterModTranslations(
        string sourceModId,
        IDictionary<string, string>? translations,
        SourceDescriptor? sourceDescriptor = null)
    {
        if (string.IsNullOrWhiteSpace(sourceModId))
            throw new ArgumentException("Source mod ID cannot be empty.", nameof(sourceModId));

        long gen;
        lock (_lock)
        {
            gen = ++_generationCounter;
            var dict = translations != null
                ? new Dictionary<string, string>(translations, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _entries[sourceModId] = new ModEntry(gen, sourceModId, dict, sourceDescriptor);
            _ordered = _entries.Values.OrderByDescending(e => e.Generation).ToArray();
            _lookupCache.Clear();
        }

        OnChanged?.Invoke();
        return new RegistrationToken(this, sourceModId, gen);
    }

    public IReadOnlyList<SourceDescriptor> GetRegisteredDescriptors()
    {
        lock (_lock)
        {
            return _entries.Values
                .Where(e => e.Descriptor != null)
                .OrderByDescending(e => e.Generation)
                .Select(e => e.Descriptor!)
                .ToList();
        }
    }

    public bool TryGetTranslation(string assetSubpath, string key, string languageCode, string? targetModId, out string? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(key))
            return false;

        string normalizedAsset = assetSubpath.Replace('\\', '/');
        string lang = SourceId.CanonicalizeLanguageCode(languageCode);
        string cacheKey = $"{targetModId ?? "*"}|{normalizedAsset}:{key}@{lang}";
        if (_lookupCache.TryGetValue(cacheKey, out value))
            return !string.IsNullOrWhiteSpace(value);

        ModEntry[] snapshot = _ordered;
        string[] candidateKeys = BuildCandidateKeys(normalizedAsset, key, lang);

        foreach (ModEntry entry in snapshot)
        {
            if (!string.IsNullOrEmpty(targetModId) && !entry.ModId.Equals(targetModId, StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (string candidate in candidateKeys)
            {
                if (entry.Translations.TryGetValue(candidate, out string? found) && !string.IsNullOrWhiteSpace(found))
                {
                    value = found;
                    _lookupCache[cacheKey] = found;
                    return true;
                }
            }
        }

        _lookupCache[cacheKey] = null;
        return false;
    }

    public void Invalidate() => _lookupCache.Clear();

    private void RemoveRegistration(string modId, long generation)
    {
        bool removed = false;
        lock (_lock)
        {
            if (_entries.TryGetValue(modId, out var existing) && existing.Generation == generation)
            {
                removed = _entries.Remove(modId);
                if (removed)
                {
                    _ordered = _entries.Values.OrderByDescending(e => e.Generation).ToArray();
                    _lookupCache.Clear();
                }
            }
        }
        if (removed)
            OnChanged?.Invoke();
    }

    private static string[] BuildCandidateKeys(string asset, string key, string lang)
    {
        string parent = lang.Contains('-') ? lang.Split('-')[0] : lang;
        if (parent != lang)
        {
            return new[]
            {
                $"{asset}:{key}@{lang}",
                $"{asset}:{key}@{parent}",
                $"{asset}:{key}@default",
                $"{asset}:{key}",
                $"Item/{key}@{lang}",
                $"Item/{key}@{parent}",
                $"Item/{key}@default",
                $"{key}@{lang}",
                $"{key}"
            };
        }

        return new[]
        {
            $"{asset}:{key}@{lang}",
            $"{asset}:{key}@default",
            $"{asset}:{key}",
            $"Item/{key}@{lang}",
            $"Item/{key}@default",
            $"{key}@{lang}",
            $"{key}"
        };
    }
}
