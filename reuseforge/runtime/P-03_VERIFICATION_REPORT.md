# Phase 2.5 & Phase 3 Verification Report — `BILINGUAL-ITEMS-SDV`

- **Target Game:** Stardew Valley `1.6.15.24356` (`SMAPI 4.5.2`) at `E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15`
- **Status:** Automated build (`0 Warning(s), 0 Error(s)`), **`142/142`** unit, reflection & real-asset smoke tests (`32/32` Harmony targets verified), Release ZIP audit (`10` runtime files), and **live deployment to `1.6.15` COMPLETE**

---

## 1. Phase 2.5 Performance Hardening & Coupling Diagnostics
1. **Zero-Allocation `StringBuilder` Fast Path ([BilingualFontRenderer.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualFontRenderer.cs), [PipelineA_TooltipPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineA_TooltipPatch.cs)):** Guarded `BilingualRenderScope.IsActive` and `BilingualStringTracker.HasAnyTracked` BEFORE calling `text.ToString()`, eliminating per-frame `StringBuilder` string allocations globally outside bilingual scopes, and restored prior `IsRendering.Value` on nested draws.
2. **Value-Type Cache Key ([BilingualRunPlanner.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualRunPlanner.cs)):** Replaced `ConcurrentDictionary<string, ...>` + per-call `StringBuilder` key construction with `PlanCacheKey` (`readonly struct : IEquatable<PlanCacheKey>`), hoisted `LineSplitSeparators`, eliminated LINQ closures in `ApplyInlineOpticalAlignment`, and avoided redundant `FormC` normalizations via `IsNormalized` checks.
3. **2-Generation Rollover & Scope Pooling ([BilingualStringTracker.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualStringTracker.cs), [BilingualRenderScope.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualRenderScope.cs), [BilingualFontManager.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualFontManager.cs)):** Replaced hard capacity clears with 2-generation dictionary rollover, pooled per-thread scoped substitution dictionaries (`Max 8`), and added lock-free `volatile` fast reads after font handle initialization.
4. **Eliminated 60-FPS Layout Recomputation ([Optional_QuestLogObjectivePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/Optional_QuestLogObjectivePatch.cs), [PipelineB_JunimoNotePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineB_JunimoNotePatch.cs), [PipelineC_CarpenterMenuPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineC_CarpenterMenuPatch.cs), [PipelineC_CraftingRecipePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineC_CraftingRecipePatch.cs)):** Replaced `FieldInfo.GetValue` unboxing with `AccessTools.FieldRefAccess`, cached the `item_*` reverse index from `Game1.objectData`, memoized `QuestLog`, `CarpenterMenu`, and `CraftingRecipe` compositions per state key, wired `InvalidateCaches()` across locale/asset/config changes in [ModEntry.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/ModEntry.cs), and added private field health checks to `bilingual_audit` in [DiagnosticCommands.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Integration/DiagnosticCommands.cs).

---

## 2. Phase 3 Additional 1.6.15 Item Surfaces ([Phase3_AdditionalItemSurfacesPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/Phase3_AdditionalItemSurfacesPatch.cs))
All 4 high-value surfaces run under GMCM toggle **`ShowExtraItemSurfaces`** (`gmcm.show-extra-surfaces.name` in [ModConfig.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/ModConfig.cs), [GmcmRegistrar.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Integration/GmcmRegistrar.cs), [default.json](file:///e:/Sao%20l%C6%B0u/Bilingual_items/i18n/default.json), [vi.json](file:///e:/Sao%20l%C6%B0u/Bilingual_items/i18n/vi.json)) with **0 IL transpilers**:
1. **`ShopMenu` Sell-Inventory & `MovieConcession` (`ISalable`) Hover:** Vertically stacks `"Primary xN\nSecondary"` (without parens, preserving `"\n\nDescription"` when donatable) on player-inventory sell hovers, and annotates non-`Item` `ISalable` titles like `MovieConcession`.
2. **`FishingRod.draw` Fish-Caught Popup:** Vertically stacks caught fish names (`DrawOffsetY = -2f`, `InterLinePadOverride = 2f`, width-clamped cleanly above `"Length:"`, preserving `"???"` spoiler lock).
3. **`MasteryTrackerMenu.draw` (1.6 Mastery Cave):** Maps all 10 vanilla 1.6 Mastery rewards + qualified IDs to width-clamped compact single-line bilingual titles (memoized per skill page).
4. **`PondQueryMenu.draw` (Fish Pond):** Annotates `"PondQuery_Name"` (`Ao Cá (Secondary)`) and wraps fetch-request status item names cleanly (`BuildQuestObjectiveComposition` + `WrapQuestObjectiveComposition`, memoized per pond/status key).

---

## 3. Automated Verification & Packaging
- **Tests (`dotnet test -c Release`):** **`142 passed, 0 failed, 0 skipped`** (`+22` new perf, layout & Phase 3 tests; **32/32** Phase 1 + Phase 2 + Phase 3 Harmony targets and all private field bindings validated against `Stardew Valley.dll 1.6.15.24356`).
- **Build & Deploy `1.6.15`:** **`0 Warning(s), 0 Error(s)`** — deployed cleanly to `E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Mods\Bilingual_items`.
- **Release ZIP (`bin/Release/net6.0/Bilingual_items 2.0.0-alpha.1.zip`):** Contains strictly the 10 runtime files with zero forbidden artifacts.

---

## 4. Ellipsis-Elimination Follow-Up (Screenshot Batch 5)
1. **True Visual Ink Height for `CarpenterMenu` ([BilingualRunPlanner.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualRunPlanner.cs), [PipelineC_CraftingRecipePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineC_CraftingRecipePatch.cs), [PipelineC_CarpenterMenuPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineC_CarpenterMenuPatch.cs)):** Added `TextRunPlan.VisualHeight` (measuring actual glyph `InkBottom` without trailing `LineSpacing` air) and switched `CarpenterMenu` to `MeasureCompositionVisualSize` so tall Vietnamese fonts (`Kou.ViethoaSV`) reliably trigger 2-line wrap without parens or `...` on long materials like `Tinh thể Đất` / `Earth Crystal`.
2. **Scale-to-Fit Before Ellipsis ([PipelineC_CraftingRecipePatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineC_CraftingRecipePatch.cs), [Phase3_AdditionalItemSurfacesPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/Phase3_AdditionalItemSurfacesPatch.cs)):** Updated `BuildClampedCompactComposition` to try gentle secondary downscaling (`0.85f`, `0.75f`) before cutting with `...`, widened `MasteryTrackerMenu` to `width - 172f`, and taught `BuildMasteryRewardTitleComposition` to scale secondary (`0.84f`/`0.76f`/`0.68f`) or stack cleanly on 2 lines without parens above `c.label` before ever resorting to `...`.
