using System.Runtime.CompilerServices;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Locations;
using StardewValley.Menus;

namespace BilingualItems.Patches;

/// <summary>
/// Hooks for MuseumMenu, StorageContainer, QuestContainerMenu, GeodeMenu,
/// and the LibraryMuseum shelf plaque DialogueBox/SpriteText rendering path.
/// </summary>
public static class MuseumGeodeStoragePatch
{
    public readonly record struct PlaqueSplitResult(
        string FirstLine,
        string VisibleHeader,
        string RemainingText,
        int RemainingCharacterPosition);

    public sealed record PlaqueBinding(string VanillaHeader, StructuredTextComposition Composition);

    private static readonly ConditionalWeakTable<IClickableMenu, Item> TrackedHoveredItems = new();
    private static readonly ConditionalWeakTable<DialogueBox, PlaqueBinding> PlaqueDialogues = new();
    private static readonly char[] PlaqueSeparators = { '\r', '\n', '^' };

    private static readonly AccessTools.FieldRef<MuseumMenu, bool>? HoldingMuseumPieceRef =
        TryCreateHoldingMuseumPieceRef();

    internal static bool IsHoldingMuseumPieceFieldBound => HoldingMuseumPieceRef != null;

    [ThreadStatic]
    private static PlaqueBinding? _activePlaque;

    [ThreadStatic]
    private static (string ExpectedHoverText, StructuredTextComposition TitleComp)? _activeDescriptionOnlyHover;

    private static IItemNameResolver? _resolver;
    private static ISourceCatalog? _catalog;
    private static Func<ModConfig>? _getConfig;
    private static Func<string>? _getLiveLocale;
    private static Func<bool>? _isMuseumContainersEnabled;
    private static Func<bool>? _isMuseumPlaqueEnabled;
    private static Action<string>? _warnOnce;
    private static bool _loggedError;

    internal static PlaqueBinding? ActivePlaque
    {
        get => _activePlaque;
        set => _activePlaque = value;
    }

    public static void Configure(
        IItemNameResolver resolver,
        ISourceCatalog catalog,
        Func<ModConfig> getConfig,
        Func<string> getLiveLocale,
        Func<bool> isMuseumContainersEnabled,
        Func<bool> isMuseumPlaqueEnabled,
        Action<string>? warnOnce = null)
    {
        _resolver = resolver;
        _catalog = catalog;
        _getConfig = getConfig;
        _getLiveLocale = getLiveLocale;
        _isMuseumContainersEnabled = isMuseumContainersEnabled;
        _isMuseumPlaqueEnabled = isMuseumPlaqueEnabled;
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
            typeof(GeodeMenuDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("LibraryMuseum.checkAction", typeof(LibraryMuseum), nameof(LibraryMuseum.checkAction),
            new[] { typeof(xTile.Dimensions.Location), typeof(xTile.Dimensions.Rectangle), typeof(Farmer) },
            typeof(LibraryMuseumCheckActionPatch), HasPrefix: false, HasPostfix: true, HasFinalizer: false),

        new("DialogueBox.draw", typeof(DialogueBox), nameof(DialogueBox.draw),
            new[] { typeof(SpriteBatch) },
            typeof(DialogueBoxDrawPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),

        new("SpriteText.drawString", typeof(SpriteText), nameof(SpriteText.drawString),
            new[]
            {
                typeof(SpriteBatch), typeof(string), typeof(int), typeof(int), typeof(int),
                typeof(int), typeof(int), typeof(float), typeof(float), typeof(bool),
                typeof(int), typeof(string), typeof(Color?), typeof(SpriteText.ScrollTextAlignment)
            },
            typeof(SpriteTextDrawStringPatch), HasPrefix: true, HasPostfix: false, HasFinalizer: false)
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

    public static StructuredTextComposition? BuildMuseumPlaqueComposition(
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

        const string lead = " - ";
        const string mid = " - ";
        const string trailing = " - ";

        if (!secondaryFirst)
        {
            string prefix = lead + trimmedPrimary + mid;
            string fullText = prefix + trimmedSecondary + trailing;
            var spans = new RoleSpan[]
            {
                new(0, prefix.Length, FontRole.Primary),
                new(prefix.Length, trimmedSecondary.Length, FontRole.Secondary),
                new(prefix.Length + trimmedSecondary.Length, trailing.Length, FontRole.Primary)
            };
            return new StructuredTextComposition(fullText, spans)
            {
                IsInlineSubordinate = true
            };
        }

        string swappedFull = string.Concat(lead, trimmedSecondary, mid, trimmedPrimary, trailing);
        int secStart = lead.Length;
        int midStart = secStart + trimmedSecondary.Length;
        int primStart = midStart + mid.Length;
        int trailStart = primStart + trimmedPrimary.Length;
        var swappedSpans = new RoleSpan[]
        {
            new(0, lead.Length, FontRole.Primary, IsSubordinate: false),
            new(secStart, trimmedSecondary.Length, FontRole.Secondary, IsSubordinate: false),
            new(midStart, mid.Length, FontRole.Primary, IsSubordinate: false),
            new(primStart, trimmedPrimary.Length, FontRole.Primary, IsSubordinate: true),
            new(trailStart, trailing.Length, FontRole.Primary, IsSubordinate: false)
        };
        return new StructuredTextComposition(swappedFull, swappedSpans)
        {
            SwapRoleProminence = true,
            IsInlineSubordinate = true
        };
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

    public static StructuredTextComposition? SlicePlaqueComposition(StructuredTextComposition? composition, int visibleLength)
    {
        if (composition == null || visibleLength <= 0 || string.IsNullOrEmpty(composition.FullText))
            return null;

        if (visibleLength >= composition.FullText.Length)
            return composition;

        int safeLength = TextLayoutWrapHelper.SnapLengthToGraphemeBoundary(composition.FullText, visibleLength);
        if (safeLength <= 0)
            return null;
        if (safeLength >= composition.FullText.Length)
            return composition;

        string sliced = composition.FullText[..safeLength];
        var spans = new List<RoleSpan>(composition.Spans.Count);
        for (int i = 0; i < composition.Spans.Count; i++)
        {
            RoleSpan span = composition.Spans[i];
            if (span.Start >= safeLength)
                break;

            int clippedLen = Math.Min(span.Length, safeLength - span.Start);
            if (clippedLen > 0)
                spans.Add(new RoleSpan(span.Start, clippedLen, span.Role, span.IsSubordinate));
        }

        return new StructuredTextComposition(sliced, spans)
        {
            DrawOffsetY = composition.DrawOffsetY,
            ExtraBottomPadding = composition.ExtraBottomPadding,
            InterLinePadOverride = composition.InterLinePadOverride,
            PrimaryScaleFactor = composition.PrimaryScaleFactor,
            SecondaryScaleFactor = composition.SecondaryScaleFactor,
            SwapRoleProminence = composition.SwapRoleProminence,
            UseTightOpticalStack = composition.UseTightOpticalStack,
            IsInlineSubordinate = composition.IsInlineSubordinate,
            MaxSubordinateScaleMultiplier = composition.MaxSubordinateScaleMultiplier
        };
    }

    public static bool SplitPlaqueText(
        string? text,
        string? expectedHeader,
        int characterPosition,
        out PlaqueSplitResult result)
    {
        result = default;
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(expectedHeader))
            return false;

        if (!TryMatchWrappedHeaderLength(text, expectedHeader, out int headerEnd))
            return false;

        int sepIndex = text.IndexOfAny(PlaqueSeparators, headerEnd);
        if (sepIndex < 0)
        {
            int visLen = Math.Clamp(characterPosition, 0, text.Length);
            result = new PlaqueSplitResult(text, text[..visLen], string.Empty, 0);
            return true;
        }

        string firstLine = text[..sepIndex];
        int newlineLen = 1;
        if (text[sepIndex] == '\r' && sepIndex + 1 < text.Length && text[sepIndex + 1] == '\n')
            newlineLen = 2;

        // If a newline is immediately followed by Stardew's '^' line break marker, consume it as part of the header break.
        if (text[sepIndex] != '^' && sepIndex + newlineLen < text.Length && text[sepIndex + newlineLen] == '^')
            newlineLen++;

        int bodyStart = sepIndex + newlineLen;
        int visibleHeaderLen = Math.Clamp(characterPosition, 0, firstLine.Length);
        string visibleHeader = firstLine[..visibleHeaderLen];

        bool hasRemaining = characterPosition > bodyStart && bodyStart < text.Length;
        string remainingText = hasRemaining ? text[bodyStart..] : string.Empty;
        int remainingCharPos = hasRemaining ? characterPosition - bodyStart : 0;

        result = new PlaqueSplitResult(firstLine, visibleHeader, remainingText, remainingCharPos);
        return true;
    }

    private static bool TryMatchWrappedHeaderLength(string text, string expectedHeader, out int consumedLength)
    {
        consumedLength = 0;
        if (text.StartsWith(expectedHeader, StringComparison.Ordinal))
        {
            consumedLength = expectedHeader.Length;
            return true;
        }

        int ti = 0;
        int ei = 0;

        // Game1.parseText strips leading spaces or inserts leading CR/LF when dialogueWidth == 0.
        while (ti < text.Length && text[ti] is ' ' or '\r' or '\n')
            ti++;
        while (ei < expectedHeader.Length && expectedHeader[ei] == ' ')
            ei++;

        while (ei < expectedHeader.Length && ti < text.Length)
        {
            if (text[ti] is '\r' or '\n')
            {
                while (ti < text.Length && text[ti] is '\r' or '\n')
                    ti++;
                if (expectedHeader[ei] == ' ')
                    ei++;
                continue;
            }

            if (text[ti] == expectedHeader[ei])
            {
                ti++;
                ei++;
            }
            else if (expectedHeader[ei] == ' ' && ei + 1 < expectedHeader.Length && text[ti] == expectedHeader[ei + 1])
            {
                // DialogueBox.getCurrentString strips Environment.NewLine after parseText wrapped on a space boundary.
                ei++;
            }
            else
            {
                break;
            }
        }

        // Allow optional trailing spaces before line breaks or end of header.
        if (ti >= text.Length || text[ti] is '\r' or '\n' or '^')
        {
            while (ei < expectedHeader.Length && expectedHeader[ei] == ' ')
                ei++;
        }

        if (ei != expectedHeader.Length)
            return false;

        consumedLength = ti;
        return true;
    }

    internal static StructuredTextComposition TrimLeadingSpace(StructuredTextComposition composition)
    {
        if (composition == null || string.IsNullOrEmpty(composition.FullText) || !composition.FullText.StartsWith(' '))
            return composition!;

        var adjustedSpans = new List<RoleSpan>(composition.Spans.Count);
        for (int i = 0; i < composition.Spans.Count; i++)
        {
            RoleSpan span = composition.Spans[i];
            if (span.Start == 0)
            {
                if (span.Length > 1)
                    adjustedSpans.Add(new RoleSpan(0, span.Length - 1, span.Role, span.IsSubordinate));
            }
            else
            {
                adjustedSpans.Add(new RoleSpan(span.Start - 1, span.Length, span.Role, span.IsSubordinate));
            }
        }

        return new StructuredTextComposition(composition.FullText[1..], adjustedSpans)
        {
            DrawOffsetY = composition.DrawOffsetY,
            ExtraBottomPadding = composition.ExtraBottomPadding,
            InterLinePadOverride = composition.InterLinePadOverride,
            PrimaryScaleFactor = composition.PrimaryScaleFactor,
            SecondaryScaleFactor = composition.SecondaryScaleFactor,
            SwapRoleProminence = composition.SwapRoleProminence,
            UseTightOpticalStack = composition.UseTightOpticalStack,
            IsInlineSubordinate = composition.IsInlineSubordinate,
            MaxSubordinateScaleMultiplier = composition.MaxSubordinateScaleMultiplier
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
            if (_isMuseumContainersEnabled == null || !_isMuseumContainersEnabled() || _resolver == null || _catalog == null)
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
                if (__instance == null || _isMuseumContainersEnabled == null || !_isMuseumContainersEnabled() ||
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
                if (__instance == null || _isMuseumContainersEnabled == null || !_isMuseumContainersEnabled() ||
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

    public static class LibraryMuseumCheckActionPatch
    {
        public static void Postfix(
            LibraryMuseum __instance,
            xTile.Dimensions.Location tileLocation,
            bool __result)
        {
            try
            {
                if (!__result || __instance == null || _isMuseumPlaqueEnabled == null || !_isMuseumPlaqueEnabled() ||
                    _resolver == null || _catalog == null)
                {
                    return;
                }

                if (Game1.activeClickableMenu is not DialogueBox dialogueBox || dialogueBox.dialogues.Count == 0)
                    return;

                ModConfig? cfg = _getConfig?.Invoke();
                if (cfg == null)
                    return;

                if (!__instance.museumPieces.TryGetValue(new Vector2(tileLocation.X, tileLocation.Y), out string? itemId) &&
                    !__instance.museumPieces.TryGetValue(new Vector2(tileLocation.X, tileLocation.Y - 1), out itemId))
                {
                    return;
                }

                if (string.IsNullOrWhiteSpace(itemId))
                    return;

                string qualifiedId = itemId.StartsWith("(", StringComparison.Ordinal) ? itemId : "(O)" + itemId;
                ParsedItemData data = ItemRegistry.GetDataOrErrorItem(qualifiedId);
                if (data == null || data.IsErrorItem || string.IsNullOrWhiteSpace(data.DisplayName))
                    return;

                string vanillaHeader = " - " + data.DisplayName + " - ";
                if (!TryMatchWrappedHeaderLength(dialogueBox.dialogues[0], vanillaHeader, out _))
                    return;

                string liveLocale = _getLiveLocale?.Invoke() ?? "en";
                SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
                SourceId secondarySource = SourceId.Parse(cfg.SecondaryLanguage);
                string primaryPlaqueName = _resolver.ResolveById(data.QualifiedItemId, primarySource) ?? data.DisplayName;
                string? secondary = _resolver.ResolveById(data.QualifiedItemId, secondarySource);
                if (string.IsNullOrWhiteSpace(secondary) && cfg.FallbackToVanillaEnglish && !secondarySource.IsBaseOrEnglish)
                    secondary = _resolver.ResolveById(data.QualifiedItemId, SourceId.VanillaEnglish);

                StructuredTextComposition? comp = BuildMuseumPlaqueComposition(primaryPlaqueName, secondary, cfg.HideDuplicateNames, cfg.SecondaryFirst);
                if (comp == null)
                    return;

                float availableWidth = Math.Max(320f, dialogueBox.width - 36f);
                if (Game1.dialogueFont != null)
                {
                    float singleW = CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, comp, 12f).X;
                    if (singleW > availableWidth)
                        comp = CompositionLayout.WrapTwoRoleCompositionToWidth(
                            comp,
                            availableWidth,
                            c => CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, c, 12f));

                    int vanillaHeaderH = SpriteText.getHeightOfString(vanillaHeader.Trim(), Math.Max(320, dialogueBox.width - 20));
                    int bilingualHeaderH = Math.Max(Game1.dialogueFont.LineSpacing, (int)MathF.Ceiling(CompositionLayout.MeasureCompositionSize(Game1.dialogueFont, comp, 12f).Y) + 6);
                    int extraH = Math.Max(0, bilingualHeaderH - vanillaHeaderH);
                    if (extraH > 0)
                    {
                        dialogueBox.height += extraH;
                        dialogueBox.y = Math.Max(16, dialogueBox.y - extraH);
                    }
                }

                PlaqueDialogues.AddOrUpdate(dialogueBox, new PlaqueBinding(vanillaHeader, comp));
            }
            catch (Exception ex)
            {
                WarnOnce($"PipelineB LibraryMuseum.checkAction error: {ex.Message}");
            }
        }
    }

    public static class DialogueBoxDrawPatch
    {
        public static void Prefix(DialogueBox __instance, out PlaqueBinding? __state)
        {
            __state = _activePlaque;
            if (__instance != null && PlaqueDialogues.TryGetValue(__instance, out PlaqueBinding? binding))
                _activePlaque = binding;
            else
                _activePlaque = null;
        }

        public static void Postfix(PlaqueBinding? __state) => _activePlaque = __state;

        public static Exception? Finalizer(PlaqueBinding? __state, Exception? __exception)
        {
            _activePlaque = __state;
            return __exception;
        }
    }

    public static class SpriteTextDrawStringPatch
    {
        public static bool Prefix(
            SpriteBatch b,
            string s,
            int x,
            int y,
            int characterPosition,
            int width,
            int height,
            float alpha,
            float layerDepth,
            bool junimoText,
            int drawBGScroll,
            string placeHolderScrollWidthText,
            Color? color,
            SpriteText.ScrollTextAlignment scroll_text_alignment)
        {
            if (SpriteTextInterceptContext.TryIntercept(b, s, x, y, alpha, layerDepth, color))
                return false;

            PlaqueBinding? binding = _activePlaque;
            if (binding == null || string.IsNullOrEmpty(s))
                return true;

            if (!SplitPlaqueText(s, binding.VanillaHeader, characterPosition, out PlaqueSplitResult split))
                return true;

            if (characterPosition <= 0)
                return false;

            try
            {
                StructuredTextComposition bilingualComp = binding.Composition;
                if (!split.FirstLine.StartsWith(' ') && bilingualComp.FullText.StartsWith(' '))
                    bilingualComp = TrimLeadingSpace(bilingualComp);

                int reservedHeight = 40;
                int effectiveWidth = width > 0 ? width : 1180;

                if (Game1.dialogueFont != null && b != null)
                {
                    int vanillaHeaderHeight = SpriteText.getHeightOfString(split.FirstLine, effectiveWidth);
                    Vector2 compSize = CompositionLayout.MeasureCompositionSize(
                        Game1.dialogueFont,
                        bilingualComp,
                        12f);

                    float availableWidth = Math.Max(64f, effectiveWidth - 16f);
                    float fitScale = compSize.X > availableWidth
                        ? Math.Clamp(availableWidth / compSize.X, 0.70f, 1f)
                        : 1f;

                    reservedHeight = Math.Max(
                        Math.Max(Game1.dialogueFont.LineSpacing, vanillaHeaderHeight),
                        (int)MathF.Ceiling(compSize.Y * fitScale) + 6);

                    int visibleCount = characterPosition >= split.FirstLine.Length
                        ? bilingualComp.FullText.Length
                        : (int)Math.Ceiling(bilingualComp.FullText.Length * ((double)characterPosition / Math.Max(1, split.FirstLine.Length)));

                    StructuredTextComposition? visibleComp = SlicePlaqueComposition(bilingualComp, Math.Max(1, visibleCount));
                    if (visibleComp != null)
                    {
                        using (BilingualRenderScope.Begin())
                        {
                            BilingualRenderScope.RegisterScopedSubstitution(split.FirstLine, bilingualComp);
                            BilingualRenderScope.RegisterScopedSubstitution(visibleComp.FullText, visibleComp);

                            Vector2 headerPos = new(x, y);
                            SpriteTextInterceptContext.DrawSpriteFontWithSpriteTextStyle(
                                b,
                                Game1.dialogueFont,
                                visibleComp.FullText,
                                headerPos,
                                color,
                                alpha,
                                fitScale,
                                layerDepth);
                        }
                    }
                }

                if (!string.IsNullOrEmpty(split.RemainingText) && split.RemainingCharacterPosition > 0)
                {
                    PlaqueBinding? prev = _activePlaque;
                    _activePlaque = null;
                    try
                    {
                        int remainingHeight = height == 999999 || height <= 0
                            ? height
                            : Math.Max(1, height - reservedHeight);

                        SpriteText.drawString(
                            b,
                            split.RemainingText,
                            x,
                            y + reservedHeight,
                            split.RemainingCharacterPosition,
                            width,
                            remainingHeight,
                            alpha,
                            layerDepth,
                            junimoText,
                            drawBGScroll,
                            placeHolderScrollWidthText,
                            color,
                            scroll_text_alignment);
                    }
                    finally
                    {
                        _activePlaque = prev;
                    }
                }

                return false;
            }
            catch (Exception ex)
            {
                WarnOnce($"PipelineB SpriteText.drawString plaque error: {ex.Message}");
                return true;
            }
        }
    }
}
