using System.Reflection;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using BilingualItems.Patches;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;
using Xunit;
using Object = StardewValley.Object;

namespace BilingualItems.Tests.Patches;

[Collection(BilingualStaticStateCollection.Name)]
public sealed class PipelineC_DirectDrawTests
{
    private static SourceCatalog BuildTestCatalog()
    {
        var catalog = new SourceCatalog(null, string.Empty);

        catalog.ExternalRegistry.RegisterModTranslations("Test.ViPack", new Dictionary<string, string>
        {
            ["Strings/Objects:388_Name@vi"] = "Gỗ",
            ["Strings/Objects:390_Name@vi"] = "Đá",
            ["Strings/Objects:24_Name@vi"] = "Củ cải trắng siêu dài để kiểm tra cắt chữ",
            ["Strings/Objects:258_Name@vi"] = "Việt quất"
        },
        new SourceDescriptor
        {
            Id = SourceId.Parse("api:Test.ViPack:vi"),
            DisplayName = "Test VI",
            LanguageCode = "vi",
            PackId = "Test.ViPack"
        });

        catalog.ExternalRegistry.RegisterModTranslations("Test.En", new Dictionary<string, string>
        {
            ["Strings/Objects:388_Name@en"] = "Wood",
            ["Strings/Objects:390_Name@en"] = "Stone",
            ["Strings/Objects:433_Name@en"] = "Coffee Bean",
            ["Strings/Objects:433_Name@default"] = "Coffee Bean",
            ["Strings/Objects:74_Name@en"] = "Prismatic Shard"
        });

        return catalog;
    }

    [Fact]
    public void Stardew1615_ReflectionSignatures_And_PatchHandlers_AreValid()
    {
        var descriptors = new PatchTargetDescriptor[]
        {
            new(
                "CraftingRecipe.drawRecipeDescription",
                typeof(CraftingRecipe),
                nameof(CraftingRecipe.drawRecipeDescription),
                new[] { typeof(SpriteBatch), typeof(Vector2), typeof(int), typeof(IList<Item>) },
                typeof(PipelineC_CraftingRecipePatch.DrawRecipeDescriptionPatch),
                HasPrefix: true,
                HasPostfix: true,
                HasFinalizer: true),

            new(
                "CarpenterMenu.draw",
                typeof(CarpenterMenu),
                nameof(CarpenterMenu.draw),
                new[] { typeof(SpriteBatch) },
                typeof(PipelineC_CarpenterMenuPatch.CarpenterDrawPatch),
                HasPrefix: true,
                HasPostfix: true,
                HasFinalizer: true),

            new(
                "HUDMessage.draw",
                typeof(HUDMessage),
                nameof(HUDMessage.draw),
                new[] { typeof(SpriteBatch), typeof(int), typeof(int).MakeByRefType() },
                typeof(PipelineC_HudMessagePatch.HudMessageDrawPatch),
                HasPrefix: true,
                HasPostfix: true,
                HasFinalizer: true)
        };

        foreach (PatchTargetDescriptor desc in descriptors)
        {
            bool valid = PatchSignatureValidator.TryValidateTarget(desc, out MethodInfo? target, out string? error);
            Assert.True(valid, error ?? $"Failed to validate {desc.Name}");
            Assert.NotNull(target);
        }

        MethodInfo? forItemGained = typeof(HUDMessage).GetMethod(
            nameof(HUDMessage.ForItemGained),
            BindingFlags.Public | BindingFlags.Static,
            binder: null,
            types: new[] { typeof(Item), typeof(int), typeof(string) },
            modifiers: null);
        Assert.NotNull(forItemGained);
        Assert.Equal(typeof(HUDMessage), forItemGained!.ReturnType);
    }

    [Fact]
    public void CraftingRecipe_BuildClampedCompactIngredient_ClampsWithEllipsisAndPreservesRoleSpans()
    {
        static float MonospaceWidth(string s) => s.Length * 10f;

        // Fits completely
        StructuredTextComposition? full = PipelineC_CraftingRecipePatch.BuildClampedCompactIngredient(
            "Wood", "Gỗ", maxWidth: 200f, MonospaceWidth, hideDuplicates: true);
        Assert.NotNull(full);
        Assert.Equal("Wood (Gỗ)", full!.FullText);
        Assert.Equal(FontRole.Primary, full.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, full.GetRoleAt("Wood ".Length));
        Assert.Equal(FontRole.Secondary, full.GetRoleAt(full.FullText.Length - 1));

        // Narrower width now switches to 2-line / wrapped composition without "..."
        StructuredTextComposition? wrapped = PipelineC_CraftingRecipePatch.BuildClampedCompactIngredient(
            "Parsnip", "Củ cải trắng rất dài", maxWidth: 190f, MonospaceWidth, hideDuplicates: true);
        Assert.NotNull(wrapped);
        Assert.DoesNotContain("...", wrapped!.FullText);

        // Non-advanced CraftingRecipe tooltip (width=388) divider spans 324px from ingredient text start; budget stays strictly inside (316px).
        Assert.Equal(316f, PipelineC_CraftingRecipePatch.ComputeMaxIngredientWidth(388, showAdvancedCraftingInformation: false));
        Assert.Equal(252f, PipelineC_CraftingRecipePatch.ComputeMaxIngredientWidth(388, showAdvancedCraftingInformation: true));
        Assert.Contains("Parsnip", wrapped.FullText);
        Assert.Contains("Củ cải trắng", wrapped.FullText);

        int secStart = wrapped.FullText.IndexOf('\n') + 1;
        Assert.True(secStart > 0);
        Assert.Equal(FontRole.Primary, wrapped.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, wrapped.GetRoleAt(secStart));

        // Even at very narrow width (90f), wraps graphemes cleanly without returning null or "..."
        StructuredTextComposition? veryNarrow = PipelineC_CraftingRecipePatch.BuildClampedCompactIngredient(
            "Parsnip", "Củ cải trắng", maxWidth: 90f, MonospaceWidth, hideDuplicates: true);
        Assert.NotNull(veryNarrow);
        Assert.DoesNotContain("...", veryNarrow!.FullText);
        Assert.True(veryNarrow.FullText.Split('\n').Max(l => MonospaceWidth(l)) <= 90f);

        // Duplicate suppression and spoiler guard
        Assert.Null(PipelineC_CraftingRecipePatch.BuildClampedCompactIngredient(
            "Coffee Bean", "coffee bean", maxWidth: 300f, MonospaceWidth, hideDuplicates: true));
        Assert.NotNull(PipelineC_CraftingRecipePatch.BuildClampedCompactIngredient(
            "Coffee Bean", "coffee bean", maxWidth: 300f, MonospaceWidth, hideDuplicates: false));
        Assert.Null(PipelineC_CraftingRecipePatch.BuildClampedCompactIngredient(
            "???", "Mystery", maxWidth: 300f, MonospaceWidth, hideDuplicates: true));
    }

    [Fact]
    public void CraftingRecipe_BuildClampedCompactComposition_PrefersScaledFitBeforeEllipsis()
    {
        static Vector2 MeasureScaled(StructuredTextComposition c)
        {
            float width = 0f;
            for (int i = 0; i < c.FullText.Length; i++)
            {
                float charW = c.GetRoleAt(i) == FontRole.Secondary ? 10f * c.SecondaryScaleFactor : 10f;
                width += charW;
            }
            return new Vector2(width, 24f);
        }

        // Full width of "Parsnip (Sweet Potato)" = 8*10 + 14*10 = 220; with maxWidth = 190:
        // scale 0.75 => 80 + 14*7.5 = 185 <= 190 -> keeps full name with ZERO "..."!
        StructuredTextComposition? shrunk = PipelineC_CraftingRecipePatch.BuildClampedCompactComposition(
            "Parsnip", "Sweet Potato", maxWidth: 190f, MeasureScaled, hideDuplicates: true);

        Assert.NotNull(shrunk);
        Assert.Equal("Parsnip (Sweet Potato)", shrunk!.FullText);
        Assert.Equal(0.75f, shrunk.SecondaryScaleFactor);
        Assert.DoesNotContain("...", shrunk.FullText);

        // If maxWidth is tighter (e.g. 140), switches to 2-line / wrapped fit with zero "..."
        StructuredTextComposition? wrappedTight = PipelineC_CraftingRecipePatch.BuildClampedCompactComposition(
            "Parsnip", "Sweet Potato", maxWidth: 140f,
            c =>
            {
                string[] lines = c.FullText.Split('\n');
                float maxW = 0f;
                int offset = 0;
                foreach (string line in lines)
                {
                    float lw = 0f;
                    for (int i = 0; i < line.Length; i++)
                    {
                        FontRole r = c.GetRoleAt(offset + i);
                        lw += r == FontRole.Secondary ? 10f * c.SecondaryScaleFactor : 10f * c.PrimaryScaleFactor;
                    }
                    if (lw > maxW) maxW = lw;
                    offset += line.Length + 1;
                }
                return new Vector2(maxW, lines.Length * 24f);
            },
            hideDuplicates: true);
        Assert.NotNull(wrappedTight);
        Assert.DoesNotContain("...", wrappedTight!.FullText);
        Assert.Contains("Parsnip", wrappedTight.FullText);
        Assert.Contains("Sweet", wrappedTight.FullText);
        Assert.Contains("Potato", wrappedTight.FullText);

        // Whole-row scaling test for CraftingRecipe 36px rows:
        // "Parsnip " (80) + "(Sweet Potato)" (140) -> at (0.78, 0.68) = 62.4 + 95.2 = 157.6 <= 165 -> fits FULL without "..."!
        static Vector2 MeasureBothScaled(StructuredTextComposition c)
        {
            float width = 0f;
            for (int i = 0; i < c.FullText.Length; i++)
            {
                float charW = c.GetRoleAt(i) == FontRole.Secondary
                    ? 10f * c.SecondaryScaleFactor
                    : 10f * c.PrimaryScaleFactor;
                width += charW;
            }
            return new Vector2(width, 24f * c.PrimaryScaleFactor);
        }

        StructuredTextComposition? wholeRowScaled = PipelineC_CraftingRecipePatch.BuildClampedCompactComposition(
            "Parsnip", "Sweet Potato", maxWidth: 165f, MeasureBothScaled, hideDuplicates: true);
        Assert.NotNull(wholeRowScaled);
        Assert.Equal("Parsnip (Sweet Potato)", wholeRowScaled!.FullText);
        Assert.True(wholeRowScaled.PrimaryScaleFactor < 1f);
        Assert.DoesNotContain("...", wholeRowScaled.FullText);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("-2")]
    [InlineData("-3")]
    [InlineData("-4")]
    [InlineData("-5")]
    [InlineData("-6")]
    [InlineData("-777")]
    public void CraftingRecipe_NegativeCategoryKeys_AreSkippedUnlessResolved(string categoryKey)
    {
        SourceCatalog catalog = BuildTestCatalog();
        using var resolver = new ItemNameResolver(catalog);
        SourceId viSource = SourceId.Parse("api:Test.ViPack:vi");

        string? unresolved = PipelineC_CraftingRecipePatch.ResolveIngredientSecondary(
            categoryKey, resolver, viSource, fallbackToVanillaEnglish: true);
        Assert.Null(unresolved);

        // When explicitly mapped in catalog, negative category keys can still resolve.
        catalog.ExternalRegistry.RegisterModTranslations("Test.CatOverride", new Dictionary<string, string>
        {
            [$"Item:(O){categoryKey}@vi"] = "Nguyên liệu nhóm"
        },
        new SourceDescriptor
        {
            Id = SourceId.Parse("api:Test.CatOverride:vi"),
            DisplayName = "Cat Override",
            LanguageCode = "vi",
            PackId = "Test.CatOverride"
        });
        resolver.InvalidateCache();

        string? resolved = PipelineC_CraftingRecipePatch.ResolveIngredientSecondary(
            categoryKey, resolver, SourceId.Parse("api:Test.CatOverride:vi"), fallbackToVanillaEnglish: false);
        Assert.Equal("Nguyên liệu nhóm", resolved);
    }

    [Theory]
    [InlineData("-1", "CraftingRecipe.cs.568", "Rau củ", "Vegetable")]
    [InlineData("-2", "CraftingRecipe.cs.569", "Khoáng sản", "Mineral")]
    [InlineData("-3", "CraftingRecipe.cs.570", "Vật phẩm nhặt", "Forage")]
    [InlineData("-4", "CraftingRecipe.cs.571", "Cá (Bất kỳ)", "Fish (Any)")]
    [InlineData("-5", "CraftingRecipe.cs.572", "Trứng (Bất kỳ)", "Egg (Any)")]
    [InlineData("-6", "CraftingRecipe.cs.573", "Sữa (Bất kỳ)", "Milk (Any)")]
    [InlineData("-777", "CraftingRecipe.cs.574", "Hạt giống hoang dã", "Wild Seeds")]
    public void CraftingRecipe_AllSevenNegativeCategoryKeys_ResolveViaCatalogAndFormatCleanly(
        string categoryKey,
        string csKey,
        string viLabel,
        string enLabel)
    {
        var catalog = new SourceCatalog(null, string.Empty);
        catalog.ExternalRegistry.RegisterModTranslations("Test.ViNeg", new Dictionary<string, string>
        {
            [$"Strings/StringsFromCSFiles:{csKey}@vi"] = viLabel
        },
        new SourceDescriptor
        {
            Id = SourceId.Parse("api:Test.ViNeg:vi"),
            DisplayName = "Test VI",
            LanguageCode = "vi",
            PackId = "Test.ViNeg"
        });
        catalog.ExternalRegistry.RegisterModTranslations("Test.EnNeg", new Dictionary<string, string>
        {
            [$"Strings/StringsFromCSFiles:{csKey}@en"] = enLabel
        });

        using var resolver = new ItemNameResolver(catalog);
        SourceId enSource = SourceId.VanillaEnglish;
        string? sec = PipelineC_CraftingRecipePatch.ResolveIngredientSecondary(categoryKey, resolver, enSource, fallbackToVanillaEnglish: true, catalog);
        Assert.Equal(enLabel, sec);
        Assert.True(PipelineC_CraftingRecipePatch.IsNegativeCategoryKey(categoryKey));

        StructuredTextComposition? compFalse = PipelineC_CraftingRecipePatch.BuildNegativeCategoryIngredientComposition(
            viLabel, sec, maxWidth: 400f, c => new Vector2(c.FullText.Length * 10f, 24f), hideDuplicates: true, secondaryFirst: false);
        Assert.NotNull(compFalse);

        StructuredTextComposition? compTrue = PipelineC_CraftingRecipePatch.BuildNegativeCategoryIngredientComposition(
            viLabel, sec, maxWidth: 400f, c => new Vector2(c.FullText.Length * 10f, 24f), hideDuplicates: true, secondaryFirst: true);
        Assert.NotNull(compTrue);
        Assert.True(compTrue!.SwapRoleProminence);

        if (categoryKey is "-4" or "-5" or "-6")
        {
            Assert.Contains(" / ", compFalse!.FullText);
            Assert.EndsWith("(Bất kỳ)", compFalse.FullText);
            Assert.DoesNotContain("(Any)", compFalse.FullText);

            Assert.Contains(" / ", compTrue.FullText);
            Assert.EndsWith("(Any)", compTrue.FullText);
            Assert.DoesNotContain("(Bất kỳ)", compTrue.FullText);
        }
        else
        {
            Assert.Equal($"{viLabel} / {enLabel}", compFalse!.FullText);
            Assert.Equal($"{enLabel} / {viLabel}", compTrue.FullText);
        }
    }

    [Fact]
    public void CraftingRecipe_NegativeCategoryAndCompact_HandleFullwidthParensAndSecondaryFirstOrder()
    {
        // Fullwidth Japanese parens: "Trứng (Bất kỳ)" + "卵（任意）" -> "Trứng / 卵 (Bất kỳ)" / "卵 / Trứng （任意）"
        StructuredTextComposition? jpFalse = PipelineC_CraftingRecipePatch.BuildNegativeCategoryIngredientComposition(
            "Trứng (Bất kỳ)", "卵（任意）", maxWidth: 400f, c => new Vector2(c.FullText.Length * 10f, 24f), hideDuplicates: true, secondaryFirst: false);
        Assert.Equal("Trứng / 卵 (Bất kỳ)", jpFalse!.FullText);

        StructuredTextComposition? jpTrue = PipelineC_CraftingRecipePatch.BuildNegativeCategoryIngredientComposition(
            "Trứng (Bất kỳ)", "卵（任意）", maxWidth: 400f, c => new Vector2(c.FullText.Length * 10f, 24f), hideDuplicates: true, secondaryFirst: true);
        Assert.Equal("卵 / Trứng （任意）", jpTrue!.FullText);
        Assert.True(jpTrue.SwapRoleProminence);

        // Normal compact ingredient with SecondaryFirst=true puts secondary outside parens and primary inside parens
        StructuredTextComposition? swapped = PipelineC_CraftingRecipePatch.BuildClampedCompactIngredient(
            "Gỗ", "Wood", maxWidth: 200f, s => s.Length * 10f, hideDuplicates: true, secondaryFirst: true);
        Assert.NotNull(swapped);
        Assert.Equal("Wood (Gỗ)", swapped!.FullText);
        Assert.True(swapped.SwapRoleProminence);
        Assert.Equal((FontRole.Secondary, false), swapped.GetSpanAt(0));
        Assert.Equal((FontRole.Primary, true), swapped.GetSpanAt("Wood ".Length));
    }

    [Fact]
    public void CraftingRecipe_ResolveIngredientSecondary_FallsBackToVanillaEnglish()
    {
        SourceCatalog catalog = BuildTestCatalog();
        using var resolver = new ItemNameResolver(catalog);
        SourceId viSource = SourceId.Parse("api:Test.ViPack:vi");

        Assert.Equal("Gỗ", PipelineC_CraftingRecipePatch.ResolveIngredientSecondary("388", resolver, viSource, fallbackToVanillaEnglish: true));
        Assert.Equal("Prismatic Shard", PipelineC_CraftingRecipePatch.ResolveIngredientSecondary("74", resolver, viSource, fallbackToVanillaEnglish: true));
        Assert.Null(PipelineC_CraftingRecipePatch.ResolveIngredientSecondary("74", resolver, viSource, fallbackToVanillaEnglish: false));
    }

    [Fact]
    public void CarpenterMenu_BuildCarpenterIngredientComposition_Respects66pxHeightBoundAndSecondaryFirst()
    {
        // Uniform 2-line vertical layout: even short ingredients stack on 2 lines cleanly without parentheses
        StructuredTextComposition? shortStacked = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Đá", "Stone", secondaryFirst: false, hideDuplicates: true, measuredTwoLineHeight: 62f, maxWidth: 340f);
        Assert.NotNull(shortStacked);
        Assert.Equal("Đá\nStone", shortStacked!.FullText);
        Assert.DoesNotContain("(", shortStacked.FullText);
        Assert.Equal(FontRole.Primary, shortStacked.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, shortStacked.GetRoleAt("Đá\n".Length));

        static (float, float, float) LargeBounds(StructuredTextComposition c) => (100f, 0f, 72f * c.PrimaryScaleFactor);
        var large = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Đá", "Stone", true, true, LargeBounds, 60f, 340f, false);
        var small = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Đá", "Stone", true, true, c => (100f, 0f, 50f * c.PrimaryScaleFactor), 60f, 340f, false, LargeBounds);
        Assert.NotNull(large);
        Assert.NotNull(small);
        Assert.True(large!.SecondaryScaleFactor < 1f);
        Assert.Equal(large.SecondaryScaleFactor, small!.SecondaryScaleFactor);

        // Long 1-line name ("Thạch anh Tinh luyện (Refined Quartz)") exceeds maxWidth -> proportional 2-line within 66px
        StructuredTextComposition? twoLinePrimaryFirst = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Thạch anh Tinh luyện",
            "Refined Quartz",
            secondaryFirst: false,
            hideDuplicates: true,
            measuredTwoLineHeight: 62f,
            maxRowHeight: 66f,
            maxWidth: 340f,
            measureWidth: s => s.Length * 12f);
        Assert.NotNull(twoLinePrimaryFirst);
        Assert.Equal("Thạch anh Tinh luyện\nRefined Quartz", twoLinePrimaryFirst!.FullText);
        Assert.Equal(FontRole.Primary, twoLinePrimaryFirst.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, twoLinePrimaryFirst.GetRoleAt("Thạch anh Tinh luyện\n".Length));
        Assert.True(twoLinePrimaryFirst.UseTightOpticalStack);
        Assert.Equal(PipelineC_CarpenterMenuPatch.CompactTwoLineInterLinePad, twoLinePrimaryFirst.InterLinePadOverride);
        Assert.Equal(1.00f, twoLinePrimaryFirst.PrimaryScaleFactor, precision: 2);
        Assert.Equal(1.00f, twoLinePrimaryFirst.SecondaryScaleFactor, precision: 2);
        Assert.Equal(-19f, twoLinePrimaryFirst.DrawOffsetY, precision: 1);

        // SecondaryFirst inverts 2-line order and keeps roles anchored; steps cleanly to 0.94x when 68 slightly exceeds 66px
        StructuredTextComposition? twoLineSecondaryFirst = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Thạch anh Tinh luyện",
            "Refined Quartz",
            secondaryFirst: true,
            hideDuplicates: true,
            measuredTwoLineHeight: 68f,
            maxRowHeight: 66f,
            maxWidth: 340f,
            measureWidth: s => s.Length * 12f);
        Assert.NotNull(twoLineSecondaryFirst);
        Assert.Equal("Refined Quartz\nThạch anh Tinh luyện", twoLineSecondaryFirst!.FullText);
        Assert.Equal(FontRole.Secondary, twoLineSecondaryFirst.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, twoLineSecondaryFirst.GetRoleAt("Refined Quartz\n".Length));
        Assert.Equal(PipelineC_CarpenterMenuPatch.CompactTwoLineFallbackSecondaryScale, twoLineSecondaryFirst.SecondaryScaleFactor);

        // If 2-line height STILL exceeds 66px on every rung (110 * 0.64 > 66) -> return null (vanilla primary only, zero parens fallback)
        StructuredTextComposition? heightOverflow = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Hardwood",
            "Gỗ cứng rất dài vượt quá chiều rộng",
            secondaryFirst: true,
            hideDuplicates: true,
            measuredTwoLineHeight: 110f,
            maxRowHeight: 66f,
            maxWidth: 220f,
            measureWidth: s => s.Length * 10f);
        Assert.Null(heightOverflow);

        // Both primary & secondary overflowing width wrap onto multiple lines cleanly without "..." or parentheses!
        StructuredTextComposition? bothWrapped = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Thạch anh Siêu dài Tiếng Việt",
            "VeryLongSecondaryMaterialNameHere",
            secondaryFirst: false,
            hideDuplicates: true,
            c =>
            {
                string[] lines = c.FullText.Split('\n');
                float maxW = lines.Max(l => l.Length * 12f);
                return new Vector2(maxW, lines.Length > 1 ? 54f : 32f);
            },
            maxRowHeight: 66f,
            maxWidth: 200f);
        Assert.NotNull(bothWrapped);
        Assert.Contains("\n", bothWrapped!.FullText);
        Assert.DoesNotContain("(", bothWrapped.FullText);
        Assert.DoesNotContain("...", bothWrapped.FullText);
        string[] wrappedLines = bothWrapped.FullText.Split('\n');
        Assert.True(wrappedLines.Max(l => l.Length * 12f) <= 200f);

        // Duplicate and "???" guards
        Assert.Null(PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Wood", "wood", secondaryFirst: false, hideDuplicates: true, measuredTwoLineHeight: 50f));
        Assert.Null(PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "???", "Wood", secondaryFirst: false, hideDuplicates: true, measuredTwoLineHeight: 50f));

        // 2-line with long secondary string wraps secondary cleanly while preserving all text (zero "...")
        StructuredTextComposition? wideTwoLineWrapped = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Stone",
            "Very Long Secondary Material Name",
            secondaryFirst: false,
            hideDuplicates: true,
            c =>
            {
                string[] lines = c.FullText.Split('\n');
                float maxW = lines.Max(l => l.Length * 12f);
                return new Vector2(maxW, lines.Length > 1 ? 56f : 32f);
            },
            maxRowHeight: 66f,
            maxWidth: 200f);
        Assert.NotNull(wideTwoLineWrapped);
        Assert.Contains("\n", wideTwoLineWrapped!.FullText);
        Assert.StartsWith("Stone\n", wideTwoLineWrapped.FullText);
        Assert.DoesNotContain("...", wideTwoLineWrapped.FullText);
        Assert.Contains("Material", wideTwoLineWrapped.FullText);
        Assert.True(wideTwoLineWrapped.FullText.Split('\n').Max(l => l.Length * 12f) <= 200f);

        Assert.Null(PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Stone",
            "Đá",
            secondaryFirst: false,
            hideDuplicates: true,
            c => new Vector2(100f, 70f),
            maxRowHeight: 66f,
            maxWidth: 300f));

        // Tall Kou.ViethoaSV dialogueFont regression (Image 1: Slime Hutch):
        // When InkBottom = 42px (accents like Tinh luyện / Iridium), 1.0x two-line exceeds 66px, so progressive
        // ladder downscales both lines slightly to fit inside 66px height & 300px width WITHOUT "..." and WITHOUT dropping secondary!
        static Vector2 MeasureTallViDialogue(StructuredTextComposition c)
        {
            string[] lines = c.FullText.Split('\n');
            float maxW = 0f;
            int off = 0;
            float visualBottom = 0f;
            float y = 0f;
            for (int li = 0; li < lines.Length; li++)
            {
                string line = lines[li];
                float w = 0f;
                float maxScale = 0f;
                for (int ci = 0; ci < line.Length; ci++)
                {
                    float sc = c.GetRoleAt(off + ci) == FontRole.Secondary ? c.SecondaryScaleFactor : c.PrimaryScaleFactor;
                    w += 13f * sc;
                    if (sc > maxScale) maxScale = sc;
                }
                if (w > maxW) maxW = w;
                float inkBottom = 42f * maxScale;
                visualBottom = y + inkBottom;
                y += MathF.Ceiling(inkBottom + (c.InterLinePadOverride ?? 2f));
                off += line.Length + 1;
            }
            return new Vector2(maxW, visualBottom);
        }

        StructuredTextComposition? quartz = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Thạch anh Tinh luyện",
            "Refined Quartz",
            secondaryFirst: false,
            hideDuplicates: true,
            MeasureTallViDialogue,
            maxRowHeight: 66f,
            maxWidth: 300f);
        Assert.NotNull(quartz);
        Assert.Equal("Thạch anh Tinh luyện\nRefined Quartz", quartz!.FullText);
        Assert.True(quartz.PrimaryScaleFactor < 1f);
        Assert.DoesNotContain("...", quartz.FullText);

        StructuredTextComposition? iridium = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Thỏi Iridium",
            "Iridium Bar",
            secondaryFirst: false,
            hideDuplicates: true,
            MeasureTallViDialogue,
            maxRowHeight: 66f,
            maxWidth: 300f);
        Assert.NotNull(iridium);
        Assert.Equal("Thỏi Iridium\nIridium Bar", iridium!.FullText);
        Assert.True(iridium.PrimaryScaleFactor < 1f);
        Assert.DoesNotContain("...", iridium.FullText);

        // Wizard MagicalConstruction subtracts 4px shadow clearance once (66 - 4 = 62 -> accepts a 60px 2-line row cleanly).
        StructuredTextComposition? wizardRow = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Tinh thể Đất",
            "Earth Crystal",
            secondaryFirst: false,
            hideDuplicates: true,
            c => new Vector2(180f, 60f),
            maxRowHeight: 66f,
            maxWidth: 300f,
            isMagical: true);
        Assert.NotNull(wizardRow);
        Assert.Equal("Tinh thể Đất\nEarth Crystal", wizardRow!.FullText);

        // Large mode (1.22x secondary) on tall Vietnamese font still fits via proportional rung + optical ink bounds instead of dropping to null!
        StructuredTextComposition? largeModeWizard = PipelineC_CarpenterMenuPatch.BuildCarpenterIngredientComposition(
            "Thỏi Iridium",
            "Iridium Bar",
            secondaryFirst: false,
            hideDuplicates: true,
            c =>
            {
                // CapTop=7, InkBottom=34 -> real ink = 27 per line; Large line 2 = 27*1.22 = 33 -> total ~ 27*sc + 2 + 33*sc
                float sc = c.PrimaryScaleFactor;
                float top = 7f * sc;
                float bot = top + (27f * sc) + (c.InterLinePadOverride ?? 2f) + (33f * sc);
                return (180f * sc, top, bot);
            },
            maxRowHeight: 66f,
            maxWidth: 300f,
            isMagical: true);
        Assert.NotNull(largeModeWizard);
        Assert.Equal("Thỏi Iridium\nIridium Bar", largeModeWizard!.FullText);
        Assert.True(largeModeWizard.PrimaryScaleFactor >= 0.90f);
        Assert.Equal(largeModeWizard.PrimaryScaleFactor, largeModeWizard.SecondaryScaleFactor, precision: 3);
    }

    [Fact]
    public void HudMessage_BuildHudMessageComposition_And_DrawPatchGuards_WorkWithoutMutation()
    {
        // Vertical 2-line without parentheses, centered optically inside 96px ribbon
        StructuredTextComposition? vertical = PipelineC_HudMessagePatch.BuildHudMessageComposition(
            "Wood", "Gỗ", hideDuplicates: true, maxWidth: 200f, measureWidth: s => s.Length * 10f);
        Assert.NotNull(vertical);
        Assert.Equal("Wood\nGỗ", vertical!.FullText);
        Assert.DoesNotContain("(", vertical.FullText);
        Assert.True(vertical.UseTightOpticalStack);
        Assert.True(vertical.HonorSecondaryFontSizeOnSmallSurface);
        Assert.Equal(FontRole.Primary, vertical.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, vertical.GetRoleAt("Wood\n".Length));

        // SecondaryFirst & Large optical scaling inside 60px ink budget
        StructuredTextComposition? largeVertical = PipelineC_HudMessagePatch.BuildHudMessageComposition(
            "Bánh Bọt biển",
            "Seafoam Pudding",
            secondaryFirst: true,
            hideDuplicates: true,
            c =>
            {
                float sc = c.PrimaryScaleFactor;
                float top = 3f * sc;
                float bot = top + (24f * sc) + (c.InterLinePadOverride ?? 2f) + (20f * sc);
                return (180f * sc, top, bot);
            },
            maxInkHeight: PipelineC_HudMessagePatch.DefaultMaxInkHeight,
            maxWidth: 320f);
        Assert.NotNull(largeVertical);
        Assert.Equal("Seafoam Pudding\nBánh Bọt biển", largeVertical!.FullText);
        Assert.Equal(FontRole.Secondary, largeVertical.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, largeVertical.GetRoleAt("Seafoam Pudding\n".Length));
        Assert.Equal(1.00f, largeVertical.PrimaryScaleFactor, precision: 2);
        Assert.True(largeVertical.DrawOffsetY < 0f); // shifted up from boxY+34 toward ribbon midpoint boxY+48

        Assert.Null(PipelineC_HudMessagePatch.BuildHudMessageComposition(
            "Coffee Bean", "coffee bean", hideDuplicates: true));
        Assert.Null(PipelineC_HudMessagePatch.BuildHudMessageComposition(
            "???", "Mystery", hideDuplicates: true));

        // Patch hook tests
        SourceCatalog catalog = BuildTestCatalog();
        using var resolver = new ItemNameResolver(catalog);
        var cfg = new ModConfig
        {
            SecondaryLanguage = "api:Test.ViPack:vi",
            ShowSecondaryInTooltip = true,
            HideDuplicateNames = true,
            FallbackToVanillaEnglish = true
        };
        bool enabled = true;

        PipelineC_HudMessagePatch.Configure(resolver, catalog, () => cfg, () => "en", () => enabled);
        PipelineC_HudMessagePatch.InvalidateCaches();
        BilingualRenderScope.Reset();

        try
        {
            // 1. noIcon = true -> skipped
            var noIconMsg = new HUDMessage("Wood") { noIcon = true, messageSubject = new FakeNamedItem("Wood", "(O)388") };
            PipelineC_HudMessagePatch.HudMessageDrawPatch.Prefix(noIconMsg, out IDisposable? s1);
            Assert.Null(s1);
            Assert.False(BilingualRenderScope.IsActive);

            // 2. messageSubject = null -> skipped
            var nullSubjectMsg = new HUDMessage("Wood") { noIcon = false, messageSubject = null };
            PipelineC_HudMessagePatch.HudMessageDrawPatch.Prefix(nullSubjectMsg, out IDisposable? s2);
            Assert.Null(s2);
            Assert.False(BilingualRenderScope.IsActive);

            // 3. Duplicate guard -> skipped
            var dupItem = new FakeNamedItem("Coffee Bean", "(O)433");
            var dupMsg = new HUDMessage("Coffee Bean") { noIcon = false, messageSubject = dupItem, type = "Coffee Bean" };
            PipelineC_HudMessagePatch.HudMessageDrawPatch.Prefix(dupMsg, out IDisposable? s3);
            Assert.Null(s3);
            Assert.False(BilingualRenderScope.IsActive);

            // 4. Valid HUDMessage -> opens scope, registers vertical 2-line substitution, NEVER mutates message or type (LOCK-02)
            var woodItem = new FakeNamedItem("Wood", "(O)388");
            var woodMsg = new HUDMessage("Wood") { noIcon = false, messageSubject = woodItem, type = "WoodTypeKey" };
            PipelineC_HudMessagePatch.HudMessageDrawPatch.Prefix(woodMsg, out IDisposable? s4);
            try
            {
                Assert.NotNull(s4);
                Assert.True(BilingualRenderScope.IsActive);
                Assert.Equal("Wood", woodMsg.message);
                Assert.Equal("WoodTypeKey", woodMsg.type);
                Assert.True(BilingualRenderScope.TryGetScopedSubstitution("Wood", out StructuredTextComposition? resolved));
                Assert.Equal("Wood\nGỗ", resolved!.FullText);
                Assert.True(resolved.HonorSecondaryFontSizeOnSmallSurface);
            }
            finally
            {
                PipelineC_HudMessagePatch.HudMessageDrawPatch.Finalizer(s4, new InvalidOperationException("simulated"));
            }

            Assert.False(BilingualRenderScope.IsActive);

            // 5. Disabled callback -> skipped
            enabled = false;
            PipelineC_HudMessagePatch.HudMessageDrawPatch.Prefix(woodMsg, out IDisposable? s5);
            Assert.Null(s5);
            Assert.False(BilingualRenderScope.IsActive);
        }
        finally
        {
            BilingualRenderScope.Reset();
        }
    }

    [Fact]
    public void CraftingRecipeAndCarpenter_Finalizers_CleanlyDisposeScope()
    {
        SourceCatalog catalog = BuildTestCatalog();
        using var resolver = new ItemNameResolver(catalog);
        var cfg = new ModConfig { SecondaryLanguage = "api:Test.ViPack:vi", ShowSecondaryInTooltip = true };

        PipelineC_CraftingRecipePatch.Configure(resolver, catalog, () => cfg, () => false);
        BilingualRenderScope.Reset();

        // When disabled, Prefix returns null state and leaves scope inactive
        PipelineC_CraftingRecipePatch.DrawRecipeDescriptionPatch.Prefix(null!, 300, out IDisposable? disabledState);
        Assert.Null(disabledState);
        Assert.False(BilingualRenderScope.IsActive);

        // Finalizer safely disposes an active scope cookie even when an exception occurs
        IDisposable cookie = BilingualRenderScope.Begin();
        Assert.True(BilingualRenderScope.IsActive);
        Exception ex = new InvalidOperationException("draw failed");
        Exception? returned = PipelineC_CarpenterMenuPatch.CarpenterDrawPatch.Finalizer(cookie, ex);
        Assert.Same(ex, returned);
        Assert.False(BilingualRenderScope.IsActive);
    }

    private sealed class FakeNamedItem : Object
    {
        private readonly string _displayName;

        public FakeNamedItem(string displayName, string qualifiedId)
        {
            _displayName = displayName;
            ItemId = qualifiedId.StartsWith("(O)", StringComparison.Ordinal) ? qualifiedId[3..] : qualifiedId;
        }

        public override string DisplayName => _displayName;
        public override string Name => _displayName;
    }
}
