# Báo Cáo Nghiên Cứu & Đề Xuất Hệ Thống Test Thị Giác Tự Động Cho `Bilingual_items`

> **Tài liệu dành cho người đọc / duyệt phương án**  
> Ngày lập: 2026-11-29 · Phiên bản game mục tiêu: Stardew Valley `1.6.15` (SMAPI `4.x` / `.NET 6`)  
> Tài liệu đi kèm cho AI triển khai sau khi duyệt: [SPEC_FOR_AI_EXECUTION.md](SPEC_FOR_AI_EXECUTION.md)

---

## Tóm tắt điều hành

Mục tiêu là xây dựng cơ chế giúp **AI tự động "đọc" trạng thái + "nhìn" ảnh chụp trong game Stardew Valley để test trước**, phát hiện lỗi code, lỗi font, đè chữ, tràn khung trên toàn bộ bề mặt UI mà `Bilingual_items` can thiệp — sau đó **bạn chỉ cần vào kiểm tra cảm giác thực tế lần cuối**.

Kết luận chính sau khi rà soát code `Bilingual_items`, đồ thị `/graphify` của `Stardew_decompilers`, mã nguồn dịch ngược Stardew Valley `1.6.15`, hệ thống console command sẵn có và tài liệu modding UI:

1. **Nên tách thành một Mod phụ Debug riêng (`BilingualItems.DebugHarness`)** nằm ở thư mục `tools/BilingualItems.DebugHarness/` (được loại trừ khỏi `Bilingual_items.csproj` để không bao giờ lọt vào bản phát hành).
2. **Tận dụng tối đa lệnh sẵn có nhưng không phụ thuộc hoàn toàn:** Lệnh `debug ...` của game gốc mở được Shop, `ItemQuery`, Bảng Special Orders, Thư, Hội thoại, Nhuộm/May/Rèn; nhưng **không mở được trực tiếp** các UI trọng tâm của `Bilingual_items` như `QuestLog`, `CollectionsPage`, `PowersTab`, `JunimoNoteMenu` (kèm từng bundle), `MuseumMenu` + bia bảng bảo tàng, `GeodeMenu` đang hiện kho báu, `CarpenterMenu`, `MasteryTrackerMenu`, `PondQueryMenu`, `StorageContainer`, `QuestContainerMenu`, popup cá `FishingRod` và `HUDMessage`. Mod phụ sẽ điền đúng khoảng trống này.
3. **Phát hiện kỹ thuật sống còn về chụp màn hình trong `Game1.cs`:** Không được chụp `GraphicsDevice.GetBackBufferData()` trong sự kiện `IDisplayEvents.Rendered` của SMAPI, vì lúc đó game **chưa gọi `renderScreenBuffer()`** để ghép lớp `uiScreen` lên BackBuffer (nên sẽ bị sai khung hình hoặc thiếu UI khi bật `uiScale`/`zoomLevel`). Phải hook Harmony Postfix ngay sau `Game1.renderScreenBuffer(RenderTarget2D)` và xuất **ảnh 2 lớp**:
   - `*_composited.png` (toàn cảnh đúng như mắt người thấy), và
   - `*_ui.png` (lấy thẳng từ `Game1.game1.uiScreen`, nền trong suốt, sắc nét tuyệt đối 1:1, không bị nhiễu bởi cảnh nền chuyển động).
4. **Thực hư về `/graphify` trên `Stardew_decompilers`:** Đồ thị đã lập chỉ mục **856/948 file `.cs`** (đủ toàn bộ core game, 92 file bị bỏ qua là thư viện ngoài theo `.graphifyignore`), nhưng **đúng là `/graphify` có các điểm mù cấu trúc lớn** (0 cạnh tới `activeClickableMenu` dù grep ra 310 chỗ gán; 0 cạnh tham chiếu tới `FishingRod` dù có 138 lần xuất hiện; mù overload và reflection command). Do đó luôn phải kết hợp `/graphify` để tìm symbol nhanh + kiểm tra/grep thủ công để chốt call-site và thứ tự render.

---

## Phần 1 — Kiểm chứng `/graphify` trên `Stardew_decompilers` vs Mò thủ công

### 1.1. Tình trạng đồ thị `graphify-out/` hiện có
Theo [GRAPH_REPORT.md](../../Stardew_decompilers/graphify-out/GRAPH_REPORT.md) và `graph.json` (tạo ngày `2026-11-23`, từ commit `1703cb82`, dung lượng ~32.7 MB):
- **Quy mô:** `17,090` nodes · `67,667` edges · `318` communities (`79% EXTRACTED`, `21% INFERRED` độ tin cậy trung bình `0.83`, `0% AMBIGUOUS`, tốn `0` token LLM vì chạy thuần AST).
- **Độ phủ file `.cs`:** Trên ổ đĩa có **948 file `.cs`**, đồ thị chứa **856 `source_file` duy nhất**. **92 file không có trong đồ thị** đều nằm trong danh sách loại trừ chủ động ở [`.graphifyignore`](../../Stardew_decompilers/.graphifyignore) (`Ionic.Zlib` 24, `ContentManifest.Internal` 12, `GogGalaxy` 16, `Force.DeepCloner` 10, `Steam` 8, `StardewValley.Tests` 5, v.v.).
- **Lưu ý cấu trúc thư mục:** Mã nguồn dịch ngược đặt theo namespace có dấu chấm (`StardewValley.Menus/ShopMenu.cs`, `StardewValley.Tools/FishingRod.cs`), không phải thư mục lồng nhau `StardewValley/Menus/...`. Tất cả các lớp UI của Stardew đều **đã có mặt** trong `graph.json`.

### 1.2. Chứng minh thực tế: Những gì `/graphify` chưa vẽ được (so với quét thủ công)

Khi chạy truy vấn đối chiếu trực tiếp giữa `graphify-out/graph.json` và quét regex trên 856 file `.cs` đang hoạt động, xuất hiện **6 điểm mù rõ rệt**:

| Đối tượng kiểm tra | Kết quả trong `/graphify` (`graph.json`) | Kết quả mò/grep thủ công trên mã nguồn | Kết luận nguyên nhân |
|---|---|---|---|
| **Gán `Game1.activeClickableMenu = ...`** (`Game1.cs:L1678`) | Tổng 5 cạnh, **`call/ref_in = 0`** (không biết ai mở menu nào) | **310 chỗ gán** trên **80 file** (`Event.cs` 53, `DebugCommands.cs` 20, `GameLocation.cs`, ...) | AST của graphify không tạo cạnh `assigns` cho property write |
| **Tham chiếu lớp `FishingRod`** (`FishingRod.cs:L25`) | Tổng 1 cạnh cấu trúc (`contains`), **`call/ref_in = 0`** | **138 lần xuất hiện** trên **25 file** (`Farmer.cs`, `DebugCommands.cs`, ...) | Thiếu cạnh tham chiếu kiểu / biến thành viên ở nhiều nơi |
| **Lời gọi `Utility.TryOpenShopMenu()`** (`Utility.cs:L4150, L4203`) | **28 cạnh gọi vào** (22 + 6) | **65 lời gọi** trên **20 file** (riêng `GameLocation.cs` có 30 chỗ) | Bỏ sót hơn một nửa call-site qua các nhánh gián tiếp |
| **Overload `IClickableMenu.drawHoverText()`** | Overload `string` (L1024) có 35 cạnh; overload `StringBuilder` (L1031) có **0 cạnh** | Có **42 lời gọi** trên **35 file** | Phân tích AST tĩnh không giải quyết kiểu tham số (không có Roslyn semantic model) |
| **Bảng đăng ký lệnh `DebugCommands`** (`DebugCommands.cs`) | Có 377 node `DefaultHandlers.*` nhưng **không có cạnh** nối từ chuỗi lệnh/alias (`"shop"`, `"iq"`, `"qb"`) tới hàm xử lý | Đăng ký động 351 hàm qua `Delegate.CreateDelegate` + `[OtherNames(...)]` | Không theo vết được reflection & từ điển chuỗi |
| **Điều phối UI qua chuỗi action bản đồ** | Không có cạnh nối `"MasteryCave_Pedestal"`, `"Blacksmith_Process"` tới menu | `GameLocation.performAction` / `answerDialogueAction` `switch` theo chuỗi tile action | String-dispatch là điểm mù cố hữu của AST graph |
| **Nhãn community & query rộng** | Toàn bộ 318 community chỉ mang tên `Community 0..317` (chế độ `cluster-only`); query rộng chạm tới 6,086 node và bị cắt còn 73 node | Đọc trực tiếp file mục tiêu cho độ chính xác 100% | Thiếu bước đặt tên semantic cho community |

**Kết luận thực dụng về `/graphify`:**
- `/graphify` **rất tốt** để tra nhanh vị trí định nghĩa file/dòng và xem liên kết trực tiếp bậc 1 (`LibraryMuseum.OpenDonationMenu() -> MuseumMenu`, `FishPond.doAction() -> PondQueryMenu`, `GameMenu.GameMenu() -> InventoryPage/CraftingPage/CollectionsPage/PowersTab`).
- **Bắt buộc phải đọc/grep thủ công** khi cần: (1) tìm mọi nơi mở menu qua `Game1.activeClickableMenu = ...`, (2) kiểm chứng chữ ký overload chính xác để viết Harmony patch, (3) đọc thứ tự dựng khung hình trong `Game1._draw` / `renderScreenBuffer`.

---

## Phần 2 — Khảo sát Console Commands & Công cụ sẵn có

### 2.1. Lệnh `debug` có sẵn trong Stardew Valley 1.6.15 (`StardewValley/DebugCommands.cs`)
Stardew Valley tích hợp sẵn **351 hàm lệnh** trong `DebugCommands.DefaultHandlers`, gọi được qua console SMAPI bằng cú pháp `debug <tên_lệnh> [tham_số]` hoặc gọi thẳng từ code C# qua `DebugCommands.TryHandle(string[] command, IGameLogger log = null)` (`DebugCommands.cs:L5870`).

#### Nhóm A — Mở thẳng được UI (19 loại menu/tool trực tiếp, 52 lệnh có chạm UI/dialogue)
| Lệnh `debug` (và alias) | UI mở ra | Mức độ hữu ích cho `Bilingual_items` |
|---|---|---|
| `debug shop <shopId> [owner]` | `ShopMenu` qua `Utility.TryOpenShopMenu(..., forceOpen: true)` | **Rất cao** — mở được `SeedShop`, `Blacksmith`, `Saloon`, `Concessions`, v.v. từ bất kỳ đâu |
| `debug itemquery <query>` (`iq`) | `ShopMenu("DebugItemQuery", ...)` chứa mọi item khớp query | **Rất cao** — dựng shop test với bất kỳ nhóm item nào (giá 0, vô hạn số lượng) |
| `debug ordersboard` (`ob`) / `debug qiboard` (`qb`) | `SpecialOrdersBoard()` / `SpecialOrdersBoard("Qi")` | Trung bình — hữu ích test tên Special Order & phần thưởng |
| `debug showmail <mailId>` | `LetterViewerMenu` | Thấp — chỉ test thư |
| `debug speakto <npc>` (`db`) / `adddialogue` / `speech` | `DialogueBox` hội thoại | Thấp — khác luồng `PlaqueDialogues` của bảo tàng |
| `debug language` | `LanguageSelectionMenu` | Hữu ích khi cần kiểm tra chuyển ngôn ngữ nhanh |
| `debug fish <fishId>` | `BobberBar` (minigame câu cá) | Thấp — mở thanh câu cá chứ không mở thẳng popup cá đã câu |
| `debug dyemenu` / `tailor` / `forge` / `paintbuilding` (`bpm`) / `skinbuilding` (`bsm`) | Các menu chế tác/tòa nhà phụ | Dùng tham chiếu thêm tooltip chung |

#### Nhóm B — Tạo dữ liệu test rất nhanh (nhưng không tự mở UI đích)
- **Túi đồ & Item:** `debug item <id>` (`i`), `debug fuzzyitemnamed` (`fin`), `debug itemnamed` (`in`), `debug fillbackpack` (`fbp`), `debug clear` (`ci`), `debug money <số>`, `debug specialitem <id>`.
- **Quest & Special Order:** `debug quests` (thêm toàn bộ quest trong `Data/Quests` + delivery + slay!), `debug quest <id>`, `debug deliveryquest`, `debug collectquest`, `debug slayquest`, `debug clearquests`, `debug specialorder <id>`, `debug completespecialorders` (`cso`).
- **Crafting & Cooking:** `debug crafting`, `debug cooking`, `debug addallcrafting`.
- **Nhà cộng đồng (Bundle):** `debug junimonote <areaId>` (`jn`), `debug bundle`, `debug allbundles`, `debug resetjunimonotes`, `debug shufflebundles`.
- **Bảo tàng & Ao cá:** `debug museumloot`, `debug newmuseumloot`, `debug clearmuseum`, `debug setupfishpondfarm`, `debug catchallfish`, `debug fishcaught`.
- **Rạp phim & Macro:** `debug movie [movieId] [npc]`, `debug invitemovie`, `debug runmacro <tên>` (`rm`), `debug zoomlevel <số>` (`zl`).

#### Nhóm C — Những UI trọng tâm của `Bilingual_items` mà lệnh `debug` KHÔNG mở được
Đây chính là lý do **bắt buộc phải có Mod phụ Debug**:
- Không mở được `GameMenu` nhảy thẳng vào tab `InventoryPage`, `CraftingPage`, `CollectionsPage` (đủ 5 subtab), `PowersTab` kèm tự động di chuột vào từng ô.
- Không mở được `QuestLog` và bấm vào từng quest/special order để hiện `_objectiveText` (nơi [Optional_QuestLogObjectivePatch.cs](../../Patches/Optional_QuestLogObjectivePatch.cs) hoạt động).
- Không mở được thẳng `JunimoNoteMenu` ở chế độ xem từ túi đồ (`fromGameMenu: true`) hay nhảy vào `singleBundleMenu` để test tooltip nguyên liệu bundle.
- Không mở được `MuseumMenu` (quyên góp/sắp xếp), không kích hoạt được bia bảng cổ vật bảo tàng (`LibraryMuseum.checkAction`), không mở được `GeodeMenu` ở trạng thái đang mở sẵn kho báu.
- Không mở được `CarpenterMenu` (Robin / Wizard), `MasteryTrackerMenu` (tổng quan `-1` và từng cột `0..4`), `PondQueryMenu` (đang có nhiệm vụ đòi vật phẩm), `StorageContainer` (Grange display), `QuestContainerMenu` (Special Order drop box).
- Không đóng băng được `HUDMessage` nhặt item hay popup cá `FishingRod.draw` theo yêu cầu để chụp ảnh.
- Không có lệnh hover chuột theo tọa độ UI, không chụp ảnh BackBuffer/uiScreen, không xuất telemetry chữ/font.

### 2.2. Lệnh SMAPI có sẵn & vị trí của `StardewValley-MCP`
- **SMAPI ConsoleCommands:** `world_freezetime 1` (rất quan trọng để đồng hồ không chạy làm đóng shop hoặc qua ngày khi đang test), `player_add <qualifiedId> [count] [quality]`, `list_items [từ_khóa]`, `reload_i18n`, `world_setday`, `world_setseason`, `world_settime`.
- **`Bilingual_items` đã có:** `bilingual_audit` và `bilingual_quests [active|all]` trong [DiagnosticCommands.cs](../../Integration/DiagnosticCommands.cs).
- **`StardewValley-MCP` đang cài trong dự án:** Hiện có 6 tool đọc state (`query_runtime`, `query_players`, `query_world`, `query_inventory`, `query_ui`, `inspect`) và 16 tool thao tác (`open_menu`, `activate_ui`, `navigate`, `interact`...). Tuy nhiên nó **chỉ phục vụ gameplay/đọc dữ liệu**, không chụp ảnh, không hover tùy ý để bật tooltip, và bị giới hạn chặt bởi đặc tả V1 (`spec/capabilities/manifest.yaml`).
  - **Khuyến nghị:** Giữ nguyên `StardewValley-MCP` cho việc đọc/kiểm tra state save nếu cần, **không nhồi logic test UI vào đó**, mà tách riêng `BilingualItems.DebugHarness`.

---

## Phần 3 — Kiến thức Modding & Phương pháp Test Mod Can Thiệp UI Hiệu Quả

### 3.1. Mô hình Kim tự tháp Test 4 Tầng cho Mod UI (MonoGame + SMAPI + Harmony)

Vì game MonoGame vẽ toàn bộ chữ và menu trực tiếp lên GPU buffer (không có DOM như web để dùng Selenium/Playwright), cộng đồng modding và kỹ thuật test game UI hiện đại áp dụng **4 tầng kết hợp**:

1. **Tầng 1 — Unit Test logic thuần C# (`BilingualItems.Tests`):** Giữ nguyên bộ xUnit hiện có để test phân giải tên, tách chuỗi quest, fallback font, cấu trúc text với tốc độ tính bằng mili-giây.
2. **Tầng 2 — Automated Runtime Telemetry & Log Gate (AI "Đọc"):** Chạy mod thật trong game, kiểm tra `PatchSignatureValidator` (0 patch bị disabled), `bilingual_audit`, `SMAPI-latest.txt` (0 exception/warn mới), kèm telemetry từ trình vẽ (font nào được chọn, kích thước pixel đo được `MeasureString` so với `maxWidth` của khung để bắt tràn khung bằng toán học).
3. **Tầng 3 — Dual-Layer Visual Capture + AI Vision & Pixel Diff (AI "Nhìn"):** Tự động mở lần lượt từng UI, giả lập hover ổn định, chụp **ảnh BackBuffer + ảnh lớp UI thuần**, rồi AI mở từng ảnh xem trực tiếp để bắt lỗi mà log không thể thấy (vỡ dấu tiếng Việt, ký tự ô vuông `□□`, chữ đè icon, lệch dòng, tooltip bị xén ở mép màn hình, tương phản kém). Ngoài ra có thể so sánh pixel ảnh `*_ui.png` với bộ ảnh chuẩn (*Golden Baseline*) để phát hiện hồi quy ngoài ý muốn.
4. **Tầng 4 — Human Smoke Test (Người kiểm sau cùng):** Bạn chỉ cần xem bảng tổng hợp Pass/Fail + thư viện ảnh AI đã chụp sẵn, rồi vào game kiểm tra nhanh cảm giác mượt mà thực tế ở những điểm cần lưu ý.

### 3.2. Phát hiện kỹ thuật cốt lõi từ `Game1.cs`: Chụp 2 lớp đúng thời điểm

Qua kiểm tra trực tiếp [Game1.cs](../../Stardew_decompilers/StardewValley/Game1.cs) (các dòng `L13647–13656`, `L13867`, `L14398–14420`), thứ tự vẽ một khung hình của Stardew Valley `1.6.15` là:
1. Xóa `Game1.game1.uiScreen` (`RenderTarget2D` dùng riêng cho lớp UI).
2. Gọi `this._draw(time, target_screen)` — **SMAPI bắn sự kiện `IDisplayEvents.Rendered` ngay tại `L13867` ở cuối `_draw()`**.
3. Sau đó mới gọi `this.renderScreenBuffer(target_screen)` (`L13655` -> `L14398`) để ghép `target_screen` (thế giới game theo `zoomLevel`) và `this.uiScreen` (giao diện theo `uiScale`) lên BackBuffer chính.

**Hệ quả cực kỳ quan trọng:**
- Nếu chụp `GraphicsDevice.GetBackBufferData()` bên trong `IDisplayEvents.Rendered`, bạn sẽ chụp **trước khi `renderScreenBuffer` chạy**, dẫn đến mất lớp UI hoặc chụp nhầm khung hình cũ!
- **Giải pháp chuẩn:** Dùng Harmony Postfix gắn vào `Game1.renderScreenBuffer(RenderTarget2D)` (chỉ bật cờ `volatile bool _capturePending` đúng 1 frame cần chụp để không ảnh hưởng FPS bình thường) và lưu **song song 2 ảnh**:
  1. **`*_composited.png`:** Từ `GraphicsDevice.GetBackBufferData<Color>()` — đúng nguyên vẹn hình ảnh game hiển thị (bắt buộc cho các bề mặt vẽ trong world layer như popup cá `FishingRod.draw` hoặc hiệu ứng đè nền).
  2. **`*_ui.png`:** Lưu thẳng từ `Game1.game1.uiScreen.SaveAsPng(...)` (khi `uiScreen != null`) — thu được lớp UI thuần 1:1 trên nền trong suốt, chữ cực nét để AI soi dấu tiếng Việt và để so pixel diff không bị nhiễu bởi mây/nước/nhân vật chuyển động.

### 3.3. 4 Quy tắc chống test chập chờn (Flaky UI Tests)
1. **Đợi ổn định 2–3 frame (Frame Settling):** Sau khi mở menu hoặc di chuyển hover, phải chờ 2–3 nhịp `UpdateTicked` rồi mới chụp, để bố cục menu cập nhật xong và `FontStashSharp` kịp bake glyph tiếng Việt vào atlas ngay từ frame đầu.
2. **Khóa con trỏ giả lập (Synthetic Cursor Override):** Game đọc vị trí chuột thật mỗi frame qua `Game1.getMouseX()` / `getMouseY()`. Khi chạy kịch bản test tự động, mod phụ phải tạm ghi đè 2 hàm này về tọa độ tâm ô cần test (trong khối `try/finally` an toàn) và gọi `activeMenu.performHoverAction(x, y)` — nhờ vậy bạn có để chuột thật ở đâu trên Windows thì tooltip vẫn đứng yên đúng ô đang test.
3. **Đóng băng thời gian & Trạng thái tổng hợp an toàn:** Tự động bật đóng băng thời gian trong lúc chạy bộ test; ưu tiên dựng đối tượng giả lập trong RAM (`new FishPond`, `new StorageContainer`, `CarpenterMenu { readOnly = true }`, danh sách `MovieConcession`) để **không làm hỏng file save** nếu bạn có lỡ chạy trên save thật (dù vẫn khuyến nghị dùng save test riêng).
4. **Dọn `Texture2D` ngay sau khi lưu PNG:** Tránh rò rỉ VRAM khi chụp liên tục 20–30 màn hình trong một lần test.

---

## Phần 4 — Kiến trúc Mod phụ Debug (`BilingualItems.DebugHarness`)

### 4.1. Luồng hoạt động tổng thể

```mermaid
flowchart LR
    AI["AI Agent (Antigravity)"] -->|"1. Ghi ipc/request.json"| IPC["DebugHarness File-Queue Watcher"]
    User["Nguoi dung (SMAPI Console)"] -->|"bdbg_suite / bdbg_open"| Cmd["Console Command Router"]
    IPC --> Runner["Scenario Runner (State Machine)"]
    Cmd --> Runner
    Runner -->|"Dung UI + Synthetic Hover + Wait 3 frames"| Game["Stardew Valley 1.6.15 + Bilingual_items"]
    Game -->|"RenderTarget + Postfix renderScreenBuffer"| Capture["Dual PNG Capture (composited + ui)"]
    Game -->|"Optional Read-Only Render Observer"| Telemetry["Telemetry Collector + bilingual_audit"]
    Capture --> Out["test-runs/timestamp/ (PNGs + run_summary.json)"]
    Telemetry --> Out
    Out -->|"2. AI doc JSON + SMAPI-latest.txt + soi PNG"| AI
    AI -->|"3. Bao cao sach loi + Gallery cho nguoi test"| User
```

### 4.2. Ma trận bao phủ toàn bộ 18+ Bề mặt UI của `Bilingual_items`

Mọi bề mặt đã được đối chiếu chữ ký constructor/field thực tế từ `Stardew_decompilers`:

| STT | Bề mặt UI / Patch tương ứng | Cách Mod phụ dựng & mở tức thì (từ bất kỳ đâu) | Trạng thái dữ liệu cần chuẩn bị |
|---|---|---|---|
| 1 | **Inventory Tooltip** (`PipelineA_TooltipPatch`) | `new GameMenu(GameMenu.inventoryTab, false)` + hover ô 0 | Đảm bảo ô 0 có item tên dài/dấu nhiều (vd `(O)74` Prismatic Shard) |
| 2 | **ItemGrabMenu / Rương** (`PipelineA_TooltipPatch`) | `new ItemGrabMenu(testItems, null)` + hover cả rương & túi | Danh sách item mẫu tạo trong RAM |
| 3 | **ShopMenu — Mua & Bán** (`PipelineA` + `Phase3`) | `Utility.TryOpenShopMenu("SeedShop", ..., forceOpen: true)` + hover nút mua & túi đồ bên dưới | Túi đồ người chơi có item bán được |
| 4 | **ShopMenu — MovieConcession** (`Phase3_AdditionalItemSurfacesPatch`) | `new ShopMenu("Concessions", MovieTheater.GetConcessions().Values.Cast<ISalable>().ToList())` | Tự chạy không cần mở khóa Rạp phim! |
| 5 | **CollectionsPage** (`PipelineB_CollectionsPatch`) | `new GameMenu(GameMenu.collectionsTab, false)` + duyệt subtab 0..4 (Nông sản, Cá, Cổ vật, Khoáng sản, Nấu ăn) + hover ô đã mở khóa | Khuyến nghị save test đã mở sẵn vài ô hoặc tạm ghi nhớ `shipped`/`fishCaught` rồi hoàn tác |
| 6 | **JunimoNoteMenu — Tổng & Bundle lẻ** (`PipelineB_JunimoNotePatch`) | `new JunimoNoteMenu(true, 0)` + giả lập mở `singleBundleMenu` + hover ô nguyên liệu | Đọc từ save hoặc bundle khu vực 0 |
| 7 | **MuseumMenu** (`PipelineB_MuseumGeodeStoragePatch`) | `new MuseumMenu(museum.isItemSuitableForDonation)` & `InventoryMenu.highlightNoItems` | Túi có item hiến được hoặc bảo tàng có đồ mẫu |
| 8 | **Bia bảng Bảo tàng** (`LibraryMuseum.checkAction` -> `DialogueBox` + `SpriteText`) | Gọi `museum.checkAction(tileCóCổVật, Game1.viewport, Game1.player)` | Lấy tọa độ key đầu tiên trong `museum.museumPieces` (hoặc đặt tạm mẫu) |
| 9 | **GeodeMenu (Đập đá)** (`PipelineB_MuseumGeodeStoragePatch`) | `new GeodeMenu()` + set `geodeTreasure = ItemRegistry.Create("(O)538")`, `geodeAnimationTimer = 0`, `delayBeforeShowArtifactTimer = 0f` | Không cần chạy tới tiệm rèn hay tốn tiền đập đá |
| 10 | **StorageContainer (Grange)** (`PipelineB_MuseumGeodeStoragePatch`) | `new StorageContainer(testItems, 9, 3)` + hover ô 0 | Danh sách item mẫu trong RAM |
| 11 | **QuestContainerMenu (Drop Box)** (`PipelineB_MuseumGeodeStoragePatch`) | `new QuestContainerMenu(testItems, 3)` + hover ô 0 | Danh sách item mẫu trong RAM |
| 12 | **CraftingPage (Chế tạo & Nấu ăn)** (`PipelineC_CraftingRecipePatch`) | `new CraftingPage(x, y, w, h, cooking: false/true, standaloneMenu: true)` + hover công thức | Save test có sẵn công thức (hoặc `debug addallcrafting`) |
| 13 | **CarpenterMenu (Robin & Wizard)** (`PipelineC_CarpenterMenuPatch`) | `new CarpenterMenu("Robin", Game1.getFarm()) { readOnly = true }` và `"Wizard"` | `readOnly = true` chống sửa nhầm trang trại |
| 14 | **HUDMessage Toast** (`PipelineC_HudMessagePatch`) | `Game1.addHUDMessage(HUDMessage.ForItemGained(item, 1))` + `ForCornerTextbox(...)` | Chụp ngay ở frame thứ 2 khi `transparency == 1f` |
| 15 | **PowersTab** (`Optional_PowersTabPatch`) | `new GameMenu(GameMenu.powersTab, false)` + hover ô Power đầu tiên | Save test có ít nhất 1 Power (hoặc Book) |
| 16 | **QuestLog (Danh sách & Chi tiết)** (`Optional_QuestLogObjectivePatch`) | Nạp 1 Quest thường + 1 Special Order nếu trống, mở `new QuestLog()`, chụp danh sách rồi bấm `questLogButtons[0]` chụp trang mục tiêu | Tự dọn quest tạm sau khi chụp nếu mượn tạm |
| 17 | **FishingRod Popup cá** (`Phase3_AdditionalItemSurfacesPatch`) | Tạm trang bị `FishingRod`, set `lastUser = Game1.player`, `fishCaught = true`, `whichFish = "(O)163"`, `fishSize = 50` -> chụp `*_composited.png` -> hoàn trả tool cũ | Vẽ ở world layer nên **chỉ hiện ở `composited.png`** |
| 18 | **MasteryTrackerMenu** (`Phase3_AdditionalItemSurfacesPatch`) | `new MasteryTrackerMenu(-1)` (tổng quan) và `0..4` (5 kỹ năng) | Chạy mọi lúc không cần ra Hang Tinh Thông |
| 19 | **PondQueryMenu (Ao cá)** (`Phase3_AdditionalItemSurfacesPatch`) | Tạo `new FishPond(Vector2.Zero)` trong RAM với `fishType = "698"`, `neededItem = "(O)68"` -> `new PondQueryMenu(pond)` | Không đụng chạm ao cá thật trên nông trại |
| 20 | **Tương thích phụ (CJB / Better Crafting)** (`Compat_CjbAndBetterCrafting`) | Tự kiểm tra `ModRegistry.IsLoaded(...)`; nếu có thì test thêm, không có thì đánh dấu `skipped` | Tùy chọn |

### 4.3. Mở rộng nhỏ đề xuất cho `Bilingual_items` (tùy bạn duyệt)
- Thêm một **observer hook chỉ-đọc (opt-in)** rất nhỏ vào `BilingualFontRenderer` / `BilingualItemsApi`:
  - Bình thường (người chơi chơi game): biến observer là `null`, chi phí đúng 1 phép kiểm tra `if (Observer != null)` (~0ns).
  - Khi `DebugHarness` đăng ký nhận telemetry: ghi nhận được **từng lần vẽ chữ song ngữ** (`SurfaceTag`, text gốc, text dịch, backend font `XNB`/`BmFont`/`TrueType`, kích thước đo `MeasureString`, tọa độ vẽ, cờ cảnh báo vượt `maxWidth`).
  - Giúp AI không chỉ "nhìn ảnh đoán" mà có **số liệu đo đạc chính xác tới từng pixel**.

---

## Phần 5 — Danh sách việc cần làm & Lộ trình phát triển thêm

### Phase 1 — MVP (Cốt lõi: Chụp được + AI tự chạy được)
- [ ] Cập nhật `Bilingual_items.csproj` (`<DefaultItemExcludes>`) để loại trừ hoàn toàn `tools/**`.
- [ ] Tạo project `tools/BilingualItems.DebugHarness/` (`net6.0`, `ModBuildConfig 4.4.0`, `EnableHarmony = true`, `manifest.json`).
- [ ] Cài đặt `FrameCaptureService`: Harmony Postfix `Game1.renderScreenBuffer(RenderTarget2D)` xuất `*_composited.png` + `*_ui.png` (có dọn `Texture2D`).
- [ ] Cài đặt State Machine `ScenarioRunner` (đóng băng thời gian, đợi 3 frame settle, chạy tuần tự nhiều kịch bản không treo UI).
- [ ] Cài đặt Bộ điều khiển kép: lệnh SMAPI (`bdbg_list`, `bdbg_open`, `bdbg_capture`, `bdbg_suite`, `bdbg_debug`, `bdbg_close`) + File-Queue IPC (`ipc/request.json` -> `run_summary.json`).
- [ ] Triển khai 6 kịch bản MVP: `InventoryTooltip`, `ItemGrabMenu`, `ShopMenu_SeedShop`, `CraftingPage`, `QuestLog`, `HUDMessage`.

### Phase 2 — Phủ kín 18+ Bề mặt & Hover chuẩn xác
- [ ] Hoàn thiện `SyntheticCursorController` (tạm override `Game1.getMouseX`/`getMouseY` trong lúc chạy suite + `performHoverAction` vào tâm `ClickableComponent.bounds`).
- [ ] Triển khai đủ 12+ kịch bản còn lại: `ShopMenu_Concessions`, `CollectionsPage` (5 subtab), `JunimoNoteMenu` (overview + `singleBundleMenu`), `MuseumMenu`, `MuseumPlaque`, `GeodeMenu`, `StorageContainer`, `QuestContainerMenu`, `CarpenterMenu` (Robin + Wizard), `PowersTab`, `FishingRod_FishCaught`, `MasteryTrackerMenu` (-1 và 0..4), `PondQueryMenu`.
- [ ] Bảo toàn trạng thái save: cơ chế backup/restore `CurrentTool`, item/quest tạm thời trong `finally`.

### Phase 3 — Telemetry thông minh & Tự động kiểm lỗi cho AI
- [ ] (Nếu được duyệt) Thêm read-only `IBilingualDiagnosticsApi` / render observer vào `Bilingual_items` để bắt tràn khung (`overflow`), fallback font, missing translation theo từng surface.
- [ ] Tự động chụp snapshot `bilingual_audit` + đếm Error/Warn mới phát sinh trong `SMAPI-latest.txt` gắn thẳng vào `run_summary.json`.
- [ ] (Tùy chọn) Thêm kênh Loopback HTTP `127.0.0.1` có token bảo mật nếu muốn điều khiển tương tác thời gian thực nhanh hơn File-Queue.

### Phase 4 — Ma trận đa cấu hình & So sánh Hồi quy (Golden Master)
- [ ] Hỗ trợ chạy ma trận tự động qua nhiều cấu hình: `uiScale` (`0.75`, `1.0`, `1.25`), ngôn ngữ hiển thị (`vi`, `en`, `zh`, `ja`), chế độ font (`Small`, `Medium`, `Large`).
- [ ] Tạo công cụ so sánh ảnh `*_ui.png` với bộ ảnh gốc đã duyệt (*Golden Baseline*) và tạo ảnh diff đánh dấu vùng thay đổi.
- [ ] Viết script một-lệnh `tools/run-visual-test.ps1` (build -> deploy -> gửi `request.json` -> đợi `run_summary.json` -> kiểm tra điều kiện Pass/Fail) + kịch bản tùy chọn test tương thích CJB Item Spawner / Better Crafting.

---

## Phần 6 — Các điểm cần bạn duyệt trước khi AI thực thi

Nếu bạn duyệt cho AI bắt tay code theo tài liệu kỹ thuật [SPEC_FOR_AI_EXECUTION.md](SPEC_FOR_AI_EXECUTION.md), nhờ bạn chốt nhanh 5 điểm sau (hoặc nói **"duyệt phương án mặc định"**):

1. **Vị trí code mod phụ:** Đặt tại `tools/BilingualItems.DebugHarness/` trong cùng repo (có `DefaultItemExcludes` trong `Bilingual_items.csproj`) — bạn đồng ý chứ?
2. **Mức can thiệp vào `Bilingual_items`:** Có đồng ý thêm một observer hook chỉ-đọc rất nhẹ vào `BilingualFontRenderer` (tắt mặc định, 0 chi phí khi chơi thường) để xuất số liệu đo kích thước font & tràn khung không?
3. **Kênh AI kích hoạt test:** Mặc định dùng **File-Queue (`ipc/request.json`)** (đơn giản, không mở port mạng) ở Phase 1–2, có cần làm thêm HTTP loopback `127.0.0.1` ở Phase 3 không?
4. **Phạm vi triển khai đợt đầu:** Triển khai ngay **Phase 1 + Phase 2** (đủ cả 18+ bề mặt + chụp 2 lớp + File-Queue) hay làm **Phase 1 MVP** trước để test thử quy trình?
5. **Save test cố định:** Bạn có sẵn một save test (có đồ, quest, museum, công thức) để dùng khi chạy tự động không, hay muốn trong kịch bản có thêm bước tự gieo dữ liệu mẫu tạm thời?
