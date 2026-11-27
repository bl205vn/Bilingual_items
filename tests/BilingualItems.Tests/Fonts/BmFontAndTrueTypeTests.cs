using BilingualItems.Core.Fonts;
using Microsoft.Xna.Framework;
using Xunit;

namespace BilingualItems.Tests.Fonts;

public sealed class BmFontAndTrueTypeTests
{
    [Fact]
    public void BmFontParser_ParsesRealThaiXmlWithExtensionlessPngPages()
    {
        string thaiFnt = @"E:\SteamLibrary\steamapps\common\Stardew Valley\Mods\Stardew Valley - THAI\assets\Content\Fonts\Thai.fnt";
        if (!File.Exists(thaiFnt))
            return;

        string root = @"E:\SteamLibrary\steamapps\common\Stardew Valley\Mods\Stardew Valley - THAI\assets\Content";
        BmFontData data = BmFontParser.ParseFromFile(thaiFnt, root);

        Assert.True(data.LineHeight > 0);
        Assert.True(data.Pages.Count >= 2);
        Assert.EndsWith("Thai_0.png", data.Pages[0], StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(data.Pages[0]));
        Assert.True(data.Glyphs.ContainsKey('ก'));

        using var handle = new BmFontDiskHandle(data);
        Assert.True(handle.SupportsChar('ก'));
        Vector2 size = handle.MeasureString("กขค");
        Assert.True(size.X > 0f);
        Assert.Equal(data.LineHeight, size.Y);
    }

    [Fact]
    public void BmFontParser_ParsesAngelCodeTextAndAppliesKerningAndTraversalGuard()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "bi_bmf_txt_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllBytes(Path.Combine(tempDir, "font_0.png"), new byte[] { 137, 80, 78, 71 });
            string textFnt = Path.Combine(tempDir, "test.fnt");
            File.WriteAllText(textFnt, @"info face=""Test"" size=24
common lineHeight=24 base=18 scaleW=64 scaleH=64 pages=1
page id=0 file=""font_0""
chars count=2
char id=65 x=0 y=0 width=10 height=16 xoffset=0 yoffset=0 xadvance=12 page=0 chnl=15
char id=86 x=10 y=0 width=10 height=16 xoffset=0 yoffset=0 xadvance=12 page=0 chnl=15
kernings count=1
kerning first=65 second=86 amount=-2");

            BmFontData data = BmFontParser.ParseFromFile(textFnt, tempDir);
            using var handle = new BmFontDiskHandle(data);
            Vector2 av = handle.MeasureString("AV");
            Assert.Equal(22f, av.X); // 12 + (-2 kerning) + 12

            string evilFnt = Path.Combine(tempDir, "evil.fnt");
            File.WriteAllText(evilFnt, @"common lineHeight=24
page id=0 file=""../../escape.png""");
            Assert.Throws<FormatException>(() => BmFontParser.ParseFromFile(evilFnt, tempDir));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void TrueTypeFontHandle_LoadsAndMeasuresRealSystemTtfHeadlessly()
    {
        string? ttfPath = new[]
        {
            @"C:\Windows\Fonts\segoeui.ttf",
            @"C:\Windows\Fonts\arial.ttf",
            @"C:\Windows\Fonts\tahoma.ttf"
        }.FirstOrDefault(File.Exists);

        if (ttfPath == null)
            return;

        using var handle = new TrueTypeFontHandle(ttfPath, 22f, getGraphicsDevice: () => null);
        Assert.True(handle.LineSpacing > 0);
        Assert.True(handle.SupportsChar('A'));
        Assert.True(handle.SupportsChar('ệ'));

        Vector2 enSize = handle.MeasureString("Parsnip");
        Vector2 viSize = handle.MeasureString("Củ cải trắng");
        Assert.True(enSize.X > 0f && enSize.Y > 0f);
        Assert.True(viSize.X > enSize.X);
    }
}
