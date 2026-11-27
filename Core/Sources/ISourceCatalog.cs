namespace BilingualItems.Core.Sources;

/// <summary>
/// Hybrid 3-tier language source catalog resolving strings and fonts for vanilla locales,
/// Content Patcher packs (including JSONC Data/AdditionalLanguages), and external C# APIs.
/// </summary>
public interface ISourceCatalog : IDisposable
{
    event Action? OnChanged;

    IReadOnlyList<SourceDescriptor> GetAvailableSources();

    SourceId ResolvePrimarySource(string? configuredPrimary, string liveLocaleCode);

    bool TryResolveString(SourceId sourceId, string assetSubpath, string key, out string? value);

    bool TryResolveFont(SourceId sourceId, FontRoleKind role, out FontDescriptor? font);

    string? GetPatchedDisplayName(SourceId sourceId, string assetSubpath, string itemId);

    void Invalidate();
}

/// <summary>
/// Clean-room tracker mapping mod-added item IDs to their owning SMAPI mod UniqueID
/// and resolving owner i18n dictionary strings without Krafs.Publicizer or internal SMAPI hacks.
/// </summary>
public interface IItemOwnerTracker
{
    string? GetOwnerModId(string qualifiedItemId);

    bool TryResolveOwnerTranslation(string qualifiedItemId, string languageCode, string? displayNameTemplate, out string? value);

    void Clear();
}
