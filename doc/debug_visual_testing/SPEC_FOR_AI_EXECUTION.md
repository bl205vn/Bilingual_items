# AI Execution Specification: `BilingualItems.DebugHarness` Visual & Telemetry Testing System

> **Audience**: Coding AI Agent (execute verbatim after user approval)  
> **Companion Human Report**: [REPORT_FOR_HUMAN.md](REPORT_FOR_HUMAN.md)  
> **Target Runtime**: Stardew Valley `1.6.15` · SMAPI `4.x` (`MinimumApiVersion: 4.0.0`) · `.NET 6.0` · `Pathoschild.Stardew.ModBuildConfig 4.4.0`

---

## 1. Scope, Non-Goals, and Safety Guardrails

### 1.1. Scope
1. Build a **separate companion SMAPI dev-only mod** at `tools/BilingualItems.DebugHarness/` that programmatically opens every UI surface patched by `Bilingual_items`, applies deterministic synthetic cursor hover, captures dual-layer PNG screenshots (`*_composited.png` + `*_ui.png`), and emits structured JSON telemetry (`run_summary.json`).
2. Optionally (when approved by user) add a **minimal, zero-overhead read-only diagnostic observer** in `Bilingual_items` (`BilingualFontRenderer` + `IBilingualDiagnosticsApi`) so the harness captures exact measured dimensions, font backends, and container overflow events alongside screenshots.
3. Provide an end-to-end **AI Verification Loop** so an agent tests UI changes automatically before handing off to the human tester.

### 1.2. Non-Goals & Strict Boundaries
- **DO NOT** bundle `BilingualItems.DebugHarness` inside `Bilingual_items.dll` or `Bilingual_items` release zip. Immediately update `Bilingual_items.csproj` `<DefaultItemExcludes>` to include `tools/**`.
- **DO NOT** modify `.tools/StardewValley-MCP` or `.agents/plugins/stardew-valley-mcp` specs or read/log `SharedSecretBase64` from `mcp_config.json`.
- **DO NOT** mutate real farm buildings, museum layout, or permanent quests irreversibly:
  - Always freeze game time (`Game1.gameTimeInterval = 0` / restore on exit).
  - Prefer in-memory synthetic instances (`new FishPond(Vector2.Zero)`, `new StorageContainer(...)`, `new QuestContainerMenu(...)`, `new CarpenterMenu(...) { readOnly = true }`, `MovieTheater.GetConcessions()`).
  - Snapshot and restore any temporary `Game1.player` tool/item/quest mutations in `finally` / `Teardown()`.

---

## 2. Project Layout & Build Configuration

### 2.1. Directory Structure
```text
e:\Sao lưu\Bilingual_items\
├── Bilingual_items.csproj                 # Add ;tools/** to <DefaultItemExcludes>
├── Bilingual_items.slnx                   # Optionally add DebugHarness project
└── tools\
    ├── run-visual-test.ps1                # Phase 4 one-command runner
    └── BilingualItems.DebugHarness\
        ├── BilingualItems.DebugHarness.csproj
        ├── manifest.json
        ├── ModConfig.cs
        ├── ModEntry.cs
        ├── Capture\
        │   ├── FrameCaptureService.cs     # Harmony Postfix on Game1.renderScreenBuffer
        │   └── PixelDiffService.cs        # Phase 4 Golden Master diff on *_ui.png
        ├── Input\
        │   └── SyntheticCursorController.cs
        ├── Scenarios\
        │   ├── ISurfaceScenario.cs
        │   ├── ScenarioContext.cs
        │   ├── ScenarioRunner.cs          # Tick-based state machine
        │   ├── ScenarioRegistry.cs
        │   ├── Phase1Scenarios.cs
        │   ├── Phase2Scenarios.cs
        │   ├── Phase3Scenarios.cs
        │   └── CompatScenarios.cs
        ├── Ipc\
        │   ├── FileQueueIpcHost.cs        # Polls ipc/request.json on UpdateTicked
        │   └── IpcContracts.cs
        └── Telemetry\
            ├── RunSummaryModels.cs
            └── SmapiLogScanner.cs
```

### 2.2. Required Update to `Bilingual_items.csproj`
In `e:\Sao lưu\Bilingual_items\Bilingual_items.csproj` line 17, extend `<DefaultItemExcludes>`:
```xml
<DefaultItemExcludes>$(DefaultItemExcludes);tests/**;doc/**;.tools/**;.agents/**;reuseforge/**;Stardew_decompilers/**;tools/**</DefaultItemExcludes>
```

### 2.3. `tools/BilingualItems.DebugHarness/BilingualItems.DebugHarness.csproj`
Match `Bilingual_items.csproj` SDK, target framework, and game path resolution:
```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <Version>0.1.0</Version>
    <TargetFramework>net6.0</TargetFramework>
    <RootNamespace>BilingualItems.DebugHarness</RootNamespace>
    <AssemblyName>BilingualItems.DebugHarness</AssemblyName>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>

    <EnableHarmony>true</EnableHarmony>
    <EnableModDeploy Condition="'$(EnableModDeploy)' == ''">false</EnableModDeploy>
    <EnableModZip Condition="'$(EnableModZip)' == ''">false</EnableModZip>
    <EnableGameDebugging>false</EnableGameDebugging>

    <GamePath Condition="'$(GamePath)' == '' AND '$(STARDEW_GAME_PATH)' != ''">$(STARDEW_GAME_PATH)</GamePath>
    <GamePath Condition="'$(GamePath)' == '' AND Exists('E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Stardew Valley.dll')">E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15</GamePath>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Pathoschild.Stardew.ModBuildConfig" Version="4.4.0" PrivateAssets="all" />
  </ItemGroup>

  <ItemGroup>
    <None Include="manifest.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>

</Project>
```
> **Note on Dependency Isolation**: Keep `BilingualItems.DebugHarness` decoupled from `Bilingual_items.dll` at compile time via SMAPI `ModRegistry.GetApi<IBilingualDiagnosticsApi>(...)` (or duplicate the tiny interface contract) so `DebugHarness` still loads even when running A/B vanilla comparisons without `Bilingual_items` enabled.

### 2.4. `tools/BilingualItems.DebugHarness/manifest.json`
```json
{
  "Name": "Bilingual Items - Debug Visual Harness",
  "Author": "BilingualItems Dev",
  "Version": "0.1.0",
  "Description": "Dev-only automated UI surface launcher, dual-layer frame capture, and telemetry harness for Bilingual_items.",
  "UniqueID": "BilingualItems.DebugHarness",
  "EntryDll": "BilingualItems.DebugHarness.dll",
  "MinimumApiVersion": "4.0.0",
  "Dependencies": [
    {
      "UniqueID": "GiaHung.BilingualItems",
      "IsRequired": false
    }
  ]
}
```

---

## 3. Verified Stardew Valley 1.6.15 Signatures (`Stardew_decompilers`)

Every signature below was directly verified in `e:\Sao lưu\Bilingual_items\Stardew_decompilers\`:

| Symbol | Verified Location | Exact Signature / Field |
|---|---|---|
| `Game1.renderScreenBuffer` | `StardewValley/Game1.cs:L14398` | `protected virtual void renderScreenBuffer(RenderTarget2D target_screen)` |
| `Game1.uiScreen` | `StardewValley/Game1.cs:L1961, L2525` | `public RenderTarget2D uiScreen` (created with `RenderTargetUsage.PreserveContents`) |
| `Game1.getMouseX` | `StardewValley/Game1.cs:L11900, L11905` | `public static int getMouseX()` / `public static int getMouseX(bool ui_scale)` |
| `Game1.getMouseY` | `StardewValley/Game1.cs:L11928, L11933` | `public static int getMouseY()` / `public static int getMouseY(bool ui_scale)` |
| `DebugCommands.TryHandle` | `StardewValley/DebugCommands.cs:L5870` | `public static bool TryHandle(string[] command, IGameLogger log = null)` |
| `GameMenu` | `StardewValley.Menus/GameMenu.cs:L75, L196, L407` | `public GameMenu(int startingTab, int extra = -1, bool playOpeningSound = true)` · `changeTab(int whichTab, bool playSound = true)` |
| `InventoryPage` | `StardewValley.Menus/InventoryPage.cs:L67` | `public InventoryPage(int x, int y, int width, int height)` |
| `CraftingPage` | `StardewValley.Menus/CraftingPage.cs:L70` | `public CraftingPage(int x, int y, int width, int height, bool cooking = false, bool standaloneMenu = false, List<IInventory> materialContainers = null)` |
| `CollectionsPage` | `StardewValley.Menus/CollectionsPage.cs:L84` | `public CollectionsPage(int x, int y, int width, int height)` |
| `PowersTab` | `StardewValley.Menus/PowersTab.cs:L31` | `public PowersTab(int x, int y, int width, int height)` |
| `QuestLog` | `StardewValley.Menus/QuestLog.cs:L63` | `public QuestLog()` |
| `ShopMenu` | `StardewValley.Menus/ShopMenu.cs:L278, L315, L335` | `public ShopMenu(string shopId, List<ISalable> itemsForSale, int currency = 0, ...)` |
| `Utility.TryOpenShopMenu` | `StardewValley/Utility.cs:L4150, L4203` | `TryOpenShopMenu(string shopId, GameLocation location, ..., bool forceOpen = false)` |
| `MovieTheater.GetConcessions` | `StardewValley.Locations/MovieTheater.cs:L1470` | `public static Dictionary<string, MovieConcession> GetConcessions()` |
| `JunimoNoteMenu` | `StardewValley.Menus/JunimoNoteMenu.cs:L106, L178` | `public JunimoNoteMenu(bool fromGameMenu, int area = 1, bool fromThisMenu = false)` · `public JunimoNoteMenu(Bundle b, string noteTexturePath)` |
| `MuseumMenu` | `StardewValley.Menus/MuseumMenu.cs:L43` | `public MuseumMenu(InventoryMenu.highlightThisItem highlighterMethod)` |
| `LibraryMuseum` | `StardewValley.Locations/LibraryMuseum.cs:L343, L364, L456` | `OpenRearrangeMenu()` · `OpenDonationMenu()` · `checkAction(Location, xTile.Dimensions.Rectangle, Farmer)` |
| `GeodeMenu` | `StardewValley.Menus/GeodeMenu.cs:L22-38` | `public GeodeMenu()` · fields `geodeTreasure`, `geodeAnimationTimer`, `delayBeforeShowArtifactTimer` |
| `CarpenterMenu` | `StardewValley.Menus/CarpenterMenu.cs:L260` | `public CarpenterMenu(string builder, GameLocation targetLocation = null)` · `menu.readOnly = true` |
| `MasteryTrackerMenu` | `StardewValley.Menus/MasteryTrackerMenu.cs:L30` | `public MasteryTrackerMenu(int whichSkill = -1)` (`-1` pedestal, `0..4` skills) |
| `PondQueryMenu` | `StardewValley.Menus/PondQueryMenu.cs:L56` | `public PondQueryMenu(FishPond fish_pond)` |
| `StorageContainer` | `StardewValley.Menus/StorageContainer.cs:L18` | `public StorageContainer(IList<Item> inventory, int capacity, int rows = 3, ...)` |
| `QuestContainerMenu` | `StardewValley.Menus/QuestContainerMenu.cs:L25` | `public QuestContainerMenu(IList<Item> inventory, int rows = 3, ...)` |
| `ItemGrabMenu` | `StardewValley.Menus/ItemGrabMenu.cs:L160` | `public ItemGrabMenu(IList<Item> inventory, object context = null)` |
| `HUDMessage` | `StardewValley/HUDMessage.cs:L87, L99` | `ForItemGained(Item item, int count, string type = null)` · `ForCornerTextbox(string message)` |
| `FishingRod` | `StardewValley.Tools/FishingRod.cs:L1359, L1575` | `draw(SpriteBatch b)` · `fishCaught`, `whichFish`, `fishSize`, `numberOfFishCaught`, `lastUser` |

---

## 4. Core Subsystem Specifications

### 4.1. `FrameCaptureService` (Dual-Layer Capture)
**Critical Architecture Rule**: Do **NOT** call `GraphicsDevice.GetBackBufferData()` in SMAPI's `IDisplayEvents.Rendered`. Inside `Game1.cs`, `IDisplayEvents.Rendered` (`RenderSteps.FullScene` at `L13867`) executes **before** `this.renderScreenBuffer(target_screen)` (`L13655`).

**Implementation**:
1. Apply Harmony Postfix to `Game1.renderScreenBuffer(RenderTarget2D)` (via `AccessTools.Method(typeof(Game1), "renderScreenBuffer", new[] { typeof(RenderTarget2D) })`).
2. Gate execution behind `if (!_capturePending) return;` so normal gameplay incurs a single boolean branch.
3. Inside the Postfix (already on the main GPU/render thread, right after `SetRenderTarget(null)` and `uiScreen` compositing):
   - Reset `_capturePending = false;` in `try/finally`.
   - **Layer 1 (`<id>_composited.png`)**:
     ```csharp
     var device = Game1.graphics.GraphicsDevice;
     int w = device.PresentationParameters.BackBufferWidth;
     int h = device.PresentationParameters.BackBufferHeight;
     var pixels = new Color[w * h];
     device.GetBackBufferData(pixels);
     using var tex = new Texture2D(device, w, h, false, SurfaceFormat.Color);
     tex.SetData(pixels);
     using var fs = File.Create(compositedPath);
     tex.SaveAsPng(fs, w, h);
     ```
   - **Layer 2 (`<id>_ui.png`)**:
     - If `Game1.game1.uiScreen != null && !Game1.game1.uiScreen.IsDisposed`:
       ```csharp
       using var uiFs = File.Create(uiPath);
       Game1.game1.uiScreen.SaveAsPng(uiFs, Game1.game1.uiScreen.Width, Game1.game1.uiScreen.Height);
       ```
     - Else record `uiCaptureSkippedReason = "uiScreen null or disposed"` (occurs when `uiScale == 1.0f && zoomLevel == 1.0f` depending on platform flags—test and log whether `uiScreen` is allocated when `uiScale == 1.0f`, and fall back to composited-only gracefully if null).
4. Set `_lastCaptureResult` and signal completion to `ScenarioRunner` on the next `UpdateTicked`.

### 4.2. `SyntheticCursorController` (Deterministic Hover)
1. Expose static `bool IsOverrideActive`, `int OverrideUiX`, `int OverrideUiY`.
2. Patch `Game1.getMouseX(bool ui_scale)` and `Game1.getMouseY(bool ui_scale)` with fast Harmony Prefixes:
   ```csharp
   if (!IsOverrideActive) return true;
   __result = ui_scale ? OverrideUiX : (int)(OverrideUiX * Game1.options.uiScale / Game1.options.zoomLevel);
   return false;
   ```
3. Provide helper `HoverComponent(IClickableMenu menu, ClickableComponent? component)`:
   - Computes `Point center = component.bounds.Center;`
   - Calls `SetOverride(center.X, center.Y);`
   - Calls `menu.performHoverAction(center.X, center.Y);`
4. **Safety**: Always call `ClearOverride()` in `ScenarioRunner` `Teardown()`, `bdbg_close`, and `ReturnedToTitle` / `Dispose()`.

### 4.3. `ScenarioRunner` (Non-Blocking Tick State Machine)
Never block the main thread (`Thread.Sleep` will freeze rendering!). Run a `GameLoop.UpdateTicked` state machine:
- `Idle` -> `PrepareRun` (freeze time via `Game1.gameTimeInterval = 0` every tick; record `SMAPI-latest.txt` line offset)
- For each scenario in queue:
  1. `Setup`: Save original state, seed temporary objects/quests if needed, clear active menu.
  2. `Open`: Instantiate/open target menu or trigger HUD/FishingRod state.
  3. `SettleOpen`: Wait **3 update ticks** (lets menu layout & initial `FontStashSharp` glyphs settle).
  4. `ApplyHover`: Call `SyntheticCursorController.HoverComponent(...)` (if scenario has hover targets).
  5. `SettleHover`: Wait **3 update ticks** (lets `performHoverAction` & tooltip text settle).
  6. `ArmCapture`: Set `FrameCaptureService.ArmCapture(compositedPath, uiPath)`.
  7. `WaitCapture`: Wait until `FrameCaptureService` completes (timeout: 60 ticks).
  8. `Teardown`: Close menu (`Game1.exitActiveMenu()` or `Game1.activeClickableMenu = null`), clear cursor override, restore player state in `try/finally`.
- `FinalizeRun`: Restore time-freeze state, collect `bilingual_audit` + `SmapiLogScanner` delta, write `run_summary.json` atomically (`tmp` -> move).

---

## 5. Complete Scenario Specifications (`ISurfaceScenario`)

| Scenario ID | Phase | Setup / Open / Hover / Teardown Contract |
|---|---|---|
| `01_inventory_tooltip` | P1 | Ensure slot 0 has a valid bilingual-rich item (backup slot 0 if needed, place `(O)74` Prismatic Shard). Open `new GameMenu(GameMenu.inventoryTab, playOpeningSound: false)`. Hover `((InventoryPage)menu.pages[0]).inventory.inventory[0]`. |
| `02_item_grab_menu` | P1 | Create in-memory `List<Item>` (`(O)74`, `(O)163`, `(BC)StatueOfBlessings`). Open `new ItemGrabMenu(items, context: null)`. Hover `menu.ItemsToGrabMenu.inventory[0]`. |
| `03_shop_buy_and_sell` | P1 | Call `Utility.TryOpenShopMenu("SeedShop", Game1.player.currentLocation, null, null, forceOpen: true)`. Variant A: hover `shop.forSaleButtons[0]`. Variant B: hover `shop.inventory.inventory[0]` (tests sell-inventory patch). |
| `04_crafting_and_cooking` | P1 | Ensure player knows at least 1 recipe (check `Game1.player.craftingRecipes` / `cookingRecipes`; temporarily add `"Chest"` / `"Fried Egg"` and restore on teardown if empty). Open `new CraftingPage(x, y, w, h, cooking: false, standaloneMenu: true)` (and `cooking: true`). Hover first populated recipe in `pagesOfCraftingRecipes[0]`. |
| `05_quest_log` | P1 | Backup `Game1.player.questLog` / `team.specialOrders` count; if empty add `new ItemDeliveryQuest()` / `"1"`. Open `new QuestLog()`. Capture A: list view. Then invoke `menu.receiveLeftClick(btn.bounds.Center.X, btn.bounds.Center.Y)` on `questLogButtons[0]` -> settle 3 ticks -> Capture B: objective detail view (`_shownQuest` + `_objectiveText`). |
| `06_hud_message` | P1 | Call `Game1.addHUDMessage(HUDMessage.ForItemGained(ItemRegistry.Create("(O)24"), 1))` and `Game1.addHUDMessage(HUDMessage.ForCornerTextbox("Test: " + ItemRegistry.Create("(O)74").DisplayName))`. Settle 2 ticks (`transparency == 1f`). Capture `composited` + `ui`. Clear injected messages on teardown. |
| `07_shop_movie_concession` | P2 | `var concessions = MovieTheater.GetConcessions().Values.Cast<ISalable>().ToList();` Open `new ShopMenu("Concessions", concessions)`. Hover `forSaleButtons[0]`. |
| `08_collections_tabs` | P2 | Open `new GameMenu(GameMenu.collectionsTab, false)`. Inspect `CollectionsPage`: iterate tabs `0..4`, click tab if unlocked items exist, hover first unlocked entry in `collections[tab][0]`. |
| `09_junimo_note_and_bundle` | P2 | Open `new JunimoNoteMenu(fromGameMenu: true, area: 0)`. Capture overview; if `bundles.Count > 0`, click `bundles[0]` to open `singleBundleMenu`, hover first `ingredientSlots[0]` and `ingredientList[0]` -> capture detail. |
| `10_museum_menu` | P2 | Call `new MuseumMenu(InventoryMenu.highlightNoItems)`. Hover donated item or inventory item. Also variant with `MuseumMenu(museum.isItemSuitableForDonation)`. Release `LibraryMuseum.mutex` if locked. |
| `11_museum_plaque` | P2 | Resolve `LibraryMuseum museum = Game1.RequireLocation<LibraryMuseum>("ArchaeologyHouse")`. Find first donated tile `kvp.Key` in `museum.museumPieces` (if none, temporarily add `new Vector2(26, 5) -> "96"` and remove in teardown). Call `museum.checkAction(new xTile.Dimensions.Location((int)tile.X, (int)tile.Y), Game1.viewport, Game1.player)`. Capture active `DialogueBox`. |
| `12_geode_menu` | P2 | Open `var gm = new GeodeMenu();` set `gm.geodeTreasure = ItemRegistry.Create("(O)538"); gm.geodeAnimationTimer = 0; gm.delayBeforeShowArtifactTimer = 0f;`. Capture directly. |
| `13_storage_and_quest_containers` | P2 | Variant A: `new StorageContainer(testItems, 9, 3)`, hover `ItemsToGrabMenu.inventory[0]`. Variant B: `new QuestContainerMenu(testItems, 3)`, hover `ItemsToGrabMenu.inventory[0]`. |
| `14_carpenter_menu` | P2 | Variant A: `new CarpenterMenu("Robin", Game1.getFarm()) { readOnly = true }`. Variant B: `new CarpenterMenu("Wizard", Game1.getFarm()) { readOnly = true }`. Capture ingredient list panel. |
| `15_powers_tab` | P2 | Open `new GameMenu(GameMenu.powersTab, false)`. If `powers[0]` has entries, hover `powers[0][0]`. |
| `16_fishing_rod_popup` | P2 | Backup `Game1.player.CurrentTool` (slot `CurrentToolIndex`). Temporarily equip `new FishingRod()` with `lastUser = Game1.player`, `fishCaught = true`, `whichFish = ItemRegistry.GetMetadata("(O)163")`, `fishSize = 50`, `numberOfFishCaught = 1`, `fromFishPond = false`. Settle 3 ticks, capture `*_composited.png` (world layer!), restore original tool in `finally`. |
| `17_mastery_tracker` | P2 | Capture `new MasteryTrackerMenu(-1)` (pedestal) and `new MasteryTrackerMenu(0)` (Farming), `(1)` (Fishing), `(3)` (Mining), `(4)` (Combat). |
| `18_pond_query` | P2 | Instantiate in-memory `var pond = new FishPond(Vector2.Zero); pond.fishType.Value = "698"; pond.currentOccupants.Value = 3; pond.maxOccupants.Value = 3; pond.neededItem.Value = ItemRegistry.Create("(O)68"); pond.neededItemCount.Value = 1;` Open `new PondQueryMenu(pond)`. |
| `19_compat_optional` | P4 | Check `ModRegistry.IsLoaded("CJBok.ItemSpawner")` & `"leclair.bettercrafting"`. Run optional smoke checks if loaded; otherwise log `status: "skipped"`. |

---

## 6. Control Interfaces & IPC Schemas

### 6.1. SMAPI Console Commands
- `bdbg_list` — prints all registered scenario IDs and phases.
- `bdbg_open <scenarioId>` — runs setup + open + hover without closing so a human or AI can inspect interactively.
- `bdbg_capture <name>` — captures current frame immediately to `test-runs/manual/<name>_{composited,ui}.png`.
- `bdbg_suite [all|p1|p2|<comma-separated-ids>]` — executes scenarios sequentially into `test-runs/<yyyyMMdd_HHmmss>/`.
- `bdbg_debug <vanillaDebugArgs...>` — delegates directly to `StardewValley.DebugCommands.TryHandle(args, logger)`.
- `bdbg_close` — exits active menu, clears cursor override, restores state.

### 6.2. File-Queue IPC Contract (`<ModDir>/ipc/`)
Watched on `UpdateTicked` every 15 ticks (~0.25s) when `ScenarioRunner.IsIdle`:
- **Request (`<ModDir>/ipc/request.json`)**:
  ```json
  {
    "runId": "20261129_171500",
    "suite": "all",
    "scenarios": [],
    "uiScales": [1.0],
    "locales": [],
    "captureUiLayer": true,
    "captureCompositedLayer": true,
    "settleFrames": 3
  }
  ```
  - Immediately rename/delete `request.json` -> `processing.json` on pickup so duplicate triggers cannot occur.
- **Output (`<ModDir>/test-runs/<runId>/run_summary.json`)** + copy pointer `<ModDir>/ipc/latest_result.json`:
  ```json
  {
    "runId": "20261129_171500",
    "status": "completed",
    "startedAtUtc": "2026-11-29T10:15:00Z",
    "completedAtUtc": "2026-11-29T10:15:24Z",
    "environment": {
      "gameVersion": "1.6.15",
      "liveLocale": "vi",
      "secondaryLanguage": "en",
      "uiScale": 1.0,
      "zoomLevel": 1.0,
      "bilingualItemsLoaded": true,
      "bilingualAudit": { "appliedPatches": 22, "disabledPatches": 0 }
    },
    "smapiLogDelta": {
      "newErrors": [],
      "newWarnings": []
    },
    "scenarios": [
      {
        "id": "01_inventory_tooltip",
        "status": "ok",
        "compositedImage": "test-runs/20261129_171500/01_inventory_tooltip_composited.png",
        "uiImage": "test-runs/20261129_171500/01_inventory_tooltip_ui.png",
        "telemetry": {
          "drawCount": 6,
          "overflowCount": 0,
          "fallbackFontCount": 0,
          "samples": [
            {
              "surface": "Tooltip",
              "text": "Mảnh Lăng Kính",
              "backend": "TrueType",
              "measuredWidth": 184.5,
              "maxWidth": 320.0,
              "overflow": false
            }
          ]
        },
        "error": null
      }
    ]
  }
  ```

---

## 7. Optional Read-Only Telemetry Hook in `Bilingual_items` (Phase 3)

If approved by the user:
1. Add `PublicApi/IBilingualDiagnosticsApi.cs` in `Bilingual_items`:
   - `string GetAuditReport();`
   - `IDisposable BeginRenderCapture(Action<BilingualRenderTelemetryEvent> observer);`
2. In `Core/Fonts/BilingualFontRenderer.cs`:
   - Hold a static `Action<BilingualRenderTelemetryEvent>? _telemetryObserver`.
   - Inside `TryMeasureString` / `TryDrawString`, **only if `_telemetryObserver != null`**, emit `(SurfaceContext, Text, Backend, MeasuredSize, MaxWidth, Position, IsFallback)`. Zero allocation and single null check when inactive.
3. Expose via `ModEntry.GetApi()` (or a separate `GetDiagnosticsApi()` / interface implementation) so `DebugHarness` correlates exact font metrics with every captured frame.

---

## 8. End-to-End AI Verification Loop Playbook

Whenever the AI agent modifies `Bilingual_items` UI/patch/font code, execute this loop before asking the human to test:
1. **Tier 1 (Unit Tests)**: Run `dotnet test e:\Sao lưu\Bilingual_items\tests\BilingualItems.Tests\BilingualItems.Tests.csproj` — must pass 100%.
2. **Build & Deploy**: Build `Bilingual_items.csproj` and `tools/BilingualItems.DebugHarness/BilingualItems.DebugHarness.csproj` to the game `Mods/` folder (with `EnableModDeploy=true` during dev builds).
3. **Ensure Game Session Ready**: Ask user to launch SMAPI on the dedicated `DebugTestSave` (or check via `StardewValley-MCP` `query_runtime` that a save is loaded).
4. **Trigger Visual Suite**: Write `ipc/request.json` and wait for `ipc/latest_result.json` matching `runId`.
5. **Tier 2 (Automated Data & Log Gate)**:
   - Parse `run_summary.json`: verify `bilingualAudit.disabledPatches == 0`, `smapiLogDelta.newErrors.Count == 0`, all non-optional scenarios `status == "ok"`, and `overflowCount == 0`.
6. **Tier 3 (AI Vision Inspection)**:
   - Open every captured `*_ui.png` (and `*_composited.png` for world-layer surfaces like `16_fishing_rod_popup` and `06_hud_message`) with `read_file`.
   - Grade each image against the **Visual QA Rubric**:
     - [ ] Vietnamese diacritics crisp & properly positioned (no clipped accents `ă, ấ, ệ, ộ, ư`, no tofu `□□`).
     - [ ] Primary & secondary lines cleanly spaced (no vertical overlap, no colliding with item icons/prices/buttons).
     - [ ] Tooltip/panel stays completely inside viewport bounds (no right/bottom clipping).
     - [ ] `HideDuplicates` respected when primary == secondary.
     - [ ] Readability & contrast legible against Stardew's parchment/dark tooltip backgrounds.
7. **Fix-Rebuild-Retest**: If any Tier 2 or Tier 3 defect is found, fix `Bilingual_items`, rebuild, re-run the failing scenario(s), and re-verify.
8. **Tier 4 (Human Handoff)**: Deliver concise Pass/Fail matrix + direct links to captured screenshots for final human playtesting.

---

## 9. Implementation Checklist & Acceptance Gates

- [ ] **Step A (P1)**: Exclude `tools/**` in `Bilingual_items.csproj`; scaffold `BilingualItems.DebugHarness`; verify `dotnet build` succeeds with 0 errors and `Bilingual_items.dll` contains zero `DebugHarness` types.
- [ ] **Step B (P1)**: Implement `FrameCaptureService` + `ScenarioRunner` + `FileQueueIpcHost` + 6 MVP scenarios. Smoke-test in running SMAPI session: verify both `*_composited.png` and `*_ui.png` are valid non-blank PNGs matching the visible menu.
- [ ] **Step C (P2)**: Implement `SyntheticCursorController` + remaining 12+ scenarios. Run full `bdbg_suite all` with real OS mouse parked in screen corner; verify tooltips appear on target slots in every menu and player state is restored cleanly afterward.
- [ ] **Step D (P3)**: Wire optional read-only `IBilingualDiagnosticsApi` + `SmapiLogScanner`; verify `run_summary.json` accurately flags intentional test overflow and reports 0 new SMAPI errors on clean run.
- [ ] **Step E (P4)**: Add `tools/run-visual-test.ps1`, multi-`uiScale` (`0.75`, `1.0`, `1.25`) matrix support, and `PixelDiffService` against golden `*_ui.png` baselines.

---

## 10. Known Pitfalls & Mitigations

1. **Wrong Capture Hook (`IDisplayEvents.Rendered`)**: Fires before `Game1.renderScreenBuffer` composites `uiScreen` onto BackBuffer. **Always capture in Postfix of `Game1.renderScreenBuffer`**.
2. **`uiScreen` Null Under Certain Configs**: When `uiScreen == null` or disposed, skip Layer 2 gracefully and rely on `*_composited.png`.
3. **FontStashSharp First-Frame Baking**: Glyph atlases populate lazily during first draw. Wait **>= 3 frames** after opening/hovering before capture.
4. **Coordinate Space Mismatch (`uiViewport` vs `viewport`)**: `ClickableComponent.bounds` are in UI coordinates (`uiViewport`). Override `Game1.getMouseX(bool ui_scale)` / `getMouseY(bool ui_scale)` respecting the `ui_scale` parameter.
5. **World-Layer Surfaces Missing in `*_ui.png`**: `FishingRod.draw` renders in world space (`target_screen`), NOT `uiScreen`. Always inspect `*_composited.png` for `16_fishing_rod_popup`.
6. **LibraryMuseum Mutex Deadlock**: `OpenDonationMenu()` / `OpenRearrangeMenu()` locks `museum.mutex`. Construct `MuseumMenu` carefully or ensure `exitFunction` / `Teardown` releases mutex.
7. **CarpenterMenu Farm Mutation**: Always set `carpenterMenu.readOnly = true` (matches `GameLocation.cs:L12548`) so construction placement mode is never armed.
8. **GeodeMenu Animation Race**: Zero `geodeAnimationTimer = 0` and `delayBeforeShowArtifactTimer = 0f` when assigning `geodeTreasure` so the treasure tooltip/banner is visible immediately.
