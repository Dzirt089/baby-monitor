# Дизайн Task 14: `MediaSessionTelemetryState` и partial-файлы координатора (F13)

## Контекст
`MonitoringMediaCoordinator.cs` вырос до 3249 строк. Находка F13 — координатор сложно читать и
сопровождать. Task 13 вынес watchdog; Task 9 добавил в телеметрию `DroppedFrames`/`RecoveredFrames`.

## Решение

### 1. `MediaSessionTelemetryState` (Application.Media)
Публичный `sealed` класс, потокобезопасный (Interlocked), держит счётчики и стартовое время:

- `Reset(DateTimeOffset now)` — обнуляет все счётчики и фиксирует `now`.
- `RecordSent()`, `RecordReceived()` — инкремент кадров + запись времени последнего кадра (через
  переданный `TimeProvider`).
- `RecordReconnectAttempt()`, `RecordDropped()`, `RecordRecovered()` — инкременты.
- `MediaSessionTelemetry Build(TimeProvider timeProvider, DateTimeOffset? lastMediaFrameAt)` —
  собирает immutable снимок: счётчики, uptime = max(0, now − startedAt), lastMediaFrameAt.

Конструктор принимает `TimeProvider` (для записи времени кадров, как сейчас
`RecordMediaFrameTimestamp`), чтобы не протаскивать `TimeProvider` в каждый вызов `Record*`.
`Build` сохраняет сигнатуру из брифа.

Поведение координатора не меняется: `StartAsync`/повторный запуск вызывают `Reset(now)`, а
`BuildTelemetryLocked` — `Build(_timeProvider, lastMediaFrameAt)`. `DroppedFrames` и
`RecoveredFrames` считаются теми же `RecordDropped()`/`RecordRecovered()`, что соответствуют
`Interlocked.Increment(ref _droppedFrames)`/`_recoveredFrames` в decode/FEC-ветках.

### 2. Partial-разбиение координатора
`public sealed partial class MonitoringMediaCoordinator`. Файлы:

| Файл | Содержимое |
|---|---|
| `MonitoringMediaCoordinator.cs` | using, XML-доки класса, константы, все `readonly`-поля, изменяемые поля состояния (единственное место!), ctor, `Role`, `Snapshot`, `SnapshotChanged`, `StartAsync`, `StopAsync`, `AwaitStartingPublicationOrForceAsync`, `Dispose`, `DisposeAsync`, `RunAsync`, `RunSessionAsync`, `AttemptGeneration`, `Finalize*` |
| `MonitoringMediaCoordinator.Attempts.cs` | `RunChildAttemptAsync`, `RunParentAttemptAsync`, `AcceptPeerWithRetriesAsync`, `AttemptKind`, `AttemptOutcome`, `RegisterAttempt`/`UnregisterAttempt`/`OnNetworkChanged`? — `OnNetworkChanged`/`RegisterAttempt`/`UnregisterAttempt` связаны с попытками |
| `MonitoringMediaCoordinator.MediaLoops.cs` | `RunChildMediaLoopAsync`, `RunParentMediaLoopAsync`, `TrySendSilenceFrameAsync`, `CreateCryDetector`, `CurrentSensitivityPreset`, `CombineAttention`, `AlwaysEnabledCryDetectionSettings` |
| `MonitoringMediaCoordinator.Publishing.cs` | `Publish*`, `Fail*`, `SignalStarted`, `PublishTransition`, `SetSnapshotLocked`, `CreateSnapshotLocked`, `UpdateAudioLevelPercent`, `BuildHealthLocked`, `BuildTelemetryLocked`, `StartMediaWatchdog`, `ActivateMediaAlarm`, `OnParentAlarmChanged`, `PublishLiveRefresh`, `IsParentAlarmActiveLocked`, `IsLossError`, `OnHeartbeat`, `EvaluateParentAlarm`, `PruneCompleted`, `UpdateTransportState`, `SetCaptureActive`, `SetPlaybackActive`, `RecordSentFrame`, `RecordReceivedFrame` (тонкие делегаты в телеметрию), release-хелперы и маппинги ошибок |

Partial-файлы не дублируют поля состояния: изменяемые поля остаются только в головном
`MonitoringMediaCoordinator.cs`. Guard проверяет это и лимит 1200 строк на файл в
`src/BabyMonitor.Application/Media/`.

### 3. Guard `MobileCodeQualityTests`
- `Файлы_Media_Application_не_превышают_1200_строк`: любой `.cs` в `src/BabyMonitor.Application/Media/`
  ≤ 1200 строк (считаем `\n`, пустые/комментарии включены — консервативно).
- `Partial_части_координатора_без_дублей_полей_и_состояния`: находим все файлы
  `MonitoringMediaCoordinator*.cs`; каждый (`кроме головного`) — `partial`-часть и не объявляет
  `class MonitoringMediaCoordinator` без `partial`; поля состояния (`private ... _...` без `readonly`)
  не дублируются между файлами; все объявлены в головном файле. Головной файл объявляет
  `sealed partial class`.

## Отклонения / риски
- Механическая разбивка без изменения логики; компиляция и полный набор тестов — основной
  критерий корректности.
- `MediaSessionTelemetryState.Build` по брифу принимает `DateTimeOffset? lastMediaFrameAt` —
  координатор передаёт сохранённый `MediaSessionTelemetryState` сам (упрощение: состояние хранит
  timestamp, `Build` может опираться на переданный `timeProvider` для uptime).
