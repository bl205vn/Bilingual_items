# Safety Locks — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`

1. **LOCK-01 (Locale Isolation):** Tuyệt đối không thay đổi `LocalizedContentManager.CurrentLanguageCode` hoặc làm ô nhiễm `LocalizedContentManager.localizedAssetNames`.
2. **LOCK-02 (Save & State Immutability):** Không sửa thuộc tính gốc `Item.Name`, `Item.DisplayName`, `CraftingRecipe.DisplayName`, hay dữ liệu lưu vào save game; chỉ can thiệp lúc render UI.
3. **LOCK-03 (Spoiler Protection):** Giữ nguyên trạng thái ẩn `"???"` đối với mục chưa mở khóa ở `CollectionsPage`, `JunimoNoteMenu` (`!canReadJunimoText`), và `PowersTab`.
4. **LOCK-04 (No Network / Offline Purity):** Mod runtime thực hiện 0 lời gọi mạng.
5. **LOCK-05 (Path Traversal Guard):** Mọi đường dẫn asset đọc từ `LanguageSources` hoặc Content Patcher pack phải được chuẩn hóa và kiểm tra nằm gọn trong `ContentRoot` (từ chối `..`).
6. **LOCK-06 (No `drawHoverText` IL Transpiler):** Không dùng Harmony Transpiler lên `IClickableMenu.drawHoverText` để bảo toàn cộng sinh với `ModNameTooltip`.
7. **LOCK-07 (Secrets & Read-Only Refs):** Không log hoặc commit `StardewValleyMCP` `SharedSecretBase64`; không sửa tệp nào trong `Stardew_decompilers/` hay `doc/`.
