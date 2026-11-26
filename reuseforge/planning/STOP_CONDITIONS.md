# Stop Conditions — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`

Dừng thực thi ngay lập tức và phát tín hiệu `REPAIR_REQUIRED` / `BLOCKED` nếu gặp bất kỳ điều kiện nào sau đây:

1. **Two-Strike Build/Test Failure:** `dotnet build` hoặc `dotnet test` thất bại 2 lần liên tiếp cho cùng một task.
2. **Write Scope Violation:** Worker chuẩn bị sửa file ngoài `allowed_write_scope` của task hiện tại (hoặc chạm vào `Stardew_decompilers/**`, `doc/**`, `reuseforge/framing/**`, `reuseforge/architecture/**`).
3. **Core Signature Drift:** Chữ ký của `IClickableMenu.drawToolTip`, `drawHoverText`, `SpriteFont.MeasureString`, hoặc `SpriteBatch.DrawString` không khớp reflection.
4. **MonoGame Binding Clash:** Cài gói NuGet kéo theo `MonoGame.Framework` làm lệch runtime `3.8.0.1641`.
5. **Scope Creep Detection:** Xuất hiện code hoặc đề xuất thêm `DialogueBox`, `Event`, `Letter`, `SecretNote`, `Achievement`, `SkillsPage`, `LevelUpMenu`, hoặc HUD Phase 3.
6. **Secret Exposure:** Phát hiện `SharedSecretBase64` trong log, code, hoặc config chuẩn bị commit.
