using System.Text;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Menus;
using StardewValley.SpecialOrders;
using StardewValley.SpecialOrders.Rewards;
using Object = StardewValley.Object;

namespace BilingualItems.Patches;

/// <summary>
/// Hooks for <see cref="SpecialOrdersBoard"/> reward item titles.
/// Shares the <c>ShowExtraItemSurfaces</c> config toggle without mutating game/save state (LOCK-02).
/// </summary>
public static class SpecialOrdersBoardPatch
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
        new("SpecialOrdersBoard.draw", typeof(SpecialOrdersBoard), nameof(SpecialOrdersBoard.draw),
            new[] { typeof(SpriteBatch) },
            typeof(SpecialOrdersBoardDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    public static StructuredTextComposition? BuildSpecialOrderRewardComposition(
        string? primaryName,
        string? secondaryName,
        float maxWidth,
        Func<StructuredTextComposition, Vector2> measureComposition,
        bool hideDuplicates,
        bool secondaryFirst)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = primaryName.Trim().Normalize(NormalizationForm.FormC);
        string secondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, Vector2> measureFn =
            measureComposition ?? (static c => new Vector2(c.FullText.Length * 12f, 36f));

        StructuredTextComposition compact = StructuredTextComposition.CreateCompact(string.Empty, primary, secondary, secondaryFirst);
        if (measureFn(compact).X <= maxWidth)
            return compact;

        StructuredTextComposition twoLine = StructuredTextComposition.CreateTwoLine(primary, secondary, secondaryFirst);

        float[] scales = { 0.86f, 0.76f, 0.68f };
        for (int i = 0; i < scales.Length; i++)
        {
            float sc = scales[i];
            var cand = new StructuredTextComposition(twoLine.FullText, twoLine.Spans)
            {
                DrawOffsetY = -24f,
                InterLinePadOverride = 2f,
                UseTightOpticalStack = true,
                CenterLinesHorizontally = true,
                PrimaryScaleFactor = sc,
                SecondaryScaleFactor = sc,
                SwapRoleProminence = secondaryFirst,
                MaxSubordinateScaleMultiplier = 1.0f
            };
            if (measureFn(cand).X <= maxWidth)
                return cand;
        }

        var floor = new StructuredTextComposition(twoLine.FullText, twoLine.Spans)
        {
            DrawOffsetY = -28f,
            InterLinePadOverride = 2f,
            UseTightOpticalStack = true,
            CenterLinesHorizontally = true,
            PrimaryScaleFactor = scales[^1],
            SecondaryScaleFactor = scales[^1],
            SwapRoleProminence = secondaryFirst,
            MaxSubordinateScaleMultiplier = 1.0f
        };
        return CompositionLayout.WrapTwoRoleCompositionToWidth(floor, maxWidth, measureFn);
    }

    private static bool TryResolveItemPair(Item item, ModConfig cfg, out BilingualNamePair? pair)
    {
        pair = null;
        if (_resolver == null || _catalog == null)
            return false;

        string liveLocale = _getLiveLocale?.Invoke() ?? "en";
        SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
        SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
        pair = _resolver.Resolve(item, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);
        return !string.IsNullOrWhiteSpace(pair.Secondary);
    }

    private static Vector2 MeasureCompositionWithDialogueFont(StructuredTextComposition comp) =>
        CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, comp, 12f);

    private static void WarnOnce(string message)
    {
        if (_loggedError)
            return;
        _loggedError = true;
        _warnOnce?.Invoke(message);
    }

    public static class SpecialOrdersBoardDrawPatch
    {
        public static void Prefix(SpecialOrdersBoard __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || __instance.boardType == "Qi" || _isEnabled == null || !_isEnabled())
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || Game1.dialogueFont == null)
                    return;

                var entries = new List<(string Key, StructuredTextComposition Comp)>(4);
                CollectOrderRewardSubstitutions(__instance.leftOrder, __instance.width, cfg, entries);
                CollectOrderRewardSubstitutions(__instance.rightOrder, __instance.width, cfg, entries);

                if (entries.Count == 0)
                    return;

                __state = BilingualRenderScope.Begin();
                for (int i = 0; i < entries.Count; i++)
                    BilingualRenderScope.RegisterScopedSubstitution(entries[i].Key, entries[i].Comp);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase4 SpecialOrdersBoard.draw error: {ex.Message}");
            }
        }

        private static void CollectOrderRewardSubstitutions(
            SpecialOrder? order,
            int menuWidth,
            ModConfig cfg,
            List<(string Key, StructuredTextComposition Comp)> target)
        {
            if (order?.rewards == null)
                return;

            Object? rewardObj = null;
            foreach (OrderReward reward in order.rewards)
            {
                if (reward is ObjectReward objReward && objReward.objectInstance != null)
                {
                    rewardObj = objReward.objectInstance;
                    break;
                }
            }

            if (rewardObj == null)
                return;

            ParsedItemData data = ItemRegistry.GetDataOrErrorItem(rewardObj.QualifiedItemId);
            if (data == null || data.IsErrorItem || string.IsNullOrWhiteSpace(data.DisplayName))
                return;

            if (!TryResolveItemPair(rewardObj, cfg, out BilingualNamePair? pair) || pair?.Secondary == null)
                return;

            string renderedPrimary = !string.IsNullOrWhiteSpace(pair.Primary) ? pair.Primary : data.DisplayName;
            StructuredTextComposition? comp = BuildSpecialOrderRewardComposition(
                renderedPrimary,
                pair.Secondary,
                maxWidth: 360f,
                MeasureCompositionWithDialogueFont,
                cfg.HideDuplicateNames,
                cfg.SecondaryFirst);

            if (comp == null)
                return;

            target.Add((data.DisplayName, comp));
            string vanillaParsed = Game1.parseText(data.DisplayName, Game1.dialogueFont, menuWidth - 128);
            if (!string.IsNullOrEmpty(vanillaParsed) && !string.Equals(vanillaParsed, data.DisplayName, StringComparison.Ordinal))
                target.Add((vanillaParsed, comp));
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }
}
