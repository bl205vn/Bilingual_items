using System.Text;

namespace BilingualItems.Core.Fonts;

public readonly record struct RoleSpan(int Start, int Length, FontRole Role);

public readonly record struct RubyAnnotation(int BaseStart, int BaseLength, string GlossText, FontRole GlossRole);

/// <summary>
/// Describes a composed bilingual string with explicit <see cref="RoleSpan"/> boundaries,
/// allowing fixed-role rendering even when primary and secondary share ASCII characters.
/// </summary>
public sealed class StructuredTextComposition
{
    public string FullText { get; }
    public IReadOnlyList<RoleSpan> Spans { get; }

    /// <summary>Optional vertical draw offset applied to rendered runs without altering reported height.</summary>
    public float DrawOffsetY { get; init; }

    /// <summary>Optional extra bottom padding added to reported height without shifting drawn runs.</summary>
    public float ExtraBottomPadding { get; init; }

    /// <summary>Optional override for optical inter-line padding when planning multi-line text.</summary>
    public float? InterLinePadOverride { get; init; }

    /// <summary>Optional multiplier applied on top of primary font scale.</summary>
    public float PrimaryScaleFactor { get; init; } = 1f;

    /// <summary>Optional multiplier applied on top of resolved secondary font scale.</summary>
    public float SecondaryScaleFactor { get; init; } = 1f;

    /// <summary>Optional character ranges treated as unbreakable phrase tokens during word-wrapping.</summary>
    public IReadOnlyList<(int Start, int Length)>? AtomicPhraseRanges { get; init; }

    /// <summary>Optional ruby gloss annotations drawn directly beneath (or aligned with) base spans.</summary>
    public IReadOnlyList<RubyAnnotation>? RubyAnnotations { get; init; }

    /// <summary>When true, requests the explicit secondary DialogueFont handle even under Small font-size mode.</summary>
    public bool UseExplicitDialogueSecondary { get; init; }

    /// <summary>Optional line wrap width budget used by True Ruby Overhang right-edge clamping.</summary>
    public float RubyMaxLineWidth { get; init; }

    /// <summary>When true, stacks consecutive lines using measured ink bounds (removing wasted top CapTop padding).</summary>
    public bool UseTightOpticalStack { get; init; }

    /// <summary>When true on a SmallFont surface (e.g., HUDMessage), honors SecondaryFontSize Small/MatchPrimary/Large.</summary>
    public bool HonorSecondaryFontSizeOnSmallSurface { get; init; }

    public StructuredTextComposition(string fullText, IReadOnlyList<RoleSpan> spans)
    {
        FullText = fullText ?? string.Empty;
        Spans = spans ?? Array.Empty<RoleSpan>();
    }

    private static string NormalizeNfc(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;
        return value.IsNormalized(NormalizationForm.FormC) ? value : value.Normalize(NormalizationForm.FormC);
    }

    public static StructuredTextComposition CreateTwoLine(string firstLine, FontRole firstRole, string secondLine, FontRole secondRole)
    {
        string firstNfc = NormalizeNfc(firstLine);
        string secondNfc = NormalizeNfc(secondLine);
        string text = firstNfc + "\n" + secondNfc;
        var spans = new RoleSpan[]
        {
            new(0, firstNfc.Length, firstRole),
            new(firstNfc.Length + 1, secondNfc.Length, secondRole)
        };
        return new StructuredTextComposition(text, spans);
    }

    public static StructuredTextComposition CreateCompact(string prefix, string primary, string secondary)
    {
        // Format: "{prefix}{primary} ({secondary})"
        string prefixNfc = NormalizeNfc(prefix);
        string primaryNfc = NormalizeNfc(primary);
        string secondaryNfc = NormalizeNfc(secondary);
        int pStart = prefixNfc.Length;
        string sChunk = $"({secondaryNfc})";
        string full = $"{prefixNfc}{primaryNfc} {sChunk}";
        int sStart = pStart + primaryNfc.Length + 1;
        var spans = new RoleSpan[]
        {
            new(0, pStart + primaryNfc.Length + 1, FontRole.Primary),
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
