using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Hook for <see cref="CollectionsPage.createDescription(string)"/>.
/// Enhances item description headers on item collection tabs (0-3) without modifying
/// non-item tabs (Cooking, Achievements, Secret Notes, Letters) or "???" spoilers (LOCK-03).
/// </summary>
public static class CollectionsPatch
{
    private static IItemNameResolver? _resolver;
    private static ISourceCatalog? _catalog;
    private static Func<ModConfig>? _getConfig;
    private static Func<string>? _getLiveLocale;
    private static Func<bool>? _isEnabled;
    private static Action<string>? _warnOnce;
    private static bool _loggedError;

    public static void Configure(
        IItemNameResolver resolver,
        ISourceCatalog catalog,
        Func<ModConfig> getConfig,
        Func<string> getLiveLocale,
        Func<bool> isEnabled,
        Action<string>? warnOnce = null)
    {
        _resolver = resolver;
        _catalog = catalog;
        _getConfig = getConfig;
        _getLiveLocale = getLiveLocale;
        _isEnabled = isEnabled;
        _warnOnce = warnOnce;
        _loggedError = false;
    }

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("CollectionsPage.createDescription", typeof(CollectionsPage), nameof(CollectionsPage.createDescription),
            new[] { typeof(string) },
            typeof(CreateDescriptionPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false)
    };

    public static StructuredTextComposition? TryBuildCollectionsComposition(
        int currentTab,
        string? itemId,
        string? originalDescription,
        string? secondaryName,
        bool secondaryFirst,
        bool hideDuplicates,
        string? overridePrimaryName = null)
    {
        // Only item-collection tabs (Shipped=0, Fish=1, Artifacts=2, Minerals=3) are eligible.
        if (currentTab is < 0 or > 3)
            return null;

        if (string.IsNullOrWhiteSpace(itemId) ||
            string.IsNullOrWhiteSpace(originalDescription) ||
            string.IsNullOrWhiteSpace(secondaryName))
        {
            return null;
        }

        if (string.Equals(itemId.Trim(), "???", StringComparison.Ordinal) ||
            string.Equals(originalDescription.Trim(), "???", StringComparison.Ordinal))
        {
            return null;
        }

        if (!TrySplitHeaderAndBody(originalDescription, out string primaryTitle, out string delimiter, out string body))
            return null;

        string trimmedPrimary = primaryTitle.Trim();
        if (string.Equals(trimmedPrimary, "???", StringComparison.Ordinal))
            return null;

        if (!string.IsNullOrWhiteSpace(overridePrimaryName))
            trimmedPrimary = overridePrimaryName.Trim();

        string trimmedSecondary = secondaryName.Trim();

        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(trimmedPrimary, trimmedSecondary))
            return null;

        string line1 = secondaryFirst ? trimmedSecondary : trimmedPrimary;
        FontRole role1 = secondaryFirst ? FontRole.Secondary : FontRole.Primary;
        string line2 = secondaryFirst ? trimmedPrimary : trimmedSecondary;
        FontRole role2 = secondaryFirst ? FontRole.Primary : FontRole.Secondary;

        string fullText = string.Concat(line1, "\n", line2, delimiter, body);
        int line2Start = line1.Length + 1;
        int bodyStart = line2Start + line2.Length + delimiter.Length;

        var spans = new List<RoleSpan>(3)
        {
            new(0, line1.Length, role1, IsSubordinate: false),
            new(line2Start, line2.Length, role2, IsSubordinate: true)
        };
        if (body.Length > 0)
            spans.Add(new RoleSpan(bodyStart, body.Length, FontRole.Primary, IsSubordinate: false));

        return new StructuredTextComposition(fullText, spans)
        {
            SwapRoleProminence = secondaryFirst
        };
    }

    private static bool TrySplitHeaderAndBody(
        string originalDescription,
        out string primaryTitle,
        out string delimiter,
        out string body)
    {
        int crlfIdx = originalDescription.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        int lfIdx = originalDescription.IndexOf("\n\n", StringComparison.Ordinal);

        int splitIdx;
        if (crlfIdx >= 0 && (lfIdx < 0 || crlfIdx <= lfIdx))
        {
            splitIdx = crlfIdx;
            delimiter = "\r\n\r\n";
        }
        else if (lfIdx >= 0)
        {
            splitIdx = lfIdx;
            delimiter = "\n\n";
        }
        else
        {
            primaryTitle = string.Empty;
            delimiter = string.Empty;
            body = string.Empty;
            return false;
        }

        primaryTitle = originalDescription[..splitIdx];
        body = originalDescription[(splitIdx + delimiter.Length)..];
        return !string.IsNullOrWhiteSpace(primaryTitle);
    }

    internal static class CreateDescriptionPatch
    {
        public static void Postfix(CollectionsPage __instance, string id, ref string __result)
        {
            try
            {
                if (_isEnabled == null || !_isEnabled())
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || _resolver == null || _catalog == null ||
                    string.IsNullOrWhiteSpace(__result))
                {
                    return;
                }

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                string? primaryOverride = _resolver.ResolveById(id, primarySource);

                SourceId secSource = SourceId.Parse(cfg.SecondaryLanguage);
                string? secondaryName = _resolver.ResolveById(id, secSource);
                if (string.IsNullOrWhiteSpace(secondaryName) && cfg.FallbackToVanillaEnglish && !secSource.IsBaseOrEnglish)
                    secondaryName = _resolver.ResolveById(id, SourceId.VanillaEnglish);

                StructuredTextComposition? comp = TryBuildCollectionsComposition(
                    __instance.currentTab,
                    id,
                    __result,
                    secondaryName,
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    primaryOverride);

                if (comp != null)
                {
                    BilingualStringTracker.RegisterComposition(comp);
                    __result = comp.FullText;
                }
            }
            catch (Exception ex)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    _warnOnce?.Invoke($"PipelineB CollectionsPage.createDescription error: {ex.Message}");
                }
            }
        }
    }
}
