using System.Text;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Thread-local re-entrant scope guarding font interception strictly to active bilingual surfaces.
/// Holds per-scope temporary display substitutions (e.g. barter requirements) that automatically disappear on exit.
/// </summary>
public static class BilingualRenderScope
{
    private const int MaxPooledDictionariesPerThread = 8;

    private static readonly ThreadLocal<int> Depth = new(() => 0);
    private static readonly ThreadLocal<Stack<Dictionary<string, StructuredTextComposition>?>> ScopedSubStack =
        new(() => new Stack<Dictionary<string, StructuredTextComposition>?>());
    private static readonly ThreadLocal<Stack<Dictionary<string, StructuredTextComposition>>> DictPool =
        new(() => new Stack<Dictionary<string, StructuredTextComposition>>());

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

        Stack<Dictionary<string, StructuredTextComposition>?> stack = ScopedSubStack.Value!;
        Dictionary<string, StructuredTextComposition>? dict = stack.Count > 0 ? stack.Pop() : null;
        if (dict == null)
        {
            Stack<Dictionary<string, StructuredTextComposition>> pool = DictPool.Value!;
            dict = pool.Count > 0
                ? pool.Pop()
                : new Dictionary<string, StructuredTextComposition>(StringComparer.Ordinal);
        }

        dict[vanillaText] = composition;
        if (!vanillaText.IsNormalized(NormalizationForm.FormC))
            dict[vanillaText.Normalize(NormalizationForm.FormC)] = composition;
        stack.Push(dict);
    }

    public static bool TryGetScopedSubstitution(string text, out StructuredTextComposition? composition)
    {
        composition = null;
        if (Depth.Value <= 0 || string.IsNullOrEmpty(text))
            return false;

        string? nfc = null;
        foreach (Dictionary<string, StructuredTextComposition>? dict in ScopedSubStack.Value!)
        {
            if (dict == null)
                continue;

            if (dict.TryGetValue(text, out composition))
                return true;

            nfc ??= text.IsNormalized(NormalizationForm.FormC) ? text : text.Normalize(NormalizationForm.FormC);
            if (!ReferenceEquals(nfc, text) && dict.TryGetValue(nfc, out composition))
                return true;
        }
        return false;
    }

    public static void Exit()
    {
        if (Depth.Value > 0)
        {
            Depth.Value--;
            Stack<Dictionary<string, StructuredTextComposition>?> stack = ScopedSubStack.Value!;
            if (stack.Count > 0)
            {
                Dictionary<string, StructuredTextComposition>? dict = stack.Pop();
                if (dict != null)
                {
                    dict.Clear();
                    Stack<Dictionary<string, StructuredTextComposition>> pool = DictPool.Value!;
                    if (pool.Count < MaxPooledDictionariesPerThread)
                        pool.Push(dict);
                }
            }
        }
    }

    public static void Reset()
    {
        Depth.Value = 0;
        Stack<Dictionary<string, StructuredTextComposition>?> stack = ScopedSubStack.Value!;
        Stack<Dictionary<string, StructuredTextComposition>> pool = DictPool.Value!;
        while (stack.Count > 0)
        {
            Dictionary<string, StructuredTextComposition>? dict = stack.Pop();
            if (dict != null)
            {
                dict.Clear();
                if (pool.Count < MaxPooledDictionariesPerThread)
                    pool.Push(dict);
            }
        }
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
