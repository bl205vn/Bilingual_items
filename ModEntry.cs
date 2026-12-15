using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using BilingualItems.Integration;
using BilingualItems.Patches;
using BilingualItems.PublicApi;
using HarmonyLib;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;

namespace BilingualItems;

/// <summary>
/// SMAPI entrypoint orchestrating Bilingual Items lifecycle, sources, fonts,
/// validated Phase 1 + Phase 2 Harmony patches, compat hooks, GMCM configuration, public API, and diagnostic commands.
/// </summary>
public sealed class ModEntry : Mod, IDisposable
{
    private ModConfig _config = new();
    private Harmony? _harmony;
    private SourceCatalog? _catalog;
    private ItemOwnerTracker? _ownerTracker;
    private ItemNameResolver? _itemResolver;
    private PowerNameResolver? _powerResolver;
    private BilingualItemsApi? _publicApi;
    private BilingualFontManager? _fontManager;
    private DiagnosticCommands? _diagnostics;
    private PatchValidationReport? _patchReport;

    public override object GetApi() => _publicApi!;

    public override void Entry(IModHelper helper)
    {
        MigrateLegacyConfigFile(helper);
        _config = helper.ReadConfig<ModConfig>();
        string gameContentRoot = Path.Combine(Constants.GamePath, "Content");

        _ownerTracker = new ItemOwnerTracker();
        _catalog = new SourceCatalog(() => Game1.content?.ServiceProvider, gameContentRoot, _ownerTracker);
        _itemResolver = new ItemNameResolver(_catalog, _ownerTracker);
        _powerResolver = new PowerNameResolver(_catalog);
        _publicApi = new BilingualItemsApi(
            _itemResolver,
            _catalog,
            () => _config,
            () => LocalizedContentManager.CurrentLanguageString ?? "en",
            () => _diagnostics?.BuildAuditReport() ?? "Diagnostics not initialized.",
            PushDiagnosticConfigOverride,
            PushDiagnosticConfigOverrideEx);

        _fontManager = new BilingualFontManager(
            _catalog,
            () => Game1.content?.ServiceProvider,
            SourceId.Parse(_config.SecondaryLanguage),
            _config.SecondaryFontSize,
            msg => Monitor.Log(msg, LogLevel.Warn));

        Func<string> getLiveLocale = () => LocalizedContentManager.CurrentLanguageString ?? "en";
        Action<string> warnOnce = msg => Monitor.Log(msg, LogLevel.Warn);

        TooltipPatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, warnOnce);
        CollectionsPatch.Configure(_itemResolver, _catalog, () => _config, () => _config.ShowCollectionsAndBundles, warnOnce, getLiveLocale);
        JunimoNotePatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, () => _config.ShowCollectionsAndBundles, warnOnce);
        MuseumGeodeStoragePatch.Configure(
            _itemResolver,
            _catalog,
            () => _config,
            getLiveLocale,
            () => _config.ShowMuseumAndContainers,
            warnOnce);
        MuseumPlaquePatch.Configure(
            _itemResolver,
            _catalog,
            () => _config,
            getLiveLocale,
            () => _config.ShowMuseumPlaque,
            warnOnce);
        CraftingRecipePatch.Configure(_itemResolver, _catalog, () => _config, () => _config.ShowCraftingIngredients, warnOnce, getLiveLocale);
        CarpenterMenuPatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, () => _config.ShowCarpenterIngredients, warnOnce);
        HudMessagePatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, () => _config.ShowHudMessage, warnOnce);
        PowersTabPatch.Configure(_powerResolver, _catalog, () => _config, () => _config.ShowPowersTab, warnOnce, getLiveLocale);
        QuestLogObjectivePatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, () => _config.ShowQuestObjective, warnOnce);
        ShopMenuPatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, () => _config.ShowExtraItemSurfaces, warnOnce);
        FishingRodPatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, () => _config.ShowExtraItemSurfaces, warnOnce);
        MasteryTrackerMenuPatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, () => _config.ShowExtraItemSurfaces, warnOnce);
        PondQueryMenuPatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, () => _config.ShowExtraItemSurfaces, warnOnce);
        ShippingAndItemListPatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, () => _config.ShowExtraItemSurfaces, warnOnce);
        LevelUpAndLetterRecipePatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, () => _config.ShowExtraItemSurfaces, warnOnce);
        SpecialOrdersBoardPatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale, () => _config.ShowExtraItemSurfaces, warnOnce);
        CjbItemSpawnerPatch.Configure(_itemResolver, _catalog, () => _config);
        BetterCraftingPatch.Configure(_itemResolver, _catalog, () => _config, getLiveLocale);

        _diagnostics = new DiagnosticCommands(
            _catalog,
            () => _config,
            getLiveLocale,
            () => _patchReport,
            _itemResolver);

        _harmony = new Harmony(ModManifest.UniqueID);
        _patchReport = PatchSignatureValidator.ApplyValidatedPatches(
            _harmony,
            PatchSignatureValidator.BuildAllDescriptors(),
            warn => Monitor.Log(warn, LogLevel.Warn));

        Monitor.Log($"Initialized with {_patchReport.AppliedPatches.Count} active patches, {_patchReport.DisabledPatches.Count} disabled.", LogLevel.Info);

        helper.Events.GameLoop.GameLaunched += OnGameLaunched;
        helper.Events.GameLoop.SaveLoaded += OnSaveLoaded;
        helper.Events.Content.LocaleChanged += OnLocaleChanged;
        helper.Events.Content.AssetsInvalidated += OnAssetsInvalidated;

        helper.ConsoleCommands.Add(
            "bilingual_audit",
            "Print diagnostic report for Bilingual Items sources, fonts, and active patches.",
            (_, _) => Monitor.Log(_diagnostics.BuildAuditReport(), LogLevel.Info));

        helper.ConsoleCommands.Add(
            "bilingual_quests",
            "Inspect bilingual quest objective rendering cleanly without modifying save data. Usage: bilingual_quests [all|active]",
            (_, args) =>
            {
                string mode = args.Length > 0 ? args[0] : "all";
                Monitor.Log(_diagnostics.BuildQuestAuditReport(mode), LogLevel.Info);
            });
    }

    private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
    {
        RefreshInstalledModsAndPacks();

        CjbItemSpawnerPatch.TryApply(_harmony, Helper.ModRegistry, Monitor);
        BetterCraftingPatch.TryCheckLoaded(Helper.ModRegistry, Monitor);
        BetterCraftingPatch.TryApply(_harmony, Helper.ModRegistry, Monitor);

        var gmcm = Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu");
        if (gmcm != null && _catalog != null)
        {
            var registrar = new GmcmRegistrar(
                ModManifest,
                _catalog,
                () => _config,
                cfg => _config = cfg,
                SaveAndApplyConfig,
                key => Helper.Translation.Get(key));
            registrar.Register(gmcm);
        }
    }

    private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
    {
        try
        {
            if (_catalog == null || _itemResolver == null)
                return;

            _fontManager?.GetSecondarySmallHandle();
            _fontManager?.GetSecondaryHandleForRole(FontRoleKind.DialogueFont, Game1.dialogueFont);

            string liveLocale = LocalizedContentManager.CurrentLanguageString ?? "en";
            SourceId primarySource = _catalog.ResolvePrimarySource("auto", liveLocale);
            SourceId secondarySource = SourceId.Parse(_config.SecondaryLanguage);

            _catalog.TryResolveString(secondarySource, "Data/Objects", "0", out _);
            _catalog.TryResolveString(secondarySource, "Strings/Objects", "Parsnip_Name", out _);

            if (Game1.player?.Items != null)
            {
                foreach (Item? item in Game1.player.Items)
                {
                    if (item != null)
                    {
                        _itemResolver.Resolve(
                            item,
                            primarySource,
                            secondarySource,
                            _config.FallbackToVanillaEnglish,
                            _config.HideDuplicateNames);
                    }
                }
            }
        }
        catch
        {
            // Never disrupt save loading if pre-warming encounters an unready font or asset
        }
    }

    private void OnLocaleChanged(object? sender, LocaleChangedEventArgs e)
    {
        ClearRenderAndPatchCaches();
        _itemResolver?.InvalidateCache();
        _fontManager?.Invalidate();
    }

    private void OnAssetsInvalidated(object? sender, AssetsInvalidatedEventArgs e)
    {
        if (e.NamesWithoutLocale.Any(n =>
            n.Name.StartsWith("Data/", StringComparison.OrdinalIgnoreCase) ||
            n.Name.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase) ||
            n.Name.StartsWith("Fonts/", StringComparison.OrdinalIgnoreCase)))
        {
            _catalog?.Invalidate();
            _itemResolver?.InvalidateCache();
            ClearPatchCaches();
            _fontManager?.Invalidate();
        }
    }

    private void RefreshInstalledModsAndPacks()
    {
        var modDirs = new List<(string UniqueId, string DirectoryPath)>();
        var packDirs = new List<string>();

        foreach (IModInfo mod in Helper.ModRegistry.GetAll())
        {
            string? dir = TryGetModDirectoryPath(mod);
            if (string.IsNullOrWhiteSpace(dir))
                continue;

            modDirs.Add((mod.Manifest.UniqueID, dir));
            if (mod.IsContentPack || File.Exists(Path.Combine(dir, "content.json")))
                packDirs.Add(dir);
        }

        _ownerTracker?.RegisterModDirectories(modDirs);
        _catalog?.ScanPacks(packDirs);
    }

    private static string? TryGetModDirectoryPath(IModInfo mod)
    {
        // Public DirectoryPath property was added to IModInfo in SMAPI 4.x; use safe property lookup to avoid brittle casts.
        var prop = mod.GetType().GetProperty("DirectoryPath");
        return prop?.GetValue(mod) as string;
    }

    private IDisposable PushDiagnosticConfigOverride(bool secondaryFirst) =>
        PushDiagnosticConfigOverrideEx(secondaryFirst, null, null);

    private IDisposable PushDiagnosticConfigOverrideEx(bool? secondaryFirst, string? secondaryFontSize, string? secondaryLanguage)
    {
        bool previousSecondaryFirst = _config.SecondaryFirst;
        SecondaryFontSizeMode previousFontSize = _config.SecondaryFontSize;
        string previousSecondaryLang = _config.SecondaryLanguage;

        if (secondaryFirst.HasValue)
            _config.SecondaryFirst = secondaryFirst.Value;

        if (!string.IsNullOrWhiteSpace(secondaryFontSize) &&
            Enum.TryParse<SecondaryFontSizeMode>(secondaryFontSize.Trim(), ignoreCase: true, out SecondaryFontSizeMode parsedSize) &&
            Enum.IsDefined(typeof(SecondaryFontSizeMode), parsedSize))
        {
            _config.SecondaryFontSize = parsedSize;
        }

        if (!string.IsNullOrWhiteSpace(secondaryLanguage))
            _config.SecondaryLanguage = secondaryLanguage.Trim();

        bool needsFontReconfigure =
            _config.SecondaryFontSize != previousFontSize ||
            !string.Equals(_config.SecondaryLanguage, previousSecondaryLang, StringComparison.OrdinalIgnoreCase);

        if (needsFontReconfigure)
        {
            _fontManager?.Reconfigure(
                SourceId.Parse(_config.SecondaryLanguage),
                _config.SecondaryFontSize);
        }

        _itemResolver?.InvalidateCache();
        ClearRenderAndPatchCaches();

        return new DiagnosticConfigOverrideScope(() =>
        {
            _config.SecondaryFirst = previousSecondaryFirst;
            _config.SecondaryFontSize = previousFontSize;
            _config.SecondaryLanguage = previousSecondaryLang;
            if (needsFontReconfigure)
            {
                _fontManager?.Reconfigure(
                    SourceId.Parse(_config.SecondaryLanguage),
                    _config.SecondaryFontSize);
            }
            _itemResolver?.InvalidateCache();
            ClearRenderAndPatchCaches();
        });
    }

    private static void ClearRenderAndPatchCaches()
    {
        BilingualRenderScope.Reset();
        BilingualStringTracker.Clear();
        BilingualRunPlanner.ClearCache();
        ClearPatchCaches();
    }

    private static void ClearPatchCaches()
    {
        TooltipPatch.InvalidateCaches();
        QuestLogObjectivePatch.InvalidateCaches();
        CarpenterMenuPatch.InvalidateCaches();
        CraftingRecipePatch.InvalidateCaches();
        HudMessagePatch.InvalidateCaches();
        FishingRodPatch.InvalidateCaches();
        MasteryTrackerMenuPatch.InvalidateCaches();
        PondQueryMenuPatch.InvalidateCaches();
        LevelUpAndLetterRecipePatch.InvalidateCaches();
        BetterCraftingPatch.InvalidateCaches();
    }

    private sealed class DiagnosticConfigOverrideScope : IDisposable
    {
        private Action? _onDispose;

        public DiagnosticConfigOverrideScope(Action onDispose) => _onDispose = onDispose;

        public void Dispose() => Interlocked.Exchange(ref _onDispose, null)?.Invoke();
    }

    private void SaveAndApplyConfig()
    {
        Helper.WriteConfig(_config);
        ClearPatchCaches();
        _itemResolver?.InvalidateCache();
        _fontManager?.Reconfigure(
            SourceId.Parse(_config.SecondaryLanguage),
            _config.SecondaryFontSize);
    }

    private void MigrateLegacyConfigFile(IModHelper helper)
    {
        try
        {
            string configPath = Path.Combine(helper.DirectoryPath, "config.json");
            if (!File.Exists(configPath))
                return;

            string raw = File.ReadAllText(configPath);
            string migrated = ModConfig.MigrateLegacyConfigJson(raw, out bool changed);
            if (changed)
                File.WriteAllText(configPath, migrated);
        }
        catch (Exception ex)
        {
            Monitor.Log($"Failed migrating legacy config.json values: {ex.Message}", LogLevel.Warn);
        }
    }

    public new void Dispose()
    {
        _harmony?.UnpatchAll(ModManifest.UniqueID);
        _itemResolver?.Dispose();
        _fontManager?.Dispose();
        _catalog?.Dispose();
        base.Dispose();
    }
}
