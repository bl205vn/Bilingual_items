# Implementation Roadmap — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`
- **Status:** `PLAN_READY` (Chờ duyệt Gate C để bắt đầu thực thi ngày mai)

```mermaid
flowchart LR
    G["Gate C Approval (P-01)"] --> W1["Wave 1: T-001 Scaffold & Config"]
    W1 --> W2A["Wave 2A: T-002 Sources & Hybrid 3-Tier"]
    W1 --> W2B["Wave 2B: T-003 3-Backend Font Engine"]
    W2A --> W3["Wave 3: T-004 ItemNameResolver"]
    W2B --> W4["Wave 4: T-005 Pipeline A Tooltip"]
    W3 --> W4
    W4 --> W5["Wave 5: T-006 ModEntry + GMCM + Phase 1 Test"]

    W5 --> G2["Phase 1 Checkpoint -> Gate C (P-02)"]
    G2 --> W6A["Wave 6A: T-007 Collections 0-3 & Junimo"]
    G2 --> W6B["Wave 6B: T-008 Museum, Storage, Geode"]
    G2 --> W6C["Wave 6C: T-009 Crafting, Carpenter, HUD"]
    G2 --> W6D["Wave 6D: T-010 PowersTab, Search, CJB, API"]
    W6A --> W7["Wave 7: T-011 Wire Phase 2"]
    W6B --> W7
    W6C --> W7
    W6D --> W7
    W7 --> W8["Wave 8: T-012 Real-Asset Smoke, ZIP & MCP Live Check"]
```

## Phân chia Phase

- **Phase 1 (`P-01` — MVP Core & Pipeline A, Waves 1–5):** Đủ chơi mượt ~75% game với mọi ngôn ngữ gốc + Custom Language (`.xnb`, `.fnt`, `.ttf`), hỗ trợ chéo `SourceId`, GMCM và `bilingual_audit`.
- **Phase 2 (`P-02` — Complete Item HUDs, Compat & Verification, Waves 6–8):** Phủ nốt Pipeline B (`CollectionsPage` 0–3, `JunimoNoteMenu`, `MuseumMenu`, bảng kệ bảo tàng `LibraryMuseum.checkAction` `- Primary - Secondary -`, `StorageContainer`, `QuestContainerMenu`, `GeodeMenu`), Pipeline C (`CraftingRecipe`, `CarpenterMenu`, `HUDMessage`), tùy chọn `PowersTab` & dòng mục tiêu `QuestLog` (`currentObjective` / `_objectiveText`), tìm kiếm `CJB Item Spawner`, `IBilingualItemsApi`, smoke test tài nguyên thật & kiểm thử sống.
- **Deferred (Phase 3 — Ngoài kế hoạch lần này):** `Billboard`, `SpecialOrdersBoard`, `PondQueryMenu`, `ShippingMenu`, `ItemListMenu`, `MasteryTrackerMenu`.
