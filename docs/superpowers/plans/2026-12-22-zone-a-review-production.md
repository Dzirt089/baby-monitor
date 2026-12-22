# План: production-исправления зоны A по находкам ревью (GREEN)

Дата: 2026-12-22. Спека: `docs/superpowers/specs/2026-12-22-zone-a-review-production-design.md`.
Одобрение: прямое указание владельца в текущей задаче (production-правки зоны A, тесты не
менять, dotnet build/test не запускать); цикл аудита v0.7.3 одобрен в `TASK.md`.

## Шаги

1. `MonitoringMediaCoordinator.cs` / `.Lifecycle.cs` — T1:
   - `ReleaseStartWaiter` получает признак остановки при уходе последнего ожидающего,
     под `_sync` уменьшает счётчик, при переходе в 0 у активного run выставляет
     `_stopRequested = true` и возвращает захваченные `runCts`/`runTask`;
   - `CancelRunAndWaitAsync` принимает захваченные `runCts`/`runTask` и не берёт lock;
   - ветка активного запуска `StartAsync` под `_sync` отклоняет `_stopRequested`;
     в finally нормального завершения счётчик уменьшается без остановки запуска.
2. `MonitoringMediaCoordinator.Publishing.cs` — live-публикации:
   - `PublishLiveRefresh`, `UpdateAudioLevelPercent`, `UpdateCryAiDiagnostics`: перенести
     `handler?.Invoke` за `finally { _terminalPublicationGate.Release(); }`;
   - `PublishReconnecting`: добавить `Wait(0)`, проверку `IsTerminal` под `_sync`,
     `Release()` в `finally`, вызов handler после release.
3. `MonitoringMediaCoordinator.Lifecycle.cs` — `OnParentAlarmChanged` и `ActivateMediaAlarm`:
   - `OnParentAlarmChanged`: release гейта до handler;
   - `ActivateMediaAlarm`: под `_sync` до гейта проверить состояние и выставить
     `_mediaAlarmActive = true` (helper), затем `Wait(0)`, под гейтом перестроить снимок,
     release в `finally`, handler после release.
4. `RtpSequenceTracker.cs`: для `delta > 0x8000` отличать reorder (обратное расстояние
   `<= MaxLostFrames`) от большого скачка вперёд (сброс базы, возврат 0); сохранить
   последовательную потерю, reorder и wrap-around. Зафиксировать в отчёте арифметическое
   расхождение теста `40001→40003` (ожидается `2`, по семантике `delta - 1` — `1`), тест не
   менять.
5. Проверка без dotnet: статически сверить сигнатуры/порядок токенов для
   `RealtimeAuditGuardTests`, проверить `git diff --check`, просмотреть итоговый diff.
