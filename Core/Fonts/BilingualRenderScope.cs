using System.Text;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Thread-local re-entrant scope guarding font interception strictly to active bilingual surfaces.
/// Holds per-scope temporary display substitutions (e.g. barter requirements) that automatically disappear on exit.
/// </summary>
public static class BilingualRenderScope
{
    private static readonly ThreadLocal<int> Depth = new(() => 0);
    private static readonly ThreadLocal<Stack<Dictionary<string, StructuredTextComposition>?>> ScopedSubStack =
        new(() => new Stack<Dictionary<string, StructuredTextComposition>?>());

    public static int CurrentDepth => Depth.Value;
    public static bool IsActive => Depth.Value > 0;

    public static ScopeCookie Begin()
    {
        Depth.Value++;
        ScopedSubStack.Value!.Push(null);
        return new ScopeCookie();
    }

    public static void RegisterScopedSubstitution(string? vanillaText, StructuredTextComposition? composition)
    {
        if (Depth.Value <= 0 || string.IsNullOrEmpty(vanillaText) || composition == null)
            return;

        string nfc = vanillaText.Normalize(NormalizationForm.FormC);
        Stack<Dictionary<string, StructuredTextComposition>?> stack = ScopedSubStack.Value!;
        Dictionary<string, StructuredTextComposition>? dict = stack.Count > 0 ? stack.Pop() : null;
        dict ??= new Dictionary<string, StructuredTextComposition>(StringComparer.Ordinal);
        dict[vanillaText] = composition;
        dict[nfc] = composition;
        stack.Push(dict);
    }

    public static bool TryGetScopedSubstitution(string text, out StructuredTextComposition? composition)
    {
        composition = null;
        if (Depth.Value <= 0 || string.IsNullOrEmpty(text))
            return false;

        string nfc = text.Normalize(NormalizationForm.FormC);
        foreach (Dictionary<string, StructuredTextComposition>? dict in ScopedSubStack.Value!)
        {
            if (dict != null && (dict.TryGetValue(text, out composition) || dict.TryGetValue(nfc, out composition)))
                return true;
        }
        return false;
    }

    public static void Exit()
    {
        if (Depth.Value > 0)
        {
            Depth.Value--;
            if (ScopedSubStack.Value!.Count > 0)
                ScopedSubStack.Value!.Pop();
        }
    }

    public static void Reset()
    {
        Depth.Value = 0;
        ScopedSubStack.Value!.Clear();
    }

    public sealed class ScopeCookie : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                Exit();
        }
    }
}
