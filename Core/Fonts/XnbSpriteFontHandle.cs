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
            var tops = new List<float>();
            var bottoms = new List<float>();

            foreach (char ch in ReferenceSamples)
            {
                if (glyphs.TryGetValue(ch, out SpriteFont.Glyph g) && g.BoundsInTexture.Height > 0)
                {
                    tops.Add(MathF.Max(0f, g.Cropping.Y));
                    bottoms.Add(MathF.Min(font.LineSpacing, g.Cropping.Y + g.BoundsInTexture.Height));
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
        }
        catch { /* fallback cleanly if headless mock SpriteFont lacks glyphs */ }

        return FontOpticalMetrics.Fallback(font.LineSpacing);
    }
}
