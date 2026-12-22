# Ревью зоны D, цикл 2: усиление QR-guard-тестов — дизайн

Дата: 2026-12-22. Основание: прямое указание владельца в чате — только тесты зоны D,
production не менять, `dotnet build/test` не запускать.

## Границы

- Меняется только `tests/BabyMonitor.Architecture.Tests/PairingUiAuditTests.cs`.
- Production-код, ресурсы и остальные тесты не изменяются.
- Существующие проверки не ослабляются.

## Изменения

1. **`PublishQrFailure` без полного `Render()`.** Заменить тест
   `PublishQrFailure_сбрасывает_RequestedPayload_чтобы_повторный_Render_перерисовал_QR` на
   guard, который требует сброса `RequestedPayload = null` после раннего выхода устаревшего
   рендера и обновления только ошибки (`RenderError()`/эквивалент), но запрещает вызов
   полного `Render()`. Иначе ветка ошибки даёт петлю
   `failure → Render → RenderQrAsync → failure`. Сейчас тест падает: в `PublishQrFailure`
   есть `Render()`.
2. **Low-2: успешный `PublishQrBitmap` после ошибки QR.** Добавить падающий guard: при
   успешной публикации bitmap поверх локальной ошибки `pairing.qr_render_failed` ошибка
   очищается (`ClearLocalError()` под условием `_localErrorCode` равен
   `QrRenderFailedErrorCode`) и экран обновляется (`RenderError()`/эквивалент) без полного
   `Render()`-цикла. Сейчас падает: `PublishQrBitmap` ошибку не очищает.
3. **Наблюдение задачи QR и запрет `RenderTask`.** Усилить существующий QR-guard: требовать
   `ObserveQrRender(RenderQrAsync(...))` и наблюдение ошибок в `ObserveQrRender`
   (`ContinueWith` + `Log.Warn` типа исключения). Расширить запрет `RenderTask` на
   `_renderTask`/`_RenderTask` (case-insensitive, с подчёркиванием). Текущий код эти
   регрессионные guard'ы проходит.

## Критерии готовности

- Новые guard'ы компилируемы в `BabyMonitor.Architecture.Tests` (сканирование исходников,
  без reflection и Android-ссылок).
- Ожидаемо падают 2 теста (п. 1–2), guard'ы п. 3 зелёные на текущем production.
- `git diff --check` чист; `dotnet build/test` не запускались по условию задачи.
