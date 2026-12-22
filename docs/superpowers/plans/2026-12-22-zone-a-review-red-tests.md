# План: RED-тесты зоны A по находкам ревью

Дата: 2026-12-22. Спека: `docs/superpowers/specs/2026-12-22-zone-a-review-red-tests-design.md`.
Одобрение: прямое указание владельца в задаче (только тесты, production не менять, dotnet не
запускать); активный бланк `TASK.md` содержит одобрение цикла аудита v0.7.3.

## Шаги

1. `MonitoringMediaCoordinatorTests.cs`:
   - добавить `Parent_media_тревога_не_теряется_при_занятом_terminalPublicationGate` (занять
     гейт через reflection, вызвать `ActivateMediaAlarm`, отпустить гейт, проверить
     `Snapshot.ParentAlarmActive`);
   - добавить behavioral-тест блокирующегося live-подписчика: `StopAsync` завершается bounded,
     пока подписчик `PublishLiveRefresh` удерживается;
   - усилить `Parent_Stop_сбрасывает_AudioLevelPercent_в_терминальном_снимке` и
     `Parent_Stop_событие_SnapshotChanged_сбрасывает_CryAiDiagnostics` проверкой полей уже в
     событии `Stopping`;
   - добавить `Отмена_единственного_ожидающего_StartAsync_останавливает_запуск`;
   - добавить reflection-хелперы чтения поля и вызова метода с аргументом.
2. `RtpSequenceTrackerTests.cs`: обновить XML-summary; добавить тест скачка 100→40000 с
   последующими 40000/40001/40003.
3. `RealtimeAuditGuardTests.cs`:
   - включить `PublishReconnecting` в `LivePublicationMethods`;
   - усилить guard terminal: `Wait(0)`, `lock (_sync)`, `IsTerminal`, `Release()` в `finally`;
   - добавить guard, что `handler?.Invoke` идёт после `Release()`;
   - добавить guard атомарности T1: ветка активного запуска в `StartAsync` проверяет
     `_stopRequested`, а `ReleaseStartWaiter` под `_sync` выставляет `_stopRequested = true`.
4. Проверка без dotnet: `git diff --check`, просмотр диффа, сверка имён тестов и ожидаемых
   причин падения; существующие тесты не ослаблены.
