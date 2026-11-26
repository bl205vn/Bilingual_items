# Blocker & Escalation Policy — `BILINGUAL-ITEMS-SDV`

- **Protocol:** `reuseforge/1.0`

Worker thực thi bắt buộc dừng lại và phát tín hiệu `BLOCKED` hoặc `REPAIR_REQUIRED` về control-plane (không tự ý đổi kiến trúc hay lách luật) khi xảy ra một trong các trường hợp sau:

1. **Signature Mismatch nghiêm trọng:** `IClickableMenu.drawToolTip` hoặc `SpriteFont.MeasureString` / `SpriteBatch.DrawString` không khớp chữ ký trên `Stardew Valley.dll` mục tiêu.
2. **Assembly Binding Conflict:** `FontStashSharp` / `StbTrueTypeSharp` kéo theo bất kỳ dependency xung đột nào với `MonoGame.Framework.dll 3.8.0.1641` hoặc SMAPI `net6.0`.
3. **License / Provenance Violation:** Bất kỳ file/gói đề xuất nào bị phát hiện không tương thích MIT/Zlib hoặc sao chép mã MPL-2.0.
4. **Scope Creep:** Phát sinh yêu cầu chỉnh sửa/dịch hội thoại NPC, sự kiện, thư, mật thư, thành tựu, kỹ năng, nghề nghiệp hoặc HUD Phase 3.
5. **Two-Strike Test Failure:** Bất kỳ bài test `dotnet test` nào thất bại 2 lần liên tiếp với cùng nguyên nhân gốc.
