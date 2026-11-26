# Provenance & License Policy — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`

| Thành phần | Nguồn gốc | Giấy phép | Quy tắc bắt buộc |
| :--- | :--- | :--- | :--- |
| Mã nguồn mới `Bilingual_items` | Dự án chính | `MIT` | Giữ header sạch, rõ nguồn gốc trong `THIRD_PARTY_NOTICES.md` nếu cần |
| Thành phần port từ `UntranslatedStardew` v1.3.0 | `doc/source_code/UntranslatedStardew` | Tài sản nội bộ của người dùng | `FORK_AND_MODIFY` — tái cấu trúc chuẩn SOLID, bỏ toàn bộ module ngoài phạm vi Phase 1+2 |
| `FontStashSharp` + `StbTrueTypeSharp` | NuGet (`netstandard2.0`) | `Zlib` + `Public Domain / MIT` | Không dùng `FontStashSharp.MonoGame`; đính kèm thông báo license Zlib/MIT nếu phân phối DLL |
| `BmFont.dll` | Game directory (`Private=false`) | Assembly gốc của game | Không copy vào Release ZIP (`Private="false"`) |
| `IGenericModConfigMenuApi` | `spacechase0/GenericModConfigMenu` | `MIT` | Giữ nguyên comment/interface chuẩn SMAPI |
| `ModNameTooltip` (`TraceContext`, `Patch_BetterCrafting`) | `doc/source_code/ModNameTooltip-main` | **`MPL-2.0`** | **CẤM COPY CODE.** Chỉ áp dụng `EXTRACT_CONCEPT` tự viết lại sạch 100% bằng API SMAPI công khai (không `Krafs.Publicizer`) |
