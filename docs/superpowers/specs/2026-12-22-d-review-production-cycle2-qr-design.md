# Ревью зоны D, цикл 2: production-исправления PairingActivity QR — дизайн

Дата: 2026-12-22. Основание: прямое указание владельца в текущей задаче — production-правки
`PairingActivity.cs`, тесты не менять, `dotnet build/test` не запускать.

## Контракты

1. `PublishQrFailure` после guard устаревшего рендера сбрасывает `slot.RequestedPayload = null`,
   выставляет локальную ошибку `pairing.qr_render_failed` и обновляет только её через
   `RenderError()`, без полного `Render()`; следующий внешний `Render()` повторяет попытку.
2. `PublishQrBitmap` после guard и публикации bitmap очищает локальную ошибку через
   `ClearLocalError()` только при `_localErrorCode == QrRenderFailedErrorCode` и обновляет
   экран ошибки через `RenderError()`, без полного `Render()`; чужие ошибки не сбрасываются.
3. `UpdateQrImage` сохраняет ранний выход по `RequestedPayload`, версию/CTS/отмену и
   `ObserveQrRender(RenderQrAsync(...))`; мёртвых полей `RenderTask` нет.

## Границы

- Меняется только `src/BabyMonitor.App/PairingActivity.cs`.
- Тесты, ресурсы и другие файлы не изменяются.
