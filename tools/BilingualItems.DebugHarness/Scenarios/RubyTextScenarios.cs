using System.Reflection;
using BilingualItems.DebugHarness.Input;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Quests;
using StardewValley.SpecialOrders;
using StardewValley.SpecialOrders.Objectives;

namespace BilingualItems.DebugHarness.Scenarios;

/// <summary>
/// Deterministic visual QA scenarios covering all mandatory QuestLog Ruby Text layout principles:
/// 1) Non-bilingual plain control comparison,
/// 2) Ruby shorter, equal, longer, and much longer than base word,
/// 3) Ruby at line start (left clamp), line end (right clamp), and multi-line wrapped sentences,
/// 4) Multiple adjacent rubies on a single line with horizontal nudging and local collision scale fallback.
/// </summary>
public static class RubyTextScenarios
{
    public static IEnumerable<ISurfaceScenario> CreateAll()
    {
        yield return new RubySpecialOrderScenario(
            id: "ruby_01_plain_baseline",
            disableQuestObjectiveBilingual: true,
            kind: RubyCaseKind.LengthSpectrum,
            description: "Ruby control: identical objectives with ShowQuestObjective=false for 1:1 sentence comparison");

        yield return new RubySpecialOrderScenario(
            id: "ruby_02_length_spectrum",
            disableQuestObjectiveBilingual: false,
            kind: RubyCaseKind.LengthSpectrum,
            description: "Ruby length spectrum: shorter, equal, longer, and much longer rubies vs base word");

        yield return new RubySpecialOrderScenario(
            id: "ruby_03_edges_and_multiline",
            disableQuestObjectiveBilingual: false,
            kind: RubyCaseKind.EdgesAndMultiLine,
            description: "Ruby at left box edge, right box edge, and inside a multi-line wrapped objective");

        yield return new RubySpecialOrderScenario(
            id: "ruby_04_multi_adjacent_collision",
            disableQuestObjectiveBilingual: false,
            kind: RubyCaseKind.MultiAdjacentCollision,
            description: "Multiple closely adjacent long rubies on 1 line (gentle shift + local collision scale)");
    }

    private enum RubyCaseKind
    {
        LengthSpectrum,
        EdgesAndMultiLine,
        MultiAdjacentCollision
    }

    private sealed class RubySpecialOrderScenario : ISurfaceScenario
    {
        private static readonly FieldInfo? PagesField =
            typeof(QuestLog).GetField("pages", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo? CurrentPageField =
            typeof(QuestLog).GetField("currentPage", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private readonly bool _disableQuestObjectiveBilingual;
        private readonly RubyCaseKind _kind;
        private SpecialOrder? _injectedOrder;
        private object? _modConfigInstance;
        private PropertyInfo? _showQuestObjProp;
        private bool _savedShowQuestObj = true;

        public string Id { get; }
        public string Phase => "Ruby";
        public string Description { get; }

        public RubySpecialOrderScenario(string id, bool disableQuestObjectiveBilingual, RubyCaseKind kind, string description)
        {
            Id = id;
            _disableQuestObjectiveBilingual = disableQuestObjectiveBilingual;
            _kind = kind;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            ctx.SnapshotActiveSpecialOrders();

            if (_disableQuestObjectiveBilingual)
                TrySetShowQuestObjective(ctx.Helper, enabled: false);

            var order = new SpecialOrder();
            order.questKey.Value = "DebugRuby_" + Id;
            order.questName.Value = "Ruby Layout QA";
            order.questDescription.Value = "Ruby QA.";
            order.questState.Value = SpecialOrderStatus.InProgress;
            order.dueDate.Value = Game1.Date.TotalDays + 7;
            order.participants.TryAdd(Game1.player.UniqueMultiplayerID, true);

            switch (_kind)
            {
                case RubyCaseKind.LengthSpectrum:
                {
                    // Battery Pack (12 chars -> "Cục Pin" 7 chars: shorter) & Clam (4 chars -> "Nghêu" 5 chars: equal)
                    string battery = DisplayOf("(O)787");
                    string clam = DisplayOf("(O)372");
                    AddObjective(order, $"Deliver 1 {battery} and 1 {clam}.", "id_o_787 id_o_372");

                    // Parsnip (7 chars -> "Củ cải vàng" 11 chars: longer) & Walleye (7 chars -> "Cá vược Mắt to" 14 chars: much longer)
                    string parsnip = DisplayOf("(O)24");
                    string walleye = DisplayOf("(O)140");
                    AddObjective(order, $"Get 1 {parsnip} and 1 {walleye}.", "id_o_24 id_o_140");
                    break;
                }

                case RubyCaseKind.EdgesAndMultiLine:
                {
                    // Start of line (X=0 left edge clamp) and far right of 1 line (right edge clamp)
                    string walleye = DisplayOf("(O)140");
                    string parsnip = DisplayOf("(O)24");
                    AddObjective(order, $"{walleye} at the beach dock: bring 1 {walleye}.", "id_o_140");

                    // Long multi-line wrapped sentence with multiple rubies across lines
                    AddObjective(
                        order,
                        $"Gather 1 {parsnip} from the spring garden and bring 1 {walleye} to Willy.",
                        "id_o_24 id_o_140");
                    break;
                }

                case RubyCaseKind.MultiAdjacentCollision:
                {
                    // 3 closely spaced items with multi-word secondary names on 1 line
                    string shad = DisplayOf("(O)706");
                    string walleye = DisplayOf("(O)140");
                    string albacore = DisplayOf("(O)705");
                    AddObjective(order, $"Catch {shad}, {walleye}, {albacore}.", "id_o_706 id_o_140 id_o_705");

                    string smoked = DisplayOf("(O)SmokedFish");
                    string legend = DisplayOf("(O)163");
                    AddObjective(order, $"Pack {legend} and {smoked} today.", "id_o_163 id_o_SmokedFish");
                    break;
                }
            }

            _injectedOrder = order;
            Game1.player.team.specialOrders.Add(order);
            Game1.activeClickableMenu = new QuestLog();
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is not QuestLog ql || ql.questLogButtons.Count == 0 || _injectedOrder == null)
                return;

            int targetPage = 0;
            int targetIdx = 0;
            if (PagesField?.GetValue(ql) is List<List<IQuest>> pages)
            {
                for (int p = 0; p < pages.Count; p++)
                {
                    int idx = pages[p].FindIndex(q => ReferenceEquals(q, _injectedOrder));
                    if (idx >= 0)
                    {
                        targetPage = p;
                        targetIdx = idx;
                        break;
                    }
                }
            }

            CurrentPageField?.SetValue(ql, targetPage);
            if (targetIdx >= ql.questLogButtons.Count)
                targetIdx = 0;

            Point clickPt = ql.questLogButtons[targetIdx].bounds.Center;
            ql.receiveLeftClick(clickPt.X, clickPt.Y, playSound: false);
            SyntheticCursorController.HoverPoint(ql, 32, 32);
            ctx.Notes = $"Selected Ruby QA SpecialOrder '{Id}' at page={targetPage}, slot={targetIdx}";
        }

        public void Teardown(ScenarioContext ctx)
        {
            RestoreShowQuestObjective();
            _injectedOrder = null;
            ctx.RestoreAll();
        }

        private static string DisplayOf(string qualifiedId) =>
            ItemRegistry.GetDataOrErrorItem(qualifiedId).DisplayName;

        private static void AddObjective(SpecialOrder order, string descriptionText, string contextTags)
        {
            var obj = new CollectObjective();
            obj.description.Value = descriptionText;
            obj.maxCount.Value = 1;
            obj.acceptableContextTagSets.Add(contextTags);
            order.objectives.Add(obj);
        }

        private void TrySetShowQuestObjective(IModHelper helper, bool enabled)
        {
            try
            {
                IModInfo? modInfo = helper.ModRegistry.Get("Blaze.BilingualItems");
                object? modInstance = modInfo?.GetType()
                    .GetProperty("Mod", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?.GetValue(modInfo);
                object? cfg = modInstance?.GetType()
                    .GetField("_config", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                    ?.GetValue(modInstance);
                PropertyInfo? prop = cfg?.GetType().GetProperty("ShowQuestObjective", BindingFlags.Instance | BindingFlags.Public);
                if (cfg != null && prop != null && prop.CanRead && prop.CanWrite)
                {
                    _modConfigInstance = cfg;
                    _showQuestObjProp = prop;
                    _savedShowQuestObj = (bool)(prop.GetValue(cfg) ?? true);
                    prop.SetValue(cfg, enabled);

                    MethodInfo? clearMethod = modInstance!.GetType()
                        .GetMethod("ClearRenderAndPatchCaches", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    clearMethod?.Invoke(modInstance, null);
                }
            }
            catch
            {
                // Ignore reflection fallback in visual-only mode.
            }
        }

        private void RestoreShowQuestObjective()
        {
            try
            {
                if (_modConfigInstance != null && _showQuestObjProp != null)
                    _showQuestObjProp.SetValue(_modConfigInstance, _savedShowQuestObj);
            }
            catch
            {
                // Ignore restore errors.
            }
            finally
            {
                _modConfigInstance = null;
                _showQuestObjProp = null;
            }
        }
    }
}
