using FontStashSharp;
using FontStashSharp.Interfaces;
using FontStashSharp.Rasterizers.StbTrueTypeSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using NumVector2 = System.Numerics.Vector2;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// TrueType (.ttf/.otf) backend powered by FontStashSharp + StbTrueTypeSharp.
/// Supports CPU-only glyph/metric queries cleanly in headless tests and GPU atlas drawing in-game.
/// </summary>
public sealed class TrueTypeFontHandle : IBilingualFontHandle
{
    private readonly FontSystem _fontSystem;
    private readonly SpriteFontBase _font;
    private readonly IFontSource _fontSource;
    private readonly StardewFontStashRenderer _renderer;
    private bool _disposed;

    public int LineSpacing { get; }
    public FontOpticalMetrics OpticalMetrics { get; }

    public TrueTypeFontHandle(string fontFilePath, float pixelSize, Func<GraphicsDevice?>? getGraphicsDevice = null)
    {
        if (string.IsNullOrWhiteSpace(fontFilePath) || !File.Exists(fontFilePath))
            throw new FileNotFoundException("TrueType/OpenType font file not found.", fontFilePath);

        float resolvedSize = pixelSize > 4f && float.IsFinite(pixelSize) ? pixelSize : 20f;
        byte[] fontBytes = File.ReadAllBytes(fontFilePath);
        _renderer = new StardewFontStashRenderer(getGraphicsDevice ?? (() => StardewValley.Game1.graphics?.GraphicsDevice));
        _fontSystem = new FontSystem();
        _fontSystem.AddFont(fontBytes);
        _font = _fontSystem.GetFont(resolvedSize);
        LineSpacing = Math.Max(1, _font.LineHeight);

        var loader = new StbTrueTypeSharpLoader(new StbTrueTypeSharpSettings());
        _fontSource = loader.Load(fontBytes);
        _fontSource.GetMetricsForSize(resolvedSize, out int ascent, out int descent, out _);
        float capTop = MathF.Max(0f, ascent * 0.15f);
        float inkBottom = Math.Clamp(ascent + MathF.Abs(descent) * 0.45f, capTop + 1f, LineSpacing);
        OpticalMetrics = new FontOpticalMetrics(capTop, inkBottom);
    }

    public bool SupportsChar(char ch)
    {
        if (ch is '\r' or '\n' or '\t')
            return true;

        return _fontSource.GetGlyphId(ch).HasValue;
    }

    public Vector2 MeasureString(string text)
    {
        if (_disposed || string.IsNullOrEmpty(text))
            return Vector2.Zero;

        NumVector2 measured = _font.MeasureString(text);
        return new Vector2(measured.X, measured.Y);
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

        _renderer.BeginBatch(spriteBatch);
        try
        {
            var fsColor = new FSColor(color.R, color.G, color.B, color.A);
            _font.DrawText(
                _renderer,
                text,
                new NumVector2(position.X, position.Y),
                fsColor,
                rotation,
                new NumVector2(origin.X, origin.Y),
                new NumVector2(scale.X, scale.Y),
                layerDepth);
        }
        finally
        {
            _renderer.EndBatch();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        (_fontSource as IDisposable)?.Dispose();
        _fontSystem.Dispose();
        _renderer.Dispose();
    }
}
