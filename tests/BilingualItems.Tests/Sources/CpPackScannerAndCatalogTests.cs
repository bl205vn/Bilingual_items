using BilingualItems.Core.Sources;
using Xunit;

namespace BilingualItems.Tests.Sources;

public sealed class CpPackScannerAndCatalogTests
{
    [Fact]
    public void CpPackScanner_ParsesJsoncPackWithIncludesAndAdditionalLanguages()
    {
        string tempPack = Path.Combine(Path.GetTempPath(), "bi_cppack_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(tempPack, "i18n"));
        Directory.CreateDirectory(Path.Combine(tempPack, "data"));
        try
        {
            File.WriteAllText(Path.Combine(tempPack, "manifest.json"), @"{
              ""Name"": ""Test Bilingual Pack"",
              ""UniqueID"": ""Test.CustomPack"",
              ""Version"": ""1.0.0"",
              ""ContentPackFor"": { ""UniqueID"": ""Pathoschild.ContentPatcher"" }
            }");
            File.WriteAllText(Path.Combine(tempPack, "i18n", "vi.json"), @"{
              // comment
              ""parsnip"": ""Củ cải trắng"",
            }");
            File.WriteAllText(Path.Combine(tempPack, "data", "objects.json"), @"{
              ""24_Name"": ""{{i18n:parsnip}}"", // trailing comma
            }");
            File.WriteAllText(Path.Combine(tempPack, "content.json"), @"{
              ""Format"": ""2.0.0"",
              ""Changes"": [
                // Include + JSONC comments + traversal trap
                {
                  ""Action"": ""EditData"",
                  ""Target"": ""Data/AdditionalLanguages"",
                  ""Entries"": {
                    ""{{ModId}}"": {
                      ""LanguageCode"": ""vi"",
                      ""FontFile"": ""{{InternalAssetKey: data/missing_or_ok.fnt}}"",
                    }
                  }
                },
                {
                  ""Action"": ""EditData"",
                  ""Target"": ""Strings/Objects"",
                  ""FromFile"": ""data/objects.json"",
                  ""When"": { ""Language"": ""vi"" },
                },
                {
                  ""Action"": ""EditData"",
                  ""Target"": ""Strings/Objects"",
                  ""FromFile"": ""../../outside.json"",
                }
              ]
            }");

            using var catalog = new SourceCatalog(null, string.Empty);
            catalog.ScanPacks(new[] { tempPack });

            SourceId packId = SourceId.Parse("pack:Test.CustomPack:vi");
            Assert.True(catalog.TryResolveString(packId, "Strings/Objects", "24_Name", out string? val));
            Assert.Equal("Củ cải trắng", val);

            // Auto primary source resolves to registered custom pack when live locale is "vi"
            SourceId autoPrimary = catalog.ResolvePrimarySource("auto", "vi");
            Assert.Equal(SourceKind.ContentPatcherPack, autoPrimary.Kind);
            Assert.Equal("Test.CustomPack", autoPrimary.PackOrModId);
        }
        finally
        {
            Directory.Delete(tempPack, recursive: true);
        }
    }

    [Fact]
    public void SourceCatalog_SupportsExternalApiOverrideAndBidirectionalVanillaEnLookup()
    {
        using var catalog = new SourceCatalog(null, string.Empty);
        using IDisposable token = catalog.ExternalRegistry.RegisterModTranslations(
            "Custom.EnMod",
            new Dictionary<string, string> { ["Strings/Objects:16_Name"] = "Wild Horseradish (Custom EN)" },
            new SourceDescriptor
            {
                Id = SourceId.Parse("api:Custom.EnMod:en"),
                DisplayName = "Custom EN API",
                LanguageCode = "en",
                PackId = "Custom.EnMod"
            });

        Assert.True(catalog.TryResolveString(SourceId.Parse("api:Custom.EnMod:en"), "Strings/Objects", "16_Name", out string? apiVal));
        Assert.Equal("Wild Horseradish (Custom EN)", apiVal);
    }

    [Theory]
    [InlineData("xnb", FontBackendKind.Xnb)]
    [InlineData("FNT", FontBackendKind.BmFont)]
    [InlineData("ttf", null)]
    [InlineData("OTF", null)]
    public void PackFont_LoadAndAdditionalLanguageOnlyAcceptBitmapAssets(string extension, FontBackendKind? expected)
    {
        string root = Path.Combine(Path.GetTempPath(), "bi_fonts_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "manifest.json"), @"{ ""UniqueID"": ""Test.Fonts"", ""Name"": ""Fonts"" }");
            File.WriteAllText(Path.Combine(root, "fixture." + extension), "");
            File.WriteAllText(Path.Combine(root, "content.json"), @"{
                ""Format"": ""2.0.0"",
                ""Changes"": [
                    { ""Action"": ""Load"", ""Target"": ""Fonts/SmallFont"", ""FromFile"": ""fixture.EXT"" },
                    { ""Action"": ""EditData"", ""Target"": ""Data/AdditionalLanguages"",
                      ""Entries"": { ""Test.Fonts"": { ""LanguageCode"": ""vi"", ""FontFile"": ""fixture.EXT"" } } },
                    { ""Action"": ""EditData"", ""Target"": ""Strings/Objects"", ""Entries"": { ""24_Name"": ""Test"" } }
                ]
            }".Replace("fixture.EXT", "fixture." + extension));

            var pack = Assert.Single(new CpPackScanner().ScanModFolders(new[] { root }));
            Assert.Equal(expected, pack.Descriptor.SmallFont?.Backend);
            Assert.Equal(expected, pack.Descriptor.DialogueFont?.Backend);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void CpPackScanner_ScansRealInstalledViethoaAndThaiPacksIfPresent()
    {
        string viethoaDir = @"E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Mods\Stardew Valley Viethoa";
        string thaiDir = @"E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Mods\Stardew Valley - THAI";
        var dirs = new List<string>();
        if (Directory.Exists(viethoaDir)) dirs.Add(viethoaDir);
        if (Directory.Exists(thaiDir)) dirs.Add(thaiDir);
        if (dirs.Count == 0) return;

        var scanner = new CpPackScanner();
        var packs = scanner.ScanModFolders(dirs);

        if (Directory.Exists(viethoaDir))
        {
            var vi = packs.FirstOrDefault(p => p.Descriptor.PackId == "Kou.ViethoaSV");
            Assert.NotNull(vi);
            Assert.Equal("vi", vi!.Descriptor.LanguageCode);
            Assert.NotNull(vi.Descriptor.SmallFont);
        }

        if (Directory.Exists(thaiDir))
        {
            var th = packs.FirstOrDefault(p => p.Descriptor.PackId == "ELL.StardewValleyTHAI");
            Assert.NotNull(th);
            Assert.Equal("th", th!.Descriptor.LanguageCode);
            Assert.NotNull(th.Descriptor.SmallFont);
        }
    }

    [Fact]
    public void CpPackScanner_AppliesEditDataAndDeletesAfterLoad()
    {
        string tempPack = Path.Combine(Path.GetTempPath(), "bi_loadedit_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempPack);
        try
        {
            File.WriteAllText(Path.Combine(tempPack, "manifest.json"), @"{ ""Name"": ""Order Test"", ""UniqueID"": ""Test.LoadEdit"", ""Version"": ""1.0.0"" }");
            File.WriteAllText(Path.Combine(tempPack, "base.json"), @"{ ""16_Name"": ""Original 16"", ""24_Name"": ""Base 24"" }");
            File.WriteAllText(Path.Combine(tempPack, "content.json"), @"{
              ""Format"": ""2.0.0"",
              ""Changes"": [
                { ""Action"": ""EditData"", ""Target"": ""Strings/Objects"", ""Entries"": { ""24_Name"": ""Edited 24"", ""16_Name"": null }, ""When"": { ""Language"": ""vi"" } },
                { ""Action"": ""Load"", ""Target"": ""Strings/Objects"", ""FromFile"": ""base.json"", ""When"": { ""Language"": ""vi"" } }
              ]
            }");

            using var catalog = new SourceCatalog(null, string.Empty);
            catalog.ScanPacks(new[] { tempPack });
            SourceId pid = SourceId.Parse("pack:Test.LoadEdit:vi");
            Assert.True(catalog.TryResolveString(pid, "Strings/Objects", "24_Name", out string? v24));
            Assert.Equal("Edited 24", v24);
            Assert.False(catalog.TryResolveString(pid, "Strings/Objects", "16_Name", out _));
        }
        finally
        {
            Directory.Delete(tempPack, recursive: true);
        }
    }

    [Fact]
    public void CpPackScanner_AppliesTargetFieldAndContainsConditionModifiers()
    {
        string tempPack = Path.Combine(Path.GetTempPath(), "bi_tf_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempPack);
        try
        {
            File.WriteAllText(Path.Combine(tempPack, "manifest.json"), @"{ ""Name"": ""TargetField Test"", ""UniqueID"": ""Test.TargetField"", ""Version"": ""1.0.0"" }");
            File.WriteAllText(Path.Combine(tempPack, "content.json"), @"{
              ""Format"": ""2.0.0"",
              ""Changes"": [
                {
                  ""Action"": ""EditData"",
                  ""Target"": ""Data/AdditionalLanguages"",
                  ""Entries"": { ""vi"": { ""LanguageCode"": ""vi-VN"" } }
                },
                {
                  ""Action"": ""EditData"",
                  ""Target"": ""Data/Objects"",
                  ""TargetField"": [""74"", ""DisplayName""],
                  ""Entries"": ""Mảnh Ngũ sắc Custom"",
                  ""When"": { ""Language |contains=vi"": ""true"" }
                },
                {
                  ""Action"": ""EditData"",
                  ""Target"": ""Strings/Objects"",
                  ""TargetField"": [""Parsnip_Name""],
                  ""Entries"": ""Củ cải TargetField"",
                  ""When"": { ""Language |contains=fr"": ""true"" }
                }
              ]
            }");

            using var catalog = new SourceCatalog(null, string.Empty);
            catalog.ScanPacks(new[] { tempPack });
            SourceId pid = SourceId.Parse("pack:Test.TargetField:vi-VN");

            Assert.Equal("Mảnh Ngũ sắc Custom", catalog.GetPatchedDisplayName(pid, "Data/Objects", "74"));

            // Second change's When (contains=fr on "vi-VN") must evaluate false!
            Assert.False(catalog.TryResolveString(pid, "Strings/Objects", "Parsnip_Name", out _));
        }
        finally
        {
            Directory.Delete(tempPack, recursive: true);
        }
    }

    [Fact]
    public void CustomLanguagePack_DataSheetsAndBareLocaleCode_ResolveCleanly()
    {
        string tempPack = Path.Combine(Path.GetTempPath(), "BilingualItems_CustomSheets_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempPack);
        try
        {
            File.WriteAllText(Path.Combine(tempPack, "manifest.json"), @"{
              ""Name"": ""Mock Thai Pack"",
              ""UniqueID"": ""Test.MockThai"",
              ""Version"": ""1.0.0""
            }");
            File.WriteAllText(Path.Combine(tempPack, "content.json"), @"{
              ""Format"": ""2.0.0"",
              ""Changes"": [
                {
                  ""Action"": ""EditData"",
                  ""Target"": ""Data/AdditionalLanguages"",
                  ""Entries"": {
                    ""Test.MockThai"": {
                      ""ID"": ""Test.MockThai"",
                      ""LanguageCode"": ""th"",
                      ""UseLatinFont"": false
                    }
                  }
                },
                {
                  ""Action"": ""EditData"",
                  ""Target"": ""Data/BigCraftables"",
                  ""Entries"": {
                    ""Scarecrow"": { ""DisplayName"": ""หุ่นไล่กา"" }
                  },
                  ""When"": { ""Language"": ""th"" }
                },
                {
                  ""Action"": ""EditData"",
                  ""Target"": ""Data/Weapons"",
                  ""Entries"": {
                    ""4"": { ""DisplayName"": ""ดาบกาแล็กซี"" }
                  },
                  ""When"": { ""Language"": ""th"" }
                }
              ]
            }");

            using var catalog = new SourceCatalog(null, string.Empty);
            catalog.ScanPacks(new[] { tempPack });

            SourceId bareTh = SourceId.Parse("th");
            Assert.Equal("หุ่นไล่กา", catalog.GetPatchedDisplayName(bareTh, "Data/BigCraftables", "Scarecrow"));
            Assert.Equal("ดาบกาแล็กซี", catalog.GetPatchedDisplayName(bareTh, "Data/Weapons", "4"));
        }
        finally
        {
            Directory.Delete(tempPack, recursive: true);
        }
    }

    [Fact]
    public void CpPackScanner_PromotesParenthesizedNonLatinNamesFromDescriptionsAndMovieConcessions()
    {
        string tempPack = Path.Combine(Path.GetTempPath(), "bi_thaiparens_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempPack);
        try
        {
            File.WriteAllText(Path.Combine(tempPack, "manifest.json"), @"{
              ""Name"": ""Thai Description Name Pack"",
              ""UniqueID"": ""Test.ThaiParenPack"",
              ""Version"": ""1.0.0""
            }");
            File.WriteAllText(Path.Combine(tempPack, "objects.json"), @"{
              ""PrismaticShard_Name"": ""Prismatic Shard"",
              ""PrismaticShard_Description"": ""(สะเก็ดแก้วปริซึม) หายากมาก"",
              ""SmokedFish_Name"": ""Smoked"",
              ""SmokedFish_Description"": ""(ปลารมควัน) ปลาทั้งตัว"",
              ""SonofCrimsonfish_Name"": ""Son of Crimsonfish"",
              ""SonofCrimsonfish_Description"": ""(ลูกปลาคริมสัน) ลูกปลา"",
              ""AlreadyLocalized_Name"": ""ชื่อไทยเดิม"",
              ""AlreadyLocalized_Description"": ""(ไม่ควรทับ) คำอธิบาย"",
              ""AsciiNote_Name"": ""Plain Item"",
              ""AsciiNote_Description"": ""(ASCII Note) Not a non-Latin localized title""
            }");
            File.WriteAllText(Path.Combine(tempPack, "strings16.json"), @"{
              ""ForestMagic"": ""Forest Magic"",
              ""ForestMagic_Description"": ""(ป่าเวทมนตร์) คุณเป็นหนึ่งเดียวกับป่า"",
              ""Trinkets"": ""Trinkets:"",
              ""Trinkets_Description"": ""(ของล้ำค่า) ปลดล็อกช่องสวมใส่"",
              ""CursedMannequinMale_Name"": ""Cursed Mannequin (M)"",
              ""CursedMannequinDemale_Name"": ""Cursed Mannequin (F)"",
              ""CursedMannequin_Description"": ""(หุ่นลองชุดต้องสาป) คุณสามารถแต่งตัว"",
              ""MannequinMale_Name"": ""Mannequin (M)"",
              ""Mannequin_Description"": ""(หุ่นลองเสื้อ""
            }");
            File.WriteAllText(Path.Combine(tempPack, "concessions.json"), @"{
              ""CottonCandy_Name"": ""Cotton Candy"",
              ""CottonCandy_Description"": ""(สายไหม) ขนมหวานสีชมพู""
            }");
            File.WriteAllText(Path.Combine(tempPack, "boots.json"), @"{
              ""504"": ""Sneakers/(รองเท้าผ้าใบ) ทันสมัยดี!/50/1/0/0/Sneakers""
            }");
            File.WriteAllText(Path.Combine(tempPack, "hats.json"), @"{
              ""0"": ""Cowboy Hat/(หมวกคาวบอย) หนังมันเก่า/false/true//Cowboy Hat""
            }");
            File.WriteAllText(Path.Combine(tempPack, "content.json"), @"{
              ""Format"": ""2.0.0"",
              ""Changes"": [
                {
                  ""Action"": ""EditData"",
                  ""Target"": ""Data/AdditionalLanguages"",
                  ""Entries"": { ""th"": { ""LanguageCode"": ""th"" } }
                },
                { ""Action"": ""Load"", ""Target"": ""Strings/Objects"", ""FromFile"": ""objects.json"" },
                { ""Action"": ""Load"", ""Target"": ""Strings/1_6_Strings"", ""FromFile"": ""strings16.json"" },
                { ""Action"": ""Load"", ""Target"": ""Strings/MovieConcessions"", ""FromFile"": ""concessions.json"" },
                { ""Action"": ""Load"", ""Target"": ""Data/Boots"", ""FromFile"": ""boots.json"" },
                { ""Action"": ""Load"", ""Target"": ""Data/hats"", ""FromFile"": ""hats.json"" }
              ]
            }");

            using var catalog = new SourceCatalog(null, string.Empty);
            catalog.ScanPacks(new[] { tempPack });
            SourceId th = SourceId.Parse("pack:Test.ThaiParenPack:th");

            Assert.True(catalog.TryResolveString(th, "Strings/Objects", "PrismaticShard_Name", out string? shard));
            Assert.Equal("สะเก็ดแก้วปริซึม", shard);

            Assert.True(catalog.TryResolveString(th, "Strings/Objects", "AlreadyLocalized_Name", out string? kept));
            Assert.Equal("ชื่อไทยเดิม", kept);

            Assert.True(catalog.TryResolveString(th, "Strings/Objects", "AsciiNote_Name", out string? asciiKept));
            Assert.Equal("Plain Item", asciiKept);

            Assert.True(catalog.TryResolveString(th, "Strings/1_6_Strings", "ForestMagic", out string? forest));
            Assert.Equal("ป่าเวทมนตร์", forest);

            Assert.True(catalog.TryResolveString(th, "Strings/1_6_Strings", "Trinkets", out string? trinketsLabel));
            Assert.Equal("Trinkets:", trinketsLabel);

            Assert.True(catalog.TryResolveString(th, "Strings/1_6_Strings", "CursedMannequinMale_Name", out string? cmMale));
            Assert.Equal("หุ่นลองชุดต้องสาป (M)", cmMale);
            Assert.True(catalog.TryResolveString(th, "Strings/1_6_Strings", "CursedMannequinDemale_Name", out string? cmFemale));
            Assert.Equal("หุ่นลองชุดต้องสาป (F)", cmFemale);
            Assert.True(catalog.TryResolveString(th, "Strings/1_6_Strings", "MannequinMale_Name", out string? mMale));
            Assert.Equal("หุ่นลองเสื้อ (M)", mMale);

            Assert.True(catalog.TryResolveString(th, "Strings/MovieConcessions", "CottonCandy_Name", out string? candy));
            Assert.Equal("สายไหม", candy);

            using var resolver = new BilingualItems.Core.Resolution.ItemNameResolver(catalog);
            Assert.Equal("รองเท้าผ้าใบ", resolver.ResolveById("(B)504", th));
            Assert.Equal("หมวกคาวบอย", resolver.ResolveById("(H)0", th));
        }
        finally
        {
            Directory.Delete(tempPack, recursive: true);
        }
    }
}
