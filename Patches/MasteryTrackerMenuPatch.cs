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
/// Hooks for <see cref="MasteryTrackerMenu"/> reward title resolution and bilingual layout.
/// </summary>
public static class MasteryTrackerMenuPatch
{
    private const int MaxMemoEntries = 256;
    private static readonly float[] MasteryShrinkSteps = { 1f, 0.84f, 0.76f, 0.68f };

    private static readonly Dictionary<string, string> MasteryRewardIdMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["(W)66"] = "(W)66",
        ["Statue Of Blessings"] = "(BC)StatueOfBlessings",
        ["Statue Of The Dwarf King"] = "(BC)StatueOfTheDwarfKing",
        ["Heavy Furnace"] = "(BC)HeavyFurnace",
        ["(T)AdvancedIridiumRod"] = "(T)AdvancedIridiumRod",
        ["Challenge Bait"] = "(O)ChallengeBait",
        ["Mystic Tree Seed"] = "(O)MysticTreeSeed",
        ["Treasure Totem"] = "(O)TreasureTotem",
        ["Anvil"] = "(BC)Anvil",
        ["Mini-Forge"] = "(BC)MiniForge"
    };

    private static readonly AccessTools.FieldRef<MasteryTrackerMenu, int>? MasteryWhichRef =
        TryCreateFieldRef<MasteryTrackerMenu, int>("which");
    private static readonly AccessTools.FieldRef<MasteryTrackerMenu, List<ClickableTextureComponent>>? MasteryRewardsRef =
        TryCreateFieldRef<MasteryTrackerMenu, List<ClickableTextureComponent>>("rewards");

    internal static bool AreMasteryFieldsBound => MasteryWhichRef != null && MasteryRewardsRef != null;

    private readonly record struct MasteryMemoKey(
        int WhichSkill,
        int MaxWidthRounded,
        string SecondaryLang,
        bool SecondaryFirst,
        bool HideDuplicates,
        int FontMode,
        int FontGeneration);

    private static readonly BoundedLruCache<MasteryMemoKey, List<(string VanillaKey, StructuredTextComposition Comp)>> MasteryCache = new(MaxMemoEntries);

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

    public static void InvalidateCaches() => MasteryCache.Clear();

    public static IReadOnlyList<PatchTargetDescriptor> BuildDescriptors() => new PatchTargetDescriptor[]
    {
        new("MasteryTrackerMenu.draw", typeof(MasteryTrackerMenu), nameof(MasteryTrackerMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(MasteryTrackerMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    public static string? TryResolveMasteryRewardItemId(string? hoverText)
    {
        if (string.IsNullOrWhiteSpace(hoverText))
            return null;

        string trimmed = hoverText.Trim();
        if (MasteryRewardIdMap.TryGetValue(trimmed, out string? mapped))
            return mapped;

        if (trimmed.StartsWith("(", StringComparison.Ordinal) && trimmed.IndexOf(')') > 1)
            return trimmed;

        return null;
    }

    public static StructuredTextComposition? BuildMasteryRewardTitleComposition(
        string? primaryName,
        string? secondaryName,
        bool hideDuplicates,
        float maxWidth,
        Func<StructuredTextComposition, Vector2>? measureComposition = null,
        bool secondaryFirst = false)
    {
        if (string.IsNullOrWhiteSpace(primaryName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string primary = primaryName.Trim();
        if (primary == "???")
            return null;

        string secondary = secondaryName.Trim().Normalize(NormalizationForm.FormC);
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(primary, secondary))
            return null;

        Func<StructuredTextComposition, Vector2> measureFn =
            measureComposition ?? (static c => new Vector2(c.FullText.Length * 12f, 32f));

        // Step A: Full 1-line compact "Main (Sub)", trying gentle subordinate scale-to-fit before wrapping/truncation.
        StructuredTextComposition fullCompact = StructuredTextComposition.CreateCompact(string.Empty, primary, secondary, secondaryFirst);
        // Vanilla draws the reward description 48px below the title origin.
        bool Fits(StructuredTextComposition title)
        {
            Vector2 size = measureFn(title);
            return size.X <= maxWidth && size.Y + title.DrawOffsetY <= 48f;
        }
        for (int i = 0; i < MasteryShrinkSteps.Length; i++)
        {
            var shrunk = new StructuredTextComposition(fullCompact.FullText, fullCompact.Spans)
            {
                PrimaryScaleFactor = secondaryFirst ? MasteryShrinkSteps[i] : 1f,
                SecondaryScaleFactor = secondaryFirst ? 1f : MasteryShrinkSteps[i],
                SwapRoleProminence = secondaryFirst,
                IsInlineSubordinate = true,
                MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
            };
            if (Fits(shrunk))
                return shrunk;
        }

        // Step B: Compact 2-line without parentheses anchored cleanly above c.label (Y + 48).
        StructuredTextComposition baseTwoLine = StructuredTextComposition.CreateTwoLine(primary, secondary, secondaryFirst);

        (float PromScale, float SubScale, float OffsetY, float Pad)[] twoLineRungs =
        {
            (1.00f, 0.70f, -14f, 2f),
            (0.86f, 0.66f, -10f, 2f),
            (0.76f, 0.62f, -10f, 2f)
        };

        for (int i = 0; i < twoLineRungs.Length; i++)
        {
            var rung = twoLineRungs[i];
            var twoLine = new StructuredTextComposition(baseTwoLine.FullText, baseTwoLine.Spans)
            {
                DrawOffsetY = rung.OffsetY,
                InterLinePadOverride = rung.Pad,
                UseTightOpticalStack = true,
                CenterLinesHorizontally = true,
                PrimaryScaleFactor = secondaryFirst ? rung.SubScale : rung.PromScale,
                SecondaryScaleFactor = secondaryFirst ? rung.PromScale : rung.SubScale,
                SwapRoleProminence = secondaryFirst
            };
            if (Fits(twoLine))
                return twoLine;
        }

        // Step C: Anti-ellipsis UAX #14/#29 wrapped 2+ line title cleanly centered above c.label.
        var floorRung = twoLineRungs[^1];
        var floorTwoLine = new StructuredTextComposition(baseTwoLine.FullText, baseTwoLine.Spans)
        {
            DrawOffsetY = floorRung.OffsetY,
            InterLinePadOverride = floorRung.Pad,
            UseTightOpticalStack = true,
            CenterLinesHorizontally = true,
            PrimaryScaleFactor = secondaryFirst ? floorRung.SubScale : floorRung.PromScale,
            SecondaryScaleFactor = secondaryFirst ? floorRung.PromScale : floorRung.SubScale,
            SwapRoleProminence = secondaryFirst
        };
        StructuredTextComposition wrapped = CompositionLayout.WrapTwoRoleCompositionToWidth(floorTwoLine, maxWidth, measureFn);
        return Fits(wrapped) ? wrapped : null;
    }

    public static int ComputeMasteryTitleMaxWidth(int menuWidth) =>
        (int)Math.Max(120f, menuWidth - 200f);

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
        if (!_loggedError)
        {
            _loggedError = true;
            _warnOnce?.Invoke(message);
        }
    }

    public static class MasteryTrackerMenuDrawPatch
    {
        public static void Prefix(MasteryTrackerMenu __instance, out IDisposable? __state)
        {
            __state = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() || _resolver == null || _catalog == null)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null || !cfg.ShowSecondaryInTooltip || MasteryWhichRef == null || MasteryRewardsRef == null)
                    return;

                int which = MasteryWhichRef(__instance);
                if (which == -1)
                    return;

                List<ClickableTextureComponent>? rewards = MasteryRewardsRef(__instance);
                if (rewards == null || rewards.Count == 0)
                    return;

                int maxWidthInt = ComputeMasteryTitleMaxWidth(__instance.width);
                int fontGen = BilingualFontManager.Instance?.FlushAndGetGeneration() ?? 0;
                var memoKey = new MasteryMemoKey(
                    which,
                    maxWidthInt,
                    cfg.SecondaryLanguage ?? string.Empty,
                    cfg.SecondaryFirst,
                    cfg.HideDuplicateNames,
                    (int)cfg.SecondaryFontSize,
                    fontGen);

                if (!MasteryCache.TryGetValue(memoKey, out List<(string VanillaKey, StructuredTextComposition Comp)>? entries))
                {
                    entries = BuildMasteryEntries(rewards, maxWidthInt, cfg);
                    MasteryCache.Set(memoKey, entries);
                }

                if (entries.Count == 0)
                    return;

                __state = BilingualRenderScope.Begin();
                for (int i = 0; i < entries.Count; i++)
                    BilingualRenderScope.RegisterScopedSubstitution(entries[i].VanillaKey, entries[i].Comp);
            }
            catch (Exception ex)
            {
                __state?.Dispose();
                __state = null;
                WarnOnce($"Phase3 MasteryTrackerMenu.draw error: {ex.Message}");
            }
        }

        private static List<(string VanillaKey, StructuredTextComposition Comp)> BuildMasteryEntries(
            List<ClickableTextureComponent> rewards,
            float maxWidth,
            ModConfig cfg)
        {
            var list = new List<(string VanillaKey, StructuredTextComposition Comp)>();
            string liveLocale = _getLiveLocale?.Invoke() ?? "en";
            SourceId primarySource = _catalog!.ResolvePrimarySource("auto", liveLocale);
            SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);

            for (int i = 0; i < rewards.Count; i++)
            {
                ClickableTextureComponent c = rewards[i];
                if (c == null || string.IsNullOrWhiteSpace(c.name))
                    continue;

                string? itemId = TryResolveMasteryRewardItemId(c.hoverText);
                if (string.IsNullOrWhiteSpace(itemId))
                    continue;

                string renderedPrimary = _resolver!.ResolveById(itemId, primarySource) ?? c.name;
                string? secondary = _resolver.ResolveById(itemId, secondarySource);
                if (string.IsNullOrWhiteSpace(secondary) && cfg.FallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
                    secondary = _resolver.ResolveById(itemId, SourceId.VanillaEnglish);

                StructuredTextComposition? comp = BuildMasteryRewardTitleComposition(
                    renderedPrimary,
                    secondary,
                    cfg.HideDuplicateNames,
                    maxWidth,
                    static compArg => CompositionLayout.MeasureCompositionVisualSize(Game1.dialogueFont, compArg, 12f),
                    cfg.SecondaryFirst);

                if (comp != null)
                    list.Add((c.name, comp));
            }

            return list;
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }
}
