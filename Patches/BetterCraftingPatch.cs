using System.Collections;
using System.Reflection;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using static BilingualItems.Patches.BetterCraftingReflection;

namespace BilingualItems.Patches;

/// <summary>
/// Optional runtime integration for Better Crafting (<c>leclair.bettercrafting</c>):
/// 1) Bilingual recipe title &amp; ingredient tooltips inside <c>BetterCraftingPage</c> via scoped
///    <see cref="BilingualRenderScope"/> substitutions around <c>DrawSimpleNodeHover</c>.
/// 2) Bilingual and diacritic-insensitive recipe &amp; ingredient search via <c>DoesRecipeMatchFilter</c>.
/// Safely skips patching without crashing if Better Crafting is absent or changes internal shape.
/// </summary>
public static class BetterCraftingPatch
{
    public const string ModId = "leclair.bettercrafting";

    private const float SingleColumnMaxIngredientWidth = 340f;
    private const float TwoColumnMaxIngredientWidth = 250f;
    private const float ThreeColumnMaxIngredientWidth = 210f;

    private readonly record struct ConfigStamp(
        bool Enabled,
        bool ShowTooltip,
        bool ShowIngredients,
        string SecondaryLanguage,
        bool SecondaryFirst,
        bool HideDuplicates,
        bool FallbackToEnglish,
        int FontMode,
        int FontGeneration,
        string LiveLocale);

    private readonly record struct IngredientCacheKey(
        string Primary,
        string Secondary,
        int MaxWidthRounded,
        bool SecondaryFirst,
        bool IsNegativeCategory,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

    private static readonly BoundedLruCache<IngredientCacheKey, StructuredTextComposition?> IngredientCache = new(512);

    private static bool _initialized;
    private static bool _warnedUnsupportedShape;
    private static bool _loggedTooltipError;
    private static bool _loggedSearchError;
    private static ConfigStamp _lastStamp;

    private static MemberInfo? _hoverRecipeMember;
    private static MemberInfo? _cachedTipMember;
    private static MemberInfo? _filterMember;
    private static MemberInfo? _filterIngredientsMember;
    private static MemberInfo? _filterLikesMember;
    private static MemberInfo? _filterLovesMember;
    private static MethodInfo? _clearTooltipCacheMethod;

    private static IItemNameResolver? _resolver;
    private static ISourceCatalog? _catalog;
    private static Func<ModConfig>? _getConfig;
    private static Func<string>? _getLiveLocale;
    private static Func<bool>? _isEnabled;
    private static IMonitor? _monitor;

    public static bool IsPatched => _initialized;
    public static bool IsModLoaded { get; private set; }
    public static bool WarnedUnsupportedShape => _warnedUnsupportedShape;
    public static bool LoggedTooltipError => _loggedTooltipError;
    public static bool LoggedSearchError => _loggedSearchError;

    public static void InvalidateCaches()
    {
        IngredientCache.Clear();
        _lastStamp = default;
    }

    public static void Configure(
        IItemNameResolver? resolver,
        ISourceCatalog? catalog,
        Func<ModConfig>? getConfig,
        Func<string>? getLiveLocale = null,
        Func<bool>? isEnabled = null)
    {
        _resolver = resolver;
        _catalog = catalog;
        _getConfig = getConfig;
        _getLiveLocale = getLiveLocale;
        _isEnabled = isEnabled;
        _loggedTooltipError = false;
        _loggedSearchError = false;
    }

    /// <summary>
    /// Checks whether Better Crafting (<c>leclair.bettercrafting</c>) is loaded.
    /// Inventory tooltips inside Better Crafting use <c>IClickableMenu.drawToolTip</c>, while dedicated
    /// recipe tooltip &amp; search hooks are applied by <see cref="TryApply"/>.
    /// </summary>
    public static bool TryCheckLoaded(IModRegistry? modRegistry, IMonitor? monitor)
    {
        if (modRegistry == null || !modRegistry.IsLoaded(ModId))
        {
            IsModLoaded = false;
            return false;
        }

        IsModLoaded = true;
        monitor?.Log(
            "Detected Better Crafting (leclair.bettercrafting); enabling bilingual compatibility hooks.",
            LogLevel.Info);
        return true;
    }

    public static bool TryApply(Harmony? harmony, IModRegistry? modRegistry, IMonitor? monitor)
    {
        _monitor = monitor;
        if (_initialized)
            return true;

        if (harmony == null || modRegistry == null || !modRegistry.IsLoaded(ModId))
            return false;

        Type? pageType = Type.GetType("Leclair.Stardew.BetterCrafting.Menus.BetterCraftingPage, BetterCrafting");
        if (pageType == null)
        {
            Assembly? asm = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "BetterCrafting", StringComparison.Ordinal));
            pageType = asm?.GetType("Leclair.Stardew.BetterCrafting.Menus.BetterCraftingPage");
        }

        return TryApplyInternal(harmony, pageType, monitor);
    }

    public static bool TryApplyInternal(Harmony harmony, Type? pageType, IMonitor? monitor = null)
    {
        _monitor = monitor;
        if (_initialized)
            return true;

        if (pageType == null)
        {
            WarnUnsupported(monitor, "BetterCraftingPage type could not be located.");
            return false;
        }

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        MemberInfo? hoverRecipeMember = FindDataMember(pageType, "hoverRecipe", flags);
        if (hoverRecipeMember == null)
        {
            WarnUnsupported(monitor, "BetterCraftingPage.hoverRecipe field/property not found.");
            return false;
        }

        MethodInfo? getTooltipMethod = pageType.GetMethods(flags)
            .FirstOrDefault(m => m.Name == "GetRecipeTooltip" && m.ReturnType != typeof(void));
        MethodInfo? drawHoverMethod = pageType.GetMethods(flags)
            .FirstOrDefault(m => m.Name == "DrawSimpleNodeHover" && m.GetParameters().Length >= 1);

        if (getTooltipMethod == null || drawHoverMethod == null)
        {
            WarnUnsupported(monitor, "BetterCraftingPage.GetRecipeTooltip or DrawSimpleNodeHover method not found.");
            return false;
        }

        MethodInfo? matchFilterMethod = pageType.GetMethods(flags)
            .FirstOrDefault(m => m.Name == "DoesRecipeMatchFilter" &&
                                 m.ReturnType == typeof(bool) &&
                                 m.GetParameters().Length == 1);

        try
        {
            _hoverRecipeMember = hoverRecipeMember;
            _cachedTipMember = FindDataMember(pageType, "CachedTip", flags);
            _filterMember = FindDataMember(pageType, "Filter", flags);
            _filterIngredientsMember = FindDataMember(pageType, "FilterIngredients", flags);
            _filterLikesMember = FindDataMember(pageType, "FilterLikes", flags);
            _filterLovesMember = FindDataMember(pageType, "FilterLoves", flags);
            _clearTooltipCacheMethod = pageType.GetMethod("ClearTooltipCache", flags, null, Type.EmptyTypes, null);

            harmony.Patch(
                original: getTooltipMethod,
                prefix: new HarmonyMethod(typeof(BetterCraftingPatch), nameof(GetRecipeTooltipPrefix)),
                finalizer: new HarmonyMethod(typeof(BetterCraftingPatch), nameof(GetRecipeTooltipFinalizer)));

            harmony.Patch(
                original: drawHoverMethod,
                prefix: new HarmonyMethod(typeof(BetterCraftingPatch), nameof(DrawSimpleNodeHoverPrefix)),
                postfix: new HarmonyMethod(typeof(BetterCraftingPatch), nameof(DrawSimpleNodeHoverPostfix)),
                finalizer: new HarmonyMethod(typeof(BetterCraftingPatch), nameof(DrawSimpleNodeHoverFinalizer)));

            bool searchPatched = false;
            if (matchFilterMethod != null && _filterMember != null)
            {
                harmony.Patch(
                    original: matchFilterMethod,
                    postfix: new HarmonyMethod(typeof(BetterCraftingPatch), nameof(DoesRecipeMatchFilterPostfix)));
                searchPatched = true;
            }

            _initialized = true;
            monitor?.Log(
                $"Enabled Better Crafting bilingual tooltip{(searchPatched ? " and search" : string.Empty)} integration.",
                LogLevel.Info);
            return true;
        }
        catch (Exception ex)
        {
            WarnUnsupported(monitor, $"Harmony patch failed ({ex.Message}).");
            return false;
        }
    }

    public static void ResetStateForTests()
    {
        _initialized = false;
        IsModLoaded = false;
        _warnedUnsupportedShape = false;
        _loggedTooltipError = false;
        _loggedSearchError = false;
        _lastStamp = default;

        _hoverRecipeMember = null;
        _cachedTipMember = null;
        _filterMember = null;
        _filterIngredientsMember = null;
        _filterLikesMember = null;
        _filterLovesMember = null;
        _clearTooltipCacheMethod = null;

        _resolver = null;
        _catalog = null;
        _getConfig = null;
        _getLiveLocale = null;
        _isEnabled = null;
        _monitor = null;

        IngredientCache.Clear();
        ResetCaches();
    }

    private static void GetRecipeTooltipPrefix(object __instance, out string? __state)
    {
        __state = null;
        try
        {
            ModConfig? cfg = _getConfig?.Invoke();
            if (cfg == null || _resolver == null || _catalog == null)
                return;

            bool modActive = _isEnabled == null || _isEnabled();
            string liveLocale = _getLiveLocale?.Invoke() ?? LocalizedContentManager.CurrentLanguageString ?? "en";
            int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;

            var stamp = new ConfigStamp(
                modActive,
                cfg.ShowSecondaryInTooltip,
                cfg.ShowCraftingIngredients,
                cfg.SecondaryLanguage ?? string.Empty,
                cfg.SecondaryFirst,
                cfg.HideDuplicateNames,
                cfg.FallbackToVanillaEnglish,
                (int)cfg.SecondaryFontSize,
                fontGen,
                liveLocale);

            if (!stamp.Equals(_lastStamp))
            {
                _lastStamp = stamp;
                _clearTooltipCacheMethod?.Invoke(__instance, null);
            }

            if (!modActive || (!cfg.ShowSecondaryInTooltip && !cfg.ShowCraftingIngredients))
                return;

            // Temporarily suppress search-highlight FlowNode splitting for recipe/ingredient names
            // so GetRecipeTooltip builds standard TextNodes that BilingualRenderScope intercepts cleanly.
            if (_filterMember != null &&
                !GetBoolMember(_filterLikesMember, __instance) &&
                !GetBoolMember(_filterLovesMember, __instance))
            {
                string? currentFilter = GetMemberValue(_filterMember, __instance) as string;
                if (!string.IsNullOrEmpty(currentFilter))
                {
                    __state = currentFilter;
                    SetMemberValue(_filterMember, __instance, null);
                }
            }
        }
        catch (Exception ex)
        {
            LogTooltipErrorOnce(ex);
        }
    }

    private static Exception? GetRecipeTooltipFinalizer(object __instance, string? __state, Exception? __exception)
    {
        if (__state != null && _filterMember != null)
        {
            try
            {
                SetMemberValue(_filterMember, __instance, __state);
            }
            catch
            {
                // Never throw from Filter restoration.
            }
        }
        return __exception;
    }

    private static void DrawSimpleNodeHoverPrefix(object __instance, object? __0, out IDisposable? __state)
    {
        __state = null;
        try
        {
            if (__0 == null || _resolver == null || _catalog == null)
                return;

            if (_isEnabled != null && !_isEnabled())
                return;

            ModConfig? cfg = _getConfig?.Invoke();
            if (cfg == null || (!cfg.ShowSecondaryInTooltip && !cfg.ShowCraftingIngredients))
                return;

            object? hoverRecipe = GetMemberValue(_hoverRecipeMember, __instance);
            if (hoverRecipe == null)
                return;

            if (_cachedTipMember != null)
            {
                object? cachedTip = GetMemberValue(_cachedTipMember, __instance);
                if (cachedTip != null && !ReferenceEquals(__0, cachedTip))
                    return;
            }

            string liveLocale = _getLiveLocale?.Invoke() ?? LocalizedContentManager.CurrentLanguageString ?? "en";
            SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
            SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
            int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;

            RecipeTypeAccessor recipeAcc = GetRecipeAccessor(hoverRecipe.GetType());
            CraftingRecipe? craftingRecipe = recipeAcc.CraftingRecipeProp?.GetValue(hoverRecipe) as CraftingRecipe;

            string? registeredTitleKey = null;
            StructuredTextComposition? titleComp = cfg.ShowSecondaryInTooltip
                ? TryBuildTitleComposition(hoverRecipe, recipeAcc, craftingRecipe, primarySource, secondarySource, cfg, out registeredTitleKey)
                : null;

            Dictionary<string, StructuredTextComposition>? ingredientSubs = null;
            if (cfg.ShowCraftingIngredients &&
                recipeAcc.IngredientsProp?.GetValue(hoverRecipe) is IEnumerable ingredientsEnumerable)
            {
                ingredientSubs = BuildIngredientSubstitutions(
                    ingredientsEnumerable,
                    craftingRecipe,
                    registeredTitleKey,
                    primarySource,
                    secondarySource,
                    cfg,
                    fontGen);
            }

            if (titleComp == null && (ingredientSubs == null || ingredientSubs.Count == 0))
                return;

            __state = BilingualRenderScope.Begin();
            if (titleComp != null && registeredTitleKey != null)
                BilingualRenderScope.RegisterScopedSubstitution(registeredTitleKey, titleComp);

            if (ingredientSubs != null)
            {
                foreach (KeyValuePair<string, StructuredTextComposition> kvp in ingredientSubs)
                    BilingualRenderScope.RegisterScopedSubstitution(kvp.Key, kvp.Value);
            }
        }
        catch (Exception ex)
        {
            __state?.Dispose();
            __state = null;
            LogTooltipErrorOnce(ex);
        }
    }

    private static void DrawSimpleNodeHoverPostfix(IDisposable? __state) => __state?.Dispose();

    private static Exception? DrawSimpleNodeHoverFinalizer(IDisposable? __state, Exception? __exception)
    {
        __state?.Dispose();
        return __exception;
    }

    private static void DoesRecipeMatchFilterPostfix(object __instance, object? __0, ref bool __result)
    {
        if (__result || __0 == null)
            return;

        try
        {
            if (_isEnabled != null && !_isEnabled())
                return;

            ModConfig? cfg = _getConfig?.Invoke();
            if (cfg == null)
                return;

            string? filter = GetMemberValue(_filterMember, __instance) as string;
            if (string.IsNullOrWhiteSpace(filter))
                return;

            bool filterIngredients = GetBoolMember(_filterIngredientsMember, __instance);
            bool filterLikes = GetBoolMember(_filterLikesMember, __instance);
            bool filterLoves = GetBoolMember(_filterLovesMember, __instance);

            if ((filterLikes || filterLoves) && !filterIngredients)
                return;

            RecipeTypeAccessor recipeAcc = GetRecipeAccessor(__0.GetType());

            if (!filterLikes && !filterLoves && !filterIngredients &&
                MatchesRecipeOrDescription(__0, recipeAcc, filter, cfg))
            {
                __result = true;
                return;
            }

            if (filterIngredients &&
                recipeAcc.IngredientsProp?.GetValue(__0) is IEnumerable ingredients &&
                MatchesAnyIngredient(__0, recipeAcc, ingredients, filter, cfg))
            {
                __result = true;
            }
        }
        catch (Exception ex)
        {
            LogSearchErrorOnce(ex);
        }
    }

    private static bool MatchesRecipeOrDescription(
        object recipe,
        RecipeTypeAccessor recipeAcc,
        string filter,
        ModConfig cfg)
    {
        string? name = recipeAcc.NameProp?.GetValue(recipe) as string;
        string? displayName = recipeAcc.DisplayNameProp?.GetValue(recipe) as string;
        string? description = recipeAcc.DescriptionProp?.GetValue(recipe) as string;
        CachedRecipeOutput output = GetOrCreateRecipeOutput(recipe, recipeAcc);

        if (SearchMatcher.MatchesItem(
                output.SampleItem,
                name,
                displayName,
                output.UnqualifiedId,
                output.QualifiedId,
                filter,
                _resolver,
                _catalog,
                cfg))
        {
            return true;
        }

        return !string.IsNullOrEmpty(description) &&
               SearchMatcher.MatchesText(description, filter, cfg.DiacriticInsensitiveSearch);
    }

    private static bool MatchesAnyIngredient(
        object recipe,
        RecipeTypeAccessor recipeAcc,
        IEnumerable ingredients,
        string filter,
        ModConfig cfg)
    {
        CraftingRecipe? cr = recipeAcc.CraftingRecipeProp?.GetValue(recipe) as CraftingRecipe;
        SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
        bool ignoreDiacritics = cfg.DiacriticInsensitiveSearch;

        foreach (object? ing in ingredients)
        {
            if (ing == null)
                continue;

            IngredientTypeAccessor ingAcc = GetIngredientAccessor(ing.GetType());
            string? ingDisplay = ingAcc.DisplayNameProp?.GetValue(ing) as string;
            if (!string.IsNullOrEmpty(ingDisplay) &&
                SearchMatcher.MatchesText(ingDisplay, filter, ignoreDiacritics))
            {
                return true;
            }

            string? ingKey = ResolveIngredientKey(ing, ingAcc, ingDisplay, cr);
            if (string.IsNullOrWhiteSpace(ingKey))
                continue;

            if (CraftingRecipePatch.IsNegativeCategoryKey(ingKey))
            {
                string? secCat = _resolver != null
                    ? CraftingRecipePatch.ResolveIngredientSecondary(
                        ingKey,
                        _resolver,
                        secondarySource,
                        cfg.FallbackToVanillaEnglish,
                        _catalog)
                    : null;
                if (!string.IsNullOrEmpty(secCat) &&
                    SearchMatcher.MatchesText(secCat, filter, ignoreDiacritics))
                {
                    return true;
                }
            }
            else if (SearchMatcher.MatchesItem(null, null, ingDisplay, ingKey, ingKey, filter, _resolver, _catalog, cfg))
            {
                return true;
            }
        }

        return false;
    }

    private static StructuredTextComposition? TryBuildTitleComposition(
        object hoverRecipe,
        RecipeTypeAccessor recipeAcc,
        CraftingRecipe? craftingRecipe,
        SourceId primarySource,
        SourceId secondarySource,
        ModConfig cfg,
        out string? registeredTitleKey)
    {
        registeredTitleKey = null;
        string? recipeDisplay = recipeAcc.DisplayNameProp?.GetValue(hoverRecipe) as string;
        if (string.IsNullOrWhiteSpace(recipeDisplay))
            return null;

        bool stackable = recipeAcc.StackableProp?.GetValue(hoverRecipe) is true;
        int qtyPerCraft = recipeAcc.QuantityPerCraftProp?.GetValue(hoverRecipe) is int q ? q : 1;
        registeredTitleKey = stackable && qtyPerCraft > 1
            ? $"{recipeDisplay} x{qtyPerCraft}"
            : recipeDisplay;

        (string? renderedPrimary, string? secondaryName) = ResolveRecipeNames(
            hoverRecipe,
            recipeAcc,
            primarySource,
            secondarySource,
            cfg.FallbackToVanillaEnglish);

        if (string.IsNullOrWhiteSpace(secondaryName))
            return null;

        return TooltipPatch.BuildTooltipComposition(
            registeredTitleKey,
            secondaryName,
            cfg.SecondaryFirst,
            cfg.HideDuplicateNames,
            overridePrimaryName: renderedPrimary,
            maxTitleWidth: TooltipPatch.ComputeMaxTooltipTitleWidth(craftingRecipe),
            measureTitle: MeasureDialogueFontOrEstimate);
    }

    private static Dictionary<string, StructuredTextComposition>? BuildIngredientSubstitutions(
        IEnumerable ingredientsEnumerable,
        CraftingRecipe? craftingRecipe,
        string? reservedTitleKey,
        SourceId primarySource,
        SourceId secondarySource,
        ModConfig cfg,
        int fontGeneration)
    {
        if (_resolver == null)
            return null;

        var items = new List<object>();
        foreach (object? ing in ingredientsEnumerable)
        {
            if (ing != null)
                items.Add(ing);
        }

        if (items.Count == 0)
            return null;

        float maxWidth = items.Count > 8
            ? ThreeColumnMaxIngredientWidth
            : (items.Count > 4 ? TwoColumnMaxIngredientWidth : SingleColumnMaxIngredientWidth);

        if (IsAdvancedCraftingInfoEnabled())
            maxWidth = Math.Max(160f, maxWidth - 52f);

        var resolved = new Dictionary<string, StructuredTextComposition>(StringComparer.Ordinal);
        var conflicted = new HashSet<string>(StringComparer.Ordinal);
        int fontMode = (int)cfg.SecondaryFontSize;

        foreach (object ing in items)
        {
            if (!TryResolveIngredientComposition(
                    ing,
                    craftingRecipe,
                    reservedTitleKey,
                    conflicted,
                    maxWidth,
                    primarySource,
                    secondarySource,
                    cfg,
                    fontMode,
                    fontGeneration,
                    out string primaryDisplay,
                    out StructuredTextComposition? comp) || comp == null)
            {
                continue;
            }

            if (resolved.TryGetValue(primaryDisplay, out StructuredTextComposition? existing))
            {
                if (!string.Equals(existing.FullText, comp.FullText, StringComparison.Ordinal))
                {
                    resolved.Remove(primaryDisplay);
                    conflicted.Add(primaryDisplay);
                }
            }
            else
            {
                resolved[primaryDisplay] = comp;
            }
        }

        return resolved;
    }

    private static bool TryResolveIngredientComposition(
        object ing,
        CraftingRecipe? craftingRecipe,
        string? reservedTitleKey,
        HashSet<string> conflicted,
        float maxWidth,
        SourceId primarySource,
        SourceId secondarySource,
        ModConfig cfg,
        int fontMode,
        int fontGeneration,
        out string primaryDisplay,
        out StructuredTextComposition? comp)
    {
        primaryDisplay = string.Empty;
        comp = null;
        if (_resolver == null)
            return false;

        IngredientTypeAccessor ingAcc = GetIngredientAccessor(ing.GetType());
        string? rawDisplay = ingAcc.DisplayNameProp?.GetValue(ing) as string;
        if (string.IsNullOrWhiteSpace(rawDisplay) ||
            rawDisplay.Trim() == "???" ||
            string.Equals(rawDisplay, reservedTitleKey, StringComparison.Ordinal) ||
            conflicted.Contains(rawDisplay))
        {
            return false;
        }

        primaryDisplay = rawDisplay;
        string? ingKey = ResolveIngredientKey(ing, ingAcc, primaryDisplay, craftingRecipe);
        if (string.IsNullOrWhiteSpace(ingKey))
            return false;

        bool isNegCat = CraftingRecipePatch.IsNegativeCategoryKey(ingKey);
        string renderedPrimary = !isNegCat &&
            _resolver.ResolveById(ingKey, primarySource) is { Length: > 0 } rp
            ? rp
            : primaryDisplay;

        string? secondary = CraftingRecipePatch.ResolveIngredientSecondary(
            ingKey,
            _resolver,
            secondarySource,
            cfg.FallbackToVanillaEnglish,
            _catalog);

        if (string.IsNullOrWhiteSpace(secondary))
            return false;

        var cacheKey = new IngredientCacheKey(
            renderedPrimary,
            secondary,
            (int)MathF.Round(maxWidth),
            cfg.SecondaryFirst,
            isNegCat,
            cfg.HideDuplicateNames,
            fontMode,
            fontGeneration);

        if (!IngredientCache.TryGetValue(cacheKey, out comp))
        {
            comp = isNegCat
                ? CraftingRecipePatch.BuildNegativeCategoryIngredientComposition(
                    renderedPrimary,
                    secondary,
                    maxWidth,
                    MeasureSmallFontOrEstimate,
                    cfg.HideDuplicateNames,
                    cfg.SecondaryFirst)
                : CraftingRecipePatch.BuildClampedCompactComposition(
                    renderedPrimary,
                    secondary,
                    maxWidth,
                    MeasureSmallFontOrEstimate,
                    cfg.HideDuplicateNames,
                    cfg.SecondaryFirst);
            IngredientCache.Set(cacheKey, comp);
        }

        return comp != null;
    }

    private static bool IsAdvancedCraftingInfoEnabled()
    {
        try { return Game1.options?.showAdvancedCraftingInformation == true; }
        catch { return false; }
    }

    private static Vector2 MeasureDialogueFontOrEstimate(StructuredTextComposition comp)
    {
        try
        {
            if (Game1.dialogueFont != null)
                return CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, comp, 12f);
        }
        catch
        {
            // Headless unit test fallback when Game1 static initializer is unavailable.
        }
        return new Vector2(comp.FullText.Length * 12f, 32f);
    }

    private static Vector2 MeasureSmallFontOrEstimate(StructuredTextComposition comp)
    {
        try
        {
            if (Game1.smallFont != null)
                return CompositionLayout.MeasureCompositionSize(Game1.smallFont, comp, 10f);
        }
        catch
        {
            // Headless unit test fallback when Game1 static initializer is unavailable.
        }
        return new Vector2(comp.FullText.Length * 9f, 24f);
    }

    private static (string? Primary, string? Secondary) ResolveRecipeNames(
        object recipe,
        RecipeTypeAccessor recipeAcc,
        SourceId primarySource,
        SourceId secondarySource,
        bool fallbackToEnglish)
    {
        if (_resolver == null)
            return (null, null);

        CachedRecipeOutput output = GetOrCreateRecipeOutput(recipe, recipeAcc);
        if (output.SampleItem != null)
        {
            BilingualNamePair pair = _resolver.Resolve(
                output.SampleItem,
                primarySource,
                secondarySource,
                fallbackToEnglish,
                hideDuplicates: false);
            return (pair.Primary, pair.Secondary);
        }

        string? lookupId = output.QualifiedId ?? output.UnqualifiedId;
        if (!string.IsNullOrWhiteSpace(lookupId))
        {
            string? prim = _resolver.ResolveById(lookupId, primarySource);
            string? sec = _resolver.ResolveById(lookupId, secondarySource);
            if (string.IsNullOrWhiteSpace(sec) && fallbackToEnglish && !secondarySource.IsBaseOrEnglish)
                sec = _resolver.ResolveById(lookupId, SourceId.VanillaEnglish);
            return (prim, sec);
        }

        return (null, null);
    }

    private static void WarnUnsupported(IMonitor? monitor, string reason)
    {
        if (!_warnedUnsupportedShape)
        {
            _warnedUnsupportedShape = true;
            monitor?.Log($"Better Crafting integration skipped (unsupported version or shape): {reason}", LogLevel.Warn);
        }
    }

    private static void LogTooltipErrorOnce(Exception ex)
    {
        if (!_loggedTooltipError)
        {
            _loggedTooltipError = true;
            _monitor?.Log($"Better Crafting bilingual tooltip fallback: {ex.Message}", LogLevel.Warn);
        }
    }

    private static void LogSearchErrorOnce(Exception ex)
    {
        if (!_loggedSearchError)
        {
            _loggedSearchError = true;
            _monitor?.Log($"Better Crafting bilingual search fallback: {ex.Message}", LogLevel.Warn);
        }
    }
}
