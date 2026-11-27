using BilingualItems.Core.Sources;
using Xunit;

namespace BilingualItems.Tests.Sources;

public sealed class SourceIdAndGuardTests
{
    [Theory]
    [InlineData(null, SourceKind.VanillaDefault, "vanilla:default", "default")]
    [InlineData("", SourceKind.VanillaDefault, "vanilla:default", "default")]
    [InlineData("auto", SourceKind.Auto, "auto", "auto")]
    [InlineData("vanilla:default", SourceKind.VanillaDefault, "vanilla:default", "default")]
    [InlineData("vanilla:en", SourceKind.VanillaLocale, "vanilla:en", "en")]
    [InlineData("EN-US", SourceKind.VanillaLocale, "vanilla:en", "en")]
    [InlineData("vi-VN", SourceKind.VanillaLocale, "vanilla:vi", "vi")]
    [InlineData("pack:Kou.ViethoaSV", SourceKind.ContentPatcherPack, "pack:Kou.ViethoaSV", "")]
    [InlineData("pack:ELL.StardewValleyTHAI:th", SourceKind.ContentPatcherPack, "pack:ELL.StardewValleyTHAI:th", "th")]
    [InlineData("api:SomeMod.Lang:fr", SourceKind.ExternalApi, "api:SomeMod.Lang:fr", "fr")]
    public void Parse_NormalizesAllSourceIdForms(string? input, SourceKind expectedKind, string expectedValue, string expectedLang)
    {
        SourceId id = SourceId.Parse(input);
        Assert.Equal(expectedKind, id.Kind);
        Assert.Equal(expectedValue, id.Value);
        Assert.Equal(expectedLang, id.LanguageCode);
    }

    [Fact]
    public void PathContainmentGuard_RejectsTraversalAndRootedPaths()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "bi_guard_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            Assert.False(PathContainmentGuard.TryResolveWithinRoot(tempRoot, "../secret.json", out _));
            Assert.False(PathContainmentGuard.TryResolveWithinRoot(tempRoot, "assets/../../Windows/win.ini", out _));
            Assert.False(PathContainmentGuard.TryResolveWithinRoot(tempRoot, @"C:\Windows\System32\cmd.exe", out _));
            Assert.False(PathContainmentGuard.TryResolveWithinRoot(tempRoot, "foo:bar.json", out _));

            Assert.True(PathContainmentGuard.TryResolveWithinRoot(tempRoot, "assets/Content/Fonts/Thai.fnt", out string safe));
            Assert.StartsWith(Path.GetFullPath(tempRoot), safe, StringComparison.OrdinalIgnoreCase);

            // RawContentProvider must also reject traversal asset paths (LOCK-05)
            using var raw = new RawContentProvider(() => null, tempRoot);
            Assert.False(raw.TryGetString("../Strings/Objects", "en", "24_Name", out _));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ItemOwnerTracker_ResolvesByPrefixAndJsoncI18n()
    {
        string tempMod = Path.Combine(Path.GetTempPath(), "bi_owner_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(tempMod, "i18n"));
        try
        {
            File.WriteAllText(Path.Combine(tempMod, "i18n", "vi.json"), @"{
              // Trailing comma & comment check
              ""FlashShifter.StardewValleyExpandedCP_Starfruit_Wine.name"": ""Rượu Khế Mở Rộng"",
            }");

            var tracker = new ItemOwnerTracker();
            tracker.RegisterModDirectories(new[] { ("FlashShifter.StardewValleyExpandedCP", tempMod) });

            string qid = "(O)FlashShifter.StardewValleyExpandedCP_Starfruit_Wine";
            Assert.Equal("FlashShifter.StardewValleyExpandedCP", tracker.GetOwnerModId(qid));

            bool ok = tracker.TryResolveOwnerTranslation(
                qid,
                "vi",
                "{{i18n:FlashShifter.StardewValleyExpandedCP_Starfruit_Wine.name}}",
                out string? translated);

            Assert.True(ok);
            Assert.Equal("Rượu Khế Mở Rộng", translated);
        }
        finally
        {
            Directory.Delete(tempMod, recursive: true);
        }
    }

    [Fact]
    public void EnumerateBuiltInLocaleCodes_ExcludesUnsupportedThaiAndContains13SupportedLocales()
    {
        string[] codes = SourceId.EnumerateBuiltInLocaleCodes().ToArray();

        Assert.DoesNotContain("th", codes, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(13, codes.Length);
        foreach (string code in codes)
            Assert.True(SourceId.IsBuiltInLanguage(code));
    }
}
