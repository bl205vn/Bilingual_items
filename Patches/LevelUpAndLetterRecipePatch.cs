using System.Text;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Inline learned-recipe sentence hooks for <see cref="LevelUpMenu"/> and <see cref="LetterViewerMenu"/>.
/// Shares the <c>ShowExtraItemSurfaces</c> config toggle without mutating game/save state (LOCK-02).
/// </summary>
public static class LevelUpAndLetterRecipePatch
{
    private const int MaxMemoEntries = 256;

    // LevelUpMenu fields
    private static readonly AccessTools.FieldRef<LevelUpMenu, List<CraftingRecipe>>? LevelUpRecipesRef =
        TryCreateFieldRef<LevelUpMenu, List<CraftingRecipe>>("newCraftingRecipes");

    internal static bool AreLevelUpFieldsBound => LevelUpRecipesRef != null;

    private readonly record struct InlineRecipeMemoKey(
        string PrimaryRecipeName,
        string SecondaryName,
        string TemplateKey,
        int MaxWidthRounded,
        bool SecondaryFirst,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

    private static readonly BoundedLruCache<InlineRecipeMemoKey, StructuredTextComposition?> InlineRecipeCache = new(MaxMemoEntries);
    private static Dictionary<(bool IsCooking, string DisplayName), string>? _recipeIdByDisplayName;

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

    public static void InvalidateCaches()
    {
        InlineRecipeCache.Clear();
        _recipeIdByDisplayName = null;
    }

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("LevelUpMenu.draw", typeof(LevelUpMenu), nameof(LevelUpMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(LevelUpMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("LetterViewerMenu.draw", typeof(LetterViewerMenu), nameof(LetterViewerMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(LetterViewerMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    public static StructuredTextComposition? BuildInlineRecipeSentenceComposition(
        string? fullSentence,
        string? primaryRecipeName,
        string? secondaryName,
        float maxWidth,
        Func<StructuredTextComposition, Vector2> measureComposition,
        bool hideDuplicates,
        bool secondaryFirst,
        string? overridePrimaryRecipeName = null)
    {
        if (string.IsNullOrEmpty(fullSentence) || string.IsNullOrWhiteSpace(primaryRecipeName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string normSentence = fullSentence.Normalize(NormalizationForm.FormC);
        string normMatchPrimary = primaryRecipeName.Trim().Normalize(NormalizationForm.FormC);
        string normRenderedPrimary = !string.IsNullOrWhiteSpace(overridePrimaryRecipeName)
            ? overridePrimaryRecipeName.Trim().Normalize(NormalizationForm.FormC)
            : normMatchPrimary;
        string normSecondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(normRenderedPrimary, normSecondary))
            return null;

        int idx = normSentence.IndexOf(normMatchPrimary, StringComparison.Ordinal);
        if (idx < 0)
            idx = normSentence.IndexOf(normMatchPrimary, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return null;

        string before = normSentence[..idx];
        string matchedPrimary = !string.IsNullOrWhiteSpace(overridePrimaryRecipeName)
            ? normRenderedPrimary
            : normSentence.Substring(idx, normMatchPrimary.Length);
        string after = normSentence[(idx + normMatchPrimary.Length)..];

        StructuredTextComposition compact = StructuredTextComposition.CreateCompact(before, matchedPrimary, normSecondary, secondaryFirst);
        string finalFullText = compact.FullText + after;
        var finalSpans = new List<RoleSpan>(compact.Spans.Count + 1);
        finalSpans.AddRange(compact.Spans);
        if (after.Length > 0)
            finalSpans.Add(new RoleSpan(compact.FullText.Length, after.Length, FontRole.Primary, IsSubordinate: false));

        var baseComp = new StructuredTextComposition(finalFullText, finalSpans)
        {
            SwapRoleProminence = secondaryFirst,
            InterLinePadOverride = 2f,
            IsInlineSubordinate = true
        };

        Func<StructuredTextComposition, Vector2> measureFn =
            measureComposition ?? (static c => new Vector2(c.FullText.Length * 10f, 28f));

        float[] scales = { 1.00f, 0.90f, 0.82f };
        for (int i = 0; i < scales.Length; i++)
        {
            float sc = scales[i];
            var cand = new StructuredTextComposition(baseComp.FullText, baseComp.Spans)
            {
                PrimaryScaleFactor = sc,
                SecondaryScaleFactor = sc,
                SwapRoleProminence = secondaryFirst,
                InterLinePadOverride = 2f,
                IsInlineSubordinate = true
            };
            if (measureFn(cand).X <= maxWidth)
                return cand;
        }

        var scaledForWrap = new StructuredTextComposition(baseComp.FullText, baseComp.Spans)
        {
            PrimaryScaleFactor = 0.86f,
            SecondaryScaleFactor = 0.86f,
            SwapRoleProminence = secondaryFirst,
            InterLinePadOverride = 2f,
            UseTightOpticalStack = true,
            IsInlineSubordinate = true
        };
        return CompositionLayout.WrapTwoRoleCompositionToWidth(scaledForWrap, maxWidth, measureFn);
    }

    private static string? TryResolveRecipePrimary(string qualifiedId)
    {
        if (_resolver == null || _catalog == null || string.IsNullOrWhiteSpace(qualifiedId))
            return null;

        string liveLocale = _getLiveLocale?.Invoke() ?? "en";
        SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
        string? prim = _resolver.ResolveById(qualifiedId, primarySource);
        return string.IsNullOrWhiteSpace(prim) ? null : prim;
    }

    private static string? TryResolveRecipeSecondary(string qualifiedId, ModConfig cfg)
    {
        if (_resolver == null || string.IsNullOrWhiteSpace(qualifiedId))
            return null;

        SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
        string? sec = _resolver.ResolveById(qualifiedId, secondarySource);
        if (string.IsNullOrWhiteSpace(sec) && cfg.FallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
            sec = _resolver.ResolveById(qualifiedId, SourceId.VanillaEnglish);
        return string.IsNullOrWhiteSpace(sec) ? null : sec;
    }

    private static string? LookupRecipeItemIdByDisplayName(bool isCooking, string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
            return null;

        _recipeIdByDisplayName ??= BuildRecipeDisplayNameLookup();
        if (_recipeIdByDisplayName.TryGetValue((isCooking, displayName.Trim()), out string? exact))
            return exact;

        return _recipeIdByDisplayName.TryGetValue((!isCooking, displayName.Trim()), out string? alt) ? alt : null;
    }

    private static Dictionary<(bool IsCooking, string DisplayName), string> BuildRecipeDisplayNameLookup()
    {
        var map = new Dictionary<(bool IsCooking, string DisplayName), string>();
        try
        {
            foreach (string key in CraftingRecipe.cookingRecipes.Keys)
            {
                var r = new CraftingRecipe(key, isCookingRecipe: true);
                string? qid = r.GetItemData(useFirst: true)?.QualifiedItemId;
                if (!string.IsNullOrWhiteSpace(r.DisplayName) && !string.IsNullOrWhiteSpace(qid))
                    map.TryAdd((true, r.DisplayName.Trim()), qid);
            }
            foreach (string key in CraftingRecipe.craftingRecipes.Keys)
            {
                var r = new CraftingRecipe(key, isCookingRecipe: false);
                string? qid = r.GetItemData(useFirst: true)?.QualifiedItemId;
                if (!string.IsNullOrWhiteSpace(r.DisplayName) && !string.IsNullOrWhiteSpace(qid))
                    map.TryAdd((false, r.DisplayName.Trim()), qid);
            }
        }
        catch
        {
            // Ignore headless initialization gaps
        }
        return map;
    }

    private static Vector2 MeasureCompositionWithDialogueFont(StructuredTextComposition comp) =>
        CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, comp, 12f);

    private static Vector2 MeasureCompositionWithSmallFont(StructuredTextComposition comp) =>
        CompositionLayout.MeasureCompositionSize(Game1.smallFont, comp, 10f);

    private static AccessTools.FieldRef<TOwner, TField>? TryCreateFieldRef<TOwner, TField>(string fieldName)
    {
        try
        {
            return AccessTools.FieldRefAccess<TOwner, TField>(fieldName);
        }
        catch
        {
            return null;
        }
    }

    private static void WarnOnce(string message)
    {
        if (_loggedError)
            return;
        _loggedError = true;
        _warnOnce?.Invoke(message);
    }

    public static class LevelUpMenuDrawPatch
    {
        public static void Prefix(LevelUpMenu __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || !__instance.informationUp || __instance.isProfessionChooser ||
                    _isEnabled == null || !_isEnabled() || !AreLevelUpFieldsBound)
                {
                    return;
                }

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip)
                    return;

                List<CraftingRecipe> recipes = LevelUpRecipesRef!(__instance);
                if (recipes == null || recipes.Count == 0)
                    return;

                float maxWidth = Math.Max(220f, __instance.width - 192f);
                int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                var scoped = new List<(string VanillaMsg, StructuredTextComposition Comp)>(recipes.Count);

                foreach (CraftingRecipe recipe in recipes)
                {
                    if (recipe == null || string.IsNullOrWhiteSpace(recipe.DisplayName))
                        continue;

                    string? qid = recipe.GetItemData(useFirst: true)?.QualifiedItemId;
                    if (string.IsNullOrWhiteSpace(qid))
                        continue;

                    string? primaryOverride = TryResolveRecipePrimary(qid);
                    string? secondary = TryResolveRecipeSecondary(qid, cfg);
                    if (string.IsNullOrWhiteSpace(secondary))
                        continue;

                    string kindKey = recipe.isCookingRecipe ? "cooking" : "crafting";
                    string cookingOrCrafting = Game1.content.LoadString("Strings\\UI:LearnedRecipe_" + kindKey);
                    string vanillaMsg = Game1.content.LoadString("Strings\\UI:LevelUp_NewRecipe", cookingOrCrafting, recipe.DisplayName);

                    var key = new InlineRecipeMemoKey(
                        primaryOverride ?? recipe.DisplayName,
                        secondary,
                        vanillaMsg,
                        (int)MathF.Round(maxWidth),
                        cfg.SecondaryFirst,
                        cfg.HideDuplicateNames,
                        (int)cfg.SecondaryFontSize,
                        fontGen);

                    if (!InlineRecipeCache.TryGetValue(key, out StructuredTextComposition? comp))
                    {
                        comp = BuildInlineRecipeSentenceComposition(
                            vanillaMsg,
                            recipe.DisplayName,
                            secondary,
                            maxWidth,
                            MeasureCompositionWithSmallFont,
                            cfg.HideDuplicateNames,
                            cfg.SecondaryFirst,
                            primaryOverride);
                        InlineRecipeCache.Set(key, comp);
                    }

                    if (comp != null)
                        scoped.Add((vanillaMsg, comp));
                }

                if (scoped.Count == 0)
                    return;

                __state = BilingualRenderScope.Begin();
                for (int i = 0; i < scoped.Count; i++)
                    BilingualRenderScope.RegisterScopedSubstitution(scoped[i].VanillaMsg, scoped[i].Comp);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase4 LevelUpMenu.draw error: {ex.Message}");
            }
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    public static class LetterViewerMenuDrawPatch
    {
        public static void Prefix(LetterViewerMenu __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || __instance.moneyIncluded > 0 || string.IsNullOrWhiteSpace(__instance.learnedRecipe) ||
                    _isEnabled == null || !_isEnabled())
                {
                    return;
                }

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || Game1.dialogueFont == null)
                    return;

                bool isCooking = string.Equals(
                    __instance.cookingOrCrafting,
                    Game1.content.LoadString("Strings\\UI:LearnedRecipe_cooking"),
                    StringComparison.OrdinalIgnoreCase);

                string? qid = LookupRecipeItemIdByDisplayName(isCooking, __instance.learnedRecipe);
                if (string.IsNullOrWhiteSpace(qid))
                    return;

                string? primaryOverride = TryResolveRecipePrimary(qid);
                string? secondary = TryResolveRecipeSecondary(qid, cfg);
                if (string.IsNullOrWhiteSpace(secondary))
                    return;

                string expectedFooter = Game1.content.LoadString("Strings\\UI:LetterViewer_LearnedRecipeName", __instance.learnedRecipe);
                float maxWidth = Math.Max(200f, __instance.width - 96f);
                int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;

                var key = new InlineRecipeMemoKey(
                    primaryOverride ?? __instance.learnedRecipe,
                    secondary,
                    expectedFooter,
                    (int)MathF.Round(maxWidth),
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    (int)cfg.SecondaryFontSize,
                    fontGen);

                if (!InlineRecipeCache.TryGetValue(key, out StructuredTextComposition? comp))
                {
                    comp = BuildInlineRecipeSentenceComposition(
                        expectedFooter,
                        __instance.learnedRecipe,
                        secondary,
                        maxWidth,
                        MeasureCompositionWithDialogueFont,
                        cfg.HideDuplicateNames,
                        cfg.SecondaryFirst,
                        primaryOverride);
                    InlineRecipeCache.Set(key, comp);
                }

                if (comp == null)
                    return;

                int centerX = __instance.xPositionOnScreen + __instance.width / 2;
                var entry = new SpriteTextInterceptContext.InterceptEntry(
                    expectedFooter,
                    PrefixMatch: false,
                    MatchX: 0,
                    MatchY: 0,
                    IgnoreCoordinates: true,
                    (b, _, _, drawY, alpha, layerDepth, color, _) =>
                    {
                        Vector2 sz = MeasureCompositionWithDialogueFont(comp);
                        float drawX = MathF.Round(centerX - (sz.X * 0.5f));
                        float clampedY = Math.Min(drawY, __instance.yPositionOnScreen + __instance.height - 18f - sz.Y);
                        SpriteTextInterceptContext.DrawCompositionAt(b, Game1.dialogueFont, comp, new Vector2(drawX, clampedY), color, alpha, layerDepth);
                        return true;
                    });

                __state = SpriteTextInterceptContext.BeginScope(new[] { entry });
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase4 LetterViewerMenu.draw error: {ex.Message}");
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
