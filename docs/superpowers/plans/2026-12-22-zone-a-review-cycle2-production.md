# План: production-исправления зоны A цикла 2 (полное закрытие Medium-2)

Дата: 2026-12-22. Спека:
`docs/superpowers/specs/2026-12-22-zone-a-review-cycle2-production-design.md`.
Одобрение: прямое указание владельца в текущей задаче (production-правки зоны A, тесты не менять,
dotnet не запускать).

## Шаги

1. `.Publishing.cs` — добавить nested `SnapshotDispatcher`, `CaptureSnapshotDispatcher()` и
   `IsSnapshotPublishable(snapshot)`; во все Publish*/live-методы локальный `handler` сделать
   `SnapshotDispatcher?` и захватывать через `CaptureSnapshotDispatcher()`.
2. `.Publishing.cs` — `PublishAdvertising`/`PublishDiscovering` провести через
   `_terminalPublicationGate.Wait(0)` + `IsTerminal` под `_sync` + `Release()` в `finally` +
   повторный `lock (_sync)` с `ReferenceEquals`/`_snapshot`/`_stopRequested`/`IsTerminal` +
   `handler?.Invoke` после освобождения гейта.
3. `.cs` — `StartAsync`/`StopAsync`: локальные `startingHandler`/`stoppingHandler` сделать
   `SnapshotDispatcher?` и захватывать через `CaptureSnapshotDispatcher()`.
4. `.Lifecycle.cs` — `OnParentAlarmChanged`, `ActivateMediaAlarm`, `FinalizeRunCore`: `handler`
   сделать `SnapshotDispatcher?` и захватывать через `CaptureSnapshotDispatcher()`.
5. Проверка без dotnet: статически сверить, что каждый live-метод содержит `Wait(0)` + `lock
   (_sync)` + `IsTerminal` + `finally { Release() }` + `handler?.Invoke` после Release, а
   `PublishTransition/Advertising/Discovering` — отдельный `lock (_sync)` с
   `ReferenceEquals/_snapshot/_stopRequested/IsTerminal` перед доставкой; `git diff --check`.

## Критерии (на стороне владельца)

- `RealtimeAuditGuardTests` зелёные; 5 тестов
  `*_блокирующийся_первый_подписчик_не_доставляет_устаревшее_событие_после_Stopping`
  зелёные; `PublishReconnecting_при_занятом...` зелёный; существующие тесты не ослаблены.