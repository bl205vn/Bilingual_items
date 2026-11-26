# Project Brief — `BILINGUAL-ITEMS-SDV` (`Bilingual_items`)

- **Protocol:** `reuseforge/1.0`
- **Project ID:** `BILINGUAL-ITEMS-SDV`
- **Workflow State:** `FRAMING` (Pending Gate A Approval)
- **Scope:** Phase 1 + Phase 2 (Specification & Planning only; implementation scheduled separately)
- **Domain Profile:** [`DOMAIN_PROFILE.json`](DOMAIN_PROFILE.json) (`RF-DOM-SDV-SMAPI-1.6`)

---

## 1. Problem Statement

`Bilingual_items` là phiên bản làm lại có kỷ luật từ `doc/UntranslatedStardew` (v1.3.0), lấy cảm hứng tinh gọn từ mod Minecraft `doc/UntranslatedItems-neoforge-26.2-1.22`.

Phiên bản tiền nhiệm `UntranslatedStardew` v1.3.0 đã giải quyết tốt các bài toán khó của Stardew Valley 1.6 (Fixed Role Fonts, 13 tiền tố item, đồ ngâm ủ/sấy/hun khói, Trinkets động, fix `Wallpaper`/`Flooring`), nhưng **bị phình phạm vi sang song ngữ toàn game** (22 file patch gồm hội thoại NPC, sự kiện, lễ hội, áp phích phim, thư từ, ghi chú bí ẩn, kỹ năng, nghề nghiệp). Hệ quả là mã nguồn cồng kềnh, khó bảo trì, đồng thời chưa hỗ trợ tự động song ngữ chéo cho mọi **Custom Language** (`Data/AdditionalLanguages`) và các gói font **`.fnt` (BMFont)** / **`.ttf` (TrueType)**.

## 2. Desired Outcome (Phase 1 + Phase 2)

Xây dựng bản mod SMAPI 4.x (`.NET 6.0`, Harmony) tinh gọn, tập trung dứt khoát vào **tên Item** trên các HUD thuộc **Phase 1 (Pipeline A)** và **Phase 2 (Pipeline B + Pipeline C thiết yếu)**:
1. Hỗ trợ **song ngữ chéo mọi hướng** giữa 12 ngôn ngữ gốc của Stardew Valley (`en, es, de, fr, pt, ru, ja, zh, ko, it, tr, hu`), `default`, và mọi **Custom Language** (`Data/AdditionalLanguages`) thông qua định danh `SourceId` tường minh và cơ chế nạp **Hybrid 3 tầng** (quét pack Content Patcher + `TraceContext` dò `i18n` của mod item + `LanguageSources`/`Names` API).
2. Hỗ trợ đồng thời **3 định dạng font** (`.xnb` SpriteFont, `.fnt`+`.png` BMFont, `.ttf`/`.otf` TrueType) bằng kiến trúc **Scoped Font Interception nâng cấp** (Role-Scope, chuẩn hóa Unicode NFC, không dùng IL Transpiler vào `IClickableMenu.drawHoverText` để chung sống mượt với `ModNameTooltip`, `FontSettings`, `ThaiFontAdjuster`, `StardewUI`).
3. Bố cục thích ứng theo từng HUD: Tooltip tiêu đề & `CarpenterMenu` (68px) xếp 2 dòng; vùng chật (`CraftingRecipe` nguyên liệu, `HUDMessage` nhặt đồ, `JunimoNoteMenu`, `MuseumMenu`, `GeodeMenu`) ghép gọn `Chính (Phụ)` có đo/cắt an toàn; tích hợp tìm kiếm không dấu `CJBok.ItemSpawner` và công tắc tùy chọn `PowersTab`.

## 3. Target Users & Stakeholders

- Người chơi dùng bản dịch cộng đồng (Việt hóa, Thái, Ukraina, Bồ Đào Nha EU...) muốn đối chiếu tên item tiếng Anh/ngôn ngữ khác khi tra wiki hoặc chơi co-op đa ngôn ngữ.
- Người chơi ngoại ngữ muốn học từ vựng qua tên vật phẩm (kể cả ghép cặp giữa 2 Custom Language hoặc giữa `en` gốc và `en` mod).
- Tác giả mod / gói dịch muốn đăng ký hoặc kế thừa bản dịch item sạch qua Content Patcher / API.

## 4. Inputs & Outputs

- **Inputs:**
  - Tài nguyên `.xnb` của Stardew Valley 1.6.15 (`Content/`).
  - Các gói `Data/AdditionalLanguages` & Content Patcher (`content.json`, `i18n/*.json`, `.xnb`, `.fnt`, `.ttf`).
  - Đối tượng runtime của game (`Item`, `CraftingRecipe`, `PowersData`, `HUDMessage`, menu UI) và đăng ký mở rộng (`LanguageSources`, `Names`, `IBilingualItemsApi`).
  - Cấu hình người dùng qua `config.json` / GMCM.
- **Outputs:**
  - Văn bản song ngữ được render trong phạm vi an toàn trên các HUD thuộc Phase 1 + Phase 2 (không thay đổi dữ liệu save hay thuộc tính gốc `Item.Name`/`Item.DisplayName`).
  - Giao diện cấu hình GMCM + lệnh console SMAPI `bilingual_audit`.
  - Public API `IBilingualItemsApi` cho các mod tìm kiếm/UI khác.

## 5. Explicit Non-Goals (Anti-Scope-Creep)

Để tránh lặp lại lỗi phình phạm vi của `UntranslatedStardew`, **cấm đưa vào Phase 1 + Phase 2**:
- Hội thoại NPC (`DialogueBox`), câu hỏi lựa chọn, sự kiện (`Event`), lễ hội (`Festival`), áp phích rạp phim (`MovieTheater`).
- Thân thư (`LetterViewerMenu`), nội dung Mật thư & Mảnh nhật ký (`SecretNotes` / `JournalScraps`), Thành tựu (`CollectionsPage` Tab 5).
- Tên kỹ năng & nghề nghiệp (`SkillsPage`, `LevelUpMenu` professions), tên NPC, tên Quái vật.
- Các HUD thuộc **Phase 3** (`Billboard` Help Wanted, `QuestLog`, `SpecialOrdersBoard`, `LibraryMuseum.checkAction` plaque, `PondQueryMenu`, `ShippingMenu`, `ItemListMenu`, `MasteryTrackerMenu`).

## 6. Assumptions

- `ASSUMPTION-01`: Đa số gói Custom Language cộng đồng tuân theo quy ước Content Patcher chuẩn (`Data/AdditionalLanguages`, `EditData`/`Load`, `i18n/*.json`); các gói dùng điều kiện động quá phức tạp có thể cần khai báo bổ sung qua `LanguageSources` / `Names`.
- `ASSUMPTION-02`: Thư viện rasterize TrueType/BMFont managed (như `FontStashSharp`) đóng gói được sạch trên SMAPI `net6.0` và tương thích runtime với `FontSettings` / `ThaiFontAdjuster` (sẽ xác minh chính thức ở bước Candidate Audit / Spike trước Gate B).
- `ASSUMPTION-03`: Mẫu theo dõi `AssetRequestedEventArgs.Edit` (`TraceContext` từ `ModNameTooltip`) hoạt động an toàn trên SMAPI 4.x mà không làm chậm quá mức lúc load game hoặc xung đột thứ tự edit của các mod khác (sẽ kiểm toán ở bước Candidate Audit).

## 7. Domain Profile Summary & Success Definition

- **Domain:** Software — SMAPI 4.x / `.NET 6.0` C# Mod trên Stardew Valley 1.6.15.24356 (MonoGame/FNA), chạy 100% offline, không phải hệ thống safety-critical.
- **Success Definition:**
  1. Bộ đặc tả Gate A -> Gate B -> Plan được phê duyệt đầy đủ trước khi code.
  2. Toàn bộ bài test offline (`xUnit` trên asset `.xnb` + `.fnt` + `.ttf` thật và chữ ký reflection Harmony) đạt 100%.
  3. Kiểm chứng trực quan trong game thật (qua SMAPI + `Stardew Valley Viethoa` + `Stardew Valley - THAI` + `CJBItemSpawner` + `ModNameTooltip`) trên toàn bộ HUD thuộc Phase 1 + Phase 2 mà không vỡ khung, không ô vuông ký tự và không làm lệch file save.
