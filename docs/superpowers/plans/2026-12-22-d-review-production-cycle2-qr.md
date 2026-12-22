# План: ревью зоны D, цикл 2 — production-исправления PairingActivity QR

Дата: 2026-12-22. Спека:
`docs/superpowers/specs/2026-12-22-d-review-production-cycle2-qr-design.md`.
Одобрение: прямое указание владельца в текущей задаче (production-правки, тесты не менять,
`dotnet` не запускать).

## Шаги

1. В `src/BabyMonitor.App/PairingActivity.cs`:
   - `PublishQrFailure`: заменить полный `Render()` на `RenderError()`; сохранить guard, сброс
     `RequestedPayload = null`, освобождение CTS/bitmap и установку локальной ошибки.
   - `PublishQrBitmap`: после guard, освобождения CTS/старого bitmap и публикации нового bitmap
     добавить условную очистку `_localErrorCode == QrRenderFailedErrorCode` через
     `ClearLocalError()` с обновлением ошибки через `RenderError()`.
2. Статически сверить regex-ожидания `PairingUiAuditTests` по изменённому файлу и выполнить
   `git diff --check`. `dotnet build/test` не запускать.
