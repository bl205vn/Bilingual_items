using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Ink-bound vertical typography metrics used for optical line spacing and inline alignment.
/// </summary>
public readonly record struct FontOpticalMetrics(
    float CapTop,
    float InkBottom,
    float OpticalBodyHeight = 0f,
    float BaselineY = 0f)
{
    public float VisualHeight => MathF.Max(1f, InkBottom - CapTop);

    public float EffectiveBodyHeight => OpticalBodyHeight > 0.5f ? OpticalBodyHeight : VisualHeight;

    public float OpticalAlignmentAnchor => BaselineY > 0.5f ? BaselineY : CapTop + (VisualHeight * 0.5f);

    public static FontOpticalMetrics Fallback(int lineSpacing) =>
        new(lineSpacing * 0.12f, lineSpacing * 0.85f);
}

/// <summary>
/// Measures and draws XNB <see cref="SpriteFont"/> assets and BMFont glyphs from PNG pages.
/// </summary>
public interface IBilingualFontHandle : IDisposable
{
    int LineSpacing { get; }

    FontOpticalMetrics OpticalMetrics { get; }

    bool SupportsChar(char ch);

    Vector2 MeasureString(string text);

    (float InkLeft, float InkRight) MeasureHorizontalInkBounds(string text)
    {
        float w = MeasureString(text).X;
        return (0f, w);
    }

    void DrawString(
        SpriteBatch spriteBatch,
        string text,
        Vector2 position,
        Color color,
        float rotation,
        Vector2 origin,
        Vector2 scale,
        SpriteEffects effects,
        float layerDepth);
}
