---
doc_type: tech-stack-and-decisions-log
project: Bilingual_items
status: GRILL_ME_IN_PROGRESS
date: 2026-11-26
target_game: Stardew Valley 1.6.15.24356
target_runtime: net6.0 / SMAPI 4.x / Lib.Harmony 2.4.3
game_path_detected: E:\SteamLibrary\steamapps\common\Stardew Valley
---

# Nhật ký Công nghệ, Công cụ & Quyết định Thiết kế (`Bilingual_items`)

> Tài liệu ghi chép tổng hợp cho **cả Người đọc và AI Agent**, lưu lại toàn bộ hệ sinh thái công nghệ, đánh giá công cụ (`xnb-js` vs `StardewXnbHack`, `ModNameTooltip`), cấu hình `StardewValley-MCP` cục bộ cho dự án, và các quyết định đã chốt trước/trong phiên `/grill-me`.

---

## 1. Các quyết định đã chốt từ người dùng

1. **Phạm vi thực thi trước mắt:** Làm **Phase 1 + Phase 2** (chưa bao gồm Phase 3), và hiện tại **chỉ lên kế hoạch** (không viết code vội), đi theo quy trình **ReuseForge 1.0** (`FRAMING -> Gate A -> Discovery/Audit -> Gate B -> Planner`) sau khi hoàn tất `/grill-me`.
2. **Song ngữ chéo mọi hướng (Cross-Language Support):**
   - Hỗ trợ cả **Custom Language làm chính** + ngôn ngữ vanilla (như `en`) làm phụ, lẫn **chiều ngược lại / hỗ trợ chéo**: `en` gốc của game, `en` do Custom Language/mod ghi đè, và các cặp giữa Custom Language với nhau.
3. **Hỗ trợ đầy đủ 3 định dạng Font:**
   - **`.xnb`** (`SpriteFont` chuẩn MonoGame / `Content/`).
   - **`.fnt` + `.png`** (AngelCode BMFont — game gốc ship sẵn `BmFont.dll` tại `E:\SteamLibrary\steamapps\common\Stardew Valley\BmFont.dll` và được Wiki `Modding:Custom_languages` chính thức hỗ trợ).
   - **`.ttf` / `.otf`** (TrueType — nạp động qua `FontStashSharp` / `StbTrueTypeSharp` không cần build XNB).
4. **Môi trường test thực tế phát hiện trên máy:**
   - Game + SMAPI: `E:\SteamLibrary\steamapps\common\Stardew Valley`
   - Các mod đang cài sẵn trong `Mods/`: `Stardew Valley Viethoa`, `Stardew Valley - THAI`, `ThaiFontAdjuster`, `ContentPatcher`, `GenericModConfigMenu`, `GMCMOptions`, `GMCMQuickSearch`, `CJBItemSpawner`, `CJBCheatsMenu`, `EnchantmentInfo`, `UntranslatedStardew`, `StardewValleyMCP` (vừa build & cài).

---

## 2. Stack Công nghệ, Thư viện & Kỹ năng AI cho `Bilingual_items`

### 2.1. Công nghệ & Thư viện Mod (C# / .NET 6.0)
- **SDK có sẵn trên máy:** `.NET SDK 6.0.428`, `8.0.428`, `10.0.401`.
- **Nền tảng SMAPI:** `Pathoschild.Stardew.ModBuildConfig 4.4.0`, `Pathoschild.Stardew.ModTranslationClassBuilder 2.2.1`, `Lib.Harmony 2.4.3`.
- **Hệ thống Font đa định dạng (`.xnb` + `.fnt` + `.ttf`):**
  - `.xnb`: Nạp qua `ContentManager` cô lập (từ `UntranslatedStardew`).
  - `.fnt` (BMFont): Tham chiếu `BmFont.dll` của game (giống `UntranslatedStardew.csproj`) hoặc tích hợp đọc thống nhất qua `FontStashSharp`.
  - `.ttf` / `.otf`: Dùng **`FontStashSharp`** (hệ sinh thái MonoGame/FNA, hỗ trợ cả TrueType và BMFont runtime atlas, đã được `Becks723/FontSettings` và các mod font 1.6 chứng minh tính ổn định).
- **Tích hợp mềm (không phụ thuộc cứng DLL):**
  - `IGenericModConfigMenuApi` (GMCM): Cấu hình ngôn ngữ chính/phụ, `SecondaryFirst`, bật/tắt từng nhóm HUD, chọn nguồn font.
  - `IContentPatcherAPI` (`Pathoschild.ContentPatcher`): Kiểm tra token/điều kiện hoặc phối hợp với pack CP.
  - `Pintail`: Tạo proxy API giao tiếp giữa các mod an toàn.

### 2.2. Công cụ Unpack XNB: Đánh giá `lybell-art/xnb-js` vs `Pathoschild/StardewXnbHack`

| Tiêu chí | `lybell-art/xnb-js` | `Pathoschild/StardewXnbHack` |
| :--- | :--- | :--- |
| **Môi trường** | Node.js / Trình duyệt (JavaScript) | Desktop CLI chạy trên `.NET` + `Stardew Valley.dll` |
| **Cách giải mã `.xnb`** | Tự cài đặt lại bộ đọc nhị phân XNA TypeReader bằng JS (port từ `xnbcli`) | Khởi động một phiên headless của chính `Stardew Valley.dll` để đọc asset |
| **Độ chuẩn trên Stardew 1.6 & `SpriteFont`** | Dễ hụt hoặc lệch khi cấu trúc 1.6 / `SpriteFont` thay đổi; đóng gói lại bị giới hạn (chỉ uncompressed / LZ4, không hỗ trợ nén LZX) | **Chuẩn xác 100%** vì dùng chính engine game đọc `.xnb` (kể cả `SpriteFont`, `BmFont`, maps `.tmx`, dữ liệu 1.6) |
| **Kết luận sử dụng** | Chỉ dùng phụ nếu cần xem nhanh hoặc đóng gói `.xnb` không nén trên JS/Web | **Khuyên dùng làm công cụ chính** để unpack `Content/` của Stardew 1.6 và các pack XNB làm fixture test |

### 2.3. Kinh nghiệm rút ra từ `doc/ModNameTooltip-main` (`mushymato.ModNameTooltip`)

Qua đọc trực tiếp mã nguồn tại `e:\Sao lưu\Bilingual_items\doc\ModNameTooltip-main`:
1. **`TraceContext.cs` + `ModEntry.cs` (Cực kỳ giá trị cho Item mod bên thứ 3!):**
   - Mod này Harmony-prefix `AssetRequestedEventArgs.Edit` (`Priority.First`) trên toàn bộ 13 asset item (`Data/Objects`, `Data/BigCraftables`, `Data/Furniture`, `Data/Weapons`, `Data/Boots`, `Data/hats`, `Data/Mannequins`, `Data/Pants`, `Data/Shirts`, `Data/Tools`, `Data/Trinkets`, tường/sàn, công thức `CraftingRecipes`/`CookingRecipes`) để ghi nhận chính xác **item ID nào do mod `UniqueID` nào thêm vào**!
   - *Ứng dụng cho `Bilingual_items`:* Khi người chơi có cài mod item (SVE, Ridgeside, v.v.), ta có thể biết ngay `UniqueID` chủ sở hữu của item đó -> tự động tra `i18n/{lang}.json` / `i18n/default.json` của mod chủ (hoặc pack dịch đi kèm) thay vì chỉ bó tay trước item mod!
2. **`Features/Patch_HoverText.cs`:**
   - Ví dụ mẫu về IL Transpiler trên `IClickableMenu.drawHoverText` (25 tham số), đặt `before = ["DaLion.Enchantments"]`, đo kích thước và vẽ chèn thêm dòng dưới tiêu đề mà không làm vỡ box tooltip. (Lưu ý: với `Bilingual_items`, cần cân nhắc giữa `Prefix`/`Postfix` vs `Transpiler` để dễ kết hợp `Fixed Role Fonts` nhiều ngôn ngữ và tương thích `ModNameTooltip` cùng lúc!).
3. **`Features/Patch_BetterCrafting.cs`:**
   - Mẫu soft-compatibility cực sạch cho mod `leclair.bettercrafting` (và `leclair.bcbuildings`) qua `AccessTools.DeclaredMethod` chuỗi tên lớp, không cần tham chiếu DLL lúc compile.

### 2.4. Các AI Skills hỗ trợ quy trình làm mod
- **`stardew-graphify`** + **`graphify`**: Tra cấu trúc, caller/callee của `Stardew Valley 1.6.15` trên `Stardew_decompilers/graphify-out/graph.json` (`17,090 nodes, 67,667 edges`).
- **`reuseforge-*`**: `orchestrator` -> `project-framer` (Gate A) -> `asset-scout` -> `candidate-auditor` -> `solution-architect` (Gate B) -> `project-planner`.
- **`solid`**: TDD + tách trách nhiệm sạch sẽ cho code C#.
- **`last30days`**: Tra nhanh thay đổi/bug mới nhất của cộng đồng SMAPI.

---

## 3. Cấu hình `luy-0/StardewValley-MCP` (Chỉ dùng trong dự án này)

Đã cài đặt hoàn chỉnh theo phạm vi **workspace-only** (không đụng vào cấu hình global `~/.gemini/config/mcp_config.json`):

- **Mã nguồn clone:** `e:\Sao lưu\Bilingual_items\.tools\StardewValley-MCP`
- **Kiểm thử gốc đã chạy đạt:**
  - `StardewValleyMcp.Protocol.Tests`: `12/12` passed
  - `StardewValleyMcp.Mod.Tests`: `409/409` passed
- **SMAPI Mod đã build & cài:** `E:\SteamLibrary\steamapps\common\Stardew Valley\Mods\StardewValleyMCP\` (`0 Warning, 0 Error`)
- **Python MCP Server (venv cục bộ dự án):** `e:\Sao lưu\Bilingual_items\.tools\StardewValley-MCP\mcp\.venv\Scripts\stardew-valley-mcp.exe` (`doctor_ok package=0.1.0a3 protocol=stardew_valley.mcp.v1`)
- **Antigravity Workspace Plugin:** `e:\Sao lưu\Bilingual_items\.agents\plugins\stardew-valley-mcp\`
  - `plugin.json` (đang đặt `"disabled": true` để tránh lỗi trước khi game tạo `config.json`)
  - `mcp_config.json` (chế độ mặc định chỉ đọc `args: ["serve"]`)
  - `skills/stardew-valley-mcp/SKILL.md`

### Các bước kích hoạt khi bạn mở game test lần đầu:
1. Mở **Stardew Valley** qua SMAPI và nạp một file save bất kỳ -> mod sẽ tự sinh file `E:\SteamLibrary\steamapps\common\Stardew Valley\Mods\StardewValleyMCP\config.json`.
2. Mở file `config.json` đó, chép `Host`, `Port` và `SharedSecretBase64` dán vào `e:\Sao lưu\Bilingual_items\.agents\plugins\stardew-valley-mcp\mcp_config.json`. *(Không commit hoặc dán `SharedSecretBase64` vào chat).*
3. Xóa dòng `"disabled": true` trong `e:\Sao lưu\Bilingual_items\.agents\plugins\stardew-valley-mcp\plugin.json` (hoặc bật lại trong Antigravity).

---

## 4. Kết quả chốt thiết kế sau phiên `/grill-me` (5/5 Nhánh đã khóa)

| Nhánh thiết kế | Quyết định đã chốt |
| :--- | :--- |
| **1. Nạp dữ liệu ngôn ngữ phụ & hỗ trợ chéo** | **Hybrid 3 tầng**: Tự động quét Content Patcher pack (`Data/AdditionalLanguages` + `content.json` + `i18n` + `.xnb`/`.fnt`/`.ttf`) + cơ chế `TraceContext` dò `i18n` của mod item + dự phòng `LanguageSources` / `Names` API |
| **2. Render Font (`.xnb` + `.fnt` + `.ttf`) & Tooltip** | **Scoped Font Interception nâng cấp**: Giữ Role-Scope an toàn (tránh IL Transpiler vào `drawHoverText` để chung sống mượt với `ModNameTooltip`), trừu tượng hóa 3 backend (`.xnb SpriteFont`, `.fnt BmFont`, `.ttf FontStashSharp`), hỗ trợ tùy chọn cỡ chữ dòng phụ (`smallFont` / `dialogueFont`) |
| **3. Định danh nguồn & Fallback chéo (`en` gốc vs `en` custom)** | Định danh bằng **`SourceId` cụ thể** (`vanilla:default`, `vanilla:en`, `pack:<UniqueID>`...) + chuỗi fallback rõ ràng: *Gói phụ đã chọn → `i18n` của mod item → `vanilla:default` (nếu bật)*, tự ẩn nếu trùng ngôn ngữ chính |
| **4. Ranh giới Phase 1 + Phase 2** | Bao gồm **`CJB Item Spawner`** tìm kiếm song ngữ (bỏ dấu) + **`PowersTab`** (Special Items & Powers, có công tắc GMCM, giữ `???`); **cắt bỏ hoàn toàn** `Achievements`, `Letters`, `SecretNotes`, `Dialogue`, `Skills`, `LevelUp` |
| **5. Bố cục HUD thích ứng** | **Tiêu đề Tooltip & `CarpenterMenu` (68px)**: xếp 2 dòng; **Chỗ hẹp** (`CraftingRecipe` nguyên liệu, `HUDMessage` nhặt đồ, `JunimoNoteMenu`, `MuseumMenu`, `GeodeMenu`): dạng gọn `Chính (Phụ)` tự đo/cắt nếu tràn + công tắc bật/tắt từng nhóm HUD trong GMCM |

---

```yaml
decisions_snapshot:
  status: GRILL_ME_COMPLETE_READY_FOR_REUSEFORGE_FRAMING
  scope_phase: "Phase 1 + Phase 2 (plan only first)"
  workflow: "ReuseForge 1.0 lifecycle (FRAMING -> Gate A -> Discovery/Audit -> Gate B -> Planner)"
  font_formats_required: ["xnb", "fnt", "ttf"]
  cross_language_required: true
  resolved_branches:
    secondary_data_resolution: "hybrid_3_tier (CP_pack_scanner + TraceContext_i18n + LanguageSources_API)"
    font_rendering_architecture: "upgraded_scoped_font_interception (no_drawHoverText_IL_transpiler, 3_backends_xnb_fnt_ttf, configurable_secondary_size)"
    source_identity_and_fallback: "explicit_SourceId (vanilla:*, pack:*) + SelectedPack -> ItemOwnerMod_i18n -> OptionalVanillaDefault + dedup_if_equal"
    phase1_2_inclusions: ["CjbItemSpawner_Search", "PowersTab_Optional_Toggle_With_SpoilerGuard"]
    phase1_2_exclusions: ["Achievements", "Letters", "SecretNotes", "Dialogue", "Skills", "LevelUp"]
    hud_layout_policy: "adaptive (2_line_tooltip_and_CarpenterMenu; compact_inline_Primary_Secondary_with_clamp_for_CraftingRecipe_HUDMessage_Junimo_Museum_Geode + per_group_GMCM_toggles)"
  mcp_scope: "workspace-only (.agents/plugins/stardew-valley-mcp)"
  xnb_tool_primary: "Pathoschild/StardewXnbHack"
  xnb_tool_secondary: "lybell-art/xnb-js"
  reference_mods:
    - "doc/UntranslatedStardew (v1.3.0)"
    - "doc/UntranslatedItems-neoforge-26.2-1.22"
    - "doc/ModNameTooltip-main"
```

## 2026-12-04 — Cỡ chữ theo thứ tự hiển thị

Commit `352bb6e` đưa ngôn ngữ phụ lên vị trí nổi bật khi bật `SecondaryFirst`. Ở bản `6421f3b`, renderer vẫn ép `Large` về `MatchPrimary` cho tên chính khi tên này đứng thứ hai. Trong lượt DebugHarness `20261204_085446`, hai ảnh bảng Pháp sư ở các mức đó và thứ tự đảo có cùng SHA-256.

| Giao diện | Quyết định |
| --- | --- |
| Tooltip và thông báo nhặt đồ | Tên đứng đầu dùng cỡ chuẩn của giao diện. Cả hai thứ tự dùng cùng quy tắc chọn cỡ cho tên thứ hai. |
| Nguyên liệu Robin và Pháp sư | Game vẽ bằng `dialogueFont`, khoảng cách giữa hai hàng là 68 px. Dành trước chỗ cho mức Lớn khi có thể, rồi căn giữa theo phần chữ thực vẽ ở mức đang chọn. |
| Ô yêu cầu đổi hàng | Bố cục xếp dòng đo lại hộp theo `smallFont` ở cỡ đã chọn. Ngôn ngữ có hậu tố sau tên vật phẩm vẫn giữ bố cục trong câu. |
| Popup cá, tổng kết bán hàng và phần thưởng Tinh thông | Đo cỡ thực trước khi chấp nhận bố cục. Cho phép ngắt dòng khi cần. Nếu tên song ngữ dài quá cả chiều cao sau khi ngắt, dùng cách vẽ gốc của game cho mục đó. |
| GMCM | Nhãn cỡ chữ mô tả tên đứng thứ hai. Nhãn tùy chọn giao diện được rút ngắn, danh sách giao diện nằm trong chú giải. Tên các ngôn ngữ tích hợp được dịch trong cả hai tệp i18n. |

Lượt `20261204_103752` trên Stardew Valley 1.6.15 dùng tiếng Việt và tiếng Anh gốc, ba cỡ chữ, hai thứ tự. Cả 90 lượt đều hoàn thành, gồm năm trang phần thưởng Tinh thông và hai vị trí cuộn của GMCM. SMAPI không ghi lỗi hoặc cảnh báo mới trong lượt thử. Telemetry không ghi nhận chữ vượt mép màn hình.

Ở ảnh nguyên liệu đầu tiên trong bảng Pháp sư, phần nét đỏ của `Stone` đứng đầu rộng 57 px ở cả ba mức. Tên `Đá` bên dưới rộng lần lượt 16, 26 và 30 px. Đảo lại, `Đá` đứng đầu rộng 26 px ở cả ba mức, còn `Stone` bên dưới rộng 45, 57 và 65 px. Các số đo là của bộ font Việt–Anh trong lượt thử này.

---

## 2026-12-16 — Tái cấu trúc kiến trúc 7 pha theo SOLID (`b1814be`..`e717d67`)

Sau khi hoàn thiện tính năng, toàn bộ mã nguồn sản phẩm đã được kiểm toán và tách lại qua 6 commit cấu trúc (`b1814be`, `535ea63`, `c2504fc`, `a4236fe`, `90f22d1`, `e717d67`) nhằm loại bỏ các file đa giao diện, gom helper đúng trách nhiệm và giữ nguyên 100% hành vi runtime:

- **Tổ chức lại tầng `Patches/` phẳng, mỗi màn hình/nhóm màn hình 1 file:**
  - Tách compat check `leclair.bettercrafting` về [Patches/BetterCraftingPatch.cs](../Patches/BetterCraftingPatch.cs) và đổi `CjbAndBetterCrafting` thành [Patches/CjbItemSpawnerPatch.cs](../Patches/CjbItemSpawnerPatch.cs).
  - Tách logic barter & ước lượng chiều cao box khỏi `TooltipPatch` sang [Patches/TooltipBarterHelper.cs](../Patches/TooltipBarterHelper.cs).
  - Tách `MuseumGeodeStoragePatch` thành [Patches/MuseumGeodeStoragePatch.cs](../Patches/MuseumGeodeStoragePatch.cs) (6 hooks), [Patches/MuseumPlaquePatch.cs](../Patches/MuseumPlaquePatch.cs) (2 hooks) và [Patches/SpriteTextPatch.cs](../Patches/SpriteTextPatch.cs) (1 dispatcher hook).
  - Tách `ItemHoverPatches` thành [Patches/ShopMenuPatch.cs](../Patches/ShopMenuPatch.cs), [Patches/FishingRodPatch.cs](../Patches/FishingRodPatch.cs), [Patches/MasteryTrackerMenuPatch.cs](../Patches/MasteryTrackerMenuPatch.cs) và [Patches/PondQueryMenuPatch.cs](../Patches/PondQueryMenuPatch.cs).
  - Tách `ItemLabelPatches` thành [Patches/ShippingAndItemListPatch.cs](../Patches/ShippingAndItemListPatch.cs), [Patches/LevelUpAndLetterRecipePatch.cs](../Patches/LevelUpAndLetterRecipePatch.cs) và [Patches/SpecialOrdersBoardPatch.cs](../Patches/SpecialOrdersBoardPatch.cs).
- **Tách helper thuật toán font một chiều trong `Core/Fonts/`:** Tách bộ xếp dòng True Ruby của Quest Log sang [Core/Fonts/QuestRubyTextLayout.cs](../Core/Fonts/QuestRubyTextLayout.cs), bộ giải va chạm ruby ngang sang [Core/Fonts/RubyOverhangLayout.cs](../Core/Fonts/RubyOverhangLayout.cs), và chuyển `DrawCompositionAt` về [Core/Fonts/SpriteTextInterceptContext.cs](../Core/Fonts/SpriteTextInterceptContext.cs).
- **Ràng buộc & bất biến bảo toàn:** Duy trì phụ thuộc một chiều `Patches -> Core`, giữ đủ `37` Harmony descriptors (`11` font/tooltip) trong [Patches/PatchSignatureValidator.cs](../Patches/PatchSignatureValidator.cs), pass `198/198` unit tests (`0` warning/error trên cả solution lẫn `DebugHarness`). Chi tiết luồng chạy và bảng tra file xem tại [ARCHITECTURE.md](../ARCHITECTURE.md).
