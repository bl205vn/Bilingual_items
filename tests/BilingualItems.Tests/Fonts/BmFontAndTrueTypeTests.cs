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

    [Fact]
    public void ThaiBmFontAndTahomaTtf_ComputeOpticalMetricsAndMeasureCombiningVowelsAndTones()
    {
        // 1. Synthetic Thai-only BMFont (no Latin glyphs) with base consonants, above/below vowels, and tone marks
        string tempDir = Path.Combine(Path.GetTempPath(), "bi_thai_bmf_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllBytes(Path.Combine(tempDir, "thai_0.png"), new byte[] { 137, 80, 78, 71 });
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(@"info face=""ThaiOnly"" size=48");
            sb.AppendLine(@"common lineHeight=48 base=35 scaleW=512 scaleH=512 pages=1");
            sb.AppendLine(@"page id=0 file=""thai_0""");

            // Thai consonants used in ThaiBodySamples + item names ("กุ้งมังกร", "น้ำผึ้งป่า", "พาร์สนิป", "ไทย")
            char[] consonants = "กขคงจชซดตทนบปผพฟมยรลวสอไท".ToCharArray();
            // Above/below vowels & tone marks (zero xadvance, stacked above/below base)
            char[] combining = { '\u0E31', '\u0E33', '\u0E34', '\u0E36', '\u0E38', '\u0E47', '\u0E48', '\u0E49', '\u0E4C' };
            int totalChars = consonants.Length + combining.Length + 1;
            sb.AppendLine($"chars count={totalChars}");
            sb.AppendLine(@"char id=32 x=0 y=0 width=1 height=1 xoffset=0 yoffset=0 xadvance=10 page=0 chnl=15");
            foreach (char ch in consonants)
                sb.AppendLine($@"char id={(int)ch} x=0 y=0 width=15 height=18 xoffset=2 yoffset=18 xadvance=19 page=0 chnl=15");
            foreach (char ch in combining)
            {
                bool below = ch == '\u0E38';
                int yOff = below ? 37 : 4;
                sb.AppendLine($@"char id={(int)ch} x=0 y=0 width=10 height=7 xoffset=-10 yoffset={yOff} xadvance=0 page=0 chnl=15");
            }

            string fntPath = Path.Combine(tempDir, "thai_only.fnt");
            File.WriteAllText(fntPath, sb.ToString());

            BmFontData data = BmFontParser.ParseFromFile(fntPath, tempDir);
            using var thaiOnly = new BmFontDiskHandle(data);

            // ThaiBodySamples fallback must compute a sane body height even with zero Latin glyphs,
            // while CapTop/InkBottom cover Thai above-tones (y=4) and below-vowels (bottom=44).
            Assert.True(thaiOnly.OpticalMetrics.VisualHeight >= 35f);
            Assert.Equal(4f, thaiOnly.OpticalMetrics.CapTop, precision: 2);
            Assert.Equal(44f, thaiOnly.OpticalMetrics.InkBottom, precision: 2);
            Assert.Equal(18f * 0.84f, thaiOnly.OpticalMetrics.EffectiveBodyHeight, precision: 2);
            Assert.True(thaiOnly.SupportsChar('ก'));
            Assert.True(thaiOnly.SupportsChar('\u0E38'));
            Assert.True(thaiOnly.SupportsChar('\u0E49'));

            Vector2 lobsterSize = thaiOnly.MeasureString("กุ้งมังกร");
            Vector2 honeySize = thaiOnly.MeasureString("น้ำผึ้งป่า");
            Assert.Equal(6 * 19f, lobsterSize.X, precision: 1); // 6 base consonants + 3 zero-advance combining marks
            Assert.Equal(48f, lobsterSize.Y);
            Assert.True(honeySize.X > 0f);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }

        // 2. Real Thai.fnt (1.6.15 mod pack) if present on disk
        string realThaiFnt = @"E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Mods\Stardew Valley - THAI\assets\Content\Fonts\Thai.fnt";
        string realThaiRoot = @"E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Mods\Stardew Valley - THAI\assets\Content";
        if (File.Exists(realThaiFnt))
        {
            BmFontData realData = BmFontParser.ParseFromFile(realThaiFnt, realThaiRoot);
            using var realHandle = new BmFontDiskHandle(realData);
            Assert.True(realHandle.SupportsChar('\u0E38')); // Sara U (below)
            Assert.True(realHandle.SupportsChar('\u0E49')); // Mai Tho (above tone)
            Assert.True(realHandle.SupportsChar('\u0E36')); // Sara Ue (above)
            Assert.True(realHandle.OpticalMetrics.EffectiveBodyHeight > 12f);
            Vector2 realMeasure = realHandle.MeasureString("กุ้งมังกร น้ำผึ้งป่า พาร์สนิป");
            Assert.True(realMeasure.X > 100f);
            Assert.Equal(realData.LineHeight, realMeasure.Y);
        }

        // 3. System tahoma.ttf (Thai + Latin + Vietnamese) if present
        string tahomaPath = @"C:\Windows\Fonts\tahoma.ttf";
        if (File.Exists(tahomaPath))
        {
            using var tahoma = new TrueTypeFontHandle(tahomaPath, 24f, getGraphicsDevice: () => null);
            Assert.True(tahoma.SupportsChar('ก'));
            Assert.True(tahoma.SupportsChar('\u0E38'));
            Assert.True(tahoma.SupportsChar('\u0E49'));
            Assert.True(tahoma.SupportsChar('\u0E4C'));
            Assert.True(tahoma.OpticalMetrics.EffectiveBodyHeight > 8f);
            Vector2 thaiTtfSize = tahoma.MeasureString("กุ้งมังกร");
            Assert.True(thaiTtfSize.X > 0f && thaiTtfSize.Y > 0f);
        }
    }
}
