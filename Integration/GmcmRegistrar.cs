using BilingualItems.Core.Sources;
using StardewModdingAPI;

namespace BilingualItems.Integration;

/// <summary>
/// Registers simplified Generic Mod Config Menu options: primary language follows the game automatically,
/// and the user selects only the secondary language + compact display toggles.
/// </summary>
public sealed class GmcmRegistrar
{
    private readonly IManifest _manifest;
    private readonly ISourceCatalog _catalog;
    private readonly Func<ModConfig> _getConfig;
    private readonly Action<ModConfig> _replaceConfig;
    private readonly Action _saveAndApply;
    private readonly Func<string, string> _t;

    public GmcmRegistrar(
        IManifest manifest,
        ISourceCatalog catalog,
        Func<ModConfig> getConfig,
        Action<ModConfig> replaceConfig,
        Action saveAndApply,
        Func<string, string>? translate = null)
    {
        _manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _getConfig = getConfig ?? throw new ArgumentNullException(nameof(getConfig));
        _replaceConfig = replaceConfig ?? throw new ArgumentNullException(nameof(replaceConfig));
        _saveAndApply = saveAndApply ?? throw new ArgumentNullException(nameof(saveAndApply));
        _t = translate ?? (k => k);
    }

    public void Register(IGenericModConfigMenuApi gmcm)
    {
        if (gmcm == null)
            return;

        gmcm.Register(
            mod: _manifest,
            reset: () =>
            {
                _replaceConfig(new ModConfig());
                _saveAndApply();
            },
            save: _saveAndApply);

        var sources = _catalog.GetAvailableSources();
        var displayById = sources.ToDictionary(s => s.Id.Value, s => s.DisplayName, StringComparer.OrdinalIgnoreCase);

        string currentCanonical = SourceId.Parse(_getConfig().SecondaryLanguage).Value;
        string[] secondaryAllowed = BuildSecondaryChoices(sources, currentCanonical);
        string[] sizeAllowed = new[] { nameof(SecondaryFontSizeMode.Small), nameof(SecondaryFontSizeMode.Dialogue) };

        gmcm.AddSectionTitle(_manifest, () => _t("gmcm.section.general"));

        gmcm.AddTextOption(
            _manifest,
            () => SourceId.Parse(_getConfig().SecondaryLanguage).Value,
            v => _getConfig().SecondaryLanguage = v,
            () => _t("gmcm.secondary-language.name"),
            () => _t("gmcm.secondary-language.tooltip"),
            allowedValues: secondaryAllowed,
            formatAllowedValue: v => displayById.TryGetValue(v, out string? label) ? label : v);

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowSecondaryInTooltip,
            v => _getConfig().ShowSecondaryInTooltip = v,
            () => _t("gmcm.show-tooltip.name"),
            () => _t("gmcm.show-tooltip.tooltip"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().SecondaryFirst,
            v => _getConfig().SecondaryFirst = v,
            () => _t("gmcm.secondary-first.name"),
            () => _t("gmcm.secondary-first.tooltip"));

        gmcm.AddTextOption(
            _manifest,
            () => _getConfig().SecondaryFontSize.ToString(),
            v =>
            {
                if (Enum.TryParse<SecondaryFontSizeMode>(v, ignoreCase: true, out var parsed))
                    _getConfig().SecondaryFontSize = parsed;
            },
            () => _t("gmcm.secondary-size.name"),
            () => _t("gmcm.secondary-size.tooltip"),
            allowedValues: sizeAllowed,
            formatAllowedValue: v => v.Equals(nameof(SecondaryFontSizeMode.Dialogue), StringComparison.OrdinalIgnoreCase)
                ? _t("gmcm.size.dialogue")
                : _t("gmcm.size.small"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().DiacriticInsensitiveSearch,
            v => _getConfig().DiacriticInsensitiveSearch = v,
            () => _t("gmcm.diacritic-search.name"),
            () => _t("gmcm.diacritic-search.tooltip"));

        gmcm.AddSectionTitle(_manifest, () => _t("gmcm.section.advanced"));

        gmcm.AddTextOption(
            _manifest,
            () => _getConfig().CustomSecondaryFontPath,
            v => _getConfig().CustomSecondaryFontPath = v?.Trim() ?? string.Empty,
            () => _t("gmcm.custom-font.name"),
            () => _t("gmcm.custom-font.tooltip"));
    }

    private static string[] BuildSecondaryChoices(IReadOnlyList<SourceDescriptor> sources, string current)
    {
        var choices = sources.Select(s => s.Id.Value).ToList();
        if (!string.IsNullOrWhiteSpace(current) && !choices.Contains(current, StringComparer.OrdinalIgnoreCase))
            choices.Add(current);
        return choices.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
