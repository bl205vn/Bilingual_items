# Risk Register — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`

| ID | Rủi ro | Mức độ | Xác suất | Biện pháp giảm thiểu |
| :--- | :--- | :--- | :--- | :--- |
| `RSK-01` | Pack Custom Language dùng token `{{...}}` động phức tạp trong `content.json` mà JSONC scanner không đánh giá tĩnh hết | Medium | Medium | Kết hợp `IContentPatcherAPI` nếu đang active + tầng dự phòng `LanguageSources`/`Names` + log cảnh báo 1 lần rõ nguồn thiếu |
| `RSK-02` | `FontStashSharp` gây phình VRAM nếu tạo nhiều `FontSystem` hoặc quên `Dispose` | Medium | Low | Cache theo `(SourceId, Role, Size)`, giới hạn atlas size và `Dispose()` dứt khoát ở `LocaleChanged`/`AssetsInvalidated`/`Unload` |
| `RSK-03` | Xung đột phiên bản `MonoGame.Framework` nếu kéo nhầm `FontStashSharp.MonoGame` | High | Low (Đã khóa) | Khóa cứng chỉ dùng core `FontStashSharp` + `StbTrueTypeSharp` qua `StardewFontStashRenderer : IFontStashRenderer2` |
| `RSK-04` | Vỡ khung hoặc chồng chữ ở `CraftingRecipe.drawRecipeDescription` (36px/hàng) hoặc `HUDMessage` | Medium | Medium | Áp dụng compact `Chính (Phụ)` + đo bề rộng cắt `...` + công tắc GMCM tắt riêng từng nhóm HUD |
| `RSK-05` | Bản cập nhật game hoặc mod (`CJBok.ItemSpawner`, `BetterCrafting`) làm đổi chữ ký reflection | Medium | Low | `PatchSignatureValidator` kiểm tra lúc khởi động; chỉ tắt patch lỗi, không sập game |
| `RSK-06` | Nhiễm bản quyền MPL-2.0 từ `doc/source_code/ModNameTooltip-main` | High | Low (Đã khóa) | Chính sách zero-copy clean-room (`PROVENANCE_POLICY.md`); chỉ dùng `EXTRACT_CONCEPT` |
