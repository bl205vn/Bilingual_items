using System.Globalization;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Disk-backed BMFont renderer implementing <see cref="IBilingualFontHandle"/> without XNA ContentManager.
/// Loads XML or AngelCode text .fnt files and resolves PNG page textures directly from disk.
/// Measurement and glyph coverage work 100% headless on CPU; GPU textures are created lazily on first draw.
/// </summary>
public sealed class BmFontDiskHandle : IBilingualFontHandle
{
    private const string ReferenceSamples = "AHMT0EgpyÁệあ한ก";
    private const string NonThaiReferenceSamples = "AHMT0EgpyÁệあ한";
    private const string ThaiDiacriticSamples = "\u0E34\u0E49\u0E38\u0E39";
    private const string CapSamples = "AHMT0E";
    private const string LowercaseSamples = "acemnosux";
    private const string ThaiBodySamples = "กขคงจชซดตทนบปผพฟมยรลวสอ";
    private const string CjkSamples = "あかさたなはまやらわ한글漢語";
    private const string BaselineSamples = "AHMT0Eacemnosuxกขคงあかさた漢";
    private readonly BmFontData _data;
    private readonly float _scale;
    private readonly Func<GraphicsDevice?> _getGraphicsDevice;
    private Dictionary<int, Texture2D>? _pageTextures;
    private bool _disposed;

    public int LineSpacing { get; }
    public FontOpticalMetrics OpticalMetrics { get; }

    public BmFontDiskHandle(BmFontData data, float scale = 1f, int lineSpacingOverride = 0, Func<GraphicsDevice?>? getGraphicsDevice = null)
    {
        _data = data ?? throw new ArgumentNullException(nameof(data));
        _scale = scale > 0f && float.IsFinite(scale) ? scale : 1f;
        _getGraphicsDevice = getGraphicsDevice ?? (() => StardewValley.Game1.graphics?.GraphicsDevice);
        int scaled = Math.Max(1, (int)MathF.Round(_data.LineHeight * _scale));
        LineSpacing = lineSpacingOverride > 0 ? lineSpacingOverride : scaled;
        OpticalMetrics = ComputeOpticalMetrics(_data, _scale, LineSpacing);
    }

    public static BmFontDiskHandle LoadFromFile(string fntPath, string? allowedRoot = null, float scale = 1f, int lineSpacingOverride = 0, Func<GraphicsDevice?>? getGraphicsDevice = null)
    {
        BmFontData data = BmFontParser.ParseFromFile(fntPath, allowedRoot);
        return new BmFontDiskHandle(data, scale, lineSpacingOverride, getGraphicsDevice);
    }

    public bool SupportsChar(char ch) =>
        ch is '\r' or '\n' or '\t' || _data.Glyphs.ContainsKey(ch);

    public Vector2 MeasureString(string text)
    {
        if (string.IsNullOrEmpty(text))
            return Vector2.Zero;

        float maxWidth = 0f;
        float currentX = 0f;
        int lineCount = 1;
        char? prevChar = null;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
                continue;
            if (c == '\n')
            {
                if (currentX > maxWidth) maxWidth = currentX;
                currentX = 0f;
                lineCount++;
                prevChar = null;
                continue;
            }

            if (prevChar.HasValue && _data.Kernings.TryGetValue((prevChar.Value, c), out int kern))
                currentX += kern * _scale;

            if (TryResolveGlyph(c, out BmFontGlyph glyph))
                currentX += glyph.XAdvance * _scale;

            prevChar = c;
        }

        if (currentX > maxWidth)
            maxWidth = currentX;

        return new Vector2(maxWidth, lineCount * LineSpacing);
    }

    public (float InkLeft, float InkRight) MeasureHorizontalInkBounds(string text)
    {
        if (string.IsNullOrEmpty(text))
            return (0f, 0f);

        float currentX = 0f;
        float minInkX = float.MaxValue;
        float maxInkX = float.MinValue;
        char? prevChar = null;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '\r' or '\n')
                break;

            if (prevChar.HasValue && _data.Kernings.TryGetValue((prevChar.Value, c), out int kern))
                currentX += kern * _scale;

            if (TryResolveGlyph(c, out BmFontGlyph glyph))
            {
                if (!char.IsWhiteSpace(c) && glyph.SourceRect.Width > 0)
                {
                    float gLeft = currentX + (glyph.XOffset * _scale);
                    float gRight = gLeft + (glyph.SourceRect.Width * _scale);
                    if (gLeft < minInkX) minInkX = gLeft;
                    if (gRight > maxInkX) maxInkX = gRight;
                }
                currentX += glyph.XAdvance * _scale;
            }

            prevChar = c;
        }

        return minInkX < maxInkX
            ? (MathF.Max(0f, minInkX), MathF.Max(0f, maxInkX))
            : (0f, currentX);
    }

    public void DrawString(
        SpriteBatch spriteBatch,
        string text,
        Vector2 position,
        Color color,
        float rotation,
        Vector2 origin,
        Vector2 scale,
        SpriteEffects effects,
        float layerDepth)
    {
        if (_disposed || spriteBatch == null || string.IsNullOrEmpty(text))
            return;

        Dictionary<int, Texture2D>? textures = EnsureTexturesLoaded(spriteBatch.GraphicsDevice);
        if (textures == null)
            return;

        Vector2 totalSize = effects != SpriteEffects.None ? MeasureString(text) : Vector2.Zero;
        float cursorX = 0f;
        float cursorY = 0f;
        char? prevChar = null;
        Vector2 combinedScale = scale * _scale;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
                continue;
            if (c == '\n')
            {
                cursorX = 0f;
                cursorY += LineSpacing;
                prevChar = null;
                continue;
            }

            if (prevChar.HasValue && _data.Kernings.TryGetValue((prevChar.Value, c), out int kern))
                cursorX += kern * _scale;

            if (TryResolveGlyph(c, out BmFontGlyph glyph))
            {
                if (glyph.SourceRect.Width > 0 && glyph.SourceRect.Height > 0 &&
                    textures.TryGetValue(glyph.Page, out Texture2D? pageTex))
                {
                    float glyphLocalX = cursorX + glyph.XOffset * _scale;
                    float glyphLocalY = cursorY + glyph.YOffset * _scale;
                    if ((effects & SpriteEffects.FlipHorizontally) != 0)
                        glyphLocalX = totalSize.X - glyphLocalX - glyph.SourceRect.Width * _scale;
                    if ((effects & SpriteEffects.FlipVertically) != 0)
                        glyphLocalY = totalSize.Y - glyphLocalY - glyph.SourceRect.Height * _scale;

                    // Convert local scaled offset into origin space so rotation/scale act uniformly
                    Vector2 glyphOrigin = origin / _scale - new Vector2(glyphLocalX / _scale, glyphLocalY / _scale);
                    spriteBatch.Draw(pageTex, position, glyph.SourceRect, color, rotation, glyphOrigin, combinedScale, effects, layerDepth);
                }

                cursorX += glyph.XAdvance * _scale;
            }

            prevChar = c;
        }
    }

    private bool TryResolveGlyph(char c, out BmFontGlyph glyph)
    {
        if (_data.Glyphs.TryGetValue(c, out glyph))
            return true;
        if (_data.Glyphs.TryGetValue('?', out glyph))
            return true;
        if (_data.Glyphs.TryGetValue(' ', out glyph))
            return true;
        glyph = default;
        return false;
    }

    private Dictionary<int, Texture2D>? EnsureTexturesLoaded(GraphicsDevice? fallbackDevice)
    {
        if (_pageTextures != null)
            return _pageTextures;

        GraphicsDevice? gd = _getGraphicsDevice() ?? fallbackDevice;
        if (gd == null)
            return null;

        var loaded = new Dictionary<int, Texture2D>(_data.Pages.Count);
        try
        {
            foreach (var kvp in _data.Pages)
            {
                using FileStream stream = File.OpenRead(kvp.Value);
                loaded[kvp.Key] = Texture2D.FromStream(gd, stream);
            }
            _pageTextures = loaded;
            return _pageTextures;
        }
        catch
        {
            foreach (Texture2D tex in loaded.Values)
                tex.Dispose();
            return null;
        }
    }

    private static FontOpticalMetrics ComputeOpticalMetrics(BmFontData data, float scale, int lineSpacing)
    {
        var tops = new List<float>();
        var bottoms = new List<float>();
        bool hasNonThaiReference = false;

        foreach (char ch in ReferenceSamples)
        {
            if (data.Glyphs.TryGetValue(ch, out BmFontGlyph g) && g.SourceRect.Height > 0)
            {
                tops.Add(MathF.Max(0f, g.YOffset * scale));
                bottoms.Add(MathF.Min(lineSpacing, (g.YOffset + g.SourceRect.Height) * scale));
                if (NonThaiReferenceSamples.IndexOf(ch) >= 0)
                    hasNonThaiReference = true;
            }
        }

        if (tops.Count == 0)
        {
            foreach (BmFontGlyph g in data.Glyphs.Values.Take(32))
            {
                if (g.SourceRect.Height <= 0) continue;
                tops.Add(MathF.Max(0f, g.YOffset * scale));
                bottoms.Add(MathF.Min(lineSpacing, (g.YOffset + g.SourceRect.Height) * scale));
            }
        }

        if (tops.Count > 0 && bottoms.Count > 0)
        {
            tops.Sort();
            bottoms.Sort();
            float capTop = tops[tops.Count / 4];
            float inkBottom = MathF.Max(capTop + 1f, bottoms[(bottoms.Count * 3) / 4]);

            // Thai-only BMFonts lack Latin ascenders/descenders, so expand CapTop/InkBottom
            // to cover Thai above-tone marks and below-vowels for collision-free stacking.
            if (!hasNonThaiReference)
            {
                foreach (char ch in ThaiDiacriticSamples)
                {
                    if (data.Glyphs.TryGetValue(ch, out BmFontGlyph g) && g.SourceRect.Height > 0)
                    {
                        float t = MathF.Max(0f, g.YOffset * scale);
                        float b = MathF.Min(lineSpacing, (g.YOffset + g.SourceRect.Height) * scale);
                        if (t < capTop) capTop = t;
                        if (b > inkBottom) inkBottom = b;
                    }
                }
            }

            float bodyHeight = ComputeOpticalBodyHeight(data, scale, inkBottom - capTop);
            float baselineY = ComputeBaselineY(data, scale, lineSpacing);
            return new FontOpticalMetrics(capTop, inkBottom, bodyHeight, baselineY);
        }

        return FontOpticalMetrics.Fallback(lineSpacing);
    }

    private static float ComputeOpticalBodyHeight(BmFontData data, float scale, float fallbackVisualHeight)
    {
        float capH = MeasureMedianHeight(data, CapSamples, scale);
        float lowerH = MeasureMedianHeight(data, LowercaseSamples, scale);
        float thaiH = MeasureMedianHeight(data, ThaiBodySamples, scale);
        float cjkH = MeasureMedianHeight(data, CjkSamples, scale);

        // Uncropped BMFonts (e.g. every glyph padded to full LineHeight) report capH == lowerH == LineHeight.
        if (capH > 0f && lowerH > 0f && MathF.Abs(capH - lowerH) < 0.5f && capH >= data.LineHeight * scale * 0.92f)
            return MathF.Max(1f, fallbackVisualHeight * 0.58f);

        if (capH > 0f && lowerH > 0f)
            return MathF.Max(1f, (capH * 0.52f) + (lowerH * 0.48f));

        if (capH > 0f && thaiH > 0f)
            return MathF.Max(1f, (capH * 0.52f) + (MathF.Min(thaiH, capH * 0.82f) * 0.48f));

        if (capH > 0f)
            return MathF.Max(1f, capH * 0.84f);

        if (thaiH > 0f)
            return MathF.Max(1f, thaiH * 0.84f);

        if (cjkH > 0f)
            return MathF.Max(1f, cjkH * 0.78f);

        return MathF.Max(1f, fallbackVisualHeight);
    }

    private static float MeasureMedianHeight(BmFontData data, string samples, float scale)
    {
        var heights = new List<float>(samples.Length);
        foreach (char ch in samples)
        {
            if (data.Glyphs.TryGetValue(ch, out BmFontGlyph g) && g.SourceRect.Height > 0)
                heights.Add(g.SourceRect.Height * scale);
        }
        if (heights.Count == 0)
            return 0f;
        heights.Sort();
        return heights[heights.Count / 2];
    }

    private static float ComputeBaselineY(BmFontData data, float scale, int lineSpacing)
    {
        float capH = MeasureMedianHeight(data, CapSamples, scale);
        float lowerH = MeasureMedianHeight(data, LowercaseSamples, scale);
        if (capH > 0f && lowerH > 0f && MathF.Abs(capH - lowerH) < 0.5f && capH >= data.LineHeight * scale * 0.92f)
            return 0f;

        var bottoms = new List<float>(BaselineSamples.Length);
        foreach (char ch in BaselineSamples)
        {
            if (data.Glyphs.TryGetValue(ch, out BmFontGlyph g) && g.SourceRect.Height > 0)
                bottoms.Add(MathF.Min(lineSpacing, (g.YOffset + g.SourceRect.Height) * scale));
        }
        if (bottoms.Count == 0)
            return 0f;
        bottoms.Sort();
        return bottoms[bottoms.Count / 2];
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_pageTextures != null)
        {
            foreach (Texture2D tex in _pageTextures.Values)
                tex.Dispose();
            _pageTextures.Clear();
            _pageTextures = null;
        }
    }
}
