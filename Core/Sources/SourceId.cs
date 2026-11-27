namespace BilingualItems.Core.Sources;

/// <summary>
/// Kind of language source represented by a <see cref="SourceId"/>.
/// </summary>
public enum SourceKind
{
    Auto = 0,
    VanillaDefault = 1,
    VanillaLocale = 2,
    ContentPatcherPack = 3,
    ExternalApi = 4
}

/// <summary>
/// Strongly-typed identifier for a language source across vanilla locales, CP packs, and C# APIs.
/// Canonical formats: "auto", "vanilla:default", "vanilla:&lt;lang&gt;", "pack:&lt;UniqueID&gt;",
/// "pack:&lt;UniqueID&gt;:&lt;lang&gt;", "api:&lt;UniqueID&gt;:&lt;lang&gt;".
/// </summary>
public readonly record struct SourceId
{
    private static readonly Dictionary<string, (string Canonical, string? XnbSuffix)> BuiltInMap =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["default"] = ("default", null),
            ["en"] = ("en", null),
            ["en-us"] = ("en", null),
            ["es"] = ("es", "es-ES"),
            ["es-es"] = ("es", "es-ES"),
            ["de"] = ("de", "de-DE"),
            ["de-de"] = ("de", "de-DE"),
            ["fr"] = ("fr", "fr-FR"),
            ["fr-fr"] = ("fr", "fr-FR"),
            ["pt"] = ("pt", "pt-BR"),
            ["pt-br"] = ("pt", "pt-BR"),
            ["ru"] = ("ru", "ru-RU"),
            ["ru-ru"] = ("ru", "ru-RU"),
            ["ja"] = ("ja", "ja-JP"),
            ["ja-jp"] = ("ja", "ja-JP"),
            ["zh"] = ("zh", "zh-CN"),
            ["zh-cn"] = ("zh", "zh-CN"),
            ["ko"] = ("ko", "ko-KR"),
            ["ko-kr"] = ("ko", "ko-KR"),
            ["it"] = ("it", "it-IT"),
            ["it-it"] = ("it", "it-IT"),
            ["tr"] = ("tr", "tr-TR"),
            ["tr-tr"] = ("tr", "tr-TR"),
            ["hu"] = ("hu", "hu-HU"),
            ["hu-hu"] = ("hu", "hu-HU")
        };

    public SourceKind Kind { get; }
    public string Value { get; }
    public string? PackOrModId { get; }
    public string LanguageCode { get; }

    private SourceId(SourceKind kind, string value, string? packOrModId, string languageCode)
    {
        Kind = kind;
        Value = value;
        PackOrModId = packOrModId;
        LanguageCode = languageCode;
    }

    public static SourceId Auto => new(SourceKind.Auto, "auto", null, "auto");
    public static SourceId VanillaDefault => new(SourceKind.VanillaDefault, "vanilla:default", null, "default");
    public static SourceId VanillaEnglish => new(SourceKind.VanillaLocale, "vanilla:en", null, "en");

    public bool IsBaseOrEnglish =>
        Kind == SourceKind.VanillaDefault ||
        (Kind == SourceKind.VanillaLocale && LanguageCode.Equals("en", StringComparison.OrdinalIgnoreCase)) ||
        LanguageCode.Equals("en", StringComparison.OrdinalIgnoreCase) ||
        LanguageCode.Equals("default", StringComparison.OrdinalIgnoreCase);

    public static SourceId Parse(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return VanillaDefault;

        string trimmed = raw.Trim();
        if (trimmed.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return Auto;

        if (trimmed.StartsWith("vanilla:", StringComparison.OrdinalIgnoreCase))
        {
            string loc = CanonicalizeLanguageCode(trimmed["vanilla:".Length..]);
            return loc == "default"
                ? VanillaDefault
                : new SourceId(SourceKind.VanillaLocale, $"vanilla:{loc}", null, loc);
        }

        if (trimmed.StartsWith("pack:", StringComparison.OrdinalIgnoreCase))
        {
            string rest = trimmed["pack:".Length..].Trim();
            if (string.IsNullOrEmpty(rest))
                return VanillaDefault;

            int colon = rest.IndexOf(':');
            if (colon > 0 && colon < rest.Length - 1)
            {
                string uid = rest[..colon].Trim();
                string lang = CanonicalizeLanguageCode(rest[(colon + 1)..]);
                return new SourceId(SourceKind.ContentPatcherPack, $"pack:{uid}:{lang}", uid, lang);
            }

            string packUid = colon > 0 ? rest[..colon].Trim() : rest;
            return new SourceId(SourceKind.ContentPatcherPack, $"pack:{packUid}", packUid, string.Empty);
        }

        if (trimmed.StartsWith("api:", StringComparison.OrdinalIgnoreCase))
        {
            string rest = trimmed["api:".Length..].Trim();
            int colon = rest.IndexOf(':');
            if (colon > 0 && colon < rest.Length - 1)
            {
                string uid = rest[..colon].Trim();
                string lang = CanonicalizeLanguageCode(rest[(colon + 1)..]);
                return new SourceId(SourceKind.ExternalApi, $"api:{uid}:{lang}", uid, lang);
            }
            if (!string.IsNullOrEmpty(rest))
                return new SourceId(SourceKind.ExternalApi, $"api:{rest}", rest, "default");
        }

        string canonical = CanonicalizeLanguageCode(trimmed);
        if (canonical == "default")
            return VanillaDefault;

        if (IsBuiltInLanguage(canonical))
            return new SourceId(SourceKind.VanillaLocale, $"vanilla:{canonical}", null, canonical);

        // Treat bare non-vanilla locale or pack ID cleanly
        return trimmed.Contains('.')
            ? new SourceId(SourceKind.ContentPatcherPack, $"pack:{trimmed}", trimmed, string.Empty)
            : new SourceId(SourceKind.VanillaLocale, $"vanilla:{canonical}", null, canonical);
    }

    public static string CanonicalizeLanguageCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "en";

        string trimmed = raw.Trim();
        if (BuiltInMap.TryGetValue(trimmed, out var info))
            return info.Canonical;

        if (trimmed.Equals("vi-vn", StringComparison.OrdinalIgnoreCase))
            return "vi";

        return trimmed.ToLowerInvariant();
    }

    public static bool IsBuiltInLanguage(string? code) =>
        !string.IsNullOrWhiteSpace(code) && BuiltInMap.ContainsKey(code.Trim());

    public static string? GetVanillaXnbSuffix(string? code) =>
        !string.IsNullOrWhiteSpace(code) && BuiltInMap.TryGetValue(code.Trim(), out var info)
            ? info.XnbSuffix
            : null;

    public static IEnumerable<string> EnumerateBuiltInLocaleCodes() =>
        new[] { "default", "en", "ja", "ru", "zh", "pt", "es", "de", "th", "fr", "ko", "it", "tr", "hu" };

    public override string ToString() => Value;
}
