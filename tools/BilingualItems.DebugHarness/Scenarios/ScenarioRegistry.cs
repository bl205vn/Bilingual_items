namespace BilingualItems.DebugHarness.Scenarios;

public sealed class ScenarioRegistry
{
    private readonly List<ISurfaceScenario> _scenarios = new();
    private readonly Dictionary<string, ISurfaceScenario> _byId = new(StringComparer.OrdinalIgnoreCase);

    public ScenarioRegistry()
    {
        foreach (ISurfaceScenario s in Phase1Scenarios.CreateAll()
                     .Concat(Phase2Scenarios.CreateAll())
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
            "audit" => _scenarios.Where(s => s.Phase == "Audit").ToList(),
            _ => _scenarios.Where(s => s.Phase != "Audit").ToList()
        };
    }
}
