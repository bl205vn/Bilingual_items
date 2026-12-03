using BilingualItems.Core.Fonts;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Xunit;

namespace BilingualItems.Tests.Fonts;

[Collection(BilingualStaticStateCollection.Name)]
public sealed class LayoutWrapAndCacheTests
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
    public void BoundedLruCache_PromotesHitsAndEvictsLeastRecentlyUsed()
    {
        var cache = new BoundedLruCache<string, int>(2);
        cache.Set("a", 1);
        cache.Set("b", 2);
        Assert.Equal(2, cache.Count);

        // Access "a" so "b" becomes LRU
        Assert.True(cache.TryGetValue("a", out int aVal));
        Assert.Equal(1, aVal);

        cache.Set("c", 3);
        Assert.Equal(2, cache.Count);
        Assert.True(cache.TryGetValue("a", out _));
        Assert.True(cache.TryGetValue("c", out _));
        Assert.False(cache.TryGetValue("b", out _));

        cache.Clear();
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void TextLayoutWrapHelper_WrapsVietnameseCjkAndLongUnbrokenTokensWithoutEllipsis()
    {
        // Vietnamese phrase wrapping preserves full text without "..."
        string vi = "Tượng Toàn diện đích thực (Công thức)";
        IReadOnlyList<string> viLines = TextLayoutWrapHelper.WrapPlainSegment(vi, 160f, s => s.Length * 10f);
        Assert.True(viLines.Count >= 2);
        Assert.All(viLines, line => Assert.True(line.Length * 10f <= 160f));
        Assert.DoesNotContain("...", string.Join(" ", viLines));
        Assert.Equal(vi, string.Join(" ", viLines));

        // CJK break opportunities wrap cleanly without spaces
        string ja = "レインボージェムクリムゾンフィッシュ";
        IReadOnlyList<string> jaLines = TextLayoutWrapHelper.WrapPlainSegment(ja, 80f, s => s.Length * 10f);
        Assert.True(jaLines.Count >= 2);
        Assert.All(jaLines, line => Assert.True(line.Length * 10f <= 80f));
        Assert.Equal(ja, string.Concat(jaLines));

        // Decomposed NFD Vietnamese grapheme clusters never split mid-accent when breaking long unbroken tokens
        string nfdToken = "e\u0323\u0302" + "o\u0302\u0323" + "a\u0306\u0301" + "u\u031B\u0309";
        IReadOnlyList<string> graphemeLines = TextLayoutWrapHelper.WrapPlainSegment(nfdToken, 20f, s =>
        {
            var info = new System.Globalization.StringInfo(s);
            return info.LengthInTextElements * 10f;
        });
        Assert.Equal(2, graphemeLines.Count);
        Assert.Equal("e\u0323\u0302o\u0302\u0323", graphemeLines[0]);
        Assert.Equal("a\u0306\u0301u\u031B\u0309", graphemeLines[1]);
    }

    [Fact]
    public void TextLayoutWrapHelper_WrapTwoRoleLines_PreservesRoleSpansAndSwapProminence()
    {
        var comp = StructuredTextComposition.CreateTwoLine("Trứng Ốp-lết Siêu dài", FontRole.Secondary, "Omelet", FontRole.Primary);
        StructuredTextComposition wrapped = TextLayoutWrapHelper.WrapTwoRoleLines(
            comp,
            120f,
            (s, _, _) => s.Length * 10f);

        Assert.True(wrapped.SwapRoleProminence);
        Assert.Contains("\n", wrapped.FullText);
        Assert.DoesNotContain("...", wrapped.FullText);
        string[] lines = wrapped.FullText.Split('\n');
        Assert.True(lines.Length >= 3);
        Assert.Equal((FontRole.Secondary, false), wrapped.GetSpanAt(0));
        int lastLineStart = wrapped.FullText.LastIndexOf('\n') + 1;
        Assert.Equal((FontRole.Primary, true), wrapped.GetSpanAt(lastLineStart));
    }

    [Fact]
    public void BilingualRunPlanner_TracksShiftedVisualBoundsAndEnforcesMinTightStackGap()
    {
        BilingualRunPlanner.ClearCache();

        var dlg = new MockFontHandle("Dlg", 44, 12f, "ABXY", new FontOpticalMetrics(6f, 34f));
        var comp = StructuredTextComposition.CreateTwoLine("AB", FontRole.Primary, "XY", FontRole.Secondary);
        var tightZeroRequested = new StructuredTextComposition(comp.FullText, comp.Spans)
        {
            DrawOffsetY = -10f,
            InterLinePadOverride = 0f,
            UseTightOpticalStack = true,
            ShadowReserveY = 4f
        };

        TextRunPlan? plan = BilingualRunPlanner.PlanComposition(tightZeroRequested, dlg, dlg, 1f);
        Assert.NotNull(plan);
        // Tight optical stack enforces >= 2f min pad (never 0px collapse):
        // desired advanceY = ceil(34 - 6 + 2) = 30 -> line 2 offset = 30 - 10 = 20!
        Assert.Equal(-10f, plan!.Runs[0].Offset.Y, precision: 2);
        Assert.Equal(20f, plan.Runs[1].Offset.Y, precision: 2);
        // Shifted bounds include DrawOffsetY (-10) and ShadowReserveY (+4) while VisualTop/VisualHeight stay unshifted
        Assert.Equal(6f, plan.VisualTop, precision: 2);
        Assert.Equal(-4f, plan.ShiftedVisualTop, precision: 2);
        Assert.Equal(plan.VisualHeight - 10f + 4f, plan.ShiftedVisualBottom, precision: 2);
    }

    [Fact]
    public void TextLayoutWrapHelper_BalancesSingleWordOrphansWithoutBreakingCjk()
    {
        // "Tạp chí Khai khoáng hàng tháng" at 260px (10px/char -> 26 chars max)
        // Greedy wrap would produce "Tạp chí Khai khoáng hàng" (24 chars) + "tháng" (5 chars orphan).
        // Balanced wrap moves "hàng" down -> "Tạp chí Khai khoáng" (19) + "hàng tháng" (10).
        string title = "Tạp chí Khai khoáng hàng tháng";
        IReadOnlyList<string> lines = TextLayoutWrapHelper.WrapPlainSegment(title, 260f, s => s.Length * 10f);
        Assert.Equal(2, lines.Count);
        Assert.Equal("Tạp chí Khai khoáng", lines[0]);
        Assert.Equal("hàng tháng", lines[1]);
        Assert.Equal(title, string.Join(" ", lines));
    }

    [Fact]
    public void StructuredComposition_InlineAndMaxSubordinateFlags_DistinctInPlannerCache()
    {
        BilingualRunPlanner.ClearCache();
        var font = new MockFontHandle("F", 40, 10f, "ABXY()", new FontOpticalMetrics(4f, 34f, 22f));
        var twoLine = StructuredTextComposition.CreateTwoLine("AB", FontRole.Primary, "XY", FontRole.Secondary);
        var inline = new StructuredTextComposition(twoLine.FullText, twoLine.Spans) { IsInlineSubordinate = true };
        var capped = new StructuredTextComposition(twoLine.FullText, twoLine.Spans) { MaxSubordinateScaleMultiplier = 1.0f };

        TextRunPlan? p1 = BilingualRunPlanner.PlanComposition(twoLine, font, font, 1f);
        TextRunPlan? p2 = BilingualRunPlanner.PlanComposition(inline, font, font, 1f);
        TextRunPlan? p3 = BilingualRunPlanner.PlanComposition(capped, font, font, 1f);
        Assert.NotSame(p1, p2);
        Assert.NotSame(p1, p3);
        Assert.NotSame(p2, p3);
    }

    [Fact]
    public void TextLayoutWrapHelper_WrapsThaiCombiningItemNamesWithoutSplittingGraphemesOrClipping()
    {
        // Snapping mid-grapheme inside "กุ้งมังกร" (ก+\u0E38+\u0E49 at [0..3), ง at [3..4), ม+\u0E31 at [4..6))
        // must never detach above/below vowels or tone marks from their base consonant.
        string lobster = "กุ้งมังกร";
        Assert.Equal(3, TextLayoutWrapHelper.SnapLengthToGraphemeBoundary(lobster, 1));
        Assert.Equal(3, TextLayoutWrapHelper.SnapLengthToGraphemeBoundary(lobster, 2));
        Assert.Equal(3, TextLayoutWrapHelper.SnapLengthToGraphemeBoundary(lobster, 3));
        Assert.Equal(4, TextLayoutWrapHelper.SnapLengthToGraphemeBoundary(lobster, 5)); // before ม+\u0E31
        Assert.Equal(6, TextLayoutWrapHelper.SnapLengthToGraphemeBoundary(lobster, 6));

        string honey = "น้ำผึ้งป่า";
        Assert.Equal(3, TextLayoutWrapHelper.SnapLengthToGraphemeBoundary(honey, 1)); // น+\u0E49+\u0E33
        Assert.Equal(3, TextLayoutWrapHelper.SnapLengthToGraphemeBoundary(honey, 2));

        // Measure width by grapheme clusters (combining marks have zero advance, like real Thai BMFont/TTF)
        static float MeasureThaiWidth(string s) =>
            new System.Globalization.StringInfo(s).LengthInTextElements * 12f;

        string longThaiDish = "ซุปฟักทองและกุ้งมังกรกับน้ำผึ้งป่า";
        IReadOnlyList<string> wrapped = TextLayoutWrapHelper.WrapPlainSegment(longThaiDish, 108f, MeasureThaiWidth);
        Assert.True(wrapped.Count >= 2);
        Assert.DoesNotContain("...", string.Concat(wrapped));
        Assert.Equal(longThaiDish, string.Concat(wrapped));
        foreach (string line in wrapped)
        {
            Assert.True(MeasureThaiWidth(line) <= 108f);
            char first = line[0];
            Assert.False(first is '\u0E31' or '\u0E33' or >= '\u0E34' and <= '\u0E3A' or >= '\u0E47' and <= '\u0E4E',
                $"Line '{line}' started with orphaned Thai combining vowel/tone mark.");
        }

        // Two-role wrapping: Thai Primary + Vietnamese Secondary, and Vietnamese Primary + Thai Secondary (SecondaryFirst)
        var thVi = StructuredTextComposition.CreateTwoLine("ซุปฟักทองและกุ้งมังกร", FontRole.Primary, "Súp Bí ngô & Tôm hùm", FontRole.Secondary);
        StructuredTextComposition wrappedThVi = TextLayoutWrapHelper.WrapTwoRoleLines(thVi, 130f, (s, _, _) => MeasureThaiWidth(s));
        Assert.False(wrappedThVi.SwapRoleProminence);
        Assert.DoesNotContain("...", wrappedThVi.FullText);
        Assert.All(wrappedThVi.FullText.Split('\n'), l => Assert.True(MeasureThaiWidth(l) <= 130f));

        var viThSwapped = StructuredTextComposition.CreateTwoLine("กุ้งมังกรกับน้ำผึ้งป่า", FontRole.Secondary, "Tôm hùm mật ong rừng", FontRole.Primary);
        StructuredTextComposition wrappedViTh = TextLayoutWrapHelper.WrapTwoRoleLines(viThSwapped, 130f, (s, _, _) => MeasureThaiWidth(s));
        Assert.True(wrappedViTh.SwapRoleProminence);
        Assert.DoesNotContain("...", wrappedViTh.FullText);
        Assert.All(wrappedViTh.FullText.Split('\n'), l => Assert.True(MeasureThaiWidth(l) <= 130f));
        Assert.Equal((FontRole.Secondary, false), wrappedViTh.GetSpanAt(0));
        int lastLineStart = wrappedViTh.FullText.LastIndexOf('\n') + 1;
        Assert.Equal((FontRole.Primary, true), wrappedViTh.GetSpanAt(lastLineStart));
    }
}
