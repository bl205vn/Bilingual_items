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
/// User configuration settings for Bilingual Items (Phase 1 + reserved Phase 2 toggles).
/// </summary>
public sealed class ModConfig
{
    /// <summary>
    /// Primary item-name source selector ("auto" follows live game locale, or explicit SourceId e.g. "vanilla:en", "pack:Kou.ViethoaSV").
    /// </summary>
    public string PrimarySourceId { get; set; } = "auto";

    /// <summary>
    /// Secondary item-name source selector ("vanilla:default", "vanilla:en", "vanilla:vi", "pack:Kou.ViethoaSV", etc.).
    /// </summary>
    public string SecondarySourceId { get; set; } = "vanilla:default";

    /// <summary>
    /// Fallback to vanilla English ("vanilla:en") if the selected secondary source has no translation for an item.
    /// </summary>
    public bool FallbackToVanillaEnglish { get; set; } = true;

    /// <summary>
    /// Show secondary names in standard item hover tooltips (Pipeline A).
    /// </summary>
    public bool ShowSecondaryInTooltip { get; set; } = true;

    /// <summary>
    /// Show secondary names in shop barter requirement blocks (extraItemToShowIndex).
    /// </summary>
    public bool ShowBarterRequirementSecondary { get; set; } = true;

    /// <summary>
    /// Display secondary line above the primary line when true.
    /// </summary>
    public bool SecondaryFirst { get; set; } = false;

    /// <summary>
    /// Font size role for the secondary name line.
    /// </summary>
    public SecondaryFontSizeMode SecondaryFontSize { get; set; } = SecondaryFontSizeMode.Small;

    /// <summary>
    /// Optional disk path (absolute or relative to the mod folder) to a custom .ttf, .otf, or .fnt secondary font.
    /// </summary>
    public string CustomSecondaryFontPath { get; set; } = string.Empty;

    /// <summary>
    /// Hide the secondary line when normalized primary and secondary names match identically.
    /// </summary>
    public bool HideDuplicateNames { get; set; } = true;

    /// <summary>
    /// Ignore diacritics and normalize Vietnamese 'đ'/'Đ' to 'd'/'D' in search matching.
    /// </summary>
    public bool DiacriticInsensitiveSearch { get; set; } = true;
}
