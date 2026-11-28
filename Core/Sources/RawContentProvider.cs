using System.Collections.Concurrent;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.GameData;
using StardewValley.GameData.Objects;
using StardewValley.GameData.Powers;

namespace BilingualItems.Core.Sources;

/// <summary>
/// Tier 1 isolated asset provider reading vanilla Stardew Valley .xnb dictionaries and SpriteFonts
/// directly from disk via private <see cref="ContentManager"/> instances without mutating
/// <see cref="LocalizedContentManager.CurrentLanguageCode"/> or static asset caches (LOCK-01).
/// </summary>
public sealed class RawContentProvider : IDisposable
{
    private readonly Func<IServiceProvider?> _getServiceProvider;
    private readonly string _gameContentRoot;
    private readonly ConcurrentDictionary<string, Dictionary<string, string>?> _dictCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Dictionary<string, TrinketData>?> _trinketCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Dictionary<string, PowersData>?> _powersCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Dictionary<string, ObjectData>?> _objectDataCache = new(StringComparer.OrdinalIgnoreCase);
    private ContentManager? _vanillaManager;
    private bool _disposed;

    public RawContentProvider(Func<IServiceProvider?>? getServiceProvider, string gameContentRoot)
    {
        _getServiceProvider = getServiceProvider ?? (() => null);
        _gameContentRoot = gameContentRoot ?? string.Empty;
    }

    public string GameContentRoot => _gameContentRoot;

    public bool TryGetString(string assetSubpath, string localeCode, string key, out string? value)
    {
        value = null;
        if (_disposed || string.IsNullOrWhiteSpace(assetSubpath) || string.IsNullOrWhiteSpace(key))
            return false;

        string normalizedAsset = NormalizeAssetPath(assetSubpath);
        string canonicalLang = SourceId.CanonicalizeLanguageCode(localeCode);

        Dictionary<string, string>? dict = GetOrLoadDictionary(normalizedAsset, canonicalLang);
        if (dict != null && dict.TryGetValue(key, out string? found) && !string.IsNullOrWhiteSpace(found))
        {
            value = found;
            return true;
        }

        return false;
    }

    public bool TryGetVanillaFontAsset(string localeCode, FontRoleKind role, out FontDescriptor? descriptor)
    {
        descriptor = null;
        if (_disposed || string.IsNullOrWhiteSpace(_gameContentRoot) || !Directory.Exists(_gameContentRoot))
            return false;

        string assetBase = role == FontRoleKind.DialogueFont ? "Fonts/SpriteFont1" : "Fonts/SmallFont";
        string canonical = SourceId.CanonicalizeLanguageCode(localeCode);
        string? suffix = SourceId.GetVanillaXnbSuffix(canonical);

        string candidateAsset = !string.IsNullOrEmpty(suffix) ? $"{assetBase}.{suffix}" : assetBase;
        if (!PathContainmentGuard.TryResolveWithinRoot(_gameContentRoot, $"{candidateAsset}.xnb", out string candidatePath) ||
            !File.Exists(candidatePath))
        {
            candidateAsset = assetBase;
            if (!PathContainmentGuard.TryResolveWithinRoot(_gameContentRoot, $"{candidateAsset}.xnb", out candidatePath) ||
                !File.Exists(candidatePath))
            {
                return false;
            }
        }

        int spacingOverride = role == FontRoleKind.SmallFont
            ? canonical switch
            {
                "ko" => 44,
                "tr" => 32,
                _ => 28
            }
            : 0;

        descriptor = new FontDescriptor
        {
            Backend = FontBackendKind.Xnb,
            Role = role,
            ContentRoot = _gameContentRoot,
            AssetOrFilePath = candidateAsset,
            LocaleCode = canonical,
            LineSpacingOverride = spacingOverride
        };
        return true;
    }

    public bool TryGetTrinketData(string itemId, out TrinketData? trinketData)
    {
        trinketData = null;
        if (_disposed || string.IsNullOrWhiteSpace(itemId))
            return false;

        try
        {
            if (Game1.content != null && DataLoader.Trinkets(Game1.content).TryGetValue(itemId, out trinketData))
                return true;
        }
        catch { /* fall through to isolated ContentManager */ }

        var cm = GetVanillaContentManager();
        if (cm == null)
            return false;

        var sheet = _trinketCache.GetOrAdd("Data/Trinkets", _ => LoadSafe<Dictionary<string, TrinketData>>(cm, "Data/Trinkets"));
        return sheet != null && sheet.TryGetValue(itemId, out trinketData);
    }

    public bool TryGetPowerData(string powerKey, out PowersData? powerData)
    {
        powerData = null;
        if (_disposed || string.IsNullOrWhiteSpace(powerKey))
            return false;

        try
        {
            if (Game1.content != null && DataLoader.Powers(Game1.content).TryGetValue(powerKey, out powerData))
                return true;
        }
        catch { /* fall through */ }

        var cm = GetVanillaContentManager();
        if (cm == null)
            return false;

        var sheet = _powersCache.GetOrAdd("Data/Powers", _ => LoadSafe<Dictionary<string, PowersData>>(cm, "Data/Powers"));
        return sheet != null && sheet.TryGetValue(powerKey, out powerData);
    }

    public bool TryGetObjectData(string itemId, out ObjectData? objectData)
    {
        objectData = null;
        if (_disposed || string.IsNullOrWhiteSpace(itemId))
            return false;

        string unqualified = itemId.StartsWith("(O)", StringComparison.OrdinalIgnoreCase) ? itemId[3..] : itemId;
        try
        {
            if (Game1.content != null && DataLoader.Objects(Game1.content).TryGetValue(unqualified, out objectData))
                return true;
        }
        catch { /* fall through */ }

        var cm = GetVanillaContentManager();
        if (cm == null)
            return false;

        var sheet = _objectDataCache.GetOrAdd("Data/Objects", _ => LoadSafe<Dictionary<string, ObjectData>>(cm, "Data/Objects"));
        return sheet != null && sheet.TryGetValue(unqualified, out objectData);
    }

    public void Invalidate()
    {
        _dictCache.Clear();
        _trinketCache.Clear();
        _powersCache.Clear();
        _objectDataCache.Clear();
        _vanillaManager?.Unload();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _dictCache.Clear();
        _trinketCache.Clear();
        _powersCache.Clear();
        _objectDataCache.Clear();
        _vanillaManager?.Dispose();
        _vanillaManager = null;
    }

    private Dictionary<string, string>? GetOrLoadDictionary(string assetSubpath, string canonicalLang)
    {
        string key = $"{assetSubpath}@{canonicalLang}";
        return _dictCache.GetOrAdd(key, _ => LoadDictionaryFromDisk(assetSubpath, canonicalLang));
    }

    private Dictionary<string, string>? LoadDictionaryFromDisk(string assetSubpath, string canonicalLang)
    {
        ContentManager? cm = GetVanillaContentManager();
        if (cm == null || string.IsNullOrWhiteSpace(_gameContentRoot))
            return null;

        string? suffix = SourceId.GetVanillaXnbSuffix(canonicalLang);
        string relative = !string.IsNullOrEmpty(suffix) ? $"{assetSubpath}.{suffix}" : assetSubpath;
        string normalizedRelativeXnb = $"{relative.Replace('\\', '/')}.xnb";
        if (!PathContainmentGuard.TryResolveWithinRoot(_gameContentRoot, normalizedRelativeXnb, out string fullXnbPath) ||
            !File.Exists(fullXnbPath))
        {
            return null;
        }

        if (assetSubpath.Equals("Data/Achievements", StringComparison.OrdinalIgnoreCase) ||
            assetSubpath.Equals("Data/SecretNotes", StringComparison.OrdinalIgnoreCase))
        {
            var intDict = LoadSafe<Dictionary<int, string>>(cm, relative);
            if (intDict == null)
                return null;
            var converted = new Dictionary<string, string>(intDict.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in intDict)
                converted[kvp.Key.ToString()] = kvp.Value;
            return converted;
        }

        return LoadSafe<Dictionary<string, string>>(cm, relative);
    }

    private ContentManager? GetVanillaContentManager()
    {
        if (_vanillaManager != null)
            return _vanillaManager;
        IServiceProvider? sp = _getServiceProvider();
        if (sp == null || string.IsNullOrWhiteSpace(_gameContentRoot) || !Directory.Exists(_gameContentRoot))
            return null;
        _vanillaManager = new ContentManager(sp, _gameContentRoot);
        return _vanillaManager;
    }

    private static T? LoadSafe<T>(ContentManager cm, string assetName) where T : class
    {
        try { return cm.Load<T>(assetName); }
        catch { return null; }
    }

    private static string NormalizeAssetPath(string path)
    {
        string norm = path.Replace('\\', '/').TrimStart('/');
        return norm.EndsWith(".xnb", StringComparison.OrdinalIgnoreCase) ? norm[..^4] : norm;
    }
}
