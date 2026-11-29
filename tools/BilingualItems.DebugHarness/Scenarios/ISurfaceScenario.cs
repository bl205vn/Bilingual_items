using StardewValley.Menus;

namespace BilingualItems.DebugHarness.Scenarios;

public interface ISurfaceScenario
{
    string Id { get; }
    string Phase { get; }
    string Description { get; }
    bool CaptureUiLayer => true;

    /// <summary>Prepare state and open the target UI or trigger the surface.</summary>
    void Open(ScenarioContext ctx);

    /// <summary>Apply synthetic hover/sub-navigation after the initial open settle frames.</summary>
    void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu);

    /// <summary>Restore any temporary player/world state and close active menus.</summary>
    void Teardown(ScenarioContext ctx);
}
