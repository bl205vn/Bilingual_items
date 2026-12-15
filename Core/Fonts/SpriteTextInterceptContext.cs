using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Thread-local draw-scope registry allowing a single Harmony Prefix on <c>SpriteText.drawString</c>
/// to intercept specific un-bilingual or truncated <c>SpriteText</c> item/recipe rows cleanly.
/// </summary>
/// <remarks>
/// Scope bridge: a menu patch <c>Prefix</c> pushes <see cref="InterceptEntry"/> handlers via <see cref="BeginScope"/>;
/// <c>SpriteTextPatch</c> invokes <see cref="TryIntercept"/> during <c>SpriteText.drawString</c> and draws matched labels
/// via <see cref="DrawCompositionAt"/> (entering <see cref="BilingualRenderScope"/>) until <c>Postfix</c>/<c>Finalizer</c> disposes the scope.
/// </remarks>
public static class SpriteTextInterceptContext
{
    public delegate bool InterceptHandler(
        SpriteBatch b,
        string s,
        int x,
        int y,
        float alpha,
        float layerDepth,
        Color? color,
        SpriteEffects effects);

    public sealed record InterceptEntry(
        string ExpectedText,
        bool PrefixMatch,
        int MatchX,
        int MatchY,
        bool IgnoreCoordinates,
        InterceptHandler Handler);

    [ThreadStatic]
    private static List<InterceptEntry>? _activeEntries;

    [ThreadStatic]
    private static bool _inHandler;

    public static Color ResolveSpriteFontColor(Color? color, float alpha) =>
        (color ?? new Color(86, 22, 12)) * alpha;

    public static Color ResolveSpriteTextShadowColor(Color? color, float alpha)
    {
        if (color == null || (color.Value.R + color.Value.G + color.Value.B) < 380)
        {
            Color baseShadow = new(206, 156, 95);
            try
            {
                if (StardewValley.Game1.textShadowColor != default)
                    baseShadow = StardewValley.Game1.textShadowColor;
            }
            catch { /* Headless unit test fallback */ }
            return baseShadow * alpha;
        }
        return Color.Black * (0.30f * alpha);
    }

    public static void DrawSpriteFontWithSpriteTextStyle(
        SpriteBatch b,
        SpriteFont font,
        string text,
        Vector2 position,
        Color? rawColor,
        float alpha,
        float scale,
        float layerDepth)
    {
        if (b == null || font == null || string.IsNullOrEmpty(text))
            return;

        Color inkColor = ResolveSpriteFontColor(rawColor, alpha);
        Color shadowColor = ResolveSpriteTextShadowColor(rawColor, alpha);
        Vector2 scaleVec = new(scale, scale);
        float shadowDepth = layerDepth > 0.001f ? layerDepth - 0.0002f : layerDepth;
        float boldDepth = layerDepth > 0.001f ? layerDepth - 0.0001f : layerDepth;

        float shadowStep = MathF.Max(1.5f, 2f * scale);
        DrawSinglePass(b, font, text, position + new Vector2(shadowStep, shadowStep), shadowColor, scaleVec, shadowDepth);
        DrawSinglePass(b, font, text, position + new Vector2(0f, shadowStep), shadowColor, scaleVec, shadowDepth);
        DrawSinglePass(b, font, text, position + new Vector2(MathF.Max(1f, 1f * scale), 0f), inkColor * 0.55f, scaleVec, boldDepth);
        DrawSinglePass(b, font, text, position, inkColor, scaleVec, layerDepth);
    }

    public static void DrawCompositionAt(
        SpriteBatch b,
        SpriteFont font,
        StructuredTextComposition comp,
        Vector2 position,
        Color? rawColor,
        float alpha,
        float layerDepth)
    {
        using (BilingualRenderScope.Begin())
        {
            BilingualRenderScope.RegisterScopedSubstitution(comp.FullText, comp);
            DrawSpriteFontWithSpriteTextStyle(
                b,
                font,
                comp.FullText,
                position,
                rawColor,
                alpha,
                scale: 1f,
                layerDepth);
        }
    }

    private static void DrawSinglePass(
        SpriteBatch b,
        SpriteFont font,
        string text,
        Vector2 pos,
        Color color,
        Vector2 scaleVec,
        float layerDepth)
    {
        if (!BilingualFontRenderer.TryDrawString(b, font, text, pos, color, 0f, Vector2.Zero, scaleVec, SpriteEffects.None, layerDepth))
            b.DrawString(font, text, pos, color, 0f, Vector2.Zero, scaleVec, SpriteEffects.None, layerDepth);
    }

    public static IDisposable BeginScope(IReadOnlyList<InterceptEntry> entries)
    {
        List<InterceptEntry>? prev = _activeEntries;
        var current = new List<InterceptEntry>(entries.Count);
        current.AddRange(entries);
        _activeEntries = current;
        return new ScopeCookie(prev);
    }

    public static bool TryIntercept(
        SpriteBatch? b,
        string? s,
        int x,
        int y,
        float alpha,
        float layerDepth,
        Color? color)
    {
        if (_inHandler)
            return false;

        List<InterceptEntry>? entries = _activeEntries;
        if (b == null || string.IsNullOrEmpty(s) || entries == null || entries.Count == 0)
            return false;

        for (int i = 0; i < entries.Count; i++)
        {
            InterceptEntry entry = entries[i];
            if (!entry.IgnoreCoordinates && (Math.Abs(x - entry.MatchX) > 3 || Math.Abs(y - entry.MatchY) > 3))
                continue;

            bool textMatches = entry.PrefixMatch
                ? s.StartsWith(entry.ExpectedText, StringComparison.Ordinal)
                : string.Equals(s, entry.ExpectedText, StringComparison.Ordinal);

            if (!textMatches)
                continue;

            _inHandler = true;
            try
            {
                return entry.Handler(b, s, x, y, alpha, layerDepth, color, SpriteEffects.None);
            }
            finally
            {
                _inHandler = false;
            }
        }

        return false;
    }

    public static void Reset()
    {
        _activeEntries = null;
        _inHandler = false;
    }

    private sealed class ScopeCookie : IDisposable
    {
        private List<InterceptEntry>? _previous;
        private int _disposed;

        public ScopeCookie(List<InterceptEntry>? previous) => _previous = previous;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _activeEntries = _previous;
                _previous = null;
            }
        }
    }
}
