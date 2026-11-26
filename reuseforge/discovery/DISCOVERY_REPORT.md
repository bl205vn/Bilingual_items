# Discovery Report — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`
- **Stage:** `DISCOVERY_COMPLETE` (routed to `reuseforge-candidate-auditor`)
- **Date:** `2026-11-26`

## 1. Capability Coverage Summary

| Capability | Candidates Discovered | Coverage Outlook |
| :--- | :--- | :--- |
| `CAP-001` Source Registry & Hybrid 3-Tier Loader | `CAND-US-LANG`, `CAND-MNT-TRACE`, `CAND-CP-API`, `CAND-LANGSWITCH` | High (local + CP + Tracer pattern; needs JSONC CP scanner) |
| `CAP-002` Stardew 1.6 Item Name Resolver | `CAND-US-RESOLVER` | High (`UntranslatedStardew` v1.3.0 core + `SourceId` extension) |
| `CAP-003` Multi-Format Fixed-Role Font Engine | `CAND-US-FONT`, `CAND-FONTSTASH`, `CAND-BMFONT-GAME` | High (needs disk `.fnt` + `.ttf` adapter fixes) |
| `CAP-004` Phase 1 Pipeline A Tooltip | `CAND-US-TOOLTIP`, `CAND-MNT-HOVERTEXT`, `CAND-UTI-NEOFORGE`, `CAND-SDV-BILING`, `CAND-DUALSUB` | High (`CAND-US-TOOLTIP` + barter `extraItemToShowIndex`) |
| `CAP-005` Phase 2 Pipeline B Hover Surfaces | `CAND-US-COLL` | Partial (`CollectionsPage` covered; `JunimoNoteMenu`, `MuseumMenu`, `StorageContainer`, `QuestContainerMenu`, `GeodeMenu` require new targeted patches) |
| `CAP-006` Phase 2 Pipeline C Direct-Draw Surfaces | **EMPTY SET** (No external candidate) | **New implementation required** (`CraftingRecipe`, `CarpenterMenu`, `HUDMessage`) |
| `CAP-007` Optional PowersTab | `CAND-US-POWERS` | High (port with GMCM toggle) |
| `CAP-008` Public API, Search & Mod Compat | `CAND-US-SEARCH`, `CAND-MNT-BC` | High (`SearchMatcher` + `CjbItemSpawnerIntegration` + clean-room `BetterCrafting` compat) |
| `CAP-009` GMCM & Console Diagnostics | `CAND-GMCM-API` | High (MIT standard SMAPI interface) |
| `CAP-010` Startup Validation & Lifecycle | `CAND-US-VALIDATOR` | High (update signature table to Phase 1 + 2 scope) |

## 2. Explicit Empty Candidate Set
- **`CAP-006` (`Phase 2 Pipeline C Essential Direct-Draw Surfaces`)**: Explicitly recorded as empty. Zero external Stardew mods implement scoped bilingual rendering for `CraftingRecipe.drawRecipeDescription`, `CarpenterMenu` ingredients, and `HUDMessage.ForItemGrab`.

## 3. Audit Priorities
1. **License & Internal-API Check (`CAND-MNT-TRACE`, `CAND-MNT-BC`, `CAND-MNT-HOVERTEXT`)**: Inspect `ModNameTooltip-main` `LICENSE` (MPL-2.0) and `.csproj` (`Krafs.Publicizer` on `StardewModdingAPI`).
2. **Real-Asset Font Defects (`CAND-US-FONT`, `CAND-FONTSTASH`)**: Verify `CustomBitmapFont` against `ELL.StardewValleyTHAI\assets\Content\Fonts\Thai.fnt` and check `FontStashSharp.MonoGame` vs Stardew's `MonoGame.Framework.dll 3.8.0.1641`.
3. **JSONC Custom Pack Format (`CAND-US-LANG`)**: Verify real `Kou.ViethoaSV` and `ELL.StardewValleyTHAI` `content.json` files (contain `//` comments & trailing commas).
