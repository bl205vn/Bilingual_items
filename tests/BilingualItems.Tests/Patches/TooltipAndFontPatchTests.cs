using BilingualItems.Core.Fonts;
using BilingualItems.Patches;
using HarmonyLib;
using StardewValley;
using StardewValley.Menus;
using Xunit;

namespace BilingualItems.Tests.Patches;

[Collection(BilingualStaticStateCollection.Name)]
public sealed class TooltipAndFontPatchTests
{
    [Fact]
    public void BuildTooltipComposition_PreservesCountAndRecipeSuffixesAndRoles()
    {
        StructuredTextComposition? comp = TooltipCompositionBuilder.BuildTooltipComposition(
            "Chest (Recipe)", "Rương", secondaryFirst: false, hideDuplicates: true);

        Assert.NotNull(comp);
        Assert.Equal("Chest (Recipe)\nRương", comp!.FullText);
        Assert.Equal(4f, comp.ExtraBottomPadding);
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, comp.GetRoleAt("Chest (Recipe)\n".Length));

        StructuredTextComposition? countComp = TooltipCompositionBuilder.BuildTooltipComposition(
            "Parsnip x5", "Củ cải trắng", secondaryFirst: true, hideDuplicates: true);
        Assert.NotNull(countComp);
        Assert.Equal("Củ cải trắng x5\nParsnip", countComp!.FullText);
        Assert.True(countComp.SwapRoleProminence);
        Assert.Equal((FontRole.Secondary, false), countComp.GetSpanAt(0));
        Assert.Equal((FontRole.Secondary, false), countComp.GetSpanAt("Củ cải trắng x5".Length - 1));
        Assert.Equal((FontRole.Primary, true), countComp.GetSpanAt("Củ cải trắng x5\n".Length));

        // Localized recipe suffix stays FontRole.Primary even when SecondaryFirst=true so accented glyphs never fail on an English font.
        var swappedRecipe = TooltipCompositionBuilder.BuildTooltipComposition("Rương x2 (Công thức)", "Chest", secondaryFirst: true, hideDuplicates: true, overridePrimaryName: null, localizedRecipeSuffix: " (Công thức)");
        Assert.NotNull(swappedRecipe);
        Assert.Equal("Chest x2 (Công thức)\nRương", swappedRecipe!.FullText);
        Assert.Equal((FontRole.Secondary, false), swappedRecipe.GetSpanAt(0));
        Assert.Equal((FontRole.Primary, false), swappedRecipe.GetSpanAt("Chest x2 ".Length));
        Assert.Equal((FontRole.Primary, true), swappedRecipe.GetSpanAt("Chest x2 (Công thức)\n".Length));

        // Duplicate suppression strips "(Recipe)" and " xN" before comparing base name
        Assert.Null(TooltipCompositionBuilder.BuildTooltipComposition("Coffee Bean x3", "coffee bean", false, hideDuplicates: true));

        // Primary override renders resolved English primary and deduplicates against IT (not Vietnamese hoverTitle)
        Assert.Null(TooltipCompositionBuilder.BuildTooltipComposition("Củ cải trắng", "Parsnip", false, hideDuplicates: true, overridePrimaryName: "Parsnip"));
        var localizedRecipe = TooltipCompositionBuilder.BuildTooltipComposition("Rương (Công thức)", "Chest", false, true, "Rương gỗ", " (Công thức)");
        Assert.Equal("Rương gỗ (Công thức)\nChest", localizedRecipe!.FullText);

        // Width budget soft-wraps long bilingual titles onto multiple lines without "..." (D1)
        StructuredTextComposition? wrappedTitle = TooltipCompositionBuilder.BuildTooltipComposition(
            "Quần đùi tím may mắn viền vàng cực kỳ lấp lánh",
            "Trimmed Lucky Purple Shorts Of Legend",
            secondaryFirst: false,
            hideDuplicates: true,
            maxTitleWidth: 380f,
            measureTitle: static c =>
            {
                string[] lines = c.FullText.Split('\n');
                return new Microsoft.Xna.Framework.Vector2(lines.Max(l => l.Length * 14f), lines.Length * 32f);
            });
        Assert.NotNull(wrappedTitle);
        Assert.DoesNotContain("...", wrappedTitle!.FullText);
        Assert.Contains("Quần đùi", wrappedTitle.FullText);
        Assert.Contains("Shorts", wrappedTitle.FullText);
        Assert.Contains("Legend", wrappedTitle.FullText);
        Assert.Equal(4f, wrappedTitle.ExtraBottomPadding);
        Assert.True(wrappedTitle.FullText.Split('\n').Max(l => l.Length * 14f) <= 380f);
    }

    [Fact]
    public void BuildBarterComposition_WrapsWhenNoTrailingSuffixAndPreservesJapaneseSuffixInline()
    {
        StructuredTextComposition? vi = TooltipBarterHelper.BuildBarterComposition(
            "Yêu cầu 1\nCà-rốt Hang", "Cà-rốt Hang", "Cave Carrot");
        Assert.NotNull(vi);
        Assert.Equal("Yêu cầu 1\nCà-rốt Hang\nCave Carrot", vi!.FullText);
        Assert.Equal(-6f, vi.DrawOffsetY);
        Assert.Equal(2f, vi.InterLinePadOverride);
        Assert.True(vi.HonorSecondaryFontSizeOnSmallSurface);
        Assert.Equal(1f, vi.SecondaryScaleFactor);
        Assert.Equal(22f, vi.ExtraBottomPadding);

        // SecondaryFirst=true puts Cave Carrot as prominent on line 1 after prose prefix and keeps Cà-rốt Hang subordinate on line 2.
        StructuredTextComposition? viSwapped = TooltipBarterHelper.BuildBarterComposition(
            "Yêu cầu 1\nCà-rốt Hang", "Cà-rốt Hang", "Cave Carrot", secondaryFirst: true);
        Assert.NotNull(viSwapped);
        Assert.Equal("Yêu cầu 1\nCave Carrot\nCà-rốt Hang", viSwapped!.FullText);
        Assert.True(viSwapped.SwapRoleProminence);
        Assert.Equal((FontRole.Primary, false), viSwapped.GetSpanAt(0));
        Assert.Equal((FontRole.Secondary, false), viSwapped.GetSpanAt("Yêu cầu 1\n".Length));
        Assert.Equal((FontRole.Primary, true), viSwapped.GetSpanAt("Yêu cầu 1\nCave Carrot\n".Length));
        Assert.Equal(-6f, viSwapped.DrawOffsetY);
        Assert.Equal(2f, viSwapped.InterLinePadOverride);
        Assert.Equal(22f, viSwapped.ExtraBottomPadding);
        Assert.True(viSwapped.HonorSecondaryFontSizeOnSmallSurface);
        Assert.Equal(1f, viSwapped.PrimaryScaleFactor);

        // NFD decomposed inputs normalize cleanly to NFC before computing role spans
        StructuredTextComposition? nfd = TooltipBarterHelper.BuildBarterComposition(
            "1 a\u0301", "a\u0301", "b\u0301");
        Assert.NotNull(nfd);
        Assert.Equal("1 \u00E1\n\u1E03".Replace("\u1E03", "b\u0301".Normalize(System.Text.NormalizationForm.FormC)), nfd!.FullText);
        int nfdSecStart = "1 \u00E1\n".Length;
        Assert.Equal(FontRole.Primary, nfd.GetRoleAt(nfdSecStart - 2));
        Assert.Equal(FontRole.Secondary, nfd.GetRoleAt(nfdSecStart));

        StructuredTextComposition? ja = TooltipBarterHelper.BuildBarterComposition(
            "1つの\n洞窟ニンジンが必要", "洞窟ニンジン", "Cave Carrot");
        Assert.NotNull(ja);
        Assert.Equal("1つの\n洞窟ニンジン (Cave Carrot)が必要", ja!.FullText);
        Assert.Equal(0f, ja.DrawOffsetY);
        Assert.Null(ja.InterLinePadOverride);
        Assert.Equal(0f, ja.ExtraBottomPadding);

        StructuredTextComposition? jaSwapped = TooltipBarterHelper.BuildBarterComposition(
            "1つの\n洞窟ニンジンが必要", "洞窟ニンジン", "Cave Carrot", secondaryFirst: true);
        Assert.NotNull(jaSwapped);
        Assert.Equal("1つの\nCave Carrot (洞窟ニンジン)が必要", jaSwapped!.FullText);
        Assert.True(jaSwapped.SwapRoleProminence);
        Assert.Equal((FontRole.Secondary, false), jaSwapped.GetSpanAt("1つの\n".Length));
        Assert.Equal((FontRole.Primary, true), jaSwapped.GetSpanAt("1つの\nCave Carrot ".Length));
    }

    [Fact]
    public void ComputeClampedTooltipOverrideY_PreventsBarterOverflowWithoutTouchingNormalTooltips()
    {
        // Fits within screen -> -1 (no override)
        Assert.Equal(-1, TooltipBarterHelper.ComputeClampedTooltipOverrideY(
            startY: 200, mainHeight: 300, barterExtraHeight: 110, safeTop: 0, safeBottom: 720));

        // Magic Rock Candy scenario: main box fits to 720, but barter extra height (115px) spills past bottom edge
        Assert.Equal(720 - 520 - 115, TooltipBarterHelper.ComputeClampedTooltipOverrideY(
            startY: 360, mainHeight: 520, barterExtraHeight: 115, safeTop: 0, safeBottom: 720));

        // Ultra-tall screen-exceeding tooltip clamps safely to safeTop + 4 without going off the top
        Assert.Equal(24, TooltipBarterHelper.ComputeClampedTooltipOverrideY(
            startY: 300, mainHeight: 650, barterExtraHeight: 140, safeTop: 20, safeBottom: 720));
    }

    [Fact]
    public void PatchSignatureValidator_MatchesAllPhase1Stardew1615Signatures()
    {
        IReadOnlyList<PatchTargetDescriptor> descriptors = PatchSignatureValidator.BuildFontAndTooltipDescriptors();
        Assert.Equal(11, descriptors.Count);

        foreach (PatchTargetDescriptor desc in descriptors)
        {
            bool valid = PatchSignatureValidator.TryValidateTarget(desc, out var method, out string? error);
            Assert.True(valid, error ?? $"Failed to resolve {desc.Name}");
            Assert.NotNull(method);
        }

        // Verify Harmony binds all Phase 1 parameter names (including ref int overrideY on drawHoverText) cleanly.
        var harmony = new Harmony("test.bilingual.phase1.bind");
        var warnings = new List<string>();
        PatchValidationReport report = PatchSignatureValidator.ApplyValidatedPatches(harmony, descriptors, warnings.Add);
        try
        {
            Assert.Equal(11, report.AppliedPatches.Count);
            Assert.Empty(report.DisabledPatches);
            Assert.Empty(warnings);
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
        }
    }

    [Fact]
    public void PatchSignatureValidator_DisablesOnlyBrokenPatchWithoutThrowing()
    {
        var harmony = new Harmony("test.bilingual.validator");
        var descriptors = new List<PatchTargetDescriptor>
        {
            new("BrokenTarget", typeof(IClickableMenu), "NonExistentDrawMethod", new[] { typeof(int) },
                typeof(TooltipPatch.DrawToolTipPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),
            PatchSignatureValidator.BuildFontAndTooltipDescriptors()[0] // valid SpriteFont.MeasureString(string)
        };

        var warnings = new List<string>();
        PatchValidationReport report = PatchSignatureValidator.ApplyValidatedPatches(harmony, descriptors, warnings.Add);

        try
        {
            Assert.Contains("SpriteFont.MeasureString(string)", report.AppliedPatches);
            Assert.Contains("BrokenTarget", report.DisabledPatches);
            Assert.Single(warnings);
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
        }
    }
}
