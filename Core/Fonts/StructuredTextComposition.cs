namespace BilingualItems.Core.Fonts;

public readonly record struct RoleSpan(int Start, int Length, FontRole Role);

/// <summary>
/// Describes a composed bilingual string with explicit <see cref="RoleSpan"/> boundaries,
/// allowing fixed-role rendering even when primary and secondary share ASCII characters.
/// </summary>
public sealed class StructuredTextComposition
{
    public string FullText { get; }
    public IReadOnlyList<RoleSpan> Spans { get; }

    public StructuredTextComposition(string fullText, IReadOnlyList<RoleSpan> spans)
    {
        FullText = fullText ?? string.Empty;
        Spans = spans ?? Array.Empty<RoleSpan>();
    }

    public static StructuredTextComposition CreateTwoLine(string firstLine, FontRole firstRole, string secondLine, FontRole secondRole)
    {
        string text = firstLine + "\n" + secondLine;
        var spans = new RoleSpan[]
        {
            new(0, firstLine.Length, firstRole),
            new(firstLine.Length + 1, secondLine.Length, secondRole)
        };
        return new StructuredTextComposition(text, spans);
    }

    public static StructuredTextComposition CreateCompact(string prefix, string primary, string secondary)
    {
        // Format: "{prefix}{primary} ({secondary})"
        int pStart = prefix.Length;
        string sChunk = $"({secondary})";
        string full = $"{prefix}{primary} {sChunk}";
        int sStart = pStart + primary.Length + 1;
        var spans = new RoleSpan[]
        {
            new(0, pStart + primary.Length + 1, FontRole.Primary),
            new(sStart, sChunk.Length, FontRole.Secondary)
        };
        return new StructuredTextComposition(full, spans);
    }

    public FontRole GetRoleAt(int index)
    {
        for (int i = 0; i < Spans.Count; i++)
        {
            RoleSpan s = Spans[i];
            if (index >= s.Start && index < s.Start + s.Length)
                return s.Role;
        }
        return FontRole.Primary;
    }
}
