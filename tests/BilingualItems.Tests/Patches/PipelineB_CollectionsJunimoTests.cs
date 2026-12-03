using System.Reflection;
using BilingualItems.Core.Fonts;
using BilingualItems.Patches;
using StardewValley.Menus;
using Xunit;

namespace BilingualItems.Tests.Patches;

[Collection(BilingualStaticStateCollection.Name)]
public sealed class PipelineB_CollectionsJunimoTests
{
    [Fact]
    public void ReflectionSignatures_MatchStardew1615CollectionsAndJunimoTargets()
    {
        MethodInfo? createDesc = typeof(CollectionsPage).GetMethod(
            "createDescription",
            BindingFlags.Instance | BindingFlags.Public,
            binder: null,
            types: new[] { typeof(string) },
            modifiers: null);

        Assert.NotNull(createDesc);
        Assert.Equal(typeof(string), createDesc!.ReturnType);

        MethodInfo? performHover = typeof(JunimoNoteMenu).GetMethod(
            "performHoverAction",
            BindingFlags.Instance | BindingFlags.Public,
            binder: null,
            types: new[] { typeof(int), typeof(int) },
            modifiers: null);

        Assert.NotNull(performHover);
        Assert.Equal(typeof(void), performHover!.ReturnType);

        FieldInfo? singleBundleField = typeof(JunimoNoteMenu).GetField(
            "singleBundleMenu",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(singleBundleField);
        Assert.Equal(typeof(bool), singleBundleField!.FieldType);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TryBuildCollectionsComposition_AllowsTabs0To3_AndPreservesCrlfBody(int tab)
    {
        string original = "Parsnip\r\n\r\nA spring tuber.\r\n\r\nNumber Shipped: 5";
        StructuredTextComposition? comp = PipelineB_CollectionsPatch.TryBuildCollectionsComposition(
            tab, "24", original, "Củ cải trắng", secondaryFirst: false, hideDuplicates: true);

        Assert.NotNull(comp);
        string expected = "Parsnip\nCủ cải trắng\r\n\r\nA spring tuber.\r\n\r\nNumber Shipped: 5";
        Assert.Equal(expected, comp!.FullText);

        Assert.Equal(FontRole.Primary, comp.GetRoleAt(0));
        int secStart = "Parsnip\n".Length;
        Assert.Equal(FontRole.Secondary, comp.GetRoleAt(secStart));
        int bodyStart = "Parsnip\nCủ cải trắng\r\n\r\n".Length;
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(bodyStart));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void TryBuildCollectionsComposition_ExcludesTabsOutside0To3(int excludedTab)
    {
        string original = "Some Title\r\n\r\nSome Body";
        StructuredTextComposition? comp = PipelineB_CollectionsPatch.TryBuildCollectionsComposition(
            excludedTab, "24", original, "Củ cải trắng", secondaryFirst: false, hideDuplicates: true);

        Assert.Null(comp);
    }

    [Fact]
    public void TryBuildCollectionsComposition_PreservesLfDelimiterAndSecondaryFirstRoles()
    {
        string original = "Parsnip\n\nA spring tuber.\n\nNumber Shipped: 5";
        StructuredTextComposition? comp = PipelineB_CollectionsPatch.TryBuildCollectionsComposition(
            0, "24", original, "Củ cải trắng", secondaryFirst: true, hideDuplicates: true);

        Assert.NotNull(comp);
        string expected = "Củ cải trắng\nParsnip\n\nA spring tuber.\n\nNumber Shipped: 5";
        Assert.Equal(expected, comp!.FullText);

        Assert.Equal(FontRole.Secondary, comp.GetRoleAt(0));
        int priStart = "Củ cải trắng\n".Length;
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(priStart));
        int bodyStart = "Củ cải trắng\nParsnip\n\n".Length;
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(bodyStart));
    }

    [Fact]
    public void TryBuildCollectionsComposition_EnforcesSpoilerLockAndDuplicateSuppression()
    {
        // LOCK-03: "???" descriptions or IDs must never leak secondary names
        Assert.Null(PipelineB_CollectionsPatch.TryBuildCollectionsComposition(
            0, "???", "Parsnip\r\n\r\nBody", "Củ cải trắng", false, true));
        Assert.Null(PipelineB_CollectionsPatch.TryBuildCollectionsComposition(
            0, "24", "???", "Củ cải trắng", false, true));
        Assert.Null(PipelineB_CollectionsPatch.TryBuildCollectionsComposition(
            0, "24", "???\n\nDiscovered count: 0", "Củ cải trắng", false, true));
        Assert.Null(PipelineB_CollectionsPatch.TryBuildCollectionsComposition(
            0, "24", string.Empty, "Củ cải trắng", false, true));
        Assert.Null(PipelineB_CollectionsPatch.TryBuildCollectionsComposition(
            0, "24", "SingleLineNoDelimiter", "Củ cải trắng", false, true));

        // Duplicate suppression (case-insensitive / diacritic / NFC normalized)
        Assert.Null(PipelineB_CollectionsPatch.TryBuildCollectionsComposition(
            0, "24", "Parsnip\r\n\r\nBody", "parsnip", false, hideDuplicates: true));

        // Allowed when hideDuplicates is false
        StructuredTextComposition? dupAllowed = PipelineB_CollectionsPatch.TryBuildCollectionsComposition(
            0, "24", "Parsnip\r\n\r\nBody", "parsnip", false, hideDuplicates: false);
        Assert.NotNull(dupAllowed);
        Assert.Equal("Parsnip\nparsnip\r\n\r\nBody", dupAllowed!.FullText);
    }

    [Fact]
    public void TryBuildJunimoIngredientComposition_EnforcesSpoilerLocksAndCompactFormat()
    {
        // Normal readable bundle ingredient -> vertical 2-line without parens
        StructuredTextComposition? comp = PipelineB_JunimoNotePatch.TryBuildJunimoIngredientComposition(
            "Wild Horseradish",
            "Cải ngựa dại",
            isScrambledText: false,
            canReadJunimoText: true,
            isSingleBundleMenu: false,
            hideDuplicates: true);

        Assert.NotNull(comp);
        Assert.Equal("Wild Horseradish\nCải ngựa dại", comp!.FullText);
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(0));
        int secStart = "Wild Horseradish\n".Length;
        Assert.Equal(FontRole.Secondary, comp.GetRoleAt(secStart));

        // SecondaryFirst swaps line order and keeps roles anchored
        StructuredTextComposition? swapped = PipelineB_JunimoNotePatch.TryBuildJunimoIngredientComposition(
            "Wild Horseradish",
            "Cải ngựa dại",
            isScrambledText: false,
            canReadJunimoText: true,
            isSingleBundleMenu: false,
            hideDuplicates: true,
            secondaryFirst: true);
        Assert.NotNull(swapped);
        Assert.Equal("Cải ngựa dại\nWild Horseradish", swapped!.FullText);
        Assert.Equal(FontRole.Secondary, swapped.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, swapped.GetRoleAt("Cải ngựa dại\n".Length));

        // LOCK-03: scrambledText blocks bilingual hover
        Assert.Null(PipelineB_JunimoNotePatch.TryBuildJunimoIngredientComposition(
            "Wild Horseradish", "Cải ngựa dại",
            isScrambledText: true, canReadJunimoText: true, isSingleBundleMenu: false, hideDuplicates: true));

        // LOCK-03: !canReadJunimoText blocks when !singleBundleMenu
        Assert.Null(PipelineB_JunimoNotePatch.TryBuildJunimoIngredientComposition(
            "Wild Horseradish", "Cải ngựa dại",
            isScrambledText: false, canReadJunimoText: false, isSingleBundleMenu: false, hideDuplicates: true));

        // singleBundleMenu bypasses !canReadJunimoText just like vanilla JunimoNoteMenu.draw
        StructuredTextComposition? singleBundle = PipelineB_JunimoNotePatch.TryBuildJunimoIngredientComposition(
            "Wild Horseradish", "Cải ngựa dại",
            isScrambledText: false, canReadJunimoText: false, isSingleBundleMenu: true, hideDuplicates: true);
        Assert.NotNull(singleBundle);
        Assert.Equal("Wild Horseradish\nCải ngựa dại", singleBundle!.FullText);

        // "???" spoiler literal is preserved as null
        Assert.Null(PipelineB_JunimoNotePatch.TryBuildJunimoIngredientComposition(
            "???", "Cải ngựa dại",
            isScrambledText: false, canReadJunimoText: true, isSingleBundleMenu: false, hideDuplicates: true));

        // Duplicate suppression
        Assert.Null(PipelineB_JunimoNotePatch.TryBuildJunimoIngredientComposition(
            "Parsnip", "parsnip",
            isScrambledText: false, canReadJunimoText: true, isSingleBundleMenu: false, hideDuplicates: true));
    }
}
