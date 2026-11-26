# Project Specification — `BILINGUAL-ITEMS-SDV` (`Bilingual_items`)

- **Protocol:** `reuseforge/1.0`
- **Project ID:** `BILINGUAL-ITEMS-SDV`
- **State:** `PLAN_READY` (Pending Gate C Execution Approval)
- **Approved Architecture:** Gate B (`reuseforge:approval:BILINGUAL-ITEMS-SDV:B:001`)

---

## 1. Mục tiêu & Phạm vi khóa cứng (Phase 1 + Phase 2)

`Bilingual_items` là bản làm lại tinh gọn của `UntranslatedStardew` v1.3.0 (lấy cảm hứng phạm vi từ `UntranslatedItems-neoforge-26.2-1.22`), tập trung **duy nhất vào tên Item** (và tùy chọn `PowersTab` có công tắc bật/tắt) trên các HUD thuộc **Phase 1 (`P-01`)** và **Phase 2 (`P-02`)**:

1. **Hỗ trợ mọi ngôn ngữ & song ngữ chéo (`CAP-001`):**
   - 12 ngôn ngữ vanilla (`en, es, de, fr, pt, ru, ja, zh, ko, it, tr, hu`), `default` (chuẩn SMAPI), và mọi **Custom Language** (`Data/AdditionalLanguages`).
   - Chọn nguồn theo `SourceId` cụ thể (`vanilla:default`, `vanilla:en`..`vanilla:hu`, `pack:<UniqueID>[:<Lang>]`) để hỗ trợ cả chiều *Custom Chính ↔ Vanilla Phụ*, *Vanilla Chính ↔ Custom Phụ*, *Custom A ↔ Custom B*, và *`en` gốc ↔ `en` mod*.
   - Nạp dữ liệu theo mô hình **Hybrid 3 tầng**: `RawContentProvider` (`.xnb` cô lập) + `CpPackScanner` (JSONC Content Patcher pack + `i18n`) + `ItemOwnerTracker` (clean-room `AssetRequestedEventArgs.Edit` -> `i18n` của mod chủ) + `ExternalSourceRegistry` (`LanguageSources`/`Names` API).
2. **Phân giải toàn diện Item 1.6 (`CAP-002`):**
   - Toàn bộ 13 tiền tố `(O),(BC),(B),(FL),(F),(H),(M),(P),(S),(T),(TR),(WP),(W)`, fix `Wallpaper`/`Flooring` (`RawData = null`), đồ ngâm/ủ/sấy/hun khói (`Flavored` + `Lexicon.makePlural`), công cụ nâng cấp, và Trinkets động (`frog_variant_0..7`, `PerfectIceRod`, `MagicQuiver`).
3. **Engine Font 3 định dạng (`CAP-003`):**
   - Hỗ trợ **`.xnb` (`SpriteFont`)**, **`.fnt` + `.png` (`BmFont`)**, và **`.ttf` / `.otf` (`FontStashSharp` + `StbTrueTypeSharp`)**.
   - Giữ Fixed Role Fonts, chuẩn hóa NFC, bất biến `SecondaryFirst`, tùy chọn cỡ chữ phụ (`smallFont`/`dialogueFont`), và **không IL-transpile `drawHoverText`** để chung sống mượt với `ModNameTooltip`.
4. **Phạm vi HUD trong Phase 1 + Phase 2 (`CAP-004`..`CAP-007`):**
   - **Phase 1 (Pipeline A):** `IClickableMenu.drawToolTip` + `extraItemToShowIndex` (Inventory, Equipment, Toolbar, ItemGrabMenu, CraftingPage, ShopMenu + Trader đổi đồ, Collections Tab 4 Cooking, JunimoNoteMenu túi đồ/thưởng, ProfileMenu Gift Log, ForgeMenu, TailoringMenu, DyeMenu, StardewUI).
   - **Phase 2 (Pipeline B + C + Optional):**
     - Pipeline B: `CollectionsPage` Tabs 0–3, `JunimoNoteMenu` nguyên liệu Bundle (giữ `???`), `MuseumMenu`, `StorageContainer`, `QuestContainerMenu`, `GeodeMenu`.
     - Pipeline C: `CraftingRecipe.drawRecipeDescription` nguyên liệu, `CarpenterMenu` nguyên liệu xây dựng, `HUDMessage.ForItemGrab` thông báo nhặt đồ.
     - Optional & Compat: `PowersTab` (công tắc GMCM), `CJBok.ItemSpawner` tìm kiếm không dấu, `leclair.bettercrafting` soft compat, `IBilingualItemsApi`, GMCM, lệnh `bilingual_audit`.

## 2. Ranh giới loại trừ tuyệt đối (Anti-Scope-Creep)

Tuyệt đối **KHÔNG** triển khai trong Phase 1 + Phase 2:
- Hội thoại NPC (`DialogueBox`), câu hỏi, sự kiện (`Event`), lễ hội (`Festival`), áp phích phim.
- Thân thư (`LetterViewerMenu`), Mật thư/Mảnh nhật ký (`SecretNotes`/`JournalScraps`), Thành tựu (`CollectionsPage` Tab 5), Kỹ năng & Nghề nghiệp (`SkillsPage`, `LevelUpMenu`), tên NPC/Quái vật.
- Toàn bộ HUD thuộc **Phase 3** (`Billboard`, `QuestLog`, `SpecialOrdersBoard`, `LibraryMuseum.checkAction` plaque, `PondQueryMenu`, `ShippingMenu`, `ItemListMenu`, `MasteryTrackerMenu`).
