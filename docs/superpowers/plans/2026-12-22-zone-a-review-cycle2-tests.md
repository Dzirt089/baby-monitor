# План: тесты зоны A по находкам ревью цикла 2 (RED)

Дата: 2026-12-22. Спека:
`docs/superpowers/specs/2026-12-22-zone-a-review-cycle2-tests-design.md`.
Одобрение: прямое указание владельца в текущей задаче (только тесты, production не менять,
`dotnet` не запускать); активный бланк `TASK.md` содержит одобрение цикла аудита v0.7.3.

## Шаги

1. `MonitoringMediaCoordinatorTests.cs`:
   - исправить флейку
     `PublishReconnecting_при_занятом_terminalPublicationGate_не_теряет_переход_и_сброс_полей`:
     ждать `Degraded` через `events`/`WaitUntilAsync`, подтвердить `Reconnecting`-снимок и
     событие со сброшенным полям до освобождения gate, сохранить итоговые проверки;
   - добавить детерминированные тесты с блокирующимся первым подписчиком и вторым
     наблюдателем для `PublishAdvertising` (Child), `PublishDiscovering` (Parent),
     `PublishTransition` (через `PublishParentConnecting`), `PublishReconnecting` и
     `PublishLiveRefresh`: после `StopAsync` второй подписчик не должен получить устаревшее
     non-terminal событие после `Stopping`.
2. `RealtimeAuditGuardTests.cs`:
   - добавить `PublishAdvertising`/`PublishDiscovering` в `LivePublicationMethods`;
   - усилить `PublishTransition_повторно_сверяет...`: вырезать комментарии/строки, искать
     отдельный `lock (_sync)` блок перед доставкой и требовать в нём `_snapshot`,
     `ReferenceEquals`, `_stopRequested`, `IsTerminal`;
   - добавить такой же guard повторной сверки для `PublishAdvertising`/`PublishDiscovering`
     (должен падать сейчас).
3. Проверка без `dotnet`: `git diff --check`, просмотр диффа, сверка имён тестов и ожидаемых
   причин падения; существующие тесты не ослаблены.

## Ожидаемые падения (RED)

- `PublishAdvertising_блокирующийся_первый_подписчик_не_доставляет_устаревшее_событие_после_Stopping`
  и `PublishDiscovering_...` — второй подписчик получает `Advertising`/`Discovering` после
  `Stopping`.
- `PublishTransition_блокирующийся_первый_подписчик_не_доставляет_устаревшее_событие_после_Stopping`
  — второй подписчик получает `Connecting` после `Stopping`.
- `PublishReconnecting_блокирующийся_первый_подписчик_не_доставляет_устаревшее_событие_после_Stopping`
  и `PublishLiveRefresh_...` — второй подписчик получает `Reconnecting`/`Discovering` после
  `Stopping`/`Stopped`.
- `Live_публикации_снимка_проверяют_terminal` — для `PublishAdvertising`/`PublishDiscovering`
  нет захвата гейта/проверки `IsTerminal`.
- `Live_публикации_вызывают_SnapshotChanged_после_освобождения_terminalPublicationGate` — для
  `PublishAdvertising`/`PublishDiscovering` нет освобождения гейта.
- `PublishTransition_повторно_сверяет_актуальность_снимка_и_остановку_перед_доставкой` — для
  `PublishAdvertising`/`PublishDiscovering` нет повторного `lock (_sync)` с
  `ReferenceEquals`/`_snapshot`/`_stopRequested`/`IsTerminal` перед доставкой.
