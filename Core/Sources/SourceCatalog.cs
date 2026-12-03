using System.Collections.Concurrent;
using Microsoft.Xna.Framework.Content;

namespace BilingualItems.Core.Sources;

/// <summary>
/// Unified 3-tier orchestrator implementing <see cref="ISourceCatalog"/> across vanilla locales,
/// Content Patcher translation packs (both pack:UniqueId and pack:UniqueId:lang),
/// owner-mod i18n lookup, and external C# API registrations.
/// </summary>
public sealed class SourceCatalog : ISourceCatalog
{
    private readonly RawContentProvider _raw;
    private readonly CpPackScanner _scanner;
    private readonly Func<IServiceProvider?> _getServices;
    private readonly ConcurrentDictionary<string, CpPackScanner.ScannedPack> _packsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CpPackScanner.ScannedPack> _packsByLang = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Dictionary<string, string>> _lazyPackXnbStrings = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<SourceDescriptor> _vanillaDescriptors = new();

    public ExternalSourceRegistry ExternalRegistry { get; }
    public IItemOwnerTracker OwnerTracker { get; }
    public RawContentProvider RawProvider => _raw;

    public event Action? OnChanged;

    public SourceCatalog(
        Func<IServiceProvider?>? getServices,
        string gameContentRoot,
        IItemOwnerTracker? ownerTracker = null,
        ExternalSourceRegistry? externalRegistry = null)
    {
        _getServices = getServices ?? (() => null);
        _raw = new RawContentProvider(_getServices, gameContentRoot);
        _scanner = new CpPackScanner();
        OwnerTracker = ownerTracker ?? new ItemOwnerTracker();
        ExternalRegistry = externalRegistry ?? new ExternalSourceRegistry();
        ExternalRegistry.OnChanged += HandleChildChanged;

        foreach (string code in SourceId.EnumerateBuiltInLocaleCodes())
        {
            SourceId id = code == "default" ? SourceId.VanillaDefault : SourceId.Parse($"vanilla:{code}");
            _vanillaDescriptors.Add(new SourceDescriptor
            {
                Id = id,
                DisplayName = code == "default" ? "Vanilla Default (Base English)" : $"Vanilla ({code})",
                LanguageCode = code,
                ContentRoot = gameContentRoot
            });
        }
    }

    public void ScanPacks(IEnumerable<string> packDirectories)
    {
        _packsById.Clear();
        _packsByLang.Clear();
        _lazyPackXnbStrings.Clear();

        foreach (CpPackScanner.ScannedPack pack in _scanner.ScanModFolders(packDirectories, _getServices))
        {
            if (!string.IsNullOrEmpty(pack.Descriptor.PackId))
                _packsById[pack.Descriptor.PackId] = pack;

            if (!string.IsNullOrEmpty(pack.Descriptor.LanguageCode))
                _packsByLang.TryAdd(pack.Descriptor.LanguageCode, pack);
        }

        OnChanged?.Invoke();
    }

    public IReadOnlyList<SourceDescriptor> GetAvailableSources()
    {
        var list = new List<SourceDescriptor>(_vanillaDescriptors);
        list.AddRange(_packsById.Values.Select(p => p.Descriptor).OrderBy(d => d.DisplayName, StringComparer.OrdinalIgnoreCase));
        list.AddRange(ExternalRegistry.GetRegisteredDescriptors());
        return list;
    }

    public SourceId ResolvePrimarySource(string? configuredPrimary, string liveLocaleCode)
    {
        if (string.IsNullOrWhiteSpace(configuredPrimary) ||
            configuredPrimary.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            string canonical = SourceId.CanonicalizeLanguageCode(liveLocaleCode);
            if (!SourceId.IsBuiltInLanguage(canonical) && _packsByLang.TryGetValue(canonical, out var pack))
                return pack.Descriptor.Id;
            return SourceId.Parse($"vanilla:{canonical}");
        }

        return SourceId.Parse(configuredPrimary);
    }

    public bool TryResolveString(SourceId sourceId, string assetSubpath, string key, out string? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(assetSubpath) || string.IsNullOrWhiteSpace(key))
            return false;

        string normAsset = NormalizeAsset(assetSubpath);

        if (sourceId.Kind == SourceKind.ExternalApi)
        {
            return ExternalRegistry.TryGetTranslation(normAsset, key, sourceId.LanguageCode, sourceId.PackOrModId, out value);
        }

        if (IsPackOrCustomLocaleSource(sourceId) && TryFindPack(sourceId, out var pack))
        {
            string compound = $"{normAsset}:{key}";
            if (pack.Strings.TryGetValue(compound, out value) && !string.IsNullOrWhiteSpace(value))
                return true;

            if (TryLookupPackXnb(pack, normAsset, key, out value))
                return true;
        }

        // Check external API overrides targeting the language code
        string lang = string.IsNullOrEmpty(sourceId.LanguageCode) ? "default" : sourceId.LanguageCode;
        if (ExternalRegistry.TryGetTranslation(normAsset, key, lang, null, out value))
            return true;

        if (sourceId.Kind is SourceKind.VanillaDefault or SourceKind.VanillaLocale)
            return _raw.TryGetString(normAsset, lang, key, out value);

        return false;
    }

    public string? GetPatchedDisplayName(SourceId sourceId, string assetSubpath, string itemId)
    {
        string normAsset = NormalizeAsset(assetSubpath);
        if (IsPackOrCustomLocaleSource(sourceId) && TryFindPack(sourceId, out var pack))
        {
            if (pack.Strings.TryGetValue($"{normAsset}/DisplayName:{itemId}", out string? displayName))
                return displayName;
        }
        return null;
    }

    public bool TryResolveFont(SourceId sourceId, FontRoleKind role, out FontDescriptor? font)
    {
        font = null;
        if (IsPackOrCustomLocaleSource(sourceId) && TryFindPack(sourceId, out var pack))
        {
            font = role == FontRoleKind.DialogueFont ? pack.Descriptor.DialogueFont : pack.Descriptor.SmallFont;
            if (font != null)
                return true;
        }

        string lang = string.IsNullOrEmpty(sourceId.LanguageCode) ? "default" : sourceId.LanguageCode;
        return _raw.TryGetVanillaFontAsset(lang, role, out font);
    }

    private static bool IsPackOrCustomLocaleSource(SourceId sourceId) =>
        sourceId.Kind == SourceKind.ContentPatcherPack ||
        (sourceId.Kind == SourceKind.VanillaLocale && !SourceId.IsBuiltInLanguage(sourceId.LanguageCode));

    public void Invalidate()
    {
        _raw.Invalidate();
        ExternalRegistry.Invalidate();
        _lazyPackXnbStrings.Clear();
        OnChanged?.Invoke();
    }

    public void Dispose()
    {
        ExternalRegistry.OnChanged -= HandleChildChanged;
        _raw.Dispose();
    }

    private void HandleChildChanged() => OnChanged?.Invoke();

    private bool TryFindPack(SourceId sourceId, out CpPackScanner.ScannedPack pack)
    {
        if (!string.IsNullOrEmpty(sourceId.PackOrModId) && _packsById.TryGetValue(sourceId.PackOrModId, out pack!))
            return true;
        if (!string.IsNullOrEmpty(sourceId.LanguageCode) && _packsByLang.TryGetValue(sourceId.LanguageCode, out pack!))
            return true;
        pack = null!;
        return false;
    }

    private bool TryLookupPackXnb(CpPackScanner.ScannedPack pack, string normAsset, string key, out string? value)
    {
        value = null;
        if (!pack.XnbStringSources.TryGetValue(normAsset, out var xnbInfo) || string.IsNullOrEmpty(pack.Descriptor.ContentRoot))
            return false;

        string dictKey = $"{pack.Descriptor.PackId}|{normAsset}";
        Dictionary<string, string>? loaded = _lazyPackXnbStrings.GetOrAdd(dictKey, _ => LoadSinglePackXnb(pack.Descriptor.ContentRoot, xnbInfo.Asset));
        return loaded != null && loaded.TryGetValue(key, out value) && !string.IsNullOrWhiteSpace(value);
    }

    private Dictionary<string, string> LoadSinglePackXnb(string contentRoot, string assetName)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        IServiceProvider? sp = _getServices();
        if (sp == null)
            return result;

        try
        {
            using var cm = new ContentManager(sp, contentRoot);
            object obj = cm.Load<object>(assetName);
            if (obj is Dictionary<string, string> strDict)
            {
                foreach (var kvp in strDict)
                    result[kvp.Key] = kvp.Value;
            }
            else if (obj is Dictionary<int, string> intDict)
            {
                foreach (var kvp in intDict)
                    result[kvp.Key.ToString()] = kvp.Value;
            }
        }
        catch { /* missing service provider or bad XNB */ }
        return result;
    }

    private static string NormalizeAsset(string asset) =>
        asset.Replace('\\', '/').TrimStart('/');
}
