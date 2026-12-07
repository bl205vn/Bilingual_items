using System.Text;

namespace BilingualItems.Core.Fonts;

public readonly record struct RoleSpan(int Start, int Length, FontRole Role, bool IsSubordinate = false);

public readonly record struct RubyAnnotation(int BaseStart, int BaseLength, string GlossText, FontRole GlossRole);

/// <summary>
/// Describes a composed bilingual string with explicit <see cref="RoleSpan"/> boundaries,
/// allowing fixed-role rendering even when primary and secondary share ASCII characters.
/// </summary>
public sealed class StructuredTextComposition
{
    // Rows that measure the final layout can allow a smaller Large step before fitting.
    internal const float FixedRowLargeMultiplier = 1.16f;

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

    /// <summary>
    /// When true, swaps display prominence (scale/size tier) so <see cref="FontRole.Secondary"/> renders
    /// as the main text and subordinate <see cref="FontRole.Primary"/> spans (with <see cref="RoleSpan.IsSubordinate"/>)
    /// render at the secondary font size tier, while keeping language-anchored font handles intact.
    /// </summary>
    public bool SwapRoleProminence { get; init; }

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

    /// <summary>Optional shadow vertical reserve included in shifted ink bounds without changing TotalSize.</summary>
    public float ShadowReserveY { get; init; }

    /// <summary>
    /// When true, subordinate spans sit inline on the same baseline as primary text (e.g., "Primary (Secondary)"),
    /// so Large defaults to MatchPrimary unless the layout specifies a measured limit.
    /// </summary>
    public bool IsInlineSubordinate { get; init; }

    /// <summary>
    /// Optional cap on subordinate scale ratio relative to prominent text (e.g. 1.0f on tight-pitch rows),
    /// preventing SecondaryFontSize = Large from overflowing fixed-height rows.
    /// </summary>
    public float MaxSubordinateScaleMultiplier { get; init; }

    /// <summary>
    /// When true on multi-line blocks drawn inside a centered bounding box (e.g., fishing catch popup),
    /// centers shorter lines horizontally within the composition's maximum line width.
    /// </summary>
    public bool CenterLinesHorizontally { get; init; }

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

    internal static StructuredTextComposition CreateTwoLine(string primary, string secondary, bool secondaryFirst) =>
        secondaryFirst
            ? CreateTwoLine(secondary, FontRole.Secondary, primary, FontRole.Primary)
            : CreateTwoLine(primary, FontRole.Primary, secondary, FontRole.Secondary);

    public static StructuredTextComposition CreateTwoLine(string firstLine, FontRole firstRole, string secondLine, FontRole secondRole)
    {
        string firstNfc = NormalizeNfc(firstLine);
        string secondNfc = NormalizeNfc(secondLine);
        string text = firstNfc + "\n" + secondNfc;
        var spans = new RoleSpan[]
        {
            new(0, firstNfc.Length, firstRole, IsSubordinate: false),
            new(firstNfc.Length + 1, secondNfc.Length, secondRole, IsSubordinate: true)
        };
        return new StructuredTextComposition(text, spans)
        {
            SwapRoleProminence = firstRole == FontRole.Secondary && secondRole == FontRole.Primary
        };
    }

    public static StructuredTextComposition CreateCompact(string prefix, string primary, string secondary) =>
        CreateCompact(prefix, primary, secondary, secondaryFirst: false);

    public static StructuredTextComposition CreateCompact(string prefix, string primary, string secondary, bool secondaryFirst)
    {
        string prefixNfc = NormalizeNfc(prefix);
        string primaryNfc = NormalizeNfc(primary);
        string secondaryNfc = NormalizeNfc(secondary);

        if (!secondaryFirst)
        {
            // Format: "{prefix}{primary} ({secondary})"
            int pStart = prefixNfc.Length;
            string sChunk = $"({secondaryNfc})";
            string full = $"{prefixNfc}{primaryNfc} {sChunk}";
            int sStart = pStart + primaryNfc.Length + 1;
            var spans = new RoleSpan[]
            {
                new(0, pStart + primaryNfc.Length + 1, FontRole.Primary, IsSubordinate: false),
                new(sStart, sChunk.Length, FontRole.Secondary, IsSubordinate: true)
            };
            return new StructuredTextComposition(full, spans)
            {
                IsInlineSubordinate = true
            };
        }
        else
        {
            // Format: "{prefix}{secondary} ({primary})" with secondary prominent and primary subordinate.
            string pChunk = $"({primaryNfc})";
            string full = $"{prefixNfc}{secondaryNfc} {pChunk}";
            var spans = new List<RoleSpan>(4);
            if (prefixNfc.Length > 0)
                spans.Add(new(0, prefixNfc.Length, FontRole.Primary, IsSubordinate: false));
            spans.Add(new(prefixNfc.Length, secondaryNfc.Length, FontRole.Secondary, IsSubordinate: false));
            int spacePos = prefixNfc.Length + secondaryNfc.Length;
            spans.Add(new(spacePos, 1, FontRole.Primary, IsSubordinate: false));
            spans.Add(new(spacePos + 1, pChunk.Length, FontRole.Primary, IsSubordinate: true));
            return new StructuredTextComposition(full, spans)
            {
                SwapRoleProminence = true,
                IsInlineSubordinate = true
            };
        }
    }

    public (FontRole Role, bool IsSubordinate) GetSpanAt(int index)
    {
        for (int i = 0; i < Spans.Count; i++)
        {
            RoleSpan s = Spans[i];
            if (index >= s.Start && index < s.Start + s.Length)
                return (s.Role, s.IsSubordinate);
        }
        return (FontRole.Primary, false);
    }

    public FontRole GetRoleAt(int index) => GetSpanAt(index).Role;
}
