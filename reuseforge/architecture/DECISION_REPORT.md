# Architecture Decision Report — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`
- **Stage:** `ARCHITECTURE_PROPOSED` (Pending Gate B Approval)
- **Date:** `2026-11-26`

## 1. Các phương án kiến trúc đã cân nhắc & Lựa chọn

| Chủ đề | Phương án đã chọn | Phương án bị loại & Lý do |
| :--- | :--- | :--- |
| **Hook Tooltip chính** | `Prefix/Postfix/Finalizer` trên `IClickableMenu.drawToolTip` + `drawHoverText` (`extraItemToShowIndex`) + `BilingualRenderScope` | **Loại IL Transpiler trên `drawHoverText`** (`ModNameTooltip` pattern): vì xung đột IL với chính `ModNameTooltip` và không tái dùng được cho `CraftingRecipe` / `CarpenterMenu` / `HUDMessage`. |
| **Font TrueType (`.ttf`)** | Core `FontStashSharp` + `StbTrueTypeSharp` + `IFontStashRenderer2` adapter vẽ qua `SpriteBatch` của Stardew | **Loại `FontStashSharp.MonoGame`**: kéo theo gói NuGet `MonoGame.Framework` khác phiên bản với `MonoGame.Framework.dll 3.8.0.1641` của Stardew Valley. |
| **Font BMFont (`.fnt`)** | Tự đọc XML & text `.fnt` trực tiếp từ đĩa + tự suy `.png` cho `<page file="Thai_0"/>` không đuôi | **Loại gọi `Game1.content.Load<XmlSource>` trực tiếp** (`CustomBitmapFont.cs` cũ): thất bại khi pack ngôn ngữ phụ đang không active. |
| **Truy vết nguồn Mod Item** | Clean-room `EXTRACT_CONCEPT` dùng `AssetRequestedEventArgs.Edit` + `ModRegistry` công khai | **Loại chép code `ModNameTooltip` (`TraceContext.cs`)**: dính bản quyền **MPL-2.0** và dùng `Krafs.Publicizer` ép vào internal SMAPI. |
| **Nạp dữ liệu ngôn ngữ phụ** | Hybrid 3 tầng + `SourceId` tường minh (`vanilla:*`, `pack:*`) + JSONC scanner | **Loại chỉ hỗ trợ pack khai báo sẵn** (không tự nhận pack cộng đồng) và **loại hoán đổi `CurrentLanguageCode` lúc startup** (dễ làm hỏng cache game/mod khác). |

## 2. Tuân thủ Bản quyền & Provenance (License Compliance)

| Thành phần | Nguồn | License | Hình thức sử dụng |
| :--- | :--- | :--- | :--- |
| Core Modules (`ItemNameResolver`, `BilingualRunPlanner`, `SearchMatcher`, v.v.) | `doc/UntranslatedStardew` v1.3.0 | Dự án của bạn (tái cấu trúc sạch) | `FORK_AND_MODIFY` |
| `FontStashSharp` + `StbTrueTypeSharp` | NuGet (`netstandard2.0`) | `Zlib` + `Public Domain / MIT` | `WRAP` (tương thích MIT/SMAPI) |
| `BmFont.dll` | Game directory (`Private=false`) | Assembly đi kèm game (không đóng gói lại vào ZIP) | `WRAP` (`Private=false`) |
| `IGenericModConfigMenuApi` | GMCM upstream | `MIT` | `WRAP` |
| `ModNameTooltip` (`TraceContext`, `Patch_BetterCrafting`) | `doc/ModNameTooltip-main` | `MPL-2.0` | **`EXTRACT_CONCEPT` sạch — không chép dòng code nào** |
| `ModNameTooltip` (`Patch_HoverText`) | `doc/ModNameTooltip-main` | `MPL-2.0` | **`REJECT`** |

## 3. Rủi ro kỹ thuật & Biện pháp giảm thiểu

1. **Rủi ro pack Custom Language dùng token động phức tạp trong `content.json`:** *Giảm thiểu:* JSONC scanner đọc các pattern phổ biến (`EditData`/`Load` + `{{i18n:...}}`) và luôn có tầng dự phòng `Mods/GiaHung.BilingualItems/LanguageSources` + `Names` API.
2. **Rủi ro tràn khung ở các vùng hẹp (`CraftingRecipe` ingredients, `HUDMessage`):** *Giảm thiểu:* Chuẩn hóa helper đo & cắt `...` theo độ rộng thực tế của `IBilingualFontHandle` trước khi vẽ, kèm công tắc tắt riêng từng nhóm HUD trong GMCM.
3. **Rủi ro cập nhật game / mod thứ ba (`CJBok.ItemSpawner`, `BetterCrafting`):** *Giảm thiểu:* `PatchSignatureValidator` kiểm tra chữ ký bằng reflection lúc khởi động và vô hiệu hóa từng patch lỗi mà không làm sập game.

## 4. Điều kiện chuyển Gate B
- Không còn hạng mục `RUN_SPIKE`, `LICENSE_REVIEW_REQUIRED`, `INSUFFICIENT_EVIDENCE` hay `CONFLICTING` nào chưa được xử lý hoặc loại trừ.
- Sẵn sàng xin phê duyệt **Gate B** để chuyển sang **`reuseforge-project-planner`** (tạo đặc tả chi tiết từng task, `TASK_DAG.json`, `FILE_OWNERSHIP.json`, `TEST_PLAN.json`) cho ngày mai bắt tay vào code.
