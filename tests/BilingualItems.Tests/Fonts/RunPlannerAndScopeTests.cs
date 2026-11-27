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
        public FontOpticalMetrics OpticalMetrics { get; }

        public MockFontHandle(string name, int lineSpacing, float charWidth, IEnumerable<char> supportedChars, FontOpticalMetrics? metrics = null)
        {
            Name = name;
            LineSpacing = lineSpacing;
            _charWidth = charWidth;
            _chars = new HashSet<char>(supportedChars);
            OpticalMetrics = metrics ?? FontOpticalMetrics.Fallback(lineSpacing);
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

    [Fact]
    public void Planner_AppliesInterLineOpticalCompensationAndBottomBreathingPad()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        // Simulate Kou.ViethoaSV tall LineSpacing (48) with actual glyph ink ending at 32 -> tighter jump (38px instead of 48px)
        var primary = new MockFontHandle("ViDialogue", 48, 10f, "AB", new FontOpticalMetrics(8f, 32f));
        // Secondary small font with tight bottom slack (20 - 18 = 2 < 6) -> adds +4 breathing pad to TotalSize.Y
        var secondary = new MockFontHandle("EnSmall", 20, 9f, "XY", new FontOpticalMetrics(4f, 18f));
        var comp = StructuredTextComposition.CreateTwoLine("AB", FontRole.Primary, "XY", FontRole.Secondary);
        BilingualStringTracker.RegisterComposition(comp);

        TextRunPlan? plan = BilingualRunPlanner.Plan(comp.FullText, primary, secondary);
        Assert.NotNull(plan);
        Assert.Equal(38f, plan!.Runs[1].Offset.Y);
        Assert.Equal(38f + 20f + 4f, plan.TotalSize.Y);
    }

    [Fact]
    public void Planner_AppliesInlineOpticalMidpointAlignmentAcrossMixedFonts()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        // Primary mid = 4 + (24-4)/2 = 14; Secondary mid = 2 + (14-2)/2 = 8 -> secondary shifts +6px vertically
        var primary = new MockFontHandle("ViSmall", 28, 10f, "A ", new FontOpticalMetrics(4f, 24f));
        var secondary = new MockFontHandle("EnSmall", 18, 9f, "(X)", new FontOpticalMetrics(2f, 14f));
        var comp = StructuredTextComposition.CreateCompact("", "A", "X");
        BilingualStringTracker.RegisterComposition(comp);

        TextRunPlan? plan = BilingualRunPlanner.Plan(comp.FullText, primary, secondary);
        Assert.NotNull(plan);
        Assert.Equal(2, plan!.Runs.Count);
        Assert.Equal(0f, plan.Runs[0].Offset.Y);
        Assert.Equal(6f, plan.Runs[1].Offset.Y);
    }

    [Fact]
    public void ResolveSecondaryScale_SupportsSmallMatchPrimaryAndLargeOptically()
    {
        var primary = new MockFontHandle("Primary", 36, 10f, "A", new FontOpticalMetrics(4f, 28f)); // VisualHeight = 24
        var crispSmall = new MockFontHandle("CrispSmall", 24, 8f, "A", new FontOpticalMetrics(3f, 21f)); // VisualHeight = 18 (0.75x -> crisp 1f)
        var tallerSecondary = new MockFontHandle("Taller", 40, 10f, "A", new FontOpticalMetrics(4f, 34f)); // VisualHeight = 30
        var shorterSecondary = new MockFontHandle("Shorter", 28, 9f, "A", new FontOpticalMetrics(3f, 23f)); // VisualHeight = 20

        // Small: crisp SmallFont stays 1f; tall secondary scales down to 0.78x
        Assert.Equal(1f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.Small, primary, crispSmall, isDialogue: true));
        Assert.Equal(0.78f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.Small, primary, primary, isDialogue: true), precision: 3);

        // MatchPrimary: matched stays 1f; taller (30 vs 24 -> 0.80f) downscales; shorter (20 vs 24 -> 1.20f) upscales
        Assert.Equal(1f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.MatchPrimary, primary, primary, isDialogue: true));
        Assert.Equal(0.80f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.MatchPrimary, primary, tallerSecondary, isDialogue: true), precision: 3);
        Assert.Equal(1.20f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.MatchPrimary, primary, shorterSecondary, isDialogue: true), precision: 3);

        // Large: identical height upscales to 1.22x
        Assert.Equal(1.22f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.Large, primary, primary, isDialogue: true), precision: 3);

        // Non-dialogue small surfaces always stay 1f
        Assert.Equal(1f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.Large, primary, primary, isDialogue: false));
        Assert.Equal(1f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.MatchPrimary, primary, tallerSecondary, isDialogue: false));
    }

    [Fact]
    public void Planner_CacheKeyIsolatesSameLengthDifferentScopedTranslations()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();
        BilingualRenderScope.Reset();

        var primary = new MockFontHandle("Primary", 24, 10f, "Stone ()Rocka");
        var secondary = new MockFontHandle("Secondary", 24, 10f, "()Rocka");

        using (BilingualRenderScope.Begin())
        {
            var comp1 = StructuredTextComposition.CreateCompact(string.Empty, "Stone", "Rock");
            BilingualRenderScope.RegisterScopedSubstitution("Stone", comp1);
            TextRunPlan? plan1 = BilingualRunPlanner.Plan("Stone", primary, secondary);
            Assert.NotNull(plan1);
            Assert.Contains(plan1!.Runs, r => r.Text.Contains("Rock"));
        }

        using (BilingualRenderScope.Begin())
        {
            var comp2 = StructuredTextComposition.CreateCompact(string.Empty, "Stone", "Roca");
            BilingualRenderScope.RegisterScopedSubstitution("Stone", comp2);
            TextRunPlan? plan2 = BilingualRunPlanner.Plan("Stone", primary, secondary);
            Assert.NotNull(plan2);
            Assert.Contains(plan2!.Runs, r => r.Text.Contains("Roca"));
            Assert.DoesNotContain(plan2.Runs, r => r.Text.Contains("Rock"));
        }

        BilingualRenderScope.Reset();
    }

    [Fact]
    public void Planner_AppliesCompositionLayoutHints_AndSeparatesCacheKeys()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        var primary = new MockFontHandle("Primary", 36, 10f, "AB", new FontOpticalMetrics(4f, 28f));
        var secondary = new MockFontHandle("Secondary", 36, 10f, "XY", new FontOpticalMetrics(4f, 28f));

        var plain = StructuredTextComposition.CreateTwoLine("AB", FontRole.Primary, "XY", FontRole.Secondary);
        var hinted = new StructuredTextComposition(plain.FullText, plain.Spans)
        {
            DrawOffsetY = -10f,
            ExtraBottomPadding = 12f,
            InterLinePadOverride = 2f,
            SecondaryScaleFactor = 0.80f
        };

        TextRunPlan? plainPlan = BilingualRunPlanner.PlanComposition(plain, primary, secondary, secondaryScale: 1f);
        TextRunPlan? hintedPlan = BilingualRunPlanner.PlanComposition(hinted, primary, secondary, secondaryScale: 1f);

        Assert.NotNull(plainPlan);
        Assert.NotNull(hintedPlan);
        Assert.NotSame(plainPlan, hintedPlan);

        // Plain plan: MaxInkBottom(28) + default InterLineOpticalPad(6) = 34 -> Y offsets 0 and 34
        Assert.Equal(0f, plainPlan!.Runs[0].Offset.Y);
        Assert.Equal(34f, plainPlan.Runs[1].Offset.Y);

        // Hinted plan: MaxInkBottom(28) + InterLinePadOverride(2) = 30 -> line 2 Y = 30;
        // DrawOffsetY(-10) shifts runs to -10 and 20 without adding to TotalSize.Y;
        // SecondaryScaleFactor(0.80) scales secondary run size & height (36 * 0.80 = 28.8);
        // ExtraBottomPadding(12) adds 12 to TotalSize.Y (30 + 28.8 + 12 = 70.8).
        Assert.Equal(-10f, hintedPlan!.Runs[0].Offset.Y);
        Assert.Equal(20f, hintedPlan.Runs[1].Offset.Y);
        Assert.Equal(0.80f, hintedPlan.Runs[1].ScaleMultiplier, precision: 3);
        Assert.Equal(70.8f, hintedPlan.TotalSize.Y, precision: 2);
    }

    [Fact]
    public void FontRenderer_StringBuilderFastPath_SkipsWhenScopeInactive()
    {
        BilingualRenderScope.Reset();
        var sb = new System.Text.StringBuilder("12:00 pm");
        Assert.False(BilingualFontRenderer.TryMeasureString(null!, sb, out _));
        Assert.False(BilingualFontRenderer.TryDrawString(null!, null!, sb, Vector2.Zero, Color.White));
    }

    [Fact]
    public void RunPlanner_ValueCacheKeyDistinguishesHandlesAndLayoutHints()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        var primaryA = new MockFontHandle("PrimaryA", 28, 10f, "AB");
        var primaryB = new MockFontHandle("PrimaryB", 28, 12f, "AB");
        var secondary = new MockFontHandle("Secondary", 28, 10f, "XY");
        var compA = StructuredTextComposition.CreateTwoLine("AB", FontRole.Primary, "XY", FontRole.Secondary);
        var compB = new StructuredTextComposition(compA.FullText, compA.Spans) { DrawOffsetY = -6f };

        TextRunPlan? planA1 = BilingualRunPlanner.PlanComposition(compA, primaryA, secondary, 1f);
        TextRunPlan? planA2 = BilingualRunPlanner.PlanComposition(compA, primaryA, secondary, 1f);
        TextRunPlan? planPrimaryB = BilingualRunPlanner.PlanComposition(compA, primaryB, secondary, 1f);
        TextRunPlan? planHintB = BilingualRunPlanner.PlanComposition(compB, primaryA, secondary, 1f);

        Assert.Same(planA1, planA2);
        Assert.NotSame(planA1, planPrimaryB);
        Assert.NotSame(planA1, planHintB);
        Assert.Equal(20f, planA1!.TotalSize.X);
        Assert.Equal(24f, planPrimaryB!.TotalSize.X);
        Assert.Equal(-6f, planHintB!.Runs[0].Offset.Y);
    }

    [Fact]
    public void BilingualStringTracker_TwoGenerationRolloverPreservesRecentItems()
    {
        BilingualStringTracker.Clear();
        try
        {
            Assert.False(BilingualStringTracker.HasAnyTracked);
            BilingualStringTracker.Register("Warm Item Before Rollover");
            Assert.True(BilingualStringTracker.HasAnyTracked);

            for (int i = 0; i < 520; i++)
                BilingualStringTracker.Register($"Item_{i}");

            // Recent entries in current OR previous generation remain tracked across the rollover boundary
            Assert.True(BilingualStringTracker.IsTracked("Warm Item Before Rollover"));
            Assert.True(BilingualStringTracker.IsTracked("Item_519"));
        }
        finally
        {
            BilingualStringTracker.Clear();
        }
    }

    [Fact]
    public void RunPlanner_VisualHeightExcludesTrailingLineSpacingAirForTallFonts()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        // Simulate tall Kou.ViethoaSV dialogueFont (LineSpacing = 50, true InkBottom = 34)
        var primary = new MockFontHandle("ViDialogue", 50, 12f, "Tinh thể Đất", new FontOpticalMetrics(4f, 34f));
        var secondary = new MockFontHandle("EnDialogue", 44, 10f, "Earth Crystal", new FontOpticalMetrics(4f, 30f));
        var comp = StructuredTextComposition.CreateTwoLine("Tinh thể Đất", FontRole.Primary, "Earth Crystal", FontRole.Secondary);
        var hinted = new StructuredTextComposition(comp.FullText, comp.Spans)
        {
            DrawOffsetY = -14f,
            InterLinePadOverride = 2f,
            SecondaryScaleFactor = 0.80f
        };

        TextRunPlan? plan = BilingualRunPlanner.PlanComposition(hinted, primary, secondary, 1f);
        Assert.NotNull(plan);
        // Line 1 advances by 34 + 2 = 36; TotalSize.Y includes secondary LineSpacing (44 * 0.80 = 35.2) -> > 66f,
        // while VisualHeight stops at secondary InkBottom (36 + 30 * 0.80 = 60f <= 66f)!
        Assert.True(plan!.TotalSize.Y > 66f);
        Assert.Equal(60f, plan.VisualHeight, precision: 2);
        Assert.True(plan.VisualHeight <= 66f);
    }

    [Fact]
    public void Planner_AppliesPrimaryScaleFactor_AndSecondaryScaleWhenFallingBackToPrimaryHandle()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        var primary = new MockFontHandle("Primary", 40, 10f, "ABXY()", new FontOpticalMetrics(4f, 32f));
        var comp = StructuredTextComposition.CreateTwoLine("AB", FontRole.Primary, "XY", FontRole.Secondary);
        var scaled = new StructuredTextComposition(comp.FullText, comp.Spans)
        {
            PrimaryScaleFactor = 0.80f,
            SecondaryScaleFactor = 0.70f,
            InterLinePadOverride = 0f
        };

        TextRunPlan? plan = BilingualRunPlanner.PlanComposition(scaled, primary, secondaryHandle: null, secondaryScale: 1f);
        Assert.NotNull(plan);
        Assert.Equal(2, plan!.Runs.Count);
        Assert.Equal(0.80f, plan.Runs[0].ScaleMultiplier, precision: 3);
        Assert.Equal(0.70f, plan.Runs[1].ScaleMultiplier, precision: 3);
        Assert.Equal(16f, plan.TotalSize.X, precision: 2); // 2 * 10 * 0.80 = 16

        // Different PrimaryScaleFactor produces a distinct cached plan
        var scaledOther = new StructuredTextComposition(comp.FullText, comp.Spans)
        {
            PrimaryScaleFactor = 0.90f,
            SecondaryScaleFactor = 0.70f,
            InterLinePadOverride = 0f
        };
        TextRunPlan? otherPlan = BilingualRunPlanner.PlanComposition(scaledOther, primary, secondaryHandle: null, secondaryScale: 1f);
        Assert.NotNull(otherPlan);
        Assert.NotSame(plan, otherPlan);
        Assert.Equal(0.90f, otherPlan!.Runs[0].ScaleMultiplier, precision: 3);
    }

    [Fact]
    public void Planner_PlacesRubyAnnotationsCenteredBelowBase_ReservesHeightAndFastPathsPlainText()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        var primaryDialogue = new MockFontHandle("PrimaryDlg", 44, 12f, "A Dừa.", new FontOpticalMetrics(4f, 32f));
        var primarySmall = new MockFontHandle("PrimarySmall", 24, 8f, "Dừa", new FontOpticalMetrics(2f, 18f));
        var secondarySmall = new MockFontHandle("SecondarySmall", 24, 9f, "Coconut", new FontOpticalMetrics(2f, 19f));
        var secondaryDialogue = new MockFontHandle("SecondaryDlg", 44, 11f, "Coconut", new FontOpticalMetrics(4f, 31f));

        // Fast-path returns null when composition == null and primary supports every glyph, even if secondaryHandle != null
        Assert.Null(BilingualRunPlanner.Plan("Dừa.", primaryDialogue, secondaryDialogue));

        // Ruby wider than base: "Dừa" (3*12=36) vs "Coconut" (7*9=63) -> slotW=63, base shifted +14, ruby at slot start
        string baseText = "A Dừa.";
        int baseStart = "A ".Length;
        var rubyComp = new StructuredTextComposition(baseText, new[] { new RoleSpan(0, baseText.Length, FontRole.Primary) })
        {
            RubyAnnotations = new[] { new RubyAnnotation(baseStart, "Dừa".Length, "Coconut", FontRole.Secondary) }
        };

        TextRunPlan? plan = BilingualRunPlanner.PlanComposition(
            rubyComp,
            primaryDialogue,
            secondaryDialogue,
            secondaryScale: 1f,
            rubyPrimaryHandle: primarySmall,
            rubySecondaryHandle: secondarySmall);

        Assert.NotNull(plan);
        Assert.Contains(plan!.Runs, r => r.Text == "Coconut" && ReferenceEquals(r.Handle, secondarySmall));
        FontTextRun? baseItemRun = plan.Runs.FirstOrDefault(r => r.Text == "Dừa");
        FontTextRun? rubyRun = plan.Runs.FirstOrDefault(r => r.Text == "Coconut");
        FontTextRun? punctRun = plan.Runs.FirstOrDefault(r => r.Text == ".");
        Assert.NotNull(baseItemRun);
        Assert.NotNull(rubyRun);
        Assert.NotNull(punctRun);

        // "A " = 24px -> slot starts at 24px; base center shift = round((63-36)/2) = 14 -> base at 38px, "." after slot at 24+63 = 87px
        Assert.Equal(38f, baseItemRun!.Offset.X, precision: 1);
        Assert.Equal(24f, rubyRun!.Offset.X, precision: 1);
        Assert.Equal(87f, punctRun!.Offset.X, precision: 1);

        // Ruby sits at ceiling(maxInkBottom(32) + 2) = 34f; height reserves >= 34 + 24 = 58f (> 44f base line height)
        Assert.Equal(34f, rubyRun.Offset.Y, precision: 1);
        Assert.True(plan.TotalSize.Y >= 58f);

        // Distinct ruby handles produce distinct cached plans
        var altRubySmall = new MockFontHandle("AltSecSmall", 28, 10f, "Coconut", new FontOpticalMetrics(2f, 20f));
        TextRunPlan? altPlan = BilingualRunPlanner.PlanComposition(
            rubyComp,
            primaryDialogue,
            secondaryDialogue,
            secondaryScale: 1f,
            rubyPrimaryHandle: primarySmall,
            rubySecondaryHandle: altRubySmall);
        Assert.NotSame(plan, altPlan);
    }

    [Fact]
    public void FontManager_GenerationIncrementsOnInvalidate()
    {
        using var catalog = new BilingualItems.Core.Sources.SourceCatalog(null, string.Empty);
        var manager = new BilingualItems.Core.Fonts.BilingualFontManager(
            catalog,
            () => null,
            BilingualItems.Core.Sources.SourceId.VanillaEnglish);
        int g0 = manager.Generation;
        manager.Invalidate();
        int g1 = manager.FlushAndGetGeneration();
        Assert.Equal(g0 + 1, g1);
    }
}
