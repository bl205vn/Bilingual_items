using BilingualItems.Core.Fonts;

namespace BilingualItems.Patches;

/// <summary>
/// Thread-local bridge passing a pending bilingual title from description-only hover drawers
/// (such as <see cref="MuseumGeodeStoragePatch"/>) into <see cref="TooltipPatch"/> without
/// introducing a mutual dependency between patch classes.
/// </summary>
internal static class DescriptionOnlyHoverContext
{
    [ThreadStatic]
    private static (string ExpectedHoverText, StructuredTextComposition TitleComp)? _active;

    public static void Set(string expectedHoverText, StructuredTextComposition titleComp) =>
        _active = (expectedHoverText, titleComp);

    public static void Clear() => _active = null;

    public static bool TryConsume(string? hoverText, out StructuredTextComposition? titleComp)
    {
        titleComp = null;
        if (_active is not { } pending || string.IsNullOrEmpty(hoverText))
            return false;

        if (!string.Equals(hoverText, pending.ExpectedHoverText, StringComparison.Ordinal))
            return false;

        titleComp = pending.TitleComp;
        _active = null;
        return true;
    }
}
