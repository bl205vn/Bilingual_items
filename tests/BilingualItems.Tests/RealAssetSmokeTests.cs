using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using BilingualItems.Patches;
using Microsoft.Xna.Framework;
using Xunit;

namespace BilingualItems.Tests;

/// <summary>
/// Wave 8 (T-012) offline smoke tests against real Stardew Valley 1.6.15 assemblies,
/// real Content Patcher packs (Kou.ViethoaSV, ELL.StardewValleyTHAI), real .fnt fonts,
/// and the full Phase 1 + Phase 2 Harmony signature catalog.
/// </summary>
public sealed class RealAssetSmokeTests
{
    private const string Stardew1615Path = @"E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15";
    private const string ViethoaPackPath = Stardew1615Path + @"\Mods\Stardew Valley Viethoa";
    private const string ThaiPack1615Path = Stardew1615Path + @"\Mods\Stardew Valley - THAI";
    private const string ThaiFntPath = ThaiPack1615Path + @"\assets\Content\Fonts\Thai.fnt";
    private const string ThaiContentRoot = ThaiPack1615Path + @"\assets\Content";

    [Fact]
    public void BuildAllDescriptors_ValidatesAll32Phase1To3SignaturesAgainstRealStardew1615()
    {
        IReadOnlyList<PatchTargetDescriptor> all = PatchSignatureValidator.BuildAllDescriptors();
        Assert.Equal(37, all.Count); // 11 Phase 1 + 16 Phase 2 + 5 Phase 3 + 5 Phase 4

        foreach (PatchTargetDescriptor desc in all)
        {
            bool valid = PatchSignatureValidator.TryValidateTarget(desc, out var target, out string? error);
            Assert.True(valid, error ?? $"Failed signature validation for '{desc.Name}'");
            Assert.NotNull(target);
        }
    }

    [Fact]
    public void RealVanillaContentAndKouViethoaPack_LoadAndResolveCrossLanguageItems()
    {
        if (!Directory.Exists(ViethoaPackPath))
            return;

        string contentRoot = Path.Combine(Stardew1615Path, "Content");
        Assert.True(Directory.Exists(contentRoot));
        Assert.True(File.Exists(Path.Combine(contentRoot, "Strings", "Objects.xnb")));

        using var catalog = new SourceCatalog(null, contentRoot);
        catalog.ScanPacks(new[] { ViethoaPackPath });

        IReadOnlyList<SourceDescriptor> sources = catalog.GetAvailableSources();
        Assert.Contains(sources, s => s.Id == SourceId.VanillaDefault);
        Assert.Contains(sources, s => s.Id == SourceId.VanillaEnglish);
        Assert.DoesNotContain(sources, s => s.Id.Value == "vanilla:th");

        SourceDescriptor? viPack = sources.FirstOrDefault(s =>
            string.Equals(s.PackId, "Kou.ViethoaSV", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(viPack);

        Assert.True(catalog.TryResolveFont(viPack!.Id, FontRoleKind.DialogueFont, out FontDescriptor? viDialogueFont));
        Assert.True(catalog.TryResolveFont(viPack.Id, FontRoleKind.SmallFont, out FontDescriptor? viSmallFont));
        Assert.NotNull(viDialogueFont);
        Assert.NotNull(viSmallFont);
    }

    [Fact]
    public void RealThaiBmFont_MeasureWithoutCrash()
    {
        if (File.Exists(ThaiFntPath))
        {
            BmFontData data = BmFontParser.ParseFromFile(ThaiFntPath, ThaiContentRoot);
            using var handle = new BmFontDiskHandle(data);
            Assert.True(handle.SupportsChar('ก'));
            Vector2 size = handle.MeasureString("สวัสดี");
            Assert.True(size.X > 0f);
            Assert.True(size.Y > 0f);
            Assert.True(handle.OpticalMetrics.VisualHeight > 0f);
        }
    }

    [Fact]
    public void RealThaiPack_ResolvesLocalizedThaiNamesInsteadOfEnglishFallback()
    {
        if (!Directory.Exists(ThaiPack1615Path))
            return;

        string contentRoot = Path.Combine(Stardew1615Path, "Content");
        using var catalog = new SourceCatalog(null, contentRoot);
        catalog.ScanPacks(new[] { ThaiPack1615Path });

        SourceId thSource = SourceId.Parse("pack:ELL.StardewValleyTHAI:th");
        Assert.True(catalog.TryResolveString(thSource, "Strings/Objects", "PrismaticShard_Name", out string? shard));
        Assert.Equal("สะเก็ดแก้วปริซึม", shard);

        Assert.True(catalog.TryResolveString(thSource, "Strings/Objects", "Parsnip_Name", out string? parsnip));
        Assert.Equal("หัวผักกาด", parsnip);

        Assert.True(catalog.TryResolveString(thSource, "Strings/MovieConcessions", "AppleSlices_Name", out string? appleSlices));
        Assert.Equal("แอปเปิลหั่นชิ้น", appleSlices);

        using var resolver = new ItemNameResolver(catalog);
        Assert.Equal("รองเท้าผ้าใบ", resolver.ResolveById("(B)504", thSource));
        Assert.Equal("หมวกคาวบอย", resolver.ResolveById("(H)0", thSource));

        string? flavored = resolver.ResolveFlavoredObject(
            "(O)SmokedFish",
            StardewValley.Object.PreserveType.SmokedFish,
            "898",
            thSource,
            defaultBaseName: "ปลารมควัน",
            defaultPreservedName: "ลูกปลาคริมสัน");
        Assert.Equal("ปลารมควัน (ลูกปลาคริมสัน)", flavored);

        StructuredTextComposition? eggAny = CraftingRecipePatch.BuildNegativeCategoryIngredientComposition(
            "Egg (Any)",
            "Egg (อันไหนก็ได้)",
            maxWidth: 400f,
            measureComposition: static c => new Vector2(c.FullText.Length * 8f, 24f),
            hideDuplicates: true,
            secondaryFirst: false);
        Assert.NotNull(eggAny);
        Assert.Equal("Egg (Any) / Egg (อันไหนก็ได้)", eggAny!.FullText);
    }
}
