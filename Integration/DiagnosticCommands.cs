using System.Text;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using BilingualItems.Patches;
using StardewValley;
using StardewValley.GameData.SpecialOrders;
using StardewValley.Quests;
using StardewValley.SpecialOrders;

namespace BilingualItems.Integration;

/// <summary>
/// Implements the <c>bilingual_audit</c> and <c>bilingual_quests</c> SMAPI console commands reporting active sources,
/// resolved font descriptors, quest objective previews, and Harmony patch validation status cleanly without leaking secrets (LOCK-07).
/// </summary>
public sealed class DiagnosticCommands
{
    private readonly ISourceCatalog _catalog;
    private readonly Func<ModConfig> _getConfig;
    private readonly Func<string> _getLiveLocale;
    private readonly Func<PatchValidationReport?> _getPatchReport;
    private readonly IItemNameResolver? _resolver;

    public DiagnosticCommands(
        ISourceCatalog catalog,
        Func<ModConfig> getConfig,
        Func<string> getLiveLocale,
        Func<PatchValidationReport?> getPatchReport,
        IItemNameResolver? resolver = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _getConfig = getConfig ?? throw new ArgumentNullException(nameof(getConfig));
        _getLiveLocale = getLiveLocale ?? (() => "unknown");
        _getPatchReport = getPatchReport ?? (() => null);
        _resolver = resolver;
    }

    public string BuildAuditReport()
    {
        ModConfig cfg = _getConfig();
        string liveLocale = _getLiveLocale();
        SourceId primary = _catalog.ResolvePrimarySource("auto", liveLocale);
        SourceId secondary = SourceId.Parse(cfg.SecondaryLanguage);
        IReadOnlyList<SourceDescriptor> sources = _catalog.GetAvailableSources();
        PatchValidationReport? patchReport = _getPatchReport();

        var sb = new StringBuilder();
        sb.AppendLine("=== Bilingual Items Audit ===");
        sb.AppendLine($"Live Locale: {liveLocale}");
        sb.AppendLine($"Primary Source (auto): {primary}");
        sb.AppendLine($"Secondary Language: {secondary} (config='{cfg.SecondaryLanguage}', fallbackToEn={cfg.FallbackToVanillaEnglish})");
        sb.AppendLine($"Font Size Mode: {cfg.SecondaryFontSize}");

        if (_catalog.TryResolveFont(secondary, FontRoleKind.SmallFont, out FontDescriptor? smallDesc) && smallDesc != null)
            sb.AppendLine($"Resolved Small Font: [{smallDesc.Backend}] {smallDesc.AssetOrFilePath}");
        else
            sb.AppendLine("Resolved Small Font: <none -> primary fallback>");

        if (_catalog.TryResolveFont(secondary, FontRoleKind.DialogueFont, out FontDescriptor? dlgDesc) && dlgDesc != null)
            sb.AppendLine($"Resolved Dialogue Font: [{dlgDesc.Backend}] {dlgDesc.AssetOrFilePath}");
        else
            sb.AppendLine("Resolved Dialogue Font: <none -> primary fallback>");

        sb.AppendLine($"Available Sources ({sources.Count}):");
        foreach (SourceDescriptor s in sources)
            sb.AppendLine($"  - {s.Id} : {s.DisplayName}");

        if (patchReport != null)
        {
            sb.AppendLine($"Patches Applied ({patchReport.AppliedPatches.Count}), Disabled ({patchReport.DisabledPatches.Count}):");
            foreach (string disabled in patchReport.DisabledPatches)
            {
                string reason = patchReport.FailureReasons.TryGetValue(disabled, out string? r) ? r : "unknown";
                sb.AppendLine($"  ! Disabled: {disabled} ({reason})");
            }
        }

        sb.AppendLine("Private Field Bindings:");
        sb.AppendLine($"  - JunimoNoteMenu.singleBundleMenu: {FormatBinding(JunimoNotePatch.IsSingleBundleFieldBound)}");
        sb.AppendLine($"  - MuseumMenu.holdingMuseumPiece: {FormatBinding(MuseumGeodeStoragePatch.IsHoldingMuseumPieceFieldBound)}");
        sb.AppendLine($"  - QuestLog.questPage/_shownQuest/_objectiveText: {FormatBinding(QuestLogObjectivePatch.IsQuestPageBound && QuestLogObjectivePatch.IsShownQuestBound && QuestLogObjectivePatch.IsObjectiveTextBound)}");
        sb.AppendLine($"  - ShopMenu._isStorageShop / MovieConcession.Data: {FormatBinding(ShopMenuPatch.IsShopStorageBound && ShopMenuPatch.IsConcessionDataBound)}");
        sb.AppendLine($"  - MasteryTrackerMenu.which/rewards: {FormatBinding(MasteryTrackerMenuPatch.AreMasteryFieldsBound)}");
        sb.AppendLine($"  - PondQueryMenu._pond/_fishItem/_statusText: {FormatBinding(PondQueryMenuPatch.ArePondFieldsBound)}");
        sb.AppendLine($"  - ShippingMenu.introTimer/outro/categoryItems/values: {FormatBinding(ShippingAndItemListPatch.AreShippingFieldsBound)}");
        sb.AppendLine($"  - ItemListMenu.itemsToList/currentTab: {FormatBinding(ShippingAndItemListPatch.AreItemListFieldsBound)}");
        sb.AppendLine($"  - LevelUpMenu.newCraftingRecipes: {FormatBinding(LevelUpAndLetterRecipePatch.AreLevelUpFieldsBound)}");

        return sb.ToString();
    }

    public string BuildQuestAuditReport(string mode = "all")
    {
        if (_resolver == null)
            return "Item resolver is not initialized.";

        ModConfig cfg = _getConfig();
        string liveLocale = _getLiveLocale();
        bool activeOnly = string.Equals(mode, "active", StringComparison.OrdinalIgnoreCase);

        var sb = new StringBuilder();
        sb.AppendLine($"=== Bilingual Quests Audit (mode={(activeOnly ? "active" : "all")}, locale={liveLocale}, secondary={cfg.SecondaryLanguage}) ===");

        AppendActiveQuestsSection(sb, cfg, liveLocale);
        if (!activeOnly)
            AppendDatabaseQuestsSection(sb, cfg, liveLocale);

        return sb.ToString();
    }

    private void AppendActiveQuestsSection(StringBuilder sb, ModConfig cfg, string liveLocale)
    {
        if (Game1.player == null)
        {
            sb.AppendLine("[Active Quests] No save loaded.");
            return;
        }

        int questCount = 0;
        sb.AppendLine("[Active Player QuestLog]");
        if (Game1.player.questLog != null)
        {
            foreach (Quest q in Game1.player.questLog)
            {
                if (q == null) continue;
                questCount++;
                AppendQuestPreviewLine(sb, $"#{q.id.Value}", q, cfg, liveLocale);
            }
        }
        if (questCount == 0)
            sb.AppendLine("  (none)");

        int orderCount = 0;
        sb.AppendLine("[Active SpecialOrders]");
        if (Game1.player.team?.specialOrders != null)
        {
            foreach (SpecialOrder order in Game1.player.team.specialOrders)
            {
                if (order == null) continue;
                orderCount++;
                AppendQuestPreviewLine(sb, order.questKey.Value, order, cfg, liveLocale);
            }
        }
        if (orderCount == 0)
            sb.AppendLine("  (none)");
    }

    private void AppendDatabaseQuestsSection(StringBuilder sb, ModConfig cfg, string liveLocale)
    {
        if (Game1.content == null)
        {
            sb.AppendLine("[Database Quests] Game1.content unavailable.");
            return;
        }

        sb.AppendLine("[All Data/Quests]");
        int totalQuests = 0;
        int matchedQuests = 0;
        try
        {
            Dictionary<string, string> rawQuests = DataLoader.Quests(Game1.content);
            foreach (string id in rawQuests.Keys)
            {
                totalQuests++;
                try
                {
                    Quest? q = Quest.getQuestFromId(id);
                    if (q == null) continue;
                    var preview = QuestLogObjectivePatch.PreviewQuestBilingualObjectives(
                        q, _resolver!, _catalog, cfg, liveLocale);
                    if (preview.ItemIds.Count > 0 || preview.Objectives.Count > 0)
                    {
                        matchedQuests++;
                        AppendFormattedPreview(sb, $"Quest:{id}", preview);
                    }
                }
                catch { /* ignore malformed or conditional quest entries */ }
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"  (Data/Quests error: {ex.Message})");
        }
        sb.AppendLine($"  Summary: {matchedQuests}/{totalQuests} quests inspected with items/objectives.");

        sb.AppendLine("[All Data/SpecialOrders]");
        int totalOrders = 0;
        int matchedOrders = 0;
        try
        {
            Dictionary<string, SpecialOrderData> rawOrders = DataLoader.SpecialOrders(Game1.content);
            foreach (string key in rawOrders.Keys)
            {
                totalOrders++;
                try
                {
                    SpecialOrder? order = SpecialOrder.GetSpecialOrder(key, 0);
                    if (order == null) continue;
                    var preview = QuestLogObjectivePatch.PreviewQuestBilingualObjectives(
                        order, _resolver!, _catalog, cfg, liveLocale);
                    if (preview.ItemIds.Count > 0 || preview.Objectives.Count > 0)
                    {
                        matchedOrders++;
                        AppendFormattedPreview(sb, $"Order:{key}", preview);
                    }
                }
                catch { /* ignore orders whose prerequisite tags fail outside an active farm */ }
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine($"  (Data/SpecialOrders error: {ex.Message})");
        }
        sb.AppendLine($"  Summary: {matchedOrders}/{totalOrders} special orders inspected with items/objectives.");
    }

    private void AppendQuestPreviewLine(StringBuilder sb, string label, IQuest quest, ModConfig cfg, string liveLocale)
    {
        var preview = QuestLogObjectivePatch.PreviewQuestBilingualObjectives(
            quest, _resolver!, _catalog, cfg, liveLocale);
        AppendFormattedPreview(sb, label, preview);
    }

    private static void AppendFormattedPreview(
        StringBuilder sb,
        string label,
        QuestLogObjectivePatch.QuestAuditPreview preview)
    {
        string ids = preview.ItemIds.Count > 0 ? string.Join(", ", preview.ItemIds) : "<none>";
        sb.AppendLine($"  - [{label}] {preview.Summary} | items=[{ids}]");
        foreach ((string raw, string bilingual) in preview.Objectives)
            sb.AppendLine($"      * \"{raw}\" -> \"{bilingual}\"");
    }

    private static string FormatBinding(bool ok) => ok ? "OK" : "MISSING";
}
