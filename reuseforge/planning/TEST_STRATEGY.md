# Test Strategy — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`
- **Target Verification Layers:** 4 tầng độc lập

## 1. Tầng 1: Pure Headless Unit Tests (`xUnit`, chạy qua `dotnet test`)
- **Sources:** Parse `SourceId`, chặn `..` traversal, `CpPackScanner` đọc JSONC mẫu có comment `//` và dấu phẩy thừa, giải token `{{i18n:...}}`.
- **Resolver:** 13 tiền tố item, `Wallpaper`/`Flooring`, `Flavored` (`Wine`, `Jelly`, `Pickles`, `Honey`, `Juice`, `Roe`, `Aged Roe`, `Bait`, `Dried Fruit`, `Dried Mushroom`, `Smoked Fish` + `Lexicon.makePlural`), `Tools`, 8 màu `FrogEgg` + `PerfectIceRod` + `MagicQuiver`, khử trùng khi tên chính == tên phụ.
- **Fonts & Planner:** Chuẩn hóa Unicode NFD -> NFC, Fixed Role Binding khi ASCII trùng bảng chữ cái, `SecondaryFirst` invariance, kích thước dòng phụ (`SmallFont` vs `DialogueFont`), chống đệ quy `IsMeasuring`/`IsRendering`, `ScopeCookie` `Finalizer`.
- **Search & Formatting:** `SearchMatcher` (`đ`/`Đ`->`d`/`D`), `CollectionsPage` Tabs 0–3 formatting + giữ `"???"`, `CraftingRecipe` & `HUDMessage` width clamping (`...`).

## 2. Tầng 2: Real-Asset Offline Smoke Tests (Không cần mở game)
- Đọc `.xnb` thật của Stardew Valley 1.6 (`Content/Strings/Objects*.xnb`, `Content/Data/*.xnb`) qua `RawContentProvider` độc lập.
- Đọc gói thật `E:\SteamLibrary\steamapps\common\Stardew Valley\Mods\Stardew Valley Viethoa` (`_vi.xnb`, JSONC `content.json`, `i18n/vi.json`).
- Đọc gói thật `E:\SteamLibrary\steamapps\common\Stardew Valley\Mods\Stardew Valley - THAI` (`Thai.fnt` XML + `<page file="Thai_0"/>` thiếu đuôi `.png`, JSONC `content.json`).
- Nạp & đo một tệp `.ttf` mẫu bằng `TrueTypeFontHandle` (`FontStashSharp`).

## 3. Tầng 3: Harmony Reflection Boundary Tests
- Kiểm tra toàn bộ tên lớp, overload chữ ký phương thức và field private/public (`IClickableMenu.drawToolTip`, `drawHoverText`, `CollectionsPage.createDescription`, `JunimoNoteMenu.ingredientList`, `MuseumMenu.hoverText`, `StorageContainer`, `QuestContainerMenu`, `GeodeMenu`, `CraftingRecipe.drawRecipeDescription`, `CarpenterMenu.ingredients`, `HUDMessage.ForItemGrab`, `PowersTab`) khớp 100% với `Stardew Valley.dll 1.6.15.24356`.

## 4. Tầng 4: In-Game Live Verification (SMAPI + `StardewValley-MCP` + `CJBItemSpawner`)
- Chạy live với cặp chéo: `Viethoa ↔ en`, `THAI ↔ en`, `Viethoa ↔ THAI`, `en (vanilla) ↔ pack`.
- Kiểm tra trực quan cùng `ModNameTooltip`, `ThaiFontAdjuster`, `GenericModConfigMenu` tại 720p & 1080p trên tất cả HUD Phase 1 + Phase 2.
