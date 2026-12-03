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
        OpticalMetrics = ComputeOpticalMetrics(_fontSource, resolvedSize, LineSpacing);
    }

    private static FontOpticalMetrics ComputeOpticalMetrics(IFontSource fontSource, float resolvedSize, int lineSpacing)
    {
        const string capSamples = "AHMT0E";
        const string lowerSamples = "acemnosux";
        const string thaiBodySamples = "กขคงจชซดตทนบปผพฟมยรลวสอ";
        const string cjkSamples = "あかさたなはまやらわ한글漢語";
        const string referenceSamples = "AHMT0EgpyÁệあ한ก";
        const string nonThaiReferenceSamples = "AHMT0EgpyÁệあ한";
        const string thaiDiacriticSamples = "\u0E34\u0E49\u0E38\u0E39";

        fontSource.GetMetricsForSize(resolvedSize, out int ascent, out int descent, out _);
        float fallbackCapTop = MathF.Max(0f, ascent * 0.15f);
        float fallbackInkBottom = Math.Clamp(ascent + MathF.Abs(descent) * 0.45f, fallbackCapTop + 1f, lineSpacing);
        float fallbackBodyHeight = MathF.Max(1f, ascent * 0.68f);

        try
        {
            var tops = new List<float>();
            var bottoms = new List<float>();
            bool hasNonThaiReference = false;
            foreach (char ch in referenceSamples)
            {
                if (TryMeasureGlyphBounds(fontSource, ch, resolvedSize, ascent, lineSpacing, out float top, out float bottom))
                {
                    tops.Add(top);
                    bottoms.Add(bottom);
                    if (nonThaiReferenceSamples.IndexOf(ch) >= 0)
                        hasNonThaiReference = true;
                }
            }

            if (tops.Count > 0 && bottoms.Count > 0)
            {
                tops.Sort();
                bottoms.Sort();
                float capTop = tops[tops.Count / 4];
                float inkBottom = MathF.Max(capTop + 1f, bottoms[(bottoms.Count * 3) / 4]);
                if (!hasNonThaiReference)
                {
                    foreach (char ch in thaiDiacriticSamples)
                    {
                        if (TryMeasureGlyphBounds(fontSource, ch, resolvedSize, ascent, lineSpacing, out float top, out float bottom))
                        {
                            if (top < capTop) capTop = top;
                            if (bottom > inkBottom) inkBottom = bottom;
                        }
                    }
                }

                float capH = MeasureMedianGlyphHeight(fontSource, capSamples, resolvedSize, ascent, lineSpacing);
                float lowerH = MeasureMedianGlyphHeight(fontSource, lowerSamples, resolvedSize, ascent, lineSpacing);
                float thaiH = MeasureMedianGlyphHeight(fontSource, thaiBodySamples, resolvedSize, ascent, lineSpacing);
                float cjkH = MeasureMedianGlyphHeight(fontSource, cjkSamples, resolvedSize, ascent, lineSpacing);

                float bodyHeight;
                if (capH > 0f && lowerH > 0f)
                    bodyHeight = MathF.Max(1f, (capH * 0.52f) + (lowerH * 0.48f));
                else if (capH > 0f && thaiH > 0f)
                    bodyHeight = MathF.Max(1f, (capH * 0.52f) + (MathF.Min(thaiH, capH * 0.82f) * 0.48f));
                else if (capH > 0f)
                    bodyHeight = MathF.Max(1f, capH * 0.84f);
                else if (thaiH > 0f)
                    bodyHeight = MathF.Max(1f, thaiH * 0.84f);
                else if (cjkH > 0f)
                    bodyHeight = MathF.Max(1f, cjkH * 0.78f);
                else
                    bodyHeight = MathF.Max(1f, MathF.Max(inkBottom - capTop, fallbackBodyHeight));

                return new FontOpticalMetrics(capTop, inkBottom, bodyHeight);
            }
        }
        catch
        {
            // Fallback to font-wide ascent/descent metrics if glyph query fails.
        }

        return new FontOpticalMetrics(fallbackCapTop, fallbackInkBottom, fallbackBodyHeight);
    }

    private static bool TryMeasureGlyphBounds(
        IFontSource fontSource,
        int codepoint,
        float resolvedSize,
        int ascent,
        int lineSpacing,
        out float top,
        out float bottom)
    {
        top = 0f;
        bottom = 0f;
        int? glyphId = fontSource.GetGlyphId(codepoint);
        if (!glyphId.HasValue)
            return false;

        fontSource.GetGlyphMetrics(glyphId.Value, resolvedSize, out _, out _, out int y0, out _, out int y1);
        if (y1 <= y0)
            return false;

        top = MathF.Max(0f, ascent + y0);
        bottom = MathF.Min(lineSpacing, ascent + y1);
        return bottom > top;
    }

    private static float MeasureMedianGlyphHeight(
        IFontSource fontSource,
        string samples,
        float resolvedSize,
        int ascent,
        int lineSpacing)
    {
        var heights = new List<float>(samples.Length);
        foreach (char ch in samples)
        {
            if (TryMeasureGlyphBounds(fontSource, ch, resolvedSize, ascent, lineSpacing, out float top, out float bottom))
                heights.Add(bottom - top);
        }
        if (heights.Count == 0)
            return 0f;
        heights.Sort();
        return heights[heights.Count / 2];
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
