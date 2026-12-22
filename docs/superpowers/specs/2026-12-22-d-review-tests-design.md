# Ревью зоны D: усиление тестов без production-правок — дизайн

Дата: 2026-12-22. Основание: прямое указание владельца в чате — только тесты зоны D,
production не менять, `dotnet build/test` не запускать.

## Границы

- Меняются только тестовые файлы:
  - `tests/BabyMonitor.Architecture.Tests/ForegroundNotificationAuditTests.cs`
  - `tests/BabyMonitor.Architecture.Tests/PairingUiAuditTests.cs`
  - `tests/BabyMonitor.Architecture.Tests/ThemeResourcesTests.cs`
- Production-код, манифесты, ресурсы и остальные тесты не изменяются.
- Новые guard-тесты должны компилироваться в существующем
  `BabyMonitor.Architecture.Tests` (проверка исходников, без ссылок на Android/App-проекты).
- Существующие проверки не ослабляются.

## Что добавляется и усиливается

1. **DND-bypass**: guard требует, чтобы id alarm-канала выбирался по результату `IsGranted()`
   из двух разных id (fallback и bypass) и `BuildParentAlarmNotification` использовал тот же
   выбор. Сейчас падает: используется один `AlarmChannelId`.
2. **ActionStop из PairingActivity**: guard требует в ветке `case ActionStop` либо прямой
   `CancelAlarmNotificationOnly()`, либо `StopSession(explicitStop: true)` с обработкой
   `explicitStop` до проверки `_snapshot`. Сейчас падает: ветка вызывает `StopSession()`.
3. **PairingActivity ConfigChanges**: guard требует `Orientation | ScreenSize | KeyboardHidden`
   без `UiMode`. Сейчас падает: `UiMode` присутствует.
4. **AndroidTrustedDeviceStore**: guard требует общий static lock между экземплярами
   (один и тот же `SharedPreferences`). Сейчас падает: `_sync` — instance readonly.
5. **Усиление ложнозелёных тестов**:
   - QR-тест требует наличие вызова `QrCodeBitmapRenderer.TryCreate` (без молчаливого `return`).
   - UI-catch проверяет все типы catch и лог типа исключения именно в теле блока.
   - Пустая Parent-карточка проверяет `showParentResponse` в обеих ветках и дочерние view
     (`_responseNote`, `_responseQrImage`, payload QR).
   - Foreground-тесты проверяют связку action → `SetContentIntent` / `SetPackage` / `PutExtra`
     через один intent и условие вокруг `_snapshot`, а не только позицию упоминания.
   - ThemeResources ищет `item` через XML (не подстроку в комментариях) и обрабатывает
     дубликаты без исключения `SingleOrDefault`/`ToDictionary`.

## Критерии готовности

- Все новые/усиленные тесты компилируемы и не используют reflection/Android-ссылки.
- Ожидаемо падают 4 новых guard-теста (п. 1–4); усиленные тесты зелёные там, где текущий
  production соответствует контракту.
- `git diff --check` чист; `dotnet build/test` не запускались по условию задачи.
