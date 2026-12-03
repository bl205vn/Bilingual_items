using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using BilingualItems.Patches;
using Microsoft.Xna.Framework;
using Xunit;

namespace BilingualItems.Tests;

/// <summary>
/// Phase 2 Wave 8 (T-012) offline smoke tests against real Stardew Valley 1.6.15 assemblies,
/// real Content Patcher packs (Kou.ViethoaSV, ELL.StardewValleyTHAI), real .fnt/.ttf fonts,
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
    public void RealThaiBmFontAndSystemTrueType_MeasureWithoutCrash()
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

        string? ttfPath = new[]
        {
            @"C:\Windows\Fonts\segoeui.ttf",
            @"C:\Windows\Fonts\arial.ttf",
            @"C:\Windows\Fonts\tahoma.ttf"
        }.FirstOrDefault(File.Exists);

        if (ttfPath != null)
        {
            using var ttf = new TrueTypeFontHandle(ttfPath, 24f, getGraphicsDevice: () => null);
            Assert.True(ttf.LineSpacing > 0);
            Assert.True(ttf.OpticalMetrics.VisualHeight > 0f);
            Assert.True(ttf.OpticalMetrics.EffectiveBodyHeight > 8f);
            Assert.True(ttf.MeasureString("Parsnip").X > 0f);

            // TrueType fonts must participate in optical scaling across SmallFont and DialogueFont modes.
            var mockSmall = new StubFontHandle(28, new FontOpticalMetrics(2f, 20f, 13f));
            float ttfSmallMode = BilingualFontRenderer.ResolveSmallSurfaceOpticalScale(SecondaryFontSizeMode.Small, mockSmall, ttf);
            float ttfMatchMode = BilingualFontRenderer.ResolveSmallSurfaceOpticalScale(SecondaryFontSizeMode.MatchPrimary, mockSmall, ttf);
            Assert.True(ttfSmallMode < ttfMatchMode);

            var mockDlg = new StubFontHandle(42, new FontOpticalMetrics(4f, 32f, 22f));
            float dlgSmall = BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.Small, mockDlg, ttf, isDialogue: true, allowTtfOpticalMatch: false);
            float dlgMatch = BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.MatchPrimary, mockDlg, ttf, isDialogue: true, allowTtfOpticalMatch: false);
            float dlgLarge = BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.Large, mockDlg, ttf, isDialogue: true, allowTtfOpticalMatch: false);
            Assert.True(dlgSmall < dlgMatch && dlgMatch < dlgLarge);
        }
    }

    private sealed class StubFontHandle : IBilingualFontHandle
    {
        public int LineSpacing { get; }
        public FontOpticalMetrics OpticalMetrics { get; }
        public StubFontHandle(int lineSpacing, FontOpticalMetrics metrics)
        {
            LineSpacing = lineSpacing;
            OpticalMetrics = metrics;
        }
        public bool SupportsChar(char ch) => true;
        public Vector2 MeasureString(string text) => new(text.Length * 10f, LineSpacing);
        public void DrawString(Microsoft.Xna.Framework.Graphics.SpriteBatch sb, string t, Vector2 p, Color c, float r, Vector2 o, Vector2 s, Microsoft.Xna.Framework.Graphics.SpriteEffects e, float l) { }
        public void Dispose() { }
    }
}
