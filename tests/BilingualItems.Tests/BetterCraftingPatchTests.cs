using System.Runtime.CompilerServices;
using BilingualItems.Core.Fonts;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using BilingualItems.Patches;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using Xunit;

namespace BilingualItems.Tests;

public sealed class BetterCraftingPatchTests
{
    private sealed class FakeItem : Item
    {
        private readonly string _displayName;

        public FakeItem(string itemId, string internalName, string displayName)
        {
            ItemId = itemId;
            Name = internalName;
            _displayName = displayName;
        }

        public override string TypeDefinitionId => "(O)";
        public override string DisplayName => _displayName;
        public override void drawInMenu(SpriteBatch spriteBatch, Vector2 location, float scaleSize, float transparency, float layerDepth, StackDrawType drawStackNumber, Color color, bool drawShadow) { }
        public override int maximumStackSize() => 999;
        public override string getDescription() => string.Empty;
        public override bool isPlaceable() => false;
        protected override Item GetOneNew() => new FakeItem(ItemId, Name, _displayName);
    }

    private sealed class FakeModRegistry : IModRegistry
    {
        private readonly HashSet<string> _loadedIds;

        public FakeModRegistry(params string[] loadedIds)
        {
            _loadedIds = new HashSet<string>(loadedIds, StringComparer.OrdinalIgnoreCase);
        }

        public string ModID => "Test.BilingualItems";
        public bool IsLoaded(string uniqueID) => _loadedIds.Contains(uniqueID);
        public IEnumerable<IModInfo> GetAll() => Array.Empty<IModInfo>();
        public IModInfo? Get(string uniqueID) => null;
        public IModInfo? GetFromNamespacedId(string? namespacedId, bool requirePrefix = false) => null;
        public TInterface? GetApi<TInterface>(string uniqueID) where TInterface : class => null;
        public object? GetApi(string uniqueID) => null;
    }

    private sealed class FakeMonitor : IMonitor
    {
        public List<(string Message, LogLevel Level)> Messages { get; } = new();
        public bool IsVerbose => true;

        public void Log(string message, LogLevel level = LogLevel.Debug) => Messages.Add((message, level));
        public void LogOnce(string message, LogLevel level = LogLevel.Debug) => Messages.Add((message, level));
        public void VerboseLog(string message) => Messages.Add((message, LogLevel.Trace));
        public void VerboseLog(ref StardewModdingAPI.Framework.Logging.VerboseLogStringHandler message) { }
    }

    private sealed class FakeIngredient
    {
        public string DisplayName { get; init; } = string.Empty;
        public string? ItemId;
    }

    private sealed class FakeRecipe
    {
        public string Name { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public bool Stackable { get; init; }
        public int QuantityPerCraft { get; init; } = 1;
        public FakeIngredient[] Ingredients { get; init; } = Array.Empty<FakeIngredient>();
        public Item? OutputItem { get; init; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public Item? CreateItem() => OutputItem;
    }

    private sealed class FakeBetterCraftingPage
    {
        public FakeRecipe? hoverRecipe;
        public object? CachedTip;
        public string? Filter;
        public bool FilterIngredients;
        public bool FilterLikes = false;
        public bool FilterLoves = false;

        public int ClearCacheCount { get; private set; }
        public string? ObservedFilterInsideGetTooltip { get; private set; }
        public bool ShouldThrowInGetTooltip { get; set; }
        public bool ShouldThrowInDrawHover { get; set; }

        public StructuredTextComposition? CapturedTitleSub { get; private set; }
        public Dictionary<string, StructuredTextComposition> CapturedSubstitutions { get; } = new();
        public bool WasScopeActiveInDrawHover { get; private set; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void ClearTooltipCache()
        {
            ClearCacheCount++;
            CachedTip = null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public object GetRecipeTooltip(object? items)
        {
            ObservedFilterInsideGetTooltip = Filter;
            if (ShouldThrowInGetTooltip)
                throw new InvalidOperationException("Simulated GetRecipeTooltip failure");

            CachedTip ??= new object();
            return CachedTip;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void DrawSimpleNodeHover(object? node, params string[] probeTexts)
        {
            WasScopeActiveInDrawHover = BilingualRenderScope.IsActive;
            CapturedSubstitutions.Clear();
            CapturedTitleSub = null;

            if (probeTexts != null)
            {
                foreach (string probe in probeTexts)
                {
                    if (BilingualRenderScope.TryGetScopedSubstitution(probe, out StructuredTextComposition? comp) && comp != null)
                    {
                        CapturedSubstitutions[probe] = comp;
                        CapturedTitleSub ??= comp;
                    }
                }
            }

            if (ShouldThrowInDrawHover)
                throw new InvalidOperationException("Simulated DrawSimpleNodeHover failure");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool DoesRecipeMatchFilter(FakeRecipe recipe)
        {
            if (string.IsNullOrEmpty(Filter))
                return true;

            // Simulate BetterCrafting's diacritic-sensitive FilterRegex behavior
            if (!FilterLikes && !FilterLoves && !FilterIngredients)
            {
                return recipe.DisplayName.Contains(Filter, StringComparison.OrdinalIgnoreCase);
            }

            if (FilterIngredients)
            {
                return recipe.Ingredients.Any(i => i.DisplayName.Contains(Filter, StringComparison.OrdinalIgnoreCase));
            }

            return false;
        }
    }

    private static SourceCatalog BuildViEnCatalog()
    {
        var catalog = new SourceCatalog(null, string.Empty);

        catalog.ExternalRegistry.RegisterModTranslations("Test.ViPack", new Dictionary<string, string>
        {
            ["Strings/Objects:322_Name@vi"] = "Hàng rào Gỗ",
            ["Strings/Objects:388_Name@vi"] = "Gỗ",
            ["Strings/Objects:201_Name@vi"] = "Bữa sáng Đầy đủ",
            ["Strings/Objects:194_Name@vi"] = "Trứng chiên",
            ["Strings/StringsFromCSFiles:CraftingRecipe.cs.573@vi"] = "Sữa (Bất kỳ)"
        },
        new SourceDescriptor
        {
            Id = SourceId.Parse("api:Test.ViPack:vi"),
            DisplayName = "Test VI",
            LanguageCode = "vi",
            PackId = "Test.ViPack"
        });

        catalog.ExternalRegistry.RegisterModTranslations("Test.En", new Dictionary<string, string>
        {
            ["Strings/Objects:322_Name@en"] = "Wood Fence",
            ["Strings/Objects:388_Name@en"] = "Wood",
            ["Strings/Objects:201_Name@en"] = "Complete Breakfast",
            ["Strings/Objects:194_Name@en"] = "Fried Egg",
            ["Strings/StringsFromCSFiles:CraftingRecipe.cs.573@en"] = "Milk (Any)"
        },
        new SourceDescriptor
        {
            Id = SourceId.VanillaEnglish,
            DisplayName = "English",
            LanguageCode = "en"
        });

        return catalog;
    }

    [Fact]
    public void UnsupportedShape_SkipsCleanlyWithSingleWarning()
    {
        BetterCraftingPatch.ResetStateForTests();
        var harmony = new Harmony("test.bilingual.bc.unsupported." + Guid.NewGuid().ToString("N"));
        var monitor = new FakeMonitor();

        try
        {
            Assert.False(BetterCraftingPatch.TryApplyInternal(harmony, null, monitor));
            Assert.True(BetterCraftingPatch.WarnedUnsupportedShape);
            Assert.Single(monitor.Messages);

            BetterCraftingPatch.ResetStateForTests();
            monitor.Messages.Clear();
            Assert.False(BetterCraftingPatch.TryApplyInternal(harmony, typeof(string), monitor));
            Assert.True(BetterCraftingPatch.WarnedUnsupportedShape);
            Assert.Single(monitor.Messages);
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            BetterCraftingPatch.ResetStateForTests();
        }
    }

    [Fact]
    public void RecipeTooltip_RegistersBilingualTitleAndIngredients_RespectsSecondaryFirstAndCleansScope()
    {
        BetterCraftingPatch.ResetStateForTests();
        BilingualRenderScope.Reset();

        using SourceCatalog catalog = BuildViEnCatalog();
        using var resolver = new ItemNameResolver(catalog);
        var cfg = new ModConfig
        {
            SecondaryLanguage = "vanilla:en",
            SecondaryFirst = false,
            HideDuplicateNames = true
        };
        var harmony = new Harmony("test.bilingual.bc.tooltip." + Guid.NewGuid().ToString("N"));
        var monitor = new FakeMonitor();

        try
        {
            BetterCraftingPatch.Configure(resolver, catalog, () => cfg, () => "vi", () => true);
            Assert.True(BetterCraftingPatch.TryApplyInternal(harmony, typeof(FakeBetterCraftingPage), monitor));
            Assert.True(BetterCraftingPatch.IsPatched);

            var page = new FakeBetterCraftingPage
            {
                Filter = "fence",
                hoverRecipe = new FakeRecipe
                {
                    Name = "Complete Breakfast",
                    DisplayName = "Bữa sáng Đầy đủ",
                    Stackable = true,
                    QuantityPerCraft = 2,
                    OutputItem = new FakeItem("201", "Complete Breakfast", "Bữa sáng Đầy đủ"),
                    Ingredients = new[]
                    {
                        new FakeIngredient { DisplayName = "Trứng chiên", ItemId = "(O)194" },
                        new FakeIngredient { DisplayName = "Sữa (Bất kỳ)", ItemId = "-6" }
                    }
                }
            };

            // Filter is temporarily suppressed inside GetRecipeTooltip and restored afterward
            object tip = page.GetRecipeTooltip(null);
            Assert.Null(page.ObservedFilterInsideGetTooltip);
            Assert.Equal("fence", page.Filter);

            page.DrawSimpleNodeHover(tip, "Bữa sáng Đầy đủ x2", "Trứng chiên", "Sữa (Bất kỳ)");
            Assert.True(page.WasScopeActiveInDrawHover);
            Assert.False(BilingualRenderScope.IsActive);

            Assert.Equal("Bữa sáng Đầy đủ x2\nComplete Breakfast", page.CapturedSubstitutions["Bữa sáng Đầy đủ x2"].FullText);
            Assert.Equal("Trứng chiên (Fried Egg)", page.CapturedSubstitutions["Trứng chiên"].FullText);
            Assert.Equal("Sữa / Milk (Bất kỳ)", page.CapturedSubstitutions["Sữa (Bất kỳ)"].FullText);

            // Toggling SecondaryFirst invalidates CachedTip and swaps prominence
            cfg.SecondaryFirst = true;
            int prevClears = page.ClearCacheCount;
            object tipSwapped = page.GetRecipeTooltip(null);
            Assert.True(page.ClearCacheCount > prevClears);

            page.DrawSimpleNodeHover(tipSwapped, "Bữa sáng Đầy đủ x2", "Trứng chiên", "Sữa (Bất kỳ)");
            Assert.Equal("Complete Breakfast x2\nBữa sáng Đầy đủ", page.CapturedSubstitutions["Bữa sáng Đầy đủ x2"].FullText);
            Assert.Equal("Fried Egg (Trứng chiên)", page.CapturedSubstitutions["Trứng chiên"].FullText);
            Assert.Equal("Milk / Sữa (Any)", page.CapturedSubstitutions["Sữa (Bất kỳ)"].FullText);

            // Non-recipe hover nodes (different from CachedTip) must NOT activate BilingualRenderScope
            page.DrawSimpleNodeHover(new object(), "Bữa sáng Đầy đủ x2");
            Assert.False(page.WasScopeActiveInDrawHover);

            // Exception safety: Filter and BilingualRenderScope are cleaned up via Finalizers
            page.Filter = "milk";
            page.ShouldThrowInGetTooltip = true;
            Assert.Throws<InvalidOperationException>(() => page.GetRecipeTooltip(null));
            Assert.Equal("milk", page.Filter);
            page.ShouldThrowInGetTooltip = false;

            object tipAfterErr = page.GetRecipeTooltip(null);
            page.ShouldThrowInDrawHover = true;
            Assert.Throws<InvalidOperationException>(() => page.DrawSimpleNodeHover(tipAfterErr, "Trứng chiên"));
            Assert.False(BilingualRenderScope.IsActive);
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            BetterCraftingPatch.ResetStateForTests();
            BilingualRenderScope.Reset();
        }
    }

    [Fact]
    public void RecipeSearch_MatchesSecondaryAndDiacriticInsensitiveRecipesAndIngredients()
    {
        BetterCraftingPatch.ResetStateForTests();

        using SourceCatalog catalog = BuildViEnCatalog();
        using var resolver = new ItemNameResolver(catalog);
        var cfg = new ModConfig
        {
            SecondaryLanguage = "vanilla:en",
            DiacriticInsensitiveSearch = true
        };
        var harmony = new Harmony("test.bilingual.bc.search." + Guid.NewGuid().ToString("N"));

        try
        {
            BetterCraftingPatch.Configure(resolver, catalog, () => cfg, () => "vi", () => true);
            Assert.True(BetterCraftingPatch.TryApplyInternal(harmony, typeof(FakeBetterCraftingPage)));

            var fenceRecipe = new FakeRecipe
            {
                Name = "Wood Fence",
                DisplayName = "Hàng rào Gỗ",
                OutputItem = new FakeItem("322", "Wood Fence", "Hàng rào Gỗ"),
                Ingredients = new[] { new FakeIngredient { DisplayName = "Gỗ", ItemId = "(O)388" } }
            };

            var breakfastRecipe = new FakeRecipe
            {
                Name = "Complete Breakfast",
                DisplayName = "Bữa sáng Đầy đủ",
                OutputItem = new FakeItem("201", "Complete Breakfast", "Bữa sáng Đầy đủ"),
                Ingredients = new[]
                {
                    new FakeIngredient { DisplayName = "Trứng chiên", ItemId = "(O)194" },
                    new FakeIngredient { DisplayName = "Sữa (Bất kỳ)", ItemId = "-6" }
                }
            };

            var page = new FakeBetterCraftingPage();

            // Vietnamese without diacritics (including 'đ' -> 'd')
            page.Filter = "bua sang day du";
            Assert.True(page.DoesRecipeMatchFilter(breakfastRecipe));
            Assert.False(page.DoesRecipeMatchFilter(fenceRecipe));

            // Secondary language (English)
            page.Filter = "wood fence";
            Assert.True(page.DoesRecipeMatchFilter(fenceRecipe));
            Assert.False(page.DoesRecipeMatchFilter(breakfastRecipe));

            // Ingredient mode: secondary negative category ("milk") and diacriticless Vietnamese ("trung chien")
            page.FilterIngredients = true;
            page.Filter = "milk";
            Assert.True(page.DoesRecipeMatchFilter(breakfastRecipe));
            Assert.False(page.DoesRecipeMatchFilter(fenceRecipe));

            page.Filter = "trung chien";
            Assert.True(page.DoesRecipeMatchFilter(breakfastRecipe));

            // Gift-taste filter mode must NOT match recipe/ingredient names
            page.FilterIngredients = false;
            page.FilterLoves = true;
            page.Filter = "wood fence";
            Assert.False(page.DoesRecipeMatchFilter(fenceRecipe));
            page.FilterLoves = false;
            page.FilterLikes = true;
            Assert.False(page.DoesRecipeMatchFilter(fenceRecipe));
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            BetterCraftingPatch.ResetStateForTests();
        }
    }

    [Fact]
    public void CompatBetterCrafting_AbsentAndPresent_HandlesCleanlyWithoutCrash()
    {
        BetterCraftingPatch.ResetStateForTests();
        var monitor = new FakeMonitor();

        Assert.False(BetterCraftingPatch.TryApply(null, null, null));
        Assert.False(BetterCraftingPatch.IsModLoaded);

        Assert.False(BetterCraftingPatch.TryApply(null, new FakeModRegistry("CJBok.ItemSpawner"), monitor));
        Assert.False(BetterCraftingPatch.IsModLoaded);
        Assert.Empty(monitor.Messages);

        Assert.False(BetterCraftingPatch.TryApply(null, new FakeModRegistry("leclair.bettercrafting"), monitor));
        Assert.True(BetterCraftingPatch.IsModLoaded);
        Assert.Empty(monitor.Messages);

        BetterCraftingPatch.InvalidateCaches();
        BetterCraftingPatch.ResetStateForTests();
    }
}
