# Adversarial Candidate Audit Report — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`
- **Stage:** `AUDIT_COMPLETE` (routed to `reuseforge-solution-architect`)
- **Date:** `2026-11-26`

## 1. Critical Disconfirming Findings (Phát hiện phản biện quan trọng)

1. **`ModNameTooltip` (`CAND-MNT-TRACE`, `CAND-MNT-BC`, `CAND-MNT-HOVERTEXT`) — Rủi ro bản quyền & coupling nội bộ SMAPI:**
   - **Bản quyền:** `doc/ModNameTooltip-main/LICENSE` là **MPL-2.0** (copyleft theo từng file), không phải MIT. Không được phép chép nguyên file mã nguồn của `ModNameTooltip` vào dự án MIT nếu không muốn gắn nghĩa vụ MPL-2.0.
   - **Coupling nội bộ:** `ModNameTooltip.csproj` dùng `Krafs.Publicizer` để mở khóa lớp internal `StardewModdingAPI.Framework.Content` (`AssetLoadOperation`). Điều này dễ gãy khi SMAPI cập nhật.
   - **Xung đột hook:** `Patch_HoverText.cs` dùng IL Transpiler sửa trực tiếp `IClickableMenu.drawHoverText` (`INCOMPATIBLE` với `REQ-DS-001`).
   - **Kết luận Audit:** **Chấp nhận `EXTRACT_CONCEPT` (thiết kế lại sạch)** cho ý tưởng trace `AssetRequestedEventArgs.Edit` và soft-compat `BetterCrafting`; **từ chối** IL Transpiler và **không sao chép mã nguồn**.

2. **`CustomBitmapFont.cs` trong `UntranslatedStardew` (`CAND-US-FONT`) — 2 lỗi thực tế khi nạp Custom Language `.fnt` không active:**
   - Lỗi 1: Gọi `Game1.content.Load<XmlSource>(asset)` nên **thất bại** nếu pack phụ không active trong `Game1.content` (ví dụ đang chơi tiếng Anh và muốn hiển thị tên phụ tiếng Thái).
   - Lỗi 2: Kiểm tra thực tế file `E:\SteamLibrary\steamapps\common\Stardew Valley\Mods\Stardew Valley - THAI\assets\Content\Fonts\Thai.fnt` cho thấy `<page id="0" file="Thai_0" />` **không có đuôi `.png`** trên XML, và chưa hỗ trợ `.fnt` dạng text AngelCode hay `.ttf`.
   - **Kết luận Audit:** Cần viết lại tầng nạp `.fnt` đọc trực tiếp từ thư mục mod trên đĩa (hỗ trợ cả XML + text `.fnt` + tự thử hậu tố `.png`) và ghép thêm backend `.ttf`.

3. **`FontStashSharp.MonoGame` (`CAND-FONTSTASH`) — Bẫy xung đột `MonoGame.Framework.dll`:**
   - Gói `FontStashSharp.MonoGame` kéo theo dependency NuGet `MonoGame.Framework`, có thể đụng độ với `MonoGame.Framework.dll 3.8.0.1641` mà Stardew Valley đóng gói sẵn.
   - **Giải pháp Audit:** Dùng gói lõi `FontStashSharp` + `StbTrueTypeSharp` (`Zlib` / `Public Domain` / `MIT`, target `netstandard2.0`) và tự viết lớp `IFontStashRenderer2` mỏng ~60 dòng vẽ thẳng qua `SpriteBatch` của Stardew!

4. **Real Custom Language Pack Formats (`Kou.ViethoaSV` v1.6.1 & `ELL.StardewValleyTHAI` v2.5.3):**
   - Cả hai `content.json` thực tế đều chứa comment `//` và dấu phẩy thừa (JSONC), bắt buộc CP-pack scanner phải bật `JsonCommentHandling.Skip` và `AllowTrailingCommas = true` của `System.Text.Json`.

## 2. Audit Verdict Matrix

| Candidate | Capability | Verdict | Evidence Status | Actionable Note |
| :--- | :--- | :--- | :--- | :--- |
| `CAND-US-LANG` | `CAP-001` | `PARTIALLY_VERIFIED` | `IMPLEMENTATION_VERIFIED` | Thêm CP JSONC pack scanner & `SourceId` |
| `CAND-MNT-TRACE` | `CAP-001` | `PARTIALLY_VERIFIED` | `IMPLEMENTATION_VERIFIED` | Chỉ dùng `EXTRACT_CONCEPT` (MPL-2.0 + Publicizer) |
| `CAND-CP-API` | `CAP-001` | `VERIFIED` | `SOURCE_VERIFIED` | MIT soft API |
| `CAND-LANGSWITCH` | `CAP-001` | `REJECTED` | `SOURCE_VERIFIED` | Không song ngữ, chỉ 12 ngôn ngữ gốc |
| `CAND-US-RESOLVER` | `CAP-002` | `VERIFIED` | `IMPLEMENTATION_VERIFIED` | Tái sử dụng lõi + tham số hóa `SourceId` |
| `CAND-US-FONT` | `CAP-003` | `PARTIALLY_VERIFIED` | `IMPLEMENTATION_VERIFIED` | Sửa `CustomBitmapFont` đọc đĩa + thêm `.ttf` |
| `CAND-FONTSTASH` | `CAP-003` | `VERIFIED` | `SOURCE_VERIFIED` | Dùng core `FontStashSharp` + `IFontStashRenderer2` |
| `CAND-BMFONT-GAME` | `CAP-003` | `VERIFIED` | `IMPLEMENTATION_VERIFIED` | `BmFont.dll` 1.0.0.0 (`Private=false`) |
| `CAND-US-TOOLTIP` | `CAP-004` | `VERIFIED` | `IMPLEMENTATION_VERIFIED` | Mở rộng thêm `extraItemToShowIndex` |
| `CAND-MNT-HOVERTEXT` | `CAP-004` | `INCOMPATIBLE` | `IMPLEMENTATION_VERIFIED` | IL Transpiler `drawHoverText` |
| `CAND-UTI-NEOFORGE` | `CAP-004` | `VERIFIED` | `IMPLEMENTATION_VERIFIED` | Chỉ lấy tư duy scope |
| `CAND-SDV-BILING` | `CAP-004` | `REJECTED` | `SOURCE_VERIFIED` | Static CP pairs |
| `CAND-DUALSUB` | `CAP-004` | `REJECTED` | `SOURCE_VERIFIED` | Full-game scope |
| `CAND-US-COLL` | `CAP-005` | `PARTIALLY_VERIFIED` | `IMPLEMENTATION_VERIFIED` | Cắt Tab 5 Achievements |
| `CAND-US-POWERS` | `CAP-007` | `VERIFIED` | `IMPLEMENTATION_VERIFIED` | Bọc công tắc GMCM |
| `CAND-US-SEARCH` | `CAP-008` | `VERIFIED` | `IMPLEMENTATION_VERIFIED` | Đổi tên API, giữ `FormD` + `đ` |
| `CAND-MNT-BC` | `CAP-008` | `PARTIALLY_VERIFIED` | `IMPLEMENTATION_VERIFIED` | Chỉ dùng `EXTRACT_CONCEPT` (MPL-2.0) |
| `CAND-GMCM-API` | `CAP-009` | `VERIFIED` | `SOURCE_VERIFIED` | MIT standard interface |
| `CAND-US-VALIDATOR` | `CAP-010` | `VERIFIED` | `IMPLEMENTATION_VERIFIED` | Cập nhật bảng signature Phase 1+2 |
