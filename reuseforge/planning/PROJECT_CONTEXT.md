# Project Context — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`
- **Workspace Root:** `e:\Sao lưu\Bilingual_items`
- **Target Game & Host:** Stardew Valley `1.6.15.24356` (`.NET 6.0`, `SMAPI 4.5.2`, `MonoGame.Framework 3.8.0.1641`, `BmFont.dll 1.0.0.0`)

---

## 1. Môi trường thực tế trên máy phát triển

| Thành phần | Đường dẫn / Giá trị đã kiểm chứng |
| :--- | :--- |
| **.NET SDKs** | `6.0.428`, `8.0.428`, `10.0.401` |
| **Stardew Valley + SMAPI (Live Test GamePath chính thức)** | `E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15` (`Stardew Valley.dll 1.6.15.24356`, `StardewModdingAPI.dll 4.5.2`, `BmFont.dll`, `CPExtBmFont.dll`; `Mods\StardewValleyMCP`, `ContentPatcher`, `Stardew Valley Viethoa`, `CJBItemSpawner`, `GenericModConfigMenu` đã cài sẵn) |
| **Thư mục Steam gốc (nguồn tham khảo thêm asset/pack)** | `E:\SteamLibrary\steamapps\common\Stardew Valley` (chứa `ELL.StardewValleyTHAI` v2.5.3 với `Thai.fnt` + `ThaiFontAdjuster`) |
| **Gói Việt hóa thực tế** | `E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Mods\Stardew Valley Viethoa` (`Kou.ViethoaSV` v1.6.1, JSONC `content.json`, `_vi.xnb`, `i18n/vi.json`) |
| **Gói Tiếng Thái thực tế** | `E:\SteamLibrary\steamapps\common\Stardew Valley\Mods\Stardew Valley - THAI` (`ELL.StardewValleyTHAI` v2.5.3, JSONC `content.json`, XML `Thai.fnt` với `<page file="Thai_0"/>`) + `ThaiFontAdjuster` |
| **Mod hỗ trợ & test chung** | `ContentPatcher`, `GenericModConfigMenu`, `CJBItemSpawner`, `CJBCheatsMenu`, `EnchantmentInfo` |
| **StardewValley-MCP (workspace-only)** | `.tools\StardewValley-MCP` + `.agents\plugins\stardew-valley-mcp\` (`Mods\StardewValleyMCP` đã deploy sang `Stardew Valley phiên bản - 1.6.15`) |
| **ChatGPT Codex CLI** | `codex-cli 0.166.0` (dùng làm adversarial code reviewer cho các task lõi Phase 1 trong hạn mức 23% tuần, và tùy chọn worker song song Phase 2 sau khi reset tuần) |

## 2. Tài liệu & Mã nguồn tham khảo (Read-Only Reference)

| Thư mục | Vai trò trong dự án |
| :--- | :--- |
| `doc/source_code/UntranslatedStardew` | Bản cũ v1.3.0 — nguồn `FORK_AND_MODIFY` cho resolver, run planner, search matcher, startup validator |
| `doc/source_code/ModNameTooltip-main` | Bản v1.5.1 (**MPL-2.0**) — chỉ dùng làm mẫu `EXTRACT_CONCEPT` sạch (không chép code) và đối tượng test sống chung |
| `doc/source_code/UntranslatedItems-neoforge-26.2-1.22` | Cảm hứng triết lý phạm vi tinh gọn chỉ dành cho Item |
| `Stardew_decompilers` + `graphify-out/graph.json` | Mã decompile Stardew 1.6.15 (`948` `.cs` files, `17,090` nodes) — **chỉ đọc** |
