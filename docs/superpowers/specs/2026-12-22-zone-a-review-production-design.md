# Спека: production-исправления зоны A по находкам ревью (GREEN)

Дата: 2026-12-22. Основание: прямое указание владельца в текущей задаче — реализовать
production-исправления зоны A по новым/усиленным RED-тестам
(`docs/superpowers/specs/2026-12-22-zone-a-review-red-tests-design.md`), тесты не менять,
`dotnet build/test` не запускать (общие `bin/obj`).

## Контракты, которые реализует production-код

1. `ActivateMediaAlarm` не теряет media-тревогу Parent при занятом
   `_terminalPublicationGate`: проверки disposed/stopRequested/generation/session/IsTerminal
   и установка `_mediaAlarmActive = true` выполняются под `_sync` до попытки взять гейт;
   при занятом гейте флаг сохраняется, снимок и следующая live-публикация его видят.
2. T1: решение об остановке последнего ожидающего `StartAsync` атомарно под `_sync` в
   `ReleaseStartWaiter` (`_stopRequested = true`, захват `runCts`/`runTask`); новый
   `StartAsync` в ветке активного запуска проверяет `_stopRequested` и не присоединяется к
   останавливаемому запуску; отмена и ожидание выполняются после освобождения lock.
   Одиночная отмена по-прежнему останавливает запуск; отмена одного из двух — нет.
3. `PublishReconnecting` берёт `_terminalPublicationGate.Wait(0)`, проверяет
   `_disposed/_stopRequested/_session/_snapshot.IsTerminal` под `_sync`, освобождает гейт в
   `finally`, вызывает `SnapshotChanged` после освобождения гейта.
4. Во всех live-методах (`PublishLiveRefresh`, `UpdateAudioLevelPercent`,
   `UpdateCryAiDiagnostics`, `PublishReconnecting`, `OnParentAlarmChanged`,
   `ActivateMediaAlarm`) снимок обновляется и terminal/stop-проверки выполняются под гейтом и
   `_sync`, гейт освобождается в `finally` до вызова `handler?.Invoke`; порядок
   Stopping/terminal сохраняется, блокирующийся live-подписчик не держит гейт и не вешает
   `StopAsync`/Fail. Перед доставкой live-снимок сверяется с текущим `_snapshot`, чтобы
   вытесненный Stopping/terminal/новой публикацией снимок не пришёл после них.
5. `RtpSequenceTracker`: для `delta > 0x8000` обратное расстояние
   `65536 - delta <= MaxLostFrames` — старый/переупорядоченный пакет без сдвига базы;
   иначе — большой скачок вперёд: база сбрасывается на текущий номер, возвращается 0.
   Сохраняются reorder 100/99/101 и wrap-around.
   Примечание: `RtpSequenceTrackerTests` ожидает для `40001→40003` значение `1`: по
   контракту «потерянных кадров перед текущим» (`delta - 1`, как и в остальных тестах
   трекера) пропущен один кадр `40002`. Тест не меняется; production-код сохраняет
   семантику `delta - 1`.
6. Тесты не изменяются; guard-тесты `RealtimeAuditGuardTests` и старые поведенческие тесты
   не ослабляются. Проверка — статическая сверка с исходниками, `git diff --check`; сборка и
   прогон — на стороне владельца.

## Границы

- Меняются только:
  - `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs`
  - `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs`
  - `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Lifecycle.cs`
  - `src/BabyMonitor.Infrastructure/Realtime/RtpSequenceTracker.cs`
  - документация плана/спеки.
- `MonitoringMediaCoordinator.Attempts.cs` не требуется.
- Тестовые файлы, контракты ролей, протокол и приватность не меняются.
