using System.Collections.Concurrent;
using System.Text;
using Microsoft.Xna.Framework;

namespace BilingualItems.Core.Fonts;

public sealed record FontTextRun(
    string Text,
    IBilingualFontHandle Handle,
    Vector2 Offset,
    Vector2 Size,
    float ScaleMultiplier = 1f);

public sealed record TextRunPlan(
    IReadOnlyList<FontTextRun> Runs,
    Vector2 TotalSize,
    int LineCount);

/// <summary>
/// Plans NFC-normalized, Fixed-Role text runs over abstracted <see cref="IBilingualFontHandle"/> instances
/// across .xnb, .fnt, and .ttf backends. Supports SecondaryFirst invariance and optional secondary scaling.
/// </summary>
public static class BilingualRunPlanner
{
    private const int MaxCacheEntries = 512;
    private static readonly ConcurrentDictionary<string, TextRunPlan?> Cache = new(StringComparer.Ordinal);

    public static void ClearCache() => Cache.Clear();

    public static TextRunPlan? Plan(
        string? rawText,
        IBilingualFontHandle primaryHandle,
        IBilingualFontHandle? secondaryHandle,
        float secondaryScale = 1f)
    {
        if (string.IsNullOrEmpty(rawText) || primaryHandle == null)
            return null;

        string resolvedText = BilingualStringTracker.ResolveEffectiveText(rawText, out StructuredTextComposition? composition);
        string nfcText = resolvedText.Normalize(NormalizationForm.FormC);
        bool normalizedChanged = !string.Equals(rawText, nfcText, StringComparison.Ordinal);

        if (composition == null && !normalizedChanged && secondaryHandle == null)
        {
            if (AllCharsSupported(nfcText, primaryHandle))
                return null;
        }

        string cacheKey = BuildCacheKey(rawText, primaryHandle, secondaryHandle, secondaryScale, composition);
        if (Cache.TryGetValue(cacheKey, out TextRunPlan? cached))
            return cached;

        TextRunPlan? plan = BuildPlan(nfcText, primaryHandle, secondaryHandle, secondaryScale, composition);
        if (Cache.Count >= MaxCacheEntries)
            Cache.Clear();
        Cache[cacheKey] = plan;
        return plan;
    }

    private static TextRunPlan? BuildPlan(
        string text,
        IBilingualFontHandle primaryHandle,
        IBilingualFontHandle? secondaryHandle,
        float secondaryScale,
        StructuredTextComposition? composition)
    {
        bool wasMeasuring = BilingualFontRenderer.IsMeasuringActive;
        BilingualFontRenderer.IsMeasuringActive = true;
        try
        {
            string[] lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            var runs = new List<FontTextRun>();
            float currentY = 0f;
            float maxLineWidth = 0f;
            int offset = 0;

            for (int lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                string line = lines[lineIdx];
                if (line.Length == 0)
                {
                    currentY += primaryHandle.LineSpacing;
                    offset += NewlineLength(text, offset);
                    continue;
                }

                var lineRuns = PlanLine(line, offset, currentY, primaryHandle, secondaryHandle, secondaryScale, composition);
                float lineWidth = 0f;
                float lineHeight = 0f;

                foreach (FontTextRun r in lineRuns)
                {
                    lineWidth += r.Size.X;
                    float h = MathF.Max(r.Size.Y, r.Handle.LineSpacing * r.ScaleMultiplier);
                    if (h > lineHeight)
                        lineHeight = h;
                }

                if (lineHeight <= 0f)
                    lineHeight = primaryHandle.LineSpacing;
                if (lineWidth > maxLineWidth)
                    maxLineWidth = lineWidth;

                runs.AddRange(lineRuns);
                currentY += lineHeight;
                offset += line.Length + NewlineLength(text, offset + line.Length);
            }

            return new TextRunPlan(runs, new Vector2(maxLineWidth, currentY), lines.Length);
        }
        finally
        {
            BilingualFontRenderer.IsMeasuringActive = wasMeasuring;
        }
    }

    private static List<FontTextRun> PlanLine(
        string line,
        int baseOffset,
        float currentY,
        IBilingualFontHandle primaryHandle,
        IBilingualFontHandle? secondaryHandle,
        float secondaryScale,
        StructuredTextComposition? composition)
    {
        var result = new List<FontTextRun>();
        var buffer = new StringBuilder();
        IBilingualFontHandle currentHandle = primaryHandle;
        float currentScale = 1f;
        float lineX = 0f;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            FontRole role = composition?.GetRoleAt(baseOffset + i) ?? FontRole.Primary;
            IBilingualFontHandle targetHandle;
            float targetScale;

            if (composition != null)
            {
                if (role == FontRole.Secondary && secondaryHandle != null && secondaryHandle.SupportsChar(c))
                {
                    targetHandle = secondaryHandle;
                    targetScale = secondaryScale;
                }
                else if (role == FontRole.Secondary && primaryHandle.SupportsChar(c))
                {
                    targetHandle = primaryHandle;
                    targetScale = 1f;
                }
                else if (role == FontRole.Primary && (primaryHandle.SupportsChar(c) || c == ' ' || c == '\t'))
                {
                    targetHandle = primaryHandle;
                    targetScale = 1f;
                }
                else if (secondaryHandle != null && secondaryHandle.SupportsChar(c))
                {
                    targetHandle = secondaryHandle;
                    targetScale = secondaryScale;
                }
                else
                {
                    c = ChooseSafeFallbackChar(primaryHandle, c, out bool skipChar);
                    if (skipChar)
                        continue;
                    targetHandle = primaryHandle;
                    targetScale = 1f;
                }
            }
            else
            {
                bool inPrimary = primaryHandle.SupportsChar(c);
                bool inSecondary = secondaryHandle != null && secondaryHandle.SupportsChar(c);
                if (!inPrimary && inSecondary)
                {
                    targetHandle = secondaryHandle!;
                    targetScale = secondaryScale;
                }
                else if (inPrimary || c is '\r' or '\n' or '\t' or ' ')
                {
                    targetHandle = primaryHandle;
                    targetScale = 1f;
                }
                else
                {
                    c = ChooseSafeFallbackChar(primaryHandle, c, out bool skipChar);
                    if (skipChar)
                        continue;
                    targetHandle = primaryHandle;
                    targetScale = 1f;
                }
            }

            if (buffer.Length > 0 && (!ReferenceEquals(targetHandle, currentHandle) || MathF.Abs(targetScale - currentScale) > 0.001f))
            {
                string chunk = buffer.ToString();
                Vector2 sz = currentHandle.MeasureString(chunk) * currentScale;
                result.Add(new FontTextRun(chunk, currentHandle, new Vector2(lineX, currentY), sz, currentScale));
                lineX += sz.X;
                buffer.Clear();
            }

            currentHandle = targetHandle;
            currentScale = targetScale;
            buffer.Append(c);
        }

        if (buffer.Length > 0)
        {
            string chunk = buffer.ToString();
            Vector2 sz = currentHandle.MeasureString(chunk) * currentScale;
            result.Add(new FontTextRun(chunk, currentHandle, new Vector2(lineX, currentY), sz, currentScale));
        }

        return result;
    }

    private static char ChooseSafeFallbackChar(IBilingualFontHandle primaryHandle, char original, out bool skipChar)
    {
        if (primaryHandle.SupportsChar(original) || original is '\r' or '\n' or '\t' or ' ')
        {
            skipChar = false;
            return original;
        }
        if (primaryHandle.SupportsChar('?')) { skipChar = false; return '?'; }
        if (primaryHandle.SupportsChar(' ')) { skipChar = false; return ' '; }
        skipChar = true;
        return '\0';
    }

    private static bool AllCharsSupported(string text, IBilingualFontHandle handle)
    {
        foreach (char c in text)
        {
            if (c is '\r' or '\n' or '\t' or ' ')
                continue;
            if (!handle.SupportsChar(c))
                return false;
        }
        return true;
    }

    private static string BuildCacheKey(
        string raw,
        IBilingualFontHandle p,
        IBilingualFontHandle? s,
        float scale,
        StructuredTextComposition? comp)
    {
        if (comp == null)
            return $"{raw}|{p.GetHashCode()}|{s?.GetHashCode() ?? 0}|{scale:F2}";

        var sb = new StringBuilder(raw).Append('|').Append(p.GetHashCode()).Append('|')
            .Append(s?.GetHashCode() ?? 0).Append('|').Append(scale.ToString("F2")).Append('|');
        foreach (RoleSpan span in comp.Spans)
            sb.Append(span.Role == FontRole.Secondary ? 'S' : 'P').Append(span.Start).Append(':').Append(span.Length).Append(';');
        return sb.ToString();
    }

    private static int NewlineLength(string text, int index)
    {
        if (index >= text.Length) return 0;
        if (text[index] == '\r')
            return index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1;
        return text[index] == '\n' ? 1 : 0;
    }
}
