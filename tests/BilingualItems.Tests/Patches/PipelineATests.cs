using BilingualItems.Core.Fonts;
using BilingualItems.Patches;
using HarmonyLib;
using StardewValley;
using StardewValley.Menus;
using Xunit;

namespace BilingualItems.Tests.Patches;

public sealed class PipelineATests
{
    [Fact]
    public void BuildTooltipComposition_PreservesCountAndRecipeSuffixesAndRoles()
    {
        StructuredTextComposition? comp = PipelineA_TooltipPatch.BuildTooltipComposition(
            "Chest (Recipe)", "Rương", secondaryFirst: false, hideDuplicates: true);

        Assert.NotNull(comp);
        Assert.Equal("Chest (Recipe)\nRương", comp!.FullText);
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, comp.GetRoleAt("Chest (Recipe)\n".Length));

        StructuredTextComposition? countComp = PipelineA_TooltipPatch.BuildTooltipComposition(
            "Parsnip x5", "Củ cải trắng", secondaryFirst: true, hideDuplicates: true);
        Assert.NotNull(countComp);
        Assert.Equal("Củ cải trắng\nParsnip x5", countComp!.FullText);
        Assert.Equal(FontRole.Secondary, countComp.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, countComp.GetRoleAt("Củ cải trắng\n".Length));

        // Duplicate suppression strips "(Recipe)" and " xN" before comparing base name
        Assert.Null(PipelineA_TooltipPatch.BuildTooltipComposition("Coffee Bean x3", "coffee bean", false, hideDuplicates: true));

        // Primary override renders resolved English primary and deduplicates against IT (not Vietnamese hoverTitle)
        Assert.Null(PipelineA_TooltipPatch.BuildTooltipComposition("Củ cải trắng", "Parsnip", false, hideDuplicates: true, overridePrimaryName: "Parsnip"));
        var localizedRecipe = PipelineA_TooltipPatch.BuildTooltipComposition("Rương (Công thức)", "Chest", false, true, "Rương gỗ", " (Công thức)");
        Assert.Equal("Rương gỗ (Công thức)\nChest", localizedRecipe!.FullText);
    }

    [Fact]
    public void BuildBarterComposition_WrapsWhenNoTrailingSuffixAndPreservesJapaneseSuffixInline()
    {
        StructuredTextComposition? vi = PipelineA_TooltipPatch.BuildBarterComposition(
            "Yêu cầu 1\nCà-rốt Hang", "Cà-rốt Hang", "Cave Carrot");
        Assert.NotNull(vi);
        Assert.Equal("Yêu cầu 1\nCà-rốt Hang\n(Cave Carrot)", vi!.FullText);
        Assert.Equal(-4f, vi.DrawOffsetY);
        Assert.Equal(3f, vi.InterLinePadOverride);
        Assert.Equal(12f, vi.ExtraBottomPadding);

        StructuredTextComposition? ja = PipelineA_TooltipPatch.BuildBarterComposition(
            "1つの\n洞窟ニンジンが必要", "洞窟ニンジン", "Cave Carrot");
        Assert.NotNull(ja);
        Assert.Equal("1つの\n洞窟ニンジン (Cave Carrot)が必要", ja!.FullText);
        Assert.Equal(0f, ja.DrawOffsetY);
        Assert.Null(ja.InterLinePadOverride);
        Assert.Equal(0f, ja.ExtraBottomPadding);
    }

    [Fact]
    public void PatchSignatureValidator_MatchesAllPhase1Stardew1615Signatures()
    {
        IReadOnlyList<PatchTargetDescriptor> descriptors = PatchSignatureValidator.BuildPhase1Descriptors();
        Assert.Equal(11, descriptors.Count);

        foreach (PatchTargetDescriptor desc in descriptors)
        {
            bool valid = PatchSignatureValidator.TryValidateTarget(desc, out var method, out string? error);
            Assert.True(valid, error ?? $"Failed to resolve {desc.Name}");
            Assert.NotNull(method);
        }
    }

    [Fact]
    public void PatchSignatureValidator_DisablesOnlyBrokenPatchWithoutThrowing()
    {
        var harmony = new Harmony("test.bilingual.validator");
        var descriptors = new List<PatchTargetDescriptor>
        {
            new("BrokenTarget", typeof(IClickableMenu), "NonExistentDrawMethod", new[] { typeof(int) },
                typeof(PipelineA_TooltipPatch.DrawToolTipPatch), HasPrefix: true, HasPostfix: true, HasFinalizer: true),
            PatchSignatureValidator.BuildPhase1Descriptors()[0] // valid SpriteFont.MeasureString(string)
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
