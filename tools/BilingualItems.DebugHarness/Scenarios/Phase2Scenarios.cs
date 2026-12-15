using System.Collections;
using System.Reflection;
using BilingualItems.DebugHarness.Input;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Tools;

namespace BilingualItems.DebugHarness.Scenarios;

public static class Phase2Scenarios
{
    public static IEnumerable<ISurfaceScenario> CreateAll()
    {
        yield return new MovieConcessionShopScenario();
        yield return new CollectionsPageScenario(CollectionsPage.organicsTab, "08a_collections_shipped", "CollectionsPage Shipped tab (Pipeline B)");
        yield return new CollectionsPageScenario(CollectionsPage.fishTab, "08b_collections_fish", "CollectionsPage Fish tab (Pipeline B)");
        yield return new CollectionsPageScenario(CollectionsPage.archaeologyTab, "08c_collections_artifacts", "CollectionsPage Artifacts tab (Pipeline B)");
        yield return new CollectionsPageScenario(CollectionsPage.mineralsTab, "08d_collections_minerals", "CollectionsPage Minerals tab (Pipeline B)");
        yield return new CollectionsPageScenario(CollectionsPage.cookingTab, "08e_collections_cooking", "CollectionsPage Cooking tab");
        yield return new JunimoNoteOverviewScenario();
        yield return new JunimoNoteBundleScenario();
        yield return new MuseumMenuScenario();
        yield return new MuseumPlaqueScenario();
        yield return new GeodeMenuScenario(hoverInventory: true);
        yield return new GeodeMenuScenario(hoverInventory: false);
        yield return new StorageContainerScenario();
        yield return new QuestContainerScenario();
        yield return new CarpenterMenuScenario("Robin", "14a_carpenter_robin");
        yield return new CarpenterMenuScenario("Wizard", "14b_carpenter_wizard");
        yield return new PowersTabScenario();
        yield return new FishingRodPopupScenario("16_fishing_rod_popup", "(O)163", "FishingRod Legend popup (composited only)");
        yield return new FishingRodPopupScenario("16b_fishing_rod_long_name", "(O)898", "FishingRod Son of Crimsonfish long-name popup (composited only)");
        yield return new MasteryTrackerScenario(-1, "17a_mastery_pedestal");
        yield return new MasteryTrackerScenario(0, "17b_mastery_farming");
        yield return new MasteryTrackerScenario(1, "17c_mastery_fishing");
        yield return new MasteryTrackerScenario(2, "17d_mastery_foraging");
        yield return new MasteryTrackerScenario(3, "17e_mastery_mining");
        yield return new MasteryTrackerScenario(4, "17f_mastery_combat");
        yield return new PondQueryScenario();
        yield return new CompatDetectionScenario();
        yield return new BetterCraftingScenario("19b_better_crafting_crafting", cooking: false, hoverInventory: false);
        yield return new BetterCraftingScenario("19c_better_crafting_cooking", cooking: true, hoverInventory: false);
        yield return new BetterCraftingScenario("19d_better_crafting_inventory", cooking: false, hoverInventory: true);
        yield return new BetterCraftingScenario("19e_better_crafting_search", cooking: true, hoverInventory: false, searchFilter: "bua sang day du");
        yield return new TailoringMenuScenario();
        yield return new DyeMenuScenario();
        yield return new ForgeMenuScenario();
        yield return new SpecialOrdersBoardScenario(string.Empty, "23a_special_orders_town", "SpecialOrdersBoard town quest board");
        yield return new SpecialOrdersBoardScenario("Qi", "23b_special_orders_qi", "SpecialOrdersBoard Qi Walnut Room board");
        yield return new ShopStorageCatalogueScenario();
    }

    private sealed class MovieConcessionShopScenario : ISurfaceScenario
    {
        public string Id => "07_shop_movie_concession";
        public string Phase => "P2";
        public string Description => "ShopMenu MovieConcession non-Item ISalable hover (Phase 3)";

        public void Open(ScenarioContext ctx)
        {
            List<ISalable> concessions = MovieTheater.GetConcessions().Values.Cast<ISalable>().ToList();
            Game1.activeClickableMenu = new ShopMenu("Concessions", concessions);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is ShopMenu shop && shop.forSaleButtons.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, shop.forSaleButtons[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class CollectionsPageScenario : ISurfaceScenario
    {
        private readonly int _tab;
        public string Id { get; }
        public string Phase => "P2";
        public string Description { get; }

        public CollectionsPageScenario(int tab, string id, string description)
        {
            _tab = tab;
            Id = id;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            switch (_tab)
            {
                case CollectionsPage.organicsTab:
                    if (Game1.player.basicShipped.TryAdd("24", 1))
                        ctx.AddedShippedKeys.Add("24");
                    break;
                case CollectionsPage.fishTab:
                    if (Game1.player.fishCaught.TryAdd("(O)163", new[] { 1, 50 }))
                        ctx.AddedFishCaughtKeys.Add("(O)163");
                    break;
                case CollectionsPage.archaeologyTab:
                    ctx.EnsureTemporaryMuseumDonation("96"); // Dwarf Scroll I
                    break;
                case CollectionsPage.mineralsTab:
                    ctx.EnsureTemporaryMuseumDonation("538"); // Alamite
                    break;
                case CollectionsPage.cookingTab:
                    ctx.UnlockAllCookingRecipes();
                    if (Game1.player.recipesCooked.TryAdd("194", 1))
                        ctx.AddedRecipesCookedKeys.Add("194");
                    break;
            }

            var gm = new GameMenu(GameMenu.collectionsTab, playOpeningSound: false);
            if (gm.pages.Count > GameMenu.collectionsTab && gm.pages[GameMenu.collectionsTab] is CollectionsPage cp)
            {
                cp.currentTab = _tab;
                cp.currentPage = 0;
            }
            Game1.activeClickableMenu = gm;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is GameMenu gm && gm.pages.Count > GameMenu.collectionsTab && gm.pages[GameMenu.collectionsTab] is CollectionsPage cp)
            {
                cp.currentTab = _tab;
                cp.currentPage = 0;
                if (cp.collections.TryGetValue(cp.currentTab, out var pages) && pages.Count > 0)
                {
                    ClickableTextureComponent? unlocked = pages[0].FirstOrDefault(c =>
                    {
                        string[] parts = ArgUtility.SplitBySpace(c.name);
                        return parts.Length > 1 && bool.TryParse(parts[1], out bool isUnlocked) && isUnlocked;
                    }) ?? pages[0].FirstOrDefault();
                    SyntheticCursorController.HoverComponent(activeMenu, unlocked);
                }
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class JunimoNoteOverviewScenario : ISurfaceScenario
    {
        public string Id => "09a_junimo_note_overview";
        public string Phase => "P2";
        public string Description => "JunimoNoteMenu area overview (Pipeline B)";

        public void Open(ScenarioContext ctx)
        {
            Game1.activeClickableMenu = new JunimoNoteMenu(fromGameMenu: true, area: 0);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is JunimoNoteMenu jn && jn.bundles.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, jn.bundles[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class JunimoNoteBundleScenario : ISurfaceScenario
    {
        public string Id => "09b_junimo_note_bundle";
        public string Phase => "P2";
        public string Description => "JunimoNoteMenu singleBundleMenu ingredient hover (Pipeline B)";

        public void Open(ScenarioContext ctx)
        {
            var overview = new JunimoNoteMenu(fromGameMenu: true, area: 0);
            if (overview.bundles.Count > 0)
                Game1.activeClickableMenu = new JunimoNoteMenu(overview.bundles[0], "LooseSprites\\JunimoNote");
            else
                Game1.activeClickableMenu = overview;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is JunimoNoteMenu jn)
            {
                ClickableTextureComponent? target = jn.ingredientList.FirstOrDefault() ?? jn.ingredientSlots.FirstOrDefault();
                SyntheticCursorController.HoverComponent(activeMenu, target);
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class MuseumMenuScenario : ISurfaceScenario
    {
        public string Id => "10_museum_menu";
        public string Phase => "P2";
        public string Description => "MuseumMenu inventory hover (Pipeline B)";

        public void Open(ScenarioContext ctx)
        {
            ctx.BackupLocation = Game1.currentLocation;
            LibraryMuseum museum = Game1.RequireLocation<LibraryMuseum>("ArchaeologyHouse");
            Game1.currentLocation = museum;

            Item? candidate = ctx.FindOrTemporarilyUndonateMuseumItem(museum);
            candidate ??= ItemRegistry.Create("(O)96");

            ctx.BackupAndSetInventorySlot(0, candidate);
            var mm = new MuseumMenu(museum.isItemSuitableForDonation)
            {
                fadeTimer = 0,
                fadeIntoBlack = false,
                blackFadeAlpha = 0f,
                state = MuseumMenu.placingInMuseumState
            };
            ctx.Notes = $"Item={candidate.QualifiedItemId} ({candidate.DisplayName}), suitable={museum.isItemSuitableForDonation(candidate)}";
            Game1.activeClickableMenu = mm;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is MuseumMenu mm && mm.inventory?.inventory.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, mm.inventory.inventory[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class MuseumPlaqueScenario : ISurfaceScenario
    {
        public string Id => "11_museum_plaque";
        public string Phase => "P2";
        public string Description => "LibraryMuseum shelf plaque DialogueBox + SpriteText (Pipeline B)";

        public void Open(ScenarioContext ctx)
        {
            LibraryMuseum museum = Game1.RequireLocation<LibraryMuseum>("ArchaeologyHouse");
            Vector2 tile;
            if (museum.museumPieces.Count() > 0)
            {
                tile = museum.museumPieces.Keys.First();
            }
            else
            {
                tile = new Vector2(26, 5);
                museum.museumPieces[tile] = "96";
                ctx.AddedMuseumTiles.Add(tile);
            }

            museum.checkAction(new xTile.Dimensions.Location((int)tile.X, (int)tile.Y), Game1.viewport, Game1.player);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is DialogueBox db)
            {
                db.transitioning = false;
                db.finishTyping();
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class GeodeMenuScenario : ISurfaceScenario
    {
        private readonly bool _hoverInventory;

        public GeodeMenuScenario(bool hoverInventory = true)
        {
            _hoverInventory = hoverInventory;
        }

        public string Id => _hoverInventory ? "12_geode_menu" : "12b_geode_treasure_unhovered";
        public string Phase => "P2";
        public string Description => _hoverInventory
            ? "GeodeMenu inventory hover + cracked treasure (Pipeline B)"
            : "GeodeMenu cracked geodeTreasure label on anvil without tooltip overlay (Pipeline B)";

        public void Open(ScenarioContext ctx)
        {
            ctx.BackupAndSetInventorySlot(0, ItemRegistry.Create("(O)535", 3)); // Geode
            var gm = new GeodeMenu
            {
                geodeTreasure = ItemRegistry.Create("(O)538"), // Alamite
                geodeAnimationTimer = 0,
                delayBeforeShowArtifactTimer = 0f
            };
            gm.geodeSpot.item = ItemRegistry.Create("(O)535");
            Game1.activeClickableMenu = gm;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is GeodeMenu gm)
            {
                if (_hoverInventory && gm.inventory?.inventory.Count > 0)
                    SyntheticCursorController.HoverComponent(activeMenu, gm.inventory.inventory[0]);
                else
                    SyntheticCursorController.HoverComponent(activeMenu, gm.geodeSpot);
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class StorageContainerScenario : ISurfaceScenario
    {
        public string Id => "13a_storage_container";
        public string Phase => "P2";
        public string Description => "StorageContainer grange-style inventory hover (Pipeline B)";

        public void Open(ScenarioContext ctx)
        {
            var items = new List<Item> { ItemRegistry.Create("(O)74"), ItemRegistry.Create("(O)24"), ItemRegistry.Create("(O)163") };
            Game1.activeClickableMenu = new StorageContainer(items, 9, 3);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is StorageContainer sc && sc.ItemsToGrabMenu?.inventory.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, sc.ItemsToGrabMenu.inventory[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class QuestContainerScenario : ISurfaceScenario
    {
        public string Id => "13b_quest_container";
        public string Phase => "P2";
        public string Description => "QuestContainerMenu special-order drop box hover (Pipeline B)";

        public void Open(ScenarioContext ctx)
        {
            var items = new List<Item>
            {
                ItemRegistry.Create("(O)388", 10),
                ItemRegistry.Create("(O)390", 10),
                ItemRegistry.Create("(O)335", 5)
            };
            Game1.activeClickableMenu = new QuestContainerMenu(items, rows: 1);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is QuestContainerMenu qc && qc.ItemsToGrabMenu?.inventory.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, qc.ItemsToGrabMenu.inventory[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class CarpenterMenuScenario : ISurfaceScenario
    {
        private readonly string _builder;
        private readonly string _id;

        public string Id => _id;
        public string Phase => "P2";
        public string Description => $"CarpenterMenu ({_builder}, readOnly=true) ingredients list (Pipeline C)";

        public CarpenterMenuScenario(string builder, string id)
        {
            _builder = builder;
            _id = id;
        }

        public void Open(ScenarioContext ctx)
        {
            Game1.activeClickableMenu = new CarpenterMenu(_builder, Game1.getFarm())
            {
                readOnly = true
            };
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is DialogueBox db)
            {
                db.transitioning = false;
                db.finishTyping();
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class PowersTabScenario : ISurfaceScenario
    {
        public string Id => "15_powers_tab";
        public string Phase => "P2";
        public string Description => "GameMenu PowersTab hover (PowersTabPatch)";

        public void Open(ScenarioContext ctx)
        {
            ctx.BackupHasClubCard = Game1.player.hasClubCard;
            ctx.BackupCanUnderstandDwarves = Game1.player.canUnderstandDwarves;
            Game1.player.hasClubCard = true;
            Game1.player.canUnderstandDwarves = true;
            ctx.BackupAndSetStat("Book_PriceCatalogue", 1);
            Game1.activeClickableMenu = new GameMenu(GameMenu.powersTab, playOpeningSound: false);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is GameMenu gm && gm.pages.Count > GameMenu.powersTab && gm.pages[GameMenu.powersTab] is PowersTab pt)
            {
                ClickableTextureComponent? unlockedPower = pt.powers?.FirstOrDefault()?.FirstOrDefault(p => p.drawShadow)
                    ?? pt.powers?.FirstOrDefault()?.FirstOrDefault();
                SyntheticCursorController.HoverComponent(activeMenu, unlockedPower);
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class FishingRodPopupScenario : ISurfaceScenario
    {
        private readonly string _fishQualifiedId;
        private FishingRod? _tempRod;

        public string Id { get; }
        public string Phase => "P2";
        public string Description { get; }
        public bool CaptureUiLayer => false;

        public FishingRodPopupScenario(string id, string fishQualifiedId, string description)
        {
            Id = id;
            _fishQualifiedId = fishQualifiedId;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            Game1.activeClickableMenu = null;
            ctx.BackupToolIndex = Game1.player.CurrentToolIndex;
            ctx.BackupAndSetInventorySlot(0, new FishingRod());
            Game1.player.CurrentToolIndex = 0;

            _tempRod = Game1.player.CurrentTool as FishingRod;
            if (_tempRod != null)
            {
                _tempRod.lastUser = Game1.player;
                _tempRod.whichFish = ItemRegistry.GetMetadata(_fishQualifiedId);
                _tempRod.fishSize = 50;
                _tempRod.numberOfFishCaught = 1;
                _tempRod.fromFishPond = false;
                _tempRod.fishCaught = true;
            }
            ctx.Notes = "World-layer popup (CaptureUiLayer=false): inspect *_composited.png";
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is DialogueBox db)
            {
                db.transitioning = false;
                db.finishTyping();
            }
        }

        public void Teardown(ScenarioContext ctx)
        {
            if (_tempRod != null)
            {
                _tempRod.fishCaught = false;
                _tempRod = null;
            }
            ctx.RestoreAll();
        }
    }

    private sealed class MasteryTrackerScenario : ISurfaceScenario
    {
        private readonly int _whichSkill;
        private readonly string _id;

        public string Id => _id;
        public string Phase => "P2";
        public string Description => $"MasteryTrackerMenu({_whichSkill}) rewards display (Phase 3)";

        public MasteryTrackerScenario(int whichSkill, string id)
        {
            _whichSkill = whichSkill;
            _id = id;
        }

        public void Open(ScenarioContext ctx)
        {
            Game1.activeClickableMenu = new MasteryTrackerMenu(_whichSkill);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is DialogueBox db)
            {
                db.transitioning = false;
                db.finishTyping();
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class PondQueryScenario : ISurfaceScenario
    {
        public string Id => "18_pond_query";
        public string Phase => "P2";
        public string Description => "PondQueryMenu synthetic FishPond with fetch quest (Phase 3)";

        public void Open(ScenarioContext ctx)
        {
            var pond = new FishPond(Vector2.Zero);
            pond.fishType.Value = "698"; // Sturgeon
            pond.currentOccupants.Value = 3;
            pond.maxOccupants.Value = 3;
            pond.neededItem.Value = ItemRegistry.Create("(O)68"); // Quartz
            pond.neededItemCount.Value = 1;
            Game1.activeClickableMenu = new PondQueryMenu(pond);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is DialogueBox db)
            {
                db.transitioning = false;
                db.finishTyping();
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class CompatDetectionScenario : ISurfaceScenario
    {
        public string Id => "19_compat_status";
        public string Phase => "P2";
        public string Description => "Open CJB Item Spawner ItemMenu with bilingual search ('parsnip') & hover tooltip";

        public void Open(ScenarioContext ctx)
        {
            bool hasCjb = ctx.Helper.ModRegistry.IsLoaded("CJBok.ItemSpawner");
            bool hasBc = ctx.Helper.ModRegistry.IsLoaded("leclair.bettercrafting");
            ctx.Notes = $"CJBok.ItemSpawner={hasCjb}, leclair.bettercrafting={hasBc}";

            if (!hasCjb)
            {
                ctx.SkipCapture = true;
                ctx.SkipReason = "CJBok.ItemSpawner is not loaded.";
                return;
            }

            try
            {
                IModInfo? modInfo = ctx.Helper.ModRegistry.Get("CJBok.ItemSpawner");
                object? modInstance = modInfo?.GetType()
                    .GetProperty("Mod", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?.GetValue(modInfo);

                MethodInfo? buildMenuMethod = modInstance?.GetType()
                    .GetMethod("BuildMenu", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

                if (modInstance != null && buildMenuMethod != null && buildMenuMethod.GetParameters().Length == 0 &&
                    buildMenuMethod.Invoke(modInstance, null) is IClickableMenu cjbMenu)
                {
                    Game1.activeClickableMenu = cjbMenu;
                    return;
                }

                ctx.SkipCapture = true;
                ctx.SkipReason = "Could not invoke CJBItemSpawner.ModEntry.BuildMenu() via reflection.";
            }
            catch (Exception ex)
            {
                ctx.SkipCapture = true;
                ctx.SkipReason = $"Failed opening CJB Item Spawner menu: {ex.Message}";
            }
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu == null)
                return;

            try
            {
                Type menuType = activeMenu.GetType();
                object? searchBox = menuType.GetField("SearchBox", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(activeMenu);
                PropertyInfo? textProp = searchBox?.GetType().GetProperty("Text", BindingFlags.Instance | BindingFlags.Public);
                MethodInfo? resetMethod = menuType.GetMethod("ResetItemView", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (searchBox != null && textProp != null && textProp.CanWrite)
                {
                    void ApplyCjbSearch(string query)
                    {
                        textProp.SetValue(searchBox, query);
                        if (resetMethod != null)
                        {
                            ParameterInfo[] ps = resetMethod.GetParameters();
                            object?[] args = ps
                                .Select(p => p.HasDefaultValue
                                    ? p.DefaultValue
                                    : (p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null))
                                .ToArray();
                            resetMethod.Invoke(activeMenu, args);
                        }
                    }

                    ApplyCjbSearch("cu cai");
                    int diacriticCount = (activeMenu as ItemGrabMenu)?.ItemsToGrabMenu?.actualInventory?.Count ?? -1;

                    ApplyCjbSearch("parsnip");
                    int parsnipCount = (activeMenu as ItemGrabMenu)?.ItemsToGrabMenu?.actualInventory?.Count ?? -1;

                    if (parsnipCount == 0 && diacriticCount > 0)
                        ApplyCjbSearch("cu cai");

                    ctx.Notes = $"{ctx.Notes}; search('cu cai')={diacriticCount}, search('parsnip')={parsnipCount}";
                }

                ClickableComponent? target = null;
                if (activeMenu is ItemGrabMenu grab)
                    target = grab.ItemsToGrabMenu?.inventory.FirstOrDefault();

                if (target == null && activeMenu is MenuWithInventory mwi)
                    target = mwi.inventory?.inventory.FirstOrDefault();

                if (target != null)
                    SyntheticCursorController.HoverComponent(activeMenu, target);
            }
            catch (Exception ex)
            {
                ctx.Notes = $"{ctx.Notes}; CJB hover fallback: {ex.Message}";
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class BetterCraftingScenario : ISurfaceScenario
    {
        private readonly string _id;
        private readonly bool _cooking;
        private readonly bool _hoverInventory;
        private readonly string? _searchFilter;

        public BetterCraftingScenario(string id, bool cooking, bool hoverInventory, string? searchFilter = null)
        {
            _id = id;
            _cooking = cooking;
            _hoverInventory = hoverInventory;
            _searchFilter = searchFilter;
        }

        public string Id => _id;
        public string Phase => "P2";
        public string Description => _searchFilter != null
            ? $"BetterCrafting search filter ('{_searchFilter}') & bilingual tooltip hover"
            : (_hoverInventory
                ? "BetterCrafting inventory item tooltip hover"
                : (_cooking
                    ? "BetterCrafting cooking menu recipe & ingredient tooltip hover"
                    : "BetterCrafting crafting menu recipe & ingredient tooltip hover"));

        public void Open(ScenarioContext ctx)
        {
            if (!ctx.Helper.ModRegistry.IsLoaded("leclair.bettercrafting"))
            {
                ctx.SkipCapture = true;
                ctx.SkipReason = "leclair.bettercrafting is not loaded.";
                return;
            }

            if (_cooking)
            {
                ctx.UnlockAllCookingRecipes();
                ctx.BackupAndSetInventorySlot(0, ItemRegistry.Create("(O)176", 5)); // Egg
                ctx.BackupAndSetInventorySlot(1, ItemRegistry.Create("(O)184", 5)); // Milk
            }
            else
            {
                ctx.UnlockAllCraftingRecipes();
                ctx.BackupAndSetInventorySlot(0, ItemRegistry.Create("(O)378", 25)); // Copper Ore
                ctx.BackupAndSetInventorySlot(1, ItemRegistry.Create("(O)390", 30)); // Stone
            }

            try
            {
                IModInfo? modInfo = ctx.Helper.ModRegistry.Get("leclair.bettercrafting");
                object? modInstance = modInfo?.GetType()
                    .GetProperty("Mod", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    ?.GetValue(modInfo);

                if (modInstance != null)
                {
                    Type? bcPageType = modInstance.GetType().Assembly
                        .GetType("Leclair.Stardew.BetterCrafting.Menus.BetterCraftingPage");
                    MethodInfo? staticOpen = bcPageType?
                        .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                        .FirstOrDefault(m => m.Name == "Open");
                    if (staticOpen != null)
                    {
                        object? pageResult = InvokeOpenWithNamedParams(staticOpen, null, _cooking, modInstance);
                        if (pageResult is IClickableMenu returnedPage)
                            Game1.activeClickableMenu = returnedPage;
                    }
                }

                if (Game1.activeClickableMenu == null && modInstance != null)
                {
                    MethodInfo? getApiOneArg = modInstance.GetType()
                        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                        .FirstOrDefault(m => m.Name == "GetApi" && m.GetParameters().Length == 1);
                    object? api = getApiOneArg?.Invoke(modInstance, new object?[] { modInfo });
                    MethodInfo? openMethod = api?.GetType()
                        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                        .FirstOrDefault(m => m.Name == "OpenCraftingMenu");
                    if (api != null && openMethod != null)
                    {
                        object? openResult = InvokeOpenWithNamedParams(openMethod, api, _cooking, modInstance);
                        if (Game1.activeClickableMenu == null && openResult is IClickableMenu returnedMenu)
                            Game1.activeClickableMenu = returnedMenu;
                    }
                }

                if (Game1.activeClickableMenu == null)
                {
                    ctx.SkipCapture = true;
                    ctx.SkipReason = $"BetterCraftingPage.Open did not produce a menu (modInstance={modInstance != null}).";
                }
            }
            catch (Exception ex)
            {
                Exception root = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                ctx.SkipCapture = true;
                ctx.SkipReason = $"Failed opening BetterCrafting menu: {root.GetType().Name}: {root.Message}";
            }
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu == null)
                return;

            IClickableMenu targetMenu = activeMenu is GameMenu gm ? gm.GetCurrentPage() : activeMenu;
            Type menuType = targetMenu.GetType();

            if (_hoverInventory)
            {
                if (GetMemberValue(targetMenu, menuType, "inventory") is InventoryMenu inv && inv.inventory.Count > 0)
                {
                    ClickableComponent slot0 = inv.inventory[0];
                    SyntheticCursorController.HoverComponent(activeMenu, slot0);
                    targetMenu.performHoverAction(slot0.bounds.Center.X, slot0.bounds.Center.Y);
                    object? hovItem = GetMemberValue(targetMenu, menuType, "hoverItem")
                        ?? GetMemberValue(targetMenu, menuType, "HoveredItem");
                    ctx.Notes = $"MenuType={menuType.FullName}; HoverInventorySlot0={(hovItem as Item)?.Name ?? "null"}";
                }
                return;
            }

            if (!string.IsNullOrEmpty(_searchFilter))
            {
                MethodInfo? updateFilter = menuType.GetMethod(
                    "UpdateFilter",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(string) },
                    null);
                updateFilter?.Invoke(targetMenu, new object?[] { _searchFilter });
            }

            string preferredRecipe = _cooking ? "Complete Breakfast" : "Furnace";
            ClickableTextureComponent? chosen = FindRecipeButton(targetMenu, menuType, preferredRecipe, out string? chosenRecipeName, out int candidateCount);

            if (chosen != null)
            {
                SyntheticCursorController.HoverComponent(activeMenu, chosen);
                targetMenu.performHoverAction(chosen.bounds.Center.X, chosen.bounds.Center.Y);
            }

            object? hoverRecipe = GetMemberValue(targetMenu, menuType, "hoverRecipe");
            string? finalRecipeName = hoverRecipe != null
                ? GetMemberValue(hoverRecipe, hoverRecipe.GetType(), "Name") as string
                  ?? GetMemberValue(hoverRecipe, hoverRecipe.GetType(), "name") as string
                : chosenRecipeName;

            ctx.Notes = $"MenuType={menuType.FullName}; CandidateCount={candidateCount}; HoverRecipe={finalRecipeName ?? "null"}";
        }

        private static object? InvokeOpenWithNamedParams(MethodInfo method, object? target, bool cooking, object? modInstance)
        {
            ParameterInfo[] ps = method.GetParameters();
            object?[] args = new object?[ps.Length];
            for (int i = 0; i < ps.Length; i++)
            {
                ParameterInfo p = ps[i];
                if (modInstance != null && p.ParameterType.IsInstanceOfType(modInstance))
                {
                    args[i] = modInstance;
                }
                else if (p.ParameterType == typeof(GameLocation))
                {
                    args[i] = Game1.currentLocation;
                }
                else if (p.ParameterType == typeof(bool))
                {
                    if (string.Equals(p.Name, "cooking", StringComparison.OrdinalIgnoreCase))
                        args[i] = cooking;
                    else if (string.Equals(p.Name, "standalone_menu", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(p.Name, "standaloneMenu", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(p.Name, "silent_open", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(p.Name, "silentOpen", StringComparison.OrdinalIgnoreCase))
                        args[i] = true;
                    else if (string.Equals(p.Name, "discover_containers", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(p.Name, "discoverContainers", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(p.Name, "discover_buildings", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(p.Name, "discoverBuildings", StringComparison.OrdinalIgnoreCase))
                        args[i] = false;
                    else if (p.HasDefaultValue)
                        args[i] = p.DefaultValue;
                    else
                        args[i] = false;
                }
                else if (p.HasDefaultValue)
                {
                    args[i] = p.DefaultValue;
                }
                else if (Nullable.GetUnderlyingType(p.ParameterType) != null)
                {
                    args[i] = null;
                }
                else if (p.ParameterType.IsValueType)
                {
                    args[i] = Activator.CreateInstance(p.ParameterType);
                }
            }
            return method.Invoke(target, args);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();

        private static ClickableTextureComponent? FindRecipeButton(
            IClickableMenu targetMenu,
            Type menuType,
            string preferredName,
            out string? matchedRecipeName,
            out int candidateCount)
        {
            matchedRecipeName = null;
            candidateCount = 0;

            var compMap = GetMemberValue(targetMenu, menuType, "ComponentRecipes") as System.Collections.IDictionary;
            var pageList = (GetMemberValue(targetMenu, menuType, "CurrentPage")
                ?? GetMemberValue(targetMenu, menuType, "currentPageComponents")) as System.Collections.IEnumerable;

            if (pageList != null)
            {
                ClickableTextureComponent? fallback = null;
                string? fallbackName = null;
                foreach (object? item in pageList)
                {
                    if (item is not ClickableTextureComponent btn)
                        continue;
                    if (btn.bounds.X <= 0 || btn.bounds.Y <= 0 ||
                        string.Equals(btn.hoverText, "ghosted", StringComparison.OrdinalIgnoreCase))
                        continue;

                    candidateCount++;
                    object? rec = (compMap != null && compMap.Contains(btn)) ? compMap[btn] : null;
                    if (rec == null)
                    {
                        targetMenu.performHoverAction(btn.bounds.Center.X, btn.bounds.Center.Y);
                        rec = GetMemberValue(targetMenu, menuType, "hoverRecipe");
                    }

                    string? rName = rec != null
                        ? GetMemberValue(rec, rec.GetType(), "Name") as string
                          ?? GetMemberValue(rec, rec.GetType(), "name") as string
                        : null;

                    if (fallback == null && rec != null)
                    {
                        fallback = btn;
                        fallbackName = rName;
                    }
                    if (string.Equals(rName, preferredName, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedRecipeName = rName;
                        return btn;
                    }
                }
                if (fallback != null)
                {
                    matchedRecipeName = fallbackName;
                    return fallback;
                }
            }

            return null;
        }

        private static object? GetMemberValue(object instance, Type type, string name)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            return type.GetProperty(name, flags)?.GetValue(instance)
                ?? type.GetField(name, flags)?.GetValue(instance);
        }
    }

    private sealed class TailoringMenuScenario : ISurfaceScenario
    {
        public string Id => "20_tailoring_menu";
        public string Phase => "P2";
        public string Description => "TailoringMenu sewing machine inventory & ingredient tooltip";

        public void Open(ScenarioContext ctx)
        {
            ctx.BackupAndSetInventorySlot(0, ItemRegistry.Create("(O)428", 3)); // Cloth
            ctx.BackupAndSetInventorySlot(1, ItemRegistry.Create("(O)74"));     // Prismatic Shard
            Game1.activeClickableMenu = new TailoringMenu();
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is TailoringMenu tm && tm.inventory?.inventory.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, tm.inventory.inventory[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class DyeMenuScenario : ISurfaceScenario
    {
        public string Id => "21_dye_menu";
        public string Phase => "P2";
        public string Description => "DyeMenu rainbow dye pots & inventory tooltip";

        public void Open(ScenarioContext ctx)
        {
            ctx.BackupAndSetInventorySlot(0, ItemRegistry.Create("(O)258", 5)); // Blueberry
            ctx.BackupAndSetInventorySlot(1, ItemRegistry.Create("(O)74"));     // Prismatic Shard
            Game1.activeClickableMenu = new DyeMenu();
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is DyeMenu dm && dm.inventory?.inventory.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, dm.inventory.inventory[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class ForgeMenuScenario : ISurfaceScenario
    {
        public string Id => "22_forge_menu";
        public string Phase => "P2";
        public string Description => "ForgeMenu volcano forge equipment & Cinder Shard tooltip";

        public void Open(ScenarioContext ctx)
        {
            ctx.BackupAndSetInventorySlot(0, ItemRegistry.Create("(W)4"));      // Galaxy Sword
            ctx.BackupAndSetInventorySlot(1, ItemRegistry.Create("(O)848", 20)); // Cinder Shard
            Game1.activeClickableMenu = new ForgeMenu();
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is ForgeMenu fm && fm.inventory?.inventory.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, fm.inventory.inventory[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class SpecialOrdersBoardScenario : ISurfaceScenario
    {
        private readonly string _boardType;
        private StardewValley.SpecialOrders.SpecialOrder? _rewardOrder;
        private StardewValley.SpecialOrders.Rewards.ObjectReward? _addedReward;

        public string Id { get; }
        public string Phase => "P2";
        public string Description { get; }

        public SpecialOrdersBoardScenario(string boardType, string id, string description)
        {
            _boardType = boardType;
            Id = id;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            ctx.SnapshotAvailableSpecialOrders();
            var sb = new SpecialOrdersBoard(_boardType);
            if (_boardType != "Qi")
            {
                bool hasObjectReward =
                    (sb.leftOrder?.rewards?.Any(r => r is StardewValley.SpecialOrders.Rewards.ObjectReward o && o.objectInstance != null) ?? false) ||
                    (sb.rightOrder?.rewards?.Any(r => r is StardewValley.SpecialOrders.Rewards.ObjectReward o && o.objectInstance != null) ?? false);

                if (!hasObjectReward && sb.leftOrder?.rewards != null)
                {
                    _rewardOrder = sb.leftOrder;
                    _addedReward = new StardewValley.SpecialOrders.Rewards.ObjectReward();
                    _addedReward.itemKey.Value = "74";
                    _addedReward.amount.Value = 1;
                    _rewardOrder.rewards.Add(_addedReward);
                    ctx.Notes = "Injected temporary ObjectReward (O)74 for deterministic visual check";
                }
            }
            Game1.activeClickableMenu = sb;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is SpecialOrdersBoard sb)
                SyntheticCursorController.HoverComponent(activeMenu, sb.acceptLeftQuestButton ?? sb.acceptRightQuestButton);
        }

        public void Teardown(ScenarioContext ctx)
        {
            if (_rewardOrder?.rewards != null && _addedReward != null)
                _rewardOrder.rewards.Remove(_addedReward);
            _rewardOrder = null;
            _addedReward = null;
            ctx.RestoreAll();
        }
    }

    private sealed class ShopStorageCatalogueScenario : ISurfaceScenario
    {
        public string Id => "24_shop_storage_catalogue";
        public string Phase => "P2";
        public string Description => "ShopMenu Furniture Catalogue (_isStorageShop == true) hover";

        public void Open(ScenarioContext ctx)
        {
            if (Utility.TryOpenShopMenu("Furniture Catalogue", Game1.player.currentLocation, null, null, forceOpen: true))
            {
                ctx.Notes = "ShopId=Furniture Catalogue";
            }
            else if (Utility.TryOpenShopMenu("Catalogue", Game1.player.currentLocation, null, null, forceOpen: true))
            {
                ctx.Notes = "Fallback ShopId=Catalogue";
            }
            else
            {
                ctx.Notes = "Failed to open Furniture Catalogue or Catalogue";
            }
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is ShopMenu shop && shop.forSaleButtons.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, shop.forSaleButtons[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }
}
