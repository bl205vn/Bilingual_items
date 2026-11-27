# Acceptance Criteria & Traceability Matrix — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`
- **Scope:** Phase 1 (`P-01`) + Phase 2 (`P-02`)

| Capability | Requirements | Acceptance Test ID | Tiêu chí đạt (Measurable Pass Criteria) | Task |
| :--- | :--- | :--- | :--- | :--- |
| `CAP-001` | `REQ-F-001..003`, `REQ-NF-003`, `REQ-DS-002..003` | `AT-001-1..4` | Liệt kê đủ `vanilla:default`, 12 locale gốc, `pack:Kou.ViethoaSV`, `pack:ELL.StardewValleyTHAI`; nạp chéo Custom↔Vanilla & Custom↔Custom; `ItemOwnerTracker` nối được mod item sang `i18n` chủ; chặn `..` traversal | `T-002`, `T-012` |
| `CAP-002` | `REQ-F-004..005`, `REQ-NF-005`, `REQ-V-001` | `AT-002-1..3` | Giải đúng 13 tiền tố item + `Wallpaper`/`Flooring` + 11 loại `Flavored` (`Lexicon.makePlural`) + `Tools` + `Trinkets` (8 màu ếch, IceRod, Quiver) không đụng cache; tự ẩn khi trùng tên | `T-004`, `T-012` |
| `CAP-003` | `REQ-F-006`, `REQ-NF-001`, `REQ-OP-002`, `REQ-V-002`, `REQ-DS-001` | `AT-003-1..3` | Load & measure thật `.xnb` (`Viethoa`), `.fnt+.png` (`THAI`), `.ttf` (`FontStashSharp`); giữ Fixed Role Binding khi `SecondaryFirst=true`; passthrough 100% ngoài scope; không IL-transpile `drawHoverText` | `T-003`, `T-012` |
| `CAP-004` | `REQ-F-007`, `REQ-NF-004` | `AT-004-1` | Tất cả menu Pipeline A + `ShopMenu` barter `extraItemToShowIndex` hiển thị tiêu đề 2 dòng song ngữ, giữ ` xN`/`(Recipe)`, không tràn khung 720p/1080p | `T-005`, `T-012` |
| `CAP-005` | `REQ-F-008` | `AT-005-1..2` | `CollectionsPage` Tabs 0–3 hiện tên song ngữ và giữ nguyên `"???"`, Tabs 5–7 không bị chạm; `JunimoNoteMenu` giữ `"???"` khi chưa đọc chữ Junimo; `MuseumMenu`, bảng kệ `LibraryMuseum.checkAction` (`- Primary - Secondary -`), `StorageContainer`, `QuestContainerMenu`, `GeodeMenu` hiện gọn đúng bố cục | `T-007`, `T-008`, `T-011`, `T-012` |
| `CAP-006` | `REQ-F-009`, `REQ-V-004` | `AT-006-1..3` | `CraftingRecipe` nguyên liệu gọn không tràn box; `CarpenterMenu` 2 dòng vừa hàng `68px`; `HUDMessage.ForItemGrab` hiện thông báo nhặt đồ song ngữ gọn | `T-009`, `T-011`, `T-012` |
| `CAP-007` | `REQ-F-010` | `AT-007-1..2` | `PowersTab` bật/tắt được qua GMCM, hiện tên song ngữ khi mở khóa và giữ `"???"` khi chưa mở; `QuestLog` chỉ gắn tên phụ ở dòng mục tiêu (`_objectiveText`), giữ nguyên tiêu đề & nội dung hội thoại nhiệm vụ | `T-010`, `T-011`, `T-012` |
| `CAP-008` | `REQ-F-011` | `AT-008-1..2` | `SearchMatcher` chuẩn hóa `FormD` + `đ`/`Đ`->`d`/`D`; `CJBok.ItemSpawner` lọc được cả tiếng Việt không dấu lẫn tên phụ; `BetterCrafting` compat không lỗi khi thiếu mod | `T-010`, `T-011`, `T-012` |
| `CAP-009` | `REQ-F-012`, `REQ-OP-003` | `AT-009-1..2` | Đổi cấu hình GMCM cập nhật ngay không cần restart; `bilingual_audit` in thống kê chuẩn; Release ZIP sạch không chứa test/doc/tools | `T-006`, `T-011`, `T-012` |
| `CAP-010` | `REQ-NF-002`, `REQ-OP-001`, `REQ-V-003` | `AT-010-1..2` | Test reflection pass 100% đối chiếu `Stardew Valley.dll 1.6.15.24356`; giả lập sai signature chỉ tắt patch lỗi, không crash game | `T-005`, `T-006`, `T-011`, `T-012` |
