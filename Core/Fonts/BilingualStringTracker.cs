using System.Collections.Concurrent;
using System.Text;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Bounded registry tracking composed bilingual strings and scoped display substitutions
/// (e.g. barter requirement strings inside drawHoverText) so Harmony font hooks recognize them safely.
/// </summary>
public static class BilingualStringTracker
{
    private const int MaxEntries = 512;
    private static readonly ConcurrentDictionary<string, StructuredTextComposition> Compositions = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, StructuredTextComposition> Substitutions = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, byte> Tracked = new(StringComparer.Ordinal);

    public static void Register(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        EnsureCapacity();
        string nfc = text.Normalize(NormalizationForm.FormC);
        Tracked[text] = 1;
        Tracked[nfc] = 1;
    }

    public static void RegisterComposition(StructuredTextComposition? composition)
    {
        if (composition == null || string.IsNullOrEmpty(composition.FullText))
            return;

        EnsureCapacity();
        string raw = composition.FullText;
        string nfc = raw.Normalize(NormalizationForm.FormC);
        Compositions[raw] = composition;
        Compositions[nfc] = composition;
        Tracked[raw] = 1;
        Tracked[nfc] = 1;
    }

    public static void RegisterSubstitution(string? vanillaText, StructuredTextComposition? bilingualComposition)
    {
        if (string.IsNullOrEmpty(vanillaText) || bilingualComposition == null || string.IsNullOrEmpty(bilingualComposition.FullText))
            return;

        EnsureCapacity();
        string nfcVanilla = vanillaText.Normalize(NormalizationForm.FormC);
        Substitutions[vanillaText] = bilingualComposition;
        Substitutions[nfcVanilla] = bilingualComposition;
        Tracked[vanillaText] = 1;
        Tracked[nfcVanilla] = 1;
    }

    public static bool IsTracked(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        if (Tracked.ContainsKey(text))
            return true;

        return Tracked.ContainsKey(text.Normalize(NormalizationForm.FormC));
    }

    public static string ResolveEffectiveText(string text, out StructuredTextComposition? composition)
    {
        if (BilingualRenderScope.TryGetScopedSubstitution(text, out composition) && composition != null)
            return composition.FullText;

        string nfc = text.Normalize(NormalizationForm.FormC);
        if (Substitutions.TryGetValue(text, out composition) || Substitutions.TryGetValue(nfc, out composition))
            return composition.FullText;

        if (Compositions.TryGetValue(text, out composition) || Compositions.TryGetValue(nfc, out composition))
            return text;

        composition = null;
        return text;
    }

    public static void Clear()
    {
        Tracked.Clear();
        Compositions.Clear();
        Substitutions.Clear();
    }

    private static void EnsureCapacity()
    {
        if (Tracked.Count >= MaxEntries)
            Clear();
    }
}
