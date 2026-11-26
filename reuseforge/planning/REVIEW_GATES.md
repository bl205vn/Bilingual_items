# Review Gates — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`

## 1. Gate C — Execution Approval (`EXECUTION_APPROVAL_REQUIRED -> EXECUTION_APPROVED`)
- Mặc định phê duyệt theo từng Phase: duyệt **Phase 1 (`P-01`: `T-001`..`T-006`)** trước, kiểm tra checkpoint `T-006`, rồi mở **Phase 2 (`P-02`: `T-007`..`T-012`)**.
- Yêu cầu trước khi mở `P-01`: Đã có đủ 10 file đặc tả + 7 file kế hoạch ở trạng thái `PLAN_READY` và danh sách file được phép sửa rõ ràng từ `reuseforge-execution-handoff`.

## 2. Phase 1 Checkpoint (`T-006`)
- `dotnet build Bilingual_items.csproj -c Release /p:EnableModDeploy=false` pass `0 Error`.
- `dotnet test tests/BilingualItems.Tests/BilingualItems.Tests.csproj` pass 100%.
- Kiểm tra `SourceId` + `.xnb`/`.fnt`/`.ttf` + `Pipeline A` (`drawToolTip` + `extraItemToShowIndex`) hoạt động.

## 3. Final Phase 2 Acceptance Gate (`T-012`)
- Full `xUnit` + Real-Asset Smoke (`12 vanilla XNB` + `Kou.ViethoaSV` + `ELL.StardewValleyTHAI` + `.ttf`) + Reflection Boundary tests pass 100%.
- Release ZIP sạch (không chứa `tests/`, `doc/`, `.tools/`, `Stardew_decompilers/`, `reuseforge/`).
- Live SMAPI checklist (cùng `ModNameTooltip`, `ThaiFontAdjuster`, `CJBItemSpawner`, `GenericModConfigMenu`) đạt trên toàn bộ HUD Phase 1 + Phase 2.
