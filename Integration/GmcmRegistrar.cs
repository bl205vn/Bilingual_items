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
        var sourcesById = sources.ToDictionary(s => s.Id.Value, StringComparer.OrdinalIgnoreCase);

        SourceId parsedCurrent = SourceId.Parse(_getConfig().SecondaryLanguage);
        string currentCanonical = IsUnsupportedVanilla(parsedCurrent) ? SourceId.VanillaDefault.Value : parsedCurrent.Value;
        string[] secondaryAllowed = BuildSecondaryChoices(sources, currentCanonical);
        string[] sizeAllowed = new[]
        {
            nameof(SecondaryFontSizeMode.Small),
            nameof(SecondaryFontSizeMode.MatchPrimary),
            nameof(SecondaryFontSizeMode.Large)
        };

        gmcm.AddSectionTitle(_manifest, () => _t("gmcm.section.general"));

        gmcm.AddTextOption(
            _manifest,
            () =>
            {
                SourceId current = SourceId.Parse(_getConfig().SecondaryLanguage);
                return IsUnsupportedVanilla(current) ? SourceId.VanillaDefault.Value : current.Value;
            },
            v => _getConfig().SecondaryLanguage = v,
            () => _t("gmcm.secondary-language.name"),
            () => _t("gmcm.secondary-language.tooltip"),
            allowedValues: secondaryAllowed,
            formatAllowedValue: v =>
            {
                if (!sourcesById.TryGetValue(v, out var source))
                    return v;
                return source.Id.Kind is SourceKind.VanillaDefault or SourceKind.VanillaLocale
                    ? _t("gmcm.language." + source.Id.LanguageCode)
                    : source.DisplayName;
            });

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
                if (v != null && v.Trim().Equals("Dialogue", StringComparison.OrdinalIgnoreCase))
                    _getConfig().SecondaryFontSize = SecondaryFontSizeMode.Large;
                else if (Enum.TryParse<SecondaryFontSizeMode>(v, ignoreCase: true, out var parsed)
                         && Enum.IsDefined(typeof(SecondaryFontSizeMode), parsed))
                    _getConfig().SecondaryFontSize = parsed;
            },
            () => _t("gmcm.secondary-size.name"),
            () => _t("gmcm.secondary-size.tooltip"),
            allowedValues: sizeAllowed,
            formatAllowedValue: v =>
            {
                if (v.Equals(nameof(SecondaryFontSizeMode.MatchPrimary), StringComparison.OrdinalIgnoreCase))
                    return _t("gmcm.size.match-primary");
                if (v.Equals(nameof(SecondaryFontSizeMode.Large), StringComparison.OrdinalIgnoreCase))
                    return _t("gmcm.size.large");
                return _t("gmcm.size.small");
            });

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().DiacriticInsensitiveSearch,
            v => _getConfig().DiacriticInsensitiveSearch = v,
            () => _t("gmcm.diacritic-search.name"),
            () => _t("gmcm.diacritic-search.tooltip"));

        gmcm.AddSectionTitle(_manifest, () => _t("gmcm.section.huds"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowCollectionsAndBundles,
            v => _getConfig().ShowCollectionsAndBundles = v,
            () => _t("gmcm.show-collections.name"),
            () => _t("gmcm.show-collections.tooltip"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowMuseumAndContainers,
            v => _getConfig().ShowMuseumAndContainers = v,
            () => _t("gmcm.show-museum-containers.name"),
            () => _t("gmcm.show-museum-containers.tooltip"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowMuseumPlaque,
            v => _getConfig().ShowMuseumPlaque = v,
            () => _t("gmcm.show-museum-plaque.name"),
            () => _t("gmcm.show-museum-plaque.tooltip"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowCraftingIngredients,
            v => _getConfig().ShowCraftingIngredients = v,
            () => _t("gmcm.show-crafting.name"),
            () => _t("gmcm.show-crafting.tooltip"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowCarpenterIngredients,
            v => _getConfig().ShowCarpenterIngredients = v,
            () => _t("gmcm.show-carpenter.name"),
            () => _t("gmcm.show-carpenter.tooltip"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowHudMessage,
            v => _getConfig().ShowHudMessage = v,
            () => _t("gmcm.show-hud-message.name"),
            () => _t("gmcm.show-hud-message.tooltip"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowPowersTab,
            v => _getConfig().ShowPowersTab = v,
            () => _t("gmcm.show-powers.name"),
            () => _t("gmcm.show-powers.tooltip"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowQuestObjective,
            v => _getConfig().ShowQuestObjective = v,
            () => _t("gmcm.show-quest-objective.name"),
            () => _t("gmcm.show-quest-objective.tooltip"));

        gmcm.AddBoolOption(
            _manifest,
            () => _getConfig().ShowExtraItemSurfaces,
            v => _getConfig().ShowExtraItemSurfaces = v,
            () => _t("gmcm.show-extra-surfaces.name"),
            () => _t("gmcm.show-extra-surfaces.tooltip"));

        gmcm.AddSectionTitle(_manifest, () => _t("gmcm.section.advanced"));

        gmcm.AddTextOption(
            _manifest,
            () => _getConfig().CustomSecondaryFontPath,
            v => _getConfig().CustomSecondaryFontPath = v?.Trim() ?? string.Empty,
            () => _t("gmcm.custom-font.name"),
            () => _t("gmcm.custom-font.tooltip"));
    }

    private static bool IsUnsupportedVanilla(SourceId id) =>
        id.Kind == SourceKind.VanillaLocale && !SourceId.IsBuiltInLanguage(id.LanguageCode);

    private static string[] BuildSecondaryChoices(IReadOnlyList<SourceDescriptor> sources, string current)
    {
        var choices = sources.Select(s => s.Id.Value).ToList();
        if (!string.IsNullOrWhiteSpace(current)
            && !IsUnsupportedVanilla(SourceId.Parse(current))
            && !choices.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            choices.Add(current);
        }
        return choices.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
