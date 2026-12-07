using System.Reflection;
using BilingualItems.DebugHarness.Input;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Quests;

namespace BilingualItems.DebugHarness.Scenarios;

public static class Phase1Scenarios
{
    public static IEnumerable<ISurfaceScenario> CreateAll()
    {
        yield return new InventoryTooltipScenario();
        yield return new ItemGrabMenuScenario();
        yield return new ShopBuyScenario();
        yield return new ShopSellHoverScenario();
        yield return new CraftingPageScenario(
            id: "04a_crafting_page",
            description: "CraftingPage all unlocked recipes hover (Pipeline C)",
            cooking: false,
            targetRecipeName: null,
            requiredIngredientKey: null);
        yield return new CraftingPageScenario(
            id: "04a2_crafting_wild_seeds",
            description: "CraftingPage negative-ID -777 Wild Seeds hover (Pipeline C)",
            cooking: false,
            targetRecipeName: null,
            requiredIngredientKey: "-777");
        yield return new CraftingPageScenario(
            id: "04b_cooking_fried_egg",
            description: "Cooking CraftingPage Fried Egg (-5 Egg Any) hover (Pipeline C)",
            cooking: true,
            targetRecipeName: "Fried Egg",
            requiredIngredientKey: "-5");
        yield return new CraftingPageScenario(
            id: "04c_cooking_omelet",
            description: "Cooking CraftingPage Omelet (-5 Egg & -6 Milk Any) hover (Pipeline C)",
            cooking: true,
            targetRecipeName: "Omelet",
            requiredIngredientKey: "-6");
        yield return new CraftingPageScenario(
            id: "04d_cooking_maki_roll",
            description: "Cooking CraftingPage Maki Roll (-4 Fish Any) hover (Pipeline C)",
            cooking: true,
            targetRecipeName: "Maki Roll",
            requiredIngredientKey: "-4");
        yield return new QuestLogListScenario();
        yield return new QuestLogDetailScenario();
        yield return new HudMessageScenario();
    }

    private sealed class InventoryTooltipScenario : ISurfaceScenario
    {
        public string Id => "01_inventory_tooltip";
        public string Phase => "P1";
        public string Description => "GameMenu InventoryPage slot 0 hover tooltip (Pipeline A)";

        public void Open(ScenarioContext ctx)
        {
            ctx.BackupAndSetInventorySlot(0, ItemRegistry.Create("(O)74")); // Prismatic Shard
            Game1.activeClickableMenu = new GameMenu(GameMenu.inventoryTab, playOpeningSound: false);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is GameMenu gm && gm.pages.Count > GameMenu.inventoryTab && gm.pages[GameMenu.inventoryTab] is InventoryPage invPage)
                SyntheticCursorController.HoverComponent(activeMenu, invPage.inventory.inventory.FirstOrDefault());
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class ItemGrabMenuScenario : ISurfaceScenario
    {
        public string Id => "02_item_grab_menu";
        public string Phase => "P1";
        public string Description => "ItemGrabMenu chest tooltip hover (Pipeline A)";

        public void Open(ScenarioContext ctx)
        {
            var items = new List<Item>
            {
                ItemRegistry.Create("(O)74"),
                ItemRegistry.Create("(O)163"),
                ItemRegistry.Create("(BC)StatueOfBlessings"),
                ItemRegistry.Create("(O)386", 5)
            };
            Game1.activeClickableMenu = new ItemGrabMenu(items, context: null);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is ItemGrabMenu grab)
                SyntheticCursorController.HoverComponent(activeMenu, grab.ItemsToGrabMenu?.inventory.FirstOrDefault());
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class ShopBuyScenario : ISurfaceScenario
    {
        public string Id => "03a_shop_buy";
        public string Phase => "P1";
        public string Description => "ShopMenu SeedShop buy item hover tooltip";

        public void Open(ScenarioContext ctx)
        {
            if (!Utility.TryOpenShopMenu("SeedShop", Game1.player.currentLocation, null, null, forceOpen: true))
                ctx.Notes = "Fallback SeedShop open returned false";
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is ShopMenu shop && shop.forSaleButtons.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, shop.forSaleButtons[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class ShopSellHoverScenario : ISurfaceScenario
    {
        public string Id => "03b_shop_sell_hover";
        public string Phase => "P1";
        public string Description => "ShopMenu player sell-inventory hover (Phase 3)";

        public void Open(ScenarioContext ctx)
        {
            ctx.BackupAndSetInventorySlot(0, ItemRegistry.Create("(O)24", 5)); // Parsnip (sellable at SeedShop)
            Utility.TryOpenShopMenu("SeedShop", Game1.player.currentLocation, null, null, forceOpen: true);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is ShopMenu shop && shop.inventory?.inventory.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, shop.inventory.inventory[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class CraftingPageScenario : ISurfaceScenario
    {
        private readonly bool _cooking;
        private readonly string? _targetRecipeName;
        private readonly string? _requiredIngredientKey;

        public string Id { get; }
        public string Phase => "P1";
        public string Description { get; }

        public CraftingPageScenario(string id, string description, bool cooking, string? targetRecipeName, string? requiredIngredientKey)
        {
            Id = id;
            Description = description;
            _cooking = cooking;
            _targetRecipeName = targetRecipeName;
            _requiredIngredientKey = requiredIngredientKey;
        }

        public void Open(ScenarioContext ctx)
        {
            if (_cooking)
                ctx.UnlockAllCookingRecipes();
            else
                ctx.UnlockAllCraftingRecipes();

            int w = 800 + IClickableMenu.borderWidth * 2;
            int h = 600 + IClickableMenu.borderWidth * 2;
            Vector2 pos = Utility.getTopLeftPositionForCenteringOnScreen(w, h);
            Game1.activeClickableMenu = new CraftingPage((int)pos.X, (int)pos.Y, w, h, cooking: _cooking, standaloneMenu: true);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is not CraftingPage cp || cp.pagesOfCraftingRecipes.Count == 0)
                return;

            for (int p = 0; p < cp.pagesOfCraftingRecipes.Count; p++)
            {
                foreach (KeyValuePair<ClickableTextureComponent, CraftingRecipe> kvp in cp.pagesOfCraftingRecipes[p])
                {
                    bool nameMatches = !string.IsNullOrEmpty(_targetRecipeName) &&
                        string.Equals(kvp.Value.name, _targetRecipeName, StringComparison.OrdinalIgnoreCase);
                    bool ingredientMatches = !string.IsNullOrEmpty(_requiredIngredientKey) &&
                        kvp.Value.recipeList != null &&
                        kvp.Value.recipeList.ContainsKey(_requiredIngredientKey);

                    if ((string.IsNullOrEmpty(_targetRecipeName) && string.IsNullOrEmpty(_requiredIngredientKey)) ||
                        nameMatches ||
                        (string.IsNullOrEmpty(_targetRecipeName) && ingredientMatches))
                    {
                        cp.currentCraftingPage = p;
                        SyntheticCursorController.HoverComponent(activeMenu, kvp.Key);
                        ctx.Notes = $"Recipe={kvp.Value.name} (page {p})";
                        return;
                    }
                }
            }

            ClickableTextureComponent? fallbackBtn = cp.pagesOfCraftingRecipes[0].Keys.FirstOrDefault();
            SyntheticCursorController.HoverComponent(activeMenu, fallbackBtn);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class QuestLogListScenario : ISurfaceScenario
    {
        public string Id => "05a_quest_log_list";
        public string Phase => "P1";
        public string Description => "QuestLog list view";

        public void Open(ScenarioContext ctx)
        {
            if (Game1.player.questLog.Count == 0)
            {
                Quest q = Quest.getQuestFromId("1") ?? new ItemDeliveryQuest();
                Game1.player.questLog.Add(q);
                ctx.AddedQuests.Add(q);
            }
            Game1.activeClickableMenu = new QuestLog();
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is QuestLog ql && ql.questLogButtons.Count > 0)
                SyntheticCursorController.HoverComponent(activeMenu, ql.questLogButtons[0]);
        }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }

    private sealed class QuestLogDetailScenario : ISurfaceScenario
    {
        private static readonly FieldInfo? PagesField =
            typeof(QuestLog).GetField("pages", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        private static readonly FieldInfo? CurrentPageField =
            typeof(QuestLog).GetField("currentPage", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        private ItemDeliveryQuest? _injectedQuest;

        public string Id => "05b_quest_log_detail";
        public string Phase => "P1";
        public string Description => "QuestLog detail objective view (QuestLogObjectivePatch)";

        public void Open(ScenarioContext ctx)
        {
            Item parsnipItem = ItemRegistry.Create("(O)24");
            string parsnipName = parsnipItem.DisplayName;
            NPC? robin = Game1.getCharacterFromName("Robin");

            string fallbackObj = $"Bring Robin 1 {parsnipName}.";
            string storyDesc = robin != null
                ? new DescriptionElement("Strings\\StringsFromCSFiles:ItemDeliveryQuest.cs.13608", robin).loadDescriptionElement()
                : $"Robin wants a fresh crop today: {parsnipName}.";

            var delivery = new ItemDeliveryQuest
            {
                questTitle = Game1.content.LoadString("Strings\\1_6_Strings:ItemDeliveryQuestTitle", parsnipName),
                questDescription = storyDesc,
                currentObjective = fallbackObj,
                targetMessage = "Thank you!"
            };
            delivery.target.Value = "Robin";
            delivery.ItemId.Value = "(O)24";
            if (robin != null)
            {
                delivery.objective.Value = new DescriptionElement("Strings\\StringsFromCSFiles:ItemDeliveryQuest.cs.13614", robin, parsnipItem);
                delivery.reloadObjective();
            }

            _injectedQuest = delivery;
            // QuestLog.GetAllQuests() reverses Game1.player.questLog, so append at the end to land at index 0.
            Game1.player.questLog.Add(delivery);
            ctx.AddedQuests.Add(delivery);
            Game1.activeClickableMenu = new QuestLog();
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu)
        {
            if (activeMenu is not QuestLog ql || ql.questLogButtons.Count == 0)
                return;

            int targetPage = 0;
            int targetIdx = 0;
            if (_injectedQuest != null && PagesField?.GetValue(ql) is List<List<IQuest>> pages)
            {
                for (int p = 0; p < pages.Count; p++)
                {
                    int idx = pages[p].FindIndex(q => ReferenceEquals(q, _injectedQuest));
                    if (idx >= 0)
                    {
                        targetPage = p;
                        targetIdx = idx;
                        break;
                    }
                }
            }

            CurrentPageField?.SetValue(ql, targetPage);
            if (targetIdx >= ql.questLogButtons.Count)
                targetIdx = 0;

            Point clickPt = ql.questLogButtons[targetIdx].bounds.Center;
            ql.receiveLeftClick(clickPt.X, clickPt.Y, playSound: false);
            SyntheticCursorController.HoverPoint(activeMenu, clickPt.X, clickPt.Y);
            ctx.Notes = $"Selected injected quest at page={targetPage}, slot={targetIdx}";
        }

        public void Teardown(ScenarioContext ctx)
        {
            _injectedQuest = null;
            ctx.RestoreAll();
        }
    }

    private sealed class HudMessageScenario : ISurfaceScenario
    {
        public string Id => "06_hud_message";
        public string Phase => "P1";
        public string Description => "HUDMessage item gained & corner textbox (Pipeline C)";

        public void Open(ScenarioContext ctx)
        {
            Game1.activeClickableMenu = null;
            Item parsnip = ItemRegistry.Create("(O)24");
            var msg1 = HUDMessage.ForItemGained(parsnip, 3);
            msg1.transparency = 1f;
            var msg2 = HUDMessage.ForCornerTextbox("Test HUD: " + ItemRegistry.Create("(O)74").DisplayName);
            msg2.transparency = 1f;

            Game1.addHUDMessage(msg1);
            Game1.addHUDMessage(msg2);
            ctx.AddedHudMessages.Add(msg1);
            ctx.AddedHudMessages.Add(msg2);
        }

        public void ApplyHover(ScenarioContext ctx, IClickableMenu? activeMenu) { }

        public void Teardown(ScenarioContext ctx) => ctx.RestoreAll();
    }
}
