namespace BilingualItems.Core.Sources;

/// <summary>
/// Supported rendering backends for secondary fonts.
/// </summary>
public enum FontBackendKind
{
    None = 0,
    Xnb = 1,
    BmFont = 2,
    TrueType = 3
}

/// <summary>
/// Stardew font slot corresponding to a secondary font.
/// </summary>
public enum FontRoleKind
{
    SmallFont = 0,
    DialogueFont = 1
}

/// <summary>
/// Declarative descriptor for a resolved secondary font asset or disk file.
/// </summary>
public sealed class FontDescriptor
{
    public FontBackendKind Backend { get; init; }
    public FontRoleKind Role { get; init; }
    public string ContentRoot { get; init; } = string.Empty;
    public string AssetOrFilePath { get; init; } = string.Empty;
    public float Scale { get; init; } = 1f;
    public int LineSpacingOverride { get; init; }
    public string LocaleCode { get; init; } = string.Empty;
}

/// <summary>
/// Metadata describing an available language source in <see cref="ISourceCatalog"/>.
/// </summary>
public sealed class SourceDescriptor
{
    public SourceId Id { get; init; } = SourceId.VanillaDefault;
    public string DisplayName { get; init; } = string.Empty;
    public string LanguageCode { get; init; } = string.Empty;
    public string? PackId { get; init; }
    public string? ContentRoot { get; init; }
    public string? ModDirectory { get; init; }
    public int Priority { get; init; }
    public FontDescriptor? SmallFont { get; init; }
    public FontDescriptor? DialogueFont { get; init; }
    public bool UseGameLatinFont { get; init; }
    public int SmallFontLineSpacing { get; init; }
    public IReadOnlyDictionary<string, string>? PreloadedStrings { get; init; }
}
