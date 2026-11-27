using System.Reflection;
using BilingualItems.Core.Fonts;
using BilingualItems.Patches;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley.Menus;
using StardewValley.Tools;
using Xunit;

namespace BilingualItems.Tests.Patches;

public sealed class Phase3_AdditionalItemSurfacesTests
{
    [Fact]
    public void PatchSignatureValidator_AndPrivateFields_MatchStardew1615()
    {
        IReadOnlyList<PatchTargetDescriptor> descriptors = Phase3_AdditionalItemSurfacesPatch.BuildDescriptors();
        Assert.Equal(5, descriptors.Count);

        foreach (PatchTargetDescriptor desc in descriptors)
        {
            bool valid = PatchSignatureValidator.TryValidateTarget(desc, out MethodInfo? target, out string? error);
            Assert.True(valid, error ?? $"Failed to validate {desc.Name}");
            Assert.NotNull(target);
        }

        Assert.True(Phase3_AdditionalItemSurfacesPatch.IsShopStorageBound);
        Assert.True(Phase3_AdditionalItemSurfacesPatch.IsConcessionDataBound);
        Assert.True(Phase3_AdditionalItemSurfacesPatch.AreMasteryFieldsBound);
        Assert.True(Phase3_AdditionalItemSurfacesPatch.ArePondFieldsBound);
    }

    [Fact]
    public void BuildShopSellHoverComposition_StacksVerticalWithoutParensAndPreservesDescription()
    {
        // Simple stack hover: "Khoai tây x5"
        StructuredTextComposition? simple = Phase3_AdditionalItemSurfacesPatch.BuildShopSellHoverComposition(
            "Khoai tây x5",
            "Khoai tây",
            "Potato",
            secondaryFirst: false,
            hideDuplicates: true);

        Assert.NotNull(simple);
        Assert.Equal("Khoai tây x5\nPotato", simple!.FullText);
        Assert.Equal(FontRole.Primary, simple.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, simple.GetRoleAt("Khoai tây x5\n".Length));

        // Museum-donatable hover with description suffix preserved below
        StructuredTextComposition? donatable = Phase3_AdditionalItemSurfacesPatch.BuildShopSellHoverComposition(
            "Thạch anh x2\n\nGunther có thể biết thêm về thứ này.\n",
            "Thạch anh",
            "Quartz",
            secondaryFirst: true,
            hideDuplicates: true);

        Assert.NotNull(donatable);
        Assert.Equal("Quartz\nThạch anh x2\n\nGunther có thể biết thêm về thứ này.\n", donatable!.FullText);
        Assert.Equal(FontRole.Secondary, donatable.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, donatable.GetRoleAt("Quartz\n".Length));
        Assert.Equal(FontRole.Primary, donatable.GetRoleAt(donatable.FullText.Length - 2));

        // Duplicate, "???", and unmatched prefix return null
        Assert.Null(Phase3_AdditionalItemSurfacesPatch.BuildShopSellHoverComposition(
            "Potato x1", "Potato", "potato", secondaryFirst: false, hideDuplicates: true));
        Assert.Null(Phase3_AdditionalItemSurfacesPatch.BuildShopSellHoverComposition(
            "???", "???", "Secret", secondaryFirst: false, hideDuplicates: true));
        Assert.Null(Phase3_AdditionalItemSurfacesPatch.BuildShopSellHoverComposition(
            "Unrelated text", "Khoai tây", "Potato", secondaryFirst: false, hideDuplicates: true));
    }

    [Fact]
    public void BuildFishPopupComposition_StacksTwoLinesCleanlyClampsWidthAndRespectsSpoilers()
    {
        StructuredTextComposition? carp = Phase3_AdditionalItemSurfacesPatch.BuildFishPopupComposition(
            "Cá Chép",
            "Carp",
            secondaryFirst: false,
            hideDuplicates: true,
            maxWidth: 268f,
            static c => c.FullText.Split('\n').Max(l => l.Length * 10f));

        Assert.NotNull(carp);
        Assert.Equal("Cá Chép\nCarp", carp!.FullText);
        Assert.Equal(-2f, carp.DrawOffsetY);
        Assert.Equal(2f, carp.InterLinePadOverride);
        Assert.Equal(FontRole.Primary, carp.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, carp.GetRoleAt("Cá Chép\n".Length));

        // SecondaryFirst ordering
        StructuredTextComposition? swapped = Phase3_AdditionalItemSurfacesPatch.BuildFishPopupComposition(
            "Cá Chép",
            "Carp",
            secondaryFirst: true,
            hideDuplicates: true,
            maxWidth: 268f,
            static c => c.FullText.Split('\n').Max(l => l.Length * 10f));
        Assert.NotNull(swapped);
        Assert.Equal("Carp\nCá Chép", swapped!.FullText);
        Assert.Equal(FontRole.Secondary, swapped.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, swapped.GetRoleAt("Carp\n".Length));

        // Wide secondary gets clamped with "..."
        StructuredTextComposition? clamped = Phase3_AdditionalItemSurfacesPatch.BuildFishPopupComposition(
            "Cá Hồi",
            "Extraordinarily Long Fish Secondary Name",
            secondaryFirst: false,
            hideDuplicates: true,
            maxWidth: 160f,
            static c => c.FullText.Split('\n').Max(l => l.Length * 10f));
        Assert.NotNull(clamped);
        Assert.Contains("...", clamped!.FullText);
        Assert.True(clamped.FullText.Split('\n')[1].Length * 10f <= 160f);

        // "???" spoiler lock & duplicates
        Assert.Null(Phase3_AdditionalItemSurfacesPatch.BuildFishPopupComposition("???", "Carp", false, true, 268f));
        Assert.Null(Phase3_AdditionalItemSurfacesPatch.BuildFishPopupComposition("Carp", "carp", false, true, 268f));
    }

    [Theory]
    [InlineData("(W)66", "(W)66")]
    [InlineData("Statue Of Blessings", "(BC)StatueOfBlessings")]
    [InlineData("Statue Of The Dwarf King", "(BC)StatueOfTheDwarfKing")]
    [InlineData("Heavy Furnace", "(BC)HeavyFurnace")]
    [InlineData("(T)AdvancedIridiumRod", "(T)AdvancedIridiumRod")]
    [InlineData("Challenge Bait", "(O)ChallengeBait")]
    [InlineData("Mystic Tree Seed", "(O)MysticTreeSeed")]
    [InlineData("Treasure Totem", "(O)TreasureTotem")]
    [InlineData("Anvil", "(BC)Anvil")]
    [InlineData("Mini-Forge", "(BC)MiniForge")]
    [InlineData("(O)CustomModReward", "(O)CustomModReward")]
    public void TryResolveMasteryRewardItemId_MapsAllVanilla16Rewards(string hoverText, string expectedId)
    {
        Assert.Equal(expectedId, Phase3_AdditionalItemSurfacesPatch.TryResolveMasteryRewardItemId(hoverText));
    }

    [Fact]
    public void TryResolveMasteryRewardItemId_ReturnsNullForUnknownText_AndBuildTitleClampsWidth()
    {
        Assert.Null(Phase3_AdditionalItemSurfacesPatch.TryResolveMasteryRewardItemId(null));
        Assert.Null(Phase3_AdditionalItemSurfacesPatch.TryResolveMasteryRewardItemId("Farming Mastery"));

        StructuredTextComposition? title = Phase3_AdditionalItemSurfacesPatch.BuildMasteryRewardTitleComposition(
            "Lưỡi hái Iridium",
            "Iridium Scythe",
            hideDuplicates: true,
            maxWidth: 600f,
            static c => new Vector2(c.FullText.Length * 12f, 36f));

        Assert.NotNull(title);
        Assert.Equal("Lưỡi hái Iridium (Iridium Scythe)", title!.FullText);

        StructuredTextComposition? clamped = Phase3_AdditionalItemSurfacesPatch.BuildMasteryRewardTitleComposition(
            "Tượng Ban Phước",
            "Very Long Statue Of Blessings Name",
            hideDuplicates: true,
            maxWidth: 320f,
            static c => new Vector2(c.FullText.Length * 12f, 36f));
        Assert.NotNull(clamped);
        Assert.EndsWith("...)", clamped!.FullText);
        Assert.True(clamped.FullText.Length * 12f <= 320f);

        // Scale-to-fit avoids "..." when secondary fits at downscaled width
        static Vector2 MeasureScaledMastery(StructuredTextComposition c)
        {
            string[] lines = c.FullText.Split('\n');
            float maxW = 0f;
            int offset = 0;
            foreach (string line in lines)
            {
                float w = 0f;
                for (int i = 0; i < line.Length; i++)
                    w += c.GetRoleAt(offset + i) == FontRole.Secondary ? 12f * c.SecondaryScaleFactor : 12f;
                if (w > maxW) maxW = w;
                offset += line.Length + 1;
            }
            float h = lines.Length > 1 ? 30f + 24f * c.SecondaryScaleFactor : 34f;
            return new Vector2(maxW, h);
        }

        // "Tượng Vua người Lùn " (20*12=240) + "(Statue Of The Dwarf King)" (26*12*0.76=237) = 477 <= 500 -> full 1-line, NO "..."
        StructuredTextComposition? dwarfStatue = Phase3_AdditionalItemSurfacesPatch.BuildMasteryRewardTitleComposition(
            "Tượng Vua người Lùn",
            "Statue Of The Dwarf King",
            hideDuplicates: true,
            maxWidth: 500f,
            MeasureScaledMastery);
        Assert.NotNull(dwarfStatue);
        Assert.Equal("Tượng Vua người Lùn (Statue Of The Dwarf King)", dwarfStatue!.FullText);
        Assert.DoesNotContain("...", dwarfStatue.FullText);

        // Ultra-narrow maxWidth (310f): 0.68f 1-line still exceeds 310f -> switches cleanly to 2-line without parens!
        StructuredTextComposition? twoLine = Phase3_AdditionalItemSurfacesPatch.BuildMasteryRewardTitleComposition(
            "Tượng Vua người Lùn",
            "Statue Of The Dwarf King",
            hideDuplicates: true,
            maxWidth: 310f,
            MeasureScaledMastery,
            secondaryFirst: true);
        Assert.NotNull(twoLine);
        Assert.Equal("Statue Of The Dwarf King\nTượng Vua người Lùn", twoLine!.FullText);
        Assert.Equal(-14f, twoLine.DrawOffsetY);
        Assert.Equal(1f, twoLine.InterLinePadOverride);
        Assert.DoesNotContain("...", twoLine.FullText);

        // Tall font 2-line fallback: when 1.00/0.70 exceeds 58px height, second rung (0.86/0.66) fits without "..."
        static Vector2 MeasureTallMastery(StructuredTextComposition c)
        {
            string[] lines = c.FullText.Split('\n');
            float maxW = 0f;
            int offset = 0;
            foreach (string line in lines)
            {
                float w = 0f;
                for (int i = 0; i < line.Length; i++)
                {
                    float sc = c.GetRoleAt(offset + i) == FontRole.Secondary ? c.SecondaryScaleFactor : c.PrimaryScaleFactor;
                    w += 12f * sc;
                }
                if (w > maxW) maxW = w;
                offset += line.Length + 1;
            }
            float h = lines.Length > 1 ? 38f * c.PrimaryScaleFactor + 36f * c.SecondaryScaleFactor : 38f * c.PrimaryScaleFactor;
            return new Vector2(maxW, h);
        }

        StructuredTextComposition? tallTwoLine = Phase3_AdditionalItemSurfacesPatch.BuildMasteryRewardTitleComposition(
            "Tượng Vua người Lùn",
            "Statue Of The Dwarf King",
            hideDuplicates: true,
            maxWidth: 310f,
            MeasureTallMastery,
            secondaryFirst: false);
        Assert.NotNull(tallTwoLine);
        Assert.Equal("Tượng Vua người Lùn\nStatue Of The Dwarf King", tallTwoLine!.FullText);
        Assert.True(tallTwoLine.PrimaryScaleFactor < 1f);
        Assert.DoesNotContain("...", tallTwoLine.FullText);
    }

    [Fact]
    public void BuildPondTitleAndStatusCompositions_AnnotateFishAndRequestedItemCleanly()
    {
        StructuredTextComposition? pondTitle = Phase3_AdditionalItemSurfacesPatch.BuildPondTitleComposition(
            "Ao Cá Tầm",
            "Cá Tầm",
            "Sturgeon",
            hideDuplicates: true);

        Assert.NotNull(pondTitle);
        Assert.Equal("Ao Cá Tầm (Sturgeon)", pondTitle!.FullText);
        Assert.Equal(FontRole.Secondary, pondTitle.GetRoleAt("Ao Cá Tầm ".Length));

        StructuredTextComposition? status = Phase3_AdditionalItemSurfacesPatch.BuildPondStatusComposition(
            "Chúng tôi cần 2 Thạch anh!",
            new[] { ("Thạch anh", "Quartz"), ("Cá Tầm", "Sturgeon") },
            hideDuplicates: true,
            maxWidth: 260f,
            static c => c.FullText.Length * 10f);

        Assert.NotNull(status);
        Assert.Equal("Chúng tôi cần 2\nThạch anh (Quartz)!", status!.FullText);
        int secIdx = "Chúng tôi cần 2\nThạch anh ".Length;
        Assert.Equal(FontRole.Secondary, status.GetRoleAt(secIdx));
        Assert.Equal(FontRole.Primary, status.GetRoleAt(status.FullText.Length - 1));
    }

    [Fact]
    public void Phase3Finalizers_CleanlyDisposeActiveScope()
    {
        BilingualRenderScope.Reset();
        var ex = new InvalidOperationException("draw failed");

        foreach (Func<IDisposable?, Exception?, Exception?> finalizer in new Func<IDisposable?, Exception?, Exception?>[]
        {
            Phase3_AdditionalItemSurfacesPatch.ShopMenuDrawPatch.Finalizer,
            Phase3_AdditionalItemSurfacesPatch.FishingRodDrawPatch.Finalizer,
            Phase3_AdditionalItemSurfacesPatch.MasteryTrackerMenuDrawPatch.Finalizer,
            Phase3_AdditionalItemSurfacesPatch.PondQueryMenuDrawPatch.Finalizer
        })
        {
            IDisposable cookie = BilingualRenderScope.Begin();
            Assert.True(BilingualRenderScope.IsActive);
            Assert.Same(ex, finalizer(cookie, ex));
            Assert.False(BilingualRenderScope.IsActive);
        }
    }
}
