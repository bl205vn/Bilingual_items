# System Design — `BILINGUAL-ITEMS-SDV` (`Bilingual_items`)

- **Protocol:** `reuseforge/1.0`
- **Scope:** Phase 1 (`P-01`) + Phase 2 (`P-02`)

---

## 1. Sơ đồ Kiến trúc Tổng thể (Layered Architecture & Data Flow)

```mermaid
flowchart TD
    subgraph HUD["Stardew 1.6 HUDs (Phase 1 + Phase 2)"]
        P1["Pipeline A: IClickableMenu.drawToolTip + extraItemToShowIndex"]
        P2["Pipeline B: Collections 0-3 / Junimo / Museum / Storage / Geode / PowersTab"]
        P3["Pipeline C: CraftingRecipe / CarpenterMenu / HUDMessage"]
    end

    subgraph RES["Item Resolution & Cross-Language Sources"]
        IR["ItemNameResolver + ItemCacheKey (13 Prefixes, Flavored, Trinkets, WP/FL)"]
        SC["SourceCatalog (SourceId: vanilla:* | pack:*)"]
        T1["Tier 1: RawContentProvider (Isolated ContentManager .xnb)"]
        T2["Tier 2: CpPackScanner (JSONC AdditionalLanguages + content.json + i18n)"]
        T3["Tier 2b: ItemOwnerTracker (Clean-room AssetRequested.Edit -> Owner i18n)"]
        T4["Tier 3: ExternalSourceRegistry (LanguageSources / Names / C# API)"]
    end

    subgraph FONT["Multi-Format Fixed-Role Font Engine"]
        FMT["StructuredTextComposition + RoleSpan"]
        SCOPE["BilingualRenderScope + BilingualStringTracker"]
        PATCH["FontInterceptionPatches (MeasureString / DrawString)"]
        PLAN["BilingualRunPlanner (NFC + Fixed Role Binding + Size Scaling)"]
        F1["XnbSpriteFontHandle (.xnb)"]
        F2["BmFontDiskHandle (.fnt XML/Text + extensionless .png)"]
        F3["TrueTypeFontHandle (.ttf/.otf via FontStashSharp Adapter)"]
    end

    P1 --> IR
    P2 --> IR
    P3 --> IR
    IR --> SC
    SC --> T1
    SC --> T2
    SC --> T3
    SC --> T4

    P1 --> FMT
    P2 --> FMT
    P3 --> FMT
    FMT --> SCOPE
    SCOPE --> PATCH
    PATCH --> PLAN
    PLAN --> F1
    PLAN --> F2
    PLAN --> F3
```

---

## 2. Sơ đồ Luồng Chạy Thực tế & Cộng sinh với `ModNameTooltip`

```mermaid
sequenceDiagram
    actor User
    participant Menu as Game Menu (Inventory/Shop/etc.)
    participant Tip as PipelineA_TooltipPatch
    participant Res as ItemNameResolver
    participant MNT as ModNameTooltip (drawHoverText IL)
    participant FontH as FontInterceptionPatches
    participant Plan as BilingualRunPlanner
    participant Backend as Xnb / BmFont / TrueType Handle

    User->>Menu: Di chuột lên Item
    Menu->>Tip: IClickableMenu.drawToolTip(hoverTitle, hoveredItem)
    Tip->>Res: Resolve(hoveredItem, SecondarySourceId)
    Res-->>Tip: (Primary, Secondary) hoặc null nếu trùng
    Tip->>Tip: Gắn RoleSpan & mở BilingualRenderScope.Begin()
    Tip->>Menu: Chạy drawToolTip -> gọi IClickableMenu.drawHoverText
    Note over Menu,MNT: ModNameTooltip chèn dòng ModName ở dưới boldTitleText bình thường (không đụng hook)
    Menu->>FontH: SpriteFont.MeasureString / SpriteBatch.DrawString
    alt Ngoài BilingualRenderScope
        FontH-->>Menu: Passthrough 100% về MonoGame gốc
    else Trong BilingualRenderScope & chuỗi được track
        FontH->>Plan: Phân đoạn Primary vs Secondary runs (NFC + Size)
        Plan->>Backend: Vẽ Primary bằng Game1 font / Secondary bằng Handle tương ứng
    end
    Tip->>Tip: Postfix / Finalizer gọi ScopeCookie.Dispose()
```

---

## 3. Sơ đồ Lớp & Giao diện Cốt lõi (Core Class & Interface Diagram)

```mermaid
classDiagram
    class ISourceCatalog {
        +GetAvailableSources() IReadOnlyList~SourceDescriptor~
        +TryResolveString(SourceId, asset, key) string?
        +TryResolveFont(SourceId, FontRoleKind) FontDescriptor?
        +Invalidate()
    }
    class IItemOwnerTracker {
        +Initialize(IModEvents)
        +GetOwnerModId(string qualifiedItemId) string?
    }
    class IItemNameResolver {
        +Resolve(Item, SourceId primary, SourceId secondary, bool fallback) BilingualNamePair?
        +ResolveById(string id, string? primary, SourceId secondary, bool fallback) BilingualNamePair?
    }
    class IBilingualFontHandle {
        +int LineSpacing
        +SupportsChar(char ch) bool
        +MeasureString(string text) Vector2
        +DrawString(SpriteBatch, string, Vector2, Color, ...)
    }
    class XnbSpriteFontHandle
    class BmFontDiskHandle
    class TrueTypeFontHandle
    class IBilingualItemsApi {
        +Matches(Item, string query, bool? ignoreDiacritics) bool
        +GetNames(Item) (string, string?)
        +GetSearchTerms(Item) IReadOnlyList~string~
        +GetSecondaryName(string id, string? sourceId) string?
    }

    ISourceCatalog <.. IItemNameResolver
    IItemOwnerTracker <.. ISourceCatalog
    IBilingualFontHandle <|.. XnbSpriteFontHandle
    IBilingualFontHandle <|.. BmFontDiskHandle
    IBilingualFontHandle <|.. TrueTypeFontHandle
    IItemNameResolver <.. IBilingualItemsApi
```

---

## 4. Chi tiết Thiết kế Kỹ thuật các Điểm Trọng yếu

1. **JSONC Content Patcher Scanner (`CpPackScanner`):**
   - Dùng `System.Text.Json.JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }` để đọc `manifest.json` và `content.json` (đáp ứng cấu trúc JSONC thực tế của `Kou.ViethoaSV` và `ELL.StardewValleyTHAI`).
   - Quét các entry `Data/AdditionalLanguages`, `Strings/Objects`, `Strings/1_6_Strings`, `Strings/BigCraftables`, `Strings/Weapons`, `Strings/Furniture`, `Strings/Tools`, `Strings/Pants`, `Strings/Shirts`, `Strings/StringsFromCSFiles`, `Data/Objects`, `Data/Boots`, `Data/hats`, `Data/Trinkets`, `Data/Powers`, và `Fonts/*`.
   - Kiểm tra an ninh mọi đường dẫn tệp qua `Path.GetFullPath(...)` bắt buộc nằm trong `ContentRoot` của pack.
2. **Đĩa BMFont Loader (`BmFontDiskHandle`):**
   - Khắc phục lỗi `CustomBitmapFont.cs` cũ: đọc file `.fnt` trực tiếp từ đĩa (`File.ReadAllText`) thay vì `Game1.content.Load<XmlSource>`.
   - Hỗ trợ cả định dạng **XML** (`<font><pages><page file="Thai_0"/></pages>...`) lẫn **text AngelCode** (`info`/`common`/`page`/`char`). Khi tên trang thiếu phần mở rộng, tự kiểm tra `.png` trên cùng thư mục / `Fonts/`.
3. **TrueType Backend (`TrueTypeFontHandle`):**
   - Sử dụng `FontStashSharp` + `StbTrueTypeSharp` (`netstandard2.0`, `Zlib`/`MIT`). Viết `StardewFontStashRenderer : IFontStashRenderer2` trực tiếp gọi `SpriteBatch.Draw(...)` để không cài `FontStashSharp.MonoGame` (tránh đụng `MonoGame.Framework.dll 3.8.0.1641`).
4. **Cỡ chữ dòng phụ & Đóng gói chuỗi theo HUD:**
   - Tiêu đề Tooltip (`Pipeline A`) & `CarpenterMenu` (`68px`/hàng): xếp 2 dòng, hỗ trợ `SecondaryFontSize` (`SmallFont` hoặc `DialogueFont`).
   - Vùng chật (`CraftingRecipe` nguyên liệu `36px`/hàng, `HUDMessage`, `JunimoNoteMenu`, `MuseumMenu`, `GeodeMenu`): ghép `Chính (Phụ)`, tự đo bề rộng qua `IBilingualFontHandle.MeasureString` và cắt ngắn thêm `...` nếu vượt giới hạn.
