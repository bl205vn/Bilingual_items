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
    private static readonly object RolloverLock = new();

    private static ConcurrentDictionary<string, StructuredTextComposition> _currentCompositions = new(StringComparer.Ordinal);
    private static ConcurrentDictionary<string, StructuredTextComposition> _previousCompositions = new(StringComparer.Ordinal);

    private static ConcurrentDictionary<string, StructuredTextComposition> _currentSubstitutions = new(StringComparer.Ordinal);
    private static ConcurrentDictionary<string, StructuredTextComposition> _previousSubstitutions = new(StringComparer.Ordinal);

    private static ConcurrentDictionary<string, byte> _currentTracked = new(StringComparer.Ordinal);
    private static ConcurrentDictionary<string, byte> _previousTracked = new(StringComparer.Ordinal);

    public static bool HasAnyTracked => !_currentTracked.IsEmpty || !_previousTracked.IsEmpty;

    public static void Register(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        RolloverIfNeeded();
        string nfc = NormalizeNfc(text);
        _currentTracked[text] = 1;
        if (!ReferenceEquals(nfc, text))
            _currentTracked[nfc] = 1;
    }

    public static void RegisterComposition(StructuredTextComposition? composition)
    {
        if (composition == null || string.IsNullOrEmpty(composition.FullText))
            return;

        RolloverIfNeeded();
        string raw = composition.FullText;
        string nfc = NormalizeNfc(raw);
        _currentCompositions[raw] = composition;
        _currentTracked[raw] = 1;
        if (!ReferenceEquals(nfc, raw))
        {
            _currentCompositions[nfc] = composition;
            _currentTracked[nfc] = 1;
        }
    }

    public static void RegisterSubstitution(string? vanillaText, StructuredTextComposition? bilingualComposition)
    {
        if (string.IsNullOrEmpty(vanillaText) || bilingualComposition == null || string.IsNullOrEmpty(bilingualComposition.FullText))
            return;

        RolloverIfNeeded();
        string nfcVanilla = NormalizeNfc(vanillaText);
        _currentSubstitutions[vanillaText] = bilingualComposition;
        _currentTracked[vanillaText] = 1;
        if (!ReferenceEquals(nfcVanilla, vanillaText))
        {
            _currentSubstitutions[nfcVanilla] = bilingualComposition;
            _currentTracked[nfcVanilla] = 1;
        }
    }

    public static bool IsTracked(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        if (_currentTracked.ContainsKey(text) || _previousTracked.ContainsKey(text))
            return true;

        string nfc = NormalizeNfc(text);
        if (ReferenceEquals(nfc, text))
            return false;

        return _currentTracked.ContainsKey(nfc) || _previousTracked.ContainsKey(nfc);
    }

    public static string ResolveEffectiveText(string text, out StructuredTextComposition? composition)
    {
        if (BilingualRenderScope.TryGetScopedSubstitution(text, out composition) && composition != null)
            return composition.FullText;

        if (_currentSubstitutions.TryGetValue(text, out composition) || _previousSubstitutions.TryGetValue(text, out composition))
            return composition.FullText;

        string nfc = NormalizeNfc(text);
        if (!ReferenceEquals(nfc, text) &&
            (_currentSubstitutions.TryGetValue(nfc, out composition) || _previousSubstitutions.TryGetValue(nfc, out composition)))
        {
            return composition.FullText;
        }

        if (_currentCompositions.TryGetValue(text, out composition) || _previousCompositions.TryGetValue(text, out composition))
            return text;

        if (!ReferenceEquals(nfc, text) &&
            (_currentCompositions.TryGetValue(nfc, out composition) || _previousCompositions.TryGetValue(nfc, out composition)))
        {
            return text;
        }

        composition = null;
        return text;
    }

    public static void Clear()
    {
        lock (RolloverLock)
        {
            _currentTracked = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
            _previousTracked = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
            _currentCompositions = new ConcurrentDictionary<string, StructuredTextComposition>(StringComparer.Ordinal);
            _previousCompositions = new ConcurrentDictionary<string, StructuredTextComposition>(StringComparer.Ordinal);
            _currentSubstitutions = new ConcurrentDictionary<string, StructuredTextComposition>(StringComparer.Ordinal);
            _previousSubstitutions = new ConcurrentDictionary<string, StructuredTextComposition>(StringComparer.Ordinal);
        }
    }

    private static string NormalizeNfc(string value) =>
        value.IsNormalized(NormalizationForm.FormC) ? value : value.Normalize(NormalizationForm.FormC);

    private static void RolloverIfNeeded()
    {
        if (_currentTracked.Count < MaxEntries)
            return;

        lock (RolloverLock)
        {
            if (_currentTracked.Count < MaxEntries)
                return;

            _previousTracked = _currentTracked;
            _previousCompositions = _currentCompositions;
            _previousSubstitutions = _currentSubstitutions;

            _currentTracked = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
            _currentCompositions = new ConcurrentDictionary<string, StructuredTextComposition>(StringComparer.Ordinal);
            _currentSubstitutions = new ConcurrentDictionary<string, StructuredTextComposition>(StringComparer.Ordinal);
        }
    }
}
