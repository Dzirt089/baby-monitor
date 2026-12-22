# План: ревью зоны D, цикл 2 — усиление QR-guard-тестов

Дата: 2026-12-22. Спека: `docs/superpowers/specs/2026-12-22-d-review-tests-followup-design.md`.

1. В `tests/BabyMonitor.Architecture.Tests/PairingUiAuditTests.cs`:
   - заменить тест `PublishQrFailure_...` на guard: сброс `RequestedPayload` после guard
     устаревшего рендера, обновление только ошибки (`RenderError`/эквивалент), запрет полного
     `Render()`; сохранить проверку раннего выхода `UpdateQrImage` по `RequestedPayload`;
   - добавить падающий guard `PublishQrBitmap`: после успешной публикации bitmap поверх
     `pairing.qr_render_failed` очищать локальную ошибку (`ClearLocalError` под условием
     `_localErrorCode` + `QrRenderFailedErrorCode`) и обновлять экран без полного `Render()`;
     очистка только после guard устаревшего рендера и публикации bitmap;
   - в QR-guard усилить наблюдение задачи: `ObserveQrRender(RenderQrAsync(...))` в
     `UpdateQrImage`, наличие `ObserveQrRender` с `ContinueWith` + `Log.Warn` типа исключения;
   - расширить запрет `RenderTask`: regex `\b_?RenderTask\b` с `IgnoreCase`.
2. Проверка без сборки: статическая проверка regex'ов по `PairingActivity.cs` (ожидания RED
   для п. 1–2 и GREEN для п. 3), `git diff --check`. `dotnet build/test` не запускать.
