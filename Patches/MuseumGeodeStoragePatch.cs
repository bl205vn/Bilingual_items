using System.Runtime.CompilerServices;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Hooks for <see cref="MuseumMenu"/>, <see cref="StorageContainer"/>,
/// <see cref="QuestContainerMenu"/>, and <see cref="GeodeMenu"/> tooltips/hover titles.
/// </summary>
public static class MuseumGeodeStoragePatch
{
    private static readonly ConditionalWeakTable<IClickableMenu, Item> TrackedHoveredItems = new();

    private static readonly AccessTools.FieldRef<MuseumMenu, bool>? HoldingMuseumPieceRef =
        TryCreateHoldingMuseumPieceRef();

    internal static bool IsHoldingMuseumPieceFieldBound => HoldingMuseumPieceRef != null;

    [ThreadStatic]
    private static (string ExpectedHoverText, StructuredTextComposition TitleComp)? _activeDescriptionOnlyHover;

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
        new("MuseumMenu.draw", typeof(MuseumMenu), nameof(MuseumMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(MuseumMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("StorageContainer.performHoverAction", typeof(StorageContainer), nameof(StorageContainer.performHoverAction),
            new[] { typeof(int), typeof(int) },
            typeof(StorageContainerHoverPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false),

        new("StorageContainer.draw", typeof(StorageContainer), nameof(StorageContainer.draw),
            new[] { typeof(SpriteBatch) },
            typeof(StorageContainerDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("QuestContainerMenu.performHoverAction", typeof(QuestContainerMenu), nameof(QuestContainerMenu.performHoverAction),
            new[] { typeof(int), typeof(int) },
            typeof(QuestContainerHoverPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false),

        new("QuestContainerMenu.draw", typeof(QuestContainerMenu), nameof(QuestContainerMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(QuestContainerDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("GeodeMenu.draw", typeof(GeodeMenu), nameof(GeodeMenu.draw),
            new[] { typeof(SpriteBatch) },
            typeof(GeodeMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true)
    };

    public static StructuredTextComposition? BuildCompactTitleSubstitution(
        string primary,
        string? secondary,
        bool hideDuplicates,
        bool secondaryFirst = false)
    {
        if (string.IsNullOrWhiteSpace(primary) || string.IsNullOrWhiteSpace(secondary))
            return null;

        string trimmedPrimary = primary.Trim();
        string trimmedSecondary = secondary.Trim();
        if (hideDuplicates && ItemNameResolver.AreEquivalentNames(trimmedPrimary, trimmedSecondary))
            return null;

        return StructuredTextComposition.CreateTwoLine(trimmedPrimary, trimmedSecondary, secondaryFirst);
    }

    public static StructuredTextComposition? BuildHoverTextSubstitution(
        string? hoverText,
        string? itemDisplayName,
        string? secondaryName,
        bool hideDuplicates,
        bool secondaryFirst = false,
        string? overridePrimaryName = null)
    {
        if (string.IsNullOrEmpty(hoverText) || string.IsNullOrWhiteSpace(itemDisplayName) || string.IsNullOrWhiteSpace(secondaryName))
            return null;

        string trimmedSecondary = secondaryName.Trim();
        string trimmedItem = itemDisplayName.Trim();
        string renderedPrimary = !string.IsNullOrWhiteSpace(overridePrimaryName) ? overridePrimaryName.Trim() : trimmedItem;
        if (trimmedItem.Length == 0 || (hideDuplicates && ItemNameResolver.AreEquivalentNames(renderedPrimary, trimmedSecondary)))
            return null;

        if (string.Equals(hoverText.Trim(), trimmedItem, StringComparison.Ordinal))
        {
            return StructuredTextComposition.CreateTwoLine(renderedPrimary, trimmedSecondary, secondaryFirst);
        }

        int matchIndex = hoverText.IndexOf(trimmedItem, StringComparison.Ordinal);
        if (matchIndex < 0)
            matchIndex = hoverText.IndexOf(trimmedItem, StringComparison.OrdinalIgnoreCase);
        if (matchIndex < 0)
            return null;

        int afterMatch = matchIndex + trimmedItem.Length;
        string suffix = hoverText[afterMatch..];

        // Multi-line hover box starting with item title line followed by description lines -> vertical 2-line title header without parens
        if (matchIndex == 0 && (suffix.StartsWith('\n') || suffix.StartsWith('\r')))
        {
            string line1 = secondaryFirst ? trimmedSecondary : renderedPrimary;
            FontRole role1 = secondaryFirst ? FontRole.Secondary : FontRole.Primary;
            string line2 = secondaryFirst ? renderedPrimary : trimmedSecondary;
            FontRole role2 = secondaryFirst ? FontRole.Primary : FontRole.Secondary;

            string fullHeaderAndBody = string.Concat(line1, "\n", line2, suffix);
            int line2Start = line1.Length + 1;
            int suffixStart = line2Start + line2.Length;

            var titleBodySpans = new List<RoleSpan>(3)
            {
                new(0, line1.Length, role1, IsSubordinate: false),
                new(line2Start, line2.Length, role2, IsSubordinate: true)
            };
            if (suffix.Length > 0)
                titleBodySpans.Add(new(suffixStart, suffix.Length, FontRole.Primary, IsSubordinate: false));

            return new StructuredTextComposition(fullHeaderAndBody, titleBodySpans)
            {
                SwapRoleProminence = secondaryFirst
            };
        }

        string before = hoverText[..matchIndex];
        string matchedOriginal = !string.IsNullOrWhiteSpace(overridePrimaryName)
            ? renderedPrimary
            : hoverText.Substring(matchIndex, trimmedItem.Length);

        if (!secondaryFirst)
        {
            string prefix = before + matchedOriginal;
            string secChunk = $"({trimmedSecondary})";
            string fullText = $"{prefix} {secChunk}{suffix}";

            var spans = new List<RoleSpan>(3)
            {
                new(0, prefix.Length + 1, FontRole.Primary),
                new(prefix.Length + 1, secChunk.Length, FontRole.Secondary, IsSubordinate: true)
            };
            if (suffix.Length > 0)
                spans.Add(new(prefix.Length + 1 + secChunk.Length, suffix.Length, FontRole.Primary));

            return new StructuredTextComposition(fullText, spans)
            {
                IsInlineSubordinate = true
            };
        }

        string primChunk = $"({matchedOriginal})";
        string swappedInline = $"{before}{trimmedSecondary} {primChunk}{suffix}";
        var inlineSpans = new List<RoleSpan>(5);
        if (before.Length > 0)
            inlineSpans.Add(new(0, before.Length, FontRole.Primary, IsSubordinate: false));
        inlineSpans.Add(new(before.Length, trimmedSecondary.Length, FontRole.Secondary, IsSubordinate: false));
        int spIdx = before.Length + trimmedSecondary.Length;
        inlineSpans.Add(new(spIdx, 1, FontRole.Primary, IsSubordinate: false));
        inlineSpans.Add(new(spIdx + 1, primChunk.Length, FontRole.Primary, IsSubordinate: true));
        if (suffix.Length > 0)
            inlineSpans.Add(new(spIdx + 1 + primChunk.Length, suffix.Length, FontRole.Primary, IsSubordinate: false));

        return new StructuredTextComposition(swappedInline, inlineSpans)
        {
            SwapRoleProminence = true,
            IsInlineSubordinate = true
        };
    }

    private static BilingualNamePair? ResolveItem(Item? item, ModConfig cfg)
    {
        if (item == null || _resolver == null || _catalog == null)
            return null;

        string liveLocale = _getLiveLocale?.Invoke() ?? "en";
        SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
        SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
        return _resolver.Resolve(item, primarySource, secondarySource, cfg.FallbackToVanillaEnglish, cfg.HideDuplicateNames);
    }

    private static void RegisterItemSubstitutions(
        Item item,
        ModConfig cfg,
        string? hoverText,
        string? extraTitle = null,
        string? extraHoverText = null)
    {
        BilingualNamePair? pair = ResolveItem(item, cfg);
        if (pair == null || string.IsNullOrWhiteSpace(pair.Secondary))
            return;

        string renderedPrimary = !string.IsNullOrWhiteSpace(pair.Primary) ? pair.Primary : item.DisplayName;
        StructuredTextComposition? displayComp = BuildCompactTitleSubstitution(renderedPrimary, pair.Secondary, cfg.HideDuplicateNames, cfg.SecondaryFirst);
        if (displayComp != null)
            BilingualRenderScope.RegisterScopedSubstitution(item.DisplayName, displayComp);

        if (!string.Equals(pair.Primary, item.DisplayName, StringComparison.Ordinal))
        {
            StructuredTextComposition? primaryComp = BuildCompactTitleSubstitution(pair.Primary, pair.Secondary, cfg.HideDuplicateNames, cfg.SecondaryFirst);
            if (primaryComp != null)
                BilingualRenderScope.RegisterScopedSubstitution(pair.Primary, primaryComp);
        }

        if (!string.IsNullOrWhiteSpace(extraTitle) && MatchesItemTitle(extraTitle, item.DisplayName))
        {
            StructuredTextComposition? extraComp = BuildHoverTextSubstitution(extraTitle, item.DisplayName, pair.Secondary, cfg.HideDuplicateNames, cfg.SecondaryFirst, renderedPrimary);
            if (extraComp != null)
                BilingualRenderScope.RegisterScopedSubstitution(extraTitle, extraComp);
        }

        if (!string.IsNullOrEmpty(hoverText))
        {
            StructuredTextComposition? hoverComp = BuildHoverTextSubstitution(hoverText, item.DisplayName, pair.Secondary, cfg.HideDuplicateNames, cfg.SecondaryFirst, renderedPrimary);
            if (hoverComp != null)
                BilingualRenderScope.RegisterScopedSubstitution(hoverText, hoverComp);
        }

        if (!string.IsNullOrEmpty(extraHoverText) && !string.Equals(extraHoverText, hoverText, StringComparison.Ordinal))
        {
            StructuredTextComposition? extraHoverComp = BuildHoverTextSubstitution(extraHoverText, item.DisplayName, pair.Secondary, cfg.HideDuplicateNames, cfg.SecondaryFirst, renderedPrimary);
            if (extraHoverComp != null)
                BilingualRenderScope.RegisterScopedSubstitution(extraHoverText, extraHoverComp);
        }
    }

    private static void RecordContainerHoverItem(
        IClickableMenu menu,
        Item? directHoveredItem,
        InventoryMenu? itemsToGrabMenu,
        int x,
        int y)
    {
        if (directHoveredItem != null)
        {
            TrackedHoveredItems.AddOrUpdate(menu, directHoveredItem);
            return;
        }

        Item? containerItem = FindHoveredItemInInventoryMenu(itemsToGrabMenu, x, y);
        if (containerItem != null)
            TrackedHoveredItems.AddOrUpdate(menu, containerItem);
        else
            TrackedHoveredItems.Remove(menu);
    }

    private static Item? FindHoveredItemInInventoryMenu(InventoryMenu? inventoryMenu, int x, int y)
    {
        if (inventoryMenu == null || inventoryMenu.inventory == null || inventoryMenu.actualInventory == null)
            return null;

        foreach (ClickableComponent component in inventoryMenu.inventory)
        {
            if (component == null || !component.containsPoint(x, y))
                continue;

            if (!int.TryParse(component.name, out int slotNumber))
                continue;

            if (slotNumber >= 0 && slotNumber < inventoryMenu.actualInventory.Count)
            {
                Item? candidate = inventoryMenu.actualInventory[slotNumber];
                if (candidate != null && (inventoryMenu.highlightMethod == null || inventoryMenu.highlightMethod(candidate)))
                    return candidate;
            }
        }

        return null;
    }

    private static bool MatchesItemTitle(string? text, string? itemDisplayName)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(itemDisplayName))
            return false;

        string trimmedItem = itemDisplayName.Trim();
        return text.IndexOf(trimmedItem, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static IDisposable? BeginContainerDrawScope(
        IClickableMenu menu,
        Item? directHoveredItem,
        InventoryMenu? itemsToGrabMenu,
        string? hoverText)
    {
        try
        {
            if (_isEnabled == null || !_isEnabled() || _resolver == null || _catalog == null)
                return null;

            ModConfig? cfg = _getConfig?.Invoke();
            if (cfg == null)
                return null;

            Item? item = directHoveredItem ?? FindHoveredItemInInventoryMenu(itemsToGrabMenu, Game1.getMouseX(), Game1.getMouseY());
            if (item == null && TrackedHoveredItems.TryGetValue(menu, out Item? stored) &&
                (MatchesItemTitle(itemsToGrabMenu?.descriptionTitle, stored.DisplayName) ||
                 MatchesItemTitle(itemsToGrabMenu?.hoverText, stored.DisplayName) ||
                 MatchesItemTitle(hoverText, stored.DisplayName)))
            {
                item = stored;
            }

            if (item == null)
                return null;

            IDisposable scope = BilingualRenderScope.Begin();
            try
            {
                RegisterItemSubstitutions(
                    item,
                    cfg,
                    hoverText,
                    itemsToGrabMenu?.descriptionTitle,
                    itemsToGrabMenu?.hoverText);
                return scope;
            }
            catch
            {
                scope.Dispose();
                throw;
            }
        }
        catch (Exception ex)
        {
            WarnOnce($"PipelineB container draw error: {ex.Message}");
            return null;
        }
    }

    private static AccessTools.FieldRef<MuseumMenu, bool>? TryCreateHoldingMuseumPieceRef()
    {
        try
        {
            return AccessTools.FieldRefAccess<MuseumMenu, bool>("holdingMuseumPiece");
        }
        catch
        {
            return null;
        }
    }

    private static bool CannotVerifyOrHoldingMuseumPiece(MuseumMenu menu) =>
        HoldingMuseumPieceRef == null || HoldingMuseumPieceRef(menu);

    private static void WarnOnce(string message)
    {
        if (_loggedError)
            return;
        _loggedError = true;
        _warnOnce?.Invoke(message);
    }

    internal static bool TryConsumeDescriptionOnlyTitle(string? hoverText, out StructuredTextComposition? titleComp)
    {
        titleComp = null;
        if (_activeDescriptionOnlyHover is not { } pending || string.IsNullOrEmpty(hoverText))
            return false;

        if (!string.Equals(hoverText, pending.ExpectedHoverText, StringComparison.Ordinal))
            return false;

        titleComp = pending.TitleComp;
        _activeDescriptionOnlyHover = null;
        return true;
    }

    internal static void SetDescriptionOnlyTitleForTest(string expectedHoverText, StructuredTextComposition titleComp) =>
        _activeDescriptionOnlyHover = (expectedHoverText, titleComp);

    internal static void ClearDescriptionOnlyTitle() => _activeDescriptionOnlyHover = null;

    private static StructuredTextComposition? BuildDescriptionOnlyTitle(Item item, ModConfig cfg)
    {
        BilingualNamePair? pair = ResolveItem(item, cfg);
        if (pair == null || string.IsNullOrWhiteSpace(pair.Secondary))
            return null;

        float maxTitleW = TooltipPatch.ComputeMaxTooltipTitleWidth(null);
        string? overridePrimary = !string.IsNullOrWhiteSpace(pair.Primary) &&
            !ItemNameResolver.AreEquivalentNames(pair.Primary, item.DisplayName)
            ? pair.Primary
            : null;
        return TooltipPatch.BuildTooltipComposition(
            item.DisplayName,
            pair.Secondary,
            cfg.SecondaryFirst,
            cfg.HideDuplicateNames,
            overridePrimaryName: overridePrimary,
            localizedRecipeSuffix: null,
            maxTitleWidth: maxTitleW);
    }

    public static class MuseumMenuDrawPatch
    {
        public static void Prefix(MuseumMenu __instance, out IDisposable? __state)
        {
            __state = null;
            _activeDescriptionOnlyHover = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() ||
                    _resolver == null || _catalog == null)
                {
                    return;
                }

                if (CannotVerifyOrHoldingMuseumPiece(__instance) || __instance.hoveredItem == null || string.IsNullOrEmpty(__instance.hoverText))
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null)
                    return;

                __state = BilingualRenderScope.Begin();
                RegisterItemSubstitutions(__instance.hoveredItem, cfg, __instance.hoverText);

                if (string.Equals(__instance.hoverText, __instance.hoveredItem.getDescription(), StringComparison.Ordinal))
                {
                    StructuredTextComposition? titleComp = BuildDescriptionOnlyTitle(__instance.hoveredItem, cfg);
                    if (titleComp != null)
                        _activeDescriptionOnlyHover = (__instance.hoverText, titleComp);
                }
            }
            catch (Exception ex)
            {
                _activeDescriptionOnlyHover = null;
                __state?.Dispose();
                __state = null;
                WarnOnce($"PipelineB MuseumMenu.draw error: {ex.Message}");
            }
        }

        public static void Postfix(IDisposable? __state)
        {
            _activeDescriptionOnlyHover = null;
            __state?.Dispose();
        }

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            _activeDescriptionOnlyHover = null;
            __state?.Dispose();
            return __exception;
        }
    }

    public static class StorageContainerHoverPatch
    {
        public static void Postfix(StorageContainer __instance, int x, int y)
        {
            if (__instance == null)
                return;

            try
            {
                RecordContainerHoverItem(__instance, __instance.hoveredItem, __instance.ItemsToGrabMenu, x, y);
            }
            catch (Exception ex)
            {
                WarnOnce($"PipelineB StorageContainer.performHoverAction error: {ex.Message}");
            }
        }
    }

    public static class StorageContainerDrawPatch
    {
        public static void Prefix(StorageContainer __instance, out IDisposable? __state)
        {
            __state = __instance == null
                ? null
                : BeginContainerDrawScope(__instance, __instance.hoveredItem, __instance.ItemsToGrabMenu, __instance.hoverText);
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    public static class QuestContainerHoverPatch
    {
        public static void Postfix(QuestContainerMenu __instance, int x, int y)
        {
            if (__instance == null)
                return;

            try
            {
                RecordContainerHoverItem(__instance, __instance.hoveredItem, __instance.ItemsToGrabMenu, x, y);
            }
            catch (Exception ex)
            {
                WarnOnce($"PipelineB QuestContainerMenu.performHoverAction error: {ex.Message}");
            }
        }
    }

    public static class QuestContainerDrawPatch
    {
        public static void Prefix(QuestContainerMenu __instance, out IDisposable? __state)
        {
            __state = __instance == null
                ? null
                : BeginContainerDrawScope(__instance, __instance.hoveredItem, __instance.ItemsToGrabMenu, __instance.hoverText);
        }

        public static void Postfix(IDisposable? __state) => __state?.Dispose();

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            __state?.Dispose();
            return __exception;
        }
    }

    public static class GeodeMenuDrawPatch
    {
        public static void Prefix(GeodeMenu __instance, out IDisposable? __state)
        {
            __state = null;
            _activeDescriptionOnlyHover = null;
            try
            {
                if (__instance == null || _isEnabled == null || !_isEnabled() ||
                    _resolver == null || _catalog == null)
                {
                    return;
                }

                Item? hovered = __instance.hoveredItem;
                Item? treasure = __instance.delayBeforeShowArtifactTimer <= 0f ? __instance.geodeTreasure : null;
                if (hovered == null && treasure == null)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null)
                    return;

                __state = BilingualRenderScope.Begin();
                if (treasure != null)
                    RegisterItemSubstitutions(treasure, cfg, hovered == null ? __instance.hoverText : null);
                if (hovered != null && !ReferenceEquals(hovered, treasure))
                    RegisterItemSubstitutions(hovered, cfg, __instance.hoverText);

                Item targetItem = hovered ?? treasure!;
                if (!string.IsNullOrEmpty(__instance.hoverText) &&
                    string.Equals(__instance.hoverText, targetItem.getDescription(), StringComparison.Ordinal))
                {
                    StructuredTextComposition? titleComp = BuildDescriptionOnlyTitle(targetItem, cfg);
                    if (titleComp != null)
                        _activeDescriptionOnlyHover = (__instance.hoverText, titleComp);
                }
            }
            catch (Exception ex)
            {
                _activeDescriptionOnlyHover = null;
                __state?.Dispose();
                __state = null;
                WarnOnce($"PipelineB GeodeMenu.draw error: {ex.Message}");
            }
        }

        public static void Postfix(IDisposable? __state)
        {
            _activeDescriptionOnlyHover = null;
            __state?.Dispose();
        }

        public static Exception? Finalizer(IDisposable? __state, Exception? __exception)
        {
            _activeDescriptionOnlyHover = null;
            __state?.Dispose();
            return __exception;
        }
    }
}
