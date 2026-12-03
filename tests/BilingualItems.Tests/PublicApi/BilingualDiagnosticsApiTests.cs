using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using BilingualItems.PublicApi;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace BilingualItems.Tests.PublicApi;

[Collection(BilingualStaticStateCollection.Name)]
public sealed class BilingualDiagnosticsApiTests
{
    private sealed class StubHandle : IBilingualFontHandle
    {
        public int LineSpacing => 24;
        public FontOpticalMetrics OpticalMetrics => new(3f, 21f);
        public bool SupportsChar(char ch) => true;
        public Vector2 MeasureString(string text) => new(text.Length * 10f, 24f);
        public void DrawString(SpriteBatch spriteBatch, string text, Vector2 position, Color color, float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth) { }
        public void Dispose() { }
    }

    [Fact]
    public void GetAuditReport_ReturnsInjectedReportOrSafeFallback()
    {
        var tracker = new ItemOwnerTracker();
        var catalog = new SourceCatalog(() => null, Path.GetTempPath(), tracker);
        var resolver = new ItemNameResolver(catalog, tracker);

        var apiWithoutReport = new BilingualItemsApi(resolver, catalog, () => new ModConfig(), () => "en");
        Assert.Equal("Diagnostics unavailable.", apiWithoutReport.GetAuditReport());

        var apiWithReport = new BilingualItemsApi(resolver, catalog, () => new ModConfig(), () => "vi", () => "=== Audit OK ===");
        Assert.Equal("=== Audit OK ===", apiWithReport.GetAuditReport());
    }

    [Fact]
    public void SubscribeRenderTelemetry_EmitsMeasureEventsAndDisposesSafely()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        var events = new List<(string Phase, string Text, string Backend, float Width, float Height, int Lines, bool UsedSec)>();

        var primary = new StubHandle();
        var secondary = new StubHandle();
        var comp = StructuredTextComposition.CreateTwoLine("Test", FontRole.Primary, "Second", FontRole.Secondary);
        BilingualStringTracker.RegisterComposition(comp);

        TextRunPlan? plan = BilingualRunPlanner.Plan(comp.FullText, primary, secondary, 1f, null, null, SecondaryFontSizeMode.Small);
        Assert.NotNull(plan);

        using (IDisposable sub = BilingualFontRenderer.SubscribeRenderTelemetry(
            (phase, text, backend, w, h, _, _, lines, usedSec) =>
                events.Add((phase, text, backend, w, h, lines, usedSec))))
        {
            BilingualFontRenderer.EmitTelemetryForTest("measure", comp.FullText, plan!, primary, secondary, null, Vector2.One, Vector2.Zero);
            Assert.Single(events);
            Assert.Equal("measure", events[0].Phase);
            Assert.Equal("StubHandle", events[0].Backend);
            Assert.True(events[0].UsedSec);
            Assert.Equal(2, events[0].Lines);
        }

        // After disposal, observer must no longer receive events.
        BilingualFontRenderer.EmitTelemetryForTest("measure", comp.FullText, plan!, primary, secondary, null, Vector2.One, Vector2.Zero);
        Assert.Single(events);
    }

    [Fact]
    public void SubscribeRenderTelemetry_SwallowsObserverExceptions()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        var comp = StructuredTextComposition.CreateTwoLine("Safe", FontRole.Primary, "Line2", FontRole.Secondary);
        BilingualStringTracker.RegisterComposition(comp);

        using IDisposable sub = BilingualFontRenderer.SubscribeRenderTelemetry((_, _, _, _, _, _, _, _, _) =>
            throw new InvalidOperationException("Observer boom"));

        var p = new StubHandle();
        var s = new StubHandle();
        TextRunPlan? plan = BilingualRunPlanner.Plan(comp.FullText, p, s, 1f, null, null, SecondaryFontSizeMode.Small);
        Assert.NotNull(plan);
        BilingualFontRenderer.EmitTelemetryForTest("draw", comp.FullText, plan!, p, s, null, Vector2.One, new Vector2(10f, 20f));
    }

    [Fact]
    public void PushDiagnosticConfigOverride_InvokesAndFallsBackSafely()
    {
        var tracker = new ItemOwnerTracker();
        var catalog = new SourceCatalog(() => null, Path.GetTempPath(), tracker);
        var resolver = new ItemNameResolver(catalog, tracker);

        var apiNoHook = new BilingualItemsApi(resolver, catalog, () => new ModConfig(), () => "en");
        using (IDisposable noOp = apiNoHook.PushDiagnosticConfigOverride(true))
        {
            Assert.NotNull(noOp);
        }

        var cfg = new ModConfig { SecondaryFirst = false };
        var apiWithHook = new BilingualItemsApi(
            resolver,
            catalog,
            () => cfg,
            () => "vi",
            pushDiagnosticConfigOverride: sf =>
            {
                bool prev = cfg.SecondaryFirst;
                cfg.SecondaryFirst = sf;
                return new ActionDisposable(() => cfg.SecondaryFirst = prev);
            });

        using (apiWithHook.PushDiagnosticConfigOverride(true))
        {
            Assert.True(cfg.SecondaryFirst);
        }
        Assert.False(cfg.SecondaryFirst);

        using (IDisposable noOpEx = apiNoHook.PushDiagnosticConfigOverrideEx(true, "Small", "pack:ELL.StardewValleyTHAI:th"))
        {
            Assert.NotNull(noOpEx);
        }
    }

    private sealed class ActionDisposable : IDisposable
    {
        private Action? _action;
        public ActionDisposable(Action action) => _action = action;
        public void Dispose() => Interlocked.Exchange(ref _action, null)?.Invoke();
    }
}
