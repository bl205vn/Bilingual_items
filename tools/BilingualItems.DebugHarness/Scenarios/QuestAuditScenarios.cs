using System.Reflection;
using System.Text;
using BilingualItems.DebugHarness.Input;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.SpecialOrders;
using StardewValley.Menus;
using StardewValley.Quests;
using StardewValley.SpecialOrders;

namespace BilingualItems.DebugHarness.Scenarios;

public static class QuestAuditScenarios
{
    public static IEnumerable<ISurfaceScenario> CreateAll()
    {
        yield return new QuestAllAuditScenario();
        yield return new QuestDetailByIdAuditScenario(
            id: "audit_quest_basic_qi2",
            questId: "2",
            description: "Audit QuestLog detail view for vanilla Basic quest #2 (Rainbow Shell)");
        yield return new QuestDetailByIdAuditScenario(
            id: "audit_quest_basic_10",
            questId: "10",
            description: "Audit QuestLog detail view for vanilla Basic quest #10 (Copper Ore)");
        yield return new QuestDetailByIdAuditScenario(
            id: "audit_quest_crafting_11",
            questId: "11",
            description: "Audit QuestLog detail view for vanilla Crafting quest #11 (Furnace)");
        yield return new QuestDetailByIdAuditScenario(
            id: "audit_quest_harvest_6",
            questId: "6",
            description: "Audit QuestLog detail view for vanilla ItemHarvest quest #6 (Parsnip)");
        yield return new QuestSpecialOrderAuditScenario();
    }

    private sealed class QuestAllAuditScenario : ISurfaceScenario
    {
        public string Id => "audit_quest_all";
        public string Phase => "Audit";
        public string Description => "Grant all vanilla quests + daily quests, dump bilingual_quests audit report, and capture QuestLog";

        public void Open(ScenarioContext ctx)
        {
            ctx.SnapshotQuestLog();
            ctx.SnapshotActiveSpecialOrders();

            DebugCommands.TryHandle(new[] { "quests" });

            var fishingQuest = new FishingQuest();
            Game1.player.questLog.Add(fishingQuest);

            var resourceQuest = new ResourceCollectionQuest();
            Game1.player.questLog.Add(resourceQuest);

            foreach (Quest q in Game1.player.questLog)
            {
                if (q == null)
                    continue;
                try
                {
                    _ = q.GetName();
                    _ = q.GetDescription();
                    _ = q.GetObjectiveDescriptions();
                }
                catch
                {
                    // Ignore conditional initialization failures during mass-audit.
                }
            }

            string report = InvokeBilingualQuestAudit(ctx.Helper);
            string sfTag = ctx.SecondaryFirstMode switch
            {
                true => "sf_true",
                false => "sf_false",
                null => "cfg"
            };
            string outputDir = !string.IsNullOrWhiteSpace(ctx.OutputDirectory)
                ? ctx.OutputDirectory!
                : Path.Combine(ctx.Helper.DirectoryPath, "test-runs", "manual");
            Directory.CreateDirectory(outputDir);
            string reportPath = Path.Combine(outputDir, $"quest_audit_report_{sfTag}.txt");
            File.WriteAllText(reportPath, report, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            int dataQuestsCount = 0;
            int dataOrdersCount = 0;
            try { dataQuestsCount = DataLoader.Quests(Game1.content).Count; } catch { }
            try { dataOrdersCount = DataLoader.SpecialOrders(Game1.content).Count; } catch { }

            ctx.Notes = $"activeQuestLog={Game1.player.questLog.Count}, dataQuests={dataQuestsCount}, dataSpecialOrders={dataOrdersCount}, report={reportPath}";
            ctx.Monitor.Log($"Wrote full quest audit report ({sfTag}): {reportPath}", LogLevel.Info);

            Game1.activeClickableMenu = new QuestLog();
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is QuestLog ql && ql.questLogButtons.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, ql.questLogButtons[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();

        private static string InvokeBilingualQuestAudit(IModHelper helper)
        {
            IModInfo? modInfo = helper.ModRegistry.Get("GiaHung.BilingualItems");
            object? modInstance = modInfo?.GetType()
                .GetProperty("Mod", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(modInfo);

            if (modInstance == null)
                throw new InvalidOperationException("Could not resolve GiaHung.BilingualItems Mod instance via IModInfo.Mod.");

            object? diagnostics = modInstance.GetType()
                .GetField("_diagnostics", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                ?.GetValue(modInstance);

            if (diagnostics == null)
                throw new InvalidOperationException("Could not resolve _diagnostics field on BilingualItems.ModEntry.");

            MethodInfo? buildMethod = diagnostics.GetType()
                .GetMethod("BuildQuestAuditReport", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

            if (buildMethod == null)
                throw new InvalidOperationException("Could not resolve DiagnosticCommands.BuildQuestAuditReport.");

            object? result = buildMethod.Invoke(diagnostics, new object[] { "all" });
            if (result is not string report)
                throw new InvalidOperationException("DiagnosticCommands.BuildQuestAuditReport returned null or non-string.");

            return report;
        }
    }

    private sealed class QuestDetailByIdAuditScenario : ISurfaceScenario
    {
        private readonly string _questId;
        private Quest? _targetQuest;

        public string Id { get; }
        public string Phase => "Audit";
        public string Description { get; }

        public QuestDetailByIdAuditScenario(string id, string questId, string description)
        {
            Id = id;
            _questId = questId;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            ctx.SnapshotQuestLog();
            Quest? q = Quest.getQuestFromId(_questId);
            if (q == null)
            {
                ctx.SkipCapture = true;
                ctx.SkipReason = $"Quest '{_questId}' not found.";
                return;
            }

            _targetQuest = q;
            Game1.player.questLog.Add(q);
            Game1.activeClickableMenu = new QuestLog();
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            QuestLogHelpers.SelectQuestInLog(activeMenu as QuestLog, _targetQuest, ctx, $"QuestId={_questId}");
        }

        public void Teardown(ScenarioContext ctx)
        {
            _targetQuest = null;
            ctx.RestoreAll();
        }
    }

    private sealed class QuestSpecialOrderAuditScenario : ISurfaceScenario
    {
        private SpecialOrder? _targetOrder;

        public string Id => "audit_quest_special_order";
        public string Phase => "Audit";
        public string Description => "Audit QuestLog detail view for multi-objective SpecialOrder with progress bars";

        public void Open(ScenarioContext ctx)
        {
            ctx.SnapshotActiveSpecialOrders();

            SpecialOrder? selected = null;
            string? selectedKey = null;
            string[] preferredKeys = { "Robin", "Pierre", "Willy", "Clint" };

            foreach (string key in preferredKeys)
            {
                SpecialOrder? candidate = TryCreateOrder(key);
                if (candidate != null)
                {
                    selected = candidate;
                    selectedKey = key;
                    break;
                }
            }

            if (selected == null)
            {
                Dictionary<string, SpecialOrderData> allOrders = DataLoader.SpecialOrders(Game1.content);
                foreach (string key in allOrders.Keys)
                {
                    SpecialOrder? candidate = TryCreateOrder(key);
                    if (candidate != null && candidate.objectives.Count >= 2)
                    {
                        selected = candidate;
                        selectedKey = key;
                        break;
                    }
                }
            }

            if (selected == null)
            {
                ctx.SkipCapture = true;
                ctx.SkipReason = "No suitable multi-objective SpecialOrder could be constructed.";
                return;
            }

            _targetOrder = selected;
            selected.participants.TryAdd(Game1.player.UniqueMultiplayerID, true);
            Game1.player.team.specialOrders.Add(selected);
            ctx.Notes = $"SpecialOrder={selectedKey}, objectives={selected.objectives.Count}";
            Game1.activeClickableMenu = new QuestLog();
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            QuestLogHelpers.SelectQuestInLog(activeMenu as QuestLog, _targetOrder, ctx, ctx.Notes ?? "SpecialOrder");
        }

        public void Teardown(ScenarioContext ctx)
        {
            _targetOrder = null;
            ctx.RestoreAll();
        }

        private static SpecialOrder? TryCreateOrder(string key)
        {
            try
            {
                SpecialOrder? order = SpecialOrder.GetSpecialOrder(key, 0);
                return order != null && order.objectives.Count > 0 ? order : null;
            }
            catch
            {
                return null;
            }
        }
    }

    private static class QuestLogHelpers
    {
        private static readonly FieldInfo? PagesField =
            typeof(QuestLog).GetField("pages", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo? CurrentPageField =
            typeof(QuestLog).GetField("currentPage", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        public static void SelectQuestInLog(QuestLog? ql, object? targetQuest, ScenarioContext ctx, string label)
        {
            if (ql == null || ql.questLogButtons.Count == 0 || targetQuest == null)
                return;

            int targetPage = -1;
            int targetIdx = 0;
            if (PagesField?.GetValue(ql) is List<List<IQuest>> pages)
            {
                for (int p = 0; p < pages.Count; p++)
                {
                    int idx = pages[p].FindIndex(q => ReferenceEquals(q, targetQuest));
                    if (idx >= 0)
                    {
                        targetPage = p;
                        targetIdx = idx;
                        break;
                    }
                }
            }

            if (targetPage < 0)
            {
                ctx.Notes = $"{label}; NOT FOUND in QuestLog.pages (fallback page=0, slot=0)";
                targetPage = 0;
                targetIdx = 0;
            }
            else
            {
                ctx.Notes = $"{label}; page={targetPage}, slot={targetIdx}";
            }

            CurrentPageField?.SetValue(ql, targetPage);
            if (targetIdx >= ql.questLogButtons.Count)
                targetIdx = 0;

            Point clickPt = ql.questLogButtons[targetIdx].bounds.Center;
            ql.receiveLeftClick(clickPt.X, clickPt.Y, playSound: false);
            SyntheticCursorController.HoverPoint(ql, clickPt.X, clickPt.Y);
        }
    }
}
