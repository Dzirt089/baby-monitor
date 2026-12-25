# Исправление ducking и фонового обрыва Parent Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** вернуть приглушение других плееров (ducking) при громком звуке от радионяни в паре Child+Parent и не рвать сессию Parent в фоне при включённом ИИ плаче.

**Architecture:** attention Parent считается по фактическому громкому декодированному PCM (ИИ-гейт остаётся на Child); ошибки/таймауты `CryStateAck` и control-записи в транспорте становятся нефатальными, а отправка pong не блокирует чтение control-канала.

**Tech Stack:** C#/.NET for Android, xUnit, существующие fake-адаптеры Application и `ScriptedStream` Infrastructure; без новых NuGet-пакетов.

**Spec:** `docs/superpowers/specs/2026-12-25-fix-ducking-parent-resilience-design.md`

## Global Constraints

- Не менять протокол signaling v2, pairing-криптографию, роли Child/Parent, ApplicationId/versionCode/подпись, signing secrets.
- Не добавлять NuGet-пакеты; Android-типы не переносить в Domain/Application; PCM/Opus не логировать и не сохранять.
- Каждое изменение поведения — сначала падающий тест, затем минимальный код; существующие тесты не ослаблять (осознанные обновления под новое поведение перечислены в задачах).
- Не создавать commit, branch, tag или PR без отдельного указания владельца (AGENTS.md §17); device-сценарии не объявлять проверенными без реального прогона.
- Проверки выполнять доступным SDK/рабочей копией; отчёт о фактически выполненных командах обязателен.

## Review Focus

- Громкий PCM не-плач (ТВ/речь/шум), дошедший до Parent при выключенном/недоступном ИИ или в hold-окне гейта, теперь должен duck-ить; тихий PCM — не должен.
- Тишина/закрытый ИИ-гейт Child не должна давать ложный `attention=true` и не должна скрывать реальную потерю связи.
- `CryStateAck` и control-запись при живой сети/фоне: ошибка или таймаут не рвут сессию Parent; при реально закрытом канале поведение `Failed/MediaFlowLost` сохраняется.
- Зависшая control-запись не должна блокировать чтение pong/обработку heartbeat; после таймаута `_sendLock` должен освободиться, следующая запись пройти.
- Завершение звонка должно повторно запрашивать focus при сохранённом желании attention, но не включать attention без громкого PCM.

---

### Task 1: Parent attention по фактическому PCM

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.MediaLoops.cs` (ProcessDecodedPcmAsync, ок. 897-904)
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Control.cs` (удалить CombineAttention, 22-50)
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs` (удалить ChildCryStateFreshTimeout, _lastChildCryStateAt; XML-доки)
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.ControlPublishing.cs` (строка 50)
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs` (сбросы 352/507/587, комментарий 1049-1052)
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Lifecycle.cs` (сброс 66)
- Test: `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`
- Test: `tests/BabyMonitor.Application.Tests/Media/ChildCryStateFreshnessTests.cs`

**Interfaces:**
- Consumes: `AudioLevelDetector.Process(ReadOnlySpan<byte>)` → `bool dspAttention`; `playback.SetAttention(bool)`; `SetAttentionActive(bool)`.
- Produces: `ProcessDecodedPcmAsync` использует `var attention = levelDetector.Process(...)` без `CombineAttention`; методы/поля, связанные со свежестью CryState для attention, удалены. `_childCryActive`, `_childCryConfirmed`, `_childCryStateReceived` и `UpdateChildCryState` сохраняются.

- [ ] **Step 1: Обновить/добавить падающие тесты**

В `MonitoringMediaCoordinatorTests.cs`:
- переименовать и обновить `Parent_ИИ_отклоняет_громкий_ТВ_и_не_дукает` в `Parent_громкий_PCM_включает_attention_даже_если_ИИ_не_подтвердил_плач`: классификатор 0.05, громкий PCM `0x55`; ждать `classifier.CallCount >= 2`, `Snapshot.CryAiDiagnostics.State == Active && CryConfirmed == false`, `playback.GetAttentionChanges()[^1] == true`, `Snapshot.AttentionActive == true`;
- обновить `Parent_CombineAttention_при_неподтверждённом_плаче_Child_подавляет_attention` в `Parent_громкий_PCM_при_неподтверждённом_CryState_Child_включает_attention`: после `CrySignal(true,false)` и громкого PCM `0x7F` ждать `AttentionActive == true`, `playback.GetAttentionChanges()` содержит `true`, `Snapshot.ChildCryActive == true && ChildCryConfirmed == false`;
- переименовать остальные `Parent_CombineAttention_*` в имена без `CombineAttention` без изменения assertions;
- добавить `Parent_тихий_PCM_при_подтверждённом_плаче_ИИ_и_Child_не_включает_attention`: классификатор 0.95, `CryState(true,true)`, тихий PCM (`DecodedPayloadFill = [0x00]`), 20 кадров → `Snapshot.AttentionActive == false`.

В `ChildCryStateFreshnessTests.cs` переименовать/обновить `Parent_устаревший_Child_CryState_не_подтверждает_attention` в `Parent_устаревший_Child_CryState_не_снимает_attention_по_громкому_PCM`: после `CrySignal(true,true)`, громких кадров и продвижения времени >3 с новые громкие кадры + heartbeat → `Snapshot.AttentionActive == true` и последнее изменение playback attention == `true`.

- [ ] **Step 2: Запустить тесты и убедиться в RED**

Run: `dotnet test BabyMonitor.slnx --filter "FullyQualifiedName~MonitoringMediaCoordinatorTests|FullyQualifiedName~ChildCryStateFreshnessTests"`
Expected: новые/обновлённые тесты падают на старом behavior (attention подавлен ИИ/свежестью).

- [ ] **Step 3: Убрать зависимость attention от ИИ и CryState**

В `MediaLoops.cs` заменить `var attention = CombineAttention(dspAttention, cryDetector);` на `var attention = dspAttention;` (обновить комментарий: attention по громкости PCM, ИИ-гейт на Child). Удалить `CombineAttention` из `Control.cs`. Удалить `ChildCryStateFreshTimeout`, `_lastChildCryStateAt` и все его присваивания/сбросы; поправить XML-доки/комментарии про CryDetector как диагностику Parent. Поля `_childCryActive/_childCryConfirmed/_childCryStateReceived`, `UpdateChildCryState`, `IsChildCryGatePausedLocked` и `CryTransmitGate` не менять.

- [ ] **Step 4: Запустить тесты и убедиться в GREEN**

Run: `dotnet test BabyMonitor.slnx --filter "FullyQualifiedName~MonitoringMediaCoordinatorTests|FullyQualifiedName~ChildCryStateFreshnessTests"`
Expected: все тесты зелёные.

- [ ] **Step 5: Commit (только если владелец явно просил коммит)**

```bash
git add src/BabyMonitor.Application/Media tests/BabyMonitor.Application.Tests/Media
git commit -m "fix(audio): duck on actual parent PCM regardless of cry confirmation"
```

### Task 2: Повторный audio focus после звонка

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Application/Media/PlaybackFocusState.cs` (UpdateCallState, 82-97)
- Test: `tests/BabyMonitor.Application.Tests/Media/PlaybackFocusStateTests.cs`

**Interfaces:**
- Consumes: `PlaybackFocusState.BeginAttention()`, `OnAttentionFocusGranted()`, `UpdateCallState(bool inCall)`.
- Produces: при `UpdateCallState(false)` после активного звонка `AttentionActive == false`, `AttentionDesired` сохраняется, `CanOutput == true`; writer loop повторно вызывает `TryAcquireAttentionFocus`.

- [ ] **Step 1: Написать падающий тест**

Добавить `Окончание_звонка_сбрасывает_AttentionActive_но_сохраняет_желание_attention`: `BeginAttention()` → `OnAttentionFocusGranted()` → `UpdateCallState(true)` → `UpdateCallState(false)`; assert `AttentionDesired == true`, `AttentionActive == false`, `CanOutput == true`.

- [ ] **Step 2: Запустить тест и убедиться в RED**

Run: `dotnet test BabyMonitor.slnx --filter "FullyQualifiedName~PlaybackFocusStateTests"`
Expected: новый тест падает (`AttentionActive == true`).

- [ ] **Step 3: Реализовать сброс AttentionActive при окончании звонка**

В ветке `if (Interlocked.Exchange(ref _callPaused, 0) == 1)` метода `UpdateCallState` добавить `Volatile.Write(ref _attentionActive, 0);` (сохранить `AttentionDesired` и существующее снятие `_focusLost`).

- [ ] **Step 4: Запустить тесты и убедиться в GREEN**

Run: `dotnet test BabyMonitor.slnx --filter "FullyQualifiedName~PlaybackFocusStateTests"`
Expected: все тесты зелёные.

- [ ] **Step 5: Commit (только если владелец явно просил коммит)**

```bash
git add src/BabyMonitor.Application/Media/PlaybackFocusState.cs tests/BabyMonitor.Application.Tests/Media/PlaybackFocusStateTests.cs
git commit -m "fix(audio): re-request duck focus after call ends"
```

### Task 3: Ошибка CryStateAck не завершает сессию Parent

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Control.cs` (PumpParentControlAsync, 125-159)
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.MediaLoops.cs` (вызов PumpParentControlAsync, ок. 639-643)
- Test: `tests/BabyMonitor.Application.Tests/Media/BackgroundResilienceTests.cs`

**Interfaces:**
- Consumes: `IRealtimeTransportSession.SendCryStateAckAsync(CrySignal, CancellationToken)`, `NotifyCleanupFailure(Exception)`, fake `SendCryStateAckHandler`, `RaiseCryStateReceived`, `RaiseHeartbeat`.
- Produces: `private async Task PumpParentControlAsync(IRealtimeTransportSession transport, ChannelReader<CrySignal> reader, CancellationToken cancellationToken)` без `TaskCompletionSource<Error> failure`; ошибки отправки ack наблюдаются и не завершают попытку.

- [ ] **Step 1: Написать падающие регрессионные тесты**

В `BackgroundResilienceTests.cs` добавить:
- `Parent_ошибка_отправки_CryStateAck_не_рвёт_сессию_и_следующий_ack_доставляется`: `SendCryStateAckHandler` первый вызов бросает `IOException`, затем успех; `CrySignal(true,false)`; assert `State == MediaFlowing`, нет `Degraded/Reconnecting/Failed`, `SendCryStateAckCalls >= 2`, последний ack в `GetSentCryStateAcks()` равен сигналу, observer получил `IOException`;
- `Parent_зависший_CryStateAck_не_останавливает_heartbeat_и_сессию_до_восстановления`: handler возвращает незавершённый TCS; поднять `CryState`, двигать fake-время ~5 с с `AdvanceWithLiveParentMediaAsync`, затем завершить TCS; assert `MediaFlowing`, `ParentAlarmActive == false`, нет деградации; после освобождения повторный `CryState` даёт новый ack;
- `Parent_при_закрытом_гейте_ИИ_ошибка_CryStateAck_не_поднимает_тревогу_и_не_рвёт_сессию`: подключить Parent, поднять `CrySignal(true,false)`, ack всегда падает, 5–10 с fake-времени без медиа с heartbeat каждые 500 мс и повторным `CryState(true,false)`; assert сессия не `Degraded/Reconnecting/Failed`, `ParentAlarmActive == false`, `AttentionActive == false`.

- [ ] **Step 2: Запустить тесты и убедиться в RED**

Run: `dotnet test BabyMonitor.slnx --filter "FullyQualifiedName~BackgroundResilienceTests"`
Expected: новые тесты падают (сессия уходит в ошибку/деградацию из-за ack).

- [ ] **Step 3: Сделать ошибку acks нефатальной**

В `PumpParentControlAsync` убрать параметр `failure`; внутренний catch после фильтра cancellation заменить на `catch (Exception exception) when (exception is not OutOfMemoryException) { NotifyCleanupFailure(exception); }` без `return`/`TrySetResult`. Обновить вызов в `MediaLoops.cs`. Не подавлять `OperationCanceledException` при отмене попытки.

- [ ] **Step 4: Запустить тесты и убедиться в GREEN**

Run: `dotnet test BabyMonitor.slnx --filter "FullyQualifiedName~BackgroundResilienceTests|FullyQualifiedName~AckChannelBoundsTests|FullyQualifiedName~MonitoringMediaCoordinatorTests"`
Expected: все тесты зелёные, включая существующий тест отправки CryStateAck.

- [ ] **Step 5: Commit (только если владелец явно просил коммит)**

```bash
git add src/BabyMonitor.Application/Media tests/BabyMonitor.Application.Tests/Media/BackgroundResilienceTests.cs
git commit -m "fix(media): observe CryStateAck failures without ending session"
```

### Task 4: Transport control-write timeout, nonfatal errors и неблокирующий pong

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Infrastructure/Realtime/SipsorceryTransportOptions.cs`
- Modify: `src/BabyMonitor.Infrastructure/Realtime/SipsorceryRealtimeTransportSession.cs`
- Test: `tests/BabyMonitor.Infrastructure.Tests/Realtime/SipsorceryTransportOptionsTests.cs`
- Test: `tests/BabyMonitor.Infrastructure.Tests/Realtime/SipsorcerySessionHardeningTests.cs`

**Interfaces:**
- Consumes: `SipsorceryTransportOptions` ctor (добавляется последним `TimeSpan? controlWriteTimeout = null`), `SignalingOptions.TimeProvider`, `ScriptedStream.OnWrite`, `EnqueuedRead`, `ActiveWrites`.
- Produces: `SipsorceryTransportOptions.ControlWriteTimeout` (default 5 с, >0); `SendControlFrameAsync` с таймаутом/нефатальной ошибкой при живом соединении; `ControlPumpAsync` планирует pong через отдельную отслеживаемую задачу и продолжает читать входящие кадры.

- [ ] **Step 1: Написать падающие тесты опций и транспорта**

`SipsorceryTransportOptionsTests`:
- default `ControlWriteTimeout == 5 с`;
- custom значение сохраняется;
- `controlWriteTimeout <= TimeSpan.Zero` → `ArgumentOutOfRangeException`.

`SipsorcerySessionHardeningTests`:
- `I12_ошибка_записи_CryStateAck_не_переводит_сессию_в_Failed_и_следующий_control_кадр_отправляется`: `OnWrite` для первого CryStateAck бросает `IOException`; первый вызов бросает исключение, но `State == Connected`, `LastError == null`, `IsClosed == false`; после снятия ошибки следующий control-кадр пишется успешно;
- `I13_pong_от_peer_обрабатывается_пока_запись_CryStateAck_зависла`: `OnWrite` CryStateAck ждёт `DisposedToken` (держит `_sendLock`), запустить `SendCryStateAckAsync`; затем `EnqueueRead(Ping)` и `EnqueueRead(Pong)`; `HeartbeatReceived` срабатывает, пока запись ack ещё висит, `State == Connected`; закрытие завершает запись `ActiveWrites == 0`;
- `I14_ошибка_записи_pong_не_рвёт_сессию_до_heartbeat_таймаута`: `OnWrite` Pong бросает `IOException`; после `EnqueueRead(Ping)` сессия `Connected`, затем по heartbeat-таймауту `HeartbeatMissed` и закрытие;
- `I15_таймаут_control_write_освобождает_sendLock_и_следующая_запись_проходит`: `OnWrite` Settings ждёт `CancellationToken` и бросает `IOException`; с коротким `ControlWriteTimeout` вызов завершается `TimeoutException` без `Failed`, `State == Connected`; повторный `SendSettingsAsync` успешно пишет кадр.

- [ ] **Step 2: Запустить тесты и убедиться в RED**

Run: `dotnet test BabyMonitor.slnx --filter "FullyQualifiedName~SipsorceryTransportOptionsTests|FullyQualifiedName~SipsorcerySessionHardeningTests"`
Expected: новые тесты падают (таймаута/опции нет, ошибка write даёт `Failed`, pong блокирует чтение).

- [ ] **Step 3: Реализовать ControlWriteTimeout и нефатальную control-запись**

В `SipsorceryTransportOptions`: константа `DefaultControlWriteTimeoutValue = TimeSpan.FromSeconds(5)`, последний параметр `TimeSpan? controlWriteTimeout = null`, проверка `<= TimeSpan.Zero`, свойство `ControlWriteTimeout` с XML-доком (не связывать валидацией с heartbeat). В сессии сохранить `_controlWriteTimeout`.

В `SendControlFrameAsync`: запускать `send(linkedCts.Token)` и `Task.Delay(_controlWriteTimeout, _timeProvider, linkedCts.Token)`; при победе таймаута отменить linkedCts, дождаться send-задачи, наблюдать её ошибку, затем: при отмене caller token/закрытом соединении/не Connected — существующая ветка `FailSession`/`RealtimeTransportClosedException`, иначе `ObserveFailure(new TimeoutException(...))` и `throw new TimeoutException(...)` без `FailSession/Abort`. При fault send-задачи: caller cancellation → OCE; State != Connected/closed → `FailSession(MediaFlowLost())` + `RealtimeTransportClosedException`; иначе `ObserveFailure(exception)` и проброс исходного исключения без `FailSession/Abort`. Синхронное исключение из `send(...)` обрабатывать так же, как fault.

`SendHeartbeatPingAsync` перевести на `SendControlFrameAsync(token => _signalingConnection.SendPingAsync(ReadOnlyMemory<byte>.Empty, token), _lifetimeToken)`; catch non-OOM остаётся наблюдением.

- [ ] **Step 4: Реализовать неблокирующую отправку pong**

В `SipsorceryRealtimeTransportSession` добавить поле активной задачи pong (`_pendingPongTask`) и последнего payload; на `Ping` в `ControlPumpAsync` не делать `await SendPongAsync` в цикле чтения, а планировать одну фоновую задачу, которая отправляет последний payload через `SendControlFrameAsync`; ошибки pong (кроме отмены lifetime) наблюдать через `ObserveFailure`, не вызывать `FailSession`; новые Ping во время записи обновляют payload для следующей отправки. Включить `_pendingPongTask` в `GetPumpTasks()`. При закрытии/отмене задача должна завершиться/дождаться как остальные pump-ы.

- [ ] **Step 5: Запустить тесты и убедиться в GREEN**

Run: `dotnet test BabyMonitor.slnx --filter "FullyQualifiedName~SipsorcerySessionHardeningTests|FullyQualifiedName~SipsorceryTransportOptionsTests|FullyQualifiedName~SipsorceryControlMessagesLoopbackTests|FullyQualifiedName~SipsorceryHeartbeatTests"`
Expected: новые и существующие I01/I11/closed-channel/heartbeat тесты зелёные.

- [ ] **Step 6: Commit (только если владелец явно просил коммит)**

```bash
git add src/BabyMonitor.Infrastructure/Realtime tests/BabyMonitor.Infrastructure.Tests/Realtime
git commit -m "fix(realtime): harden control writes and pong handling against background stalls"
```

### Task 5: Документация и финальная проверка

**Recommended Skill:** `superpowers:verification-before-completion`

**Files:**
- Modify: `CHANGELOG.md` (раздел `[Unreleased]`)
- Modify: `DECISIONS.md` (решение: attention по фактическому PCM; control-write устойчивость)
- Modify: `docs/operations/device-test-checklist-v0.3.0.md` (ожидания ducking/hold и фоновой проверки без статуса PASS)
- Modify: `TASK.md` (строка прогресса; одобрение плана не заполнять без владельца)

- [ ] **Step 1: Обновить документацию**

Кратко описать оба исправления и новые тестовые сценарии; указать, что device-проверка не выполнена и ждёт владельца; не менять версию/тег без отдельного указания.

- [ ] **Step 2: Полный прогон проверок**

Run: `dotnet build BabyMonitor.slnx -c Release` → 0 warnings/0 errors.
Run: `dotnet test BabyMonitor.slnx --no-build -c Release` → все тесты зелёные.
Run: `git diff --check` → чисто.
Если формат/анализ недоступны из-за SDK — честно указать в отчёте, не заявлять проверку выполненной.

- [ ] **Step 3: Финальное независимое ревью diff субагентом**

Проверить: scope не расширен; протокол v2/роли/pairing не изменены; тесты не ослаблены; новые регрессионные тесты действительно падали до фикса (RED-подтверждение из отчётов задач); нет утечек/секретов/PII.

- [ ] **Step 4: Commit (только если владелец явно просил коммит)**

```bash
git add CHANGELOG.md DECISIONS.md docs/operations/device-test-checklist-v0.3.0.md TASK.md
git commit -m "docs: record ducking and parent background resilience fixes"
```

### Финальная волна исправлений по независимому ревью (2026-12-25)

**Files:**
- Modify: `src/BabyMonitor.Application/Media/PlaybackFocusState.cs`, `tests/BabyMonitor.Application.Tests/Media/PlaybackFocusStateTests.cs`
- Modify: `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`, `tests/BabyMonitor.Application.Tests/Media/ChildCryStateFreshnessTests.cs`, `tests/BabyMonitor.Application.Tests/Media/BackgroundResilienceTests.cs`, `tests/BabyMonitor.Application.Tests/Media/MediaTestFakes.cs`
- Modify: `src/BabyMonitor.Infrastructure/Realtime/SipsorceryRealtimeTransportSession.cs`, `tests/BabyMonitor.Infrastructure.Tests/Realtime/SipsorcerySessionHardeningTests.cs`
- Modify: `CHANGELOG.md`, `DECISIONS.md`

- [x] **Important (legacy focus API 24–25):** добавить `_attentionFocusHeld` в `PlaybackFocusState` (grant → true, `EndAttention`/`Reset` → false, `UpdateCallState(false)` не сбрасывает); `EndAttention().AbandonFocus` отражает удержание focus. RED: тест grant → звонок → окончание звонка → `EndAttention().AbandonFocus == true`; плюс тест отсутствия ложного abandon без grant/после Reset. Проверить modern/существующие тесты и `AbandonAudioFocusLocked` под lock.
- [x] **Minor 1:** обновить устаревшие имена/сообщения трёх тестов `MonitoringMediaCoordinatorTests` в терминах «громкий PCM включает attention», assertions не менять.
- [x] **Minor 2:** тихий тест ждёт `playback.WriteCalls` (20 обработанных кадров) и проверяет `Assert.DoesNotContain(true, playback.GetAttentionChanges())`.
- [x] **Minor 3:** `ChildCryStateFreshnessTests` ждёт обработанные кадры (`WriteCalls`) и проверяет отсутствие промежуточного `false` после первого `true`.
- [x] **Minor 4:** обновить XML-док `BackgroundResilienceTests`; задавать `SendCryStateAckHandler` потокобезопасно (под `_sync` fake/через хелпер), не ослабляя тесты.
- [x] **Minor 5:** `SendPendingPongsAsync` при выходе по отмене сбрасывает `_pongPending = false` в финальном `lock (_sync)`.
- [x] **Minor 6/7 (оценить):** cleanup `timeoutTask` на успешном пути и дублирующий `ObserveFailure` — закрыть минимально с тестами, если безопасно; иначе зафиксировать как принятые/отложенные.
- [x] **Minor 8:** уточнить CHANGELOG/DECISIONS: `_sendLock` освобождается после завершения отменённой send-задачи при кооперативной отмене потока; зафиксировать остаточный риск.
- [x] **Проверки:** RED на Important → GREEN; полный build Release и `dotnet test BabyMonitor.slnx` из `sdk11`; `git diff --check`; отчёт `final-fix-report.md`.
