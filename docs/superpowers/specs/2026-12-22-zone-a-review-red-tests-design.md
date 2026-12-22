# Спека: падающие тесты зоны A по находкам повторного ревью (RED)

Дата: 2026-12-22. Основание: прямое указание владельца в текущей задаче — только тесты зоны A,
production не менять, `dotnet build/test` не запускать (общие `bin/obj`).

## Контракты, которые фиксируют тесты

1. `ActivateMediaAlarm` не теряет media-тревогу Parent, если `_terminalPublicationGate` занят:
   `_mediaAlarmActive` выставляется, `Snapshot.ParentAlarmActive` становится `true`.
2. T1: решение об остановке после ухода последнего ожидающего `StartAsync` атомарно под `_sync`;
   новый `StartAsync` в окне между `ReleaseStartWaiter` и `CancelRunAndWaitAsync` не
   присоединяется к отменяемому запуску.
3. `PublishReconnecting` входит в `LivePublicationMethods`, сериализуется
   `_terminalPublicationGate` и проверяет `IsTerminal`; guard проверяет структуру, а не только
   подстроку `IsTerminal`.
4. Гейт `_terminalPublicationGate` освобождается до вызова подписчика `SnapshotChanged`
   live-публикаций: блокирующийся live-подписчик не задерживает `StopAsync`.
5. `RtpSequenceTracker`: скачок 100→40000 даёт 0 и сбрасывает базу; 40001→0, 40003→2.
6. `Parent_Stop_...`: поля `AudioLevelPercent`/`CryAiDiagnostics` сброшены уже в событии
   `Stopping` (контракт уже выполняется, тест ловит регрессию).
7. Отмена единственного ожидающего `StartAsync` по-прежнему останавливает запуск (регрессионный
   контракт для T1).

## Границы

- Меняются только тестовые файлы:
  `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`,
  `tests/BabyMonitor.Infrastructure.Tests/Realtime/RtpSequenceTrackerTests.cs`,
  `tests/BabyMonitor.Architecture.Tests/RealtimeAuditGuardTests.cs`.
- Production-код, существующие тесты и их смысл не ослабляются; устаревший XML-комментарий
  тестов `RtpSequenceTracker` уточняется.
- Компиляция/прогон тестов не выполняются по указанию владельца; ожидаемые причины падения
  фиксируются по исходникам.
