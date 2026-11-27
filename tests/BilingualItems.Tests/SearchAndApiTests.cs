using System.Reflection;
using System.Text;
using BilingualItems.Core.Resolution;
using BilingualItems.Core.Sources;
using BilingualItems.Patches;
using BilingualItems.PublicApi;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using Xunit;

namespace BilingualItems.Tests;

public sealed class SearchAndApiTests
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

    private sealed class FakeSearchBox
    {
        public string Text { get; set; } = string.Empty;
    }

    private sealed class FakeSpawnableItem
    {
        public Item? Item { get; init; }
        public string Name { get; init; } = string.Empty;
        public string DisplayName { get; init; } = string.Empty;
        public string Id { get; init; } = string.Empty;
        public string QualifiedItemId { get; init; } = string.Empty;
    }

    private sealed class FakeItemMenu
    {
        public FakeSearchBox SearchBox = new();
        public List<FakeSpawnableItem> SourceItems { get; } = new();
        public bool ShouldThrow { get; set; }

        public IEnumerable<FakeSpawnableItem> SearchItems()
        {
            if (ShouldThrow)
                throw new InvalidOperationException("Simulated CJB search failure");

            string q = SearchBox.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(q))
                return SourceItems;

            return SourceItems.Where(i =>
                i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                i.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase));
        }
    }

    private sealed class FakeListReturnMenu
    {
        public FakeSearchBox SearchBox = new();
        public List<FakeSpawnableItem> SearchItems() => new();
    }

    private sealed class ThrowingItem : StardewValley.Object
    {
        public override string DisplayName => throw new InvalidOperationException("broken modded DisplayName");
        public override string Name => throw new InvalidOperationException("broken modded Name");
    }

    private static SourceCatalog BuildTestCatalog()
    {
        var catalog = new SourceCatalog(null, string.Empty);

        catalog.ExternalRegistry.RegisterModTranslations("Test.ViPack", new Dictionary<string, string>
        {
            ["Strings/Objects:24_Name@vi"] = "Củ cải trắng",
            ["Strings/Objects:128_Name@vi"] = "Cá nóc",
            ["Strings/Objects:390_Name@vi"] = "Đá",
            ["Strings/Objects:433_Name@vi"] = "Hạt cà phê"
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
            ["Strings/Objects:24_Name@en"] = "Parsnip",
            ["Strings/Objects:128_Name@en"] = "Pufferfish",
            ["Strings/Objects:390_Name@en"] = "Stone",
            ["Strings/Objects:433_Name@en"] = "Coffee Bean",
            ["Strings/Objects:258_Name@en"] = "Blueberry"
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
    public void RemoveDiacritics_NormalizesVietnameseDStrokeAndFormD()
    {
        Assert.Equal("Cu cai trang", SearchMatcher.RemoveDiacritics("Củ cải trắng"));
        Assert.Equal("Da mat trang", SearchMatcher.RemoveDiacritics("Đá mặt trăng"));
        Assert.Equal("dau do", SearchMatcher.RemoveDiacritics("đậu đỏ".Normalize(NormalizationForm.FormD)));
        Assert.Equal(string.Empty, SearchMatcher.RemoveDiacritics(null));
        Assert.Equal(string.Empty, SearchMatcher.RemoveDiacritics(string.Empty));
    }

    [Fact]
    public void MatchesText_RespectsDiacriticFlagAndBlankQueries()
    {
        Assert.True(SearchMatcher.MatchesText("Cá nóc", "ca noc", ignoreDiacritics: true));
        Assert.True(SearchMatcher.MatchesText("Đá cuội", "da cuoi", ignoreDiacritics: true));
        Assert.False(SearchMatcher.MatchesText("Cá nóc", "ca noc", ignoreDiacritics: false));
        Assert.True(SearchMatcher.MatchesText("Cá nóc", "Cá", ignoreDiacritics: false));
        Assert.True(SearchMatcher.MatchesText("Parsnip", "   ", ignoreDiacritics: true));
        Assert.False(SearchMatcher.MatchesText(null, "parsnip", ignoreDiacritics: true));
        Assert.False(SearchMatcher.MatchesText("Parsnip", null, ignoreDiacritics: true));
    }

    [Fact]
    public void GenerateSearchTerms_ProducesDistinctPrimarySecondaryAndNormalizedForms()
    {
        IReadOnlyList<string> terms = SearchMatcher.GenerateSearchTerms("Củ cải trắng", "Parsnip", includeNormalized: true);

        Assert.Contains("Củ cải trắng", terms);
        Assert.Contains("Cu cai trang", terms);
        Assert.Contains("Parsnip", terms);
        Assert.Equal(3, terms.Count); // "Parsnip" normalized is identical so not duplicated

        IReadOnlyList<string> rawOnly = SearchMatcher.GenerateSearchTerms("Cá nóc", "Pufferfish", includeNormalized: false);
        Assert.Equal(2, rawOnly.Count);
        Assert.DoesNotContain("Ca noc", rawOnly);
    }

    [Fact]
    public void MatchesItem_MatchesDisplayNameInternalNameResolvedNamesAndIds()
    {
        using SourceCatalog catalog = BuildTestCatalog();
        using var resolver = new ItemNameResolver(catalog);
        var cfg = new ModConfig { SecondaryLanguage = "api:Test.ViPack:vi", DiacriticInsensitiveSearch = true };
        var item = new FakeItem("24", "Parsnip", "Parsnip");

        Assert.True(SearchMatcher.MatchesItem(item, "Parsnip", "Parsnip", "24", "(O)24", "cu cai", resolver, catalog, cfg));
        Assert.True(SearchMatcher.MatchesItem(item, "Parsnip", "Parsnip", "24", "(O)24", "24", resolver, catalog, cfg));
        Assert.True(SearchMatcher.MatchesItem(item, "Parsnip", "Parsnip", "24", "(O)24", "(O)24", resolver, catalog, cfg));
        Assert.True(SearchMatcher.MatchesItem(null, "Stone", "Đá", "390", "(O)390", "da", resolver, catalog, cfg));
        Assert.False(SearchMatcher.MatchesItem(item, "Parsnip", "Parsnip", "24", "(O)24", "Blueberry", resolver, catalog, cfg));
    }

    [Fact]
    public void CompatCjb_FakeTypeReflection_FiltersBilingualAndRestoresSearchBoxOnException()
    {
        Compat_CjbAndBetterCrafting.ResetStateForTests();
        using SourceCatalog catalog = BuildTestCatalog();
        using var resolver = new ItemNameResolver(catalog);
        var cfg = new ModConfig { SecondaryLanguage = "api:Test.ViPack:vi", DiacriticInsensitiveSearch = true };
        var harmony = new Harmony("test.bilingual.cjb." + Guid.NewGuid().ToString("N"));
        var monitor = new FakeMonitor();

        try
        {
            Compat_CjbAndBetterCrafting.Configure(resolver, catalog, () => cfg, () => true);

            // Unsupported shape fails gracefully without throwing
            Assert.False(Compat_CjbAndBetterCrafting.TryApplyInternal(harmony, typeof(string), typeof(FakeSpawnableItem), monitor));
            Assert.True(Compat_CjbAndBetterCrafting.WarnedUnsupportedShape);
            Compat_CjbAndBetterCrafting.ResetStateForTests();
            Compat_CjbAndBetterCrafting.Configure(resolver, catalog, () => cfg, () => true);

            // Non-assignable List<SpawnableItem> return type must be skipped safely
            Assert.False(Compat_CjbAndBetterCrafting.TryApplyInternal(harmony, typeof(FakeListReturnMenu), typeof(FakeSpawnableItem), monitor));
            Assert.True(Compat_CjbAndBetterCrafting.WarnedUnsupportedShape);
            Compat_CjbAndBetterCrafting.ResetStateForTests();
            Compat_CjbAndBetterCrafting.Configure(resolver, catalog, () => cfg, () => true);

            bool patched = Compat_CjbAndBetterCrafting.TryApplyInternal(harmony, typeof(FakeItemMenu), typeof(FakeSpawnableItem), monitor);
            Assert.True(patched);
            Assert.True(Compat_CjbAndBetterCrafting.IsCjbPatched);

            var menu = new FakeItemMenu();
            menu.SourceItems.Add(new FakeSpawnableItem
            {
                Item = new FakeItem("24", "Parsnip", "Parsnip"),
                Name = "Parsnip",
                DisplayName = "Parsnip",
                Id = "24",
                QualifiedItemId = "(O)24"
            });
            menu.SourceItems.Add(new FakeSpawnableItem
            {
                Item = new FakeItem("390", "Stone", "Stone"),
                Name = "Stone",
                DisplayName = "Stone",
                Id = "390",
                QualifiedItemId = "(O)390"
            });

            menu.SearchBox.Text = "cu cai";
            var results = menu.SearchItems().ToList();
            Assert.Single(results);
            Assert.Equal("24", results[0].Id);
            Assert.Equal("cu cai", menu.SearchBox.Text);

            // Exception inside SearchItems must still restore SearchBox.Text via Finalizer
            menu.ShouldThrow = true;
            menu.SearchBox.Text = "da";
            Assert.Throws<InvalidOperationException>(() => menu.SearchItems().ToList());
            Assert.Equal("da", menu.SearchBox.Text);
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            Compat_CjbAndBetterCrafting.ResetStateForTests();
        }
    }

    [Fact]
    public void CompatBetterCrafting_AbsentAndPresent_HandlesCleanlyWithoutCrash()
    {
        Compat_CjbAndBetterCrafting.ResetStateForTests();
        var monitor = new FakeMonitor();

        Assert.False(Compat_CjbAndBetterCrafting.TryCheckBetterCrafting(null, null));
        Assert.False(Compat_CjbAndBetterCrafting.IsBetterCraftingLoaded);

        Assert.False(Compat_CjbAndBetterCrafting.TryCheckBetterCrafting(new FakeModRegistry("CJBok.ItemSpawner"), monitor));
        Assert.False(Compat_CjbAndBetterCrafting.IsBetterCraftingLoaded);
        Assert.Empty(monitor.Messages);

        Assert.True(Compat_CjbAndBetterCrafting.TryCheckBetterCrafting(new FakeModRegistry("leclair.bettercrafting"), monitor));
        Assert.True(Compat_CjbAndBetterCrafting.IsBetterCraftingLoaded);
        Assert.Single(monitor.Messages);

        Compat_CjbAndBetterCrafting.ResetStateForTests();
    }

    [Fact]
    public void BilingualItemsApi_ContractMatchesSearchNamesTermsAndSources()
    {
        using SourceCatalog catalog = BuildTestCatalog();
        using var resolver = new ItemNameResolver(catalog);
        var cfg = new ModConfig
        {
            SecondaryLanguage = "api:Test.ViPack:vi",
            DiacriticInsensitiveSearch = true,
            FallbackToVanillaEnglish = true,
            HideDuplicateNames = true
        };

        IBilingualItemsApi api = new BilingualItemsApi(resolver, catalog, () => cfg, () => "en");

        var pufferfish = new FakeItem("128", "Pufferfish", "Pufferfish");
        var blueberry = new FakeItem("258", "Blueberry", "Blueberry");

        Assert.True(api.Matches(pufferfish, "ca noc"));
        Assert.False(api.Matches(pufferfish, "ca noc", ignoreDiacritics: false));
        Assert.True(api.Matches(pufferfish, "Puffer"));

        (string primary, string? secondary) = api.GetNames(pufferfish);
        Assert.Equal("Pufferfish", primary);
        Assert.Equal("Cá nóc", secondary);

        // Fallback to English when missing in VI pack, then duplicate suppressed when primary == secondary
        (string bbPrimary, string? bbSecondary) = api.GetNames(blueberry);
        Assert.Equal("Blueberry", bbPrimary);
        Assert.Null(bbSecondary);

        IReadOnlyList<string> terms = api.GetSearchTerms(pufferfish);
        Assert.Contains("Pufferfish", terms);
        Assert.Contains("Cá nóc", terms);
        Assert.Contains("Ca noc", terms);

        Assert.Equal("Củ cải trắng", api.GetSecondaryName("(O)24"));
        Assert.Equal("Blueberry", api.GetSecondaryName("(O)258"));
        Assert.Null(api.GetSecondaryName("(O)258", "api:Test.ViPack:vi"));
        Assert.Equal("Parsnip", api.GetSecondaryName("(O)24", "vanilla:en"));

        IReadOnlyList<string> sources = api.GetAvailableSourceIds();
        Assert.Contains("api:Test.ViPack:vi", sources);
        Assert.Contains("vanilla:en", sources);

        // Broken modded item getters must not crash Matches API
        var brokenItem = new ThrowingItem();
        Assert.True(api.Matches(brokenItem, ""));
        Assert.False(api.Matches(brokenItem, "Parsnip"));
    }
}
