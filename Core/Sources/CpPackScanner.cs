using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework.Content;

namespace BilingualItems.Core.Sources;

/// <summary>
/// Tier 2 JSONC Content Patcher pack scanner. Evaluates When predicates safely, applies
/// Load-before-EditData ordering, discovers Fonts/* Load targets + AdditionalLanguages.FontFile,
/// and enforces strict path containment without mutating live game state (LOCK-05).
/// </summary>
public sealed class CpPackScanner
{
    private static readonly Regex InternalAssetRegex = new(
        @"^\{\{\s*InternalAssetKey\s*:\s*([^}]+?)\s*\}\}$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex I18nTokenRegex = new(
        @"\{\{\s*i18n\s*:\s*([^{}|]+?)\s*\}\}",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex LeadingParenNameRegex = new(
        @"^\s*\(([^()\r\n]{2,120})\)",
        RegexOptions.Compiled);

    private static readonly Regex UnclosedOnlyParenNameRegex = new(
        @"^\s*\(([^()\r\n]{2,60})\s*$",
        RegexOptions.Compiled);

    private static readonly HashSet<string> RelevantTargets = new(StringComparer.OrdinalIgnoreCase)
    {
        "Strings/Objects", "Strings/1_6_Strings", "Strings/BigCraftables",
        "Strings/Weapons", "Strings/Furniture", "Strings/Tools",
        "Strings/Pants", "Strings/Shirts", "Strings/StringsFromCSFiles",
        "Strings/UI", "Strings/MovieConcessions",
        "Data/Objects", "Data/BigCraftables", "Data/Weapons",
        "Data/Tools", "Data/Pants", "Data/Shirts", "Data/Furniture",
        "Data/Boots", "Data/hats", "Data/Trinkets", "Data/Powers"
    };

    private sealed record PendingLoad(string Target, string? JsonPath, string? XnbAsset, int Priority, int Sequence);
    private sealed record PendingEdit(string Target, string Key, bool IsStructured, string? Value, bool IsDelete, int Sequence);

    private sealed class MutablePackState
    {
        public string PackId { get; }
        public string DisplayName { get; }
        public string RootDir { get; }
        public string LanguageCode { get; set; } = string.Empty;
        public Dictionary<string, string> ConfigValues { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> DynamicTokens { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, JsonObject?> I18nCache { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, PendingLoad> WinningLoads { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<PendingEdit> Edits { get; } = new();
        public Dictionary<string, FontDescriptor> FontLoadTargets { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Strings { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, (string Asset, string? Path, int Priority)> XnbStrings { get; } = new(StringComparer.OrdinalIgnoreCase);
        public FontDescriptor? SmallFont { get; set; }
        public FontDescriptor? DialogueFont { get; set; }
        public FontDescriptor? AdditionalFontFile { get; set; }
        public int SmallFontPriority { get; set; } = int.MinValue;
        public int DialogueFontPriority { get; set; } = int.MinValue;
        public bool UseLatinFont { get; set; }
        public float FontPixelZoom { get; set; } = 1f;
        public string? PendingAdditionalFontRef { get; set; }
        public int Sequence { get; set; }

        public MutablePackState(string packId, string displayName, string rootDir)
        {
            PackId = packId;
            DisplayName = displayName;
            RootDir = rootDir;
        }
    }

    public sealed record ScannedPack(SourceDescriptor Descriptor, IReadOnlyDictionary<string, string> Strings)
    {
        public IReadOnlyDictionary<string, (string Asset, string? Path, int Priority)> XnbStringSources { get; init; }
            = new Dictionary<string, (string, string?, int)>(StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<ScannedPack> ScanModFolders(IEnumerable<string> modDirectories, Func<IServiceProvider?>? getServices = null)
    {
        var results = new List<ScannedPack>();
        foreach (string dir in modDirectories)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                continue;
            if (ScanSinglePack(dir, getServices) is { } pack)
                results.Add(pack);
        }
        return results;
    }

    public ScannedPack? ScanSinglePack(string packDirectory, Func<IServiceProvider?>? getServices = null)
    {
        if (string.IsNullOrWhiteSpace(packDirectory) || !Directory.Exists(packDirectory))
            return null;

        if (!PathContainmentGuard.TryResolveWithinRoot(packDirectory, "manifest.json", out string manifestPath) ||
            !PathContainmentGuard.TryResolveWithinRoot(packDirectory, "content.json", out string contentPath) ||
            !File.Exists(manifestPath) || !File.Exists(contentPath))
        {
            return null;
        }

        JsonObject? manifest = TryParseJsonObject(manifestPath);
        string? uniqueId = ReadString(manifest?["UniqueID"]);
        if (string.IsNullOrWhiteSpace(uniqueId))
            return null;

        string displayName = ReadString(manifest?["Name"]) ?? uniqueId;
        var state = new MutablePackState(uniqueId, displayName, packDirectory);
        JsonObject? contentRoot = TryParseJsonObject(contentPath);
        if (contentRoot == null)
            return null;

        LoadConfigValues(state, contentRoot);
        LoadDynamicTokens(state, contentRoot);

        // Pre-pass to establish declared pack language before evaluating Language conditions cleanly
        var preVisited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DiscoverPackLanguage(state, "content.json", preVisited);

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ScanChangesFile(state, "content.json", visited);

        // Resolve AdditionalLanguages FontFile if it pointed to a Fonts/* Load target (e.g. "Fonts/{{Font1}}")
        ResolvePendingAdditionalFont(state);

        // Apply Load before ordered EditData operations
        MaterializeOrderedTargets(state, getServices);

        if (string.IsNullOrEmpty(state.LanguageCode) && state.Strings.Count == 0 && state.XnbStrings.Count == 0 &&
            state.SmallFont == null && state.DialogueFont == null && state.AdditionalFontFile == null)
        {
            return null;
        }

        string effectiveLang = string.IsNullOrEmpty(state.LanguageCode) ? "en" : state.LanguageCode;
        var descriptor = new SourceDescriptor
        {
            Id = SourceId.Parse($"pack:{uniqueId}:{effectiveLang}"),
            DisplayName = $"{displayName} ({effectiveLang})",
            LanguageCode = effectiveLang,
            PackId = uniqueId,
            ContentRoot = packDirectory,
            ModDirectory = packDirectory,
            SmallFont = state.SmallFont ?? state.AdditionalFontFile,
            DialogueFont = state.DialogueFont ?? state.AdditionalFontFile,
            UseGameLatinFont = state.UseLatinFont,
            PreloadedStrings = state.Strings
        };

        return new ScannedPack(descriptor, state.Strings) { XnbStringSources = state.XnbStrings };
    }

    private static void LoadConfigValues(MutablePackState state, JsonObject contentRoot)
    {
        JsonObject? userConfig = PathContainmentGuard.TryResolveWithinRoot(state.RootDir, "config.json", out string cfgPath) && File.Exists(cfgPath)
            ? TryParseJsonObject(cfgPath)
            : null;

        if (contentRoot["ConfigSchema"] is not JsonObject schema)
            return;

        foreach (var kvp in schema)
        {
            if (kvp.Value is not JsonObject def)
                continue;
            string? val = ReadScalar(userConfig?[kvp.Key]) ?? ReadScalar(def["Default"]);
            if (val != null)
                state.ConfigValues[kvp.Key] = val;
        }
    }

    private static void LoadDynamicTokens(MutablePackState state, JsonObject contentRoot)
    {
        if (contentRoot["DynamicTokens"] is not JsonArray tokens)
            return;

        foreach (JsonObject entry in tokens.OfType<JsonObject>())
        {
            if (entry["When"] is JsonObject when && !EvaluateWhenConditions(state, when, out _))
                continue;
            string? name = ReadString(entry["Name"]);
            string? val = ReadScalar(entry["Value"]);
            if (!string.IsNullOrWhiteSpace(name) && val != null)
                state.DynamicTokens[name.Trim()] = val;
        }
    }

    private static void DiscoverPackLanguage(MutablePackState state, string relativeFile, HashSet<string> stack)
    {
        if (stack.Count >= 32 || !PathContainmentGuard.TryResolveWithinRoot(state.RootDir, relativeFile, out string fullPath) ||
            !File.Exists(fullPath) || !stack.Add(fullPath))
            return;
        try
        {
            if (TryParseJsonObject(fullPath)?["Changes"] is not JsonArray changes)
                return;
            foreach (JsonObject patch in changes.OfType<JsonObject>())
            {
                string action = ReadString(patch["Action"]) ?? string.Empty;
                if (action.Equals("Include", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string inc in SplitComma(ExpandTokens(state, ReadString(patch["FromFile"]), null)))
                        DiscoverPackLanguage(state, inc, stack);
                    continue;
                }

                string target = ExpandTokens(state, ReadString(patch["Target"]), null) ?? string.Empty;
                if (NormalizeTarget(target).Equals("Data/AdditionalLanguages", StringComparison.OrdinalIgnoreCase) &&
                    patch["Entries"] is JsonObject entries)
                {
                    foreach (var kvp in entries)
                    {
                        if (kvp.Value is JsonObject obj && ReadString(obj["LanguageCode"]) is { } lc && !string.IsNullOrWhiteSpace(lc))
                            state.LanguageCode = SourceId.CanonicalizeLanguageCode(lc);
                    }
                }
            }
        }
        finally { stack.Remove(fullPath); }
    }

    private static void ScanChangesFile(MutablePackState state, string relativeFile, HashSet<string> stack)
    {
        if (stack.Count >= 32 || !PathContainmentGuard.TryResolveWithinRoot(state.RootDir, relativeFile, out string fullPath) ||
            !File.Exists(fullPath) || !stack.Add(fullPath))
            return;

        try
        {
            if (TryParseJsonObject(fullPath)?["Changes"] is not JsonArray changes)
                return;

            foreach (JsonObject patch in changes.OfType<JsonObject>())
                ApplyPatch(state, patch, stack);
        }
        finally { stack.Remove(fullPath); }
    }

    private static void ApplyPatch(MutablePackState state, JsonObject patch, HashSet<string> stack)
    {
        JsonObject? when = patch["When"] as JsonObject ?? patch["when"] as JsonObject;
        if (when != null && !EvaluateWhenConditions(state, when, out string? matchedLang))
            return;

        if (when != null && string.IsNullOrEmpty(state.LanguageCode) &&
            (when.TryGetPropertyValue("Language", out JsonNode? langNode) || when.TryGetPropertyValue("language", out langNode)))
        {
            string? candidate = SplitComma(ExpandTokens(state, ReadScalar(langNode), null)).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(candidate))
                state.LanguageCode = SourceId.CanonicalizeLanguageCode(candidate);
        }

        string action = ReadString(patch["Action"]) ?? string.Empty;
        string? fromTemplate = ReadString(patch["FromFile"]);

        if (action.Equals("Include", StringComparison.OrdinalIgnoreCase))
        {
            foreach (string inc in SplitComma(ExpandTokens(state, fromTemplate, null)))
                ScanChangesFile(state, inc, stack);
            return;
        }

        string? targetRaw = ExpandTokens(state, ReadString(patch["Target"]), null);
        if (string.IsNullOrWhiteSpace(targetRaw))
            return;

        int priority = ParsePriority(ReadString(patch["Priority"]));
        bool isLoad = action.Equals("Load", StringComparison.OrdinalIgnoreCase);
        bool isEdit = action.Equals("EditData", StringComparison.OrdinalIgnoreCase);

        foreach (string rawTarget in SplitComma(targetRaw))
        {
            string normTarget = NormalizeTarget(rawTarget);
            if (normTarget.Equals("Data/AdditionalLanguages", StringComparison.OrdinalIgnoreCase))
            {
                ParseAdditionalLanguages(state, patch["Entries"] as JsonObject);
                continue;
            }

            string? resolvedFrom = ExpandTokens(state, fromTemplate, rawTarget);
            if (isLoad && normTarget.StartsWith("Fonts/", StringComparison.OrdinalIgnoreCase))
            {
                RecordFontLoad(state, normTarget, resolvedFrom, priority);
                continue;
            }

            if (!RelevantTargets.Contains(normTarget) || (!isLoad && !isEdit))
                continue;

            int seq = ++state.Sequence;
            if (isLoad)
            {
                RecordLoad(state, normTarget, resolvedFrom, priority, seq);
            }
            else
            {
                JsonArray? targetField = patch["TargetField"] as JsonArray;
                if (targetField is { Count: >= 1 })
                {
                    RecordTargetFieldEdit(state, normTarget, targetField, patch, resolvedFrom, seq);
                }
                else
                {
                    if (!string.IsNullOrWhiteSpace(resolvedFrom) &&
                        PathContainmentGuard.TryResolveWithinRoot(state.RootDir, resolvedFrom, out string jsonFile) &&
                        File.Exists(jsonFile) &&
                        jsonFile.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        JsonObject? data = TryParseJsonObject(jsonFile);
                        if (data?["Entries"] is JsonObject e) RecordEdits(state, normTarget, e, seq);
                        if (data?["Fields"] is JsonObject f) RecordEdits(state, normTarget, f, seq);
                        if (data != null && data["Entries"] == null && data["Fields"] == null)
                            RecordEdits(state, normTarget, data, seq);
                    }

                    RecordEdits(state, normTarget, patch["Entries"] as JsonObject, seq);
                    RecordEdits(state, normTarget, patch["Fields"] as JsonObject, seq);
                }
            }
        }
    }

    private static void RecordTargetFieldEdit(
        MutablePackState state,
        string normTarget,
        JsonArray targetField,
        JsonObject patch,
        string? resolvedFrom,
        int seq)
    {
        string? entryKey = ExpandTokens(state, ReadScalar(targetField[0]), null);
        if (string.IsNullOrWhiteSpace(entryKey))
            return;

        JsonObject? fileObj = null;
        if (!string.IsNullOrWhiteSpace(resolvedFrom) &&
            PathContainmentGuard.TryResolveWithinRoot(state.RootDir, resolvedFrom, out string jsonFile) &&
            File.Exists(jsonFile) &&
            jsonFile.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            fileObj = TryParseJsonObject(jsonFile);
        }

        if (targetField.Count == 1)
        {
            JsonNode? singleNode = patch["Entries"] ?? patch["Fields"] ?? fileObj;
            if (singleNode is JsonValue scalarSingle && scalarSingle.TryGetValue<string>(out string? scalarSingleStr))
            {
                string? expanded = ExpandTokens(state, scalarSingleStr, null);
                if (expanded != null)
                    state.Edits.Add(new PendingEdit(normTarget, entryKey, IsStructured: false, expanded, IsDelete: false, seq));
                return;
            }

            JsonObject? entriesSource = singleNode as JsonObject;
            if (entriesSource == null)
                return;

            foreach (var kvp in entriesSource)
            {
                if (!kvp.Key.Equals("DisplayName", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (kvp.Value == null)
                    state.Edits.Add(new PendingEdit(normTarget, entryKey, true, null, IsDelete: true, seq));
                else if (kvp.Value is JsonValue jv && jv.TryGetValue<string>(out string? rawVal))
                {
                    string? expanded = ExpandTokens(state, rawVal, null);
                    if (expanded != null)
                        state.Edits.Add(new PendingEdit(normTarget, entryKey, true, expanded, IsDelete: false, seq));
                }
            }
            return;
        }

        string? fieldName = ExpandTokens(state, ReadScalar(targetField[1]), null);
        if (!string.Equals(fieldName, "DisplayName", StringComparison.OrdinalIgnoreCase))
            return;

        JsonNode? valueNode = patch["Entries"] ?? patch["Fields"] ?? fileObj;
        if (valueNode is JsonValue scalarVal && scalarVal.TryGetValue<string>(out string? scalarStr))
        {
            string? expanded = ExpandTokens(state, scalarStr, null);
            if (expanded != null)
                state.Edits.Add(new PendingEdit(normTarget, entryKey, true, expanded, IsDelete: false, seq));
        }
        else if (valueNode is JsonObject obj &&
                 obj.FirstOrDefault(f => f.Key.Equals("DisplayName", StringComparison.OrdinalIgnoreCase)).Value is JsonValue fv &&
                 fv.TryGetValue<string>(out string? fieldStr))
        {
            string? expanded = ExpandTokens(state, fieldStr, null);
            if (expanded != null)
                state.Edits.Add(new PendingEdit(normTarget, entryKey, true, expanded, IsDelete: false, seq));
        }
    }

    private static bool EvaluateWhenConditions(MutablePackState state, JsonObject when, out string? languageMatch)
    {
        languageMatch = null;
        string currentPlatform = OperatingSystem.IsWindows() ? "Windows"
            : OperatingSystem.IsMacOS() ? "MacOS" : "Linux";

        foreach (var cond in when)
        {
            string rawKey = cond.Key.Trim();
            string expectedRaw = ExpandTokens(state, ReadScalar(cond.Value), null) ?? string.Empty;
            var allowed = SplitComma(expectedRaw).ToArray();

            string baseKey = rawKey;
            string? pipeModifier = null;
            string? pipeArg = null;
            int pipeIdx = rawKey.IndexOf('|');
            if (pipeIdx >= 0)
            {
                baseKey = rawKey[..pipeIdx].Trim();
                string modPart = rawKey[(pipeIdx + 1)..].Trim();
                int eqIdx = modPart.IndexOf('=');
                if (eqIdx <= 0)
                    return false; // Unknown or malformed modifier: fail closed

                pipeModifier = modPart[..eqIdx].Trim();
                pipeArg = ExpandTokens(state, modPart[(eqIdx + 1)..].Trim(), null) ?? string.Empty;
                if (!pipeModifier.Equals("contains", StringComparison.OrdinalIgnoreCase))
                    return false; // Unsupported modifier: fail closed
            }

            if (!TryResolveConditionTokenValue(state, baseKey, currentPlatform, out string? tokenValue))
                return false; // Unknown or runtime-only condition (e.g., HasMod, DayOfWeek): fail closed

            if (pipeModifier != null)
            {
                var needles = SplitComma(pipeArg).ToArray();
                bool containsMatch = !string.IsNullOrEmpty(tokenValue) &&
                    needles.Any(n => tokenValue.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0);

                // Support both CP 2.x boolean `|contains=...: true` and `Language |contains=vi` shorthand.
                bool matchesExpected = allowed.Length > 0 &&
                    (allowed.Contains("true", StringComparer.OrdinalIgnoreCase) || allowed.Contains("false", StringComparer.OrdinalIgnoreCase))
                    ? allowed.Contains(containsMatch ? "true" : "false", StringComparer.OrdinalIgnoreCase)
                    : containsMatch;

                if (!matchesExpected)
                    return false;

                if (baseKey.Equals("Language", StringComparison.OrdinalIgnoreCase) && containsMatch)
                    languageMatch = state.LanguageCode;
                continue;
            }

            if (baseKey.Equals("Language", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(state.LanguageCode) &&
                    !allowed.Contains(state.LanguageCode, StringComparer.OrdinalIgnoreCase))
                {
                    return false;
                }
                languageMatch = allowed.FirstOrDefault();
                continue;
            }

            if (!allowed.Contains(tokenValue, StringComparer.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static bool TryResolveConditionTokenValue(
        MutablePackState state,
        string baseKey,
        string currentPlatform,
        out string? tokenValue)
    {
        if (baseKey.Equals("Language", StringComparison.OrdinalIgnoreCase))
        {
            tokenValue = state.LanguageCode;
            return true;
        }
        if (baseKey.Equals("TargetPlatform", StringComparison.OrdinalIgnoreCase))
        {
            tokenValue = currentPlatform;
            return true;
        }
        if (state.ConfigValues.TryGetValue(baseKey, out string? cfgVal) ||
            state.DynamicTokens.TryGetValue(baseKey, out cfgVal))
        {
            tokenValue = cfgVal;
            return true;
        }

        tokenValue = null;
        return false;
    }

    private static void RecordLoad(MutablePackState state, string target, string? resolvedFrom, int priority, int seq)
    {
        if (string.IsNullOrWhiteSpace(resolvedFrom) ||
            !PathContainmentGuard.TryResolveWithinRoot(state.RootDir, resolvedFrom, out string fullPath) ||
            !File.Exists(fullPath))
        {
            return;
        }

        if (state.WinningLoads.TryGetValue(target, out PendingLoad? existing) &&
            (existing.Priority > priority || (existing.Priority == priority && existing.Sequence > seq)))
        {
            return;
        }

        if (fullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            state.WinningLoads[target] = new PendingLoad(target, fullPath, null, priority, seq);
        else if (fullPath.EndsWith(".xnb", StringComparison.OrdinalIgnoreCase))
            state.WinningLoads[target] = new PendingLoad(target, null, resolvedFrom[..^4].Replace('\\', '/'), priority, seq);
    }

    private static void RecordEdits(MutablePackState state, string target, JsonObject? entries, int seq)
    {
        if (entries == null)
            return;

        foreach (var entry in entries)
        {
            string? key = ExpandTokens(state, entry.Key, null);
            if (string.IsNullOrWhiteSpace(key))
                continue;

            bool isStructured = entry.Value is JsonObject;
            JsonNode? node = isStructured
                ? ((JsonObject)entry.Value!).FirstOrDefault(f => f.Key.Equals("DisplayName", StringComparison.OrdinalIgnoreCase)).Value
                : entry.Value;

            if (node == null && !isStructured)
            {
                state.Edits.Add(new PendingEdit(target, key, false, null, IsDelete: true, seq));
            }
            else if (node is JsonValue jv && jv.TryGetValue<string>(out string? rawVal))
            {
                string? expanded = ExpandTokens(state, rawVal, null);
                if (expanded != null)
                    state.Edits.Add(new PendingEdit(target, key, isStructured, expanded, IsDelete: false, seq));
            }
        }
    }

    private static void MaterializeOrderedTargets(MutablePackState state, Func<IServiceProvider?>? getServices)
    {
        // Step 1: Winning Loads
        IServiceProvider? sp = getServices?.Invoke();
        using ContentManager? cm = sp != null ? new ContentManager(sp, state.RootDir) : null;

        foreach (PendingLoad load in state.WinningLoads.Values.OrderBy(l => l.Sequence))
        {
            if (load.JsonPath != null && TryParseJsonObject(load.JsonPath) is JsonObject obj)
            {
                foreach (var kvp in obj)
                {
                    if (kvp.Value is JsonValue jv && jv.TryGetValue<string>(out string? v) &&
                        ExpandTokens(state, v, null) is string val)
                    {
                        state.Strings[$"{load.Target}:{kvp.Key}"] = val;
                    }
                }
            }
            else if (load.XnbAsset != null)
            {
                state.XnbStrings[load.Target] = (load.XnbAsset, null, load.Priority);
                if (cm != null)
                {
                    try
                    {
                        object loaded = cm.Load<object>(load.XnbAsset);
                        if (loaded is Dictionary<string, string> sDict)
                            foreach (var kv in sDict) state.Strings[$"{load.Target}:{kv.Key}"] = kv.Value;
                        else if (loaded is Dictionary<int, string> iDict)
                            foreach (var kv in iDict) state.Strings[$"{load.Target}:{kv.Key}"] = kv.Value;
                    }
                    catch { /* ignore headless service errors */ }
                }
            }
        }

        // Step 2: Replay EditData cleanly AFTER Loads
        foreach (PendingEdit edit in state.Edits.OrderBy(e => e.Sequence))
        {
            string storageKey = edit.IsStructured ? $"{edit.Target}/DisplayName:{edit.Key}" : $"{edit.Target}:{edit.Key}";
            if (edit.IsDelete)
            {
                state.Strings.Remove(storageKey);
            }
            else if (edit.Value != null)
            {
                state.Strings[storageKey] = edit.Value;
            }
        }

        // Step 3: For non-English packs that keep *_Name / display columns in ASCII English while placing
        // the localized non-Latin item name in leading parentheses at the start of *_Description (e.g. Stardew Valley - THAI),
        // promote the parenthesized localized name cleanly without touching already-localized entries.
        PromoteParenthesizedLocalizedNames(state);
    }

    private static void PromoteParenthesizedLocalizedNames(MutablePackState state)
    {
        if (string.IsNullOrWhiteSpace(state.LanguageCode) ||
            SourceId.CanonicalizeLanguageCode(state.LanguageCode).Equals("en", StringComparison.OrdinalIgnoreCase) ||
            state.Strings.Count == 0)
        {
            return;
        }

        var snapshot = state.Strings.ToArray();
        foreach ((string storageKey, string val) in snapshot)
        {
            int colonIdx = storageKey.IndexOf(':');
            if (colonIdx <= 0 || colonIdx + 1 >= storageKey.Length || string.IsNullOrWhiteSpace(val))
                continue;

            string target = storageKey[..colonIdx];
            string entryKey = storageKey[(colonIdx + 1)..];

            if (target.Equals("Data/Boots", StringComparison.OrdinalIgnoreCase) ||
                target.Equals("Data/hats", StringComparison.OrdinalIgnoreCase))
            {
                int displayCol = target.Equals("Data/Boots", StringComparison.OrdinalIgnoreCase) ? 6 : 5;
                string[] cols = val.Split('/');
                if (cols.Length >= 2 && TryExtractLeadingParenthesizedNonLatinName(cols[1], out string locColName))
                {
                    if (cols.Length > displayCol && IsPureAscii(cols[displayCol]))
                    {
                        cols[displayCol] = locColName;
                        state.Strings[storageKey] = string.Join('/', cols);
                    }
                    else if (cols.Length == displayCol && IsPureAscii(cols[0]))
                    {
                        state.Strings[storageKey] = val + "/" + locColName;
                    }
                }
                continue;
            }

            if (!target.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase) || !IsPureAscii(val))
                continue;

            if (entryKey.EndsWith("_Name", StringComparison.OrdinalIgnoreCase))
            {
                string baseKey = entryKey[..^5];
                if (TryFindPairedDescription(state.Strings, target, baseKey, out string? desc) &&
                    TryExtractLeadingParenthesizedNonLatinName(desc, out string locName))
                {
                    state.Strings[storageKey] = AppendTrailingGenderTagIfPresent(val, locName);
                }
            }
            else if (!entryKey.EndsWith("_Description", StringComparison.OrdinalIgnoreCase) &&
                     !entryKey.EndsWith("_Description2", StringComparison.OrdinalIgnoreCase) &&
                     !entryKey.Contains("_Flavored_", StringComparison.OrdinalIgnoreCase) &&
                     !val.TrimEnd().EndsWith(':') &&
                     state.Strings.TryGetValue($"{target}:{entryKey}_Description", out string? bareDesc) &&
                     TryExtractLeadingParenthesizedNonLatinName(bareDesc, out string bareLoc))
            {
                state.Strings[storageKey] = bareLoc;
            }
        }
    }

    private static bool TryFindPairedDescription(
        Dictionary<string, string> strings,
        string target,
        string baseKey,
        out string? description)
    {
        if (strings.TryGetValue($"{target}:{baseKey}_Description", out description) ||
            strings.TryGetValue($"{target}:{baseKey}_Description2", out description))
        {
            return true;
        }

        foreach (string genderSuffix in new[] { "Female", "Demale", "Male" })
        {
            if (baseKey.Length > genderSuffix.Length &&
                baseKey.EndsWith(genderSuffix, StringComparison.OrdinalIgnoreCase))
            {
                string stem = baseKey[..^genderSuffix.Length];
                if (strings.TryGetValue($"{target}:{stem}_Description", out description))
                    return true;
            }
        }

        description = null;
        return false;
    }

    private static bool TryExtractLeadingParenthesizedNonLatinName(string? description, out string localizedName)
    {
        localizedName = string.Empty;
        if (string.IsNullOrWhiteSpace(description))
            return false;

        Match m = LeadingParenNameRegex.Match(description);
        if (!m.Success)
            m = UnclosedOnlyParenNameRegex.Match(description);
        if (!m.Success)
            return false;

        string candidate = m.Groups[1].Value.Trim();
        if (candidate.Length < 2 || candidate.Contains('{') || candidate.Contains('}') || !ContainsNonLatinLetter(candidate))
            return false;

        localizedName = candidate;
        return true;
    }

    private static string AppendTrailingGenderTagIfPresent(string asciiName, string localizedName)
    {
        string trimmed = asciiName.TrimEnd();
        if (trimmed.EndsWith(" (M)", StringComparison.Ordinal) && !localizedName.EndsWith("(M)", StringComparison.Ordinal))
            return localizedName + " (M)";
        if (trimmed.EndsWith(" (F)", StringComparison.Ordinal) && !localizedName.EndsWith("(F)", StringComparison.Ordinal))
            return localizedName + " (F)";
        return localizedName;
    }

    private static bool IsPureAscii(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] > 127)
                return false;
        }
        return true;
    }

    private static bool ContainsNonLatinLetter(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c > 0x024F && char.IsLetter(c))
                return true;
        }
        return false;
    }

    private static void ParseAdditionalLanguages(MutablePackState state, JsonObject? entries)
    {
        if (entries == null)
            return;

        foreach (var kvp in entries)
        {
            if (kvp.Value is not JsonObject obj)
                continue;

            string? lang = ReadString(obj["LanguageCode"]);
            if (!string.IsNullOrWhiteSpace(lang))
                state.LanguageCode = SourceId.CanonicalizeLanguageCode(lang);

            if (obj["UseLatinFont"] is JsonValue uVal && uVal.TryGetValue<bool>(out bool useLatin))
                state.UseLatinFont = useLatin;

            if (obj["FontPixelZoom"] is JsonValue zVal && zVal.TryGetValue<float>(out float zoom) && zoom > 0)
                state.FontPixelZoom = zoom;

            string? fontFile = UnwrapInternalAssetKey(ExpandTokens(state, ReadString(obj["FontFile"]), null));
            if (!string.IsNullOrWhiteSpace(fontFile))
                state.PendingAdditionalFontRef = fontFile;
        }
    }

    private static void RecordFontLoad(MutablePackState state, string normTarget, string? resolvedFrom, int priority)
    {
        if (string.IsNullOrWhiteSpace(resolvedFrom) ||
            !PathContainmentGuard.TryResolveWithinRoot(state.RootDir, resolvedFrom, out string fullFont) ||
            !File.Exists(fullFont))
            return;

        FontBackendKind backend = DetectFontBackend(fullFont);
        if (backend == FontBackendKind.None)
            return;

        FontRoleKind role = normTarget.Equals("Fonts/SpriteFont1", StringComparison.OrdinalIgnoreCase)
            ? FontRoleKind.DialogueFont
            : FontRoleKind.SmallFont;

        var desc = new FontDescriptor
        {
            Backend = backend,
            Role = role,
            ContentRoot = state.RootDir,
            AssetOrFilePath = backend == FontBackendKind.Xnb ? resolvedFrom[..^4].Replace('\\', '/') : fullFont,
            Scale = state.FontPixelZoom,
            LocaleCode = state.LanguageCode
        };

        state.FontLoadTargets[normTarget] = desc;

        if (role == FontRoleKind.DialogueFont && priority >= state.DialogueFontPriority)
        {
            state.DialogueFont = desc;
            state.DialogueFontPriority = priority;
        }
        else if (normTarget.Equals("Fonts/SmallFont", StringComparison.OrdinalIgnoreCase) && priority >= state.SmallFontPriority)
        {
            state.SmallFont = desc;
            state.SmallFontPriority = priority;
        }
    }

    private static void ResolvePendingAdditionalFont(MutablePackState state)
    {
        if (string.IsNullOrWhiteSpace(state.PendingAdditionalFontRef))
            return;

        string fontRef = state.PendingAdditionalFontRef;
        string normTarget = NormalizeTarget(fontRef);
        if (state.FontLoadTargets.TryGetValue(normTarget, out FontDescriptor? loadedTarget))
        {
            state.AdditionalFontFile = loadedTarget;
            return;
        }

        if (PathContainmentGuard.TryResolveWithinRoot(state.RootDir, fontRef, out string fullFont) && File.Exists(fullFont))
        {
            FontBackendKind backend = DetectFontBackend(fullFont);
            if (backend != FontBackendKind.None)
            {
                state.AdditionalFontFile = new FontDescriptor
                {
                    Backend = backend,
                    Role = FontRoleKind.SmallFont,
                    ContentRoot = state.RootDir,
                    AssetOrFilePath = fullFont,
                    Scale = state.FontPixelZoom,
                    LocaleCode = state.LanguageCode
                };
            }
        }
    }

    private static string? ExpandTokens(MutablePackState state, string? input, string? currentTarget)
    {
        if (input == null)
            return null;

        string result = input
            .Replace("{{Language}}", string.IsNullOrEmpty(state.LanguageCode) ? "en" : state.LanguageCode, StringComparison.OrdinalIgnoreCase)
            .Replace("{{ModId}}", state.PackId, StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrEmpty(currentTarget))
            result = result.Replace("{{Target}}", currentTarget, StringComparison.OrdinalIgnoreCase);

        result = I18nTokenRegex.Replace(result, match =>
        {
            string k = match.Groups[1].Value.Trim();
            foreach (string loc in new[] { state.LanguageCode, "default", "en" }.Where(s => !string.IsNullOrWhiteSpace(s)))
            {
                if (!PathContainmentGuard.TryResolveWithinRoot(state.RootDir, $"i18n/{loc}.json", out string p))
                    continue;
                if (!state.I18nCache.TryGetValue(p, out JsonObject? obj))
                    state.I18nCache[p] = obj = File.Exists(p) ? TryParseJsonObject(p) : null;
                if (ReadString(obj?[k]) is string resolved)
                    return resolved;
            }
            return match.Value;
        });

        foreach (var cfg in state.ConfigValues)
            result = result.Replace("{{" + cfg.Key + "}}", cfg.Value, StringComparison.OrdinalIgnoreCase);

        foreach (var dyn in state.DynamicTokens)
            result = result.Replace("{{" + dyn.Key + "}}", dyn.Value, StringComparison.OrdinalIgnoreCase);

        return result;
    }

    private static string? UnwrapInternalAssetKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        Match m = InternalAssetRegex.Match(value.Trim());
        return m.Success ? m.Groups[1].Value.Trim() : value.Trim();
    }

    private static FontBackendKind DetectFontBackend(string filePath) => Path.GetExtension(filePath).ToLowerInvariant() switch
    {
        ".xnb" => FontBackendKind.Xnb,
        ".fnt" => FontBackendKind.BmFont,
        _ => FontBackendKind.None
    };

    private static JsonObject? TryParseJsonObject(string path)
    {
        try
        {
            string raw = NormalizePackJson(File.ReadAllText(path));
            return JsonNode.Parse(raw, new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject;
        }
        catch { return null; }
    }

    private static string NormalizePackJson(string json) =>
        Regex.Replace(json, @"//[^\r\n]*|/\*[\s\S]*?\*/|""(?:\\[\s\S]|[^""\\])*""", m =>
            m.Value.StartsWith('"')
                ? Regex.Replace(m.Value, @"[\x00-\x1f]", c => $"\\u{(int)c.Value[0]:x4}")
                : m.Value);

    private static string NormalizeTarget(string target)
    {
        string norm = target.Trim().Replace('\\', '/');
        return norm.EndsWith(".xnb", StringComparison.OrdinalIgnoreCase) ? norm[..^4] : norm;
    }

    private static string? ReadString(JsonNode? node) => node is JsonValue jv && jv.TryGetValue<string>(out string? s) ? s : null;
    private static string? ReadScalar(JsonNode? node) => node is JsonValue jv ? jv.ToString() : null;
    private static IEnumerable<string> SplitComma(string? value) => (value ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    private static int ParsePriority(string? priority) => (priority ?? string.Empty).ToLowerInvariant() switch { "low" => -1, "high" => 1, "exclusive" => 2, _ => 0 };
}
