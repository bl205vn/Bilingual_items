using System.Reflection;
using System.Runtime.CompilerServices;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using BilingualItems.Patches;
using Microsoft.Xna.Framework.Graphics;
using StardewValley.Menus;
using StardewValley.Quests;
using StardewValley.SpecialOrders;
using StardewValley.SpecialOrders.Objectives;
using Xunit;

namespace BilingualItems.Tests.Patches;

[Collection(BilingualStaticStateCollection.Name)]
public sealed class QuestLogObjectiveTests
{
    [Fact]
    public void ReflectionSignatures_MatchStardew1615PowersTabAndQuestLogTargets()
    {
        MethodInfo? powersHover = typeof(PowersTab).GetMethod(
            "performHoverAction",
            BindingFlags.Instance | BindingFlags.Public,
            binder: null,
            types: new[] { typeof(int), typeof(int) },
            modifiers: null);

        Assert.NotNull(powersHover);
        Assert.Equal(typeof(void), powersHover!.ReturnType);

        MethodInfo? questDraw = typeof(QuestLog).GetMethod(
            "draw",
            BindingFlags.Instance | BindingFlags.Public,
            binder: null,
            types: new[] { typeof(SpriteBatch) },
            modifiers: null);

        Assert.NotNull(questDraw);
        Assert.Equal(typeof(void), questDraw!.ReturnType);

        FieldInfo? questPageField = typeof(QuestLog).GetField("questPage", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(questPageField);
        Assert.Equal(typeof(int), questPageField!.FieldType);

        FieldInfo? shownQuestField = typeof(QuestLog).GetField("_shownQuest", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(shownQuestField);
        Assert.Equal(typeof(IQuest), shownQuestField!.FieldType);

        FieldInfo? objectiveTextField = typeof(QuestLog).GetField("_objectiveText", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(objectiveTextField);
        Assert.Equal(typeof(List<string>), objectiveTextField!.FieldType);
    }

    [Fact]
    public void TryBuildPowersTitleComposition_RespectsSpoilerLockAndOrdering()
    {
        // LOCK-03 spoiler guards
        Assert.Null(Optional_PowersTabPatch.TryBuildPowersTitleComposition("???", "Chìa khóa thị trấn", secondaryFirst: false, hideDuplicates: true));
        Assert.Null(Optional_PowersTabPatch.TryBuildPowersTitleComposition("Key to the Town", "???", secondaryFirst: false, hideDuplicates: true));
        Assert.Null(Optional_PowersTabPatch.TryBuildPowersTitleComposition("Key to the Town", "key to the town", secondaryFirst: false, hideDuplicates: true));

        StructuredTextComposition? normal = Optional_PowersTabPatch.TryBuildPowersTitleComposition(
            "Chìa khóa thị trấn",
            "Key to the Town",
            secondaryFirst: false,
            hideDuplicates: true);

        Assert.NotNull(normal);
        Assert.Equal("Chìa khóa thị trấn\nKey to the Town", normal!.FullText);
        Assert.Equal(FontRole.Primary, normal.GetRoleAt(0));
        Assert.Equal(FontRole.Secondary, normal.GetRoleAt("Chìa khóa thị trấn\n".Length));

        StructuredTextComposition? swapped = Optional_PowersTabPatch.TryBuildPowersTitleComposition(
            "Chìa khóa thị trấn",
            "Key to the Town",
            secondaryFirst: true,
            hideDuplicates: true);

        Assert.NotNull(swapped);
        Assert.Equal("Key to the Town\nChìa khóa thị trấn", swapped!.FullText);
        Assert.Equal(FontRole.Secondary, swapped.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, swapped.GetRoleAt("Key to the Town\n".Length));
    }

    [Fact]
    public void PowersTabPostfix_SkipsLockedSpoilerQuestionMarks()
    {
        using var catalog = new SourceCatalog(null, string.Empty);
        catalog.ExternalRegistry.RegisterModTranslations("Test.En", new Dictionary<string, string>
        {
            ["Strings/1_6_Strings:Power_KeyToTheTown_Name@en"] = "Key to the Town"
        });
        var powerResolver = new PowerNameResolver(catalog);
        var cfg = new ModConfig { SecondaryLanguage = "vanilla:en", ShowSecondaryInTooltip = true };

        Optional_PowersTabPatch.Configure(powerResolver, catalog, () => cfg, () => true);

        var uninitTab = (PowersTab)RuntimeHelpers.GetUninitializedObject(typeof(PowersTab));
        typeof(IClickableMenu).GetField("hoverText", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?
            .SetValue(uninitTab, "???");
        // PowersTab stores hoverText as an internal/public field on itself or IClickableMenu; set via property/field if present
        FieldInfo? hoverField = typeof(PowersTab).GetField("hoverText", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        hoverField?.SetValue(uninitTab, "???");

        Optional_PowersTabPatch.PerformHoverActionPatch.Postfix(uninitTab, 0, 0);
        string? after = hoverField?.GetValue(uninitTab) as string;
        Assert.Equal("???", after);
    }

    [Fact]
    public void BuildQuestObjectiveComposition_AppendsSecondaryWithExactRoleSpans()
    {
        var candidates = new List<(string Primary, string Secondary)>
        {
            ("Cá Chép", "Carp")
        };

        StructuredTextComposition? comp = Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            "Đã bắt 0/5 con Cá Chép",
            candidates,
            hideDuplicates: true);

        Assert.NotNull(comp);
        Assert.Equal("Đã bắt 0/5 con Cá Chép (Carp)", comp!.FullText);

        // Preceding text + space are Primary; "(Carp)" is Secondary (matching StructuredTextComposition.CreateCompact)
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(0));
        int spaceIdx = "Đã bắt 0/5 con Cá Chép".Length;
        Assert.Equal(FontRole.Primary, comp.GetRoleAt(spaceIdx));
        int secStart = "Đã bắt 0/5 con Cá Chép ".Length;
        Assert.Equal(FontRole.Secondary, comp.GetRoleAt(secStart));
        Assert.Equal(FontRole.Secondary, comp.GetRoleAt(comp.FullText.Length - 1));

        StructuredTextComposition? swapped = Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            "Đã bắt 0/5 con Cá Chép",
            candidates,
            hideDuplicates: true,
            secondaryFirst: true);
        Assert.NotNull(swapped);
        Assert.Equal("Đã bắt 0/5 con Carp (Cá Chép)", swapped!.FullText);
        Assert.True(swapped.SwapRoleProminence);
        Assert.Equal((FontRole.Primary, false), swapped.GetSpanAt(0));
        Assert.Equal((FontRole.Secondary, false), swapped.GetSpanAt("Đã bắt 0/5 con ".Length));
        Assert.Equal((FontRole.Primary, true), swapped.GetSpanAt("Đã bắt 0/5 con Carp ".Length));
    }

    [Fact]
    public void BuildQuestObjectiveComposition_HandlesMultiMatchLongestFirstNoDoubleAppendAndDuplicates()
    {
        var candidates = new List<(string Primary, string Secondary)>
        {
            ("Egg", "Trứng"),
            ("Large Egg", "Trứng lớn"),
            ("Parsnip", "Củ cải trắng")
        };

        // Longest match first: "Large Egg" wins over "Egg"
        StructuredTextComposition? longest = Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            "Deliver 1 Large Egg and 2 Parsnip",
            candidates,
            hideDuplicates: true);

        Assert.NotNull(longest);
        Assert.Equal("Deliver 1 Large Egg (Trứng lớn) and 2 Parsnip (Củ cải trắng)", longest!.FullText);
        int largeSecIdx = "Deliver 1 Large Egg ".Length;
        Assert.Equal(FontRole.Secondary, longest.GetRoleAt(largeSecIdx));
        int andIdx = "Deliver 1 Large Egg (Trứng lớn)".Length;
        Assert.Equal(FontRole.Primary, longest.GetRoleAt(andIdx));
        int parsnipSecIdx = "Deliver 1 Large Egg (Trứng lớn) and 2 Parsnip ".Length;
        Assert.Equal(FontRole.Secondary, longest.GetRoleAt(parsnipSecIdx));

        // Prevents double append when "(Secondary)" already follows
        Assert.Null(Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            "Đã bắt 0/5 con Cá Chép (Carp)",
            new[] { ("Cá Chép", "Carp") },
            hideDuplicates: true));

        // Duplicate suppression skips equivalent names
        Assert.Null(Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            "Harvest 1 Parsnip",
            new[] { ("Parsnip", "parsnip") },
            hideDuplicates: true));

        // Narrative prose without matching quest items stays untouched
        Assert.Null(Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            "I left my favorite lucky shorts somewhere around town. Please help me find them!",
            new[] { ("Cá Chép", "Carp") },
            hideDuplicates: true));

        // Word-boundary guard: "Carp" must NEVER annotate "Carpenter"
        Assert.Null(Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            "Visit the Carpenter shop today",
            new[] { ("Carp", "Cá Chép") },
            hideDuplicates: true));

        // Line-wrap matching: "Red\nCabbage" still matches candidate "Red Cabbage"
        StructuredTextComposition? wrapped = Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            "Deliver 1 Red\nCabbage to Emily",
            new[] { ("Red Cabbage", "Bắp cải tím") },
            hideDuplicates: true);
        Assert.NotNull(wrapped);
        Assert.Equal("Deliver 1 Red\nCabbage (Bắp cải tím) to Emily", wrapped!.FullText);
    }

    [Fact]
    public void ExtractQuestItemIds_SupportsAllQuestSubclassesAndSpecialOrder()
    {
        var fq = new FishingQuest { ItemId = { Value = "(O)142" } };
        Assert.Equal(new[] { "(O)142" }, Optional_QuestLogObjectivePatch.ExtractQuestItemIds(fq));

        var dq = new ItemDeliveryQuest { ItemId = { Value = "(O)24" } };
        Assert.Equal(new[] { "(O)24" }, Optional_QuestLogObjectivePatch.ExtractQuestItemIds(dq));

        var rq = new ResourceCollectionQuest { ItemId = { Value = "(O)378" } };
        Assert.Equal(new[] { "(O)378" }, Optional_QuestLogObjectivePatch.ExtractQuestItemIds(rq));

        var hq = new ItemHarvestQuest { ItemId = { Value = "(O)258" } };
        Assert.Equal(new[] { "(O)258" }, Optional_QuestLogObjectivePatch.ExtractQuestItemIds(hq));

        var cq = new CraftingQuest { ItemId = { Value = "(BC)12" } };
        Assert.Equal(new[] { "(BC)12" }, Optional_QuestLogObjectivePatch.ExtractQuestItemIds(cq));

        var lq = new LostItemQuest { ItemId = { Value = "(O)789" } };
        Assert.Equal(new[] { "(O)789" }, Optional_QuestLogObjectivePatch.ExtractQuestItemIds(lq));

        var slq = new SecretLostItemQuest { ItemId = { Value = "(O)107" } };
        Assert.Equal(new[] { "(O)107" }, Optional_QuestLogObjectivePatch.ExtractQuestItemIds(slq));

        // Read-only Basic Mr. Qi story quests ("2" Rainbow Shell, "3" Beets; skip "4" sand dragon riddle)
        var qi2 = new StardewValley.Quests.Quest { id = { Value = "2" } };
        var qi3 = new StardewValley.Quests.Quest { id = { Value = "3" } };
        var qi4 = new StardewValley.Quests.Quest { id = { Value = "4" } };
        Assert.Equal(new[] { "(O)394" }, Optional_QuestLogObjectivePatch.ExtractQuestItemIds(qi2));
        Assert.Equal(new[] { "(O)284" }, Optional_QuestLogObjectivePatch.ExtractQuestItemIds(qi3));
        Assert.Empty(Optional_QuestLogObjectivePatch.ExtractQuestItemIds(qi4));

        var order = new SpecialOrder();
        order.preSelectedItems["TargetFish"] = "(O)128";
        order.itemToRemoveOnEnd.Value = "(O)867";
        var collectObj = new CollectObjective();
        collectObj.acceptableContextTagSets.Add("id_o_390");
        order.objectives.Add(collectObj);

        Assert.Equal(new[] { "(O)390" }, Optional_QuestLogObjectivePatch.ExtractObjectiveItemIds(collectObj));
        IReadOnlyList<string> orderIds = Optional_QuestLogObjectivePatch.ExtractQuestItemIds(order);
        Assert.Contains("(O)128", orderIds);
        Assert.Contains("(O)867", orderIds);
        Assert.Contains("(O)390", orderIds);
    }

    [Fact]
    public void BuildQuestRubyObjectiveComposition_HandlesSecondaryFirstCjkAndWrapping()
    {
        static float MeasureRubyMonospace(StructuredTextComposition comp)
        {
            string[] lines = comp.FullText.Split('\n');
            float maxW = 0f;
            int offset = 0;
            foreach (string line in lines)
            {
                float w = line.Length * 11f;
                if (comp.RubyAnnotations != null)
                {
                    foreach (RubyAnnotation ann in comp.RubyAnnotations)
                    {
                        if (ann.BaseStart >= offset && ann.BaseStart + ann.BaseLength <= offset + line.Length)
                        {
                            float baseW = ann.BaseLength * 11f;
                            float rubyW = ann.GlossText.Length * 8f * comp.SecondaryScaleFactor;
                            if (rubyW > baseW)
                                w += rubyW - baseW;
                        }
                    }
                }
                if (w > maxW) maxW = w;
                offset += line.Length + 1;
            }
            return maxW;
        }

        // 1. SecondaryFirst = false (Image 6: Void Essence): base sentence stays completely intact on 1 line, ruby below item!
        StructuredTextComposition? viBase = Optional_QuestLogObjectivePatch.BuildQuestRubyObjectiveComposition(
            "Mang cho Phù thủy một cục Tinh chất Hư không.",
            new[] { ("Tinh chất Hư không", "Void Essence") },
            secondaryFirst: false,
            hideDuplicates: true,
            maxWidth: 640f,
            MeasureRubyMonospace);

        Assert.NotNull(viBase);
        Assert.Equal("Mang cho Phù thủy một cục Tinh chất Hư không.", viBase!.FullText);
        Assert.False(viBase.UseExplicitDialogueSecondary);
        Assert.NotNull(viBase.RubyAnnotations);
        RubyAnnotation viAnn = Assert.Single(viBase.RubyAnnotations!);
        Assert.Equal("Tinh chất Hư không", viBase.FullText.Substring(viAnn.BaseStart, viAnn.BaseLength));
        Assert.Equal("Void Essence", viAnn.GlossText);
        Assert.Equal(FontRole.Secondary, viAnn.GlossRole);

        // 2. SecondaryFirst = true: English replaces item inline (FontRole.Secondary), Vietnamese primary moves to ruby below!
        StructuredTextComposition? enBase = Optional_QuestLogObjectivePatch.BuildQuestRubyObjectiveComposition(
            "Mang cho Phù thủy một cục Tinh chất Hư không.",
            new[] { ("Tinh chất Hư không", "Void Essence") },
            secondaryFirst: true,
            hideDuplicates: true,
            maxWidth: 640f,
            MeasureRubyMonospace);

        Assert.NotNull(enBase);
        Assert.Equal("Mang cho Phù thủy một cục Void Essence.", enBase!.FullText);
        Assert.True(enBase.UseExplicitDialogueSecondary);
        RubyAnnotation enAnn = Assert.Single(enBase.RubyAnnotations!);
        Assert.Equal("Void Essence", enBase.FullText.Substring(enAnn.BaseStart, enAnn.BaseLength));
        Assert.Equal("Tinh chất Hư không", enAnn.GlossText);
        Assert.Equal(FontRole.Primary, enAnn.GlossRole);
        Assert.Equal(FontRole.Secondary, enBase.GetRoleAt(enAnn.BaseStart));
        Assert.Equal(FontRole.Primary, enBase.GetRoleAt(enBase.FullText.Length - 1));

        // 3. Multilingual CJK without spaces (Japanese + Chinese) matches & wraps cleanly without stray spaces!
        StructuredTextComposition? jaComp = Optional_QuestLogObjectivePatch.BuildQuestRubyObjectiveComposition(
            "パースニップを1個収穫する。",
            new[] { ("パースニップ", "Parsnip") },
            secondaryFirst: false,
            hideDuplicates: true,
            maxWidth: 640f,
            MeasureRubyMonospace);
        Assert.NotNull(jaComp);
        Assert.Equal("パースニップを1個収穫する。", jaComp!.FullText);
        RubyAnnotation jaAnn = Assert.Single(jaComp.RubyAnnotations!);
        Assert.Equal("パースニップ", jaComp.FullText.Substring(jaAnn.BaseStart, jaAnn.BaseLength));
        Assert.Equal("Parsnip", jaAnn.GlossText);

        StructuredTextComposition? zhWrapped = Optional_QuestLogObjectivePatch.BuildQuestRubyObjectiveComposition(
            "收获1个防风草。",
            new[] { ("防风草", "Parsnip") },
            secondaryFirst: false,
            hideDuplicates: true,
            maxWidth: 66f,
            MeasureRubyMonospace);
        Assert.NotNull(zhWrapped);
        Assert.Contains("\n", zhWrapped!.FullText);
        RubyAnnotation zhAnn = Assert.Single(zhWrapped.RubyAnnotations!);
        Assert.Equal("防风草", zhWrapped.FullText.Substring(zhAnn.BaseStart, zhAnn.BaseLength));

        // 4. Duplicate names or "???" return null
        Assert.Null(Optional_QuestLogObjectivePatch.BuildQuestRubyObjectiveComposition(
            "Harvest 1 Parsnip.", new[] { ("Parsnip", "parsnip") }, false, true, 640f, MeasureRubyMonospace));
        Assert.Null(Optional_QuestLogObjectivePatch.BuildQuestRubyObjectiveComposition(
            "Find ???", new[] { ("???", "Secret") }, false, true, 640f, MeasureRubyMonospace));
    }

    [Fact]
    public void BuildQuestRubyObjectiveComposition_HandlesKoreanParticlesFrenchNbspFallbackWrapAndCollision()
    {
        static float MeasureMonospace11(StructuredTextComposition comp)
        {
            string[] lines = comp.FullText.Split('\n');
            float maxW = 0f;
            foreach (string line in lines)
            {
                float w = line.Length * 11f;
                if (w > maxW) maxW = w;
            }
            return maxW;
        }

        // 1. Korean Hangul particle ('를') matches item name and stays outside ruby span without stray spaces
        StructuredTextComposition? koComp = Optional_QuestLogObjectivePatch.BuildQuestRubyObjectiveComposition(
            "기차역 상자에 무지개 껍데기를 넣으세요.",
            new[] { ("무지개 껍데기", "Rainbow Shell") },
            secondaryFirst: false,
            hideDuplicates: true,
            maxWidth: 640f,
            MeasureMonospace11);
        Assert.NotNull(koComp);
        Assert.Equal("기차역 상자에 무지개 껍데기를 넣으세요.", koComp!.FullText);
        RubyAnnotation koAnn = Assert.Single(koComp.RubyAnnotations!);
        Assert.Equal("무지개 껍데기", koComp.FullText.Substring(koAnn.BaseStart, koAnn.BaseLength));
        Assert.Equal("Rainbow Shell", koAnn.GlossText);

        // 2. French NBSP (\u00A0 / \u202F) is preserved (not degraded into regular ASCII spaces)
        StructuredTextComposition? frComp = Optional_QuestLogObjectivePatch.BuildQuestRubyObjectiveComposition(
            "Apporter 1\u00A0Navet\u00A0!",
            new[] { ("Navet", "Parsnip") },
            secondaryFirst: false,
            hideDuplicates: true,
            maxWidth: 640f,
            MeasureMonospace11);
        Assert.NotNull(frComp);
        Assert.Contains("\u00A0", frComp!.FullText);
        Assert.Single(frComp.RubyAnnotations!);

        // 3. Oversized fallback after flushing to a new line STILL wraps fallback plain words within maxWidth
        // Line 1: "Bring" (55 <= 90), then "Refined Super Quartz" -> Ruby can't fit (maxWidth=90),
        // fallback splits into "Refined", "Super", "Quartz" across lines each <= 90px.
        static float MeasureTightRuby(StructuredTextComposition comp)
        {
            if (comp.RubyAnnotations is { Count: > 0 } && comp.RubyAnnotations.Any(r => r.GlossText.Length > 5))
                return Math.Max(MeasureMonospace11(comp), 200f);
            return MeasureMonospace11(comp);
        }

        StructuredTextComposition? fallbackWrapped = Optional_QuestLogObjectivePatch.BuildQuestRubyObjectiveComposition(
            "Bring Refined Super Quartz and Beet.",
            new[] { ("Refined Super Quartz", "VeryLongRubyGloss"), ("Beet", "B") },
            secondaryFirst: false,
            hideDuplicates: true,
            maxWidth: 90f,
            MeasureTightRuby);
        Assert.NotNull(fallbackWrapped);
        foreach (string line in fallbackWrapped!.FullText.Split('\n'))
            Assert.True(line.Length * 11f <= 90f || !line.Contains(' '), $"Line '{line}' exceeded 90px budget.");

        // 4. Collision equality distinguishes identical FullText with differing ruby glosses and null compositions
        var rubyA = new StructuredTextComposition("Give 1 Item", new[] { new RoleSpan(0, 11, FontRole.Primary) })
        {
            RubyAnnotations = new[] { new RubyAnnotation(7, 4, "GlossA", FontRole.Secondary) }
        };
        var rubyB = new StructuredTextComposition("Give 1 Item", new[] { new RoleSpan(0, 11, FontRole.Primary) })
        {
            RubyAnnotations = new[] { new RubyAnnotation(7, 4, "GlossB", FontRole.Secondary) }
        };
        Assert.False(Optional_QuestLogObjectivePatch.QuestLogDrawPatch.AreCompositionsEquivalent(rubyA, rubyB));
        Assert.False(Optional_QuestLogObjectivePatch.QuestLogDrawPatch.AreCompositionsEquivalent(rubyA, null));
        Assert.True(Optional_QuestLogObjectivePatch.QuestLogDrawPatch.AreCompositionsEquivalent(rubyA, rubyA));
    }

    [Fact]
    public void QuestLogDrawPatch_FinalizerDisposesScopeCleanlyOnException()
    {
        BilingualRenderScope.Reset();
        IDisposable cookie = BilingualRenderScope.Begin();
        Assert.True(BilingualRenderScope.IsActive);

        var ex = new InvalidOperationException("draw error");
        Exception? returned = Optional_QuestLogObjectivePatch.QuestLogDrawPatch.Finalizer(cookie, ex);

        Assert.Same(ex, returned);
        Assert.False(BilingualRenderScope.IsActive);
        Assert.Equal(0, BilingualRenderScope.CurrentDepth);
    }

    [Fact]
    public void WrapQuestObjectiveComposition_WrapsOverflowingObjectiveAndPreservesRoleSpans()
    {
        static float MeasureMonospace(StructuredTextComposition comp) => comp.FullText.Length * 10f;

        var potatoCandidates = new List<(string Primary, string Secondary)> { ("Khoai tây", "Potato") };

        // Short objective fits on one line -> returned unchanged
        StructuredTextComposition? shortComp = Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            "Thu hoạch 100 Khoai tây.",
            potatoCandidates,
            hideDuplicates: true);
        Assert.NotNull(shortComp);
        // "Thu hoạch 100 Khoai tây (Potato)." length = 33 -> maxWidth 440f keeps it on one line
        StructuredTextComposition shortWrapped = Optional_QuestLogObjectivePatch.WrapQuestObjectiveComposition(
            shortComp!, maxWidth: 440f, MeasureMonospace);
        Assert.Same(shortComp, shortWrapped);

        // Long SpecialOrder objective keeps "Khoai tây (Potato)." together cleanly instead of stranding "(Potato)." alone
        StructuredTextComposition? longComp = Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            "Bỏ vào thùng chuyển hàng 100 Khoai tây.",
            potatoCandidates,
            hideDuplicates: true);
        Assert.NotNull(longComp);
        StructuredTextComposition longWrapped = Optional_QuestLogObjectivePatch.WrapQuestObjectiveComposition(
            longComp!, maxWidth: 440f, MeasureMonospace);

        Assert.Equal("Bỏ vào thùng chuyển hàng 100\nKhoai tây (Potato).", longWrapped.FullText);
        int secStart = "Bỏ vào thùng chuyển hàng 100\nKhoai tây ".Length;
        Assert.Equal(FontRole.Primary, longWrapped.GetRoleAt(0));
        Assert.Equal(FontRole.Primary, longWrapped.GetRoleAt(secStart - 1));
        Assert.Equal(FontRole.Secondary, longWrapped.GetRoleAt(secStart));
        Assert.Equal(FontRole.Secondary, longWrapped.GetRoleAt(secStart + "(Potato)".Length - 1));
        // Trailing '.' stays Primary right after "(Potato)"
        Assert.Equal(FontRole.Primary, longWrapped.GetRoleAt(longWrapped.FullText.Length - 1));

        // Multi-word secondary "(Refined Quartz)." stays together on line 2 when it fits maxWidth
        var quartzCandidates = new List<(string Primary, string Secondary)> { ("Thạch anh Tinh luyện", "Refined Quartz") };
        StructuredTextComposition? multiWordComp = Optional_QuestLogObjectivePatch.BuildQuestObjectiveComposition(
            "Thu thập 10 Thạch anh Tinh luyện.",
            quartzCandidates,
            hideDuplicates: true);
        Assert.NotNull(multiWordComp);
        StructuredTextComposition multiWordWrapped = Optional_QuestLogObjectivePatch.WrapQuestObjectiveComposition(
            multiWordComp!, maxWidth: 360f, MeasureMonospace);
        Assert.Equal("Thu thập 10 Thạch anh Tinh luyện\n(Refined Quartz).", multiWordWrapped.FullText);
        int qSecStart = "Thu thập 10 Thạch anh Tinh luyện\n".Length;
        Assert.Equal(FontRole.Secondary, multiWordWrapped.GetRoleAt(qSecStart));
        Assert.Equal(FontRole.Secondary, multiWordWrapped.GetRoleAt(qSecStart + "(Refined Quartz)".Length - 1));
        Assert.Equal(FontRole.Primary, multiWordWrapped.GetRoleAt(multiWordWrapped.FullText.Length - 1));
    }
}
