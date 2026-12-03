using System.Reflection;
using BilingualItems.Core.Fonts;
using BilingualItems.Patches;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.Locations;
using StardewValley.Menus;
using Xunit;

namespace BilingualItems.Tests.Patches;

[Collection(BilingualStaticStateCollection.Name)]
public sealed class PipelineB_MuseumGeodeStorageTests
{
    [Fact]
    public void PatchSignatureValidator_MatchesAllPipelineBStardew1615Signatures()
    {
        IReadOnlyList<PatchTargetDescriptor> descriptors = PipelineB_MuseumGeodeStoragePatch.BuildDescriptors();
        Assert.Equal(9, descriptors.Count);

        foreach (PatchTargetDescriptor desc in descriptors)
        {
            bool valid = PatchSignatureValidator.TryValidateTarget(desc, out MethodInfo? method, out string? error);
            Assert.True(valid, error ?? $"Failed to resolve {desc.Name}");
            Assert.NotNull(method);
        }

        FieldInfo? holdingField = typeof(MuseumMenu).GetField(
            "holdingMuseumPiece",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(holdingField);
        Assert.Equal(typeof(bool), holdingField!.FieldType);
    }

    [Fact]
    public void SpriteTextDrawString_Exact14ParameterSignatureMatches()
    {
        MethodInfo? drawString = typeof(SpriteText).GetMethod(
            nameof(SpriteText.drawString),
            BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly,
            binder: null,
            types: new[]
            {
                typeof(SpriteBatch), typeof(string), typeof(int), typeof(int), typeof(int),
                typeof(int), typeof(int), typeof(float), typeof(float), typeof(bool),
                typeof(int), typeof(string), typeof(Color?), typeof(SpriteText.ScrollTextAlignment)
            },
            modifiers: null);

        Assert.NotNull(drawString);
        Assert.Equal(14, drawString!.GetParameters().Length);

        MethodInfo? prefix = typeof(PipelineB_MuseumGeodeStoragePatch.SpriteTextDrawStringPatch)
            .GetMethod("Prefix", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(prefix);
        Assert.Equal(14, prefix!.GetParameters().Length);
    }

    [Fact]
    public void LibraryMuseumCheckAction_SignatureMatchesXTileTypes()
    {
        MethodInfo? checkAction = typeof(LibraryMuseum).GetMethod(
            nameof(LibraryMuseum.checkAction),
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly,
            binder: null,
            types: new[]
            {
                typeof(xTile.Dimensions.Location),
                typeof(xTile.Dimensions.Rectangle),
                typeof(Farmer)
            },
            modifiers: null);

        Assert.NotNull(checkAction);
        Assert.Equal(typeof(bool), checkAction!.ReturnType);
    }

    [Fact]
    public void BuildMuseumPlaqueComposition_FormatsAndAssignsExactRoleSpans()
    {
        StructuredTextComposition? comp = PipelineB_MuseumGeodeStoragePatch.BuildMuseumPlaqueComposition(
            " Ancient Seed ",
            " Hạt giống cổ đại ",
            hideDuplicates: true);

        Assert.NotNull(comp);
        const string expected = " - Ancient Seed - Hạt giống cổ đại - ";
        Assert.Equal(expected, comp!.FullText);
        Assert.Equal(3, comp.Spans.Count);

        const string primaryPrefix = " - Ancient Seed - ";
        const string secondary = "Hạt giống cổ đại";
        const string trailing = " - ";

        Assert.Equal(new RoleSpan(0, primaryPrefix.Length, FontRole.Primary), comp.Spans[0]);
        Assert.Equal(new RoleSpan(primaryPrefix.Length, secondary.Length, FontRole.Secondary), comp.Spans[1]);
        Assert.Equal(new RoleSpan(primaryPrefix.Length + secondary.Length, trailing.Length, FontRole.Primary), comp.Spans[2]);

        Assert.Equal(FontRole.Primary, comp.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(primaryPrefix.Length - 1));
        Assert.Equal(FontRole.Secondary, comp.GetRoleAt(primaryPrefix.Length));
        Assert.Equal(FontRole.Secondary, comp.GetRoleAt(primaryPrefix.Length + secondary.Length - 1));
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(primaryPrefix.Length + secondary.Length));
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(expected.Length - 1));

        StructuredTextComposition? swapped = PipelineB_MuseumGeodeStoragePatch.BuildMuseumPlaqueComposition(
            "Ancient Seed", "Hạt giống cổ đại", hideDuplicates: true, secondaryFirst: true);
        Assert.NotNull(swapped);
        Assert.Equal(" - Hạt giống cổ đại - Ancient Seed - ", swapped!.FullText);
        Assert.True(swapped.SwapRoleProminence);
        Assert.Equal((FontRole.Secondary, false), swapped.GetSpanAt(3));
        Assert.Equal((FontRole.Primary, true), swapped.GetSpanAt(" - Hạt giống cổ đại - ".Length));
    }

    [Fact]
    public void BuildMuseumPlaqueComposition_SuppressesEmptyAndDuplicates()
    {
        Assert.Null(PipelineB_MuseumGeodeStoragePatch.BuildMuseumPlaqueComposition("", "Hạt giống cổ đại", hideDuplicates: true));
        Assert.Null(PipelineB_MuseumGeodeStoragePatch.BuildMuseumPlaqueComposition("Ancient Seed", null, hideDuplicates: true));
        Assert.Null(PipelineB_MuseumGeodeStoragePatch.BuildMuseumPlaqueComposition("Ancient Seed", "   ", hideDuplicates: true));
        Assert.Null(PipelineB_MuseumGeodeStoragePatch.BuildMuseumPlaqueComposition("Ancient Seed", "ancient seed", hideDuplicates: true));

        StructuredTextComposition? kept = PipelineB_MuseumGeodeStoragePatch.BuildMuseumPlaqueComposition(
            "Ancient Seed", "ancient seed", hideDuplicates: false);
        Assert.NotNull(kept);
        Assert.Equal(" - Ancient Seed - ancient seed - ", kept!.FullText);
    }

    [Fact]
    public void BuildCompactTitleSubstitution_CreatesVerticalSpanAndSuppressesDuplicates()
    {
        StructuredTextComposition? comp = PipelineB_MuseumGeodeStoragePatch.BuildCompactTitleSubstitution(
            " Omni Geode ", " Địa tinh cầu ", hideDuplicates: true);

        Assert.NotNull(comp);
        Assert.Equal("Omni Geode\nĐịa tinh cầu", comp!.FullText);
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, comp.GetRoleAt("Omni Geode".Length - 1));
        Assert.Equal(FontRole.Secondary, comp.GetRoleAt("Omni Geode\n".Length));
        Assert.Equal(FontRole.Secondary, comp.GetRoleAt(comp.FullText.Length - 1));

        StructuredTextComposition? swapped = PipelineB_MuseumGeodeStoragePatch.BuildCompactTitleSubstitution(
            "Omni Geode", "Địa tinh cầu", hideDuplicates: true, secondaryFirst: true);
        Assert.NotNull(swapped);
        Assert.Equal("Địa tinh cầu\nOmni Geode", swapped!.FullText);
        Assert.Equal(FontRole.Secondary, swapped.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, swapped.GetRoleAt("Địa tinh cầu\n".Length));

        Assert.Null(PipelineB_MuseumGeodeStoragePatch.BuildCompactTitleSubstitution("Quartz", "quartz", hideDuplicates: true));
        Assert.Null(PipelineB_MuseumGeodeStoragePatch.BuildCompactTitleSubstitution("Quartz", "", hideDuplicates: false));
        Assert.Null(PipelineB_MuseumGeodeStoragePatch.BuildCompactTitleSubstitution(" ", "Thạch anh", hideDuplicates: false));

        StructuredTextComposition? dupKept = PipelineB_MuseumGeodeStoragePatch.BuildCompactTitleSubstitution(
            "Quartz", "Quartz", hideDuplicates: false);
        Assert.NotNull(dupKept);
        Assert.Equal("Quartz\nQuartz", dupKept!.FullText);
    }

    [Fact]
    public void BuildHoverTextSubstitution_HandlesSingleLineMultiLineVerticalAndInlineHoverText()
    {
        StructuredTextComposition? singleExact = PipelineB_MuseumGeodeStoragePatch.BuildHoverTextSubstitution(
            "Dwarf Scroll I", "Dwarf Scroll I", "Cuộn giấy Người Lùn I", hideDuplicates: true);
        Assert.NotNull(singleExact);
        Assert.Equal("Dwarf Scroll I\nCuộn giấy Người Lùn I", singleExact!.FullText);
        Assert.Equal(FontRole.Primary, singleExact.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, singleExact.GetRoleAt("Dwarf Scroll I\n".Length));

        StructuredTextComposition? singleSwapped = PipelineB_MuseumGeodeStoragePatch.BuildHoverTextSubstitution(
            "Dwarf Scroll I", "Dwarf Scroll I", "Cuộn giấy Người Lùn I", hideDuplicates: true, secondaryFirst: true);
        Assert.NotNull(singleSwapped);
        Assert.Equal("Cuộn giấy Người Lùn I\nDwarf Scroll I", singleSwapped!.FullText);
        Assert.Equal(FontRole.Secondary, singleSwapped.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, singleSwapped.GetRoleAt("Cuộn giấy Người Lùn I\n".Length));

        StructuredTextComposition? multiLine = PipelineB_MuseumGeodeStoragePatch.BuildHoverTextSubstitution(
            "Dwarf Scroll I\nA yellowed scroll.", "Dwarf Scroll I", "Cuộn giấy Người Lùn I", hideDuplicates: true);
        Assert.NotNull(multiLine);
        Assert.Equal("Dwarf Scroll I\nCuộn giấy Người Lùn I\nA yellowed scroll.", multiLine!.FullText);
        Assert.Equal(FontRole.Primary, multiLine.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, multiLine.GetRoleAt("Dwarf Scroll I\n".Length));
        Assert.Equal(FontRole.Primary, multiLine.GetRoleAt(multiLine.FullText.Length - 1));

        // Embedded inline item name keeps horizontal parens and respects SecondaryFirst role swap
        StructuredTextComposition? embedded = PipelineB_MuseumGeodeStoragePatch.BuildHoverTextSubstitution(
            "Donate Dwarf Scroll I now", "Dwarf Scroll I", "Cuộn giấy Người Lùn I", hideDuplicates: true);
        Assert.NotNull(embedded);
        Assert.Equal("Donate Dwarf Scroll I (Cuộn giấy Người Lùn I) now", embedded!.FullText);
        Assert.Equal(FontRole.Secondary, embedded.GetRoleAt("Donate Dwarf Scroll I ".Length));

        StructuredTextComposition? embeddedSwapped = PipelineB_MuseumGeodeStoragePatch.BuildHoverTextSubstitution(
            "Donate Dwarf Scroll I now", "Dwarf Scroll I", "Cuộn giấy Người Lùn I", hideDuplicates: true, secondaryFirst: true);
        Assert.NotNull(embeddedSwapped);
        Assert.Equal("Donate Cuộn giấy Người Lùn I (Dwarf Scroll I) now", embeddedSwapped!.FullText);
        Assert.True(embeddedSwapped.SwapRoleProminence);
        Assert.Equal((FontRole.Secondary, false), embeddedSwapped.GetSpanAt("Donate ".Length));
        Assert.Equal((FontRole.Primary, true), embeddedSwapped.GetSpanAt("Donate Cuộn giấy Người Lùn I ".Length));

        // Multi-line description without item title should not be rewritten blindly
        Assert.Null(PipelineB_MuseumGeodeStoragePatch.BuildHoverTextSubstitution(
            "Line 1 description.\nLine 2 description.", "Dwarf Scroll I", "Cuộn giấy Người Lùn I", hideDuplicates: true));

        // Unmatched single-line UI text (e.g. TrashCan sale text) must NOT be rewritten blindly
        Assert.Null(PipelineB_MuseumGeodeStoragePatch.BuildHoverTextSubstitution(
            "Trash Can Sale: 15g", "Dwarf Scroll I", "Cuộn giấy Người Lùn I", hideDuplicates: true));

        // Duplicate suppression
        Assert.Null(PipelineB_MuseumGeodeStoragePatch.BuildHoverTextSubstitution(
            "Dwarf Scroll I", "Dwarf Scroll I", "dwarf scroll i", hideDuplicates: true));
    }

    [Fact]
    public void SlicePlaqueComposition_ClipsRoleSpansAcrossBoundaries()
    {
        StructuredTextComposition? full = PipelineB_MuseumGeodeStoragePatch.BuildMuseumPlaqueComposition(
            "Ruby", "Hồng ngọc", hideDuplicates: true);
        Assert.NotNull(full);
        // " - Ruby - Hồng ngọc - "
        //  0..9:  " - Ruby - " (Primary, len 10)
        // 10..18: "Hồng ngọc"  (Secondary, len 9)
        // 19..21: " - "        (Primary, len 3)

        Assert.Null(PipelineB_MuseumGeodeStoragePatch.SlicePlaqueComposition(full, 0));

        StructuredTextComposition? primaryOnly = PipelineB_MuseumGeodeStoragePatch.SlicePlaqueComposition(full, 5);
        Assert.NotNull(primaryOnly);
        Assert.Equal(" - Ru", primaryOnly!.FullText);
        Assert.Single(primaryOnly.Spans);
        Assert.Equal(new RoleSpan(0, 5, FontRole.Primary), primaryOnly.Spans[0]);

        StructuredTextComposition? intoSecondary = PipelineB_MuseumGeodeStoragePatch.SlicePlaqueComposition(full, 14);
        Assert.NotNull(intoSecondary);
        Assert.Equal(" - Ruby - Hồng", intoSecondary!.FullText);
        Assert.Equal(2, intoSecondary.Spans.Count);
        Assert.Equal(new RoleSpan(0, 10, FontRole.Primary), intoSecondary.Spans[0]);
        Assert.Equal(new RoleSpan(10, 4, FontRole.Secondary), intoSecondary.Spans[1]);

        StructuredTextComposition? fullResult = PipelineB_MuseumGeodeStoragePatch.SlicePlaqueComposition(full, 999);
        Assert.Same(full, fullResult);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("^")]
    public void SplitPlaqueText_SplitsNewlineAndCaretAndTracksCharacterPosition(string separator)
    {
        StructuredTextComposition? plaque = PipelineB_MuseumGeodeStoragePatch.BuildMuseumPlaqueComposition(
            "Ruby", "Hồng ngọc", hideDuplicates: true);
        Assert.NotNull(plaque);

        string header = plaque!.FullText;
        string body = "A precious stone.";
        string fullInput = header + separator + body;

        // Typing inside header
        Assert.True(PipelineB_MuseumGeodeStoragePatch.SplitPlaqueText(fullInput, header, 8, out var midHeader));
        Assert.Equal(header, midHeader.FirstLine);
        Assert.Equal(" - Ruby ", midHeader.VisibleHeader);
        Assert.Equal(string.Empty, midHeader.RemainingText);
        Assert.Equal(0, midHeader.RemainingCharacterPosition);

        // Typing right at end of header + separator (0 body characters visible yet)
        Assert.True(PipelineB_MuseumGeodeStoragePatch.SplitPlaqueText(fullInput, header, header.Length + separator.Length, out var atBoundary));
        Assert.Equal(header, atBoundary.VisibleHeader);
        Assert.Equal(string.Empty, atBoundary.RemainingText);
        Assert.Equal(0, atBoundary.RemainingCharacterPosition);

        // Typing into body
        int intoBodyPos = header.Length + separator.Length + 6;
        Assert.True(PipelineB_MuseumGeodeStoragePatch.SplitPlaqueText(fullInput, header, intoBodyPos, out var inBody));
        Assert.Equal(header, inBody.FirstLine);
        Assert.Equal(header, inBody.VisibleHeader);
        Assert.Equal(body, inBody.RemainingText);
        Assert.Equal(6, inBody.RemainingCharacterPosition);

        // Non-matching string returns false
        Assert.False(PipelineB_MuseumGeodeStoragePatch.SplitPlaqueText("Other dialogue text", header, 999, out _));

        // Wrapped vanilla header (" - Ancient\nSeed - ^Body") matches unwrapped expected header (" - Ancient Seed - ")
        string wrappedInput = " - Ancient\nSeed - ^Body text";
        Assert.True(PipelineB_MuseumGeodeStoragePatch.SplitPlaqueText(wrappedInput, " - Ancient Seed - ", 999, out var wrappedSplit));
        Assert.Equal(" - Ancient\nSeed - ", wrappedSplit.FirstLine);
        Assert.Equal("Body text", wrappedSplit.RemainingText);

        // Game1.parseText strips leading space ("- Cuộn giấy Người lùn IV - ^Body")
        string trimmedInput = "- Cuộn giấy Người lùn IV - ^Một cuộn giấy da.";
        Assert.True(PipelineB_MuseumGeodeStoragePatch.SplitPlaqueText(trimmedInput, " - Cuộn giấy Người lùn IV - ", 999, out var trimmedSplit));
        Assert.Equal("- Cuộn giấy Người lùn IV - ", trimmedSplit.FirstLine);
        Assert.Equal("Một cuộn giấy da.", trimmedSplit.RemainingText);

        // Wrapped Game1.parseText trimmed header with no trailing space before '^'
        string wrappedTrimmed = "- Cuộn giấy\nNgười lùn IV -^Mô tả chi tiết.";
        Assert.True(PipelineB_MuseumGeodeStoragePatch.SplitPlaqueText(wrappedTrimmed, " - Cuộn giấy Người lùn IV - ", 999, out var wrappedTrimmedSplit));
        Assert.Equal("- Cuộn giấy\nNgười lùn IV -", wrappedTrimmedSplit.FirstLine);
        Assert.Equal("Mô tả chi tiết.", wrappedTrimmedSplit.RemainingText);
    }

    [Fact]
    public void TrimLeadingSpace_PreservesExactRoleSpanBoundariesAndLayoutHints()
    {
        StructuredTextComposition original = new(
            " - Dwarf Scroll IV - Cuộn giấy Người lùn IV - ",
            new RoleSpan[]
            {
                new(0, " - Dwarf Scroll IV - ".Length, FontRole.Primary),
                new(" - Dwarf Scroll IV - ".Length, "Cuộn giấy Người lùn IV".Length, FontRole.Secondary),
                new(" - Dwarf Scroll IV - Cuộn giấy Người lùn IV".Length, " - ".Length, FontRole.Primary)
            })
        {
            DrawOffsetY = -2f,
            ExtraBottomPadding = 4f,
            InterLinePadOverride = 3f,
            SecondaryScaleFactor = 0.85f
        };

        StructuredTextComposition trimmed = PipelineB_MuseumGeodeStoragePatch.TrimLeadingSpace(original);
        Assert.Equal("- Dwarf Scroll IV - Cuộn giấy Người lùn IV - ", trimmed.FullText);
        Assert.Equal(3, trimmed.Spans.Count);
        Assert.Equal(new RoleSpan(0, "- Dwarf Scroll IV - ".Length, FontRole.Primary), trimmed.Spans[0]);
        Assert.Equal(new RoleSpan("- Dwarf Scroll IV - ".Length, "Cuộn giấy Người lùn IV".Length, FontRole.Secondary), trimmed.Spans[1]);
        Assert.Equal(new RoleSpan("- Dwarf Scroll IV - Cuộn giấy Người lùn IV".Length, " - ".Length, FontRole.Primary), trimmed.Spans[2]);
        Assert.Equal(-2f, trimmed.DrawOffsetY);
        Assert.Equal(4f, trimmed.ExtraBottomPadding);
        Assert.Equal(3f, trimmed.InterLinePadOverride);
        Assert.Equal(0.85f, trimmed.SecondaryScaleFactor);
    }

    [Fact]
    public void SpriteTextDrawStringPatch_FastPathReturnsTrueWhenNoActivePlaque()
    {
        PipelineB_MuseumGeodeStoragePatch.ActivePlaque = null;
        bool runOriginal = PipelineB_MuseumGeodeStoragePatch.SpriteTextDrawStringPatch.Prefix(
            b: null!,
            s: " - Ruby - Hồng ngọc - ^Description",
            x: 0,
            y: 0,
            characterPosition: 999,
            width: -1,
            height: 999,
            alpha: 1f,
            layerDepth: 0.88f,
            junimoText: false,
            drawBGScroll: -1,
            placeHolderScrollWidthText: string.Empty,
            color: null,
            scroll_text_alignment: SpriteText.ScrollTextAlignment.Left);

        Assert.True(runOriginal);
    }

    [Fact]
    public void SplitPlaqueText_MatchesLeadingAndMidCrLfWhenDialogueWidthZero_AndSlicesByGrapheme()
    {
        // Reproduces Game1.dialogueWidth == 0 where Game1.parseText emits "\r\n" at start and after every space (D7).
        string zeroWidthPlaque = " \r\n- \r\nCuộn \r\ngiấy \r\nNgười \r\nlùn \r\nI \r\n- \r\n^Một \r\ncuộn giấy cổ.";
        Assert.True(PipelineB_MuseumGeodeStoragePatch.SplitPlaqueText(
            zeroWidthPlaque,
            " - Cuộn giấy Người lùn I - ",
            999,
            out var split));
        Assert.Equal(" \r\n- \r\nCuộn \r\ngiấy \r\nNgười \r\nlùn \r\nI \r\n- ", split.FirstLine);
        Assert.Equal("Một \r\ncuộn giấy cổ.", split.RemainingText);

        // SlicePlaqueComposition snaps cleanly to combining-character grapheme clusters.
        var comp = new StructuredTextComposition(
            "A\u0301BC",
            new[] { new RoleSpan(0, 4, FontRole.Primary) });
        StructuredTextComposition? sliced = PipelineB_MuseumGeodeStoragePatch.SlicePlaqueComposition(comp, 1);
        Assert.NotNull(sliced);
        Assert.Equal("A\u0301", sliced!.FullText);
    }

    [Fact]
    public void DescriptionOnlyHover_AndSpriteTextInterceptContext_WorkEndToEnd()
    {
        string desc = "A glossy ancient mineral from deep underground.";
        var titleComp = StructuredTextComposition.CreateTwoLine("Ngọc bích", FontRole.Primary, "Jade", FontRole.Secondary);
        PipelineB_MuseumGeodeStoragePatch.SetDescriptionOnlyTitleForTest(desc, titleComp);

        string? boldTitle = null;
        string? extraIndex = null;
        PipelineA_TooltipPatch.DrawHoverTextStringPatch.Prefix(desc, ref boldTitle, ref extraIndex, 0, out IDisposable? scope);
        try
        {
            Assert.Equal("Ngọc bích\nJade", boldTitle);
            Assert.True(BilingualStringTracker.IsTracked("Ngọc bích\nJade"));
            Assert.NotNull(scope);
        }
        finally
        {
            scope?.Dispose();
            PipelineB_MuseumGeodeStoragePatch.ClearDescriptionOnlyTitle();
        }

        Assert.Equal(new Microsoft.Xna.Framework.Color(86, 22, 12) * 0.5f, SpriteTextInterceptContext.ResolveSpriteFontColor(null, 0.5f));

        SpriteTextInterceptContext.Reset();
        bool nestedSawIntercept = false;
        using (SpriteTextInterceptContext.BeginScope(new[]
        {
            new SpriteTextInterceptContext.InterceptEntry(
                "ItemA", PrefixMatch: false, MatchX: 10, MatchY: 20, IgnoreCoordinates: false,
                (_, _, _, _, _, _, _, _) =>
                {
                    // Simulate dot leader nested call inside ShippingMenu — re-entrancy guard must block infinite recursion.
                    nestedSawIntercept = SpriteTextInterceptContext.TryIntercept(null, "ItemA", 10, 20, 1f, 0.88f, null);
                    return true;
                })
        }))
        {
            Assert.False(nestedSawIntercept);
        }
    }
}
