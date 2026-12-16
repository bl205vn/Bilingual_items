using System.Text;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Hooks for <c>IClickableMenu.drawToolTip</c> and <c>IClickableMenu.drawHoverText</c>.
/// Preserves <c>ModNameTooltip</c> coexistence strictly (zero IL Transpiler on drawHoverText, LOCK-06).
/// </summary>
public static class TooltipPatch
{
    public static void InvalidateCaches() => TooltipBarterHelper.InvalidateCache();

    private static IItemNameResolver? _resolver;
    private static Func<ModConfig>? _getConfig;
    private static Func<string>? _getLiveLocale;
    private static ISourceCatalog? _catalog;
    private static Action<string>? _warnOnce;
    private static bool _loggedError;

    public static void Configure(
        IItemNameResolver resolver,
        ISourceCatalog catalog,
        Func<ModConfig> getConfig,
        Func<string> getLiveLocale,
        Action<string>? warnOnce = null)
    {
        _resolver = resolver;
        _catalog = catalog;
        _getConfig = getConfig;
        _getLiveLocale = getLiveLocale;
        _warnOnce = warnOnce;
        _loggedError = false;
        TooltipBarterHelper.Configure(resolver, catalog, getConfig, getLiveLocale);
    }

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("IClickableMenu.drawToolTip", typeof(IClickableMenu), nameof(IClickableMenu.drawToolTip),
            new[]
            {
                typeof(SpriteBatch), typeof(string), typeof(string), typeof(Item), typeof(bool),
                typeof(int), typeof(int), typeof(string), typeof(int), typeof(CraftingRecipe),
                typeof(int), typeof(IList<Item>)
            },
            typeof(DrawToolTipPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("IClickableMenu.drawHoverText(string)", typeof(IClickableMenu), nameof(IClickableMenu.drawHoverText),
            new[]
            {
                typeof(SpriteBatch), typeof(string), typeof(SpriteFont), typeof(int), typeof(int),
                typeof(int), typeof(string), typeof(int), typeof(string[]), typeof(Item),
                typeof(int), typeof(string), typeof(int), typeof(int), typeof(int),
                typeof(float), typeof(CraftingRecipe), typeof(IList<Item>), typeof(Texture2D), typeof(Rectangle?),
                typeof(Color?), typeof(Color?), typeof(float), typeof(int), typeof(int)
            },
            typeof(DrawHoverTextStringPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("IClickableMenu.drawHoverText(StringBuilder)", typeof(IClickableMenu), nameof(IClickableMenu.drawHoverText),
            new[]
            {
                typeof(SpriteBatch), typeof(StringBuilder), typeof(SpriteFont), typeof(int), typeof(int),
                typeof(int), typeof(string), typeof(int), typeof(string[]), typeof(Item),
                typeof(int), typeof(string), typeof(int), typeof(int), typeof(int),
                typeof(float), typeof(CraftingRecipe), typeof(IList<Item>), typeof(Texture2D), typeof(Rectangle?),
                typeof(Color?), typeof(Color?), typeof(float), typeof(int), typeof(int)
            },
            typeof(DrawHoverTextStringBuilderPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    private static string? TryLoadLiveRecipeSuffix()
    {
        try
        {
            return Game1.content?.LoadString("Strings\\StringsFromCSFiles:Object.cs.12657");
        }
        catch
        {
            return null;
        }
    }

    internal static class DrawToolTipPatch
    {
        public static void Prefix(
            ref string hoverTitle,
            Item? hoveredItem,
            CraftingRecipe? craftingIngredients,
            IList<Item>? additionalCraftMaterials,
            out IDisposable? __state)
        {
            __state = null;
            try
            {
                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || hoveredItem == null ||
                    string.IsNullOrEmpty(hoverTitle) || _resolver == null || _catalog == null)
                {
                    return;
                }

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
                BilingualNamePair pair = _resolver.Resolve(hoveredItem, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);

                string? recipeSuffix = TryLoadLiveRecipeSuffix();
                TooltipCompositionBuilder.SplitTooltipSuffix(hoverTitle, out string liveBase, out _, recipeSuffix);
                string? overridePrimary = !string.IsNullOrWhiteSpace(pair.Primary) &&
                    !ItemNameResolver.AreEquivalentNames(pair.Primary, hoveredItem.DisplayName) &&
                    ItemNameResolver.AreEquivalentNames(liveBase, hoveredItem.DisplayName)
                    ? pair.Primary
                    : null;

                float maxTitleW = TooltipCompositionBuilder.ComputeMaxTooltipTitleWidth(craftingIngredients, additionalCraftMaterials);
                StructuredTextComposition? comp = TooltipCompositionBuilder.BuildTooltipComposition(
                    hoverTitle,
                    pair.Secondary,
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    overridePrimaryName: overridePrimary,
                    recipeSuffix,
                    maxTitleWidth: maxTitleW);

                if (comp != null)
                {
                    hoverTitle = comp.FullText;
                    BilingualStringTracker.RegisterComposition(comp);
                }

                BilingualStringTracker.Register(hoverTitle);
                __state = BilingualRenderScope.Begin();
            }
            catch (Exception ex)
            {
                if (!_loggedError)
                {
                    _loggedError = true;
                    _warnOnce?.Invoke($"PipelineA drawToolTip error: {ex.Message}");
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

    internal static class DrawHoverTextStringPatch
    {
        public static void Prefix(
            string? text,
            ref string? boldTitleText,
            ref string? extraItemToShowIndex,
            int extraItemToShowAmount,
            out IDisposable? __state)
        {
            __state = null;
            if (!string.IsNullOrWhiteSpace(extraItemToShowIndex))
                extraItemToShowIndex = TooltipBarterHelper.NormalizeBarterItemIdForVanillaSizing(extraItemToShowIndex);

            if (string.IsNullOrEmpty(boldTitleText) &&
                DescriptionOnlyHoverContext.TryConsume(text, out StructuredTextComposition? descTitleComp) &&
                descTitleComp != null)
            {
                boldTitleText = descTitleComp.FullText;
                BilingualStringTracker.RegisterComposition(descTitleComp);
                BilingualStringTracker.Register(boldTitleText);
            }

            bool hasBarter = !string.IsNullOrWhiteSpace(extraItemToShowIndex);
            bool shouldScope = hasBarter || BilingualStringTracker.IsTracked(text) || BilingualStringTracker.IsTracked(boldTitleText);
            if (!shouldScope)
                return;

            __state = BilingualRenderScope.Begin();
            if (hasBarter)
                TooltipBarterHelper.RegisterBarterSubstitutionsIfNeeded(extraItemToShowIndex, extraItemToShowAmount);
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    internal static class DrawHoverTextStringBuilderPatch
    {
        public static void Prefix(
            StringBuilder? text,
            SpriteFont? font,
            int xOffset,
            int yOffset,
            int moneyAmountToDisplayAtBottom,
            ref string? boldTitleText,
            int healAmountToDisplay,
            string[]? buffIconsToDisplay,
            Item? hoveredItem,
            int currencySymbol,
            ref string? extraItemToShowIndex,
            int extraItemToShowAmount,
            int overrideX,
            ref int overrideY,
            CraftingRecipe? craftingIngredients,
            IList<Item>? additional_craft_materials,
            int boxHeightOverride,
            out IDisposable? __state)
        {
            __state = null;
            if (!string.IsNullOrWhiteSpace(extraItemToShowIndex))
                extraItemToShowIndex = TooltipBarterHelper.NormalizeBarterItemIdForVanillaSizing(extraItemToShowIndex);

            if (string.IsNullOrEmpty(boldTitleText) && text != null && text.Length > 0 &&
                DescriptionOnlyHoverContext.TryConsume(text.ToString(), out StructuredTextComposition? descTitleComp) &&
                descTitleComp != null)
            {
                boldTitleText = descTitleComp.FullText;
                BilingualStringTracker.RegisterComposition(descTitleComp);
                BilingualStringTracker.Register(boldTitleText);
            }

            bool hasBarter = !string.IsNullOrWhiteSpace(extraItemToShowIndex);
            bool hasTrackedText = !hasBarter &&
                (BilingualStringTracker.IsTracked(boldTitleText) ||
                 (BilingualStringTracker.HasAnyTracked && text != null && text.Length > 0 && BilingualStringTracker.IsTracked(text.ToString())));
            if (!hasBarter && !hasTrackedText)
                return;

            __state = BilingualRenderScope.Begin();
            if (hasBarter)
            {
                TooltipBarterHelper.RegisterBarterSubstitutionsIfNeeded(extraItemToShowIndex, extraItemToShowAmount);
                TooltipBarterHelper.TryAdjustBarterOverrideY(
                    text,
                    font,
                    xOffset,
                    yOffset,
                    moneyAmountToDisplayAtBottom,
                    boldTitleText,
                    healAmountToDisplay,
                    buffIconsToDisplay,
                    hoveredItem,
                    currencySymbol,
                    extraItemToShowIndex,
                    extraItemToShowAmount,
                    overrideX,
                    ref overrideY,
                    craftingIngredients,
                    additional_craft_materials,
                    boxHeightOverride);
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
