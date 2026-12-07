using BilingualItems.Core.Fonts;
using BilingualItems.Patches;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace BilingualItems.Tests.Fonts;

[Collection(BilingualStaticStateCollection.Name)]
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
    public void NestedScopes_RestoreOuterSubstitutionAndClearPooledEntries()
    {
        BilingualRenderScope.Reset();
        var outer = StructuredTextComposition.CreateCompact("", "Carp", "Cá chép");
        var inner = StructuredTextComposition.CreateCompact("", "Carp", "Karpfen");
        using (BilingualRenderScope.Begin())
        {
            BilingualRenderScope.RegisterScopedSubstitution("Carp", outer);
            using (BilingualRenderScope.Begin())
            {
                BilingualRenderScope.RegisterScopedSubstitution("Carp", inner);
                Assert.True(BilingualRenderScope.TryGetScopedSubstitution("Carp", out var found));
                Assert.Same(inner, found);
            }
            Assert.True(BilingualRenderScope.TryGetScopedSubstitution("Carp", out var restored));
            Assert.Same(outer, restored);
            BilingualRenderScope.Reset();
        }
        Assert.Equal(0, BilingualRenderScope.CurrentDepth);
        using (BilingualRenderScope.Begin())
        {
            BilingualRenderScope.RegisterScopedSubstitution("Another", inner);
            Assert.False(BilingualRenderScope.TryGetScopedSubstitution("Carp", out _));
        }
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

        // True Ruby Overhang: "A " (24) + "Dừa" (36) + "." (12) stay continuous without artificial gaps;
        // "Coconut" (63) centers under [24, 60] (center 42 -> 42 - 31.5 = 10.5 -> rounded 10f) and overhangs smoothly under "A ".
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

        Assert.Equal(24f, baseItemRun!.Offset.X, precision: 1);
        Assert.Equal(60f, punctRun!.Offset.X, precision: 1);
        Assert.Equal(10f, rubyRun!.Offset.X, precision: 1);

        // Right-edge clamping when RubyMaxLineWidth = 72f and base is at the right end
        var rightClampedComp = new StructuredTextComposition(baseText, new[] { new RoleSpan(0, baseText.Length, FontRole.Primary) })
        {
            RubyAnnotations = new[] { new RubyAnnotation(baseStart, "Dừa".Length, "Coconut", FontRole.Secondary) },
            RubyMaxLineWidth = 72f
        };
        TextRunPlan? rightPlan = BilingualRunPlanner.PlanComposition(
            rightClampedComp,
            primaryDialogue,
            secondaryDialogue,
            secondaryScale: 1f,
            rubyPrimaryHandle: primarySmall,
            rubySecondaryHandle: secondarySmall);
        FontTextRun? clampedRuby = rightPlan!.Runs.FirstOrDefault(r => r.Text == "Coconut");
        Assert.NotNull(clampedRuby);
        Assert.True(clampedRuby!.Offset.X + clampedRuby.Size.X <= 72f + 0.1f);

        // Ruby sits at ceiling(maxInkBottom(32) + 2) = 34f; height reserves >= 34 + 24 = 58f (> 44f base line height)
        Assert.Equal(34f, rubyRun.Offset.Y, precision: 1);
        Assert.True(plan.TotalSize.Y >= 58f);

        // Adjacent rubies on the same line nudge apart to maintain >= 8px horizontal gap without splitting the base sentence
        string twoItems = "Dừa và Khế.";
        var twoRubyComp = new StructuredTextComposition(twoItems, new[] { new RoleSpan(0, twoItems.Length, FontRole.Primary) })
        {
            RubyAnnotations = new[]
            {
                new RubyAnnotation(0, 3, "Coconut", FontRole.Secondary),
                new RubyAnnotation(7, 3, "Starfruit", FontRole.Secondary)
            }
        };
        TextRunPlan? twoPlan = BilingualRunPlanner.PlanComposition(
            twoRubyComp,
            new MockFontHandle("PrimaryDlg2", 44, 12f, "Dừa và Khế.", new FontOpticalMetrics(4f, 32f)),
            secondaryDialogue,
            secondaryScale: 1f,
            rubyPrimaryHandle: primarySmall,
            rubySecondaryHandle: new MockFontHandle("SecSmall2", 24, 9f, "CoconutStarfruit", new FontOpticalMetrics(2f, 19f)));
        FontTextRun? r1 = twoPlan!.Runs.FirstOrDefault(r => r.Text == "Coconut");
        FontTextRun? r2 = twoPlan.Runs.FirstOrDefault(r => r.Text == "Starfruit");
        Assert.NotNull(r1);
        Assert.NotNull(r2);
        Assert.True(r2!.Offset.X >= r1!.Offset.X + r1.Size.X + 7.9f);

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
    public void Planner_RubyFollowsSecondaryFontSize_FallsBackToPrimaryForMissingGlyph_AndRespectsAlignmentShift()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        // 1. Primary ruby gloss missing Ukrainian 'і' in SmallFont falls back to primaryDialogue (Game1.dialogueFont) instead of '?'
        var baseSecondary = new MockFontHandle("SecDlg", 44, 12f, "Wire.", new FontOpticalMetrics(4f, 32f));
        var primarySmallMissingI = new MockFontHandle("PrimSmall", 24, 8f, "Дрт?", new FontOpticalMetrics(2f, 18f));
        var primaryDlgFull = new MockFontHandle("PrimDlg", 44, 11f, "Дріт.", new FontOpticalMetrics(4f, 32f));
        var fallbackComp = new StructuredTextComposition("Wire.", new[] { new RoleSpan(0, 5, FontRole.Secondary) })
        {
            RubyAnnotations = new[] { new RubyAnnotation(0, 4, "Дріт", FontRole.Primary) },
            UseExplicitDialogueSecondary = true
        };

        TextRunPlan? fbPlan = BilingualRunPlanner.PlanComposition(
            fallbackComp,
            primaryDlgFull,
            baseSecondary,
            secondaryScale: 1f,
            rubyPrimaryHandle: primarySmallMissingI,
            rubySecondaryHandle: baseSecondary,
            rubySizeMode: SecondaryFontSizeMode.Small);
        Assert.NotNull(fbPlan);
        Assert.DoesNotContain(fbPlan!.Runs, r => r.Offset.Y > 20f && r.Text.Contains('?'));
        Assert.Contains(fbPlan.Runs, r => r.Offset.Y > 20f && r.Text.Contains('і') && ReferenceEquals(r.Handle, primaryDlgFull));

        // MatchPrimary mode keeps dialogue-sized ruby at ~1.0x
        TextRunPlan? matchPlan = BilingualRunPlanner.PlanComposition(
            fallbackComp,
            primaryDlgFull,
            baseSecondary,
            secondaryScale: 1f,
            rubyPrimaryHandle: primaryDlgFull,
            rubySecondaryHandle: baseSecondary,
            rubySizeMode: SecondaryFontSizeMode.MatchPrimary);
        FontTextRun? matchRuby = matchPlan!.Runs.FirstOrDefault(r => r.Offset.Y > 20f);
        Assert.NotNull(matchRuby);
        Assert.Equal(1f, matchRuby!.ScaleMultiplier, precision: 2);

        // 2. Vertical ink bottom accounts for r.Offset.Y added by ApplyInlineOpticalAlignment
        var mixedPrim = new MockFontHandle("MixedP", 44, 10f, "A B", new FontOpticalMetrics(4f, 32f)); // mid=18, ink=32
        var tallLowSec = new MockFontHandle("TallLowS", 20, 10f, "B", new FontOpticalMetrics(2f, 20f)); // mid=11 -> shifted +7 -> ink becomes 7+20=27; or bigger shift
        // Better: small mid = 6 vs big mid = 18 -> shifts +8 (MaxInlineShift); InkBottom 28 + 8 = 36 > Primary InkBottom 32!
        var shiftedSec = new MockFontHandle("ShiftedS", 30, 10f, "X", new FontOpticalMetrics(0f, 30f)); // VisualH=30 -> Wait: capTop=-2 or capTop=2, inkBottom=30 -> mid=16 -> +2
        // Let primary mid = 2 + 24/2 = 14 (cap=2, ink=26), shiftedSec cap=0, ink=28, mid=14? No: want shiftedSec mid < primary mid while shiftedSec.ink + shift > primary.ink!
        // Set primary cap=10, ink=26 (VH=16, mid=18). Set shiftedSec cap=0, ink=24 (VH=24, mid=12) -> shift = +6 -> 24 + 6 = 30 > 26!
        var highMidPrim = new MockFontHandle("HighPrim", 36, 10f, "AX", new FontOpticalMetrics(10f, 26f));
        var lowMidSec = new MockFontHandle("LowSec", 36, 10f, "X", new FontOpticalMetrics(0f, 24f));
        var shiftRuby = new MockFontHandle("ShiftR", 24, 8f, "G", new FontOpticalMetrics(2f, 18f));
        var mixedComp = new StructuredTextComposition("A X", new RoleSpan[] { new(0, 2, FontRole.Primary), new(2, 1, FontRole.Secondary) })
        {
            RubyAnnotations = new[] { new RubyAnnotation(0, 1, "G", FontRole.Secondary) }
        };
        TextRunPlan? shiftPlan = BilingualRunPlanner.PlanComposition(
            mixedComp,
            highMidPrim,
            lowMidSec,
            secondaryScale: 1f,
            rubyPrimaryHandle: highMidPrim,
            rubySecondaryHandle: shiftRuby,
            rubySizeMode: SecondaryFontSizeMode.Small);
        FontTextRun? placedRuby = shiftPlan!.Runs.FirstOrDefault(r => r.Text == "G");
        Assert.NotNull(placedRuby);
        Assert.True(placedRuby!.Offset.Y >= 32f); // ceil(30 + 2) = 32f
    }

    [Fact]
    public void Composition_And_KoreanSmallFontLineSpacing_HandleNfdAndAbsolute44()
    {
        // NFD decomposed primary & secondary normalize BEFORE RoleSpan calculation
        StructuredTextComposition twoLine = StructuredTextComposition.CreateTwoLine("a\u0301", FontRole.Primary, "X", FontRole.Secondary);
        Assert.Equal("\u00E1\nX", twoLine.FullText);
        Assert.Equal(FontRole.Primary, twoLine.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, twoLine.GetRoleAt(2));

        StructuredTextComposition compact = StructuredTextComposition.CreateCompact("", "a\u0301", "X");
        Assert.Equal("\u00E1 (X)", compact.FullText);
        Assert.Equal(FontRole.Primary, compact.GetRoleAt(1));
        Assert.Equal(FontRole.Secondary, compact.GetRoleAt(2));

        // RawContentProvider returns absolute vanilla LineSpacing (44 for Korean SmallFont, 32 for Turkish, 28 for English)
        string tempContent = Path.Combine(Path.GetTempPath(), "BilingualItems_FontMetaTest_" + Guid.NewGuid().ToString("N"));
        string fontsDir = Path.Combine(tempContent, "Fonts");
        Directory.CreateDirectory(fontsDir);
        try
        {
            File.WriteAllBytes(Path.Combine(fontsDir, "SmallFont.xnb"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(fontsDir, "SmallFont.ko-KR.xnb"), Array.Empty<byte>());
            File.WriteAllBytes(Path.Combine(fontsDir, "SmallFont.tr-TR.xnb"), Array.Empty<byte>());

            using var raw = new BilingualItems.Core.Sources.RawContentProvider(() => null, tempContent);
            Assert.True(raw.TryGetVanillaFontAsset("ko", BilingualItems.Core.Sources.FontRoleKind.SmallFont, out var koDesc));
            Assert.Equal(44, koDesc!.LineSpacingOverride);

            Assert.True(raw.TryGetVanillaFontAsset("tr", BilingualItems.Core.Sources.FontRoleKind.SmallFont, out var trDesc));
            Assert.Equal(32, trDesc!.LineSpacingOverride);

            Assert.True(raw.TryGetVanillaFontAsset("en", BilingualItems.Core.Sources.FontRoleKind.SmallFont, out var enDesc));
            Assert.Equal(28, enDesc!.LineSpacingOverride);
        }
        finally
        {
            if (Directory.Exists(tempContent))
                Directory.Delete(tempContent, recursive: true);
        }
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

    [Fact]
    public void Planner_UseTightOpticalStack_ReportsVisualTopAndEliminatesDeadCapTopGap()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        // CapTop = 8f, InkBottom = 36f -> real glyph ink = 28px; without tight stack advanceY = 44 (CapTop of line 2 at 52);
        // with UseTightOpticalStack=true and InterLinePadOverride=2: desired = ceil(36 - 8 + 2) = 30px -> line 2 ink [38, 66], real ink = 66 - 8 = 58px.
        var font = new MockFontHandle("TallUi", 44, 12f, "ABXY", new FontOpticalMetrics(8f, 36f));
        var baseComp = StructuredTextComposition.CreateTwoLine("AB", FontRole.Primary, "XY", FontRole.Secondary);
        var tightComp = new StructuredTextComposition(baseComp.FullText, baseComp.Spans)
        {
            InterLinePadOverride = 2f,
            UseTightOpticalStack = true
        };

        TextRunPlan? tightPlan = BilingualRunPlanner.PlanComposition(tightComp, font, font, secondaryScale: 1f);
        Assert.NotNull(tightPlan);
        Assert.Equal(8f, tightPlan!.VisualTop, precision: 2);
        Assert.Equal(30f, tightPlan.Runs[1].Offset.Y, precision: 2);
        Assert.Equal(66f, tightPlan.VisualHeight, precision: 2);
        Assert.Equal(58f, tightPlan.VisualHeight - tightPlan.VisualTop, precision: 2);
    }

    [Fact]
    public void Renderer_ResolveSecondaryScale_HonorsSmallSurfaceOptInForSmallMatchPrimaryAndLarge()
    {
        var smallPrim = new MockFontHandle("SmallP", 28, 9f, "Wood", new FontOpticalMetrics(3f, 21f)); // VH = 18
        var secSmall = new MockFontHandle("SecSmall", 28, 9f, "Gỗ", new FontOpticalMetrics(3f, 21f)); // VH = 18
        var secDialogue = new MockFontHandle("SecDlg", 44, 12f, "Gỗ", new FontOpticalMetrics(4f, 32f)); // VH = 28

        Assert.Equal(0.78f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.Small, smallPrim, secSmall, isDialogue: true), precision: 2);
        Assert.Equal(1.00f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.MatchPrimary, smallPrim, secSmall, isDialogue: true), precision: 2);
        Assert.Equal(0.784f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.Large, smallPrim, secDialogue, isDialogue: true), precision: 2); // 18 * 1.22 / 28 ≈ 0.784
    }

    [Fact]
    public void Planner_SwapRoleProminence_KeepsLanguageHandlesAnchoredWhileSwappingProminentAndSubordinateScale()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        var primaryDlg = new MockFontHandle("ViDlg", 44, 12f, "A Củ cải(Bất kỳ)", new FontOpticalMetrics(4f, 32f));
        var primarySmall = new MockFontHandle("ViSmall", 24, 8f, "Củ cải()", new FontOpticalMetrics(2f, 18f));
        var secondaryDlg = new MockFontHandle("EnDlg", 36, 10f, "Parsnip", new FontOpticalMetrics(4f, 28f));

        // Swapped two-line: Line 1 = Secondary (Prominent, MatchPrimary ~ 32/28? wait: VH 28 vs 32 -> 1.14),
        // Line 2 = Primary (Subordinate, uses ViSmall at Small tier, keeping Vietnamese font handle!).
        StructuredTextComposition twoLine = StructuredTextComposition.CreateTwoLine("Parsnip", FontRole.Secondary, "Củ cải", FontRole.Primary);
        Assert.True(twoLine.SwapRoleProminence);
        Assert.Equal(FontRole.Secondary, twoLine.GetRoleAt(0));
        Assert.False(twoLine.GetSpanAt(0).IsSubordinate);
        Assert.Equal(FontRole.Primary, twoLine.GetRoleAt("Parsnip\n".Length));
        Assert.True(twoLine.GetSpanAt("Parsnip\n".Length).IsSubordinate);

        TextRunPlan? plan = BilingualRunPlanner.PlanComposition(
            twoLine,
            primaryDlg,
            secondaryDlg,
            secondaryScale: 1.14f,
            primarySubordinateHandle: primarySmall,
            primarySubordinateScale: 1.0f);

        Assert.NotNull(plan);
        Assert.Equal(2, plan!.Runs.Count);
        Assert.Same(secondaryDlg, plan.Runs[0].Handle);
        Assert.Equal(1.14f, plan.Runs[0].ScaleMultiplier, precision: 2);
        Assert.Same(primarySmall, plan.Runs[1].Handle);
        Assert.Equal(1.0f, plan.Runs[1].ScaleMultiplier, precision: 2);

        // Prose span (IsSubordinate = false) keeps primaryDlg at 1.0f even when SwapRoleProminence = true!
        StructuredTextComposition compact = StructuredTextComposition.CreateCompact("Need: ", "Củ cải", "Parsnip", secondaryFirst: true);
        Assert.Equal("Need: Parsnip (Củ cải)", compact.FullText);
        Assert.True(compact.SwapRoleProminence);
        Assert.True(compact.IsInlineSubordinate);
        Assert.Equal((FontRole.Primary, false), compact.GetSpanAt(0));
        Assert.Equal((FontRole.Secondary, false), compact.GetSpanAt("Need: ".Length));
        Assert.Equal((FontRole.Primary, true), compact.GetSpanAt("Need: Parsnip ".Length));
    }

    [Fact]
    public void Renderer_OpticalBodyHeight_NormalizesSmallFontAndCrossScriptHeights()
    {
        // Simulate Viethoa SmallFont (VisualHeight=20 due to Á..g, true body=12.9) vs Vanilla SmallFont (body=15.5)
        var viSmall = new MockFontHandle("ViSmall", 26, 8f, "Gỗ", new FontOpticalMetrics(2f, 22f, 12.9f));
        var enSmall = new MockFontHandle("EnSmall", 28, 9f, "(Wood)", new FontOpticalMetrics(3f, 19f, 15.5f));

        // On SmallFont surfaces, MatchPrimary/Large normalizes English down (~0.83x) so (Wood) doesn't tower over Gỗ!
        float matchScale = BilingualFontRenderer.ResolveSmallSurfaceOpticalScale(SecondaryFontSizeMode.MatchPrimary, viSmall, enSmall);
        float largeScale = BilingualFontRenderer.ResolveSmallSurfaceOpticalScale(SecondaryFontSizeMode.Large, viSmall, enSmall);
        float smallScale = BilingualFontRenderer.ResolveSmallSurfaceOpticalScale(SecondaryFontSizeMode.Small, viSmall, enSmall);

        Assert.Equal(12.9f / 15.5f, matchScale, precision: 2);
        Assert.Equal(matchScale, largeScale, precision: 3);
        Assert.True(smallScale < matchScale);

        // Simulate DialogueFont: Viethoa (VisualHeight=33 due to Á..g, true body=21.0) vs Vanilla (VisualHeight=26, true body=20.5)
        var viDlg = new MockFontHandle("ViDlg", 43, 11f, "Củ cải", new FontOpticalMetrics(9f, 42f, 21.0f));
        var enDlg = new MockFontHandle("EnDlg", 44, 11f, "Parsnip", new FontOpticalMetrics(4f, 30f, 20.5f));

        // MatchPrimary stays 1.0f instead of falsely inflating English by 33/26 = 1.27x!
        Assert.Equal(1.0f, BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.MatchPrimary, viDlg, enDlg, isDialogue: true), precision: 3);
    }

    [Fact]
    public void Renderer_HudSmallSurfaceAndInlineSubordinate_NoSizeInversion()
    {
        var smallPrimary = new MockFontHandle("ViSmall", 28, 8f, "Củ cải vàng", new FontOpticalMetrics(2f, 22f, 12.9f));
        var dlgFallback = new MockFontHandle("JaDlg", 44, 14f, "パースニップ", new FontOpticalMetrics(4f, 34f, 25.0f));

        // Even if falling back to DialogueFont on a SmallFont surface (e.g. HUDMessage),
        // MatchPrimary must scale down to match SmallFont's 12.9px body height (~0.516x), NOT clamp at 0.72f!
        float matchScale = BilingualFontRenderer.ResolveSmallSurfaceOpticalScale(
            SecondaryFontSizeMode.MatchPrimary, smallPrimary, dlgFallback, allowLarge: true);
        Assert.Equal(12.9f / 25.0f, matchScale, precision: 2);

        float largeScale = BilingualFontRenderer.ResolveSmallSurfaceOpticalScale(
            SecondaryFontSizeMode.Large, smallPrimary, smallPrimary, allowLarge: true);
        Assert.Equal(1.18f, largeScale, precision: 2);

        // Shrunk compact crafting ingredient must preserve IsInlineSubordinate = true!
        StructuredTextComposition? shrunk = CraftingRecipePatch.BuildClampedCompactComposition(
            "Iridium Ore",
            "Quặng Iridium",
            maxWidth: 180f,
            c => new Microsoft.Xna.Framework.Vector2(c.FullText.Length * 9f * c.PrimaryScaleFactor, 24f),
            hideDuplicates: true,
            secondaryFirst: false);
        Assert.NotNull(shrunk);
        Assert.True(shrunk!.IsInlineSubordinate);
    }

    [Fact]
    public void Planner_And_OpticalScale_ThaiItemNamesPairedWithVietnameseAndEnglish_PreserveHierarchyAndBounds()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        const string thaiChars = "กขคงจชซดตทนบปผพฟมยรลวสอหไทแเโใ\u0E31\u0E32\u0E33\u0E34\u0E35\u0E36\u0E37\u0E38\u0E39\u0E47\u0E48\u0E49\u0E4A\u0E4B\u0E4C ";
        const string viChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyzÀÁÂÃÈÉÊÌÍÒÓÔÕÙÚÝàáâãèéêìíòóôõùúýĂăĐđĨĩŨũƠơƯưẠạẢảẤấẦầẨẩẪẫẬậẮắẰằẲẳẴẵẶặẸẹẺẻẼẽẾếỀềỂểỄễỆệỈỉỊịỌọỎỏỐốỒồỔổỖỗỘộỚớỜờỞởỠỡỢợỤụỦủỨứỪừỬửỮữỰựỲỳỴỵỶỷỸỹ -()";

        var thDlg = new MockFontHandle("ThaiDlg", 48, 11f, thaiChars + "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz ()", new FontOpticalMetrics(13f, 38f, 20.4f));
        var viDlg = new MockFontHandle("ViDlg", 43, 11f, viChars, new FontOpticalMetrics(9f, 42f, 21.0f));
        var viSmall = new MockFontHandle("ViSmall", 26, 8f, viChars, new FontOpticalMetrics(2f, 22f, 12.9f));
        var enDlg = new MockFontHandle("EnDlg", 44, 11f, "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz ()", new FontOpticalMetrics(4f, 30f, 20.5f));
        var enSmall = new MockFontHandle("EnSmall", 28, 9f, "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz ()", new FontOpticalMetrics(3f, 19f, 15.5f));

        // 1. Thai primary + Vietnamese/English secondary optical hierarchy on Dialogue & Small surfaces
        float dlgThViSmall = BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.Small, thDlg, viDlg, isDialogue: true);
        float dlgThViMatch = BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.MatchPrimary, thDlg, viDlg, isDialogue: true);
        float dlgThViLarge = BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.Large, thDlg, viDlg, isDialogue: true);
        Assert.True(dlgThViSmall < dlgThViMatch && dlgThViMatch < dlgThViLarge);
        Assert.Equal(1.0f, dlgThViMatch, precision: 2);

        float smViThSmall = BilingualFontRenderer.ResolveSmallSurfaceOpticalScale(SecondaryFontSizeMode.Small, viSmall, thDlg, allowLarge: true);
        float smViThMatch = BilingualFontRenderer.ResolveSmallSurfaceOpticalScale(SecondaryFontSizeMode.MatchPrimary, viSmall, thDlg, allowLarge: true);
        float smViThLarge = BilingualFontRenderer.ResolveSmallSurfaceOpticalScale(SecondaryFontSizeMode.Large, viSmall, thDlg, allowLarge: true);
        Assert.True(smViThSmall < smViThMatch && smViThMatch < smViThLarge);
        Assert.Equal(12.9f / 20.4f, smViThMatch, precision: 2);

        // 2. PlanComposition with Thai primary ("กุ้งมังกร", "น้ำผึ้งป่า") + Vietnamese/English secondary:
        // verify zero '?' glyph fallback, non-overlapping line offsets, and bottom breathing/visual bounds.
        var thPrimViSec = StructuredTextComposition.CreateTwoLine("กุ้งมังกร", FontRole.Primary, "Tôm hùm", FontRole.Secondary);
        TextRunPlan? plan1 = BilingualRunPlanner.PlanComposition(thPrimViSec, thDlg, viDlg, dlgThViMatch);
        Assert.NotNull(plan1);
        Assert.Equal(2, plan1!.Runs.Count);
        Assert.Same(thDlg, plan1.Runs[0].Handle);
        Assert.Same(viDlg, plan1.Runs[1].Handle);
        Assert.DoesNotContain(plan1.Runs, r => r.Text.Contains('?'));
        Assert.True(plan1.Runs[1].Offset.Y >= thDlg.OpticalMetrics.InkBottom);
        Assert.True(plan1.TotalSize.Y >= plan1.VisualHeight);

        // 3. Vietnamese primary + Thai secondary (both normal and SecondaryFirst swapped prominence)
        float dlgViThMatch = BilingualFontRenderer.ResolveSecondaryScale(SecondaryFontSizeMode.MatchPrimary, viDlg, thDlg, isDialogue: true);
        var viPrimThSec = StructuredTextComposition.CreateTwoLine("Mật ong rừng", FontRole.Primary, "น้ำผึ้งป่า", FontRole.Secondary);
        TextRunPlan? plan2 = BilingualRunPlanner.PlanComposition(viPrimThSec, viDlg, thDlg, dlgViThMatch);
        Assert.NotNull(plan2);
        Assert.Same(viDlg, plan2!.Runs[0].Handle);
        Assert.Same(thDlg, plan2.Runs[1].Handle);
        Assert.Equal("น้ำผึ้งป่า", plan2.Runs[1].Text);
        Assert.True(plan2.TotalSize.Y >= plan2.VisualHeight);

        // 4. Bounded container clipping margin check (e.g. CarpenterMenu 68px row height with Thai+English compact stack)
        var carpenterStack = StructuredTextComposition.CreateTwoLine("พาร์สนิป", FontRole.Secondary, "Parsnip", FontRole.Primary);
        var bounded = new StructuredTextComposition(carpenterStack.FullText, carpenterStack.Spans)
        {
            PrimaryScaleFactor = 0.78f,
            SecondaryScaleFactor = 0.78f,
            InterLinePadOverride = 2f,
            UseTightOpticalStack = true,
            DrawOffsetY = -8f,
            ShadowReserveY = 3f
        };
        TextRunPlan? boundedPlan = BilingualRunPlanner.PlanComposition(
            bounded,
            enSmall,
            thDlg,
            smViThMatch,
            primarySubordinateHandle: enSmall,
            primarySubordinateScale: 0.75f);
        Assert.NotNull(boundedPlan);
        Assert.True(boundedPlan!.ShiftedVisualBottom - boundedPlan.ShiftedVisualTop <= 68f,
            $"Expected stacked Thai/English row height <= 68px, got {boundedPlan.ShiftedVisualBottom - boundedPlan.ShiftedVisualTop:F2}");

        // 5. Tight optical stacking on Thai BMFont (both Thai-only without Latin and real Thai.fnt)
        // must never collide line 1 below-vowels (\u0E38 at y=44) with line 2 above-tone marks (\u0E49 at y=2..4).
        string tempDir = Path.Combine(Path.GetTempPath(), "bi_thai_tight_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllBytes(Path.Combine(tempDir, "thai_0.png"), new byte[] { 137, 80, 78, 71 });
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(@"info face=""ThaiOnly"" size=48");
            sb.AppendLine(@"common lineHeight=48 base=35 scaleW=512 scaleH=512 pages=1");
            sb.AppendLine(@"page id=0 file=""thai_0""");
            char[] baseChars = "กงจตทนบปผพฟมยรลวสอา".ToCharArray();
            char[] combining = { '\u0E31', '\u0E33', '\u0E34', '\u0E36', '\u0E38', '\u0E48', '\u0E49' };
            sb.AppendLine($"chars count={baseChars.Length + combining.Length + 1}");
            sb.AppendLine(@"char id=32 x=0 y=0 width=1 height=1 xoffset=0 yoffset=0 xadvance=10 page=0 chnl=15");
            foreach (char ch in baseChars)
                sb.AppendLine($@"char id={(int)ch} x=0 y=0 width=15 height=18 xoffset=2 yoffset=18 xadvance=19 page=0 chnl=15");
            foreach (char ch in combining)
            {
                int yOff = ch == '\u0E38' ? 37 : 4;
                sb.AppendLine($@"char id={(int)ch} x=0 y=0 width=10 height=7 xoffset=-10 yoffset={yOff} xadvance=0 page=0 chnl=15");
            }
            string fntPath = Path.Combine(tempDir, "thai_only.fnt");
            File.WriteAllText(fntPath, sb.ToString());

            using var thaiOnly = BmFontDiskHandle.LoadFromFile(fntPath, tempDir);
            var tightThaiComp = StructuredTextComposition.CreateTwoLine("กุ้งมังกร", FontRole.Primary, "น้ำผึ้งป่า", FontRole.Secondary);
            var tightThaiHinted = new StructuredTextComposition(tightThaiComp.FullText, tightThaiComp.Spans)
            {
                UseTightOpticalStack = true,
                InterLinePadOverride = 2f
            };
            TextRunPlan? tightThaiPlan = BilingualRunPlanner.PlanComposition(tightThaiHinted, thaiOnly, thaiOnly, 1f);
            Assert.NotNull(tightThaiPlan);
            Assert.Equal(2, tightThaiPlan!.Runs.Count);
            Assert.DoesNotContain(tightThaiPlan.Runs, r => r.Text.Contains('?'));
            float line1BelowVowelBottom = tightThaiPlan.Runs[0].Offset.Y + 44f;
            float line2AboveToneTop = tightThaiPlan.Runs[1].Offset.Y + 4f;
            Assert.True(line2AboveToneTop >= line1BelowVowelBottom,
                $"Thai-only tight stack overlap: line1 below-vowel bottom {line1BelowVowelBottom:F1} > line2 above-tone top {line2AboveToneTop:F1}");

            string realThaiFnt = @"E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Mods\Stardew Valley - THAI\assets\Content\Fonts\Thai.fnt";
            string realThaiRoot = @"E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Mods\Stardew Valley - THAI\assets\Content";
            if (File.Exists(realThaiFnt))
            {
                using var realThai = BmFontDiskHandle.LoadFromFile(realThaiFnt, realThaiRoot);
                TextRunPlan? realTightPlan = BilingualRunPlanner.PlanComposition(tightThaiHinted, realThai, realThai, 1f);
                Assert.NotNull(realTightPlan);
                float realLine1Bottom = realTightPlan!.Runs[0].Offset.Y + 44f;
                float realLine2Top = realTightPlan.Runs[1].Offset.Y + 2f;
                Assert.True(realLine2Top >= realLine1Bottom,
                    $"Real Thai.fnt tight stack overlap: line1 bottom {realLine1Bottom:F1} > line2 top {realLine2Top:F1}");
            }
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Planner_RubyPrinciples_ThreeDistinctSizes_EdgeClamp_LocalCollisionScale_AndUntouchedBaseSentence()
    {
        BilingualRunPlanner.ClearCache();
        BilingualStringTracker.Clear();

        var primDlg = new MockFontHandle(
            "PrimDlg",
            44,
            10f,
            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 .,!",
            new FontOpticalMetrics(4f, 32f, 20f, 28f));
        var secDlg = new MockFontHandle(
            "SecDlg",
            44,
            10f,
            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 .,!-",
            new FontOpticalMetrics(4f, 32f, 20f, 28f));
        var secSmall = new MockFontHandle(
            "SecSmall",
            28,
            7f,
            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 .,!-",
            new FontOpticalMetrics(3f, 20f, 14f, 18f));

        // 1. All 3 SecondaryFontSize tiers (Small < MatchPrimary < Large) produce strictly distinct ruby widths & heights
        var singleComp = new StructuredTextComposition(
            "Bring 1 Parsnip today.",
            new[] { new RoleSpan(0, 22, FontRole.Primary) })
        {
            RubyAnnotations = new[] { new RubyAnnotation(8, 7, "Cu cai vang", FontRole.Secondary) },
            RubyMaxLineWidth = 400f
        };

        TextRunPlan? smallPlan = BilingualRunPlanner.PlanComposition(
            singleComp, primDlg, secDlg, 1f, primDlg, secSmall, SecondaryFontSizeMode.Small);
        TextRunPlan? matchPlan = BilingualRunPlanner.PlanComposition(
            singleComp, primDlg, secDlg, 1f, primDlg, secDlg, SecondaryFontSizeMode.MatchPrimary);
        TextRunPlan? largePlan = BilingualRunPlanner.PlanComposition(
            singleComp, primDlg, secDlg, 1f, primDlg, secDlg, SecondaryFontSizeMode.Large);

        FontTextRun smallRuby = Assert.Single(smallPlan!.Runs, r => r.Text == "Cu cai vang");
        FontTextRun matchRuby = Assert.Single(matchPlan!.Runs, r => r.Text == "Cu cai vang");
        FontTextRun largeRuby = Assert.Single(largePlan!.Runs, r => r.Text == "Cu cai vang");

        Assert.True(smallRuby.Size.X < matchRuby.Size.X && matchRuby.Size.X < largeRuby.Size.X,
            $"Expected Small ({smallRuby.Size.X}) < MatchPrimary ({matchRuby.Size.X}) < Large ({largeRuby.Size.X})");
        Assert.True(largeRuby.ScaleMultiplier > matchRuby.ScaleMultiplier);

        // 2. Left-edge clamp & oversized single-ruby local downscale keep ruby inside [0, RubyMaxLineWidth]
        //    without shifting ANY base sentence character!
        var oversizedComp = new StructuredTextComposition(
            "Ore for Clint.",
            new[] { new RoleSpan(0, 14, FontRole.Primary) })
        {
            RubyAnnotations = new[]
            {
                new RubyAnnotation(0, 3, "SuperExtraordinarilyLongSingleLineRubyGlossExceedingBox", FontRole.Secondary)
            },
            RubyMaxLineWidth = 240f
        };

        TextRunPlan? overPlan = BilingualRunPlanner.PlanComposition(
            oversizedComp, primDlg, secDlg, 1f, primDlg, secDlg, SecondaryFontSizeMode.MatchPrimary);
        Assert.NotNull(overPlan);
        FontTextRun baseOre = Assert.Single(overPlan!.Runs, r => r.Text == "Ore");
        FontTextRun baseTail = Assert.Single(overPlan.Runs, r => r.Text == " for Clint.");
        FontTextRun overRuby = Assert.Single(overPlan.Runs, r => r.Text.StartsWith("SuperExtraordinarily"));

        Assert.Equal(0f, baseOre.Offset.X, precision: 2);
        Assert.Equal(30f, baseTail.Offset.X, precision: 2); // "Ore" = 3 * 10 = 30px, zero stretching!
        Assert.True(overRuby.Offset.X >= 0f);
        Assert.True(overRuby.Offset.X + overRuby.Size.X <= 240.5f);
        Assert.True(overRuby.ScaleMultiplier < 1f);

        // 3. Adjacent colliding long rubies locally scale down only the colliding rubies while base words stay untouched
        var collideComp = new StructuredTextComposition(
            "Get Egg and Milk and Hay.",
            new[] { new RoleSpan(0, 25, FontRole.Primary) })
        {
            RubyAnnotations = new[]
            {
                new RubyAnnotation(4, 3, "VeryLongAdjacentEggTranslation", FontRole.Secondary),
                new RubyAnnotation(12, 4, "VeryLongAdjacentMilkTranslation", FontRole.Secondary),
                new RubyAnnotation(21, 3, "Co", FontRole.Secondary)
            },
            RubyMaxLineWidth = 360f
        };

        TextRunPlan? colPlan = BilingualRunPlanner.PlanComposition(
            collideComp, primDlg, secDlg, 1f, primDlg, secDlg, SecondaryFontSizeMode.MatchPrimary);
        Assert.NotNull(colPlan);
        FontTextRun rEgg = Assert.Single(colPlan!.Runs, r => r.Text == "VeryLongAdjacentEggTranslation");
        FontTextRun rMilk = Assert.Single(colPlan.Runs, r => r.Text == "VeryLongAdjacentMilkTranslation");
        FontTextRun rHay = Assert.Single(colPlan.Runs, r => r.Text == "Co");

        Assert.True(rEgg.Offset.X >= 0f);
        Assert.True(rMilk.Offset.X >= rEgg.Offset.X + rEgg.Size.X + 7.5f);
        Assert.True(rHay.Offset.X >= rMilk.Offset.X + rMilk.Size.X + 7.5f);
        Assert.True(rHay.Offset.X + rHay.Size.X <= 360.5f);
    }

    [Fact]
    public void Planner_DialogueFontInlineSmallFont_AlignsToFullBaselineAndDifferentiatesFixedRowTiers()
    {
        BilingualRunPlanner.ClearCache();

        var enDialogue = new MockFontHandle(
            "EnDlg", 44, 11f, "Parsnip x35g ", new FontOpticalMetrics(4f, 34f, 20.5f, BaselineY: 31f));
        var viSmall = new MockFontHandle(
            "ViSmall", 26, 8f, "(Củ cải vàng)", new FontOpticalMetrics(2f, 22f, 12.9f, BaselineY: 17f));

        StructuredTextComposition row = StructuredTextComposition.CreateCompact("", "Parsnip", "Củ cải vàng");
        TextRunPlan? plan = BilingualRunPlanner.PlanComposition(row, enDialogue, viSmall, 1f);
        Assert.NotNull(plan);
        Assert.Equal(2, plan!.Runs.Count);
        Assert.Equal(0f, plan.Runs[0].Offset.Y, precision: 2);
        Assert.Equal(14f, plan.Runs[1].Offset.Y, precision: 2); // 31f - 17f = +14f (not clamped at 8f)

        var fixedRowComp = new StructuredTextComposition(row.FullText, row.Spans)
        {
            IsInlineSubordinate = true,
            MaxSubordinateScaleMultiplier = StructuredTextComposition.FixedRowLargeMultiplier
        };
        float sSmall = BilingualFontRenderer.ResolveSubordinateScale(
            SecondaryFontSizeMode.Small, viSmall, viSmall, isDialogue: false, honorSmallSize: true, fixedRowComp);
        float sMatch = BilingualFontRenderer.ResolveSubordinateScale(
            SecondaryFontSizeMode.MatchPrimary, viSmall, viSmall, isDialogue: false, honorSmallSize: true, fixedRowComp);
        float sLarge = BilingualFontRenderer.ResolveSubordinateScale(
            SecondaryFontSizeMode.Large, viSmall, viSmall, isDialogue: false, honorSmallSize: true, fixedRowComp);

        Assert.True(sSmall < sMatch && sMatch < sLarge);
        Assert.Equal(StructuredTextComposition.FixedRowLargeMultiplier, sLarge, precision: 2);

        // Cross-font narrow-space floor: when a font has a very narrow ' ' glyph (e.g. 2.5px vs 15.5px body height),
        // inline transition across the space widens to at least round(body * 0.42) = 7px in both 2-run and 3-run splits.
        var enWide = new VariableSpaceMockHandle("EnSmall", 28, 8f, 6f, "Sturgeon", new FontOpticalMetrics(3f, 19f, 15.5f, 18f));
        var viNarrowSpace = new VariableSpaceMockHandle("ViSmall", 26, 7f, 2.5f, " (Cá Tầm)", new FontOpticalMetrics(2f, 22f, 12.9f, 17f));

        StructuredTextComposition swappedPond = StructuredTextComposition.CreateCompact("", "Cá Tầm", "Sturgeon", secondaryFirst: true);
        TextRunPlan? matchPondPlan = BilingualRunPlanner.PlanComposition(swappedPond, viNarrowSpace, enWide, 1f);
        Assert.NotNull(matchPondPlan);
        // Run 0: "Sturgeon" (8 * 8 = 64px). Run 1: " (Cá Tầm)" starts with 2.5px space, widened by +4.5px -> '(' sits at 64 + 7 = 71px!
        Assert.Equal(2, matchPondPlan!.Runs.Count);
        Assert.Equal(64f + (7f - 2.5f), matchPondPlan.Runs[1].Offset.X, precision: 2);

        TextRunPlan? smallPondPlan = BilingualRunPlanner.PlanComposition(
            swappedPond, viNarrowSpace, enWide, 1f, primarySubordinateHandle: viNarrowSpace, primarySubordinateScale: 0.76f);
        Assert.NotNull(smallPondPlan);
        // 3 runs: "Sturgeon" (64px) -> " " (widened to 7px) -> "(Cá Tầm)" starts at 64 + 7 = 71px (zero double-counting!)
        Assert.Equal(3, smallPondPlan!.Runs.Count);
        Assert.Equal(71f, smallPondPlan.Runs[2].Offset.X, precision: 2);
    }

    private sealed class VariableSpaceMockHandle : IBilingualFontHandle
    {
        private readonly float _charWidth;
        private readonly float _spaceWidth;
        private readonly HashSet<char> _supported;

        public VariableSpaceMockHandle(string name, int lineSpacing, float charWidth, float spaceWidth, string chars, FontOpticalMetrics metrics)
        {
            _ = name;
            LineSpacing = lineSpacing;
            _charWidth = charWidth;
            _spaceWidth = spaceWidth;
            _supported = new HashSet<char>(chars);
            OpticalMetrics = metrics;
        }

        public int LineSpacing { get; }
        public FontOpticalMetrics OpticalMetrics { get; }
        public bool SupportsChar(char ch) => _supported.Contains(ch);

        public Microsoft.Xna.Framework.Vector2 MeasureString(string text)
        {
            float w = 0f;
            for (int i = 0; i < text.Length; i++)
                w += text[i] == ' ' ? _spaceWidth : _charWidth;
            return new Microsoft.Xna.Framework.Vector2(w, LineSpacing);
        }

        public void DrawString(
            Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch,
            string text,
            Microsoft.Xna.Framework.Vector2 position,
            Microsoft.Xna.Framework.Color color,
            float rotation,
            Microsoft.Xna.Framework.Vector2 origin,
            Microsoft.Xna.Framework.Vector2 scale,
            Microsoft.Xna.Framework.Graphics.SpriteEffects effects,
            float layerDepth)
        {
        }

        public void Dispose() { }
    }
}
