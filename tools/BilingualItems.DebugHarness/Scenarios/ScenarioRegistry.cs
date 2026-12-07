namespace BilingualItems.DebugHarness.Scenarios;

public sealed class ScenarioRegistry
{
    private static readonly HashSet<string> BenchIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "01_inventory_tooltip",
        "03a_shop_buy",
        "03b_shop_sell_hover",
        "04a_crafting_page",
        "04c_cooking_omelet",
        "05b_quest_log_detail",
        "08b_collections_fish",
        "14b_carpenter_wizard",
        "16b_fishing_rod_long_name",
        "18_pond_query",
        "26a_shop_desert_trade",
        "edge_tooltip_long_smoked_fish",
        "edge_tooltip_long_book",
        "edge_crafting_long_recipe",
        "edge_hud_short_long"
    };

    private readonly List<ISurfaceScenario> _scenarios = new();
    private readonly Dictionary<string, ISurfaceScenario> _byId = new(StringComparer.OrdinalIgnoreCase);

    public ScenarioRegistry()
    {
        foreach (ISurfaceScenario s in Phase1Scenarios.CreateAll()
                     .Concat(Phase2Scenarios.CreateAll())
                     .Concat(MissingAndEdgeCaseScenarios.CreateMissingScenarios())
                     .Concat(MissingAndEdgeCaseScenarios.CreateEdgeCaseScenarios())
                     .Concat(RubyTextScenarios.CreateAll())
                     .Concat(QuestAuditScenarios.CreateAll()))
        {
            _scenarios.Add(s);
            _byId[s.Id] = s;
        }
    }

    public IReadOnlyList<ISurfaceScenario> All => _scenarios;

    public ISurfaceScenario? GetById(string id) => _byId.TryGetValue(id, out ISurfaceScenario? s) ? s : null;

    public List<ISurfaceScenario> ResolveSelection(string? suite, IReadOnlyList<string>? explicitIds)
    {
        if (explicitIds != null && explicitIds.Count > 0)
        {
            var list = new List<ISurfaceScenario>();
            foreach (string id in explicitIds)
            {
                if (_byId.TryGetValue(id.Trim(), out ISurfaceScenario? match))
                    list.Add(match);
            }
            return list;
        }

        string normalized = (suite ?? "all").Trim().ToLowerInvariant();
        return normalized switch
        {
            "p1" or "phase1" => _scenarios.Where(s => s.Phase == "P1").ToList(),
            "p2" or "phase2" => _scenarios.Where(s => s.Phase == "P2").ToList(),
            "missing" => _scenarios.Where(s => s.Phase == "Missing").ToList(),
            "edge" => _scenarios.Where(s => s.Phase == "Edge").ToList(),
            "bench" or "benchmark" => _scenarios.Where(s => BenchIds.Contains(s.Id)).ToList(),
            "ruby" => _scenarios.Where(s => s.Phase == "Ruby").ToList(),
            "audit" => _scenarios.Where(s => s.Phase == "Audit").ToList(),
            _ => _scenarios.Where(s => s.Phase != "Audit" && s.Phase != "Ruby").ToList()
        };
    }
}
