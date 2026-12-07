using System.Reflection;
using BilingualItems.DebugHarness.Input;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.GameData.Characters;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Objects;
using StardewValley.Quests;
using StardewValley.Tools;
using Object = StardewValley.Object;

namespace BilingualItems.DebugHarness.Scenarios;

public interface IConfigMenuApi
{
    void OpenModMenu(IManifest mod);
}

public static class MissingAndEdgeCaseScenarios
{
    public static IEnumerable<ISurfaceScenario> CreateMissingScenarios()
    {
        yield return new ConfigMenuScenario(false);
        yield return new ConfigMenuScenario(true);
        // Fixed / expanded coverage for existing partial surfaces
        yield return new JunimoNotePresentScenario();
        yield return new JunimoNoteRewardsMenuScenario();
        yield return new TailoringResultPreviewScenario();
        yield return new ForgeResultPreviewScenario();
        yield return new CraftingNegCategoryScenario("04e_crafting_neg1_veg", "-1", "CraftingPage negative-ID -1 (Vegetable Any) hover");
        yield return new CraftingNegCategoryScenario("04f_crafting_neg2_mineral", "-2", "CraftingPage negative-ID -2 (Mineral Any) hover");
        yield return new CraftingNegCategoryScenario("04g_crafting_neg3_forage", "-3", "CraftingPage negative-ID -3 (Forage Any) hover");

        // Missing UIs from Section 4
        yield return new ToolbarHoverScenario();
        yield return new SpecialShopScenario("26a_shop_desert_trade", "DesertTrade", preferBarter: true, "ShopMenu DesertTrade barter & extraItemToShowIndex hover");
        yield return new SpecialShopScenario("26b_shop_island_trade", "IslandTrade", preferBarter: true, "ShopMenu IslandTrade barter & recipe hover");
        yield return new SpecialShopScenario("26c_shop_raccoon", "Raccoon", preferBarter: true, "ShopMenu Raccoon barter hover");
        yield return new SpecialShopScenario("26d_shop_bookseller", "Bookseller", preferBarter: false, "ShopMenu Bookseller long book titles hover");
        yield return new SpecialShopScenario("26e_shop_bookseller_trade", "BooksellerTrade", preferBarter: true, "ShopMenu BooksellerTrade barter hover");
        yield return new SpecialShopScenario("26f_shop_catalogue", "Catalogue", preferBarter: false, "ShopMenu Catalogue (_isStorageShop == true) hover");
        yield return new ShippingMenuScenario();
        yield return new ItemListMenuScenario();
        yield return new LevelUpMenuScenario();
        yield return new LetterViewerMenuScenario();
        yield return new BillboardDailyQuestScenario();
        yield return new ProfileMenuScenario();
        yield return new FieldOfficeMenuScenario();
        yield return new DialogueReceiveItemScenario("34a_dialogue_item_received", "(O)74", "DialogueBox Farmer.showReceiveNewItemMessage (Prismatic Shard)");
        yield return new DialogueReceiveItemScenario("34b_dialogue_book_found", "(O)Book_Defense", "DialogueBox Farmer.showReceiveNewItemMessage (FoundABook long name)");
    }

    private sealed class ConfigMenuScenario : ISurfaceScenario
    {
        private readonly bool _scrollToBottom;
        public ConfigMenuScenario(bool scrollToBottom) => _scrollToBottom = scrollToBottom;
        public string Id => _scrollToBottom ? "gmcm_bottom" : "gmcm_top";
        public string Phase => "Audit";
        public string Description => "Bilingual Items settings and localized labels";

        public void Open(ScenarioContext ctx)
        {
            var registry = ctx.Helper.ModRegistry;
            var mod = registry.Get("Blaze.BilingualItems");
            if (!registry.IsLoaded("spacechase0.GenericModConfigMenu") || mod == null)
            {
                ctx.SkipCapture = true;
                ctx.SkipReason = "Generic Mod Config Menu and Bilingual Items must both be loaded.";
                return;
            }
            var api = registry.GetApi<IConfigMenuApi>("spacechase0.GenericModConfigMenu")
                ?? throw new InvalidOperationException("Could not bind the Generic Mod Config Menu API.");
            api.OpenModMenu(mod.Manifest);
            if (Game1.activeClickableMenu == null)
                throw new InvalidOperationException("Generic Mod Config Menu did not open.");
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (_scrollToBottom)
                activeMenu?.receiveScrollWheelAction(-12000);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    public static IEnumerable<ISurfaceScenario> CreateEdgeCaseScenarios()
    {
        // Section 5 Short & Long Item Name Matrix
        yield return new InventoryItemTooltipScenario("edge_tooltip_short_wood", "(O)388", 1, isRecipe: false, "Edge: Inventory tooltip ultra-short (O)388 Wood");
        yield return new InventoryItemTooltipScenario("edge_tooltip_short_stone", "(O)390", 1, isRecipe: false, "Edge: Inventory tooltip ultra-short (O)390 Stone");
        yield return new InventoryItemTooltipScenario("edge_tooltip_long_smoked_fish", "SMOKED_898", 1, isRecipe: false, "Edge: Inventory tooltip Smoked Son of Crimsonfish");
        yield return new InventoryItemTooltipScenario("edge_tooltip_long_book", "(O)Book_Defense", 1, isRecipe: false, "Edge: Inventory tooltip Jack Be Nimble, Jack Be Thick");
        yield return new InventoryItemTooltipScenario("edge_tooltip_long_shorts", "(O)TrimmedLuckyPurpleShorts", 1, isRecipe: false, "Edge: Inventory tooltip Trimmed Lucky Purple Shorts");
        yield return new InventoryItemTooltipScenario("edge_tooltip_long_perfection", "(BC)StatueOfTruePerfection", 1, isRecipe: false, "Edge: Inventory tooltip Statue Of True Perfection");
        yield return new InventoryItemTooltipScenario("edge_tooltip_x999_recipe", "(BC)StatueOfTruePerfection", 999, isRecipe: true, "Edge: Inventory tooltip Statue Of True Perfection x999 (Recipe)");
        yield return new InventoryItemTooltipScenario("edge_tooltip_long_rod", "(T)AdvancedIridiumRod", 1, isRecipe: false, "Edge: Inventory tooltip Advanced Iridium Rod");
        yield return new ShopLongEdgeScenario("edge_shop_sell_long_x999", sellMode: true, "Edge: ShopMenu sell hover long item x999 stack");
        yield return new ShopLongEdgeScenario("edge_shop_buy_long_rows", sellMode: false, "Edge: ShopMenu buy rows & long recipe/book tooltip");
        yield return new CraftingLongRecipeScenario("edge_crafting_long_recipe", "Edge: CraftingPage long recipe & ingredients (Pipeline C)");
        yield return new HudShortLongScenario("edge_hud_short_long", "Edge: HUDMessage short (Wood/Egg) + long (Son of Crimsonfish/Book/SmokedFish)");
        yield return new FishingRodEdgeScenario("edge_fishing_rod_short_eel", "(O)148", "Edge: FishingRod popup short (O)148 Eel (composited only)");
        yield return new FishingRodEdgeScenario("edge_fishing_rod_short_wood", "(O)388", "Edge: FishingRod popup ultra-short (O)388 Wood (composited only)");
        yield return new PondQueryLongScenario("edge_pond_query_long_fish", "Edge: PondQueryMenu long fish (898) & long fetch item (Book_Defense)");
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private static Item CreateMatrixItem(string spec, int stack = 1)
    {
        if (spec == "SMOKED_898")
        {
            Item? smoked = Utility.CreateFlavoredItem("SmokedFish", "898", 0, stack);
            if (smoked == null)
            {
                Object baseFish = ItemRegistry.Create<Object>("(O)898");
                smoked = ItemRegistry.GetObjectTypeDefinition().CreateFlavoredSmokedFish(baseFish);
                if (smoked != null)
                    smoked.Stack = stack;
            }
            return smoked ?? ItemRegistry.Create("(O)SmokedFish", stack);
        }

        if (spec == "DRIED_422")
        {
            Item? dried = Utility.CreateFlavoredItem("DriedMushrooms", "422", 0, stack);
            return dried ?? ItemRegistry.Create("(O)DriedMushrooms", stack);
        }

        if (spec == "(BC)StatueOfTruePerfection")
            return ItemRegistry.Create(ResolveBigCraftableByName("Statue Of True Perfection", "(BC)280"), stack);

        if (spec == "(O)TrimmedLuckyPurpleShorts")
            return ItemRegistry.Create(ResolveObjectOrPantsByName("Trimmed Lucky Purple Shorts", "(O)71"), stack);

        return ItemRegistry.Create(spec, stack);
    }

    private static string ResolveBigCraftableByName(string internalName, string fallbackQualifiedId)
    {
        foreach (var kvp in Game1.bigCraftableData)
        {
            if (string.Equals(kvp.Value?.Name, internalName, StringComparison.OrdinalIgnoreCase))
                return "(BC)" + kvp.Key;
        }
        return fallbackQualifiedId;
    }

    private static string ResolveObjectOrPantsByName(string internalName, string fallbackQualifiedId)
    {
        foreach (var kvp in Game1.objectData)
        {
            if (string.Equals(kvp.Value?.Name, internalName, StringComparison.OrdinalIgnoreCase))
                return "(O)" + kvp.Key;
        }
        foreach (var kvp in Game1.pantsData)
        {
            if (string.Equals(kvp.Value?.Name, internalName, StringComparison.OrdinalIgnoreCase))
                return "(P)" + kvp.Key;
        }
        return fallbackQualifiedId;
    }

    // -------------------------------------------------------------------------
    // Missing / Expanded UI Scenarios
    // -------------------------------------------------------------------------

    private sealed class JunimoNotePresentScenario : ISurfaceScenario
    {
        private bool _addedCanReadMail;

        public string Id => "09c_junimo_note_present";
        public string Phase => "Missing";
        public string Description => "JunimoNoteMenu bundle reward presentButton hover (Pipeline B)";

        public void Open(ScenarioContext ctx)
        {
            ctx.SnapshotBundleRewards();
            _addedCanReadMail = Game1.player.mailReceived.Add("canReadJunimoText");
            CommunityCenter cc = Game1.RequireLocation<CommunityCenter>("CommunityCenter");
            int targetBundle = FindFirstBundleIndexForArea(0);
            if (targetBundle >= 0)
                cc.bundleRewards[targetBundle] = true;

            Game1.activeClickableMenu = new JunimoNoteMenu(fromGameMenu: false, area: 0);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is JunimoNoteMenu jn)
            {
                if (jn.presentButton != null)
                {
                    SyntheticCursorController.HoverComponent(activeMenu, jn.presentButton);
                    ctx.Notes = "Hovered presentButton";
                }
                else
                {
                    ctx.Notes = "presentButton was null even after enabling bundleReward";
                }
            }
        }

        public void Teardown(ScenarioContext ctx)
        {
            if (_addedCanReadMail)
                Game1.player.mailReceived.Remove("canReadJunimoText");
            _addedCanReadMail = false;
            ctx.RestoreAll();
        }

        internal static int FindFirstBundleIndexForArea(int area)
        {
            string areaName = CommunityCenter.getAreaNameFromNumber(area);
            foreach (string key in Game1.netWorldState.Value.BundleData.Keys)
            {
                if (key.StartsWith(areaName + "/", StringComparison.OrdinalIgnoreCase))
                {
                    string[] parts = key.Split('/');
                    if (parts.Length > 1 && int.TryParse(parts[1], out int idx))
                        return idx;
                }
            }
            return -1;
        }
    }

    private sealed class JunimoNoteRewardsMenuScenario : ISurfaceScenario
    {
        private static readonly MethodInfo? OpenRewardsMethod =
            typeof(JunimoNoteMenu).GetMethod("openRewardsMenu", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private bool _addedCanReadMail;

        public string Id => "09d_junimo_note_rewards";
        public string Phase => "Missing";
        public string Description => "JunimoNoteMenu openRewardsMenu() ItemGrabMenu hover (Pipeline A)";

        public void Open(ScenarioContext ctx)
        {
            ctx.SnapshotBundleRewards();
            _addedCanReadMail = Game1.player.mailReceived.Add("canReadJunimoText");
            CommunityCenter cc = Game1.RequireLocation<CommunityCenter>("CommunityCenter");
            int targetBundle = JunimoNotePresentScenario.FindFirstBundleIndexForArea(0);
            if (targetBundle >= 0)
                cc.bundleRewards[targetBundle] = true;

            var jn = new JunimoNoteMenu(fromGameMenu: false, area: 0);
            Game1.activeClickableMenu = jn;
            OpenRewardsMethod?.Invoke(jn, null);
            if (Game1.activeClickableMenu != null)
                Game1.activeClickableMenu.exitFunction = null;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is ItemGrabMenu grab)
            {
                ClickableComponent? slot = grab.ItemsToGrabMenu?.inventory.FirstOrDefault(c =>
                {
                    int idx = grab.ItemsToGrabMenu.inventory.IndexOf(c);
                    return idx >= 0 && idx < grab.ItemsToGrabMenu.actualInventory.Count && grab.ItemsToGrabMenu.actualInventory[idx] != null;
                }) ?? grab.ItemsToGrabMenu?.inventory.FirstOrDefault();
                SyntheticCursorController.HoverComponent(activeMenu, slot);
                ctx.Notes = $"RewardsCount={grab.ItemsToGrabMenu?.actualInventory.Count ?? 0}";
            }
        }

        public void Teardown(ScenarioContext ctx)
        {
            if (_addedCanReadMail)
                Game1.player.mailReceived.Remove("canReadJunimoText");
            _addedCanReadMail = false;
            ctx.RestoreAll();
        }
    }

    private sealed class TailoringResultPreviewScenario : ISurfaceScenario
    {
        private static readonly MethodInfo? ValidateCraftMethod =
            typeof(TailoringMenu).GetMethod("_ValidateCraft", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        public string Id => "20b_tailoring_result_preview";
        public string Phase => "Missing";
        public string Description => "TailoringMenu populated ingredients & craftResultDisplay output preview tooltip";

        public void Open(ScenarioContext ctx)
        {
            ctx.SnapshotTailoredItems();
            var tm = new TailoringMenu();
            tm.leftIngredientSpot.item = ItemRegistry.Create("(O)428"); // Cloth
            tm.rightIngredientSpot.item = ItemRegistry.Create("(O)74"); // Prismatic Shard
            ValidateCraftMethod?.Invoke(tm, null);

            if (tm.craftResultDisplay.item != null)
            {
#pragma warning disable CS0618 // Matches Farmer.HasTailoredThisItem key format in SDV 1.6.15
                string key = Utility.getStandardDescriptionFromItem(tm.craftResultDisplay.item, 1);
#pragma warning restore CS0618
                Game1.player.tailoredItems[key] = 1;
                ctx.Notes = $"Result={tm.craftResultDisplay.item.QualifiedItemId} ({tm.craftResultDisplay.item.DisplayName})";
            }

            Game1.activeClickableMenu = tm;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is TailoringMenu tm)
                SyntheticCursorController.HoverComponent(activeMenu, tm.craftResultDisplay);
        }

        public void Teardown(ScenarioContext ctx)
        {
            if (Game1.activeClickableMenu is TailoringMenu tm)
            {
                tm.leftIngredientSpot.item = null;
                tm.rightIngredientSpot.item = null;
                tm.craftResultDisplay.item = null;
            }
            ctx.RestoreAll();
        }
    }

    private sealed class ForgeResultPreviewScenario : ISurfaceScenario
    {
        private static readonly MethodInfo? ValidateCraftMethod =
            typeof(ForgeMenu).GetMethod("_ValidateCraft", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        public string Id => "22b_forge_result_preview";
        public string Phase => "Missing";
        public string Description => "ForgeMenu populated Galaxy Sword + Ruby & craftResultDisplay preview tooltip";

        public void Open(ScenarioContext ctx)
        {
            ctx.BackupAndSetInventorySlot(0, ItemRegistry.Create("(O)848", 20)); // Cinder Shards required for forge cost
            var fm = new ForgeMenu();
            fm.leftIngredientSpot.item = ItemRegistry.Create("(W)4");   // Galaxy Sword
            fm.rightIngredientSpot.item = ItemRegistry.Create("(O)64"); // Ruby
            ValidateCraftMethod?.Invoke(fm, null);
            if (fm.craftResultDisplay.item != null)
                ctx.Notes = $"Result={fm.craftResultDisplay.item.DisplayName}";

            Game1.activeClickableMenu = fm;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is ForgeMenu fm)
                SyntheticCursorController.HoverComponent(activeMenu, fm.craftResultDisplay);
        }

        public void Teardown(ScenarioContext ctx)
        {
            if (Game1.activeClickableMenu is ForgeMenu fm)
            {
                fm.leftIngredientSpot.item = null;
                fm.rightIngredientSpot.item = null;
                fm.craftResultDisplay.item = null;
            }
            ctx.RestoreAll();
        }
    }

    private sealed class CraftingNegCategoryScenario : ISurfaceScenario
    {
        private readonly string _negKey;
        private bool _isCooking;
        private string? _matchedRecipeKey;

        public string Id { get; }
        public string Phase => "Missing";
        public string Description { get; }

        public CraftingNegCategoryScenario(string id, string negKey, string description)
        {
            Id = id;
            _negKey = negKey;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            _isCooking = false;
            _matchedRecipeKey = null;

            foreach (var kvp in CraftingRecipe.cookingRecipes)
            {
                var r = new CraftingRecipe(kvp.Key, isCookingRecipe: true);
                if (r.recipeList.ContainsKey(_negKey))
                {
                    _isCooking = true;
                    _matchedRecipeKey = kvp.Key;
                    break;
                }
            }

            if (_matchedRecipeKey == null)
            {
                foreach (var kvp in CraftingRecipe.craftingRecipes)
                {
                    var r = new CraftingRecipe(kvp.Key, isCookingRecipe: false);
                    if (r.recipeList.ContainsKey(_negKey))
                    {
                        _isCooking = false;
                        _matchedRecipeKey = kvp.Key;
                        break;
                    }
                }
            }

            if (_matchedRecipeKey == null)
            {
                _isCooking = false;
                _matchedRecipeKey = $"DebugNegCat_{_negKey}";
                ctx.AddTemporaryCraftingRecipe(_matchedRecipeKey, $"{_negKey} 1/Home/388/false/null");
                ctx.Notes = $"Synthetic recipe for {_negKey}";
            }
            else
            {
                if (_isCooking)
                    ctx.UnlockAllCookingRecipes();
                else
                    ctx.UnlockAllCraftingRecipes();
            }

            int w = 800 + IClickableMenu.borderWidth * 2;
            int h = 600 + IClickableMenu.borderWidth * 2;
            Vector2 pos = Utility.getTopLeftPositionForCenteringOnScreen(w, h);
            Game1.activeClickableMenu = new CraftingPage((int)pos.X, (int)pos.Y, w, h, cooking: _isCooking, standaloneMenu: true);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is not CraftingPage cp || cp.pagesOfCraftingRecipes.Count == 0)
                return;

            for (int p = 0; p < cp.pagesOfCraftingRecipes.Count; p++)
            {
                foreach (var kvp in cp.pagesOfCraftingRecipes[p])
                {
                    if (string.Equals(kvp.Value.name, _matchedRecipeKey, StringComparison.OrdinalIgnoreCase) ||
                        (kvp.Value.recipeList != null && kvp.Value.recipeList.ContainsKey(_negKey)))
                    {
                        cp.currentCraftingPage = p;
                        SyntheticCursorController.HoverComponent(activeMenu, kvp.Key);
                        ctx.Notes = $"Recipe={kvp.Value.name} (negKey={_negKey}, page={p})";
                        return;
                    }
                }
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class ToolbarHoverScenario : ISurfaceScenario
    {
        private bool _prevDisplayHud;

        public string Id => "25_toolbar_hover";
        public string Phase => "Missing";
        public string Description => "HUD Toolbar hotbar slot 0 hover tooltip (Pipeline A)";

        public void Open(ScenarioContext ctx)
        {
            Game1.activeClickableMenu = null;
            _prevDisplayHud = Game1.displayHUD;
            Game1.displayHUD = true;
            ctx.BackupToolIndex = Game1.player.CurrentToolIndex;
            ctx.BackupAndSetInventorySlot(0, ItemRegistry.Create("(O)74")); // Prismatic Shard
            Game1.player.CurrentToolIndex = 0;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            Toolbar? tb = Game1.onScreenMenus.OfType<Toolbar>().FirstOrDefault();
            if (tb != null && tb.buttons.Count > 0)
            {
                Point pt = tb.buttons[0].bounds.Center;
                SyntheticCursorController.HoverPoint(null, pt.X, pt.Y);
                tb.performHoverAction(pt.X, pt.Y);
                ctx.Notes = $"Hovered toolbar slot 0 at ({pt.X},{pt.Y}), hoverItem={tb.hoverItem?.DisplayName}";
            }
            else
            {
                ctx.Notes = "Toolbar not found in Game1.onScreenMenus";
            }
        }

        public void Teardown(ScenarioContext ctx)
        {
            Game1.displayHUD = _prevDisplayHud;
            ctx.RestoreAll();
        }
    }

    private sealed class SpecialShopScenario : ISurfaceScenario
    {
        private readonly string _shopId;
        private readonly bool _preferBarter;

        public string Id { get; }
        public string Phase => "Missing";
        public string Description { get; }

        public SpecialShopScenario(string id, string shopId, bool preferBarter, string description)
        {
            Id = id;
            _shopId = shopId;
            _preferBarter = preferBarter;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            bool opened = Utility.TryOpenShopMenu(_shopId, Game1.player.currentLocation, null, null, forceOpen: true);
            ctx.Notes = $"ShopId={_shopId}, opened={opened}";
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is not ShopMenu shop)
                return;

            ctx.Notes = $"{ctx.Notes}, forSaleCount={shop.forSale.Count}";
            if (shop.forSaleButtons.Count == 0 || shop.forSale.Count == 0)
                return;

            int targetIdx = 0;
            if (_preferBarter)
            {
                int barterIdx = shop.forSale.FindIndex(s =>
                    shop.itemPriceAndStock.TryGetValue(s, out ItemStockInformation? info) &&
                    !string.IsNullOrEmpty(info.TradeItem));
                if (barterIdx >= 0)
                    targetIdx = barterIdx;
            }
            else if (_shopId == "Bookseller")
            {
                int longestIdx = -1;
                int maxLen = -1;
                for (int i = 0; i < shop.forSale.Count; i++)
                {
                    int len = shop.forSale[i]?.DisplayName?.Length ?? 0;
                    if (len > maxLen)
                    {
                        maxLen = len;
                        longestIdx = i;
                    }
                }
                if (longestIdx >= 0)
                    targetIdx = longestIdx;
            }

            int maxStart = Math.Max(0, shop.forSale.Count - shop.forSaleButtons.Count);
            shop.currentItemIndex = Math.Clamp(targetIdx, 0, maxStart);
            int btnIdx = Math.Clamp(targetIdx - shop.currentItemIndex, 0, shop.forSaleButtons.Count - 1);
            SyntheticCursorController.HoverComponent(activeMenu, shop.forSaleButtons[btnIdx]);
            if (targetIdx < shop.forSale.Count)
                ctx.Notes = $"{ctx.Notes}, hovered={shop.forSale[targetIdx].DisplayName}";
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class ShippingMenuScenario : ISurfaceScenario
    {
        private static readonly FieldInfo? IntroTimerField =
            typeof(ShippingMenu).GetField("introTimer", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        public string Id => "27_shipping_menu";
        public string Phase => "Missing";
        public string Description => "ShippingMenu category breakdown item rows (unpatched)";

        public void Open(ScenarioContext ctx)
        {
            ctx.SnapshotShippingState();
            var items = new List<Item>
            {
                ItemRegistry.Create("(O)388", 10),
                ItemRegistry.Create("(O)24", 5),
                ItemRegistry.Create("(O)898", 1),
                CreateMatrixItem("SMOKED_898", 1),
                ItemRegistry.Create("(O)Book_Defense", 1)
            };

            var sm = new ShippingMenu(items);
            IntroTimerField?.SetValue(sm, 0);
            sm.currentPage = ShippingMenu.total_category;
            sm.currentTab = 0;
            sm.RepositionItems();
            Game1.activeClickableMenu = sm;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is ShippingMenu sm)
            {
                IntroTimerField?.SetValue(sm, 0);
                sm.currentPage = ShippingMenu.total_category;
                sm.currentTab = 0;
                ctx.Notes = "ShippingMenu total_category breakdown active (introTimer=0)";
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class ItemListMenuScenario : ISurfaceScenario
    {
        public string Id => "28_item_list_menu";
        public string Phase => "Missing";
        public string Description => "ItemListMenu recovery list with short & long items (unpatched)";

        public void Open(ScenarioContext ctx)
        {
            var items = new List<Item>
            {
                CreateMatrixItem("(O)388", 1),
                CreateMatrixItem("(O)898", 1),
                CreateMatrixItem("SMOKED_898", 1),
                CreateMatrixItem("(O)Book_Defense", 1)
            };
            string title = Game1.content.LoadString("Strings\\UI:ItemList_ItemsLostValue", 1234);
            Game1.activeClickableMenu = new ItemListMenu(title, items);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu) { }
        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class LevelUpMenuScenario : ISurfaceScenario
    {
        private static readonly FieldInfo? NewCraftingRecipesField =
            typeof(LevelUpMenu).GetField("newCraftingRecipes", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo? TimerBeforeStartField =
            typeof(LevelUpMenu).GetField("timerBeforeStart", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        public string Id => "29_level_up_menu";
        public string Phase => "Missing";
        public string Description => "LevelUpMenu learned recipes list (unpatched)";

        public void Open(ScenarioContext ctx)
        {
            var lum = new LevelUpMenu(0, 1)
            {
                informationUp = true,
                isActive = true,
                isProfessionChooser = false
            };
            TimerBeforeStartField?.SetValue(lum, 0);
            if (NewCraftingRecipesField?.GetValue(lum) is List<CraftingRecipe> recipes)
            {
                recipes.Clear();
                string[] preferred = { "Scarecrow", "Deluxe Scarecrow", "Omelet", "Prairie King Arcade System" };
                foreach (string key in preferred)
                {
                    if (CraftingRecipe.craftingRecipes.ContainsKey(key))
                        recipes.Add(new CraftingRecipe(key, isCookingRecipe: false));
                    else if (CraftingRecipe.cookingRecipes.ContainsKey(key))
                        recipes.Add(new CraftingRecipe(key, isCookingRecipe: true));
                }
                if (recipes.Count == 0 && CraftingRecipe.craftingRecipes.Count > 0)
                {
                    string firstKey = CraftingRecipe.craftingRecipes.Keys.First();
                    recipes.Add(new CraftingRecipe(firstKey, isCookingRecipe: false));
                }

                int extraInfoCount = (typeof(LevelUpMenu).GetField("extraInfoForLevel", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(lum) as List<string>)?.Count ?? 2;
                int extraHeight = recipes.Sum(r => (r.bigCraftable ? 128 : 64) + 8);
                int neededHeight = 96 + 80 + (extraInfoCount * 48) + extraHeight + 48;
                lum.height = Math.Min(Math.Max(512, neededHeight), Math.Max(512, Game1.uiViewport.Height - 48));
                lum.gameWindowSizeChanged(Rectangle.Empty, Rectangle.Empty);
                ctx.Notes = $"Recipes={string.Join(", ", recipes.Select(r => r.DisplayName))}";
            }
            Game1.activeClickableMenu = lum;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu) { }

        public void Teardown(ScenarioContext ctx)
        {
            if (Game1.activeClickableMenu is LevelUpMenu lum)
                lum.isActive = false;
            ctx.RestoreAll();
        }
    }

    private sealed class LetterViewerMenuScenario : ISurfaceScenario
    {
        public string Id => "30_letter_viewer_menu";
        public string Phase => "Missing";
        public string Description => "LetterViewerMenu learned recipe footer (unpatched)";

        public void Open(ScenarioContext ctx)
        {
            string recipeKey = CraftingRecipe.cookingRecipes.Keys.FirstOrDefault(k => k.Contains("Omelet", StringComparison.OrdinalIgnoreCase))
                ?? CraftingRecipe.cookingRecipes.Keys.FirstOrDefault()
                ?? "Fried Egg";

            if (Game1.player != null && !Game1.player.cookingRecipes.ContainsKey(recipeKey))
                ctx.AddedCookingRecipes.Add(recipeKey);

            string mail = $"Dear {Game1.player?.Name ?? "Farmer"},^Here is a recipe for your kitchen!%item cookingRecipe {recipeKey}%%";
            var lvm = new LetterViewerMenu(mail, "DebugRecipeMail", fromCollection: false)
            {
                scale = 1f
            };
            ctx.Notes = $"learnedRecipe={lvm.learnedRecipe}";
            Game1.activeClickableMenu = lvm;
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is LetterViewerMenu lvm)
                lvm.scale = 1f;
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class BillboardDailyQuestScenario : ISurfaceScenario
    {
        private bool? _prevAcceptedDailyQuest;

        public string Id => "31_billboard_daily_quest";
        public string Phase => "Missing";
        public string Description => "Billboard Help Wanted daily quest text (unpatched)";

        public void Open(ScenarioContext ctx)
        {
            ctx.SnapshotQuestOfTheDay();
            if (Game1.player != null)
            {
                _prevAcceptedDailyQuest = Game1.player.acceptedDailyQuest.Value;
                Game1.player.acceptedDailyQuest.Value = false;
            }

            string itemName = ItemRegistry.GetDataOrErrorItem("(O)898").DisplayName;
            var q = new ItemDeliveryQuest
            {
                questTitle = "Help Wanted",
            };
            q.dailyQuest.Value = true;
            q.target.Value = "Robin";
            q.ItemId.Value = "(O)898";
            Game1.netWorldState.Value.SetQuestOfTheDay(q);
            if (Game1.questOfTheDay != null)
            {
                Game1.questOfTheDay.questTitle = "Help Wanted";
                Game1.questOfTheDay.questDescription = $"Robin needs {itemName} for a special project today. Bring her {itemName}!";
                Game1.questOfTheDay.currentObjective = $"Bring Robin 1 {itemName}";
            }

            Game1.activeClickableMenu = new Billboard(dailyQuest: true);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu) { }

        public void Teardown(ScenarioContext ctx)
        {
            if (_prevAcceptedDailyQuest.HasValue && Game1.player != null)
            {
                Game1.player.acceptedDailyQuest.Value = _prevAcceptedDailyQuest.Value;
                _prevAcceptedDailyQuest = null;
            }
            ctx.RestoreAll();
        }
    }

    private sealed class ProfileMenuScenario : ISurfaceScenario
    {
        public string Id => "32_profile_menu";
        public string Phase => "Missing";
        public string Description => "ProfileMenu character gift log tooltip (Pipeline A)";

        public void Open(ScenarioContext ctx)
        {
            NPC? npc = Game1.getCharacterFromName("Robin")
                ?? Utility.getAllVillagers().FirstOrDefault();
            if (npc == null)
            {
                ctx.SkipCapture = true;
                ctx.SkipReason = "No villager NPC found for ProfileMenu.";
                return;
            }

            ctx.RevealGiftTasteTemporarily(npc.Name, "24");
            ctx.RevealGiftTasteTemporarily(npc.Name, "898");

            Game1.player.friendshipData.TryGetValue(npc.Name, out Friendship? friendship);
            friendship ??= new Friendship(500);
            Game1.characterData.TryGetValue(npc.Name, out CharacterData? charData);
            var entry = new SocialPage.SocialEntry(npc, friendship, charData);
            var pm = new ProfileMenu(entry, new List<SocialPage.SocialEntry> { entry });
            Game1.activeClickableMenu = pm;
            ctx.Notes = $"NPC={npc.Name}, clickableProfileItems={pm.clickableProfileItems.Count}";
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is ProfileMenu pm && pm.clickableProfileItems.Count > 0)
            {
                SyntheticCursorController.HoverComponent(activeMenu, pm.clickableProfileItems[0]);
                ctx.Notes = $"{ctx.Notes}, hoveredItem={pm.hoveredItem?.DisplayName}";
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class FieldOfficeMenuScenario : ISurfaceScenario
    {
        public string Id => "33_field_office_menu";
        public string Phase => "Missing";
        public string Description => "FieldOfficeMenu Ginger Island fossil donation UI (vanilla has no tooltip draw)";

        public void Open(ScenarioContext ctx)
        {
            ctx.BackupAndSetInventorySlot(0, ItemRegistry.Create("(O)823"));
            IslandFieldOffice office = Game1.RequireLocation<IslandFieldOffice>("IslandFieldOffice");
            Game1.activeClickableMenu = new FieldOfficeMenu(office);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is FieldOfficeMenu fom && fom.inventory?.inventory.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, fom.inventory.inventory[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class DialogueReceiveItemScenario : ISurfaceScenario
    {
        private readonly string _itemId;
        public string Id { get; }
        public string Phase => "Missing";
        public string Description { get; }

        public DialogueReceiveItemScenario(string id, string itemId, string description)
        {
            Id = id;
            _itemId = itemId;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            Item item = CreateMatrixItem(_itemId, 1);
            Farmer.showReceiveNewItemMessage(Game1.player, item, 1);
            ctx.Notes = $"Item={item.QualifiedItemId} ({item.DisplayName})";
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

    // -------------------------------------------------------------------------
    // Short / Long Edge-Case Matrix Scenarios (Phase = "Edge")
    // -------------------------------------------------------------------------

    private sealed class InventoryItemTooltipScenario : ISurfaceScenario
    {
        private readonly string _itemSpec;
        private readonly int _stack;
        private readonly bool _isRecipe;

        public string Id { get; }
        public string Phase => "Edge";
        public string Description { get; }

        public InventoryItemTooltipScenario(string id, string itemSpec, int stack, bool isRecipe, string description)
        {
            Id = id;
            _itemSpec = itemSpec;
            _stack = stack;
            _isRecipe = isRecipe;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            Item item = CreateMatrixItem(_itemSpec, _stack);
            if (_isRecipe && item is Object obj)
                obj.IsRecipe = true;
            ctx.BackupAndSetInventorySlot(0, item);
            ctx.Notes = $"Item={item.QualifiedItemId}, DisplayName='{item.DisplayName}' (len={item.DisplayName.Length})";
            Game1.activeClickableMenu = new GameMenu(GameMenu.inventoryTab, playOpeningSound: false);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is GameMenu gm && gm.pages.Count > GameMenu.inventoryTab && gm.pages[GameMenu.inventoryTab] is InventoryPage invPage)
                SyntheticCursorController.HoverComponent(activeMenu, invPage.inventory.inventory.FirstOrDefault());
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class ShopLongEdgeScenario : ISurfaceScenario
    {
        private readonly bool _sellMode;

        public string Id { get; }
        public string Phase => "Edge";
        public string Description { get; }

        public ShopLongEdgeScenario(string id, bool sellMode, string description)
        {
            Id = id;
            _sellMode = sellMode;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            if (_sellMode)
            {
                ctx.BackupAndSetInventorySlot(0, CreateMatrixItem("(O)898", 999)); // Son of Crimsonfish x999
                ctx.BackupAndSetInventorySlot(1, CreateMatrixItem("(O)388", 999)); // Wood x999
                Utility.TryOpenShopMenu("FishShop", Game1.player.currentLocation, null, null, forceOpen: true);
            }
            else
            {
                var stock = new Dictionary<ISalable, ItemStockInformation>();
                Item book = ItemRegistry.Create("(O)Book_Defense");
                stock[book] = new ItemStockInformation(1500, 1);

                Item recipe = CreateMatrixItem("(BC)StatueOfTruePerfection", 1);
                recipe.IsRecipe = true;
                stock[recipe] = new ItemStockInformation(5000, 1);

                Item smoked = CreateMatrixItem("SMOKED_898", 1);
                stock[smoked] = new ItemStockInformation(2000, 5);

                Item wood = ItemRegistry.Create("(O)388");
                stock[wood] = new ItemStockInformation(10, 999);

                Game1.activeClickableMenu = new ShopMenu("EdgeTestShop", stock);
            }
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is not ShopMenu shop)
                return;

            if (_sellMode && shop.inventory?.inventory.Count > 0)
            {
                SyntheticCursorController.HoverComponent(activeMenu, shop.inventory.inventory[0]);
            }
            else if (!_sellMode && shop.forSaleButtons.Count > 1)
            {
                // Hover index 1 (Statue Of True Perfection (Recipe)) so both list rows and long recipe tooltip render
                SyntheticCursorController.HoverComponent(activeMenu, shop.forSaleButtons[1]);
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class CraftingLongRecipeScenario : ISurfaceScenario
    {
        public string Id { get; }
        public string Phase => "Edge";
        public string Description { get; }

        public CraftingLongRecipeScenario(string id, string description)
        {
            Id = id;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            ctx.UnlockAllCraftingRecipes();
            int w = 800 + IClickableMenu.borderWidth * 2;
            int h = 600 + IClickableMenu.borderWidth * 2;
            Vector2 pos = Utility.getTopLeftPositionForCenteringOnScreen(w, h);
            Game1.activeClickableMenu = new CraftingPage((int)pos.X, (int)pos.Y, w, h, cooking: false, standaloneMenu: true);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is not CraftingPage cp || cp.pagesOfCraftingRecipes.Count == 0)
                return;

            string[] preferredNames = { "Prairie King Arcade System", "Warp Totem: Ginger Island", "Deluxe Scarecrow" };
            for (int p = 0; p < cp.pagesOfCraftingRecipes.Count; p++)
            {
                foreach (var kvp in cp.pagesOfCraftingRecipes[p])
                {
                    if (preferredNames.Any(n => string.Equals(kvp.Value.name, n, StringComparison.OrdinalIgnoreCase)))
                    {
                        cp.currentCraftingPage = p;
                        SyntheticCursorController.HoverComponent(activeMenu, kvp.Key);
                        ctx.Notes = $"Recipe={kvp.Value.name} ('{kvp.Value.DisplayName}', page={p})";
                        return;
                    }
                }
            }

            // Fallback: pick recipe with longest DisplayName
            int bestPage = 0;
            KeyValuePair<ClickableTextureComponent, CraftingRecipe>? best = null;
            int maxLen = -1;
            for (int p = 0; p < cp.pagesOfCraftingRecipes.Count; p++)
            {
                foreach (var kvp in cp.pagesOfCraftingRecipes[p])
                {
                    int len = kvp.Value.DisplayName?.Length ?? 0;
                    if (len > maxLen)
                    {
                        maxLen = len;
                        bestPage = p;
                        best = kvp;
                    }
                }
            }

            if (best.HasValue)
            {
                cp.currentCraftingPage = bestPage;
                SyntheticCursorController.HoverComponent(activeMenu, best.Value.Key);
                ctx.Notes = $"LongestRecipe={best.Value.Value.name} ('{best.Value.Value.DisplayName}', page={bestPage})";
            }
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class HudShortLongScenario : ISurfaceScenario
    {
        public string Id { get; }
        public string Phase => "Edge";
        public string Description { get; }

        public HudShortLongScenario(string id, string description)
        {
            Id = id;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            Game1.activeClickableMenu = null;
            Item[] items =
            {
                ItemRegistry.Create("(O)388"),          // Wood / Gỗ
                ItemRegistry.Create("(O)176"),          // Egg / Trứng
                ItemRegistry.Create("(O)898"),          // Son of Crimsonfish
                ItemRegistry.Create("(O)Book_Defense"), // Jack Be Nimble, Jack Be Thick
                CreateMatrixItem("SMOKED_898")          // Smoked Son of Crimsonfish
            };
            foreach (Item item in items)
            {
                var msg = HUDMessage.ForItemGained(item, 1);
                msg.transparency = 1f;
                msg.timeLeft = 2500f;
                Game1.addHUDMessage(msg);
                ctx.AddedHudMessages.Add(msg);
            }
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu) { }
        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class FishingRodEdgeScenario : ISurfaceScenario
    {
        private readonly string _fishId;
        private FishingRod? _tempRod;

        public string Id { get; }
        public string Phase => "Edge";
        public string Description { get; }
        public bool CaptureUiLayer => false;

        public FishingRodEdgeScenario(string id, string fishId, string description)
        {
            Id = id;
            _fishId = fishId;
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
                _tempRod.whichFish = ItemRegistry.GetMetadata(_fishId);
                _tempRod.fishSize = 42;
                _tempRod.numberOfFishCaught = 1;
                _tempRod.fromFishPond = false;
                _tempRod.fishCaught = true;
            }
            ctx.Notes = $"World-layer FishingRod popup for {_fishId}";
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu) { }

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

    private sealed class PondQueryLongScenario : ISurfaceScenario
    {
        public string Id { get; }
        public string Phase => "Edge";
        public string Description { get; }

        public PondQueryLongScenario(string id, string description)
        {
            Id = id;
            Description = description;
        }

        public void Open(ScenarioContext ctx)
        {
            var pond = new FishPond(Vector2.Zero);
            pond.fishType.Value = "898"; // Son of Crimsonfish
            pond.currentOccupants.Value = 3;
            pond.maxOccupants.Value = 3;
            pond.neededItem.Value = ItemRegistry.Create("(O)Book_Defense");
            pond.neededItemCount.Value = 1;
            Game1.activeClickableMenu = new PondQueryMenu(pond);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu) { }
        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }
}
