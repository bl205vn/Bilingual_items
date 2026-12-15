using System.Reflection;
using BilingualItems.Core.Fonts;
using BilingualItems.Patches;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley.Menus;
using StardewValley.Tools;
using Xunit;

namespace BilingualItems.Tests.Patches;

[Collection(BilingualStaticStateCollection.Name)]
public sealed class ItemHoverTests
{
    [Fact]
    public void PatchSignatureValidator_AndPrivateFields_MatchStardew1615()
    {
        IReadOnlyList<PatchTargetDescriptor> shopDescriptors = ShopMenuPatch.BuildDescriptors();
        IReadOnlyList<PatchTargetDescriptor> fishingDescriptors = FishingRodPatch.BuildDescriptors();
        IReadOnlyList<PatchTargetDescriptor> masteryDescriptors = MasteryTrackerMenuPatch.BuildDescriptors();
        IReadOnlyList<PatchTargetDescriptor> pondDescriptors = PondQueryMenuPatch.BuildDescriptors();

        Assert.Equal(2, shopDescriptors.Count);
        Assert.Single(fishingDescriptors);
        Assert.Single(masteryDescriptors);
        Assert.Single(pondDescriptors);

        var descriptors = new List<PatchTargetDescriptor>();
        descriptors.AddRange(shopDescriptors);
        descriptors.AddRange(fishingDescriptors);
        descriptors.AddRange(masteryDescriptors);
        descriptors.AddRange(pondDescriptors);
        Assert.Equal(5, descriptors.Count);

        foreach (PatchTargetDescriptor desc in descriptors)
        {
            bool valid = PatchSignatureValidator.TryValidateTarget(desc, out MethodInfo? target, out string? error);
            Assert.True(valid, error ?? $"Failed to validate {desc.Name}");
            Assert.NotNull(target);
        }

        Assert.True(ShopMenuPatch.IsShopStorageBound);
        Assert.True(ShopMenuPatch.IsConcessionDataBound);
        Assert.True(MasteryTrackerMenuPatch.AreMasteryFieldsBound);
        Assert.True(PondQueryMenuPatch.ArePondFieldsBound);
    }

    [Fact]
    public void BuildShopSellHoverComposition_StacksVerticalWithoutParensAndPreservesDescription()
    {
        // Simple stack hover: "Khoai tây x5"
        StructuredTextComposition? simple = ShopMenuPatch.BuildShopSellHoverComposition(
            "Khoai tây x5",
            "Khoai tây",
            "Potato",
            secondaryFirst: false,
            hideDuplicates: true);

        Assert.NotNull(simple);
        Assert.Equal("Khoai tây x5\nPotato", simple!.FullText);
        Assert.Equal(FontRole.Primary, simple.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, simple.GetRoleAt("Khoai tây x5\n".Length));

        // Museum-donatable hover with description suffix preserved below (SecondaryFirst swaps x2 onto prominent line 1)
        StructuredTextComposition? donatable = ShopMenuPatch.BuildShopSellHoverComposition(
            "Thạch anh x2\n\nGunther có thể biết thêm về thứ này.\n",
            "Thạch anh",
            "Quartz",
            secondaryFirst: true,
            hideDuplicates: true);

        Assert.NotNull(donatable);
        Assert.Equal("Quartz x2\nThạch anh\n\nGunther có thể biết thêm về thứ này.\n", donatable!.FullText);
        Assert.True(donatable.SwapRoleProminence);
        Assert.Equal((FontRole.Secondary, false), donatable.GetSpanAt(0));
        Assert.Equal((FontRole.Secondary, false), donatable.GetSpanAt("Quartz x2".Length - 1));
        Assert.Equal((FontRole.Primary, true), donatable.GetSpanAt("Quartz x2\n".Length));
        Assert.Equal((FontRole.Primary, false), donatable.GetSpanAt(donatable.FullText.Length - 2));

        // Duplicate, "???", and unmatched prefix return null
        Assert.Null(ShopMenuPatch.BuildShopSellHoverComposition(
            "Potato x1", "Potato", "potato", secondaryFirst: false, hideDuplicates: true));
        Assert.Null(ShopMenuPatch.BuildShopSellHoverComposition(
            "???", "???", "Secret", secondaryFirst: false, hideDuplicates: true));
        Assert.Null(ShopMenuPatch.BuildShopSellHoverComposition(
            "Unrelated text", "Khoai tây", "Potato", secondaryFirst: false, hideDuplicates: true));
    }

    [Fact]
    public void BuildFishPopupComposition_HybridOneLineThenTwoLineScaleLadderAndRespectsSpoilers()
    {
        // Stage 1: Short fish name fits cleanly on 1 line inside 268 x 52px
        StructuredTextComposition? carp = FishingCatchLayout.BuildFishPopupComposition(
            "Cá Chép",
            "Carp",
            secondaryFirst: false,
            hideDuplicates: true,
            maxWidth: 268f,
            static c => c.FullText.Split('\n').Max(l => l.Length * 10f));

        Assert.NotNull(carp);
        Assert.Equal("Cá Chép (Carp)", carp!.FullText);
        Assert.Equal((FontRole.Primary, false), carp.GetSpanAt(0));
        Assert.Equal((FontRole.Secondary, true), carp.GetSpanAt("Cá Chép ".Length));

        // SecondaryFirst on Stage 1 flips order and sets SwapRoleProminence
        StructuredTextComposition? swapped = FishingCatchLayout.BuildFishPopupComposition(
            "Cá Chép",
            "Carp",
            secondaryFirst: true,
            hideDuplicates: true,
            maxWidth: 268f,
            static c => c.FullText.Split('\n').Max(l => l.Length * 10f));
        Assert.NotNull(swapped);
        Assert.Equal("Carp (Cá Chép)", swapped!.FullText);
        Assert.True(swapped.SwapRoleProminence);
        Assert.Equal((FontRole.Secondary, false), swapped.GetSpanAt(0));
        Assert.Equal((FontRole.Primary, true), swapped.GetSpanAt("Carp ".Length));

        // Stage 2: Realistic longer fish ("Cá Hồi Cầu Vồng" / "Rainbow Trout") exceeds 1 line 268px
        // -> switches to scaled 2-line inside 268 x 52px WITHOUT "..." truncation!
        static (float Width, float VisualTop, float VisualBottom) MeasureScaledFish(StructuredTextComposition c)
        {
            string[] lines = c.FullText.Split('\n');
            float maxW = 0f;
            int off = 0;
            float inkH = 0f;
            for (int li = 0; li < lines.Length; li++)
            {
                float w = 0f;
                float maxSc = 0f;
                for (int ci = 0; ci < lines[li].Length; ci++)
                {
                    float sc = c.GetRoleAt(off + ci) == FontRole.Secondary ? c.SecondaryScaleFactor : c.PrimaryScaleFactor;
                    w += 11f * sc;
                    if (sc > maxSc) maxSc = sc;
                }
                if (w > maxW) maxW = w;
                if (li > 0) inkH += c.InterLinePadOverride ?? 1f;
                inkH += 24f * maxSc;
                off += lines[li].Length + 1;
            }
            return (maxW, 3f, 3f + inkH);
        }

        StructuredTextComposition? trout = FishingCatchLayout.BuildFishPopupComposition(
            "Cá Hồi Cầu Vồng",
            "Rainbow Trout",
            secondaryFirst: true,
            hideDuplicates: true,
            maxWidth: 268f,
            MeasureScaledFish);
        Assert.NotNull(trout);
        Assert.Equal("Rainbow Trout\nCá Hồi Cầu Vồng", trout!.FullText);
        Assert.DoesNotContain("...", trout.FullText);
        Assert.True(trout.UseTightOpticalStack);
        Assert.True(trout.SwapRoleProminence);
        var bounds = MeasureScaledFish(trout);
        Assert.True(bounds.Width <= 268f);
        Assert.True(bounds.VisualBottom - bounds.VisualTop <= FishingCatchLayout.FishPopupMaxInkHeight);

        // With a short ink body the wrapped name fits. A taller font must defer to vanilla.
        const string longName = "Extraordinarily Long Fish Secondary Name Beyond Everything";
        StructuredTextComposition? wrapped = FishingCatchLayout.BuildFishPopupComposition(
            "Cá Hồi",
            longName,
            secondaryFirst: false,
            hideDuplicates: true,
            maxWidth: 160f,
            c =>
            {
                var bounds = MeasureScaledFish(c);
                return (bounds.Width, 0f, (bounds.VisualBottom - bounds.VisualTop) * 0.6f);
            });
        Assert.NotNull(wrapped);
        Assert.DoesNotContain("...", wrapped!.FullText);
        Assert.Contains("Cá Hồi", wrapped.FullText);
        Assert.Contains("Everything", wrapped.FullText);
        Assert.True(MeasureScaledFish(wrapped).Width <= 160f);
        Assert.Null(FishingCatchLayout.BuildFishPopupComposition(
            "Cá Hồi", longName, false, true, 160f, MeasureScaledFish));

        // "???" spoiler lock & duplicates
        Assert.Null(FishingCatchLayout.BuildFishPopupComposition("???", "Carp", false, true, 268f));
        Assert.Null(FishingCatchLayout.BuildFishPopupComposition("Carp", "carp", false, true, 268f));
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
        Assert.Equal(expectedId, MasteryTrackerMenuPatch.TryResolveMasteryRewardItemId(hoverText));
    }

    [Fact]
    public void TryResolveMasteryRewardItemId_ReturnsNullForUnknownText_AndBuildTitleClampsWidth()
    {
        Assert.Null(MasteryTrackerMenuPatch.TryResolveMasteryRewardItemId(null));
        Assert.Null(MasteryTrackerMenuPatch.TryResolveMasteryRewardItemId("Farming Mastery"));

        StructuredTextComposition? title = MasteryTrackerMenuPatch.BuildMasteryRewardTitleComposition(
            "Lưỡi hái Iridium",
            "Iridium Scythe",
            hideDuplicates: true,
            maxWidth: 600f,
            static c => new Vector2(c.FullText.Length * 12f, 36f));

        Assert.NotNull(title);
        Assert.Equal("Lưỡi hái Iridium (Iridium Scythe)", title!.FullText);

        StructuredTextComposition? wrapped = MasteryTrackerMenuPatch.BuildMasteryRewardTitleComposition(
            "Tượng Ban Phước",
            "Very Long Statue Of Blessings Name",
            hideDuplicates: true,
            maxWidth: 320f,
            static c =>
            {
                string[] lines = c.FullText.Split('\n');
                float maxW = lines.Max(l => l.Length * 12f);
                return new Vector2(maxW, lines.Length * 18f);
            });
        Assert.NotNull(wrapped);
        Assert.DoesNotContain("...", wrapped!.FullText);
        Assert.Contains("\n", wrapped.FullText);
        Assert.Contains("Tượng Ban Phước", wrapped.FullText);
        Assert.Contains("Blessings Name", wrapped.FullText);
        Assert.True(wrapped.FullText.Split('\n').Max(l => l.Length * 12f) <= 320f);
        Assert.Null(MasteryTrackerMenuPatch.BuildMasteryRewardTitleComposition(
            "Tượng Ban Phước", "Very Long Statue Of Blessings Name", true, 320f,
            c => new Vector2(c.FullText.Split('\n').Max(l => l.Length * 12f), c.FullText.Split('\n').Length * 24f)));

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
        StructuredTextComposition? dwarfStatue = MasteryTrackerMenuPatch.BuildMasteryRewardTitleComposition(
            "Tượng Vua người Lùn",
            "Statue Of The Dwarf King",
            hideDuplicates: true,
            maxWidth: 500f,
            MeasureScaledMastery);
        Assert.NotNull(dwarfStatue);
        Assert.Equal("Tượng Vua người Lùn (Statue Of The Dwarf King)", dwarfStatue!.FullText);
        Assert.DoesNotContain("...", dwarfStatue.FullText);

        // Ultra-narrow maxWidth (310f): 0.68f 1-line still exceeds 310f -> switches cleanly to 2-line without parens!
        StructuredTextComposition? twoLine = MasteryTrackerMenuPatch.BuildMasteryRewardTitleComposition(
            "Tượng Vua người Lùn",
            "Statue Of The Dwarf King",
            hideDuplicates: true,
            maxWidth: 310f,
            MeasureScaledMastery,
            secondaryFirst: true);
        Assert.NotNull(twoLine);
        Assert.Equal("Statue Of The Dwarf King\nTượng Vua người Lùn", twoLine!.FullText);
        Assert.Equal(-14f, twoLine.DrawOffsetY);
        Assert.Equal(2f, twoLine.InterLinePadOverride);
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

        StructuredTextComposition? tallTwoLine = MasteryTrackerMenuPatch.BuildMasteryRewardTitleComposition(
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

        // MasteryTrackerMenu width=800 allocates width-200=600px for labels; reward titles match that 600px budget so long names don't hug the right bevel.
        Assert.Equal(600, MasteryTrackerMenuPatch.ComputeMasteryTitleMaxWidth(800));
    }

    [Fact]
    public void BuildPondTitleAndStatusCompositions_AnnotateFishAndRequestedItemCleanly()
    {
        StructuredTextComposition? pondTitle = PondQueryMenuPatch.BuildPondTitleComposition(
            "Ao Cá Tầm",
            "Cá Tầm",
            "Sturgeon",
            hideDuplicates: true);

        Assert.NotNull(pondTitle);
        Assert.Equal("Ao Cá Tầm (Sturgeon)", pondTitle!.FullText);
        Assert.Equal(FontRole.Secondary, pondTitle.GetRoleAt("Ao Cá Tầm ".Length));

        StructuredTextComposition? status = PondQueryMenuPatch.BuildPondStatusComposition(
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

        StructuredTextComposition? swappedPondTitle = PondQueryMenuPatch.BuildPondTitleComposition(
            "Ao Cá Tầm",
            "Cá Tầm",
            "Sturgeon",
            hideDuplicates: true,
            secondaryFirst: true);
        Assert.NotNull(swappedPondTitle);
        Assert.Equal("Ao Sturgeon (Cá Tầm)", swappedPondTitle!.FullText);
        Assert.True(swappedPondTitle.SwapRoleProminence);
        Assert.Equal((FontRole.Secondary, false), swappedPondTitle.GetSpanAt("Ao ".Length));
        Assert.Equal((FontRole.Primary, true), swappedPondTitle.GetSpanAt("Ao Sturgeon ".Length));

        // Unwrapped status text (before Game1.parseText inserts stale pre-bilingual newlines) wraps cleanly without orphan tail splits.
        StructuredTextComposition? longStatus = PondQueryMenuPatch.BuildPondStatusComposition(
            "Cá Tầm trong ao này sẽ thấy hạnh phúc nếu bạn mang cho chúng Hoàng ngọc được không?",
            new[] { ("Hoàng ngọc", "Topaz"), ("Cá Tầm", "Sturgeon") },
            hideDuplicates: true,
            maxWidth: 420f,
            static c => c.FullText.Length * 10f);
        Assert.NotNull(longStatus);
        foreach (string line in longStatus!.FullText.Split('\n'))
        {
            Assert.False(string.IsNullOrWhiteSpace(line));
            Assert.Equal(line.TrimEnd(), line);
        }
        Assert.Contains("Hoàng ngọc (Topaz)", longStatus.FullText);
    }

    [Fact]
    public void Phase3Finalizers_CleanlyDisposeActiveScope()
    {
        BilingualRenderScope.Reset();
        var ex = new InvalidOperationException("draw failed");

        foreach (Func<IDisposable?, Exception?, Exception?> finalizer in new Func<IDisposable?, Exception?, Exception?>[]
        {
            ShopMenuPatch.ShopMenuDrawPatch.Finalizer,
            FishingRodPatch.FishingRodDrawPatch.Finalizer,
            MasteryTrackerMenuPatch.MasteryTrackerMenuDrawPatch.Finalizer,
            PondQueryMenuPatch.PondQueryMenuDrawPatch.Finalizer
        })
        {
            IDisposable cookie = BilingualRenderScope.Begin();
            Assert.True(BilingualRenderScope.IsActive);
            Assert.Same(ex, finalizer(cookie, ex));
            Assert.False(BilingualRenderScope.IsActive);
        }
    }
}
