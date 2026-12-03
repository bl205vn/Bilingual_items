using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Quests;
using StardewValley.SpecialOrders;

namespace BilingualItems.DebugHarness.Scenarios;

public sealed class ScenarioContext
{
    public IMonitor Monitor { get; }
    public IModHelper Helper { get; }
    public Dictionary<int, Item?> BackupSlots { get; } = new();
    public int? BackupToolIndex { get; set; }
    public List<Quest> AddedQuests { get; } = new();
    public List<HUDMessage> AddedHudMessages { get; } = new();
    public List<string> AddedCraftingRecipes { get; } = new();
    public List<string> AddedCookingRecipes { get; } = new();
    public List<string> AddedShippedKeys { get; } = new();
    public List<string> AddedFishCaughtKeys { get; } = new();
    public List<string> AddedRecipesCookedKeys { get; } = new();
    public List<Vector2> AddedMuseumTiles { get; } = new();
    public List<(Vector2 Tile, string ItemId)> RemovedMuseumPieces { get; } = new();
    public GameLocation? BackupLocation { get; set; }
    public bool? BackupHasClubCard { get; set; }
    public bool? BackupCanUnderstandDwarves { get; set; }
    public Dictionary<string, uint> BackupStatValues { get; } = new();
    public Dictionary<string, int>? BackupBasicShipped { get; set; }
    public List<int>? BackupAchievements { get; set; }
    public string? BackupMusicTrack { get; set; }
    public bool RestoreHudMessagesSnapshot { get; set; }
    public List<HUDMessage>? BackupHudMessages { get; set; }
    public Quest? BackupQuestOfTheDay { get; set; }
    public bool HasBackupQuestOfTheDay { get; set; }
    public Dictionary<string, int>? BackupTailoredItems { get; set; }
    public List<(string NpcName, string ItemId)> AddedRevealedGifts { get; } = new();
    public Dictionary<int, bool>? BackupBundleRewards { get; set; }
    public List<string> TempAddedCraftingRecipeDefs { get; } = new();
    public List<string> TempAddedCookingRecipeDefs { get; } = new();
    public List<SpecialOrder>? BackupAvailableSpecialOrders { get; set; }
    public List<Quest>? BackupQuestLog { get; set; }
    public List<SpecialOrder>? BackupActiveSpecialOrders { get; set; }
    public string? OutputDirectory { get; set; }
    public bool? SecondaryFirstMode { get; set; }
    public string? Notes { get; set; }
    public bool SkipCapture { get; set; }
    public string? SkipReason { get; set; }

    public ScenarioContext(IMonitor monitor, IModHelper helper)
    {
        Monitor = monitor;
        Helper = helper;
    }

    public void BackupAndSetInventorySlot(int index, Item? tempItem)
    {
        if (!BackupSlots.ContainsKey(index))
            BackupSlots[index] = index < Game1.player.Items.Count ? Game1.player.Items[index] : null;

        while (Game1.player.Items.Count <= index)
            Game1.player.Items.Add(null);

        Game1.player.Items[index] = tempItem;
    }

    public void UnlockAllCraftingRecipes()
    {
        if (Game1.player == null)
            return;

        foreach (string key in CraftingRecipe.craftingRecipes.Keys)
        {
            if (Game1.player.craftingRecipes.TryAdd(key, 0))
                AddedCraftingRecipes.Add(key);
        }
    }

    public void UnlockAllCookingRecipes()
    {
        if (Game1.player == null)
            return;

        foreach (string key in CraftingRecipe.cookingRecipes.Keys)
        {
            if (Game1.player.cookingRecipes.TryAdd(key, 0))
                AddedCookingRecipes.Add(key);
        }
    }

    public void BackupAndSetStat(string statKey, uint value)
    {
        if (Game1.player?.stats == null)
            return;

        if (!BackupStatValues.ContainsKey(statKey))
            BackupStatValues[statKey] = Game1.player.stats.Get(statKey);

        Game1.player.stats.Set(statKey, value);
    }

    public void SnapshotAvailableSpecialOrders()
    {
        if (Game1.player?.team == null || BackupAvailableSpecialOrders != null)
            return;

        BackupAvailableSpecialOrders = Game1.player.team.availableSpecialOrders.ToList();
    }

    public void SnapshotQuestLog()
    {
        if (Game1.player?.questLog == null || BackupQuestLog != null)
            return;

        BackupQuestLog = Game1.player.questLog.ToList();
    }

    public void SnapshotActiveSpecialOrders()
    {
        if (Game1.player?.team?.specialOrders == null || BackupActiveSpecialOrders != null)
            return;

        BackupActiveSpecialOrders = Game1.player.team.specialOrders.ToList();
    }

    public void EnsureTemporaryMuseumDonation(string itemId)
    {
        if (StardewValley.Locations.LibraryMuseum.HasDonatedArtifact(itemId))
            return;

        var museum = Game1.getLocationFromName("ArchaeologyHouse") as StardewValley.Locations.LibraryMuseum
            ?? Game1.RequireLocation<StardewValley.Locations.LibraryMuseum>("ArchaeologyHouse");

        for (int x = 10; x < 45; x++)
        {
            var candidate = new Vector2(x, 5);
            if (!museum.museumPieces.ContainsKey(candidate))
            {
                museum.museumPieces[candidate] = itemId;
                AddedMuseumTiles.Add(candidate);
                return;
            }
        }
    }

    public Item? FindOrTemporarilyUndonateMuseumItem(LibraryMuseum museum)
    {
        foreach (string objectId in Game1.objectData.Keys)
        {
            string qualifiedId = "(O)" + objectId;
            if (LibraryMuseum.IsItemSuitableForDonation(qualifiedId, checkDonatedItems: true))
            {
                Item item = ItemRegistry.Create(qualifiedId);
                if (museum.isItemSuitableForDonation(item))
                    return item;
            }
        }

        // All museum items are already donated on this save: temporarily un-donate one tile.
        foreach (Vector2 tile in museum.museumPieces.Keys)
        {
            string itemId = museum.museumPieces[tile];
            museum.museumPieces.Remove(tile);
            RemovedMuseumPieces.Add((tile, itemId));
            Item item = ItemRegistry.Create(itemId);
            if (museum.isItemSuitableForDonation(item))
                return item;
        }

        return null;
    }

    public void SnapshotShippingState()
    {
        if (Game1.player == null)
            return;

        BackupAndSetStat("itemsShipped", Game1.player.stats.Get("itemsShipped"));
        BackupAndSetStat("cropsShipped", Game1.player.stats.Get("cropsShipped"));

        if (BackupBasicShipped == null)
        {
            BackupBasicShipped = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string key in Game1.player.basicShipped.Keys)
                BackupBasicShipped[key] = Game1.player.basicShipped[key];
        }

        if (BackupAchievements == null)
            BackupAchievements = Game1.player.achievements.ToList();

        BackupMusicTrack ??= Game1.getMusicTrackName();

        if (!RestoreHudMessagesSnapshot)
        {
            BackupHudMessages = Game1.hudMessages.ToList();
            RestoreHudMessagesSnapshot = true;
        }
    }

    public void SnapshotQuestOfTheDay()
    {
        if (!HasBackupQuestOfTheDay)
        {
            BackupQuestOfTheDay = Game1.netWorldState.Value.QuestOfTheDay;
            HasBackupQuestOfTheDay = true;
        }
    }

    public void SnapshotTailoredItems()
    {
        if (Game1.player == null || BackupTailoredItems != null)
            return;

        BackupTailoredItems = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string key in Game1.player.tailoredItems.Keys)
            BackupTailoredItems[key] = Game1.player.tailoredItems[key];
    }

    public void RevealGiftTasteTemporarily(string npcName, string itemId)
    {
        if (Game1.player == null)
            return;

        if (!Game1.player.giftedItems.TryGetValue(npcName, out var giftData) || !giftData.ContainsKey(itemId))
        {
            Game1.player.revealGiftTaste(npcName, itemId);
            AddedRevealedGifts.Add((npcName, itemId));
        }
    }

    public void SnapshotBundleRewards()
    {
        if (BackupBundleRewards != null)
            return;

        CommunityCenter cc = Game1.RequireLocation<CommunityCenter>("CommunityCenter");
        BackupBundleRewards = new Dictionary<int, bool>();
        foreach (int key in cc.bundleRewards.Keys)
            BackupBundleRewards[key] = cc.bundleRewards[key];
    }

    public void AddTemporaryCraftingRecipe(string key, string rawDefinition)
    {
        if (!CraftingRecipe.craftingRecipes.ContainsKey(key))
        {
            CraftingRecipe.craftingRecipes[key] = rawDefinition;
            TempAddedCraftingRecipeDefs.Add(key);
        }
        if (Game1.player != null && Game1.player.craftingRecipes.TryAdd(key, 0))
            AddedCraftingRecipes.Add(key);
    }

    public void AddTemporaryCookingRecipe(string key, string rawDefinition)
    {
        if (!CraftingRecipe.cookingRecipes.ContainsKey(key))
        {
            CraftingRecipe.cookingRecipes[key] = rawDefinition;
            TempAddedCookingRecipeDefs.Add(key);
        }
        if (Game1.player != null && Game1.player.cookingRecipes.TryAdd(key, 0))
            AddedCookingRecipes.Add(key);
    }

    public void RestoreAll()
    {
        try
        {
            if (Game1.player != null)
            {
                foreach (KeyValuePair<int, Item?> kvp in BackupSlots)
                {
                    if (kvp.Key >= 0 && kvp.Key < Game1.player.Items.Count)
                        Game1.player.Items[kvp.Key] = kvp.Value;
                }
                BackupSlots.Clear();

                if (BackupToolIndex.HasValue)
                {
                    Game1.player.CurrentToolIndex = BackupToolIndex.Value;
                    BackupToolIndex = null;
                }

                if (BackupQuestLog != null)
                {
                    Game1.player.questLog.Set(BackupQuestLog);
                    BackupQuestLog = null;
                }

                foreach (Quest q in AddedQuests)
                    Game1.player.questLog.Remove(q);
                AddedQuests.Clear();

                foreach (string recipe in AddedCraftingRecipes)
                    Game1.player.craftingRecipes.Remove(recipe);
                AddedCraftingRecipes.Clear();

                foreach (string recipe in AddedCookingRecipes)
                    Game1.player.cookingRecipes.Remove(recipe);
                AddedCookingRecipes.Clear();

                foreach (string key in TempAddedCraftingRecipeDefs)
                    CraftingRecipe.craftingRecipes.Remove(key);
                TempAddedCraftingRecipeDefs.Clear();

                foreach (string key in TempAddedCookingRecipeDefs)
                    CraftingRecipe.cookingRecipes.Remove(key);
                TempAddedCookingRecipeDefs.Clear();

                if (BackupBasicShipped != null)
                {
                    foreach (string key in Game1.player.basicShipped.Keys.ToList())
                    {
                        if (!BackupBasicShipped.ContainsKey(key))
                            Game1.player.basicShipped.Remove(key);
                    }
                    foreach (var kvp in BackupBasicShipped)
                        Game1.player.basicShipped[kvp.Key] = kvp.Value;
                    BackupBasicShipped = null;
                }

                if (BackupAchievements != null)
                {
                    Game1.player.achievements.Clear();
                    foreach (int id in BackupAchievements)
                        Game1.player.achievements.Add(id);
                    BackupAchievements = null;
                }

                if (BackupTailoredItems != null)
                {
                    foreach (string key in Game1.player.tailoredItems.Keys.ToList())
                    {
                        if (!BackupTailoredItems.ContainsKey(key))
                            Game1.player.tailoredItems.Remove(key);
                    }
                    foreach (var kvp in BackupTailoredItems)
                        Game1.player.tailoredItems[kvp.Key] = kvp.Value;
                    BackupTailoredItems = null;
                }

                foreach (var (npcName, itemId) in AddedRevealedGifts)
                {
                    if (Game1.player.giftedItems.TryGetValue(npcName, out var giftData))
                        giftData.Remove(itemId);
                }
                AddedRevealedGifts.Clear();

                foreach (string shipped in AddedShippedKeys)
                    Game1.player.basicShipped.Remove(shipped);
                AddedShippedKeys.Clear();

                foreach (string fish in AddedFishCaughtKeys)
                    Game1.player.fishCaught.Remove(fish);
                AddedFishCaughtKeys.Clear();

                foreach (string cooked in AddedRecipesCookedKeys)
                    Game1.player.recipesCooked.Remove(cooked);
                AddedRecipesCookedKeys.Clear();

                foreach (KeyValuePair<string, uint> stat in BackupStatValues)
                    Game1.player.stats.Set(stat.Key, stat.Value);
                BackupStatValues.Clear();

                if (BackupHasClubCard.HasValue)
                {
                    Game1.player.hasClubCard = BackupHasClubCard.Value;
                    BackupHasClubCard = null;
                }

                if (BackupCanUnderstandDwarves.HasValue)
                {
                    Game1.player.canUnderstandDwarves = BackupCanUnderstandDwarves.Value;
                    BackupCanUnderstandDwarves = null;
                }

                if (BackupAvailableSpecialOrders != null && Game1.player.team != null)
                {
                    Game1.player.team.availableSpecialOrders.Set(BackupAvailableSpecialOrders);
                    BackupAvailableSpecialOrders = null;
                }

                if (BackupActiveSpecialOrders != null && Game1.player.team != null)
                {
                    Game1.player.team.specialOrders.Set(BackupActiveSpecialOrders);
                    BackupActiveSpecialOrders = null;
                }
            }

            if (RestoreHudMessagesSnapshot && BackupHudMessages != null)
            {
                Game1.hudMessages.Clear();
                foreach (HUDMessage msg in BackupHudMessages)
                    Game1.hudMessages.Add(msg);
                BackupHudMessages = null;
                RestoreHudMessagesSnapshot = false;
            }
            else
            {
                foreach (HUDMessage msg in AddedHudMessages)
                    Game1.hudMessages.Remove(msg);
            }
            AddedHudMessages.Clear();

            if (HasBackupQuestOfTheDay)
            {
                Game1.netWorldState.Value.SetQuestOfTheDay(BackupQuestOfTheDay);
                BackupQuestOfTheDay = null;
                HasBackupQuestOfTheDay = false;
            }

            if (BackupBundleRewards != null)
            {
                CommunityCenter cc = Game1.RequireLocation<CommunityCenter>("CommunityCenter");
                foreach (int key in cc.bundleRewards.Keys.ToList())
                {
                    if (!BackupBundleRewards.ContainsKey(key))
                        cc.bundleRewards.Remove(key);
                }
                foreach (var kvp in BackupBundleRewards)
                    cc.bundleRewards[kvp.Key] = kvp.Value;
                BackupBundleRewards = null;
            }

            if (AddedMuseumTiles.Count > 0 || RemovedMuseumPieces.Count > 0)
            {
                var museum = Game1.getLocationFromName("ArchaeologyHouse") as LibraryMuseum;
                if (museum != null)
                {
                    foreach (Vector2 tile in AddedMuseumTiles)
                        museum.museumPieces.Remove(tile);
                    foreach (var (tile, itemId) in RemovedMuseumPieces)
                        museum.museumPieces[tile] = itemId;
                }
                AddedMuseumTiles.Clear();
                RemovedMuseumPieces.Clear();
            }

            if (!string.IsNullOrEmpty(BackupMusicTrack))
            {
                Game1.changeMusicTrack(BackupMusicTrack, track_interruptable: true);
                BackupMusicTrack = null;
            }

            if (BackupLocation != null)
            {
                Game1.currentLocation = BackupLocation;
                BackupLocation = null;
            }
        }
        catch (Exception ex)
        {
            Monitor.Log($"ScenarioContext.RestoreAll warning: {ex.Message}", LogLevel.Warn);
        }
        finally
        {
            Notes = null;
            SkipCapture = false;
            SkipReason = null;
        }
    }
}
