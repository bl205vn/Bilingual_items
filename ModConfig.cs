namespace BilingualItems;

/// <summary>
/// Font size role used when rendering secondary bilingual lines.
/// </summary>
public enum SecondaryFontSizeMode
{
    Small = 0,
    Dialogue = 1
}

/// <summary>
/// User configuration settings for Bilingual Items.
/// Primary language always follows the active Stardew Valley language automatically;
/// only the secondary language needs to be chosen.
/// </summary>
public sealed class ModConfig
{
    /// <summary>
    /// Secondary item-name language/source ("default", "vanilla:en", "vanilla:ja", "pack:Kou.ViethoaSV", etc.).
    /// </summary>
    public string SecondaryLanguage { get; set; } = "default";

    /// <summary>
    /// Show secondary names in item hover tooltips and Phase 2 item HUDs.
    /// </summary>
    public bool ShowSecondaryInTooltip { get; set; } = true;

    /// <summary>
    /// Display secondary line above the primary line when true.
    /// </summary>
    public bool SecondaryFirst { get; set; } = false;

    /// <summary>
    /// Font size role for the secondary name line.
    /// </summary>
    public SecondaryFontSizeMode SecondaryFontSize { get; set; } = SecondaryFontSizeMode.Small;

    /// <summary>
    /// Ignore diacritics and normalize Vietnamese 'đ'/'Đ' to 'd'/'D' in search matching.
    /// </summary>
    public bool DiacriticInsensitiveSearch { get; set; } = true;

    /// <summary>
    /// Optional disk path (absolute or relative to the mod folder) to a custom .ttf, .otf, or .fnt secondary font.
    /// </summary>
    public string CustomSecondaryFontPath { get; set; } = string.Empty;

    /// <summary>
    /// Fallback to vanilla English ("vanilla:en") if the selected secondary source lacks an item translation.
    /// </summary>
    public bool FallbackToVanillaEnglish { get; set; } = true;

    /// <summary>
    /// Show secondary names in shop barter requirement blocks (extraItemToShowIndex).
    /// </summary>
    public bool ShowBarterRequirementSecondary { get; set; } = true;

    /// <summary>
    /// Hide the secondary line when normalized primary and secondary names match identically.
    /// </summary>
    public bool HideDuplicateNames { get; set; } = true;
}
