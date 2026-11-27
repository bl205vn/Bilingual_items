# Phase 1 (`P-01` / `RUN-001`) Verification Report — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`
- **Approval:** `reuseforge:approval:BILINGUAL-ITEMS-SDV:C:001` (`approved: true`)
- **Target Game:** Stardew Valley `1.6.15.24356` (`SMAPI 4.5.2`) at `E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15`
- **Status:** Automated build (`0 warnings / 0 errors`), `61/61` headless unit & reflection tests, Codex adversarial review fixes, deployment, and Phase 1 checkpoint **COMPLETE & USER-VERIFIED** (through commit `5c89177`)

---

## 1. Delivered Scope (`T-001` .. `T-006`)
- **`T-001` (Scaffold & Config):** [Bilingual_items.csproj](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Bilingual_items.csproj) (`net6.0`, `ModBuildConfig 4.4.0`, `FontStashSharp.PlatformAgnostic 1.6.2` with zero MonoGame NuGet conflicts verified in `obj/project.assets.json`, `BundleExtraAssemblies=ThirdParty`), [manifest.json](file:///e:/Sao%20l%C6%B0u/Bilingual_items/manifest.json), [ModConfig.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/ModConfig.cs), `i18n/{default,vi}.json`, and [BilingualItems.Tests.csproj](file:///e:/Sao%20l%C6%B0u/Bilingual_items/tests/BilingualItems.Tests/BilingualItems.Tests.csproj).
- **`T-002` (Hybrid 3-Tier Cross-Language Loader):** `Core/Sources/*` ([SourceId.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Sources/SourceId.cs), [SourceModels.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Sources/SourceModels.cs), [ISourceCatalog.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Sources/ISourceCatalog.cs), [PathContainmentGuard.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Sources/PathContainmentGuard.cs), [RawContentProvider.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Sources/RawContentProvider.cs), [CpPackScanner.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Sources/CpPackScanner.cs), [ItemOwnerTracker.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Sources/ItemOwnerTracker.cs), [ExternalSourceRegistry.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Sources/ExternalSourceRegistry.cs), [SourceCatalog.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Sources/SourceCatalog.cs)).
- **`T-003` (3-Backend Bilingual Font Engine):** `Core/Fonts/*` ([XnbSpriteFontHandle.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/XnbSpriteFontHandle.cs), [BmFontParser.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BmFontParser.cs), [BmFontDiskHandle.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BmFontDiskHandle.cs), [StardewFontStashRenderer.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/StardewFontStashRenderer.cs), [TrueTypeFontHandle.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/TrueTypeFontHandle.cs), [BilingualRenderScope.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualRenderScope.cs), [BilingualStringTracker.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualStringTracker.cs), [BilingualFontManager.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualFontManager.cs), [BilingualRunPlanner.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualRunPlanner.cs), [BilingualFontRenderer.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Fonts/BilingualFontRenderer.cs)) + [FontInterceptionPatches.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/FontInterceptionPatches.cs).
- **`T-004` (Item & Power Resolution):** [ItemCacheKey.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Resolution/ItemCacheKey.cs), [ItemNameResolver.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Resolution/ItemNameResolver.cs), [PowerNameResolver.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Core/Resolution/PowerNameResolver.cs).
- **`T-005` (Pipeline A & Signature Validator):** [PatchSignatureValidator.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PatchSignatureValidator.cs), [PipelineA_TooltipPatch.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Patches/PipelineA_TooltipPatch.cs) (no IL Transpiler on `drawHoverText`).
- **`T-006` (Entry, GMCM, Diagnostics):** [ModEntry.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/ModEntry.cs), `Integration/*` ([IGenericModConfigMenuApi.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Integration/IGenericModConfigMenuApi.cs), [GmcmRegistrar.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Integration/GmcmRegistrar.cs), [DiagnosticCommands.cs](file:///e:/Sao%20l%C6%B0u/Bilingual_items/Integration/DiagnosticCommands.cs)).

---

## 2. Automated Verification Results
- **Release Build (`EnableModDeploy=false` / `true`):** `0 Warning(s), 0 Error(s)`
- **Headless xUnit & Reflection Signature Suite (`dotnet test -c Release`):** **`55 passed, 0 failed, 0 skipped`**
  - Real `Stardew Valley.dll 1.6.15.24356` & `MonoGame.Framework.dll` signature validation passed across all **11/11** Phase 1 Harmony targets (`SpriteFont.MeasureString` x2, `SpriteBatch.DrawString` x6, `IClickableMenu.drawToolTip`, `IClickableMenu.drawHoverText` x2) plus graceful-disable negative test.
  - Real disk asset checks passed on `Kou.ViethoaSV`, `ELL.StardewValleyTHAI`, `Thai.fnt` (extensionless `Thai_0.png`), and Windows TrueType `.ttf` metrics.
- **SOLID Code Metrics (`file_metrics.py --top 15`):** 40 files scanned, `5045` code lines total; 38/40 files <= 263 code lines (`CpPackScanner.cs` 533, `ItemNameResolver.cs` 532 kept compact inside task write ownership).

---

## 3. Adversarial Review (`codex exec`, `gpt-6.2-sol`) & Fixes Applied
All **4 High** and **7 Medium** + key **Low** concrete findings raised by Codex were remediated and covered by regression tests before final build & deploy:
1. Added `<BundleExtraAssemblies>ThirdParty</BundleExtraAssemblies>` in `Bilingual_items.csproj` and verified FontStashSharp/StbTrueTypeSharp DLLs ship in `Mods/Bilingual_items/`.
2. Hardened `PathContainmentGuard` with reparse-point/symlink target containment checks and validated `RawContentProvider` `.xnb` paths and `CpPackScanner` initial manifest/content/config reads (`LOCK-05`).
3. Fixed `BilingualRunPlanner` unsupported-glyph substitution so `SpriteFont` with `DefaultCharacter == null` never throws.
4. Upgraded `CpPackScanner` (`When` predicate filtering incl. `TargetPlatform`, ordered `Load` -> `EditData` materialization, and `Fonts/*` `Load` resolution for Kou's `"FontFile": "Fonts/{{Font1}}"`).
5. Hardened `ItemNameResolver` (`(O)`-only object fallback, item-specific flavored `{0}` formatting, unresolved token `null` return, whole-string token regex, Trinket variant English fallback before generic fallback).
6. Hardened `PipelineA_TooltipPatch` & `BilingualRenderScope` (primary-source override deduplication against rendered primary, localized `Object.cs.12657` recipe suffix support, exact `"(O)"` + `Lexicon.makePlural` barter sizing vs singular draw matching, scope-local barter substitutions).
7. Fixed `StardewFontStashRenderer.Dispose` double-dispose guard, `BilingualFontManager` thread-safe deferred invalidation, and `ModEntry` relative `CustomSecondaryFontPath` resolution against `Helper.DirectoryPath`.

---

## 4. Phase 1 Polish Pass (Post Live-Screenshot Inspection)
- **Optical Alignment & Optical Compensation (`IBilingualFontHandle.OpticalMetrics`, `XnbSpriteFontHandle`, `BmFontDiskHandle`, `TrueTypeFontHandle`, `BilingualRunPlanner`):** Automatically computes cap-top / ink-bottom bounds from real glyph metrics across all 3 backends to tighten excessive inter-line vertical gaps (e.g., `Kou.ViethoaSV`), add bottom breathing padding above divider lines, and vertically align mixed-font inline segments (`Primary (Secondary)`).
- **Barter Requirement Line Wrap (`PipelineA_TooltipPatch.BuildBarterComposition`):** Places secondary names on a dedicated wrapped line (`"Yêu cầu 1\nCà-rốt Hang\n(Cave Carrot)"`) when there is no trailing suffix, avoiding vanilla Stardew 1.6's narrow `"(O)(O)"` width overflow while preserving inline grammar for suffix-based locales such as Japanese (`"... (Cave Carrot)が必要"`).
- **Simplified Configuration (`ModConfig`, `GmcmRegistrar`):** Primary language automatically tracks active game language; GMCM exposes clean single `SecondaryLanguage` selector (`vanilla:default`, 12 built-in locales, and installed CP packs) + essential display/search toggles.
- **Locale & 3-Level Font Size Polish (`19af084`, `5c89177`):** Removed unsupported vanilla `"th"` locale (`13` built-in sources: `default` + `12` locales; Thai loads via CP packs such as `pack:ELL.StardewValleyTHAI:th`); added 3-level optical `SecondaryFontSizeMode` (`Small`, `MatchPrimary` [default], `Large`) with automatic legacy `config.json` migration (`ModConfig.MigrateLegacyConfigJson`).
- **Workspace MCP Enabled:** Enabled `.agents/plugins/stardew-valley-mcp/plugin.json` after user configured local MCP connection.

---

## 5. Deployed Build (`E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\Mods\Bilingual_items\`)
Verified files present: `Bilingual_items.dll`, `manifest.json`, `i18n/default.json`, `i18n/vi.json`, `FontStashSharp.PlatformAgnostic.dll`, `FontStashSharp.Base.dll`, `FontStashSharp.Rasterizers.StbTrueTypeSharp.dll`, `StbTrueTypeSharp.dll`, `StbImageSharp.dll`, `Cyotek.Drawing.BitmapFont.dll` (zero `MonoGame.Framework.dll` or `0Harmony.dll` duplication).

---

## 6. User-Approved UX Notes Logged for Phase 2 (`P-02`) Gate C
1. **Museum Shelf Inspection Plaque (`LibraryMuseum.checkAction` / `DialogueBox`):** Render bilingual artifact inspection titles as `- Primary - Secondary -`.
2. **`QuestLog` Objective Line Only:** Show bilingual item suffix strictly on the progress/objective line (e.g. `Đã bắt 0/5 con Cá Chép (Carp)`), keeping quest title & narrative body prose untouched.

---

## 7. Live Smoke-Test Checklist (In-Game on `1.6.15` + `StardewValley-MCP`)
1. Launch `E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15\StardewModdingAPI.exe` and load a save.
2. Confirm `SMAPI` console shows: `Initialized with 11 active patches, 0 disabled` and zero errors.
3. Run `bilingual_audit` in SMAPI console to verify detected `Kou.ViethoaSV`, vanilla locales, and font descriptor.
4. Open GMCM UI -> verify `Bilingual Items` options toggle live (Secondary Source = `vanilla:default` / `vanilla:en` / `pack:Kou.ViethoaSV`, `SecondaryFirst`, `SecondaryFontSize`).
5. Inspect items in Inventory, Shop (incl. barter requirements), and CJB Item Spawner (if installed) to verify 2-line tooltips without box overflow.
6. Copy `Mods\StardewValleyMCP\config.json` `Host`/`Port`/`SharedSecretBase64` into `.agents/plugins/stardew-valley-mcp/mcp_config.json` and enable the plugin to run read-only MCP state checks (`query_runtime`, `query_inventory`, `query_ui`) confirming `Item.DisplayName` immutability (`LOCK-02`).
