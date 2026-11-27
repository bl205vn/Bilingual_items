using FontStashSharp;
using FontStashSharp.Interfaces;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using DrawingPoint = System.Drawing.Point;
using DrawingRect = System.Drawing.Rectangle;
using FSVertex = FontStashSharp.Interfaces.VertexPositionColorTexture;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Custom FontStashSharp.PlatformAgnostic renderer adapter over Stardew Valley's
/// <see cref="GraphicsDevice"/> and <see cref="SpriteBatch"/>, avoiding FontStashSharp.MonoGame
/// to eliminate MonoGame.Framework NuGet version clashes.
/// </summary>
internal sealed class StardewFontStashRenderer : IFontStashRenderer2, ITexture2DManager, IDisposable
{
    private readonly Func<GraphicsDevice?> _getGraphicsDevice;
    private readonly List<Texture2D> _ownedTextures = new();
    private SpriteBatch? _activeSpriteBatch;
    private bool _disposed;

    public ITexture2DManager TextureManager => this;

    public StardewFontStashRenderer(Func<GraphicsDevice?> getGraphicsDevice)
    {
        _getGraphicsDevice = getGraphicsDevice ?? throw new ArgumentNullException(nameof(getGraphicsDevice));
    }

    public void BeginBatch(SpriteBatch spriteBatch) => _activeSpriteBatch = spriteBatch;

    public void EndBatch() => _activeSpriteBatch = null;

    public object CreateTexture(int width, int height)
    {
        GraphicsDevice gd = _getGraphicsDevice()
            ?? throw new InvalidOperationException("GraphicsDevice is unavailable for TrueType atlas creation.");
        var tex = new Texture2D(gd, width, height);
        _ownedTextures.Add(tex);
        return tex;
    }

    public DrawingPoint GetTextureSize(object texture)
    {
        var tex = (Texture2D)texture;
        return new DrawingPoint(tex.Width, tex.Height);
    }

    public void SetTextureData(object texture, DrawingRect bounds, byte[] data)
    {
        var tex = (Texture2D)texture;
        tex.SetData(0, new Rectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height), data, 0, bounds.Width * bounds.Height * 4);
    }

    public void DrawQuad(
        object texture,
        ref FSVertex topLeft,
        ref FSVertex topRight,
        ref FSVertex bottomLeft,
        ref FSVertex bottomRight)
    {
        if (_activeSpriteBatch == null || texture is not Texture2D tex)
            return;

        float uMin = MathF.Min(topLeft.TextureCoordinate.X, topRight.TextureCoordinate.X);
        float uMax = MathF.Max(topLeft.TextureCoordinate.X, topRight.TextureCoordinate.X);
        float vMin = MathF.Min(topLeft.TextureCoordinate.Y, bottomLeft.TextureCoordinate.Y);
        float vMax = MathF.Max(topLeft.TextureCoordinate.Y, bottomLeft.TextureCoordinate.Y);

        int srcX = (int)MathF.Round(uMin * tex.Width);
        int srcY = (int)MathF.Round(vMin * tex.Height);
        int srcW = Math.Max(1, (int)MathF.Round((uMax - uMin) * tex.Width));
        int srcH = Math.Max(1, (int)MathF.Round((vMax - vMin) * tex.Height));
        var sourceRect = new Rectangle(srcX, srcY, srcW, srcH);

        float dx = topRight.Position.X - topLeft.Position.X;
        float dy = topRight.Position.Y - topLeft.Position.Y;
        float vx = bottomLeft.Position.X - topLeft.Position.X;
        float vy = bottomLeft.Position.Y - topLeft.Position.Y;

        float quadW = MathF.Sqrt(dx * dx + dy * dy);
        float quadH = MathF.Sqrt(vx * vx + vy * vy);
        float rotation = MathF.Atan2(dy, dx);

        var effects = SpriteEffects.None;
        if (topRight.TextureCoordinate.X < topLeft.TextureCoordinate.X)
            effects |= SpriteEffects.FlipHorizontally;
        if (bottomLeft.TextureCoordinate.Y < topLeft.TextureCoordinate.Y)
            effects |= SpriteEffects.FlipVertically;

        float scaleX = quadW / srcW;
        float scaleY = quadH / srcH;
        if (effects.HasFlag(SpriteEffects.FlipHorizontally))
            scaleX = MathF.Abs(scaleX);

        var pos = new Vector2(topLeft.Position.X, topLeft.Position.Y);
        var drawScale = new Vector2(scaleX, scaleY);
        var c = topLeft.Color;
        var color = new Color(c.R, c.G, c.B, c.A);

        _activeSpriteBatch.Draw(tex, pos, sourceRect, color, rotation, Vector2.Zero, drawScale, effects, topLeft.Position.Z);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (Texture2D tex in _ownedTextures)
        {
            if (!tex.IsDisposed)
                tex.Dispose();
        }
        _ownedTextures.Clear();
    }
}
