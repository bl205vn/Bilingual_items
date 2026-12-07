using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Wraps a MonoGame <see cref="SpriteFont"/> loaded from .xnb behind <see cref="IBilingualFontHandle"/>
/// and precomputes optical glyph bounds for inter-line and inline alignment.
/// </summary>
public sealed class XnbSpriteFontHandle : IBilingualFontHandle
{
    private const string ReferenceSamples = "AHMT0EgpyÁệあ한ก";
    private const string NonThaiReferenceSamples = "AHMT0EgpyÁệあ한";
    private const string ThaiDiacriticSamples = "\u0E34\u0E49\u0E38\u0E39";
    private const string CapSamples = "AHMT0E";
    private const string LowercaseSamples = "acemnosux";
    private const string ThaiBodySamples = "กขคงจชซดตทนบปผพฟมยรลวสอ";
    private const string CjkSamples = "あかさたなはまやらわ한글漢語";
    private const string BaselineSamples = "AHMT0Eacemnosuxกขคงあかさた漢";
    private readonly HashSet<char> _chars;

    public SpriteFont Font { get; }
    public int LineSpacing => Font.LineSpacing;
    public FontOpticalMetrics OpticalMetrics { get; }

    public XnbSpriteFontHandle(SpriteFont font)
    {
        Font = font ?? throw new ArgumentNullException(nameof(font));
        _chars = new HashSet<char>(font.Characters);
        OpticalMetrics = ComputeOpticalMetrics(font);
    }

    public bool SupportsChar(char ch) => _chars.Contains(ch);

    public Vector2 MeasureString(string text) => string.IsNullOrEmpty(text) ? Vector2.Zero : Font.MeasureString(text);

    public (float InkLeft, float InkRight) MeasureHorizontalInkBounds(string text)
    {
        if (string.IsNullOrEmpty(text))
            return (0f, 0f);

        float fallbackWidth = Font.MeasureString(text).X;
        try
        {
            Dictionary<char, SpriteFont.Glyph> glyphs = Font.GetGlyphs();
            if (glyphs.Count == 0)
                return (0f, fallbackWidth);

            float cursorX = 0f;
            float minInkX = float.MaxValue;
            float maxInkX = float.MinValue;
            bool firstGlyph = true;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c is '\r' or '\n')
                    break;

                if (!glyphs.TryGetValue(c, out SpriteFont.Glyph g) &&
                    !(Font.DefaultCharacter.HasValue && glyphs.TryGetValue(Font.DefaultCharacter.Value, out g)))
                {
                    continue;
                }

                float leftBearing = firstGlyph ? MathF.Max(g.LeftSideBearing, 0f) : g.LeftSideBearing;
                firstGlyph = false;
                cursorX += leftBearing;

                if (!char.IsWhiteSpace(c) && g.BoundsInTexture.Width > 0)
                {
                    float gLeft = cursorX + MathF.Max(0f, g.Cropping.X);
                    float gRight = gLeft + g.BoundsInTexture.Width;
                    if (gLeft < minInkX) minInkX = gLeft;
                    if (gRight > maxInkX) maxInkX = gRight;
                }

                cursorX += g.Width + g.RightSideBearing + Font.Spacing;
            }

            if (minInkX < maxInkX)
                return (MathF.Max(0f, minInkX), MathF.Min(MathF.Max(maxInkX, 0f), MathF.Max(fallbackWidth, maxInkX)));
        }
        catch
        {
            // Fall back to standard advance width when headless SpriteFont lacks glyph table.
        }

        return (0f, fallbackWidth);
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
        if (string.IsNullOrEmpty(text))
            return;

        spriteBatch.DrawString(Font, text, position, color, rotation, origin, scale, effects, layerDepth);
    }

    public void Dispose()
    {
        // Lifetime managed by owner ContentManager or Game1.
    }

    private static FontOpticalMetrics ComputeOpticalMetrics(SpriteFont font)
    {
        try
        {
            Dictionary<char, SpriteFont.Glyph> glyphs = font.GetGlyphs();
            bool canReadAlpha = CanReadRgbaTexture(font.Texture);
            var tops = new List<float>();
            var bottoms = new List<float>();
            bool hasNonThaiReference = false;

            foreach (char ch in ReferenceSamples)
            {
                if (TryGetGlyphBounds(font, glyphs, ch, canReadAlpha, out float top, out float bottom))
                {
                    tops.Add(top);
                    bottoms.Add(bottom);
                    if (NonThaiReferenceSamples.IndexOf(ch) >= 0)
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
                    foreach (char ch in ThaiDiacriticSamples)
                    {
                        if (TryGetGlyphBounds(font, glyphs, ch, canReadAlpha, out float top, out float bottom))
                        {
                            if (top < capTop) capTop = top;
                            if (bottom > inkBottom) inkBottom = bottom;
                        }
                    }
                }
                float bodyHeight = ComputeOpticalBodyHeight(font, glyphs, canReadAlpha, inkBottom - capTop);
                float baselineY = MeasureMedianBottom(font, glyphs, BaselineSamples, canReadAlpha);
                return new FontOpticalMetrics(capTop, inkBottom, bodyHeight, baselineY);
            }
        }
        catch { /* fallback cleanly if headless mock SpriteFont lacks glyphs */ }

        return FontOpticalMetrics.Fallback(font.LineSpacing);
    }

    private static bool CanReadRgbaTexture(Texture2D? texture)
    {
        try
        {
            return texture != null && !texture.IsDisposed && texture.Format == SurfaceFormat.Color;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetGlyphBounds(
        SpriteFont font,
        Dictionary<char, SpriteFont.Glyph> glyphs,
        char ch,
        bool canReadAlpha,
        out float top,
        out float bottom)
    {
        top = 0f;
        bottom = 0f;
        if (!glyphs.TryGetValue(ch, out SpriteFont.Glyph g) || g.BoundsInTexture.Height <= 0 || g.BoundsInTexture.Width <= 0)
            return false;

        int minRelY = 0;
        int maxRelY = g.BoundsInTexture.Height - 1;
        if (canReadAlpha && TryFindAlphaVerticalSpan(font.Texture, g.BoundsInTexture, out int alphaTop, out int alphaBottom))
        {
            minRelY = alphaTop;
            maxRelY = alphaBottom;
        }

        top = MathF.Max(0f, g.Cropping.Y + minRelY);
        bottom = MathF.Min(font.LineSpacing, g.Cropping.Y + maxRelY + 1);
        return bottom > top;
    }

    private static bool TryFindAlphaVerticalSpan(Texture2D texture, Rectangle rect, out int minRelY, out int maxRelY)
    {
        minRelY = 0;
        maxRelY = rect.Height - 1;
        if (rect.Width <= 0 || rect.Height <= 0 || rect.Width * rect.Height > 4096)
            return false;

        try
        {
            var pixels = new Color[rect.Width * rect.Height];
            texture.GetData(0, rect, pixels, 0, pixels.Length);

            int firstRow = int.MaxValue;
            int lastRow = int.MinValue;
            for (int y = 0; y < rect.Height; y++)
            {
                int rowOffset = y * rect.Width;
                for (int x = 0; x < rect.Width; x++)
                {
                    if (pixels[rowOffset + x].A > 20)
                    {
                        if (y < firstRow) firstRow = y;
                        if (y > lastRow) lastRow = y;
                        break;
                    }
                }
            }

            if (firstRow <= lastRow)
            {
                minRelY = firstRow;
                maxRelY = lastRow;
                return true;
            }
        }
        catch
        {
            // Fall back to glyph rect bounds if GPU texture readback is disallowed.
        }
        return false;
    }

    private static float ComputeOpticalBodyHeight(
        SpriteFont font,
        Dictionary<char, SpriteFont.Glyph> glyphs,
        bool canReadAlpha,
        float fallbackVisualHeight)
    {
        float capH = MeasureMedianHeight(font, glyphs, CapSamples, canReadAlpha);
        float lowerH = MeasureMedianHeight(font, glyphs, LowercaseSamples, canReadAlpha);
        float thaiH = MeasureMedianHeight(font, glyphs, ThaiBodySamples, canReadAlpha);
        float cjkH = MeasureMedianHeight(font, glyphs, CjkSamples, canReadAlpha);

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

    private static float MeasureMedianHeight(
        SpriteFont font,
        Dictionary<char, SpriteFont.Glyph> glyphs,
        string samples,
        bool canReadAlpha)
    {
        var heights = new List<float>(samples.Length);
        foreach (char ch in samples)
        {
            if (TryGetGlyphBounds(font, glyphs, ch, canReadAlpha, out float top, out float bottom))
                heights.Add(bottom - top);
        }
        if (heights.Count == 0)
            return 0f;
        heights.Sort();
        return heights[heights.Count / 2];
    }

    private static float MeasureMedianBottom(
        SpriteFont font,
        Dictionary<char, SpriteFont.Glyph> glyphs,
        string samples,
        bool canReadAlpha)
    {
        var bottoms = new List<float>(samples.Length);
        foreach (char ch in samples)
        {
            if (TryGetGlyphBounds(font, glyphs, ch, canReadAlpha, out _, out float bottom))
                bottoms.Add(bottom);
        }
        if (bottoms.Count == 0)
            return 0f;
        bottoms.Sort();
        return bottoms[bottoms.Count / 2];
    }
}
