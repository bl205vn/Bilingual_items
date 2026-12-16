using System.Collections;
using System.Reflection;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using StardewModdingAPI;
using StardewValley;
using static BilingualItems.Patches.BetterCraftingReflection;

namespace BilingualItems.Patches;

/// <summary>
/// Optional runtime search-filter integration for Better Crafting (<c>leclair.bettercrafting</c>):
/// matches localized primary/secondary recipe names, descriptions, and ingredients
/// diacritic-insensitively inside <c>BetterCraftingPage.DoesRecipeMatchFilter</c>.
/// </summary>
public static class BetterCraftingSearchPatch
{
    private static bool _loggedSearchError;
    private static MemberInfo? _filterMember;
    private static MemberInfo? _filterIngredientsMember;
    private static MemberInfo? _filterLikesMember;
    private static MemberInfo? _filterLovesMember;

    private static IItemNameResolver? _resolver;
    private static ISourceCatalog? _catalog;
    private static Func<ModConfig>? _getConfig;
    private static Func<bool>? _isEnabled;
    private static IMonitor? _monitor;

    public static bool LoggedSearchError => _loggedSearchError;

    public static void Configure(
        IItemNameResolver? resolver,
        ISourceCatalog? catalog,
        Func<ModConfig>? getConfig,
        Func<bool>? isEnabled = null)
    {
        _resolver = resolver;
        _catalog = catalog;
        _getConfig = getConfig;
        _isEnabled = isEnabled;
        _loggedSearchError = false;
    }

    public static bool TryApply(
        Harmony harmony,
        Type pageType,
        MemberInfo? filterMember,
        MemberInfo? filterLikesMember,
        MemberInfo? filterLovesMember,
        IMonitor? monitor = null)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        MethodInfo? matchFilterMethod = pageType.GetMethods(flags)
            .FirstOrDefault(m => m.Name == "DoesRecipeMatchFilter" &&
                                 m.ReturnType == typeof(bool) &&
                                 m.GetParameters().Length == 1);

        if (matchFilterMethod == null || filterMember == null)
            return false;

        _monitor = monitor;
        _filterMember = filterMember;
        _filterIngredientsMember = FindDataMember(pageType, "FilterIngredients", flags);
        _filterLikesMember = filterLikesMember;
        _filterLovesMember = filterLovesMember;

        harmony.Patch(
            original: matchFilterMethod,
            postfix: new HarmonyMethod(typeof(BetterCraftingSearchPatch), nameof(DoesRecipeMatchFilterPostfix)));
        return true;
    }

    public static void ResetStateForTests()
    {
        _loggedSearchError = false;
        _filterMember = null;
        _filterIngredientsMember = null;
        _filterLikesMember = null;
        _filterLovesMember = null;
        _resolver = null;
        _catalog = null;
        _getConfig = null;
        _isEnabled = null;
        _monitor = null;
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

    private static void LogSearchErrorOnce(Exception ex)
    {
        if (!_loggedSearchError)
        {
            _loggedSearchError = true;
            _monitor?.Log($"Better Crafting bilingual search fallback: {ex.Message}", LogLevel.Warn);
        }
    }
}
