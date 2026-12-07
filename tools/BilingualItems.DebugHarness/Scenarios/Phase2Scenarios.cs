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
