# Kế Hoạch Cải Tiến UI Song Ngữ & Nâng Cấp `DebugHarness` V2

> **Trạng thái:** Đã chốt thiết kế qua `/grill-me` (chờ lệnh triển khai code)  
> **Ngày ghi chép:** 2026-11-29  
> **Phạm vi:** `Bilingual_items` (hiển thị song ngữ) + `BilingualItems.DebugHarness` (mod phụ trợ kiểm thử thị giác)

---

## 1. Bối cảnh & 5 phát hiện từ kiểm thử thực tế

Từ kết quả chạy thử nghiệm 26 kịch bản trên Stardew Valley `1.6.15` (`run 20261129_180126`) và đối chiếu mã nguồn `Bilingual_items`, `Stardew_decompilers`, cùng `UntranslatedItems-neoforge-26.2-1.22`:

1. **Hậu tố số lượng `x5` bị dính sai dòng ở `ShopMenu` sell-hover:** Game gốc ([`ShopMenu.cs:L1736`](../../Stardew_decompilers/StardewValley.Menus/ShopMenu.cs)) tạo `hoverText = DisplayName + " x" + Stack`. Khi bật `SecondaryFirst = true`, [`Phase3_AdditionalItemSurfacesPatch.cs`](../../Patches/Phase3_AdditionalItemSurfacesPatch.cs) đưa `Parsnip` lên dòng 1 nhưng giữ `Củ cải vàng x5` ở dòng 2.
2. **Nhóm nguyên liệu ID âm trong Nấu ăn / Chế tạo chưa có song ngữ:** `CraftingRecipe.getNameFromIndex` ([`CraftingRecipe.cs:L595-617`](../../Stardew_decompilers/StardewValley/CraftingRecipe.cs)) ánh xạ 7 ID âm (`-1..-6`, `-777` — như `Trứng (Bất kỳ)`, `Sữa (Bất kỳ)`, `Cá (Bất kỳ)`) từ `Strings/StringsFromCSFiles:CraftingRecipe.cs.568..574`. [`PipelineC_CraftingRecipePatch.cs`](../../Patches/PipelineC_CraftingRecipePatch.cs) hiện chỉ gọi `ResolveById` nên bỏ qua toàn bộ 7 loại này.
3. **Bong bóng câu cá (`FishingRod.draw`) bị dòng 2 chạm viền gỗ khung ảnh cá:** Khoảng trống phía trên khung gỗ của sprite gốc `Rectangle(31, 1870, 73, 49)` chỉ rộng ~`268px`, cao ~`56px`, trong khi chữ 2 dòng `1.0x` cao ~`68px`.
4. **Cách đổi vai trò khi bật `SecondaryFirst` chưa đồng bộ với mô hình `UntranslatedItems`:**
   - Trong `UntranslatedItems` ([`Config.java`](../source_code/UntranslatedItems-neoforge-26.2-1.22/research/vineflower/bre2el/uti/config/Config.java) & [`ItemTooltipEventHandler.java`](../source_code/UntranslatedItems-neoforge-26.2-1.22/research/vineflower/bre2el/uti/handler/ItemTooltipEventHandler.java)), tùy chọn `replaceItemNames` thực chất biến ngôn ngữ phụ thành **ngôn ngữ chính** và đẩy ngôn ngữ game thành **ngôn ngữ phụ**.
   - Trong `Bilingual_items` hiện tại, `SecondaryFirst` chỉ mới đổi dòng 1/dòng 2 ở một số tooltip, còn các chỗ 1 dòng trong ngoặc (`Gỗ (Wood)`, `Liềm Iridium (Iridium Scythe)`, `Bể nuôi Cá Tầm (Sturgeon)`) vẫn giữ nguyên ngôn ngữ game làm chính, và cỡ chữ phụ cũng chưa đổi vai tương xứng.
5. **3 ảnh đen trong `DebugHarness` V1 & các bề mặt còn thiếu:**
   - `10_museum_menu_ui.png` bị xám/đen vì `MuseumMenu` khởi tạo với `fadeTimer = 800; fadeIntoBlack = true` ([`MuseumMenu.cs:L46-47`](../../Stardew_decompilers/StardewValley.Menus/MuseumMenu.cs)), chụp ở frame thứ 4 chưa hết fade.
   - `16_fishing_rod_popup_ui.png` đen vì `FishingRod.draw` vẽ ở world layer (`composited`), không vẽ lên `uiScreen`.
   - `19_compat_status_ui.png` đen vì kịch bản chỉ kiểm tra `IsLoaded(...)` mà chưa mở giao diện thật của `CJB Item Spawner`.
   - Ngoài ra cần tạm mở khóa toàn bộ công thức Nấu ăn / Chế tạo / Bộ sưu tập / Powers khi test, và bổ sung máy may (`TailoringMenu`), bồn nhuộm cầu vồng (`DyeMenu`), lò rèn (`ForgeMenu`), bảng nhiệm vụ (`SpecialOrdersBoard`), shop Catalogue (`_isStorageShop`).

---

## 2. Các quyết định thiết kế đã chốt

### Quyết định 1 — Đổi vai trò Chính / Phụ đồng bộ toàn diện khi bật `SecondaryFirst`
* **Quy tắc chung trên toàn bộ mod:**
  * Khi `SecondaryFirst == false` (mặc định):
    * **Vai trò Chính:** Ngôn ngữ game (`Primary`) — đứng dòng 1 / cỡ chữ chính / đứng ngoài ngoặc kiểu `"Gỗ (Wood)"` / mang hậu tố `"Củ cải vàng x5"`.
    * **Vai trò Phụ:** Ngôn ngữ phụ (`Secondary`) — đứng dòng 2 / cỡ chữ phụ / đứng trong ngoặc đơn.
  * Khi `SecondaryFirst == true`:
    * **Vai trò Chính:** Ngôn ngữ phụ — đứng dòng 1 / cỡ chữ chính / đứng ngoài ngoặc kiểu `"Wood (Gỗ)"` / mang hậu tố `"Parsnip x5"`.
    * **Vai trò Phụ:** Ngôn ngữ game — đứng dòng 2 / cỡ chữ phụ / đứng trong ngoặc đơn.
* **Ràng buộc kỹ thuật sống còn về Font Backend:**
  * Neo `FontRole.Primary` (font của ngôn ngữ game) và `FontRole.Secondary` (font của ngôn ngữ phụ — `XNB` / `BmFont` / `TrueType`) vẫn **giữ nguyên theo từng ngôn ngữ** để không bao giờ vỡ dấu tiếng Việt hoặc thiếu glyph CJK.
  * Thay vào đó, khi `SecondaryFirst == true`, lớp trình bày sẽ đảo: (1) **thứ tự vị trí**, (2) **ngoặc đơn `A (B)`**, (3) **hậu tố `xN`**, và (4) **mức ưu tiên scale / cỡ chữ** (phần đang đóng vai trò Chính dùng scale lớn hơn/chuẩn, phần đóng vai trò Phụ dùng scale phụ theo `SecondaryFontSize`).
* **Các file `Bilingual_items` dự kiến cập nhật:**
  * `Core/Fonts/BilingualFontRenderer.cs` & `BilingualRunPlanner.cs` (hỗ trợ đảo vai trò scale/cỡ chữ theo `DisplayOrder` / `SecondaryFirst` mà vẫn giữ đúng font handle từng ngôn ngữ).
  * `Patches/PipelineA_TooltipPatch.cs`
  * `Patches/PipelineB_CollectionsPatch.cs`, `PipelineB_JunimoNotePatch.cs`, `PipelineB_MuseumGeodeStoragePatch.cs`
  * `Patches/PipelineC_CraftingRecipePatch.cs`, `PipelineC_CarpenterMenuPatch.cs`, `PipelineC_HudMessagePatch.cs`
  * `Patches/Optional_PowersTabPatch.cs`, `Optional_QuestLogObjectivePatch.cs`
  * `Patches/Phase3_AdditionalItemSurfacesPatch.cs` (`BuildShopSellHoverComposition`, `BuildFishPopupComposition`, `BuildMasteryRewardTitleComposition`, `BuildPondTitleComposition`, `BuildPondStatusComposition`).

---

### Quyết định 2 — Song ngữ cho 7 nguyên liệu nhóm có ID âm (`-1..-6`, `-777`)
* **Danh sách đầy đủ từ `CraftingRecipe.cs:L597-617`:**
  * `-1` → `Strings/StringsFromCSFiles:CraftingRecipe.cs.568` (Rau củ / Vegetable)
  * `-2` → `Strings/StringsFromCSFiles:CraftingRecipe.cs.569` (Khoáng sản / Mineral)
  * `-3` → `Strings/StringsFromCSFiles:CraftingRecipe.cs.570` (Vật phẩm tìm nhặt / Forage)
  * `-4` → `Strings/StringsFromCSFiles:CraftingRecipe.cs.571` (`Cá (Bất kỳ)` / `Fish (Any)`)
  * `-5` → `Strings/StringsFromCSFiles:CraftingRecipe.cs.572` (`Trứng (Bất kỳ)` / `Egg (Any)`)
  * `-6` → `Strings/StringsFromCSFiles:CraftingRecipe.cs.573` (`Sữa (Bất kỳ)` / `Milk (Any)`)
  * `-777` → `Strings/StringsFromCSFiles:CraftingRecipe.cs.574` (Hạt giống hoang dã / Wild Seeds)
* **Cách lấy chuỗi đa ngôn ngữ sạch (không hardcode):**
  * Dùng `ISourceCatalog.TryResolveString(source, "Strings/StringsFromCSFiles", "CraftingRecipe.cs.568..574", out ...)` (kèm fallback sang `SourceId.VanillaEnglish` nếu bật `FallbackToVanillaEnglish`).
* **Quy tắc ghép gọn không lặp `(Any)/(Bất kỳ)`:**
  * Tách phần ngoặc cuối `(...)` hoặc `（...）` ở cả 2 chuỗi `Primary` và `Secondary`.
  * Nếu cả 2 đều có đuôi ngoặc ở cuối (ví dụ `Trứng` + `(Bất kỳ)` và `Egg` + `(Any)`):
    * Chỉ giữ **1 lần** phần đuôi ngoặc của ngôn ngữ đang đóng vai trò **Chính**:
      * `SecondaryFirst == false`: **`Trứng / Egg (Bất kỳ)`**
      * `SecondaryFirst == true`: **`Egg / Trứng (Any)`**
  * Nếu ngôn ngữ thứ hai không có cấu trúc ngoặc ở cuối (hoặc ID không có ngoặc như `-1`), ghép gọn `Chính / Phụ` (theo `SecondaryFirst`) và áp dụng `SecondaryScaleFactor` / `ShrinkLadder` để luôn vừa khung công thức.

---

### Quyết định 3 — Bong bóng câu cá (`FishingRod.draw`) giữ nguyên khung UI gốc
* **Nguyên tắc bất di bất dịch:** **Không đổi kích thước, vị trí hay cách vẽ sprite khung bong bóng gốc** (`Rectangle(31, 1870, 73, 49)` trong `FishingRod.cs:L1582`), bảo toàn tương thích 100% với mọi mod đổi giao diện (UI recolor/reskin).
* **Kiểu hiển thị Hybrid (1 dòng → 2 dòng thu nhỏ) trong hộp an toàn `268 × 56px`:**
  1. **Mức 1 (Ưu tiên 1 dòng cho tên ngắn):** Thử ghép 1 dòng `Chính (Phụ)` (theo `SecondaryFirst`), nếu chiều rộng ≤ `268px` (hoặc co nhẹ tới ~`0.85x` vẫn vừa `268px`) thì hiển thị 1 dòng thoáng ở chính giữa phía trên khung cá.
  2. **Mức 2 (Tự chuyển 2 dòng thu nhỏ cho tên vừa/dài):** Khi 1 dòng vượt `268px`, chuyển sang **2 dòng** với thước đo hộp chặt **`width <= 268f` và `inkHeight <= 52f`** (`DrawOffsetY = -6f`, `InterLinePadOverride = 0..1f`).
  3. **Chống cắt `"..."` triệt để:** Dùng thang co liên tục nhiều nấc (từ `(0.90f, 0.78f)` xuống dần tới sàn đọc được khoảng `(0.62f, 0.56f)`) để giữ trọn vẹn cả 2 ngôn ngữ thay vì cắt `"..."` gây cụt chữ kỳ cục; chỉ dùng cắt ngắn ở trường hợp cực đoan vượt quá cả mức sàn.

---

### Quyết định 4 — Nâng cấp Mod phụ Debug (`BilingualItems.DebugHarness` V2)

#### 4.1. Sửa triệt để 3 ảnh đen từ V1
| Kịch bản | Nguyên nhân ở V1 | Cách sửa ở V2 |
|---|---|---|
| `10_museum_menu` | `MuseumMenu` khởi tạo `fadeTimer = 800; fadeIntoBlack = true;` nên 4 frame đầu bị màn đen che | Gán `fadeTimer = 0; fadeIntoBlack = false; blackFadeAlpha = 0f; state = 1;` (và `menuMovingDown = true` nếu cần) ngay khi mở menu |
| `16_fishing_rod_popup` | `FishingRod.draw` vẽ ở world layer, không vẽ lên `uiScreen` | Thêm `bool CaptureUiLayer => false` (hoặc `WorldLayerOnly`) trên `ISurfaceScenario` để bỏ qua xuất `*_ui.png` đen, chỉ giữ `*_composited.png` |
| `19_compat_status` | Chỉ kiểm tra `IsLoaded` chứ chưa mở UI thật | Nếu `CJBok.ItemSpawner` đang nạp, gọi/reflection mở thật `ItemMenu` và hover ô item đầu tiên để test tìm kiếm & tooltip song ngữ; nếu không cài thì `SkipCapture = true` |

#### 4.2. Tạm thời Unlock toàn bộ dữ liệu để test hết các UI bị khóa
Tất cả thay đổi trạng thái người chơi đều được **sao lưu trước khi mở và hoàn tác 100% trong `Teardown()`**, không lưu vào file save:
* **`04b_cooking_page` (Mục Nấu ăn) & `04a_crafting_page` (Mục Chế tạo):**
  * Tạm thời thêm toàn bộ `CraftingRecipe.cookingRecipes.Keys` và `CraftingRecipe.craftingRecipes.Keys` chưa học vào `Game1.player.cookingRecipes` / `craftingRecipes` trong lúc chạy kịch bản rồi xóa đúng các key đã thêm ở `Teardown()`.
  * Bổ sung kịch bản test chuyên biệt cho công thức có nguyên liệu nhóm ID âm: `Fried Egg` (`-5`), `Omelet` (`-5` + `-6`), `Maki Roll` (`-4`), `Wild Seeds` (`-777`).
* **`08_collections_page`:** Tạm mở khóa mẫu đại diện ở **đủ 5 subtab** (Nông sản đã bán, Cá đã câu, Cổ vật, Khoáng sản, Món ăn đã nấu) và chụp riêng từng subtab (hoặc chuyển tab kiểm tra).
* **`15_powers_tab`:** Tạm mở khóa thêm các Power/Sách đại diện (Club Card, Dwarvish Translation Guide, sách kỹ năng) và hoàn tác sau khi chụp.
* **`17_mastery_tracker`:** Mở rộng test đủ **tất cả 5 kỹ năng** (`0` Farming, `1` Fishing, `2` Foraging, `3` Mining, `4` Combat) bên cạnh tổng quan `-1`.
* **`05b_quest_log_detail`:** Chèn và chọn đúng `ItemDeliveryQuest` / `SlayMonsterQuest` vừa gieo tạm (thay vì bị story quest có sẵn như *"Ra bãi biển"* đẩy lên đầu danh sách do `QuestLog.paginateQuests()`).

#### 4.3. Bổ sung các UI game quan trọng còn thiếu trong V1
Mọi menu mới dưới đây đều đã xác minh constructor & luồng vẽ tooltip từ `Stardew_decompilers`:
* **`20_tailoring_menu` — Máy may nhà Emily (`TailoringMenu`):** `new TailoringMenu()` (`TailoringMenu.cs:L123`, gọi `drawToolTip` & `drawHoverText`), tạm đặt Cloth `(O)428` + item mẫu vào túi để hover.
* **`21_dye_menu` — Bồn nhuộm cầu vồng nhà Emily (`DyeMenu`):** `new DyeMenu()` (`DyeMenu.cs:L50`, gọi `drawToolTip` & `drawHoverText`), kiểm tra tooltip vật phẩm nhuộm & ô túi đồ.
* **`22_forge_menu` — Lò rèn núi lửa Đảo Gừng (`ForgeMenu`):** `new ForgeMenu()` (`ForgeMenu.cs:L71`, gọi `drawToolTip` & `drawHoverText`), tạm đặt vũ khí/công cụ + Cinder Shards `(O)848`.
* **`23_special_orders_board` — Bảng Special Orders (`SpecialOrdersBoard`):** `new SpecialOrdersBoard()` (thị trấn) và `new SpecialOrdersBoard("Qi")` (Phòng Bí mật Qi).
* **`24_shop_storage_catalogue` — Shop dạng kho (`ShopMenu` với `_isStorageShop == true`):** Mở `"FurnitureCatalogue"` hoặc `"Catalogue"` bằng `Utility.TryOpenShopMenu(..., forceOpen: true)` để test nhánh storage hover trong `Phase3_AdditionalItemSurfacesPatch.cs`.

#### 4.4. Hỗ trợ ma trận chạy đối chiếu 2 chế độ `SecondaryFirst = false` và `SecondaryFirst = true`
* Thêm tham số `secondaryFirst` (hoặc `secondaryFirstModes: [false, true]`) vào `ipc/request.json` và `tools/run-visual-test.ps1` (tạm ghi nhận & áp dụng cấu hình `Bilingual_items` trong RAM/config tạm lúc chạy suite rồi khôi phục lại giá trị cũ sau khi xong), giúp AI chụp và tự soi cả 2 chế độ trong một lần chạy.

---

## 3. Lộ trình thực thi khi bạn duyệt triển khai

1. **Đợt 1 — Cập nhật `Bilingual_items`:**
   - Triển khai Quyết định 1 (`SecondaryFirst` đổi vai trò toàn diện), Quyết định 2 (7 ID âm Crafting/Cooking không lặp `(Any)/(Bất kỳ)`), Quyết định 3 (bong bóng câu cá Hybrid không đè khung gỗ, tránh `...`).
   - Bổ sung đầy đủ unit test xUnit vào `tests/BilingualItems.Tests/` và đảm bảo 100% pass.
2. **Đợt 2 — Nâng cấp `BilingualItems.DebugHarness` V2:**
   - Sửa 3 ảnh đen (`10_museum_menu`, `16_fishing_rod_popup`, `19_compat_cjb`).
   - Thêm auto-unlock tạm thời cho Nấu ăn (toàn bộ món + test ID âm), Chế tạo, Collections (5 tab), Powers, Mastery (0..4), QuestLog.
   - Bổ sung 5 nhóm UI mới (`TailoringMenu`, `DyeMenu`, `ForgeMenu`, `SpecialOrdersBoard`, `ShopMenu` Catalogue) + hỗ trợ ma trận `SecondaryFirst`.
3. **Đợt 3 — Kiểm thử tự động thực tế trên Stardew Valley `1.6.15`:**
   - Chạy `tools\run-visual-test.ps1` ở cả 2 chế độ `SecondaryFirst = false` và `SecondaryFirst = true`.
   - AI tự đọc `run_summary.json`, `SMAPI-latest.txt` và mở soi toàn bộ PNG vừa chụp để xác nhận không còn ảnh đen, không đè khung, không lặp `(Bất kỳ)`, đổi vai trò đồng bộ rồi mới bàn giao bạn test cảm giác trong game.
