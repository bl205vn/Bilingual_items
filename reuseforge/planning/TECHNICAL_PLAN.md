# Technical Implementation Plan — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`
- **Scope:** Phase 1 (`P-01`: `T-001`..`T-006`) -> Phase 2 (`P-02`: `T-007`..`T-012`)

---

## 1. Sơ đồ Phụ thuộc Task & Làn chạy Song song (Task DAG & Waves)

```mermaid
flowchart LR
    subgraph P1["Phase 1: MVP Core & Pipeline A"]
        T001["T-001: Scaffold .csproj / ModConfig / Tests (Wave 1)"]
        T002["T-002: Sources & Hybrid 3-Tier Loader (Wave 2A)"]
        T003["T-003: 3-Backend Font Engine & Interception (Wave 2B)"]
        T004["T-004: ItemNameResolver & ItemCacheKey (Wave 3)"]
        T005["T-005: Pipeline A TooltipPatch & Validator (Wave 4)"]
        T006["T-006: ModEntry, GMCM & Audit Cmd (Wave 5)"]
    end

    subgraph P2["Phase 2: Pipeline B/C, Compat & Verification"]
        T007["T-007: Collections 0-3 & JunimoNote (Wave 6A)"]
        T008["T-008: Museum, Storage, Geode (Wave 6B)"]
        T009["T-009: CraftingRecipe, Carpenter, HUDMessage (Wave 6C)"]
        T010["T-010: PowersTab, Search, CJB, PublicAPI (Wave 6D)"]
        T011["T-011: Wire Phase 2 into ModEntry & GMCM (Wave 7)"]
        T012["T-012: Real-Asset Smoke, ZIP & Live MCP Check (Wave 8)"]
    end

    T001 --> T002
    T001 --> T003
    T002 --> T004
    T003 --> T005
    T004 --> T005
    T005 --> T006

    T006 --> T007
    T006 --> T008
    T006 --> T009
    T006 --> T010
    T007 --> T011
    T008 --> T011
    T009 --> T011
    T010 --> T011
    T011 --> T012
```

---

## 2. Đặc tả Kỹ thuật Từng Nhóm Task

1. **`T-001` (Scaffold & Config):**
   - Cập nhật `Bilingual_items.csproj`: `net6.0`, `Pathoschild.Stardew.ModBuildConfig 4.4.0`, `Lib.Harmony 2.4.3`, `FontStashSharp`, `StbTrueTypeSharp`, tham chiếu `BmFont.dll` (`Private="false"`), loại trừ `tests/**`, `doc/**`, `reuseforge/**`, `.tools/**`, `Stardew_decompilers/**`. Tạo `manifest.json` (`UniqueID: GiaHung.BilingualItems`), `ModConfig.cs`, `i18n/{default,vi}.json`, và `tests/BilingualItems.Tests/BilingualItems.Tests.csproj` (`xUnit`).
2. **`T-002` (Sources & Hybrid Loader — Wave 2A):**
   - Cài đặt `SourceId`, `SourceCatalog`, `RawContentProvider`, `CpPackScanner` (JSONC `AllowTrailingCommas + SkipComments`), `ItemOwnerTracker` (clean-room `AssetRequestedEventArgs.Edit`), `ExternalSourceRegistry` (chặn `..`).
3. **`T-003` (3-Backend Font Engine — Wave 2B):**
   - Cài đặt `IBilingualFontHandle`, `XnbSpriteFontHandle`, `BmFontDiskHandle` (XML + text `.fnt` + tìm `.png` kể cả `<page file="Thai_0"/>`), `TrueTypeFontHandle` + `StardewFontStashRenderer : IFontStashRenderer2`, `BilingualFontManager`, `BilingualRunPlanner`, `BilingualRenderScope`, `BilingualStringTracker`, `BilingualFontRenderer`, `FontInterceptionPatches`.
4. **`T-004` (Item Resolver — Wave 3):**
   - Port & nâng cấp `ItemCacheKey`, `ItemNameResolver` (13 tiền tố, `Wallpaper`/`Flooring`, `Flavored` + `Lexicon.makePlural`, `Tools`, `Trinkets`), `PowerNameResolver` theo chuỗi fallback `SourceId`.
5. **`T-005` & `T-006` (Pipeline A & Wiring — Wave 4–5):**
   - Cài `PatchSignatureValidator`, `PipelineA_TooltipPatch` (`drawToolTip` + `extraItemToShowIndex` barter box), `GmcmRegistrar`, `DiagnosticCommands` (`bilingual_audit`), `ModEntry`.
6. **`T-007`..`T-010` (Phase 2 Parallel Wave 6):**
   - Mỗi worker giữ file patch riêng biệt hoàn toàn: `T-007` (`CollectionsPage` Tabs 0–3 + `JunimoNoteMenu`), `T-008` (`MuseumMenu` + bảng kệ `LibraryMuseum.checkAction` `- Primary - Secondary -` + `StorageContainer` + `QuestContainerMenu` + `GeodeMenu`), `T-009` (`CraftingRecipe.drawRecipeDescription` + `CarpenterMenu` + `HUDMessage.ForItemGrab`), `T-010` (`PowersTab`, `QuestLog` objective-only line, `SearchMatcher`, `CjbItemSpawnerIntegration`, `BetterCraftingCompat`, `IBilingualItemsApi`).
7. **`T-011` & `T-012` (Phase 2 Integration & Full Verification — Wave 7–8):**
   - Nối toàn bộ module Phase 2 vào `ModEntry`, `ModConfig`, `PatchSignatureValidator`, `GmcmRegistrar`, `i18n/**`; chạy full test offline + smoke test `.xnb`/`.fnt`/`.ttf` thật + kiểm tra Release ZIP + checklist kiểm thử sống qua SMAPI/MCP.
