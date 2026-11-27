using System.Collections;
using System.Reflection;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using HarmonyLib;
using StardewModdingAPI;
using StardewValley;

namespace BilingualItems.Patches;

/// <summary>
/// Optional compatibility integrations for CJB Item Spawner (reflection-based bilingual &amp;
/// diacritic-insensitive search without modifying CJB or using IL transpilers) and Better Crafting
/// (peaceful coexistence via standard <c>IClickableMenu.drawToolTip</c>/<c>drawHoverText</c>).
/// </summary>
public static class Compat_CjbAndBetterCrafting
{
    private const string CjbModId = "CJBok.ItemSpawner";
    private const string BetterCraftingModId = "leclair.bettercrafting";

    private static bool _initialized;
    private static bool _warnedUnsupportedShape;
    private static bool _loggedFilterError;

    private static FieldInfo? _searchBoxField;
    private static PropertyInfo? _textBoxTextProp;
    private static PropertyInfo? _spawnableItemItemProp;
    private static PropertyInfo? _spawnableItemNameProp;
    private static PropertyInfo? _spawnableItemDisplayNameProp;
    private static PropertyInfo? _spawnableItemIdProp;
    private static PropertyInfo? _spawnableItemQualifiedIdProp;
    private static MethodInfo? _castMethod;

    private static IItemNameResolver? _resolver;
    private static ISourceCatalog? _catalog;
    private static Func<ModConfig>? _getConfig;
    private static Func<bool>? _isEnabled;
    private static IMonitor? _monitor;

    public static bool IsCjbPatched => _initialized;
    public static bool IsBetterCraftingLoaded { get; private set; }
    public static bool WarnedUnsupportedShape => _warnedUnsupportedShape;
    public static bool LoggedFilterError => _loggedFilterError;

    public static void Configure(
        IItemNameResolver? resolver,
        ISourceCatalog? catalog,
        Func<ModConfig>? getConfig,
        Func<bool>? isEnabled = null)
    {
        _resolver = resolver;
        _catalog = catalog;
        _getConfig = getConfig;
        _isEnabled = isEnabled;
    }

    /// <summary>
    /// Checks whether Better Crafting (<c>leclair.bettercrafting</c>) is loaded.
    /// Better Crafting routes item tooltips through <c>IClickableMenu.drawToolTip</c> / <c>drawHoverText</c>,
    /// so peaceful coexistence requires zero brittle IL transpilers.
    /// </summary>
    public static bool TryCheckBetterCrafting(IModRegistry? modRegistry, IMonitor? monitor)
    {
        if (modRegistry == null || !modRegistry.IsLoaded(BetterCraftingModId))
        {
            IsBetterCraftingLoaded = false;
            return false;
        }

        IsBetterCraftingLoaded = true;
        monitor?.Log(
            "Detected Better Crafting (leclair.bettercrafting); peaceful bilingual tooltip coexistence enabled via IClickableMenu hooks.",
            LogLevel.Info);
        return true;
    }

    /// <summary>
    /// Checks whether CJB Item Spawner is loaded, validates its internal shape, and applies the Harmony patch.
    /// Safely skips patching with a single warning if the installed version has an unexpected structure.
    /// </summary>
    public static bool TryApply(Harmony? harmony, IModRegistry? modRegistry, IMonitor? monitor)
    {
        _monitor = monitor;
        if (_initialized)
            return true;

        if (harmony == null || modRegistry == null || !modRegistry.IsLoaded(CjbModId))
            return false;

        Type? itemMenuType = Type.GetType("CJBItemSpawner.Framework.ItemMenu, CJBItemSpawner");
        if (itemMenuType == null)
        {
            Assembly? asm = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "CJBItemSpawner", StringComparison.Ordinal));
            itemMenuType = asm?.GetType("CJBItemSpawner.Framework.ItemMenu");
        }

        Type? spawnableItemType = Type.GetType("CJBItemSpawner.Framework.SpawnableItem, CJBItemSpawner")
            ?? itemMenuType?.Assembly.GetType("CJBItemSpawner.Framework.SpawnableItem");

        return TryApplyInternal(harmony, itemMenuType, spawnableItemType, monitor);
    }

    /// <summary>
    /// Internal shape validation and Harmony patch application, exposed for unit testing.
    /// </summary>
    public static bool TryApplyInternal(Harmony harmony, Type? itemMenuType, Type? spawnableItemType, IMonitor? monitor = null)
    {
        _monitor = monitor;
        if (_initialized)
            return true;

        if (itemMenuType == null)
        {
            WarnUnsupportedShape(monitor, "ItemMenu type could not be located.");
            return false;
        }

        MethodInfo? searchItemsMethod;
        try
        {
            searchItemsMethod = itemMenuType.GetMethod(
                "SearchItems",
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
        }
        catch (Exception ex)
        {
            WarnUnsupportedShape(monitor, $"Failed inspecting SearchItems method: {ex.Message}");
            return false;
        }

        if (searchItemsMethod == null)
        {
            WarnUnsupportedShape(monitor, "Parameterless SearchItems() method not found on ItemMenu.");
            return false;
        }

        if (spawnableItemType == null)
        {
            WarnUnsupportedShape(monitor, "SpawnableItem type could not be located.");
            return false;
        }

        Type expectedEnumerableType = typeof(IEnumerable<>).MakeGenericType(spawnableItemType);
        if (!searchItemsMethod.ReturnType.IsAssignableFrom(expectedEnumerableType))
        {
            WarnUnsupportedShape(
                monitor,
                $"SearchItems return type '{searchItemsMethod.ReturnType.FullName}' is not assignable from '{expectedEnumerableType.FullName}'.");
            return false;
        }

        FieldInfo? searchBoxField = itemMenuType.GetField(
            "SearchBox",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (searchBoxField == null)
        {
            WarnUnsupportedShape(monitor, "SearchBox field not found on ItemMenu.");
            return false;
        }

        PropertyInfo? textBoxTextProp = searchBoxField.FieldType.GetProperty("Text", BindingFlags.Instance | BindingFlags.Public);
        if (textBoxTextProp == null || !textBoxTextProp.CanRead || !textBoxTextProp.CanWrite)
        {
            WarnUnsupportedShape(monitor, "SearchBox does not expose a readable and writable Text property.");
            return false;
        }

        PropertyInfo? nameProp = spawnableItemType.GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
        PropertyInfo? displayNameProp = spawnableItemType.GetProperty("DisplayName", BindingFlags.Instance | BindingFlags.Public);
        if (nameProp == null || displayNameProp == null)
        {
            WarnUnsupportedShape(monitor, "SpawnableItem does not expose expected Name or DisplayName properties.");
            return false;
        }

        MethodInfo? castMethod = typeof(Enumerable).GetMethod(nameof(Enumerable.Cast))?.MakeGenericMethod(spawnableItemType);
        if (castMethod == null)
        {
            WarnUnsupportedShape(monitor, "Unable to create generic Enumerable.Cast for SpawnableItem.");
            return false;
        }

        _searchBoxField = searchBoxField;
        _textBoxTextProp = textBoxTextProp;
        _spawnableItemItemProp = spawnableItemType.GetProperty("Item", BindingFlags.Instance | BindingFlags.Public);
        _spawnableItemNameProp = nameProp;
        _spawnableItemDisplayNameProp = displayNameProp;
        _spawnableItemIdProp = spawnableItemType.GetProperty("Id", BindingFlags.Instance | BindingFlags.Public);
        _spawnableItemQualifiedIdProp = spawnableItemType.GetProperty("QualifiedItemId", BindingFlags.Instance | BindingFlags.Public);
        _castMethod = castMethod;

        try
        {
            harmony.Patch(
                original: searchItemsMethod,
                prefix: new HarmonyMethod(typeof(Compat_CjbAndBetterCrafting), nameof(Prefix)),
                postfix: new HarmonyMethod(typeof(Compat_CjbAndBetterCrafting), nameof(Postfix)),
                finalizer: new HarmonyMethod(typeof(Compat_CjbAndBetterCrafting), nameof(Finalizer)));

            _initialized = true;
            monitor?.Log("Successfully applied bilingual search integration to CJB Item Spawner.", LogLevel.Info);
            return true;
        }
        catch (Exception ex)
        {
            WarnUnsupportedShape(monitor, $"Harmony patching failed: {ex.Message}");
            return false;
        }
    }

    public static void Prefix(object __instance, out string? __state)
    {
        __state = null;
        try
        {
            if (_isEnabled != null && !_isEnabled())
                return;

            if (_searchBoxField == null || _textBoxTextProp == null)
                return;

            object? searchBox = _searchBoxField.GetValue(__instance);
            if (searchBox == null)
                return;

            string? currentText = _textBoxTextProp.GetValue(searchBox) as string;
            if (!string.IsNullOrEmpty(currentText))
            {
                __state = currentText;
                _textBoxTextProp.SetValue(searchBox, string.Empty);
            }
        }
        catch
        {
            __state = null;
        }
    }

    public static void Postfix(object __instance, string? __state, ref object? __result)
    {
        if (__state == null)
            return;

        try
        {
            if (__result is IEnumerable enumerable && _castMethod != null)
            {
                ModConfig? config = _getConfig?.Invoke();
                var matched = new List<object>();

                foreach (object itemObj in enumerable)
                {
                    bool isMatch;
                    try
                    {
                        Item? item = _spawnableItemItemProp?.GetValue(itemObj) as Item;
                        string? name = _spawnableItemNameProp?.GetValue(itemObj) as string;
                        string? displayName = _spawnableItemDisplayNameProp?.GetValue(itemObj) as string;
                        string? id = _spawnableItemIdProp?.GetValue(itemObj) as string;
                        string? qualifiedId = _spawnableItemQualifiedIdProp?.GetValue(itemObj) as string;

                        isMatch = SearchMatcher.MatchesItem(
                            item,
                            name,
                            displayName,
                            id,
                            qualifiedId,
                            __state,
                            _resolver,
                            _catalog,
                            config);
                    }
                    catch (Exception itemEx)
                    {
                        LogFilterErrorOnce(itemEx);
                        isMatch = MatchesNativeFallback(itemObj, __state.Trim());
                    }

                    if (isMatch)
                        matched.Add(itemObj);
                }

                __result = _castMethod.Invoke(null, new object[] { matched });
            }
        }
        catch (Exception ex)
        {
            LogFilterErrorOnce(ex);
            if (__result is IEnumerable fallbackEnumerable && _castMethod != null)
            {
                try
                {
                    string trimmed = __state.Trim();
                    var fallbackMatched = new List<object>();
                    foreach (object itemObj in fallbackEnumerable)
                    {
                        if (MatchesNativeFallback(itemObj, trimmed))
                            fallbackMatched.Add(itemObj);
                    }
                    __result = _castMethod.Invoke(null, new object[] { fallbackMatched });
                }
                catch
                {
                    // Preserve existing __result if fallback cast fails.
                }
            }
        }
        finally
        {
            RestoreSearchBoxText(__instance, __state);
        }
    }

    public static Exception? Finalizer(object __instance, string? __state, Exception? __exception)
    {
        if (__state != null)
            RestoreSearchBoxText(__instance, __state);

        return __exception;
    }

    public static void RestoreSearchBoxText(object? instance, string? originalText)
    {
        if (instance == null || originalText == null || _searchBoxField == null || _textBoxTextProp == null)
            return;

        try
        {
            object? searchBox = _searchBoxField.GetValue(instance);
            if (searchBox != null)
            {
                string? current = _textBoxTextProp.GetValue(searchBox) as string;
                if (!string.Equals(current, originalText, StringComparison.Ordinal))
                    _textBoxTextProp.SetValue(searchBox, originalText);
            }
        }
        catch
        {
            // Never throw from SearchBox.Text restoration.
        }
    }

    public static void ResetStateForTests()
    {
        _initialized = false;
        _warnedUnsupportedShape = false;
        _loggedFilterError = false;
        IsBetterCraftingLoaded = false;

        _searchBoxField = null;
        _textBoxTextProp = null;
        _spawnableItemItemProp = null;
        _spawnableItemNameProp = null;
        _spawnableItemDisplayNameProp = null;
        _spawnableItemIdProp = null;
        _spawnableItemQualifiedIdProp = null;
        _castMethod = null;

        _resolver = null;
        _catalog = null;
        _getConfig = null;
        _isEnabled = null;
        _monitor = null;
    }

    private static bool MatchesNativeFallback(object itemObj, string trimmedQuery)
    {
        string? name = _spawnableItemNameProp?.GetValue(itemObj) as string;
        string? displayName = _spawnableItemDisplayNameProp?.GetValue(itemObj) as string;
        return (name != null && name.IndexOf(trimmedQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
               (displayName != null && displayName.IndexOf(trimmedQuery, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static void WarnUnsupportedShape(IMonitor? monitor, string reason)
    {
        if (!_warnedUnsupportedShape)
        {
            _warnedUnsupportedShape = true;
            monitor?.Log($"CJB Item Spawner integration skipped (unsupported version or shape): {reason}", LogLevel.Warn);
        }
    }

    private static void LogFilterErrorOnce(Exception ex)
    {
        if (!_loggedFilterError)
        {
            _loggedFilterError = true;
            _monitor?.Log($"Error during CJB bilingual search filtering, falling back to native query filter: {ex.Message}", LogLevel.Warn);
        }
    }
}
