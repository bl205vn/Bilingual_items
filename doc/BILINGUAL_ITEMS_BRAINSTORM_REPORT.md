---
doc_type: brainstorm-research-report
project: Bilingual_items
remake_of: e:/Sao lưu/Bilingual_items/doc/UntranslatedStardew
inspiration: e:/Sao lưu/Bilingual_items/doc/UntranslatedItems-neoforge-26.2-1.22
target_game: Stardew Valley 1.6.15.24356
target_runtime: net6.0 / SMAPI 4.x / Lib.Harmony 2.4.3 / Pathoschild.Stardew.ModBuildConfig 4.4.0
status: BRAINSTORMING_PRE_GATE_A
date: 2026-11-26
sources_used:
  - "Stardew_decompilers (948 .cs files, 116 menu classes)"
  - "Stardew_decompilers/graphify-out/graph.json (17,090 nodes, 67,667 edges)"
  - "last30days v4.5.0 (Oct 27 - Nov 26, 2026)"
  - "ReuseForge Asset Scout (capability-first pre-Gate-A framing)"
  - "Nexus Mods / GitHub / Stardew Valley Wiki (Modding:Custom_languages)"
  - "UntranslatedStardew v1.3.0 & UntranslatedItems-neoforge-26.2-1.22"
---

# Báo cáo Brainstorm & Nghiên cứu Kỹ thuật: `Bilingual_items` (Làm lại `UntranslatedStardew`)

> Tài liệu này được thiết kế **song song cho cả Người đọc (Human) và AI Agent**: phần văn xuôi/bảng biểu dùng để brainstorm và chốt phạm vi; các khối `json` / `yaml` có cấu trúc dùng làm bộ nhớ dự án (canonical context) cho các bước thiết kế, ReuseForge Gate A/B và lập trình sau này.

---

## Tóm tắt nhanh (Executive Summary)

1. **Câu hỏi 1 — Có mod nào hỗ trợ song ngữ item cho mọi ngôn ngữ vanilla + mọi Custom Languages (`Data/AdditionalLanguages`) chưa?**
   - **Chưa có mod công khai nào làm được đầy đủ.** Các mod hiện có trên Nexus/GitHub hoặc chỉ phủ một vài cặp ngôn ngữ tĩnh bằng Content Patcher (`Stardew Valley Bilingual Text`), hoặc là mod chuyển đổi ngôn ngữ bằng phím tắt chứ không hiển thị song ngữ đồng thời (`Language Switcher` — cũng chỉ giới hạn ở 12 ngôn ngữ chính thức), hoặc ôm trọn cả game kiểu học ngoại ngữ (`DualSub`).
   - Mod tiệm cận nhất chính là **`UntranslatedStardew` v1.3.0** của bạn, nhưng bị phình phạm vi sang dịch/song ngữ cả game (22 file trong `Patches/`: hội thoại NPC, sự kiện, lễ hội, câu hỏi, thư từ, ghi chú bí ẩn, kỹ năng, nghề nghiệp...) dẫn đến độ phức tạp quá tải.
   - Tin vui về kỹ thuật Custom Languages: Nếu **Ngôn ngữ chính = Custom Language bất kỳ** và **Ngôn ngữ phụ = 1 trong 12 ngôn ngữ vanilla / `default`**, kiến trúc mới có thể hỗ trợ **100% mọi Custom Language tự động mà không cần cấu hình riêng cho từng pack**. Chiều ngược lại (**Ngôn ngữ phụ = Custom Language**) cần cơ chế đọc gói Content Patcher / `LanguageSources` theo 3 tầng.

2. **Câu hỏi 2 — Item được hiển thị ở những HUD/Menu nào trong Stardew Valley 1.6.15?**
   - Qua kiểm tra toàn bộ **116 file trong `StardewValley.Menus`** và đồ thị `graphify-out/graph.json` (`17,090 nodes, 67,667 edges`):
     - **Chỉ 1 hook duy nhất (`IClickableMenu.drawToolTip`)** đã bao phủ **~75% HUD có item** (Inventory, Toolbar, Chest/ItemGrab, Crafting & Cooking, Shop tooltip + vật phẩm đổi hàng `extraItemToShowIndex`, Collections Tab 4 Cooking, Profile Gift Log, Forge, Tailoring, Dye, Reward chests).
     - Cần thêm **~5–6 hook nhỏ nhắm đích** cho các menu đi vòng qua `drawHoverText` hoặc vẽ trực tiếp: `CollectionsPage` (Tabs 0–3), `JunimoNoteMenu` (nguyên liệu Bundle), `MuseumMenu` + `LibraryMuseum` (bảng trưng bày bảo tàng), `StorageContainer`/`QuestContainerMenu`, `GeodeMenu`, `CraftingRecipe.drawRecipeDescription` (danh sách nguyên liệu chế tạo), `CarpenterMenu` (nguyên liệu xây dựng), `HUDMessage` (thông báo nhặt item góc dưới trái), và **item chip không biến đổi chuỗi gốc** cho `Billboard` (Help Wanted), `QuestLog`, `SpecialOrdersBoard`, `PondQueryMenu`.
     - **Làm rõ 2 điểm bạn phân vân:**
       - *Special Items & Powers (`PowersTab`)*: Trong code 1.6, đây là dữ liệu `Data/Powers` (chuỗi + icon), **không phải `Item` object** (dù về mặt gameplay nhiều mục từng là "Special Items"). Nên xếp làm tùy chọn **P1/P2 có công tắc bật/tắt** chứ không bắt buộc coi là `Item`.
       - *Bảo tàng (Museum)*: **CÓ dính 2 chỗ!** Cả trong `MuseumMenu` khi sắp xếp/quyên góp (`drawHoverText`) lẫn khi click vào hiện vật đã trưng bày trong `LibraryMuseum` (`Game1.drawObjectDialogue`).

---

## Phần 1 — Câu hỏi 1: Khảo sát Mod tương tự & Custom Languages

### 1.1. Khung năng lực mục tiêu (ReuseForge Capability Contract — Pre-Gate-A)

> Lưu ý: Đây là bước Asset Scout phục vụ brainstorm trước khi lập Gate A của ReuseForge, không phải quyết định phê duyệt kiến trúc cuối cùng.

| CAP ID | Năng lực yêu cầu | Tiêu chí đạt |
| :--- | :--- | :--- |
| `CAP-001` | Hiển thị tên Item song ngữ đồng thời (Chính + Phụ) | Không làm hỏng `Item.DisplayName`, `Item.Name`, stack count hay logic game/mod khác |
| `CAP-002` | Hỗ trợ mọi ngôn ngữ game (12 ngôn ngữ) + mọi Custom Language (`Data/AdditionalLanguages`) | Chạy được với `en, es, de, fr, pt, ru, ja, zh, ko, it, tr, hu` và `LanguageCode.mod`; tách font theo vai trò (Fixed Role Fonts) để không lỗi ký tự ô vuông/`*` |
| `CAP-003` | Phủ đủ toàn bộ biến thể Item trong Stardew 1.6 | 13 tiền tố `(O),(BC),(B),(FL),(F),(H),(M),(P),(S),(T),(TR),(WP),(W)`, đồ ngâm/ủ/sấy/hun khói (`Flavored`), cấp độ công cụ, Trinkets động, Wallpaper/Flooring, modded items |
| `CAP-004` | Phạm vi tinh gọn chuẩn `UntranslatedItems-neoforge` | Chỉ xử lý **Item** (tên vật phẩm trên các HUD/Menu liên quan); loại bỏ hoàn toàn hội thoại, event, lễ hội, thư từ, mật thư |

### 1.2. Kết quả khảo sát các Mod / Dự án hiện có (Nexus Mods, GitHub, Wiki, Local)

| Ứng viên | Nguồn / Tác giả | Cơ chế kỹ thuật | Ngôn ngữ hỗ trợ | Đánh giá theo `CAP-001`..`CAP-004` |
| :--- | :--- | :--- | :--- | :--- |
| **Stardew Valley Bilingual Text** | Nexus / GitHub `QingGo/stardew-biling-mod` (MinamiEki) | Content Patcher (sửa data tĩnh) | Chỉ một số cặp cố định (`en-zh`, `de-en`, `ja-zh`, v.v.) | **Không đạt**: Không hỗ trợ Custom Languages tùy ý; không xử lý được tên động (Wine/Jelly/Smoked Fish/Trinkets) hay modded items; dễ lỗi font khi khác bảng chữ cái |
| **DualSub: Two Subtitle Languages** | Nexus (`feelSmooth`) | Gói song ngữ xếp 2 dòng trên/dưới | Một số cặp ngôn ngữ lớn cho người học ngoại ngữ | **Không đạt**: Phạm vi ôm cả game (hội thoại, sự kiện, thư, quest, TV...); không phải kiến trúc resolver đa ngôn ngữ tổng quát cho `Data/AdditionalLanguages` |
| **Language Switcher** | Nexus / GitHub `vilalotteria/StardewValleyMod-LanguageSwitcher` | Mod SMAPI C# đổi ngôn ngữ nóng bằng phím tắt (`K`) | Chỉ **12 ngôn ngữ chính thức** (`en, ru, zh, de, pt, fr, es, ja, ko, it, tr, hu`) | **Không đạt**: Không hiển thị song ngữ *cùng lúc* (phải bấm chuyển qua lại); không hỗ trợ Custom Languages (`LanguageCode.mod`) |
| **Bilingual Dialogue for Android** | Nexus (`MinamiEki`) | Thêm nút `A` trên hộp thoại Android | Ngôn ngữ chính thức của game | **Không đạt**: Chỉ dành cho hội thoại Android, không làm song ngữ Item |
| **Custom Language Bundle Fix** | CurseForge / GitHub (`ThatHunky`) | Mod sửa lỗi UI khi dùng Custom Language | Dành cho Custom Languages | **Không phải song ngữ**, nhưng hữu ích làm tài liệu tham khảo các lỗi vặt của Custom Language (tên Bundle Nhà văn hóa, tag giới tính) |
| **Mod Name Tooltip** | Nexus `#50688` (`mushymato`) | Harmony hook vào tooltip để gắn tên mod nguồn | Đa ngôn ngữ qua `i18n` | **Không phải song ngữ item**, nhưng là tham khảo tốt về cách hook tooltip sạch trong SMAPI 1.6 |
| **UntranslatedStardew v1.3.0** | Local (`doc/UntranslatedStardew`) | SMAPI + Harmony + Isolated `ContentManager` + Fixed Role Fonts | 12 ngôn ngữ vanilla + `default` + Custom Language khai báo qua `LanguageSources`/`Kou.ViethoaSV` | **Gần đạt nhất**: Đã giải quyết chuẩn `CAP-001`, `CAP-003` và phần lớn `CAP-002`, nhưng **vi phạm `CAP-004`** do ôm cả hội thoại/event/thư/kỹ năng và chưa tự động hóa tốt Custom Languages |

### 1.3. Tín hiệu từ `/last30days` (2026-10-27 → 2026-11-26)

- Đã chạy `last30days` v4.5.0 cục bộ trên `Reddit` (qua `arctic-shift`, do Reddit trực tiếp trả HTTP 403 trên mạng này) và `Hacker News` (X/Twitter chưa cấu hình).
- **Kết quả:** Trong 30 ngày qua **không có** mod song ngữ item đa ngôn ngữ mới nào nổi lên trên cộng đồng SMAPI/Stardew.
- Tuy nhiên, nhu cầu tạo và dùng **Custom Languages** qua `Data/AdditionalLanguages` vẫn rất sôi động (ví dụ bài đăng ngày `2026-11-22` trên `r/SMAPI`: *"I made a mod that adds European Portuguese to Stardew Valley"*).

### 1.4. Phân tích kỹ thuật: Custom Languages trong Stardew 1.6 hoạt động ra sao & cách hỗ trợ 100%?

Từ mã nguồn decompile (`DataLoader.AdditionalLanguages()`, `LocalizedContentManager.cs`, `Game1.cs:2351-2375`) và tài liệu Stardew Wiki (`Modding:Custom_languages`):

1. **Cách game vận hành Custom Languages:**
   - Pack ngôn ngữ tùy chỉnh dùng Content Patcher chỉnh sửa asset `Data/AdditionalLanguages`, khai báo object `ModLanguage`: `ID`, `LanguageCode`, `ButtonTexture`, `TimeFormat`, `ClockTimeFormat`, `ClockDateFormat`, `FontApplyYOffset`, `NumberComma`, `SmallFontLineSpacing`, `UseGenderedCharacterTranslations`, kèm font `.fnt`/bitmap tùy biến nạp vào `Fonts\SpriteFont1` (`Game1.dialogueFont`) và `Fonts\SmallFont` (`Game1.smallFont`).
   - Khi người chơi chọn ngôn ngữ này, game đặt `LocalizedContentManager.CurrentLanguageCode = LanguageCode.mod` và `LocalizedContentManager.CurrentModLanguage` trỏ tới đối tượng `ModLanguage` tương ứng (`LocalizedContentManager.cs:93-133, 306`).
   - Toàn bộ chuỗi/font của ngôn ngữ chính lúc này được Content Patcher vá trực tiếp vào bộ asset đang chạy (`Game1.content`).

2. **Ma trận khả thi khi hỗ trợ mọi ngôn ngữ + mọi Custom Languages trong `Bilingual_items`:**

| Chiều hiển thị | Khả năng hỗ trợ tự động | Lý do kỹ thuật | Giải pháp thiết kế |
| :--- | :--- | :--- | :--- |
| **Chiều A:** Chính = **Bất kỳ Custom Language nào** (Việt, Thái, Ukraina, Bồ Đào Nha EU...) + Phụ = **12 ngôn ngữ Vanilla / `default`** | **100% Tự động (Zero-config)** | Tên & font ngôn ngữ chính do chính game + CP pack của người chơi đang gánh sẵn qua `Game1.content`, `Game1.smallFont`, `Game1.dialogueFont`. Mod chỉ cần đọc file `.xnb` của ngôn ngữ phụ từ thư mục `Content/` gốc bằng `ContentManager` cô lập! | Kế thừa `RawContentProvider` + `BilingualFontManager` (Fixed Role Fonts). Mọi Custom Language đều chạy ngay lập tức không cần khai báo gì thêm |
| **Chiều B:** Chính = **Vanilla (ví dụ `en`)** + Phụ = **Custom Language bất kỳ** | **Khó — Cần 3 tầng** | Khi game đang chạy tiếng Anh, các lệnh CP của pack Custom Language thường có điều kiện `"When": { "Language": "xx" }` nên CP **không nạp** chuỗi và font của pack đó vào `Game1.content`. | **Tầng 1:** Thử chuẩn `LanguageSources` / `Names` API (như `UntranslatedStardew` v1.3.0). **Tầng 2:** Bộ đọc thông minh quét các CP pack đã cài có sửa `Data/AdditionalLanguages` (đọc `i18n/{code}.json`, các file JSON/XNB nhắm tới `Strings/Objects`, `Data/Objects`, `Fonts/*` không phụ thuộc điều kiện runtime quá phức tạp). **Tầng 3:** Nếu pack đóng gói font BMFont/XNB đặc thù không tự suy luận được, log cảnh báo rõ và hỗ trợ file descriptor nhỏ |

```json
{
  "q1_discovery_summary": {
    "existing_universal_bilingual_item_mod_found": false,
    "closest_prior_art": "UntranslatedStardew v1.3.0 (over-scoped to full game)",
    "last30days_run": {
      "window": "2026-10-27..2026-11-26",
      "sources_active": ["reddit_arctic_shift", "hackernews"],
      "new_competing_mod_found": false,
      "custom_language_demand_signal": "r/SMAPI 2026-11-22 European Portuguese custom language mod"
    },
    "custom_language_support_matrix": {
      "case_a_primary_custom_secondary_vanilla12": "100% automatic zero-config",
      "case_b_primary_vanilla_secondary_custom": "Requires explicit LanguageSources descriptor or CP-pack static scanner (XNB + JSON + i18n)"
    }
  }
}
```

---

## Phần 2 — Câu hỏi 2: Toàn bộ bản đồ HUD / Menu hiển thị Item trong Stardew Valley 1.6.15

Qua phân tích tĩnh toàn bộ **116 lớp trong `StardewValley.Menus`** và các lớp liên quan trong `StardewValley`, `StardewValley.Locations`, `StardewValley.Quests`, `StardewValley.SpecialOrders` (kết hợp `graphify-out/graph.json`), mọi điểm hiển thị tên Item trong game đi qua **3 đường ống (Pipelines)**:

- **Pipeline A (Tooltip chuẩn qua `IClickableMenu.drawToolTip`)**: Chiếm ~75% toàn bộ game. **Chỉ cần 1 Harmony patch** vào `IClickableMenu.drawToolTip` (kèm nhánh `extraItemToShowIndex` trong `drawHoverText`) là tự động ăn hàng loạt menu!
- **Pipeline B (Tooltip qua `IClickableMenu.drawHoverText` không qua `drawToolTip`)**: Các menu truyền thẳng `string` (như tên item hoặc chuỗi ghép tên + mô tả) vào `drawHoverText`. Cần patch nhẹ ngay trước lúc vẽ hoặc lúc tạo hover text của từng menu.
- **Pipeline C (Vẽ trực tiếp trên màn hình / ghép trong câu văn / thông báo)**: Dùng `Utility.drawTextWithShadow`, `SpriteText.drawString`, `HUDMessage`, hoặc `Game1.drawObjectDialogue`. Cần xử lý cẩn thận để không vỡ bố cục, và **tuyệt đối không sửa chuỗi văn xuôi của Quest** — thay vào đó trích xuất `ItemId` rồi vẽ thêm **item chip song ngữ** ở góc/dưới.

### 2.1. Đối chiếu trực tiếp từng HUD bạn đã liệt kê

| Mục bạn hỏi | Lớp nguồn trong Decompiler (1.6.15) | Pipeline | Kết luận & Cách xử lý chuẩn |
| :--- | :--- | :--- | :--- |
| **1. Inventory** (Túi đồ, Hotbar, Rương đồ) | `InventoryPage.cs:882,886`, `InventoryMenu.cs`, `Toolbar.cs:218`, `ItemGrabMenu.cs:1484-1497` | **A** | **Tự động ăn hết qua 1 hook `IClickableMenu.drawToolTip`**. Lưu ý `InventoryPage` còn bao gồm các ô trang bị (mũ, nhẫn, giày, áo, quần, trinket) — tất cả đều gọi `drawToolTip`. |
| **2. Crafting** (Chế tạo & Nấu ăn) | `CraftingPage.cs:648,654,692`, `CraftingRecipe.cs:516-560` | **A + C** | Tiêu đề vật phẩm chế tạo đi qua `drawToolTip` (**A**). Tuy nhiên, **danh sách nguyên liệu cần thiết** bên trong tooltip được vẽ bởi `CraftingRecipe.drawRecipeDescription` (`CraftingRecipe.cs:538,551` gọi `Utility.drawTextWithShadow`). Cần hook riêng `drawRecipeDescription` (**C**) nếu muốn nguyên liệu (như Gỗ, Đá, Quặng...) cũng hiện song ngữ. |
| **3. Special Items & Powers** *(bạn phân vân có đúng không)* | `PowersTab.cs` (dữ liệu từ `Data/Powers`) | **B** *(Không phải `Item`)* | **Xác nhận phân vân của bạn là ĐÚNG:** Trong code 1.6, các mục trong tab ngôi sao (`PowersTab`) **không phải đối tượng `Item`** mà là `PowersData` trong `Data/Powers.xnb` (trước 1.6 là `specialItems`, từ 1.6 đổi thành hệ thống Powers). Vì `PowersTab.performHoverAction` chỉ gán `hoverText = power.DisplayName` rồi gọi `drawHoverText`, việc hỗ trợ thêm rất dễ nhưng nên để **công tắc tùy chọn (Optional, mặc định bật hoặc tắt tùy ý)** và giữ nguyên `???` khi chưa mở khóa. |
| **4. Collections** (Bộ sưu tập) | `CollectionsPage.cs:670,696,867,871` | **A (Tab 4) + B (Tabs 0–3)** | **Cực kỳ quan trọng — Chỉ lấy Tabs 0–4:** Shipped (`0`), Fish (`1`), Artifacts (`2`), Minerals (`3`), Cooking (`4`). Trong đó Tab 4 (Cooking) gọi `drawToolTip` (**A**); Tabs 0–3 gọi `createDescription(id)` -> `drawHoverText` (**B**). **Loại bỏ Tabs 5–7** (Achievements, Secret Notes, Letters) để không lặp lại vết xe đổ phình phạm vi của bản cũ! |
| **5. Các Shop** (Tất cả cửa hàng, Thương nhân Sa mạc, Đảo Gừng, Gấu trúc...) | `ShopMenu.cs:1898-1930, 1999-2003`, `IClickableMenu.cs:1389-1408` | **A + (C tùy chọn)** | Khi rà chuột lên món hàng, `ShopMenu` gọi `IClickableMenu.drawToolTip` (**A**). Ngoài ra, các shop đổi đồ (như Desert Trader, Island Trader) truyền `extraItemToShowIndex` vào `drawToolTip` -> `drawHoverText` (`IClickableMenu.cs:1389-1408`, vẽ ô *"Yêu cầu: X [Tên Item]"* bên dưới tooltip) — phải hỗ trợ ô này! Còn danh sách hàng hóa vẽ bằng `SpriteText.drawString` (`ShopMenu.cs:1926`, cắt cụt ở 27/37 ký tự) có bề ngang hẹp nên giữ nguyên tiếng chính. |
| **6. Bảo tàng** *(bạn hỏi có dính không)* | `MuseumMenu.cs:474-476`, `LibraryMuseum.cs:456-464`, `ItemGrabMenu` (nhận thưởng Gunther) | **A + B + C** | **CÓ dính tới 2 chỗ!** (1) Khi mở menu quyên góp/sắp xếp (`MuseumMenu.cs:474-476`), rà chuột lên đồ trong túi gọi `drawHoverText` (**B**). (2) Khi đi dạo trong bảo tàng và click đọc bảng mô tả hiện vật đã hiến (`LibraryMuseum.cs:461`), game gọi `Game1.drawObjectDialogue(" - " + data.DisplayName + " - ^" + data.Description)` (**C**). Còn cửa sổ nhận thưởng từ Gunther dùng `ItemGrabMenu` (**A**). |
| **7. Quest & Help Wanted** (+ Special Orders) | `Billboard.cs:472`, `QuestLog.cs:608-638`, `SpecialOrdersBoard.cs:357-362`, `DescriptionElement.cs:81`, `SpecialOrder.cs:699-705`, `QuestContainerMenu.cs:215-222` | **B + C** | **Cảnh báo bẫy phạm vi!** `Billboard` (bảng Help Wanted trước tiệm Pierre) và `QuestLog` (phím `J`) nhúng tên vật phẩm vào **văn xuôi câu hoàn chỉnh** (ví dụ: *"Cần 1 Cá Nóc để..."*). **Không nên** dịch cả đoạn văn Quest hoặc sửa dữ liệu `questDescription` (vì được lưu vào file save!). Giải pháp chuẩn: lúc vẽ (`draw`), đọc `ItemId` mục tiêu từ `ItemDeliveryQuest` / `FishingQuest` / `ResourceCollectionQuest` / `LostItemQuest` / `SpecialOrder` (`ObjectReward` + objectives) rồi vẽ một **Item Chip song ngữ gọn ở góc/chân bảng** (cùng icon + tên chính/phụ). Rương giao đồ Special Order (`QuestContainerMenu`) đi qua **Pipeline B**. |
| **8. Nhà văn hóa & Đóng góp các thứ** | `JunimoNoteMenu.cs:1052, 1278-1282, 1466-1471, 1550, 1600-1630`, `Bundle.cs`, `FieldOfficeMenu.cs:372-403` | **A + B** | Trong `JunimoNoteMenu`: đồ trong túi người chơi gọi `drawToolTip` (**A**); các **ô nguyên liệu cần đóng góp** (`ingredientList`) khi rà chuột gọi `drawHoverText` với chuỗi tên item (`L1471`, giữ nguyên `"???"` nếu chưa đọc được tiếng Junimo) -> cần hook (**B**); hộp nhận thưởng Bundle dùng `ItemGrabMenu` (**A**). *Lưu ý thêm:* Phòng nghiên cứu Đảo Gừng (`FieldOfficeMenu.cs`) cho quyên góp hóa thạch nhưng vanilla không vẽ tooltip khi rà chuột lên ô quyên góp (chỉ túi đồ phía dưới có hover nếu dùng `MenuWithInventory`, thực tế `FieldOfficeMenu.draw` chỉ vẽ `heldItem`, không gọi `drawToolTip`). |
| **9. Xây dựng** (Xưởng mộc Robin / Tháp phù thủy) | `CarpenterMenu.cs:1328, 1371-1382, 1486` | **C** | **Rất đáng làm cho nguyên liệu!** Tên công trình là `BlueprintEntry` (không phải Item), nhưng danh sách **nguyên liệu cần để xây** (Gỗ, Đá, Gỗ cứng, Thỏi đồng...) được vẽ trực tiếp bằng `Utility.drawTextWithShadow(b, i.DisplayName, Game1.dialogueFont, ...)` tại `CarpenterMenu.cs:1381`, mỗi dòng cách nhau `68f` px — rất dễ thêm dòng tên phụ nhỏ (`smallFont`) hoặc ngoặc đơn gọn bên cạnh! |

### 2.2. Các HUD hiển thị Item BỊ BỎ SÓT ngoài danh sách bạn nhớ (phát hiện từ Decompiler)

Đây là các điểm thực sự hiển thị `Item` trong game 1.6 mà rất hay gặp khi chơi:

| HUD / Menu mới phát hiện | Lớp nguồn | Pipeline | Mức độ ưu tiên |
| :--- | :--- | :--- | :--- |
| **Hotbar ngoài màn hình chính** | `Toolbar.cs:218` | **A** | **P0 (Tự động có)** |
| **Hồ sơ NPC (Mục Quà Yêu thích / Ghét)** | `ProfileMenu.cs:1028`, `PI_ItemList.cs:120` | **A** | **P0 (Tự động có)** — Rất hay dùng để tra quà tặng song ngữ! |
| **Lò rèn Núi lửa (Volcano Forge)** | `ForgeMenu.cs:1190` | **A** | **P0 (Tự động có)** |
| **Máy may & Nhuộm đồ** | `TailoringMenu.cs:1278`, `DyeMenu.cs:571` | **A** | **P0 (Tự động có)** |
| **Rương giao đồ / Kho chứa đặc biệt** | `StorageContainer.cs:221-228`, `QuestContainerMenu.cs:215-222` | **B** | **P1** (dùng chung helper `drawHoverText` với `ItemGrabMenu`) |
| **Đập đá Geode & Hộp bí ẩn (Clint)** | `GeodeMenu.cs:504-513` | **B** | **P1** (khi đập ra khoáng sản/cổ vật, hover hiện `hoverText`) |
| **Thông báo nhặt Item (góc dưới trái)** | `HUDMessage.cs:88-90` (`ForItemGrab`) | **C** | **P1** — Hiển thị `item.DisplayName` ngay khi nhặt đồ/thu hoạch |
| **Ao cá (Fish Pond) — Cá & Đồ ao đòi** | `PondQueryMenu.cs:338-376, 409, 463, 505` | **C** | **P2** — Có thể thêm hover tooltip song ngữ trên icon `neededItem` thay vì sửa câu nói của cá |
| **Tổng kết bán hàng cuối ngày** | `ShippingMenu.cs:893-907` | **C** | **P3 (Thấp)** — Vẽ bằng `SpriteText.drawString` kèm dấu chấm `...` rất khít |
| **Danh sách đồ bị rơi trong mỏ** | `ItemListMenu.cs:205` | **C** | **P3 (Thấp)** — Vẽ bằng `SpriteText.drawString` |
| **Thư đính kèm quà / Công thức mới** | `LetterViewerMenu.cs:342-504`, `LevelUpMenu.cs:750-754` | **C** | **P3 / Out of Scope** — Ít xuất hiện, bố cục chữ chặt |
| **Bảng Mastery Cave** | `MasteryTrackerMenu.cs:47-139` | **C** | **P3 (Thấp)** |

### 2.3. Ranh giới CẮT BỎ dứt khoát (Anti-Scope-Creep)

Để không lặp lại tình trạng quá tải của `UntranslatedStardew`, **tuyệt đối loại khỏi `Bilingual_items`**:
- Hội thoại NPC (`DialogueBox`), câu hỏi lựa chọn (`DialogueQuestion`), sự kiện (`Event`), lễ hội (`Festival`), áp phích rạp phim (`MovieTheater`).
- Thân thư (`LetterViewerMenu` body), nội dung Mật thư & Mảnh nhật ký (`SecretNotes` / `JournalScraps`), Thành tựu (`CollectionsPage` Tab 5).
- Tên kỹ năng & nghề nghiệp (`SkillsPage`, `LevelUpMenu` professions), tên NPC & Quái vật.

```yaml
q2_hud_surface_registry:
  pipeline_a_unified_tooltip:
    hook: "IClickableMenu.drawToolTip + extraItemToShowIndex in IClickableMenu.drawHoverText"
    priority: P0
    covers:
      - { class: InventoryPage, file: StardewValley.Menus/InventoryPage.cs, lines: "882,886" }
      - { class: Toolbar, file: StardewValley.Menus/Toolbar.cs, lines: "218" }
      - { class: ItemGrabMenu, file: StardewValley.Menus/ItemGrabMenu.cs, lines: "1484,1493,1497" }
      - { class: CraftingPage, file: StardewValley.Menus/CraftingPage.cs, lines: "648,654,692" }
      - { class: ShopMenu, file: StardewValley.Menus/ShopMenu.cs, lines: "1999,2003", notes: "Includes barter extraItemToShowIndex" }
      - { class: CollectionsPage_Tab4_Cooking, file: StardewValley.Menus/CollectionsPage.cs, lines: "867" }
      - { class: JunimoNoteMenu_Inventory, file: StardewValley.Menus/JunimoNoteMenu.cs, lines: "1466" }
      - { class: ProfileMenu, file: StardewValley.Menus/ProfileMenu.cs, lines: "1028", notes: "Via PI_ItemList" }
      - { class: ForgeMenu, file: StardewValley.Menus/ForgeMenu.cs, lines: "1190" }
      - { class: TailoringMenu, file: StardewValley.Menus/TailoringMenu.cs, lines: "1278" }
      - { class: DyeMenu, file: StardewValley.Menus/DyeMenu.cs, lines: "571" }

  pipeline_b_targeted_hover_text:
    priority: P1
    surfaces:
      - { class: CollectionsPage_Tabs0to3, file: StardewValley.Menus/CollectionsPage.cs, lines: "670,696,871", scope: "Shipped/Fish/Artifacts/Minerals only; exclude Tabs 5-7" }
      - { class: JunimoNoteMenu_Ingredients, file: StardewValley.Menus/JunimoNoteMenu.cs, lines: "1278-1282,1471,1550,1600-1630", notes: "Respect canReadJunimoText ??? guard" }
      - { class: MuseumMenu, file: StardewValley.Menus/MuseumMenu.cs, lines: "474-476" }
      - { class: StorageContainer, file: StardewValley.Menus/StorageContainer.cs, lines: "221,228" }
      - { class: QuestContainerMenu, file: StardewValley.Menus/QuestContainerMenu.cs, lines: "215,222" }
      - { class: GeodeMenu, file: StardewValley.Menus/GeodeMenu.cs, lines: "504-513" }
      - { class: PowersTab, file: StardewValley.Menus/PowersTab.cs, priority: P1_OPTIONAL, notes: "Data/Powers, not Item objects; preserve ??? lock" }

  pipeline_c_direct_draw_and_chips:
    surfaces:
      - { class: CraftingRecipe, method: drawRecipeDescription, file: StardewValley/CraftingRecipe.cs, lines: "516-560", priority: P1, strategy: "Bilingual ingredient names" }
      - { class: CarpenterMenu, file: StardewValley.Menus/CarpenterMenu.cs, lines: "1371-1382", priority: P1, strategy: "Bilingual building ingredient names (68px row spacing)" }
      - { class: HUDMessage, method: ForItemGrab, file: StardewValley/HUDMessage.cs, lines: "88-90", priority: P1, strategy: "Bilingual item pickup toast" }
      - { class: LibraryMuseum, method: checkAction, file: StardewValley.Locations/LibraryMuseum.cs, lines: "456-464", priority: P2, strategy: "Bilingual exhibit plaque title in drawObjectDialogue" }
      - { class: Billboard, file: StardewValley.Menus/Billboard.cs, lines: "472,503", priority: P2, strategy: "Non-mutating bilingual target-item chip (do NOT mutate questDescription)" }
      - { class: QuestLog, file: StardewValley.Menus/QuestLog.cs, lines: "608-638", priority: P2, strategy: "Non-mutating bilingual item chip for ItemDelivery/Fishing/ResourceCollection/LostItem" }
      - { class: SpecialOrdersBoard, file: StardewValley.Menus/SpecialOrdersBoard.cs, lines: "357-362", priority: P2, strategy: "ObjectReward + objective item chip" }
      - { class: PondQueryMenu, file: StardewValley.Menus/PondQueryMenu.cs, lines: "409,463,505", priority: P2, strategy: "Hover tooltip / chip on neededItem icon" }
      - { class: ShippingMenu, file: StardewValley.Menus/ShippingMenu.cs, lines: "893-907", priority: P3 }
      - { class: ItemListMenu, file: StardewValley.Menus/ItemListMenu.cs, lines: "205", priority: P3 }
      - { class: MasteryTrackerMenu, file: StardewValley.Menus/MasteryTrackerMenu.cs, lines: "47-139", priority: P3 }

  out_of_scope:
    - DialogueBox
    - EventDialogue
    - FestivalDialogue
    - MoviePoster
    - LetterViewerMenu_Body
    - CollectionsPage_Tab5_Achievements
    - CollectionsPage_Tab6_SecretNotes
    - CollectionsPage_Tab7_Letters
    - SkillsPage
    - LevelUpMenu_Professions
```

---

## Phần 3 — Kế thừa thông minh từ `UntranslatedStardew` & Triết lý `UntranslatedItems-neoforge`

Trong dự án gốc Minecraft `UntranslatedItems-neoforge-26.2-1.22`, phần hiển thị tooltip trong `ItemTooltipEventHandler.java` chỉ dài đúng **48 dòng**: bắt sự kiện vẽ tooltip của item, tra bản dịch ở ngôn ngữ phụ mà không làm hỏng tên gốc của stack, rồi chèn thêm dòng tên phụ (trước hoặc sau tùy cấu hình).

`UntranslatedStardew` v1.3.0 đã giải quyết thành công những phần **khó nhất của Stardew Valley**, nên khi làm lại `Bilingual_items`, ta **tái sử dụng các module lõi sạch** và **vứt bỏ toàn bộ phần phình phạm vi**:

- **GIỮ & TINH GỌN (Port sang `Bilingual_items`):**
  - `ItemNameResolver` + `ItemCacheKey`: hỗ trợ đủ 13 tiền tố item, đồ chế biến/ngâm ủ (`Wine`, `Jelly`, `Pickles`, `Honey`, `Juice`, `Roe`, `Aged Roe`, `Bait`, `Dried Fruit`, `Dried Mushroom`, `Smoked Fish`), công cụ nâng cấp, Trinkets động (`frog_variant_0..7`, `PerfectIceRod`, `MagicQuiver`), và fix lỗi `Wallpaper`/`Flooring` (`RawData = null`).
  - `BilingualFontManager` + `BilingualRunPlanner` + `BilingualRenderScope` + `FontInterceptionPatches`: cơ chế **Fixed Role Fonts**, chuẩn hóa Unicode NFC, passthrough an toàn ngoài scope — đây là "vũ khí bí mật" giúp song ngữ **mọi cặp chữ viết khác nhau** (Việt-Anh, Nhật-Anh, Hàn-Việt, Nga-Anh, Trung-Anh...) mà không bị ô vuông hay dấu `*`.
  - `RawContentProvider` + `LanguageHelper` + `LanguageSourceRegistry`: đọc `.xnb` cô lập không đụng `CurrentLanguageCode` hay `localizedAssetNames`.
  - `SearchMatcher` + `CjbItemSpawnerIntegration` (tùy chọn tiện ích cho item).
- **CẮT BỎ HOÀN TOÀN:**
  - Toàn bộ 14+ patch & helper về hội thoại (`DialogueBoxPatch`, `DialogueQuestionPatch`, `DialogueSourcePatch`, `EventDialoguePatch`, `EventScriptSourcePatch`, `FestivalDialogueSourcePatch`, `LocationQuestionPatch`, `LoadedDialogueSourcePatch`, `NpcDialogueGeometryPatch`, `ObjectDialoguePatch`, `GiftAdviceCapturePatch`, `MoviePosterPatch`, `SkillsPagePatch`, `LevelUpMenuPatch`, `CollectionsPageHoverPatch` cho Thư/Mật thư).

---

## Phần 4 — Lộ trình đề xuất & Các câu hỏi cần chốt trước khi code

### Lộ trình 3 giai đoạn (Phased Roadmap)

1. **Phase 1 — MVP Cốt lõi (P0):**
   - Dựng kiến trúc sạch trong `Bilingual_items` (`net6.0`, SMAPI + Harmony).
   - Port lõi `ItemNameResolver`, `ItemCacheKey`, `RawContentProvider`, `BilingualFontManager` (Fixed Role Fonts).
   - Hook **Pipeline A (`IClickableMenu.drawToolTip` + `extraItemToShowIndex`)** -> phủ ngay ~75% HUD có item (Inventory, Toolbar, Rương, Shop, Crafting/Cooking, Profile Gift Log, Forge, Tailoring, Dye).
   - Hỗ trợ tự động 100% **Chiều A** (Ngôn ngữ chính = bất kỳ Custom Language nào trong `Data/AdditionalLanguages`, Ngôn ngữ phụ = 12 ngôn ngữ vanilla / `default`).

2. **Phase 2 — Phủ kín HUD Item (P1):**
   - Hook **Pipeline B**: `CollectionsPage` (Tabs 0–4), `JunimoNoteMenu` (nguyên liệu Bundle), `MuseumMenu`, `StorageContainer`/`QuestContainerMenu`, `GeodeMenu`.
   - Hook **Pipeline C thiết yếu**: nguyên liệu chế tạo (`CraftingRecipe.drawRecipeDescription`), nguyên liệu xây dựng (`CarpenterMenu`), thông báo nhặt đồ (`HUDMessage`).

3. **Phase 3 — Hoàn thiện & Chiều B Custom Language (P2):**
   - Item chip không biến đổi chuỗi gốc cho `Billboard` (Help Wanted), `QuestLog`, `SpecialOrdersBoard`, `PondQueryMenu`.
   - Bảng trưng bày bảo tàng (`LibraryMuseum.checkAction`).
   - Công tắc tùy chọn `PowersTab` + CJB Item Spawner search.
   - Bộ quét tự động pack Content Patcher cho **Chiều B** (Ngôn ngữ phụ = Custom Language) + `LanguageSources` API.

### 3 Câu hỏi để bạn chốt hướng tiếp theo
1. **Phạm vi HUD:** Bạn muốn làm gọn tới **Phase 1 + Phase 2**, hay làm cả **Phase 3** (Quest/Help Wanted chip + Museum plaque + Fish Pond)? Và có muốn giữ **PowersTab** (dưới dạng toggle tùy chọn) không?
2. **Chiều Custom Language:** Bạn cần ưu tiên **Chiều A** (chơi game bằng Custom Language như tiếng Việt/Thái/Ukraina và tra tên tiếng Anh/Nhật/Trung...) hay cần hỗ trợ mạnh cả **Chiều B** (chơi game bằng tiếng Anh và hiện tên phụ là một Custom Language bất kỳ chưa khai báo `LanguageSources`)?
3. **Quy trình triển khai:** Bạn muốn đi tiếp theo quy trình chuẩn **ReuseForge Gate A** (tạo `PROJECT_BRIEF`, `REQUIREMENTS`, `CONSTRAINTS` chính thức) hay chuyển thẳng sang thiết kế kiến trúc & dựng code cho `Bilingual_items`?
