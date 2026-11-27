using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Wraps a MonoGame <see cref="SpriteFont"/> loaded from .xnb behind <see cref="IBilingualFontHandle"/>.
/// Does not dispose the shared XNB font directly unless owned cleanly by ContentManager unload.
/// </summary>
public sealed class XnbSpriteFontHandle : IBilingualFontHandle
{
    private readonly HashSet<char> _chars;

    public SpriteFont Font { get; }

    public int LineSpacing => Font.LineSpacing;

    public XnbSpriteFontHandle(SpriteFont font)
    {
        Font = font ?? throw new ArgumentNullException(nameof(font));
        _chars = new HashSet<char>(font.Characters);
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
}
