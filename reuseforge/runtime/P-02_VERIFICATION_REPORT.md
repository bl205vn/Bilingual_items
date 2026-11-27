# Phase 2 (`P-02` / `RUN-002`) Verification Report — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`
- **Approval:** `reuseforge:approval:BILINGUAL-ITEMS-SDV:C:002` (`approved: true`)
- **Target Game:** Stardew Valley `1.6.15.24356` (`SMAPI 4.5.2`) at `E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15`
- **Status:** Automated build (`0 warnings / 0 errors`), **117/117** unit/reflection/real-asset smoke tests, **13/13** Codex adversarial review remediations, deployment, and Release ZIP audit **COMPLETE (`VERIFYING` — ready for live in-game check)**

---

## 1. Delivered Scope (`T-007` .. `T-012`)
- **`T-007` (Pipeline B — Collections 0–3 & Junimo Bundles):** [PipelineB_CollectionsPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineB_CollectionsPatch.cs) (strictly Tabs `0–3` only, preserves `"???"` even after header split, Tabs `5–7` untouched) and [PipelineB_JunimoNotePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineB_JunimoNotePatch.cs) (preserves `scrambledText` and `!canReadJunimoText` `"???"` spoiler lock).
- **`T-008` (Pipeline B — Museum, Shelf Plaque, Storage/Quest Containers & Geodes):** [PipelineB_MuseumGeodeStoragePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineB_MuseumGeodeStoragePatch.cs) covering `MuseumMenu.draw` (fail-closed `holdingMuseumPiece` guard), `StorageContainer`, `QuestContainerMenu`, `GeodeMenu`, and **Museum shelf inspection plaque** (`LibraryMuseum.checkAction` Postfix + `DialogueBox.draw` + `SpriteText.drawString`) formatted as ` - Primary - Secondary - ` while preserving vanilla pagination and box geometry.
- **`T-009` (Pipeline C — Direct Draw HUDs):**
  - [PipelineC_CraftingRecipePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineC_CraftingRecipePatch.cs): width-clamped (`...`) ingredient formatting measured via `BilingualRunPlanner.PlanComposition`.
  - [PipelineC_CarpenterMenuPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineC_CarpenterMenuPatch.cs): `CarpenterMenu.draw` bounded within `68px` row pitch (`66f` max height + width checks), falling back cleanly to compact or vanilla row if oversized.
  - [PipelineC_HudMessagePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineC_HudMessagePatch.cs): non-mutating `HUDMessage.draw` scoped toast formatting (`LOCK-02`).
- **`T-010` (PowersTab, QuestLog Objective-Only, Search/Compat & Public API):**
  - [SearchMatcher.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Resolution/SearchMatcher.cs): diacritic-insensitive matching (`FormD` + `'đ'`/`'Đ'` -> `'d'`/`'D'`).
  - [Optional_PowersTabPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/Optional_PowersTabPatch.cs): GMCM-gated hover formatting preserving `"???"` / `!drawShadow`.
  - [Optional_QuestLogObjectivePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/Optional_QuestLogObjectivePatch.cs): bilingual item suffix strictly on `QuestLog._objectiveText` progress lines (word-boundary & line-wrap safe, never mutating `Quest`/`SpecialOrder` or touching quest titles/narrative prose).
  - [Compat_CjbAndBetterCrafting.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/Compat_CjbAndBetterCrafting.cs): parameterless reflection compat on `CJBok.ItemSpawner` + peaceful coexistence detection for `leclair.bettercrafting` (zero MPL-2.0 code, zero IL transpilers).
  - [IBilingualItemsApi.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/PublicApi/IBilingualItemsApi.cs) & [BilingualItemsApi.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/PublicApi/BilingualItemsApi.cs).
- **`T-011` (Phase 2 Wiring & GMCM):** [ModConfig.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/ModConfig.cs), [ModEntry.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/ModEntry.cs), [PatchSignatureValidator.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PatchSignatureValidator.cs), [GmcmRegistrar.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Integration/GmcmRegistrar.cs), [default.json](file:///e:/Sao%20l%C6%B0u/Bilingual_items/i18n/default.json), [vi.json](file:///e:/Sao%20l%C6%B0u/Bilingual_items/i18n/vi.json).
- **`T-012` (Smoke Tests & Packaging):** [RealAssetSmokeTests.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/tests/BilingualItems.Tests/RealAssetSmokeTests.cs).

---

## 2. Automated Verification Results
- **Unit, Reflection & Real-Asset Smoke Suite (`dotnet test -c Release`):** **`117 passed, 0 failed, 0 skipped`**
  - **27/27** Phase 1 + Phase 2 Harmony targets validated via reflection against real `Stardew Valley.dll 1.6.15.24356` (`11` Phase 1 + `16` Phase 2, `0` failures).
  - Verified real vanilla XNBs in `1.6.15`, real `Kou.ViethoaSV` pack + fonts, real `ELL.StardewValleyTHAI` XML `Thai.fnt` (`Thai_0.png`), and real system `.ttf` TrueType metrics.
- **Release Build, Deploy & ZIP (`dotnet build Bilingual_items.csproj -c Release /p:EnableModDeploy=true /p:EnableModZip=true`):** **`0 Warning(s), 0 Error(s)`**
- **Release ZIP Audit (`bin/Release/net6.0/Bilingual_items 2.0.0-alpha.1.zip`):** Contains strictly the 10 runtime files (`manifest.json`, `i18n/default.json`, `i18n/vi.json`, `Bilingual_items.dll`, `Cyotek.Drawing.BitmapFont.dll`, `FontStashSharp.*.dll`, `StbImageSharp.dll`, `StbTrueTypeSharp.dll`) with **0 forbidden files** (`MonoGame.Framework.dll`, `0Harmony.dll`, `mcp_config.json`, `tests/`, `doc/`, `reuseforge/`, `.tools/`, `Stardew_decompilers/` all excluded).

---

## 3. Codex Adversarial Review (`codex exec`, `gpt-6.2-sol`) & Fixes Applied
All **3 High**, **8 Medium**, and **2 Low** findings (`0 Critical`) from the read-only review were resolved and covered by regression tests:
1. **(High #1)** Disposed render scope on setup failure inside `BeginContainerDrawScope` and moved `Normalize(FormC)` before stack pop in [BilingualRenderScope.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualRenderScope.cs).
2. **(High #2)** Keyed [BilingualRunPlanner.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualRunPlanner.cs) cache by effective normalized text (`nfcText`) and added `PlanComposition` so same-length different scoped translations never collide.
3. **(High #3 & Med #4)** Switched `LibraryMuseum.checkAction` to a non-preempting `Postfix` preserving vanilla `DialogueBox` pagination/height and fitting bilingual `- Primary - Secondary -` inside box width + reserved header height.
4. **(Med #5)** Added word-boundary & line-wrap (`\s+`) item matching plus quest title/prose isolation in [Optional_QuestLogObjectivePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/Optional_QuestLogObjectivePatch.cs).
5. **(Med #6 & #7)** Unified Crafting, Carpenter, and HUD width/height clamping through `BilingualRunPlanner.PlanComposition` (`MeasureCompositionSize`), enforcing both width and `66f` height bounds in `CarpenterMenu` and removing the `120f` Crafting floor.
6. **(Med #8)** Moved `"???"` spoiler check after header/body split in [PipelineB_CollectionsPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineB_CollectionsPatch.cs).
7. **(Med #9)** Removed arbitrary single-line hover fallback in `BuildHoverTextSubstitution`, revalidated hovered container slots at draw time, and separated `GeodeMenu` hovered vs treasure scoping.
8. **(Med #10)** Restricted CJB `SearchItems` reflection probe to parameterless signature with `IsAssignableFrom(IEnumerable<SpawnableItem>)` verification.
9. **(Med #11)** Added `_gameThreadId` check and `FlushPendingInvalidationIfSafe()` before `IsMeasuring`/`IsRendering` guards in [BilingualFontManager.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualFontManager.cs) and [BilingualFontRenderer.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualFontRenderer.cs).
10. **(Low #12)** Changed `MuseumMenu.holdingMuseumPiece` reflection guard to fail closed when inaccessible.
11. **(Low #13)** Avoided eager `Item` property reads in `BilingualItemsApi.Matches` and guarded `ItemNameResolver.Resolve` inside `SearchMatcher.MatchesItem`.

---

## 4. Live SMAPI & `StardewValley-MCP` Check Status
- Checked running processes: `stardew-valley-mcp` sidecar is active, while `StardewModdingAPI.exe` (`1.6.15`) was not running during this headless build/verify pass.
- **In-Game Smoke Checklist (Run once game launches):**
  1. Launch `E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\StardewModdingAPI.exe` and confirm SMAPI logs `Initialized with 27 active patches, 0 disabled`.
  2. Open **GMCM** -> confirm `"HUD Surfaces"` / `"Hiển thị theo giao diện"` section toggles all 8 Phase 2 surfaces live.
  3. Inspect **Collections** (Tabs `0–3` vs `"???"` vs Tabs `5–7`), **Community Center / Junimo Bundles**, **Museum** (donation + shelf plaque `- Primary - Secondary -`), **Chests**, **Geodes**, **Crafting**, **Carpenter**, **Pickup Toast**, **PowersTab**, **QuestLog** (objective line only), and **CJB Item Spawner** search.
  4. Verify via read-only `stardew-valley-mcp` tools (`query_runtime`, `query_inventory`, `query_ui`) that `Item.DisplayName` remains unmutated (`LOCK-02`).

---

## 5. Live-Test Polish Pass (Screenshots Batches 1–4 + UX Consistency + MCP Inspection)
- **Automated Re-Verification:** **`120 passed, 0 failed, 0 skipped`** (`dotnet test -c Release`), **`0 Warning(s), 0 Error(s)`** Release ZIP build (`Bilingual_items 2.0.0-alpha.1.zip`, verified `10` runtime files). *(Note: live deploy to `E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Mods\Bilingual_items` for Fix #5 pending game exit because `StardewModdingAPI.exe` was running during build.)*
- **Fixes Applied:**
  1. **Museum Shelf Plaque Header Match ([PipelineB_MuseumGeodeStoragePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineB_MuseumGeodeStoragePatch.cs)):** Fixed `TryMatchWrappedHeaderLength` to tolerate `Game1.parseText` stripping the leading/trailing spaces around `" - {DisplayName} - "` (confirmed live via MCP and in `- Cuộn giấy Người lùn IV -`), and added `TrimLeadingSpace` in `SpriteTextDrawStringPatch` so the bilingual plaque header aligns flush-left with its description.
  2. **CarpenterMenu Width & Compact 2-Line Wrapping ([PipelineC_CarpenterMenuPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineC_CarpenterMenuPatch.cs)):** Replaced the conservative `maxWidthOfDescription - 76f` estimate with `ComputeAvailableIngredientWidth` matching vanilla `CarpenterMenu.draw` (`descriptionWidth - 116f`), kept short rows (`Đá (Stone)`, `Dừa (Coconut)`) on 1 line, and enabled compact 2-line rendering (`DrawOffsetY = -14f`, `InterLinePadOverride = 2f`, `SecondaryScaleFactor = 0.80f`/`0.72f`) for long materials (`Thạch anh Tinh luyện` / `Refined Quartz`, `Thỏi Iridium` / `Iridium Bar`, `Tinh thể Đất` / `Earth Crystal`, `Quả Xương rồng` / `Cactus Fruit`) inside the 68px row pitch.
  3. **Shop Barter Tooltip Bottom Padding ([PipelineA_TooltipPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineA_TooltipPatch.cs), [StructuredTextComposition.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/StructuredTextComposition.cs), [BilingualRunPlanner.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualRunPlanner.cs)):** Added layout hints (`DrawOffsetY = -4f`, `InterLinePadOverride = 3f`, `ExtraBottomPadding = 12f`) on wrapped 3-line barter requirements so secondary names clear the bottom tooltip border comfortably.
  4. **QuestLog Objective Line Wrapping ([Optional_QuestLogObjectivePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/Optional_QuestLogObjectivePatch.cs)):** Added role-preserving `WrapQuestObjectiveComposition` bounded to `width - 192 - 8` so long SpecialOrder objective lines (`Bỏ vào thùng chuyển hàng 100 Khoai tây (Potato).`) wrap cleanly onto line 2 without clipping `).` at the right scissor edge while keeping narrative prose untouched.
  5. **Barter Wrap Parentheses Removal & Vertical Standalone Hover Boxes ([PipelineA_TooltipPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineA_TooltipPatch.cs), [PipelineB_JunimoNotePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineB_JunimoNotePatch.cs), [PipelineB_MuseumGeodeStoragePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineB_MuseumGeodeStoragePatch.cs)):** Dropped parentheses on wrapped 3-line barter secondary names (`Maple Seed`), and converted standalone hover boxes (`JunimoNoteMenu`, `MuseumMenu`, `GeodeMenu`, `StorageContainer`, `QuestContainerMenu`) plus title-first multi-line hover boxes to vertical 2-line layout without parentheses honoring `SecondaryFirst`.
