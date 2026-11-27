using BilingualItems.Core.Sources;
using StardewModdingAPI;

namespace BilingualItems.Integration;

/// <summary>
/// Registers Generic Mod Config Menu options with live apply-on-save reconfiguration.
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

        string[] primaryAllowed = BuildPrimaryChoices(sources, _getConfig().PrimarySourceId);
        string[] secondaryAllowed = BuildSecondaryChoices(sources, _getConfig().SecondarySourceId);
        string[] sizeAllowed = new[] { nameof(SecondaryFontSizeMode.Small), nameof(SecondaryFontSizeMode.Dialogue) };

        gmcm.AddSectionTitle(_manifest, () => _t("gmcm.section.sources"));
        gmcm.AddTextOption(
            _manifest,
            () => _getConfig().PrimarySourceId,
            v => _getConfig().PrimarySourceId = v,
            () => _t("gmcm.primary-source.name"),
            () => _t("gmcm.primary-source.tooltip"),
            allowedValues: primaryAllowed,
            formatAllowedValue: v => v.Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? "Auto (Game Language)"
                : (displayById.TryGetValue(v, out string? label) ? label : v));

        gmcm.AddTextOption(
            _manifest,
            () => _getConfig().SecondarySourceId,
            v => _getConfig().SecondarySourceId = v,
            () => _t("gmcm.secondary-source.name"),
            () => _t("gmcm.secondary-source.tooltip"),
            allowedValues: secondaryAllowed,
            formatAllowedValue: v => displayById.TryGetValue(v, out string? label) ? label : v);

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().FallbackToVanillaEnglish,
            v => _getConfig().FallbackToVanillaEnglish = v,
            () => _t("gmcm.fallback-en.name"),
            () => _t("gmcm.fallback-en.tooltip"));

        gmcm.AddSectionTitle(_manifest, () => _t("gmcm.section.display"));
        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowSecondaryInTooltip,
            v => _getConfig().ShowSecondaryInTooltip = v,
            () => _t("gmcm.show-tooltip.name"),
            () => _t("gmcm.show-tooltip.tooltip"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowBarterRequirementSecondary,
            v => _getConfig().ShowBarterRequirementSecondary = v,
            () => _t("gmcm.show-barter.name"),
            () => _t("gmcm.show-barter.tooltip"));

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

        gmcm.AddTextOption(
            _manifest,
            () => _getConfig().CustomSecondaryFontPath,
            v => _getConfig().CustomSecondaryFontPath = v?.Trim() ?? string.Empty,
            () => _t("gmcm.custom-font.name"),
            () => _t("gmcm.custom-font.tooltip"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().HideDuplicateNames,
            v => _getConfig().HideDuplicateNames = v,
            () => _t("gmcm.hide-duplicates.name"),
            () => _t("gmcm.hide-duplicates.tooltip"));

        gmcm.AddSectionTitle(_manifest, () => _t("gmcm.section.search"));
        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().DiacriticInsensitiveSearch,
            v => _getConfig().DiacriticInsensitiveSearch = v,
            () => _t("gmcm.diacritic-search.name"),
            () => _t("gmcm.diacritic-search.tooltip"));
    }

    private static string[] BuildPrimaryChoices(IReadOnlyList<SourceDescriptor> sources, string current)
    {
        var choices = new List<string> { "auto" };
        choices.AddRange(sources.Select(s => s.Id.Value));
        if (!string.IsNullOrWhiteSpace(current) && !choices.Contains(current, StringComparer.OrdinalIgnoreCase))
            choices.Add(current);
        return choices.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static string[] BuildSecondaryChoices(IReadOnlyList<SourceDescriptor> sources, string current)
    {
        var choices = sources.Select(s => s.Id.Value).ToList();
        if (!string.IsNullOrWhiteSpace(current) && !choices.Contains(current, StringComparer.OrdinalIgnoreCase))
            choices.Add(current);
        return choices.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
