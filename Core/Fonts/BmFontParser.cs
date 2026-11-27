using System.Text.RegularExpressions;
using System.Xml.Linq;
using BilingualItems.Core.Sources;
using Microsoft.Xna.Framework;

namespace BilingualItems.Core.Fonts;

public readonly record struct BmFontGlyph(
    char Id,
    int Page,
    Rectangle SourceRect,
    int XOffset,
    int YOffset,
    int XAdvance);

public sealed record BmFontData(
    int LineHeight,
    IReadOnlyDictionary<int, string> Pages,
    IReadOnlyDictionary<char, BmFontGlyph> Glyphs,
    IReadOnlyDictionary<(char First, char Second), int> Kernings);

/// <summary>
/// Pure CPU BMFont parser reading disk XML (&lt;font&gt;) and AngelCode text (.fnt) descriptors,
/// safely resolving extensionless page names (e.g. "Thai_0" -> "Thai_0.png") inside content boundaries.
/// </summary>
public static class BmFontParser
{
    private static readonly Regex KeyValRegex = new(
        @"(\w+)=(""[^""]*""|[^\s]+)",
        RegexOptions.Compiled);

    public static BmFontData ParseFromFile(string fntPath, string? allowedRoot = null)
    {
        if (string.IsNullOrWhiteSpace(fntPath) || !File.Exists(fntPath))
            throw new FileNotFoundException("BMFont file not found.", fntPath);

        string content = File.ReadAllText(fntPath);
        string fntDir = Path.GetDirectoryName(Path.GetFullPath(fntPath)) ?? string.Empty;
        string containmentRoot = !string.IsNullOrWhiteSpace(allowedRoot) ? allowedRoot : fntDir;

        return content.TrimStart().StartsWith('<')
            ? ParseXml(content, fntDir, containmentRoot)
            : ParseText(content, fntDir, containmentRoot);
    }

    private static BmFontData ParseXml(string xmlText, string fntDir, string containmentRoot)
    {
        var doc = XDocument.Parse(xmlText);
        XElement root = doc.Root ?? throw new FormatException("Missing BMFont XML root.");
        XElement common = root.Element("common") ?? throw new FormatException("Missing <common> element.");
        int lineHeight = Math.Max(1, IntAttr(common, "lineHeight"));

        var pages = new Dictionary<int, string>();
        foreach (XElement pageEl in root.Element("pages")?.Elements("page") ?? Enumerable.Empty<XElement>())
        {
            int id = IntAttr(pageEl, "id");
            string rawFile = (string?)pageEl.Attribute("file") ?? throw new FormatException("Missing page file attribute.");
            pages[id] = ResolvePagePng(rawFile, fntDir, containmentRoot);
        }
        if (pages.Count == 0)
            throw new FormatException("BMFont has zero pages.");

        var glyphs = new Dictionary<char, BmFontGlyph>();
        foreach (XElement chEl in root.Element("chars")?.Elements("char") ?? Enumerable.Empty<XElement>())
        {
            int code = IntAttr(chEl, "id");
            if (code < 0 || code > char.MaxValue || char.IsSurrogate((char)code))
                continue;
            char ch = (char)code;
            glyphs[ch] = new BmFontGlyph(
                ch,
                IntAttr(chEl, "page"),
                new Rectangle(IntAttr(chEl, "x"), IntAttr(chEl, "y"), IntAttr(chEl, "width"), IntAttr(chEl, "height")),
                IntAttr(chEl, "xoffset"),
                IntAttr(chEl, "yoffset"),
                IntAttr(chEl, "xadvance"));
        }

        var kernings = new Dictionary<(char, char), int>();
        foreach (XElement kEl in root.Element("kernings")?.Elements("kerning") ?? Enumerable.Empty<XElement>())
        {
            int first = IntAttr(kEl, "first");
            int second = IntAttr(kEl, "second");
            int amount = IntAttr(kEl, "amount");
            if (first is >= 0 and <= char.MaxValue && second is >= 0 and <= char.MaxValue)
                kernings[((char)first, (char)second)] = amount;
        }

        return new BmFontData(lineHeight, pages, glyphs, kernings);
    }

    private static BmFontData ParseText(string text, string fntDir, string containmentRoot)
    {
        int lineHeight = 16;
        var pages = new Dictionary<int, string>();
        var glyphs = new Dictionary<char, BmFontGlyph>();
        var kernings = new Dictionary<(char, char), int>();

        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("common ", StringComparison.Ordinal))
            {
                var fields = ParseFields(trimmed);
                if (fields.TryGetValue("lineHeight", out string? lh) && int.TryParse(lh, out int parsed))
                    lineHeight = Math.Max(1, parsed);
            }
            else if (trimmed.StartsWith("page ", StringComparison.Ordinal))
            {
                var fields = ParseFields(trimmed);
                if (fields.TryGetValue("id", out string? idStr) && int.TryParse(idStr, out int id) &&
                    fields.TryGetValue("file", out string? rawFile))
                {
                    pages[id] = ResolvePagePng(rawFile, fntDir, containmentRoot);
                }
            }
            else if (trimmed.StartsWith("char ", StringComparison.Ordinal))
            {
                var fields = ParseFields(trimmed);
                if (!TryGetInt(fields, "id", out int code) || code < 0 || code > char.MaxValue || char.IsSurrogate((char)code))
                    continue;
                char ch = (char)code;
                glyphs[ch] = new BmFontGlyph(
                    ch,
                    GetInt(fields, "page"),
                    new Rectangle(GetInt(fields, "x"), GetInt(fields, "y"), GetInt(fields, "width"), GetInt(fields, "height")),
                    GetInt(fields, "xoffset"),
                    GetInt(fields, "yoffset"),
                    GetInt(fields, "xadvance"));
            }
            else if (trimmed.StartsWith("kerning ", StringComparison.Ordinal))
            {
                var fields = ParseFields(trimmed);
                if (TryGetInt(fields, "first", out int first) && TryGetInt(fields, "second", out int second) && TryGetInt(fields, "amount", out int amt))
                {
                    if (first is >= 0 and <= char.MaxValue && second is >= 0 and <= char.MaxValue)
                        kernings[((char)first, (char)second)] = amt;
                }
            }
        }

        if (pages.Count == 0)
            throw new FormatException("AngelCode text BMFont has zero pages.");

        return new BmFontData(lineHeight, pages, glyphs, kernings);
    }

    internal static string ResolvePagePng(string rawFile, string fntDir, string containmentRoot)
    {
        string normalized = rawFile.Trim().Replace('\\', '/');
        string withExt = normalized.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            ? normalized
            : normalized + ".png";

        if (PathContainmentGuard.TryResolveWithinRoot(fntDir, withExt, out string candidate) && File.Exists(candidate))
            return candidate;

        if (PathContainmentGuard.TryResolveWithinRoot(containmentRoot, withExt, out string rootCandidate) && File.Exists(rootCandidate))
            return rootCandidate;

        if (PathContainmentGuard.TryResolveWithinRoot(containmentRoot, "Fonts/" + Path.GetFileName(withExt), out string fontsCandidate) && File.Exists(fontsCandidate))
            return fontsCandidate;

        if (!PathContainmentGuard.TryResolveWithinRoot(fntDir, withExt, out string fallbackCandidate))
            throw new FormatException($"BMFont page path escapes allowed root: {rawFile}");

        return fallbackCandidate;
    }

    private static Dictionary<string, string> ParseFields(string line)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in KeyValRegex.Matches(line))
            dict[m.Groups[1].Value] = m.Groups[2].Value.Trim('"');
        return dict;
    }

    private static int IntAttr(XElement el, string name) =>
        (int?)el.Attribute(name) ?? throw new FormatException($"Missing BMFont attribute '{name}'.");

    private static bool TryGetInt(Dictionary<string, string> dict, string key, out int value)
    {
        value = 0;
        return dict.TryGetValue(key, out string? s) && int.TryParse(s, out value);
    }

    private static int GetInt(Dictionary<string, string> dict, string key) =>
        TryGetInt(dict, key, out int v) ? v : 0;
}
