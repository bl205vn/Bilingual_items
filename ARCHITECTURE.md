# Bilingual Items — Architecture Guide

> Concise developer onboarding map for **Bilingual Items** (Stardew Valley `1.6.15` / SMAPI `4.x` / `.NET 6.0` / `Lib.Harmony 2.4.3`).
> The mod renders bilingual primary + secondary item, recipe, and power names **at draw time** without mutating game assets or save data.

---

## 1. End-to-End Runtime Flow

```text
[ModEntry.Entry]
  ├── ItemOwnerTracker + SourceCatalog (CpPackScanner, RawContentProvider, ExternalSourceRegistry)
  ├── ItemNameResolver + PowerNameResolver (primary <-> secondary + VanillaEnglish fallback)
  ├── BilingualFontManager (XnbSpriteFontHandle [.xnb] + BmFontDiskHandle [.fnt])
  ├── Configure(...) on all patch classes & DiagnosticCommands
  ├── PatchSignatureValidator.ApplyValidatedPatches(...)
  │     └── 37 Harmony descriptors = 11 font/tooltip + 26 menu/HUD/hover/label hooks
  └── OnGameLaunched: CjbItemSpawnerPatch, BetterCraftingPatch, GmcmRegistrar

[Frame Draw Path]
  ├── Bridge A: SpriteFont / SpriteBatch Interception
  │     UI Patch Prefix ──▶ Resolve pair + build StructuredTextComposition
  │         ──▶ BilingualRenderScope.Begin() + RegisterScopedSubstitution(vanilla, comp)
  │         ──▶ Vanilla calls SpriteFont.MeasureString / SpriteBatch.DrawString
  │         ──▶ FontInterceptionPatches (8 hooks)
  │         ──▶ BilingualFontRenderer ──▶ BilingualRunPlanner (+ RubyOverhangLayout)
  │         ──▶ Patch Postfix / Finalizer disposes ScopeCookie
  │
  └── Bridge B: SpriteText Interception
        Menu Patch Prefix ──▶ SpriteTextInterceptContext.BeginScope(entries) [or MuseumPlaquePatch.ActivePlaque]
            ──▶ Vanilla calls SpriteText.drawString
            ──▶ SpriteTextPatch (1 hook) ──▶ TryIntercept / MuseumPlaquePatch.TryDrawActivePlaque
            ──▶ SpriteTextInterceptContext.DrawCompositionAt ──▶ Bridge A (BilingualRenderScope)
            ──▶ Patch Postfix / Finalizer disposes intercept scope
```

### How the Scope Bridges Work
1. **Hover & String-Tagged Surfaces** (`CollectionsPatch`, `JunimoNotePatch`, `BilingualStringTracker`): `Postfix` resolves items and attaches metadata/substitutions tracked safely across the frame until drawn in `TooltipPatch` or `FontInterceptionPatches`.
2. **Scoped `SpriteFont` Surfaces (`BilingualRenderScope`)**: `Prefix` opens a thread-local scope, registers exact `vanillaText -> StructuredTextComposition` entries, lets vanilla call `MeasureString`/`DrawString` through `FontInterceptionPatches` -> `BilingualFontRenderer` -> `BilingualRunPlanner` (with `RubyOverhangLayout` resolving ruby overhang and multi-token collisions), and cleans up in `Postfix` / `Finalizer`.
3. **Scoped `SpriteText` Surfaces (`SpriteTextInterceptContext` + `SpriteTextPatch`)**: `Prefix` registers bounded row/header handlers keyed by expected text/coordinates; the single `SpriteText.drawString` hook in `SpriteTextPatch` short-circuits matched calls and draws bilingual rows cleanly using `SpriteTextInterceptContext.DrawCompositionAt(...)`.

---

## 2. Directory Layering & Dependency Rule

```text
ModEntry.cs / ModConfig.cs          SMAPI lifecycle, config persistence & migration, cache invalidation
├── Core/
│   ├── Sources/                    CP pack scanner, raw content reader, mod ownership tracking, SourceCatalog
│   ├── Resolution/                 Cached bilingual item/power name resolution, diacritic-insensitive SearchMatcher
│   └── Fonts/                      Multi-backend font handles (.xnb/.fnt), render scopes, composition & ruby planners
├── Patches/                        Flat directory of 37 validated Harmony hooks + 2 soft mod-compat patches
├── Integration/                    GMCM UI registration (GmcmRegistrar) & console commands (bilingual_audit / bilingual_quests)
├── PublicApi/                      Cross-mod read-only & diagnostic override API (IBilingualItemsApi)
├── tests/BilingualItems.Tests/     199 xUnit unit & signature-validation tests
└── tools/BilingualItems.DebugHarness/ Automated SMAPI scenario runner + UI screenshot/hash harness
```

**Strict One-Way Dependency Rule (`Patches -> Core`)**:
- `Patches/`, `Integration/`, and `PublicApi/` depend one-way on `Core/`.
- `Core/` **never** references `Patches/`, `Integration/`, `PublicApi/`, or `ModEntry`.
- Within `Core/Fonts/`, layout helpers keep clean one-way edges (`BilingualRunPlanner -> RubyOverhangLayout`, `QuestRubyTextLayout -> ItemNameInTextLayout`).
- Within `Patches/`, the graph is strictly **acyclic**: shared tooltip title composition (`TooltipCompositionBuilder.cs`), pending description-only hover titles (`DescriptionOnlyHoverContext.cs`), and flat utilities (`PatchHelpers.cs`) sit below UI patch hooks without mutual cycles.

---

## 3. Quick Screen / Feature Lookup

| Screen or Feature | File(s) to Open |
| :--- | :--- |
| Standard tooltips & hover box sizing | `Patches/TooltipPatch.cs`, `Patches/TooltipCompositionBuilder.cs` |
| Tooltip barter requirements & Y clamping | `Patches/TooltipBarterHelper.cs` |
| Shared flat patch helpers (`FieldRef`, NFC, font measure) | `Patches/PatchHelpers.cs` |
| `SpriteFont` / `SpriteBatch` hooks (`8` descriptors) | `Patches/FontInterceptionPatches.cs`, `Core/Fonts/BilingualFontRenderer.cs` |
| Multi-font line layout & True Ruby overhang solver | `Core/Fonts/BilingualRunPlanner.cs`, `Core/Fonts/RubyOverhangLayout.cs` |
| `SpriteText.drawString` hook & intercept bridge | `Patches/SpriteTextPatch.cs`, `Core/Fonts/SpriteTextInterceptContext.cs` |
| Collections page (`CollectionsPage`) | `Patches/CollectionsPatch.cs` |
| Community Center bundles (`JunimoNoteMenu`) | `Patches/JunimoNotePatch.cs` |
| Museum, Geode Crusher & containers (`MuseumMenu`, `GeodeMenu`, `StorageContainer`, `QuestContainerMenu`) | `Patches/MuseumGeodeStoragePatch.cs`, `Patches/DescriptionOnlyHoverContext.cs` |
| Museum shelf plaque typewriter (`LibraryMuseum`, `DialogueBox`) | `Patches/MuseumPlaquePatch.cs` |
| Crafting & cooking ingredients (`CraftingRecipe`) | `Patches/CraftingRecipePatch.cs` |
| Robin & Wizard building ingredients (`CarpenterMenu`) | `Patches/CarpenterMenuPatch.cs` |
| Item pickup HUD toast (`HUDMessage`) | `Patches/HudMessagePatch.cs` |
| Special Items & Powers tab (`PowersTab`) | `Patches/PowersTabPatch.cs` |
| Quest log & special order objectives (True Ruby) | `Patches/QuestLogObjectivePatch.cs`, `Patches/QuestObjectiveExtractor.cs`, `Core/Fonts/QuestRubyTextLayout.cs` |
| Shop sell hover, long row fit & movie concessions (`ShopMenu`) | `Patches/ShopMenuPatch.cs` |
| Caught-fish popup (`FishingRod`) | `Patches/FishingRodPatch.cs`, `Patches/FishingCatchLayout.cs` |
| Mastery Cave reward titles (`MasteryTrackerMenu`) | `Patches/MasteryTrackerMenuPatch.cs` |
| Fish Pond title & fetch request (`PondQueryMenu`) | `Patches/PondQueryMenuPatch.cs`, `Core/Fonts/ItemNameInTextLayout.cs` |
| Nightly shipping summary & item list (`ShippingMenu`, `ItemListMenu`) | `Patches/ShippingAndItemListPatch.cs` |
| Level-up & mail learned-recipe sentences (`LevelUpMenu`, `LetterViewerMenu`) | `Patches/LevelUpAndLetterRecipePatch.cs` |
| Special Orders Board reward titles (`SpecialOrdersBoard`) | `Patches/SpecialOrdersBoardPatch.cs` |
| CJB Item Spawner bilingual search (`CJBok.ItemSpawner`) | `Patches/CjbItemSpawnerPatch.cs`, `Core/Resolution/SearchMatcher.cs` |
| Better Crafting recipe tooltips & search (`leclair.bettercrafting`) | `Patches/BetterCraftingPatch.cs`, `Patches/BetterCraftingSearchPatch.cs`, `Patches/BetterCraftingReflection.cs` |
| Harmony signature validator (`37` descriptors) | `Patches/PatchSignatureValidator.cs` |
| Content pack scanning & source catalog | `Core/Sources/SourceCatalog.cs`, `Core/Sources/CpPackScanner.cs`, `Core/Sources/ItemOwnerTracker.cs` |
| Name resolution, pluralization & power names | `Core/Resolution/ItemNameResolver.cs`, `Core/Resolution/PowerNameResolver.cs` |
| Font loading (`.xnb` / `.fnt`) & cache handles | `Core/Fonts/BilingualFontManager.cs`, `Core/Fonts/XnbSpriteFontHandle.cs`, `Core/Fonts/BmFontDiskHandle.cs` |
| GMCM settings, audit commands & public API | `ModConfig.cs`, `Integration/GmcmRegistrar.cs`, `Integration/DiagnosticCommands.cs`, `PublicApi/BilingualItemsApi.cs` |
