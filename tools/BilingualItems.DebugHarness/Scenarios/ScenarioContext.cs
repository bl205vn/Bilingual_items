using StardewModdingAPI;
using StardewValley;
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
    public List<Microsoft.Xna.Framework.Vector2> AddedMuseumTiles { get; } = new();
    public GameLocation? BackupLocation { get; set; }
    public bool? BackupHasClubCard { get; set; }
    public bool? BackupCanUnderstandDwarves { get; set; }
    public Dictionary<string, uint> BackupStatValues { get; } = new();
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
            var candidate = new Microsoft.Xna.Framework.Vector2(x, 5);
            if (!museum.museumPieces.ContainsKey(candidate))
            {
                museum.museumPieces[candidate] = itemId;
                AddedMuseumTiles.Add(candidate);
                return;
            }
        }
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

            foreach (HUDMessage msg in AddedHudMessages)
                Game1.hudMessages.Remove(msg);
            AddedHudMessages.Clear();

            if (AddedMuseumTiles.Count > 0)
            {
                var museum = Game1.getLocationFromName("ArchaeologyHouse") as StardewValley.Locations.LibraryMuseum;
                if (museum != null)
                {
                    foreach (var tile in AddedMuseumTiles)
                        museum.museumPieces.Remove(tile);
                }
                AddedMuseumTiles.Clear();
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
