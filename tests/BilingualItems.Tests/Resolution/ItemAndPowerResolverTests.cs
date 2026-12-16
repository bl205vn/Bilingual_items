using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using StardewValley;
using StardewValley.GameData.Powers;
using Xunit;
using Object = StardewValley.Object;

namespace BilingualItems.Tests.Resolution;

public sealed class ItemAndPowerResolverTests
{
    private static SourceCatalog BuildTestCatalog(out string tempRoot)
    {
        tempRoot = Path.Combine(Path.GetTempPath(), "bi_res_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);

        var catalog = new SourceCatalog(null, string.Empty);

        // Secondary Vietnamese pack
        catalog.ExternalRegistry.RegisterModTranslations("Test.ViPack", new Dictionary<string, string>
        {
            ["Strings/Objects:24_Name@vi"] = "Củ cải trắng",
            ["Strings/Objects:258_Name@vi"] = "Việt quất",
            ["Strings/Objects:Wine_Flavored_Name@vi"] = "Rượu {0}",
            ["Strings/Objects:Jelly_Flavored_Name@vi"] = "Mứt {0}",
            ["Strings/Objects:Pickles_Flavored_Name@vi"] = "Dưa muối {0}",
            ["Strings/Objects:Honey_Flavored_Name@vi"] = "Mật ong {0}",
            ["Strings/Objects:Honey_Wild_Name@vi"] = "Mật ong rừng",
            ["Strings/Objects:Juice_Flavored_Name@vi"] = "Nước ép {0}",
            ["Strings/Objects:Roe_Flavored_Name@vi"] = "Trứng cá {0}",
            ["Strings/Objects:AgedRoe_Flavored_Name@vi"] = "Trứng cá muối {0}",
            ["Strings/Objects:SpecificBait_Flavored_Name@vi"] = "Mồi {0}",
            ["Strings/Objects:DriedFruit_Flavored_Name@vi"] = "{0} sấy khô",
            ["Strings/Objects:SmokedFish_Flavored_Name@vi"] = "Cá {0} xông khói",
            ["Strings/BigCraftables:12_Name@vi"] = "Thùng ủ rượu",
            ["Strings/Weapons:4_Name@vi"] = "Kiếm Thiên Hà",
            ["Strings/Furniture:1226_Name@vi"] = "Giường gỗ sồi",
            ["Data/Boots:504@vi"] = "Sneakers/desc/10/1/1/0/Giày thể thao",
            ["Data/hats:0@vi"] = "Cowboy Hat/desc/false/true/false/Mũ cao bồi",
            ["Strings/Pants:0_Name@vi"] = "Quần nông dân",
            ["Strings/Shirts:1000_Name@vi"] = "Áo thun cơ bản",
            ["Strings/Tools:IridiumAxe_Name@vi"] = "Rìu Iridium",
            ["Strings/1_6_Strings:FrogEgg_Name@vi"] = "Trứng ếch",
            ["Strings/1_6_Strings:CursedMannequin_Name@vi"] = "Ma-nơ-canh bị nguyền",
            ["Strings/StringsFromCSFiles:Wallpaper.cs.13204@vi"] = "Giấy dán tường",
            ["Strings/StringsFromCSFiles:Wallpaper.cs.13203@vi"] = "Ván lót sàn",
            ["Strings/1_6_Strings:Power_KeyToTheTown_Name@vi"] = "Chìa khóa thị trấn"
        },
        new SourceDescriptor
        {
            Id = SourceId.Parse("api:Test.ViPack:vi"),
            DisplayName = "Test VI",
            LanguageCode = "vi",
            PackId = "Test.ViPack"
        });

        // Vanilla English source
        catalog.ExternalRegistry.RegisterModTranslations("Test.En", new Dictionary<string, string>
        {
            ["Strings/Objects:258_Name@en"] = "Blueberry",
            ["Strings/Objects:433_Name@en"] = "Coffee Bean",
            ["Strings/Objects:258_Name@default"] = "Blueberry"
        });

        return catalog;
    }

    [Theory]
    [InlineData("(O)24", "Củ cải trắng")]
    [InlineData("(BC)12", "Thùng ủ rượu")]
    [InlineData("(W)4", "Kiếm Thiên Hà")]
    [InlineData("(F)1226", "Giường gỗ sồi")]
    [InlineData("(B)504", "Giày thể thao")]
    [InlineData("(H)0", "Mũ cao bồi")]
    [InlineData("(P)0", "Quần nông dân")]
    [InlineData("(S)1000", "Áo thun cơ bản")]
    [InlineData("(TR)FrogEgg", "Trứng ếch")]
    [InlineData("(M)CursedMannequin", "Ma-nơ-canh bị nguyền")]
    [InlineData("(WP)0", "Giấy dán tường")]
    [InlineData("(FL)0", "Ván lót sàn")]
    public void ResolveById_CoversAllThirteenPrefixCategories(string qualifiedId, string expectedVi)
    {
        using SourceCatalog catalog = BuildTestCatalog(out string tmp);
        try
        {
            using var resolver = new ItemNameResolver(catalog);
            string? actual = resolver.ResolveById(qualifiedId, SourceId.Parse("api:Test.ViPack:vi"));
            Assert.Equal(expectedVi, actual);

            string? upgradedAxe = resolver.ResolveById("(T)Axe", SourceId.Parse("api:Test.ViPack:vi"), upgradeLevel: 4);
            Assert.Equal("Rìu Iridium", upgradedAxe);
            // Non-(O) missing IDs must never leak to Strings/Objects
            Assert.Null(resolver.ResolveById("(H)24", SourceId.Parse("api:Test.ViPack:vi")));

            // Unresolved displayNameFormat token must return null rather than leaking raw tokens
            Assert.Null(resolver.ResolveDisplayNameFormat("(O)24", null, "[LocalizedText Strings\\Missing:Nope] %DISPLAY_NAME", SourceId.Parse("api:Test.ViPack:vi")));
        }
        finally
        {
            Directory.Delete(tmp, true);
        }
    }

    [Theory]
    [InlineData(Object.PreserveType.Wine, "258", "Rượu Việt quất")]
    [InlineData(Object.PreserveType.Jelly, "258", "Mứt Việt quất")]
    [InlineData(Object.PreserveType.Pickle, "258", "Dưa muối Việt quất")]
    [InlineData(Object.PreserveType.Honey, "258", "Mật ong Việt quất")]
    [InlineData(Object.PreserveType.Honey, "-1", "Mật ong rừng")]
    [InlineData(Object.PreserveType.Juice, "258", "Nước ép Việt quất")]
    [InlineData(Object.PreserveType.Roe, "258", "Trứng cá Việt quất")]
    [InlineData(Object.PreserveType.AgedRoe, "258", "Trứng cá muối Việt quất")]
    [InlineData(Object.PreserveType.Bait, "258", "Mồi Việt quất")]
    [InlineData(Object.PreserveType.DriedFruit, "258", "Việt quất sấy khô")]
    [InlineData(Object.PreserveType.DriedMushroom, "258", "Việt quất sấy khô")]
    [InlineData(Object.PreserveType.SmokedFish, "258", "Cá Việt quất xông khói")]
    public void ResolveFlavoredObject_HandlesAllElevenPreserveTypes(Object.PreserveType pt, string preservedId, string expected)
    {
        using SourceCatalog catalog = BuildTestCatalog(out string tmp);
        try
        {
            using var resolver = new ItemNameResolver(catalog);
            string? actual = resolver.ResolveFlavoredObject("(O)348", pt, preservedId, SourceId.Parse("api:Test.ViPack:vi"));
            Assert.Equal(expected, actual);
            // Non-(O) missing IDs must never leak to Strings/Objects
            Assert.Null(resolver.ResolveById("(H)24", SourceId.Parse("api:Test.ViPack:vi")));

            // Unresolved displayNameFormat token must return null rather than leaking raw tokens
            Assert.Null(resolver.ResolveDisplayNameFormat("(O)24", null, "[LocalizedText Strings\\Missing:Nope] %DISPLAY_NAME", SourceId.Parse("api:Test.ViPack:vi")));
        }
        finally
        {
            Directory.Delete(tmp, true);
        }
    }

    [Fact]
    public void ResolveFlavoredObject_PluralizesEnglishDriedFruitsWithLexicon()
    {
        using SourceCatalog catalog = BuildTestCatalog(out string tmp);
        try
        {
            using var resolver = new ItemNameResolver(catalog);
            string? driedBerry = resolver.ResolveFlavoredObject("(O)398", Object.PreserveType.DriedFruit, "258", SourceId.VanillaEnglish);
            Assert.Equal("Dried Blueberries", driedBerry);
            // Non-(O) missing IDs must never leak to Strings/Objects
            Assert.Null(resolver.ResolveById("(H)24", SourceId.Parse("api:Test.ViPack:vi")));

            // Unresolved displayNameFormat token must return null rather than leaking raw tokens
            Assert.Null(resolver.ResolveDisplayNameFormat("(O)24", null, "[LocalizedText Strings\\Missing:Nope] %DISPLAY_NAME", SourceId.Parse("api:Test.ViPack:vi")));
        }
        finally
        {
            Directory.Delete(tmp, true);
        }
    }

    [Fact]
    public void DuplicateSuppression_And_FallbackToEnglish_WorkCleanly()
    {
        Assert.True(ItemNameResolver.AreEquivalentNames("Coffee Bean", "coffee bean".Normalize(System.Text.NormalizationForm.FormD)));
        Assert.True(ItemNameResolver.AreEquivalentNames("Việt", "Việt".Normalize(System.Text.NormalizationForm.FormD)));
        Assert.False(ItemNameResolver.AreEquivalentNames("Parsnip", "Củ cải trắng"));

        using SourceCatalog catalog = BuildTestCatalog(out string tmp);
        try
        {
            using var resolver = new ItemNameResolver(catalog);
            // Missing key in VI, should find in EN via fallback when queried manually
            Assert.Null(resolver.ResolveById("(O)433", SourceId.Parse("api:Test.ViPack:vi")));
            Assert.Equal("Coffee Bean", resolver.ResolveById("(O)433", SourceId.VanillaEnglish));
            // Non-(O) missing IDs must never leak to Strings/Objects
            Assert.Null(resolver.ResolveById("(H)24", SourceId.Parse("api:Test.ViPack:vi")));

            // Unresolved displayNameFormat token must return null rather than leaking raw tokens
            Assert.Null(resolver.ResolveDisplayNameFormat("(O)24", null, "[LocalizedText Strings\\Missing:Nope] %DISPLAY_NAME", SourceId.Parse("api:Test.ViPack:vi")));
        }
        finally
        {
            Directory.Delete(tmp, true);
        }
    }

    [Fact]
    public void PowerNameResolver_PreservesSpoilerLockAndResolvesTokens()
    {
        using SourceCatalog catalog = BuildTestCatalog(out string tmp);
        try
        {
            var powers = new PowerNameResolver(catalog, key =>
                key == "KeyToTheTown" ? new PowersData { DisplayName = "[LocalizedText Strings\\1_6_Strings:Power_KeyToTheTown_Name]" } : null);

            Assert.Null(powers.GetSecondaryPowerName("???", SourceId.Parse("api:Test.ViPack:vi")));
            Assert.Equal("Chìa khóa thị trấn", powers.GetSecondaryPowerName("KeyToTheTown", SourceId.Parse("api:Test.ViPack:vi")));
        }
        finally
        {
            Directory.Delete(tmp, true);
        }
    }

    [Fact]
    public void PowerNameResolver_VanillaFallbackResolvesAllTwelveStardew1615Powers()
    {
        using var catalog = new SourceCatalog(null, string.Empty);
        SourceId vi = SourceId.Parse("api:Test.ViPack:vi");
        catalog.ExternalRegistry.RegisterModTranslations("Test.ViPack", new Dictionary<string, string>
        {
            ["Strings/1_6_Strings:ForestMagic@vi"] = "Ma thuật Rừng",
            ["Strings/Objects:DwarvishTranslationGuide_Name@vi"] = "Sách Dịch Tiếng Người Lùn",
            ["Strings/StringsFromCSFiles:SkillsPage.cs.11588@vi"] = "Chìa khóa Gỉ sét",
            ["Strings/StringsFromCSFiles:SkillsPage.cs.11589@vi"] = "Thẻ Câu lạc bộ",
            ["Strings/StringsFromCSFiles:SkillsPage.cs.11590@vi"] = "Bùa Đặc biệt",
            ["Strings/StringsFromCSFiles:SkillsPage.cs.11591@vi"] = "Chìa khóa Đầu lâu",
            ["Strings/StringsFromCSFiles:SkillsPage.cs.magnifyingglass@vi"] = "Kính Lúp",
            ["Strings/Objects:DarkTalisman@vi"] = "Bùa Hắc ám",
            ["Strings/Objects:MagicInk@vi"] = "Mực Phép",
            ["Strings/Objects:BearPaw@vi"] = "Kiến thức của Gấu",
            ["Strings/Objects:SpringOnionBugs@vi"] = "Tinh thông Hành lá",
            ["Strings/StringsFromCSFiles:KeyToTheTown@vi"] = "Chìa khóa Thị trấn"
        },
        new SourceDescriptor
        {
            Id = vi,
            DisplayName = "Test VI",
            LanguageCode = "vi",
            PackId = "Test.ViPack"
        });

        var powers = new PowerNameResolver(catalog, powerDataOverride: null);
        Assert.Null(powers.GetSecondaryPowerName("???", vi));
        Assert.Equal("Ma thuật Rừng", powers.GetSecondaryPowerName("ForestMagic", vi));
        Assert.Equal("Sách Dịch Tiếng Người Lùn", powers.GetSecondaryPowerName("DwarvishTranslationGuide", vi));
        Assert.Equal("Chìa khóa Gỉ sét", powers.GetSecondaryPowerName("RustyKey", vi));
        Assert.Equal("Thẻ Câu lạc bộ", powers.GetSecondaryPowerName("ClubCard", vi));
        Assert.Equal("Bùa Đặc biệt", powers.GetSecondaryPowerName("SpecialCharm", vi));
        Assert.Equal("Chìa khóa Đầu lâu", powers.GetSecondaryPowerName("SkullKey", vi));
        Assert.Equal("Kính Lúp", powers.GetSecondaryPowerName("MagnifyingGlass", vi));
        Assert.Equal("Bùa Hắc ám", powers.GetSecondaryPowerName("DarkTalisman", vi));
        Assert.Equal("Mực Phép", powers.GetSecondaryPowerName("MagicInk", vi));
        Assert.Equal("Kiến thức của Gấu", powers.GetSecondaryPowerName("BearPaw", vi));
        Assert.Equal("Tinh thông Hành lá", powers.GetSecondaryPowerName("SpringOnionMastery", vi));
        Assert.Equal("Chìa khóa Thị trấn", powers.GetSecondaryPowerName("KeyToTheTown", vi));
    }
}
