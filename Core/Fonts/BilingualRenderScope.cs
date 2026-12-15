using System.Text;

namespace BilingualItems.Core.Fonts;

/// <summary>
/// Thread-local re-entrant scope guarding font interception strictly to active bilingual surfaces.
/// Holds per-scope temporary display substitutions (e.g. barter requirements) that automatically disappear on exit.
/// </summary>
/// <remarks>
/// Scope bridge: a UI patch <c>Prefix</c> opens <see cref="Begin"/> and registers <c>vanillaText -&gt; StructuredTextComposition</c>
/// mappings via <see cref="RegisterScopedSubstitution"/>; <c>FontInterceptionPatches</c> intercepts vanilla
/// <c>MeasureString</c>/<c>DrawString</c> calls to measure and render bilingual runs until <c>Postfix</c>/<c>Finalizer</c> disposes the cookie.
/// </remarks>
public static class BilingualRenderScope
{
    private const int MaxPooledDictionariesPerThread = 8;

    private static readonly ThreadLocal<Stack<Dictionary<string, StructuredTextComposition>?>> ScopedSubStack =
        new(() => new Stack<Dictionary<string, StructuredTextComposition>?>());
    private static readonly ThreadLocal<Stack<Dictionary<string, StructuredTextComposition>>> DictPool =
        new(() => new Stack<Dictionary<string, StructuredTextComposition>>());

    public static int CurrentDepth => ScopedSubStack.Value!.Count;
    public static bool IsActive => CurrentDepth > 0;

    public static ScopeCookie Begin()
    {
        ScopedSubStack.Value!.Push(null);
        return new ScopeCookie();
    }

    public static void RegisterScopedSubstitution(string? vanillaText, StructuredTextComposition? composition)
    {
        if (!IsActive || string.IsNullOrEmpty(vanillaText) || composition == null)
            return;

        Stack<Dictionary<string, StructuredTextComposition>?> stack = ScopedSubStack.Value!;
        Dictionary<string, StructuredTextComposition>? dict = stack.Pop();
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
        if (!IsActive || string.IsNullOrEmpty(text))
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
        if (!ScopedSubStack.Value!.TryPop(out var substitutions) || substitutions == null)
            return;

        substitutions.Clear();
        var pool = DictPool.Value!;
        if (pool.Count < MaxPooledDictionariesPerThread)
            pool.Push(substitutions);
    }

    public static void Reset()
    {
        while (IsActive)
            Exit();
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
