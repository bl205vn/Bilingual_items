using BilingualItems.Core.Fonts;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace BilingualItems.Tests.Fonts;

public sealed class RunPlannerAndScopeTests
{
    private sealed class MockFontHandle : IBilingualFontHandle
    {
        private readonly HashSet<char> _chars;
        private readonly float _charWidth;
        public string Name { get; }
        public int LineSpacing { get; }

        public MockFontHandle(string name, int lineSpacing, float charWidth, IEnumerable<char> supportedChars)
        {
            Name = name;
            LineSpacing = lineSpacing;
            _charWidth = charWidth;
            _chars = new HashSet<char>(supportedChars);
        }

        public bool SupportsChar(char ch) => _chars.Contains(ch);
        public Vector2 MeasureString(string text) => new(text.Length * _charWidth, LineSpacing);
        public void DrawString(SpriteBatch sb, string t, Vector2 p, Color c, float r, Vector2 o, Vector2 s, SpriteEffects e, float l) { }
        public void Dispose() { }
    }

    [Fact]
    public void Planner_EnforcesFixedRoleBindingEvenWhenAsciiOverlaps()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        var primary = new MockFontHandle("Primary", 24, 10f, "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz ");
        var secondary = new MockFontHandle("Secondary", 20, 9f, "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz ");

        var comp = StructuredTextComposition.CreateTwoLine("Parsnip", FontRole.Primary, "Cabbage", FontRole.Secondary);
        BilingualStringTracker.RegisterComposition(comp);

        TextRunPlan? plan = BilingualRunPlanner.Plan(comp.FullText, primary, secondary);
        Assert.NotNull(plan);
        Assert.Equal(2, plan!.Runs.Count);
        Assert.Same(primary, plan.Runs[0].Handle);
        Assert.Equal("Parsnip", plan.Runs[0].Text);
        Assert.Same(secondary, plan.Runs[1].Handle);
        Assert.Equal("Cabbage", plan.Runs[1].Text);

        // SecondaryFirst invariance: line order flips, roles stay anchored!
        var flipped = StructuredTextComposition.CreateTwoLine("Cabbage", FontRole.Secondary, "Parsnip", FontRole.Primary);
        BilingualStringTracker.RegisterComposition(flipped);
        TextRunPlan? flippedPlan = BilingualRunPlanner.Plan(flipped.FullText, primary, secondary);
        Assert.NotNull(flippedPlan);
        Assert.Same(secondary, flippedPlan!.Runs[0].Handle);
        Assert.Same(primary, flippedPlan.Runs[1].Handle);
    }

    [Fact]
    public void Planner_NormalizesDecomposedNfdTextToFormC()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        // Precomposed 'ệ' in primary font, NFD input ("e\u0323\u0302")
        var primary = new MockFontHandle("Primary", 24, 10f, new[] { 'V', 'i', 'ệ', 't' });
        string nfd = "Việt".Normalize(System.Text.NormalizationForm.FormD);

        TextRunPlan? plan = BilingualRunPlanner.Plan(nfd, primary, secondaryHandle: null);
        Assert.NotNull(plan);
        Assert.Single(plan!.Runs);
        Assert.Equal("Việt", plan.Runs[0].Text);
    }

    [Fact]
    public void BilingualRenderScope_CookieIsIdempotentAndEnforcesPassthroughOutsideScope()
    {
        BilingualRenderScope.Reset();
        Assert.False(BilingualRenderScope.IsActive);

        // Outside scope: FontRenderer returns false (100% passthrough)
        Assert.False(BilingualFontRenderer.TryMeasureString(null!, "Hello", out _));

        using (var cookie = BilingualRenderScope.Begin())
        {
            Assert.True(BilingualRenderScope.IsActive);
            Assert.Equal(1, BilingualRenderScope.CurrentDepth);

            var subComp = StructuredTextComposition.CreateCompact("Requires: ", "Coal", "Than");
            BilingualRenderScope.RegisterScopedSubstitution("Requires: Coal", subComp);
            Assert.Equal("Requires: Coal (Than)", BilingualStringTracker.ResolveEffectiveText("Requires: Coal", out _));

            cookie.Dispose(); // simulate Postfix then Finalizer both disposing
            Assert.False(BilingualRenderScope.IsActive);
            cookie.Dispose();
            Assert.Equal(0, BilingualRenderScope.CurrentDepth);
        }
        Assert.False(BilingualRenderScope.IsActive);
        Assert.Equal("Requires: Coal", BilingualStringTracker.ResolveEffectiveText("Requires: Coal", out _));
    }

    [Fact]
    public void Planner_ReplacesUnsupportedGlyphWithSafeSupportedChar()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        var primary = new MockFontHandle("Primary", 24, 10f, "ABC?");
        var secondary = new MockFontHandle("Secondary", 24, 10f, "XYZ");
        var comp = StructuredTextComposition.CreateTwoLine("A☃B", FontRole.Primary, "X", FontRole.Secondary);
        BilingualStringTracker.RegisterComposition(comp);

        TextRunPlan? plan = BilingualRunPlanner.Plan(comp.FullText, primary, secondary);
        Assert.NotNull(plan);
        Assert.Equal("A?B", plan!.Runs[0].Text);
    }
}
