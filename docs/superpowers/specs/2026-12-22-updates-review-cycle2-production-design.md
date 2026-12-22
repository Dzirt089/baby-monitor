# Ревью цикла 2 (зона B: updates/store + docs): production-исправления — дизайн

Дата: 2026-12-22. Основание: прямое указание владельца в чате — исправить замечания
ревью циклов 2 по `AndroidUpdateInstallStatusStore`/`UpdateInstallStatusSource` и
`docs/operations/audit-2026-12-22-unproven-and-decisions.md`; тесты не ослаблять,
`dotnet build/test` не запускать (проверит главный агент). План цикла 2 уже одобрен:
`docs/superpowers/specs/2026-12-22-independent-audit-followup-design.md`.

## Границы

- Production:
  - `src/BabyMonitor.Platform.Android/Updates/AndroidUpdateInstallStatusStore.cs`
  - `src/BabyMonitor.Platform.Android/Updates/UpdateInstallStatus.cs`
  - `src/BabyMonitor.Platform.Android/Updates/UpdateInstallStatusNotifier.cs`
  - `src/BabyMonitor.Platform.Android/Updates/UpdateInstallResultReceiver.cs`
  - `src/BabyMonitor.App/Composition/UpdateInstallStatusSource.cs`
- Документация:
  - `docs/operations/audit-2026-12-22-unproven-and-decisions.md`
- `RealtimeAuditGuardTests` и coordinator не трогаются (зона другого агента).

## Решения

1. **Гонка Clear vs новая запись.** `AndroidUpdateInstallStatusStore.Clear` принимает
   ожидаемые `UpdateInstallStatus` и `DateTimeOffset recordedAt`; под общим static
   `PreferencesLock` валидирует persisted-статус (`Enum.IsDefined`, `IsTerminal`,
   `recordedAtMilliseconds > 0`), валидирует timestamp через тот же
   `try DateTimeOffset.FromUnixTimeMilliseconds + catch (ArgumentOutOfRangeException)`,
   что и `TakeLastStatus`, и удаляет запись только при полном совпадении статуса и времени.
2. **Передача timestamp доставленного снимка.** `Save` получает overload с
   `out UpdateInstallStatusSnapshot` и возвращает фактически записанный unix-ms снимок;
   существующий `Save(status)` сохранён как совместимая обёртка. Receiver передаёт
   `snapshot.RecordedAt` в `UpdateInstallStatusNotifier.Publish`, аргументы события
   `UpdateInstallStatusChangedEventArgs` получают неизменяемое свойство `RecordedAt`
   (старый конструктор сохранён для совместимости). `UpdateInstallStatusSource` передаёт
   `args.Status` и `args.RecordedAt` в `Clear` только после принятой live-доставки.
3. **Документация.** В отчёте аудита указаны полные пути к
   `AndroidForegroundSessionHost.cs` и `PermissionActivity.cs`; пункт про
   `uses-feature microphone` описывает фактическое состояние манифеста (такого
   `uses-feature` пока нет, есть только `camera.any required=false`; `RECORD_AUDIO` —
   `uses-permission`).

## Риски

- Удаление снимка возможно только при совпадении статуса и unix-ms времени; при
  двух одинаковых терминальных записях в одну миллисекунду снимки неразличимы — это
  принятое ограничение формата SharedPreferences.
- Старый конструктор `UpdateInstallStatusChangedEventArgs(status)` даёт `default`
  timestamp, поэтому `Clear` не удалит persisted-запись — безопасный отказ.
- Сборка/тесты не запускались по указанию владельца; проверка — главным агентом.
