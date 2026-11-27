using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Unified abstraction over Stardew Valley's 3 secondary font backends:
/// XNB <see cref="SpriteFont"/>, disk BMFont XML/text + PNG pages, and TrueType (.ttf/.otf).
/// </summary>
public interface IBilingualFontHandle : IDisposable
{
    int LineSpacing { get; }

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
