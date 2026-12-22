# Спека: production-исправления зоны A цикла 2 (полное закрытие Medium-2)

Дата: 2026-12-22. Основание: прямое указание владельца в текущей задаче — продолжить цикл 2,
исправить замечания ревью по зоне A; тесты не менять, `dotnet build/test` не запускать
(общие `bin/obj`).

## Проблема

`SnapshotChanged` — мультикаст-делегат. Пока первый подписчик заблокирован на non-terminal
событии, параллельный `StopAsync` выставляет `Stopping` и публикует его второму подписчику;
после разблокировки первого runtime продолжает вызов второго с устаревшим non-terminal
снимком уже ПОСЛЕ `Stopping`. Повторная сверка «перед всей доставкой» не защищает между
подписчиками. Плюс `PublishAdvertising`/`PublishDiscovering` не проходят через гейт/повторную
сверку (новые guard-тесты).

## Решение: сериализованная доставка с проверкой актуальности перед каждым подписчиком

1. Вводятся `SnapshotDispatcher` (private sealed nested) и `CaptureSnapshotDispatcher()`.
   На момент публикации снимка под `_sync` фиксируется список подписчиков; 
   `SnapshotDispatcher.Invoke` перед вызовом КАЖДОГО подписчика под `_sync` сверяет актуальность
   снимка через `IsSnapshotPublishable`. Устаревший non-terminal снимок не доставляется
   оставшимся подписчикам; terminal/stop-phase снимки доставляются по порядку публикации.
   Лок `_sync` при этом берётся только на проверку, не на время работы подписчика.
2. `IsSnapshotPublishable(snapshot)` под `_sync`:
   - disposed → нет;
   - stop/terminal-фаза (`Stopping/Stopped/Failed`) → доставляется, пока `_snapshot` совпадает
     по `ReferenceEquals` (публикация сериализована гейтом/вызовом);
   - non-terminal → доставляется только пока `!_stopRequested`, `!_snapshot.IsTerminal`
     и `ReferenceEquals(_snapshot, snapshot)`.
3. Во все Publish*/live-методы локальный `handler` становится `SnapshotDispatcher?`,
   захватывается `CaptureSnapshotDispatcher()` под `_sync`; `handler?.Invoke(this, snapshot)`
   сохраняет структуру, которую проверяют guard-тесты (`ReferenceEquals`/`_snapshot`/
   `_stopRequested`/`IsTerminal` в повторном `lock (_sync)`; `_terminalPublicationGate.Release()`
   в `finally` до `handler?.Invoke`).
4. `PublishAdvertising`/`PublishDiscovering` проходят через `_terminalPublicationGate.Wait(0)`,
   под `_sync` проверяют `_disposed/_stopRequested/IsTerminal`, освобождают гейт в `finally`
   до доставки и получают повторный `lock (_sync)` с `ReferenceEquals`/`_snapshot`/
   `_stopRequested`/`IsTerminal` перед `handler?.Invoke`.

## Границы

- Меняются только:
  - `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs`
  - `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs`
  - `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Lifecycle.cs`
  - документация плана/спеки.
- Тесты не изменяются и не ослабляются. Порядок terminal `Stopping→Stopped/Failed`,
  отсутствие событий после terminal и отсутствие потери тревоги сохраняются.
- Сборка/прогон — на стороне владельца; локально только `git diff --check`.