using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace BilingualItems.Patches;

/// <summary>
/// Phase 2 Pipeline C hook for <see cref="HUDMessage.draw"/>.
/// Registers scoped compact bilingual substitutions for item-gained toasts so Stardew's
/// <c>Game1.smallFont.MeasureString(this.message)</c> dynamically stretches the toast background
/// without mutating <see cref="HUDMessage.message"/> or <see cref="HUDMessage.type"/> (LOCK-02).
/// </summary>
public static class PipelineC_HudMessagePatch
{
    public const float DefaultMaxWidth = 420f;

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

    public static StructuredTextComposition? BuildHudMessageComposition(
        string? messageText,
        string? secondaryName,
        bool hideDuplicates,
        float maxWidth = DefaultMaxWidth,
        Func<string, float>? measureWidth = null)
    {
        if (string.IsNullOrWhiteSpace(messageText) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        Func<string, float> widthFn = measureWidth ?? (static s => s.Length * 10f);
        return PipelineC_CraftingRecipePatch.BuildClampedCompactIngredient(
            messageText,
            secondaryName,
            maxWidth,
            widthFn,
            hideDuplicates);
    }

    public static class HudMessageDrawPatch
    {
        public static void Prefix(HUDMessage __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() || _resolver == null || _catalog == null)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || __instance.noIcon || __instance.messageSubject == null)
                    return;

                string? messageText = __instance.message;
                if (string.IsNullOrWhiteSpace(messageText))
                    return;

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);

                BilingualNamePair pair = _resolver.Resolve(
                    __instance.messageSubject,
                    primarySource,
                    secondarySource,
                    cfg.FallbackToVanillaEnglish,
                    cfg.HideDuplicateNames);

                StructuredTextComposition? comp = PipelineC_CraftingRecipePatch.BuildClampedCompactComposition(
                    messageText,
                    pair.Secondary,
                    DefaultMaxWidth,
                    c => PipelineC_CraftingRecipePatch.MeasureCompositionSize(Game1.smallFont, c, 10f),
                    cfg.HideDuplicateNames);

                if (comp == null)
                    return;

                __state = BilingualRenderScope.Begin();
                BilingualRenderScope.RegisterScopedSubstitution(messageText, comp);
            }
            catch (Exception ex)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    _warnOnce?.Invoke($"PipelineC HUDMessage.draw error: {ex.Message}");
                }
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
