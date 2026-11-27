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

        foreach (char ch in ReferenceSamples)
        {
            if (data.Glyphs.TryGetValue(ch, out BmFontGlyph g) && g.SourceRect.Height > 0)
            {
                tops.Add(MathF.Max(0f, g.YOffset * scale));
                bottoms.Add(MathF.Min(lineSpacing, (g.YOffset + g.SourceRect.Height) * scale));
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
            return new FontOpticalMetrics(capTop, inkBottom);
        }

        return FontOpticalMetrics.Fallback(lineSpacing);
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
