# Спека: тесты зоны A по находкам ревью цикла 2 (RED)

Дата: 2026-12-22. Основание: прямое указание владельца — только тесты зоны A, production не
менять, `dotnet build/test` не запускать (общие `bin/obj`).

## Контракты, которые фиксируют тесты

1. `PublishReconnecting_при_занятом_terminalPublicationGate_не_теряет_переход_и_сброс_полей`
   детерминированно ждёт событие `Degraded` через очередь событий и `WaitUntilAsync`, а не
   `WaitForStateAsync(Degraded)` (событие может уже пройти до подписки); проверки перехода в
   `Reconnecting`, сброса `AudioLevelPercent`/`CryAiDiagnostics` и события сохраняются, причём
   переход и сброс подтверждаются, пока `_terminalPublicationGate` ещё занят.
2. Medium-2 (полное закрытие): non-terminal публикации (`PublishTransition`, `PublishAdvertising`,
   `PublishDiscovering`, а также `PublishReconnecting` и `PublishLiveRefresh`) не доставляют
   устаревшее событие второму подписчику после `Stopping`. Детерминированные тесты с двумя
   подписчиками: первый блокируется на non-terminal событии, конкурентно вызывается `StopAsync`
   (дожидаемся снимка `Stopping`), после разблокировки второй подписчик не получает устаревшее
   событие после `Stopping` (или не получает его вовсе).
3. Guard `PublishTransition_повторно_сверяет_актуальность_снимка_и_остановку_перед_доставкой`
   анализирует код без комментариев и строковых литералов и требует отдельный `lock (_sync)`
   перед доставкой с проверкой `_snapshot`, `ReferenceEquals`, `_stopRequested` и `IsTerminal`.
4. `PublishAdvertising` и `PublishDiscovering` входят в проверяемые live-публикации
   (`LivePublicationMethods`) и в guard повторной сверки актуальности; сейчас они не
   захватывают `_terminalPublicationGate`, не проверяют `IsTerminal` и не сверяют актуальность
   перед доставкой, поэтому новые/усиленные guard-тесты падают (RED).

## Границы

- Меняются только тестовые файлы:
  `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`,
  `tests/BabyMonitor.Architecture.Tests/RealtimeAuditGuardTests.cs`.
- Production-код не меняется; существующие тесты не ослабляются.
- Компиляция/прогон не выполняются по указанию владельца; ожидаемые падения фиксируются по
  исходникам.
