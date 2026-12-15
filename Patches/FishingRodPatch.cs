using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Tools;

namespace BilingualItems.Patches;

/// <summary>
/// Hooks for the <see cref="FishingRod"/> caught-fish popup composition,
/// delegating layout calculations to <see cref="FishingCatchLayout"/>.
/// </summary>
public static class FishingRodPatch
{
    private const int MaxMemoEntries = 256;

    private readonly record struct FishPopupMemoKey(
        string QualifiedItemId,
        string PrimaryName,
        string SecondaryLang,
        bool SecondaryFirst,
        bool FallbackToEn,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

    private static readonly BoundedLruCache<FishPopupMemoKey, StructuredTextComposition?> FishPopupCache = new(MaxMemoEntries);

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

    public static void InvalidateCaches() => FishPopupCache.Clear();

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("FishingRod.draw", typeof(FishingRod), nameof(FishingRod.draw),
            new[] { typeof(SpriteBatch) },
            typeof(FishingRodDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    private static void WarnOnce(string message)
    {
        if (!_loggedError)
        {
            _loggedError = true;
            _warnOnce?.Invoke(message);
        }
    }

    public static class FishingRodDrawPatch
    {
        public static void Prefix(FishingRod __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || !__instance.fishCaught || __instance.whichFish == null ||
                    __instance.whichFish.TypeIdentifier != "(O)" ||
                    _isEnabled == null || !_isEnabled() || _resolver == null || _catalog == null)
                {
                    return;
                }

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip)
                    return;

                ParsedItemData data = __instance.whichFish.GetParsedOrErrorData();
                if (data == null || data.IsErrorItem || string.IsNullOrWhiteSpace(data.DisplayName))
                    return;

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                string renderedPrimary = _resolver.ResolveById(data.QualifiedItemId, primarySource) ?? data.DisplayName;
                int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                var memoKey = new FishPopupMemoKey(
                    data.QualifiedItemId,
                    renderedPrimary,
                    cfg.SecondaryLanguage ?? string.Empty,
                    cfg.SecondaryFirst,
                    cfg.FallbackToVanillaEnglish,
                    cfg.HideDuplicateNames,
                    (int)cfg.SecondaryFontSize,
                    fontGen);

                if (!FishPopupCache.TryGetValue(memoKey, out StructuredTextComposition? comp))
                {
                    SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
                    string? secondary = _resolver.ResolveById(data.QualifiedItemId, secondarySource);
                    if (string.IsNullOrWhiteSpace(secondary) && cfg.FallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
                        secondary = _resolver.ResolveById(data.QualifiedItemId, SourceId.VanillaEnglish);

                    comp = FishingCatchLayout.BuildFishPopupComposition(
                        renderedPrimary,
                        secondary,
                        cfg.SecondaryFirst,
                        cfg.HideDuplicateNames,
                        FishingCatchLayout.FishPopupMaxWidth,
                        static c => CompositionLayout.MeasureCompositionInkBounds(Game1.smallFont, c, 10f));

                    FishPopupCache.Set(memoKey, comp);
                }

                if (comp == null)
                    return;

                __state = BilingualRenderScope.Begin();
                BilingualRenderScope.RegisterScopedSubstitution(data.DisplayName, comp);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase3 FishingRod.draw error: {ex.Message}");
            }
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }
}
