using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Ink-bound vertical typography metrics used for optical line spacing and inline alignment.
/// </summary>
public readonly record struct FontOpticalMetrics(float CapTop, float InkBottom, float OpticalBodyHeight = 0f)
{
    public float VisualHeight => MathF.Max(1f, InkBottom - CapTop);

    public float EffectiveBodyHeight => OpticalBodyHeight > 0.5f ? OpticalBodyHeight : VisualHeight;

    public static FontOpticalMetrics Fallback(int lineSpacing) =>
        new(lineSpacing * 0.12f, lineSpacing * 0.85f);
}

/// <summary>
/// Unified abstraction over Stardew Valley's 3 secondary font backends:
/// XNB <see cref="SpriteFont"/>, disk BMFont XML/text + PNG pages, and TrueType (.ttf/.otf).
/// </summary>
public interface IBilingualFontHandle : IDisposable
{
    int LineSpacing { get; }

    FontOpticalMetrics OpticalMetrics { get; }

    bool SupportsChar(char ch);

    Vector2 MeasureString(string text);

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
