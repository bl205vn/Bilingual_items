using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Thread-local draw-scope registry allowing a single Harmony Prefix on <c>SpriteText.drawString</c>
/// to intercept specific un-bilingual or truncated <c>SpriteText</c> item/recipe rows cleanly.
/// </summary>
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
