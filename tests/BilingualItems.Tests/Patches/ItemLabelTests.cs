using BilingualItems.Core.Fonts;
using BilingualItems.Patches;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Xunit;

namespace BilingualItems.Tests.Patches;

[Collection(BilingualStaticStateCollection.Name)]
public sealed class ItemLabelTests
{
    [Fact]
    public void PatchSignatureValidator_MatchesAllPhase4Stardew1615SignaturesAndFields()
    {
        IReadOnlyList<PatchTargetDescriptor> shippingDescriptors = ShippingAndItemListPatch.BuildDescriptors();
        IReadOnlyList<PatchTargetDescriptor> recipeDescriptors = LevelUpAndLetterRecipePatch.BuildDescriptors();
        IReadOnlyList<PatchTargetDescriptor> boardDescriptors = SpecialOrdersBoardPatch.BuildDescriptors();

        Assert.Equal(2, shippingDescriptors.Count);
        Assert.Equal(2, recipeDescriptors.Count);
        Assert.Single(boardDescriptors);

        var descriptors = new List<PatchTargetDescriptor>();
        descriptors.AddRange(shippingDescriptors);
        descriptors.AddRange(recipeDescriptors);
        descriptors.AddRange(boardDescriptors);
        Assert.Equal(5, descriptors.Count);

        foreach (PatchTargetDescriptor desc in descriptors)
        {
            bool valid = PatchSignatureValidator.TryValidateTarget(desc, out var method, out string? error);
            Assert.True(valid, error ?? $"Failed to resolve {desc.Name}");
            Assert.NotNull(method);
        }

        Assert.True(ShippingAndItemListPatch.AreShippingFieldsBound);
        Assert.True(ShippingAndItemListPatch.AreItemListFieldsBound);
        Assert.True(LevelUpAndLetterRecipePatch.AreLevelUpFieldsBound);

        var harmony = new Harmony("test.bilingual.phase4.bind");
        var warnings = new List<string>();
        PatchValidationReport report = PatchSignatureValidator.ApplyValidatedPatches(harmony, descriptors, warnings.Add);
        try
        {
            Assert.Equal(5, report.AppliedPatches.Count);
            Assert.Empty(report.DisabledPatches);
            Assert.Empty(warnings);
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
        }
    }

    [Fact]
    public void BuildDirectRowComposition_SupportsShippingAndItemListWithZeroEllipsis()
    {
        static Vector2 MeasureRow(StructuredTextComposition c)
        {
            string[] lines = c.FullText.Split('\n');
            float maxW = lines.Max(l => l.Length * 12f * c.PrimaryScaleFactor);
            return new Vector2(maxW, lines.Length * 26f);
        }

        StructuredTextComposition? compact = ShippingAndItemListPatch.BuildDirectRowComposition(
            "Parsnip", "Củ cải vàng", " x35", maxWidth: 420f, maxHeight: 58f, MeasureRow, hideDuplicates: true, secondaryFirst: false);
        Assert.NotNull(compact);
        Assert.Equal("Parsnip (Củ cải vàng) x35", compact!.FullText);
        Assert.DoesNotContain("...", compact.FullText);

        StructuredTextComposition? swappedLong = ShippingAndItemListPatch.BuildDirectRowComposition(
            "Cá Phỉ hồng con hun khói",
            "Smoked Son of Crimsonfish",
            " x1500",
            maxWidth: 320f,
            maxHeight: 58f,
            MeasureRow,
            hideDuplicates: true,
            secondaryFirst: true);
        Assert.NotNull(swappedLong);
        Assert.DoesNotContain("...", swappedLong!.FullText);
        Assert.True(swappedLong.SwapRoleProminence);
        Assert.Contains("Smoked", swappedLong.FullText);
        Assert.Contains("x1500", swappedLong.FullText);
        Assert.Contains("Cá Phỉ hồng", swappedLong.FullText);
        Assert.True(MeasureRow(swappedLong).X <= 320f);
        Assert.Null(ShippingAndItemListPatch.BuildDirectRowComposition(
            "Cá Phỉ hồng con hun khói", "Smoked Son of Crimsonfish", " x1500",
            maxWidth: 90f, maxHeight: 58f, MeasureRow, hideDuplicates: true, secondaryFirst: true));
    }

    [Fact]
    public void BuildInlineRecipeSentenceComposition_PreservesSentenceWrapperForLevelUpAndLetterFooter()
    {
        static Vector2 MeasureLine(StructuredTextComposition c)
        {
            string[] lines = c.FullText.Split('\n');
            return new Vector2(lines.Max(l => l.Length * 11f), lines.Length * 24f);
        }

        StructuredTextComposition? levelUp = LevelUpAndLetterRecipePatch.BuildInlineRecipeSentenceComposition(
            "Công thức chế tác mới: Bù nhìn Cao cấp",
            "Bù nhìn Cao cấp",
            "Deluxe Scarecrow",
            maxWidth: 460f,
            MeasureLine,
            hideDuplicates: true,
            secondaryFirst: false);

        Assert.NotNull(levelUp);
        Assert.StartsWith("Công thức chế tác mới: ", levelUp!.FullText);
        Assert.Contains("Deluxe Scarecrow", levelUp.FullText);
        Assert.DoesNotContain("...", levelUp.FullText);

        StructuredTextComposition? letterFooter = LevelUpAndLetterRecipePatch.BuildInlineRecipeSentenceComposition(
            "Công thức nấu ăn mới:\n'Trứng Ốp-lết'",
            "Trứng Ốp-lết",
            "Omelet",
            maxWidth: 360f,
            MeasureLine,
            hideDuplicates: true,
            secondaryFirst: true);

        Assert.NotNull(letterFooter);
        Assert.True(letterFooter!.SwapRoleProminence);
        Assert.Contains("Omelet", letterFooter.FullText);
        Assert.Contains("Trứng Ốp-lết", letterFooter.FullText);
        Assert.DoesNotContain("...", letterFooter.FullText);
    }

    [Fact]
    public void BuildSpecialOrderRewardComposition_FormatsBilingualRewardLabelWithoutEllipsis()
    {
        static Vector2 MeasureLabel(StructuredTextComposition c)
        {
            string[] lines = c.FullText.Split('\n');
            return new Vector2(lines.Max(l => l.Length * 12f * c.PrimaryScaleFactor), lines.Length * 26f);
        }

        StructuredTextComposition? reward = SpecialOrdersBoardPatch.BuildSpecialOrderRewardComposition(
            "Mảnh Ngũ sắc",
            "Prismatic Shard",
            maxWidth: 260f,
            MeasureLabel,
            hideDuplicates: true,
            secondaryFirst: false);

        Assert.NotNull(reward);
        Assert.DoesNotContain("...", reward!.FullText);
        Assert.Contains("Mảnh Ngũ sắc", reward.FullText);
        Assert.Contains("Prismatic Shard", reward.FullText);
        Assert.True(MeasureLabel(reward).X <= 260f);
    }
}
