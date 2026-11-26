# System Architecture — `BILINGUAL-ITEMS-SDV` (`Bilingual_items`)

- **Protocol:** `reuseforge/1.0`
- **Stage:** `ARCHITECTURE_PROPOSED` (Pending Gate B Approval)
- **Scope:** Phase 1 + Phase 2 (Item-Centric Bilingual SMAPI Mod for Stardew Valley 1.6.15.24356)
- **Target Runtime:** `.NET 6.0`, `SMAPI 4.x`, `Lib.Harmony 2.4.3`, `MonoGame 3.8.0.1641`, `FontStashSharp` + `StbTrueTypeSharp` (`netstandard2.0`), `BmFont.dll` (`Private=false`)

---

## 1. Kiến trúc tổng thể & Luồng dữ liệu (Architecture & Data Flow)

```mermaid
flowchart TD
    UI["Stardew 1.6 HUDs (Phase 1 + Phase 2)"] --> P1["Pipeline A: IClickableMenu.drawToolTip + extraItemToShowIndex"]
    UI --> P2["Pipeline B: Collections 0-3 / Junimo / Museum / Storage / Geode / PowersTab"]
    UI --> P3["Pipeline C: CraftingRecipe / CarpenterMenu / HUDMessage"]

    P1 --> RES["IItemNameResolver + ItemCacheKey"]
    P2 --> RES
    P3 --> RES

    RES --> CAT["ISourceCatalog (SourceId: vanilla:* | pack:*)"]
    CAT --> T1["Tier 1: RawContentProvider (Isolated ContentManager .xnb)"]
    CAT --> T2["Tier 2: CpPackScanner (JSONC Data/AdditionalLanguages + i18n + Fonts)"]
    CAT --> T3["Tier 2b: ItemOwnerTracker (Clean-room AssetRequested.Edit -> Owner i18n)"]
    CAT --> T4["Tier 3: ExternalTranslationRegistry (LanguageSources / Names / C# API)"]

    P1 --> FMT["IBilingualTextFormatter (StructuredTextComposition + RoleSpan)"]
    P2 --> FMT
    P3 --> FMT

    FMT --> SCOPE["BilingualRenderScope + BilingualStringTracker"]
    SCOPE --> HFONT["FontInterceptionPatches (SpriteFont.MeasureString / SpriteBatch.DrawString)"]
    HFONT --> PLAN["BilingualRunPlanner (NFC + Fixed Role Fonts + Size Ratio)"]
    PLAN --> F1["XnbSpriteFontHandle (.xnb)"]
    PLAN --> F2["BmFontDiskHandle (.fnt XML/Text + .png)"]
    PLAN --> F3["TrueTypeFontHandle (.ttf/.otf via FontStashSharp Adapter)"]
```

---

## 2. Cấu trúc Project & Namespace đề xuất

```text
Bilingual_items/
├── Bilingual_items.csproj                 # net6.0, ModBuildConfig 4.4.0, Harmony 2.4.3, FontStashSharp, BmFont(Private=false)
├── manifest.json                          # UniqueID: GiaHung.BilingualItems
├── ModEntry.cs                            # Lifecycle, PatchSignatureValidator, Event hooks, Console command
├── ModConfig.cs                           # Primary/Secondary SourceId, SecondaryFirst, FontSizeMode, Per-HUD toggles
├── PublicApi/
│   ├── IBilingualItemsApi.cs              # Stable public mod API
│   └── BilingualItemsApi.cs
├── Core/
│   ├── Sources/
│   │   ├── SourceId.cs                    # Parsed ID: vanilla:default, vanilla:en..hu, pack:<UniqueID>[:lang]
│   │   ├── SourceCatalog.cs               # Enumerates & caches all primary/secondary sources
│   │   ├── RawContentProvider.cs          # Isolated ContentManager for Content/ .xnb
│   │   ├── CpPackScanner.cs               # JSONC scanner for Data/AdditionalLanguages, content.json, i18n, Fonts
│   │   ├── ItemOwnerTracker.cs            # Clean-room AssetRequestedEventArgs.Edit tracker (no Krafs.Publicizer)
│   │   └── ExternalSourceRegistry.cs      # LanguageSources / Names + '..' path containment guard
│   ├── Resolution/
│   │   ├── ItemCacheKey.cs                # QualifiedItemId + Flavored + UpgradeLevel + Trinket variant key
│   │   ├── ItemNameResolver.cs            # 13 prefixes, Wallpaper/Flooring, Flavored+Lexicon, Tools, Trinkets
│   │   ├── PowerNameResolver.cs           # Data/Powers lookup for optional PowersTab
│   │   └── SearchMatcher.cs               # Unicode FormD + Vietnamese 'đ'/'Đ' -> 'd'/'D'
│   └── Fonts/
│       ├── IBilingualFontHandle.cs        # Unified MeasureString / DrawString / LineSpacing / SupportsChar
│       ├── XnbSpriteFontHandle.cs         # Wraps MonoGame SpriteFont
│       ├── BmFontDiskHandle.cs            # Disk XML & text .fnt + extensionless .png page loader -> atlas SpriteFont
│       ├── TrueTypeFontHandle.cs          # FontStashSharp + StbTrueTypeSharp + custom IFontStashRenderer2
│       ├── BilingualFontManager.cs        # Role-bound font cache, size scaling, one-time missing glyph warnings
│       ├── StructuredTextComposition.cs   # Primary/Secondary RoleSpan metadata across line-wrapping
│       ├── BilingualRunPlanner.cs         # NFC normalization + per-line font run segmentation
│       ├── BilingualRenderScope.cs        # Thread-safe Reference Cookie + Interlocked.Exchange scope
│       ├── BilingualStringTracker.cs      # Tracked bilingual strings & render tokens
│       └── BilingualFontRenderer.cs       # ThreadLocal recursion-guarded Measure/Draw dispatcher
├── Patches/
│   ├── PatchSignatureValidator.cs         # Startup reflection check; graceful per-patch disable
│   ├── FontInterceptionPatches.cs         # Scoped MeasureString & DrawString overloads (passthrough when inactive)
│   ├── PipelineA_TooltipPatch.cs          # IClickableMenu.drawToolTip + extraItemToShowIndex barter block
│   ├── PipelineB_CollectionsPatch.cs      # CollectionsPage Tabs 0-3 ONLY (Tab 4 runs via Pipeline A)
│   ├── PipelineB_JunimoNotePatch.cs       # JunimoNoteMenu ingredientList (preserves canReadJunimoText '???')
│   ├── PipelineB_MuseumGeodeStoragePatch.cs # MuseumMenu, StorageContainer, QuestContainerMenu, GeodeMenu
│   ├── PipelineC_CraftingRecipePatch.cs   # CraftingRecipe.drawRecipeDescription ingredients (compact + clamp)
│   ├── PipelineC_CarpenterMenuPatch.cs    # CarpenterMenu ingredients (2-line in 68px row)
│   ├── PipelineC_HudMessagePatch.cs       # HUDMessage.ForItemGrab pickup toast (compact + clamp)
│   ├── Optional_PowersTabPatch.cs         # PowersTab (GMCM-gated, preserves '???')
│   └── Compat_CjbAndBetterCrafting.cs     # Soft reflection hooks for CJBok.ItemSpawner & leclair.bettercrafting
├── Integration/
│   ├── IGenericModConfigMenuApi.cs        # Standard MIT interface
│   ├── GmcmRegistrar.cs
│   └── DiagnosticCommands.cs              # 'bilingual_audit' SMAPI command
└── tests/
    └── BilingualItems.Tests/              # Pure headless net6.0 xUnit suite (excluded from Release ZIP)
```

---

## 3. Hợp đồng giao diện lõi (Core C# Contracts)

```csharp
public readonly record struct SourceId(string Kind, string Identifier, string? LanguageCode)
{
    public static readonly SourceId VanillaDefault = new("vanilla", "default", null);
    public static SourceId Vanilla(string lang) => new("vanilla", lang, lang);
    public static SourceId Pack(string uniqueId, string? lang = null) => new("pack", uniqueId, lang);
}

public interface ISourceCatalog : IDisposable
{
    IReadOnlyList<SourceDescriptor> GetAvailableSources();
    string? TryResolveString(SourceId source, string assetName, string key);
    FontDescriptor? TryResolveFont(SourceId source, FontRoleKind role);
    void Invalidate();
}

public interface IItemOwnerTracker
{
    void Initialize(IModEvents events);
    string? GetOwnerModId(string qualifiedItemId);
}

public interface IItemNameResolver
{
    BilingualNamePair? Resolve(Item item, SourceId primaryOverrideOrCurrent, SourceId secondarySource, bool allowDefaultFallback);
    BilingualNamePair? ResolveById(string qualifiedOrRawId, string? primaryDisplayName, SourceId secondarySource, bool allowDefaultFallback);
}

public interface IBilingualFontHandle : IDisposable
{
    int LineSpacing { get; }
    bool SupportsChar(char ch);
    Vector2 MeasureString(string text);
    void DrawString(SpriteBatch batch, string text, Vector2 position, Color color,
        float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth);
}
```

---

## 4. Cơ chế Nạp dữ liệu Chéo & Hỗ trợ Mọi Ngôn ngữ (Hybrid 3-Tier)

1. **Định danh nguồn tách biệt (`SourceId`):**
   - Phân biệt rõ `vanilla:default`, 12 ngôn ngữ gốc `vanilla:en`..`vanilla:hu`, và từng gói mod phát hiện được `pack:<UniqueID>[:<Lang>]` (ví dụ `pack:Kou.ViethoaSV:vi`, `pack:ELL.StardewValleyTHAI:th`, hoặc một pack `en` tùy chỉnh).
   - Cho phép chọn bất kỳ `SourceId` nào làm ngôn ngữ phụ (kể cả ghép chéo `Custom Primary ↔ Vanilla Secondary`, `Vanilla Primary ↔ Custom Secondary`, `Custom A ↔ Custom B`, hoặc `pack:...en ↔ vanilla:en`).
2. **Quét Pack Content Patcher (`CpPackScanner`):**
   - Đọc tất cả thư mục mod qua `Helper.ModRegistry.GetAll()` có `ContentPackFor == Pathoschild.ContentPatcher`.
   - Parse `content.json` bằng `System.Text.Json` với `JsonCommentHandling.Skip` và `AllowTrailingCommas = true` (bắt buộc vì `Kou.ViethoaSV` và `ELL.StardewValleyTHAI` đều dùng JSONC).
   - Trích xuất:
     - Các mục `EditData` nhắm tới `Data/AdditionalLanguages` (lấy `LanguageCode`, `SmallFontLineSpacing`, `UseLatinFont`).
     - Các mục `Load`/`EditData` nhắm tới `Strings/Objects`, `Strings/1_6_Strings`, `Strings/BigCraftables`, `Strings/Weapons`, `Strings/Furniture`, `Strings/Tools`, `Strings/Pants`, `Strings/Shirts`, `Strings/StringsFromCSFiles`, `Data/Objects`, `Data/Boots`, `Data/hats`, `Data/Trinkets`, `Data/Powers`, và `Fonts/SmallFont`, `Fonts/SpriteFont1`.
     - Giải mã token cơ bản `{{i18n:...}}` từ `i18n/{lang}.json` + `i18n/default.json` và token `{{Target}}` / đường dẫn trong `assets/` (kiểm tra chặn thoát thư mục `..`).
3. **Truy vết Item của Mod thứ ba (`ItemOwnerTracker` — Clean-room `EXTRACT_CONCEPT` từ `ModNameTooltip`):**
   - Không dùng `Krafs.Publicizer` và không chép code MPL-2.0.
   - Đăng ký `Content.AssetRequested` ở ưu tiên cuối/theo dõi thay đổi keys trên 13 data asset (`Data/Objects`, `BigCraftables`, `Furniture`, `Weapons`, `Boots`, `hats`, `Mannequins`, `Pants`, `Shirts`, `Tools`, `Trinkets`, `Data/Wallpapers` / `Data/Floors`, `CraftingRecipes`, `CookingRecipes`) kết hợp `ModRegistry` để ghi nhận `QualifiedItemId -> OwnerModUniqueId`.
   - Khi fallback tìm tên phụ cho modded item, nếu pack phụ không dịch mod đó, hệ thống thử đọc `i18n/{secondaryLang}.json` (hoặc `i18n/default.json`) trực tiếp trong thư mục mod chủ.
4. **Chuỗi Fallback xác định (`REQ-F-003`):**
   - `Primary`: Lấy từ runtime `Item.DisplayName` (hoặc `SourceId` ghi đè nếu bật).
   - `Secondary`: `External Names API / CP Override` -> `Selected Secondary SourceId` -> `Owner Mod i18n` -> `vanilla:default` (nếu người dùng bật tùy chọn fallback).
   - Nếu `Normalize(Primary) == Normalize(Secondary)` -> trả về `null` (chỉ hiện 1 lần, không lặp).

---

## 5. Kiến trúc Font 3 Định dạng & Render Coexistence

| Định dạng | Nguồn ví dụ | Backend xử lý | Điểm xử lý đặc thù |
| :--- | :--- | :--- | :--- |
| **`.xnb`** | Vanilla 12 ngôn ngữ, `Kou.ViethoaSV` | `XnbSpriteFontHandle` | Nạp qua `ContentManager` độc lập (`RawContentProvider`), không chạm `LocalizedContentManager.localizedAssetNames`. |
| **`.fnt` + `.png`** | `ELL.StardewValleyTHAI` (`Thai.fnt` + `Thai_0.png`) | `BmFontDiskHandle` | Đọc file `.fnt` trực tiếp từ đĩa (hỗ trợ cả XML `<font>` lẫn AngelCode text `info`/`common`/`char`). Nếu `<page file="Thai_0"/>` thiếu đuôi, tự thử `.png`. Vẽ từng glyph lên atlas `Texture2D` -> tạo `SpriteFont` (tái sử dụng thuật toán đóng atlas đã kiểm chứng của `CustomBitmapFont.cs`). |
| **`.ttf` / `.otf`** | Các pack Custom Language dùng font TrueType hiện đại | `TrueTypeFontHandle` | Dùng `FontStashSharp` (`Zlib`) + `StbTrueTypeSharp` (`MIT/PD`) với một `IFontStashRenderer2` adapter nhỏ vẽ thẳng vào `SpriteBatch` hiện hành của Stardew (không cài `FontStashSharp.MonoGame`, tránh đụng `MonoGame.Framework.dll 3.8.0.1641`). |

- **Role Binding & Size Ratio:** Văn bản sau khi ghép mang metadata `RoleSpan` (Primary vs Secondary). Khi `SecondaryFontSize == SmallFont` trên dòng tiêu đề `dialogueFont`, `BilingualRunPlanner` chọn biến thể font nhỏ (hoặc scale tương ứng cho `.ttf`), giúp dòng phụ gọn mắt giống `ModNameTooltip` nhưng vẫn tách font an toàn theo vai trò.
- **Coexistence với `ModNameTooltip`:** Không cài IL Transpiler lên `IClickableMenu.drawHoverText`. `ModNameTooltip` đo & vẽ dòng tên mod phía dưới `boldTitleText`; `Bilingual_items` chỉ chèn dòng phụ vào `boldTitleText` trước khi `drawHoverText` chạy và bật `BilingualRenderScope` nên hai mod cộng sinh hoàn toàn.

---

## 6. Ma trận Harmony Patches (Phase 1 + Phase 2)

| Nhóm | Target Method (Stardew 1.6.15) | Vị trí gốc đã xác minh | Loại Hook & Hành vi | Quy tắc chống rò rỉ & Spoiler |
| :--- | :--- | :--- | :--- | :--- |
| **Font Core** | `SpriteFont.MeasureString` (2) & `SpriteBatch.DrawString` (6) | MonoGame runtime | `Prefix` | Passthrough `return true` tức thì nếu `!BilingualRenderScope.IsActive` |
| **Phase 1 - A** | `IClickableMenu.drawToolTip` | `IClickableMenu.cs:996` | `Prefix/Postfix/Finalizer` | Format 2 dòng `hoverTitle` cho `hoveredItem`; bảo toàn ` xN`, `(Recipe)`; mở `BilingualRenderScope` |
| **Phase 1 - A (Barter)** | `IClickableMenu.drawHoverText` (2 overloads) | `IClickableMenu.cs:1024,1031,1389` | `Prefix/Postfix/Finalizer` | Nếu `extraItemToShowIndex != null` (Shop barter): giải tên song ngữ item đổi kèm theo hoặc track vào scope |
| **Phase 2 - B** | `CollectionsPage.createDescription(string id)` | `CollectionsPage.cs:696,871` | `Postfix` | **Chỉ Tabs 0–3**; giữ nguyên mô tả, số lượng, giá, và `"???"`. Loại bỏ hoàn toàn Tabs 5–7 |
| **Phase 2 - B** | `JunimoNoteMenu.performHoverAction` / `draw` | `JunimoNoteMenu.cs:1278,1471,1600` | `Prefix/Postfix/Finalizer` | Chỉ xử lý `ingredientList` item hover; nếu chưa có `canReadJunimoText` thì giữ `"???"` |
| **Phase 2 - B** | `MuseumMenu.draw` / `performHoverAction` | `MuseumMenu.cs:474-476` | `Prefix/Postfix/Finalizer` | Chuyển `hoverText` tên item thành dạng gọn `Chính (Phụ)` trong scope (bảo vệ `holdingMuseumPiece`) |
| **Phase 2 - B** | `StorageContainer.draw` & `QuestContainerMenu.draw` | `StorageContainer.cs:221`, `QuestContainerMenu.cs:215` | `Prefix/Postfix/Finalizer` | Format `hoverText` / `descriptionTitle` khi là tên item |
| **Phase 2 - B** | `GeodeMenu.draw` | `GeodeMenu.cs:504-513` | `Prefix/Postfix/Finalizer` | Format `hoverText` kho báu vừa đập (`geodeTreasure`) |
| **Phase 2 - C** | `CraftingRecipe.drawRecipeDescription` | `CraftingRecipe.cs:516-560` | `Prefix/Postfix/Finalizer` | Scoped intercept `getNameFromIndex` / chuỗi nguyên liệu -> `Chính (Phụ)` đo & cắt `...` theo chiều rộng box |
| **Phase 2 - C** | `CarpenterMenu.draw` | `CarpenterMenu.cs:1371-1382` | `Prefix/Postfix/Finalizer` | Thay thế chuỗi vẽ từng nguyên liệu `i.DisplayName` bằng 2 dòng trong khoảng 68px mỗi hàng |
| **Phase 2 - C** | `HUDMessage.ForItemGrab(Item item)` | `HUDMessage.cs:88-90` | `Postfix` | Gắn chuỗi song ngữ gọn `Chính (Phụ)` (clamp chiều rộng) và đánh dấu track cho `HUDMessage.draw` |
| **Optional** | `PowersTab.performHoverAction` | `PowersTab.cs` | `Postfix` | Chỉ chạy khi `ModConfig.EnablePowersTab == true`; giữ nguyên `"???"` |
| **Compat** | `CJBok.ItemSpawner` & `leclair.bettercrafting` | Runtime reflection | Optional `Patch` | Không phụ thuộc DLL lúc build; bỏ qua êm nếu không cài |

---

## 7. Kiểm thử & Xác minh (Verification Seams)

1. **Offline Headless (`xUnit`, chạy qua `dotnet test` không cần game):**
   - Kiểm tra 13 loại item + `Wallpaper`/`Flooring` + `Flavored` + `Trinkets` trên asset `.xnb` thật (12 ngôn ngữ + `Viethoa`) và `.fnt` thật (`ELL.StardewValleyTHAI/Thai.fnt`), cùng file `.ttf` mẫu qua `FontStashSharp`.
   - Kiểm tra `CpPackScanner` trên cấu trúc JSONC thật của `Kou.ViethoaSV` và `ELL.StardewValleyTHAI`.
   - Kiểm tra Reflection Signature của toàn bộ các điểm Harmony hook đối chiếu trực tiếp với `Stardew Valley.dll 1.6.15.24356`.
2. **In-Game Live Verification (SMAPI + `StardewValley-MCP` + `CJBItemSpawner`):**
   - Test chéo cặp: `Viethoa ↔ en`, `THAI ↔ en`, `Viethoa ↔ THAI`, `en (vanilla) ↔ pack`.
   - Kiểm tra trực quan toàn bộ HUD Phase 1 + Phase 2 cùng `ModNameTooltip`, `ThaiFontAdjuster`, `GenericModConfigMenu`.
