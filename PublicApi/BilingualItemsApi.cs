using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using StardewValley;

namespace BilingualItems.PublicApi;

/// <summary>
/// Default implementation of <see cref="IBilingualItemsApi"/> and <see cref="IBilingualDiagnosticsApi"/>
/// backed by the active <see cref="IItemNameResolver"/> and <see cref="ISourceCatalog"/>.
/// </summary>
public sealed class BilingualItemsApi : IBilingualItemsApi, IBilingualDiagnosticsApi
{
    private readonly IItemNameResolver _resolver;
    private readonly ISourceCatalog _catalog;
    private readonly Func<ModConfig> _getConfig;
    private readonly Func<string> _getLiveLocale;
    private readonly Func<string>? _getAuditReport;
    private readonly Func<bool, IDisposable>? _pushDiagnosticConfigOverride;
    private readonly Func<bool?, string?, string?, IDisposable>? _pushDiagnosticConfigOverrideEx;

    public BilingualItemsApi(
        IItemNameResolver resolver,
        ISourceCatalog catalog,
        Func<ModConfig> getConfig,
        Func<string> getLiveLocale,
        Func<string>? getAuditReport = null,
        Func<bool, IDisposable>? pushDiagnosticConfigOverride = null,
        Func<bool?, string?, string?, IDisposable>? pushDiagnosticConfigOverrideEx = null)
    {
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _getConfig = getConfig ?? throw new ArgumentNullException(nameof(getConfig));
        _getLiveLocale = getLiveLocale ?? throw new ArgumentNullException(nameof(getLiveLocale));
        _getAuditReport = getAuditReport;
        _pushDiagnosticConfigOverride = pushDiagnosticConfigOverride;
        _pushDiagnosticConfigOverrideEx = pushDiagnosticConfigOverrideEx;
    }

    public string GetAuditReport() => _getAuditReport?.Invoke() ?? "Diagnostics unavailable.";

    public IDisposable SubscribeRenderTelemetry(
        Action<string, string, string, float, float, float, float, int, bool> observer) =>
        BilingualFontRenderer.SubscribeRenderTelemetry(observer);

    public IDisposable PushDiagnosticConfigOverride(bool secondaryFirst) =>
        _pushDiagnosticConfigOverride?.Invoke(secondaryFirst) ?? NoOpDisposable.Instance;

    public IDisposable PushDiagnosticConfigOverrideEx(bool? secondaryFirst, string? secondaryFontSize, string? secondaryLanguage) =>
        _pushDiagnosticConfigOverrideEx?.Invoke(secondaryFirst, secondaryFontSize, secondaryLanguage) ?? NoOpDisposable.Instance;

    private sealed class NoOpDisposable : IDisposable
    {
        public static readonly NoOpDisposable Instance = new();
        public void Dispose() { }
    }

    public bool Matches(Item item, string query, bool? ignoreDiacritics = null)
    {
        if (item == null)
            return false;

        ModConfig cfg = _getConfig();
        ModConfig effectiveConfig = ignoreDiacritics.HasValue && ignoreDiacritics.Value != cfg.DiacriticInsensitiveSearch
            ? new ModConfig
            {
                SecondaryLanguage = cfg.SecondaryLanguage,
                FallbackToVanillaEnglish = cfg.FallbackToVanillaEnglish,
                HideDuplicateNames = cfg.HideDuplicateNames,
                DiacriticInsensitiveSearch = ignoreDiacritics.Value
            }
            : cfg;

        return SearchMatcher.MatchesItem(
            item,
            name: null,
            displayName: null,
            itemId: null,
            qualifiedId: null,
            query,
            _resolver,
            _catalog,
            effectiveConfig);
    }

    public (string Primary, string? Secondary) GetNames(Item item)
    {
        if (item == null)
            return (string.Empty, null);

        ModConfig cfg = _getConfig();
        SourceId primarySource = _catalog.ResolvePrimarySource("auto", _getLiveLocale());
        SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);

        BilingualNamePair pair = _resolver.Resolve(
            item,
            primarySource,
            secondarySource,
            cfg.FallbackToVanillaEnglish,
            cfg.HideDuplicateNames);

        return (pair.Primary, pair.Secondary);
    }

    public IReadOnlyList<string> GetSearchTerms(Item item)
    {
        if (item == null)
            return Array.Empty<string>();

        ModConfig cfg = _getConfig();
        SourceId primarySource = _catalog.ResolvePrimarySource("auto", _getLiveLocale());
        SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);

        BilingualNamePair pair = _resolver.Resolve(
            item,
            primarySource,
            secondarySource,
            cfg.FallbackToVanillaEnglish,
            hideDuplicates: false);

        return SearchMatcher.GenerateSearchTerms(pair.Primary, pair.Secondary, includeNormalized: true);
    }

    public string? GetSecondaryName(string itemId, string? sourceId = null)
    {
        if (string.IsNullOrWhiteSpace(itemId))
            return null;

        ModConfig cfg = _getConfig();
        bool useConfiguredSource = string.IsNullOrWhiteSpace(sourceId);
        SourceId secSource = useConfiguredSource
            ? SourceId.Parse(cfg.SecondaryLanguage)
            : SourceId.Parse(sourceId);

        string? resolved = _resolver.ResolveById(itemId, secSource);
        if (useConfiguredSource && string.IsNullOrWhiteSpace(resolved) && cfg.FallbackToVanillaEnglish && !secSource.IsBaseOrEnglish)
            resolved = _resolver.ResolveById(itemId, SourceId.VanillaEnglish);

        return resolved;
    }

    public IReadOnlyList<string> GetAvailableSourceIds()
    {
        return _catalog.GetAvailableSources()
            .Select(s => s.Id.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
