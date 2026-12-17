# Task 14 — телеметрия в отдельном классе и partial-разбиение координатора (F13)

**Goal:** механически вынести счётчики телеметрии `MonitoringMediaCoordinator` в публичный класс
`MediaSessionTelemetryState` и разбить координатор (было 3249 строк) на partial-файлы, не меняя
поведения. Плюс architecture guard: файл в `src/BabyMonitor.Application/Media/` — не больше 1200
строк, `MonitoringMediaCoordinator*.cs` — partial-части без дублей полей состояния.

**Spec:** `docs/superpowers/specs/2026-12-16-task14-coordinator-split-design.md`

## Файлы

- Create: `src/BabyMonitor.Application/Media/MediaSessionTelemetryState.cs`
- Create: `tests/BabyMonitor.Application.Tests/Media/MediaSessionTelemetryStateTests.cs`
- Split: `MonitoringMediaCoordinator.cs` →
  - `MonitoringMediaCoordinator.cs` — поля/ctor/публичные методы (`StartAsync`, `StopAsync`,
    `Dispose`, `DisposeAsync`, `Snapshot`), `RunAsync`, `RunSessionAsync`, `FinalizeRun*`;
  - `MonitoringMediaCoordinator.Attempts.cs` — `RunChildAttemptAsync`, `RunParentAttemptAsync`,
    `AcceptPeerWithRetriesAsync`, `AttemptKind`, `AttemptOutcome`, `AttemptGeneration`;
  - `MonitoringMediaCoordinator.MediaLoops.cs` — `RunChildMediaLoopAsync`, `RunParentMediaLoopAsync`,
    `TrySendSilenceFrameAsync`, cry-detector хелперы, `CreateCryDetector` и т.п.;
  - `MonitoringMediaCoordinator.Publishing.cs` — `Publish*`, `Fail*`, `SignalStarted`,
    `PublishTransition`, `SetSnapshotLocked`, `CreateSnapshotLocked`, `UpdateAudioLevelPercent`,
    `BuildHealthLocked`, `BuildTelemetryLocked`, `StartMediaWatchdog`, `ActivateMediaAlarm`,
    `OnParentAlarmChanged`, `PublishLiveRefresh`, `IsParentAlarmActiveLocked`, алерты, `IsLossError`.
- Modify: `tests/BabyMonitor.Architecture.Tests/MobileCodeQualityTests.cs` — guard размера файла
  и partial-частей координатора.

## Команды

Build/test — из `C:\Users\teho19\AppData\Local\Temp\gigatool\sdk11`:

```
dotnet build D:\Harness\Work-1\baby-monitor-gold-standard\BabyMonitor.slnx -c Release
dotnet test D:\Harness\Work-1\baby-monitor-gold-standard\BabyMonitor.slnx --no-build -c Release
```

## Steps

- [ ] **Step 1 (TDD):** `MediaSessionTelemetryStateTests` — инкременты, `Build` считает uptime
  через `TimeProvider`, отрицательных значений не бывает, повторный `Reset` обнуляет, `Record*`
  без `Reset` до старта не бросают. Запустить — FAIL (нет типа).
- [ ] **Step 2:** реализовать `MediaSessionTelemetryState` (Interlocked), заменить счётчики
  координатора; `ResetRecord` телеметрии в `StartAsync` и `BuildTelemetryLocked` делегируют в
  `MediaSessionTelemetryState`. Поведение `DroppedFrames`/`RecoveredFrames` (Task 9) сохраняется.
- [ ] **Step 3:** механически разнести координатор по partial-частям; проверить, что логика
  (включая watchdog Task 13 и счётчики Task 9) не изменилась.
- [ ] **Step 4:** добавить guard в `MobileCodeQualityTests`; прогнать Application + Architecture
  тесты — PASS.
- [ ] **Step 5:** full build/test Release, `git diff --check`, commit.
