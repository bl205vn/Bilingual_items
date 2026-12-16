using System.Reflection;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using StardewValley;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Hook for <see cref="JunimoNoteMenu.performHoverAction(int, int)"/>.
/// Appends compact bilingual secondary names to bundle ingredient hover text while preserving
/// <c>scrambledText</c> and <c>!canReadJunimoText</c> "???" spoiler locks (LOCK-03).
/// </summary>
public static class JunimoNotePatch
{
    private static readonly AccessTools.FieldRef<JunimoNoteMenu, bool>? SingleBundleMenuRef =
        PatchHelpers.TryCreateFieldRef<JunimoNoteMenu, bool>("singleBundleMenu");

    internal static bool IsSingleBundleFieldBound => SingleBundleMenuRef != null;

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
        new("JunimoNoteMenu.performHoverAction", typeof(JunimoNoteMenu), nameof(JunimoNoteMenu.performHoverAction),
            new[] { typeof(int), typeof(int) },
            typeof(PerformHoverActionPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false)
    };

    public static StructuredTextComposition? TryBuildJunimoIngredientComposition(
        string? primaryHoverText,
        string? secondaryName,
        bool isScrambledText,
        bool canReadJunimoText,
        bool isSingleBundleMenu,
        bool hideDuplicates,
        bool secondaryFirst = false)
    {
        if (isScrambledText || (!isSingleBundleMenu && !canReadJunimoText))
            return null;

        if (string.IsNullOrWhiteSpace(primaryHoverText) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string trimmedPrimary = primaryHoverText.Trim();
        if (string.Equals(trimmedPrimary, "???", StringComparison.Ordinal))
            return null;

        string trimmedSecondary = secondaryName.Trim();
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(trimmedPrimary, trimmedSecondary))
            return null;

        return StructuredTextComposition.CreateTwoLine(trimmedPrimary, trimmedSecondary, secondaryFirst);
    }

    private static bool IsSingleBundleMenu(JunimoNoteMenu menu) =>
        SingleBundleMenuRef != null && SingleBundleMenuRef(menu);

    internal static class PerformHoverActionPatch
    {
        public static void Postfix(JunimoNoteMenu __instance, int x, int y)
        {
            try
            {
                if (_isEnabled == null || !_isEnabled())
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || _resolver == null || _catalog == null ||
                    !__instance.specificBundlePage || __instance.scrambledText ||
                    string.IsNullOrEmpty(JunimoNoteMenu.hoverText))
                {
                    return;
                }

                bool singleBundle = IsSingleBundleMenu(__instance);
                bool canReadJunimo = Game1.player?.hasOrWillReceiveMail("canReadJunimoText") ?? false;
                if (!singleBundle && !canReadJunimo)
                    return;

                ClickableTextureComponent? hoveredIngredient = null;
                foreach (ClickableTextureComponent c in __instance.ingredientList)
                {
                    if (c.bounds.Contains(x, y))
                    {
                        if (c.item != null && string.Equals(JunimoNoteMenu.hoverText, c.hoverText, StringComparison.Ordinal))
                            hoveredIngredient = c;
                        break;
                    }
                }

                if (hoveredIngredient?.item == null)
                    return;

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
                BilingualNamePair pair = _resolver.Resolve(
                    hoveredIngredient.item,
                    primarySource,
                    secondarySource,
                    cfg.FallbackToVanillaEnglish,
                    cfg.HideDuplicateNames);

                string primaryHover = !string.IsNullOrWhiteSpace(pair.Primary) &&
                    !string.Equals(JunimoNoteMenu.hoverText.Trim(), "???", StringComparison.Ordinal) &&
                    ItemNameResolver.AreEquivalentNames(JunimoNoteMenu.hoverText, hoveredIngredient.item.DisplayName)
                    ? pair.Primary
                    : JunimoNoteMenu.hoverText;

                StructuredTextComposition? comp = TryBuildJunimoIngredientComposition(
                    primaryHover,
                    pair.Secondary,
                    __instance.scrambledText,
                    canReadJunimo,
                    singleBundle,
                    cfg.HideDuplicateNames,
                    cfg.SecondaryFirst);

                if (comp != null)
                {
                    BilingualStringTracker.RegisterComposition(comp);
                    JunimoNoteMenu.hoverText = comp.FullText;
                }
            }
            catch (Exception ex)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    _warnOnce?.Invoke($"PipelineB JunimoNoteMenu.performHoverAction error: {ex.Message}");
                }
            }
        }
    }
}
