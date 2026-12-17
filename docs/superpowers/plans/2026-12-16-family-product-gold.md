# «Семейный продукт — золотой стандарт»: план исправлений

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Закрыть все 43 находки аудита `family-product-audit-2026-12-16.md`: сделать «звонок не рвёт связь» и «ducking плеера громким звуком ребёнка» надёжными и проверяемыми, убрать ночные terminal-Failed и resource-churn, довести UI/UX и инженерию до «золотого стандарта» семьи.

**Architecture:** Основные изменения — в `BabyMonitor.Application` (чистые классы политик/состояний с тестами), интеграция — в `MonitoringMediaCoordinator`, `AndroidAudioPlaybackSession`/`AndroidAudioCapture`, `MonitoringForegroundService` и `BabyMonitor.App`. Android-обвязка без раннера тестируется guard-тестами ресурсов/манифеста и device-чеклистом (D12).

**Tech Stack:** .NET 10, C# 14, .NET for Android (net10.0-android), xUnit v3, hand-written fakes с `FakeTimeProvider`, Architecture.Tests (XML/исходники), GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-12-16-family-product-gold-audit.md`
**Audit:** `D:\Harness\Work-1\family-product-audit-2026-12-16.md`
**Ветка/HEAD:** `feature/gold-standard` (worktree `baby-monitor-gold-standard`), HEAD старта `2dfbbd4`.

**Scope check (writing-plans):** аудит затрагивает несколько подсистем (медиа/надёжность, Android/UI, verification/CI). План один, но разбит на независимо проверяемые фазы A–D: каждая фаза сама по себе оставляет решение собирающимся и тесты зелёными; внутри фазы задачи идут по зависимостям. Если объём покажется большим для одного цикла — фазы A и B–C можно исполнять отдельными подпланами без изменения нумерации задач.

## Global Constraints

- Правила кода — `MOBILE.md` и `AGENTS_baby_monitor.md`: слои `Domain → Application → Infrastructure → Platform.Android → App`; никаких Android-типов в Application/Domain; `sealed`; file-scoped namespaces; 4 пробела; Allman; XML-доки на русском; `TimeProvider` вместо `DateTime.Now/UtcNow`; без пустых `catch`, без `async void` в библиотеках, без «проглоченных» ошибок; аудио/PCM/секреты не логируются.
- Новые NuGet-пакеты и Android-тест-раннеры не добавляются без отдельного решения владельца (D12). Строки пользователя — в `Resources/values/strings.xml`; для `Platform.Android` — через `AndroidStringResources` с fallback и guard-тестом.
- Не менять протокол signaling, pairing-криптографию, роли Child/Parent, ApplicationId/versionCode/подпись, `global.json`, signing secrets.
- В этом окружении build/test запускать из `C:\Users\teho19\AppData\Local\Temp\gigatool\sdk11` с путём к `D:\Harness\Work-1\baby-monitor-gold-standard\BabyMonitor.slnx` (SDK 11; `global.json` пиннит отсутствующий 10.0.400):
  - `dotnet build D:\Harness\Work-1\baby-monitor-gold-standard\BabyMonitor.slnx -c Release`
  - `dotnet test D:\Harness\Work-1\baby-monitor-gold-standard\BabyMonitor.slnx --no-build -c Release`
  - `dotnet test ... --filter "FullyQualifiedName~<ИмяТеста>"` — точечный прогон.
- TDD: сначала падающий тест, затем минимальный код; существующие поведенческие тесты не ослаблять. Изменение продукта по D1/D4/D8/D5/D6/D7/D11/D12 явно фиксируется в `DECISIONS.md` и соответствующей спеке; старые тесты, закреплявшие отменённое поведение, помечаются как устаревшие по спеке и переписываются на новое ожидание.
- Каждая задача заканчивается зелёным build/test и коммитом. Device-сценарии не заявляются PASS без реального прогона владельцем.
- Полный quality gate перед финалом: build 0 warnings/0 errors; все тесты зелёные; `dotnet format ... --verify-no-changes` (на копии без `global.json`); `git diff --check`; `dotnet list ... package --vulnerable --include-transitive` — чисто.

## Review Focus

Пять классов входа/отказов, которые вероятнее всего укусят пользователя (спека молчит — поведение должно быть предсказуемым; тест на каждый класс добавлен в задачу-владелец):

1. **Входящий звонок на любом из устройств во время «Звук передаётся»** — сессия не уходит в Failed, транспорт не рвётся, после звонка звук и ducking возвращаются (Task 1, 2, 3, 24).
2. **Долгая (минуты) потеря Wi-Fi ночью и повторные обрывы** — `Reconnecting`, а не terminal Failed; явный Stop завершает; восстановление после возврата сети (Task 4, 5, 24).
3. **Тихий шум/одиночный щелчок vs громкий плач при играющем плеере** — нет ложного ducking, ducking удерживается и возвращает громкость; в DND тревога слышна при выданном разрешении (Task 6, 15, 24).
4. **Потерянные/битые Opus-пакеты** — один повреждённый кадр не рвёт сессию; FEC/телеметрия не логируют аудио (Task 8, 9).
5. **Повторный запуск приложения при активной сессии и несколько trusted peer** — пользователь возвращается в мониторинг без повторного выбора роли; нет молчаливого подключения не к тому устройству (Task 17, 22).

## Трассировка находок → задачи

| Находки | Задача |
|---|---|
| F01 | Task 1 |
| F02 | Task 2 |
| F03, F04 | Task 3 |
| F11, F12 | Task 4 |
| F14, F38 | Task 5 |
| F07, F08 | Task 6 |
| F09 | Task 7 |
| F16 | Task 8 |
| F42 | Task 9 |
| F17 | Task 10 |
| F05 | Task 11 (плюс тесты Task 1, 2, 11) |
| F15 | Task 12 |
| F13 | Task 13, Task 14 |
| F18 | Task 15 |
| F35 | Task 16 |
| F19, F20, F25 | Task 17 |
| F21, F22, F32 | Task 18 |
| F23, F24, F34 | Task 19 |
| F26, F27 | Task 20 |
| F28, F29, F30, F31, F33 | Task 21 |
| F41 | Task 22 |
| F43 | Task 23 |
| F06, F10, F36, F37, F39, F40 | Task 24 (device-only, владелец) |

---

### Task 1: Focus-state и исправление F01 (звонок не снимает фокусную паузу)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Create: `src/BabyMonitor.Application/Media/PlaybackFocusState.cs`
- Create: `tests/BabyMonitor.Application.Tests/Media/PlaybackFocusStateTests.cs`
- Modify: `src/BabyMonitor.Platform.Android/Audio/AndroidAudioPlaybackSession.cs`

**Interfaces:**
- Produces: `public sealed class PlaybackFocusState` в `BabyMonitor.Application.Media`:
  - `bool AttentionDesired { get; }`, `bool AttentionActive { get; }`, `bool DuckActive { get; }`, `bool FocusLost { get; }`, `bool CallPaused { get; }`, `bool CanOutput { get; }`
  - `void BeginAttention()`, `AttentionEndResult EndAttention()`, `void OnFocusLost()`, `void OnFocusGained()`, `void OnLossTransientCanDuck()`, `void OnAttentionFocusGranted()`, `bool UpdateCallState(bool inCall)`, `void Reset()`
  - `public readonly record struct AttentionEndResult(bool AbandonFocus, bool ResumeOutput)`
- `EndAttention()` сбрасывает `AttentionDesired/DuckActive/AttentionActive`, но **не трогает `FocusLost`**; `ResumeOutput == !FocusLost && !CallPaused`; `UpdateCallState(false)` после `true` сбрасывает `FocusLost`.

- [ ] **Step 1: Написать падающие тесты** в `PlaybackFocusStateTests.cs`:
  - `После_внешнего_Loss_EndAttention_не_снимает_фокусную_паузу`: `BeginAttention(); OnAttentionFocusGranted(); OnFocusLost(); var end = EndAttention(); Assert.False(end.ResumeOutput); Assert.True(state.FocusLost); Assert.False(state.CanOutput);`
  - `После_Gain_вывод_возобновляется`: `...OnFocusLost(); OnFocusGained(); EndAttention()` → `ResumeOutput == true`.
  - `LossTransientCanDuck_поднимает_duck_и_EndAttention_его_сбрасывает`.
  - `Окончание_звонка_снимает_focusLost`: `UpdateCallState(true)`, `OnFocusLost()`, `UpdateCallState(false)` → `false` и `FocusLost == false`.
- [ ] **Step 2: Запустить** `dotnet test ... --filter "FullyQualifiedName~PlaybackFocusStateTests"` — Expected: FAIL (тип отсутствует).
- [ ] **Step 3: Реализовать `PlaybackFocusState`** (volatile-поля или `Interlocked`, без Android-типов) и переписать `AndroidAudioPlaybackSession` на него: заменить int-поля `_attentionDesired/_attentionActive/_focusLost/_duckActive/_callPaused` на `private readonly PlaybackFocusState _focusState = new();`; в `SetAttention(false)` вызывать `EndAttention()` и **убрать** `Interlocked.Exchange(ref _focusLost, 0)`; `ResumeIfPossible`/writer loop проверяют `_focusState.CanOutput`; `TryAcquireAttentionFocus` — `AttentionDesired/AttentionActive`; `OnAudioFocusLost/Gained/LossTransientCanDuck` и `RefreshCallState` — соответствующие методы; в `StopCoreAsync` — `_focusState.Reset()`.
- [ ] **Step 4: Запустить** тесты PlaybackFocusState и `dotnet build ... -c Release` — Expected: PASS, 0/0.
- [ ] **Step 5: Commit** `git add src/BabyMonitor.Application/Media/PlaybackFocusState.cs tests/BabyMonitor.Application.Tests/Media/PlaybackFocusStateTests.cs src/BabyMonitor.Platform.Android/Audio/AndroidAudioPlaybackSession.cs && git commit -m "fix(audio): не снимать focusLost при завершении attention"`.

---

### Task 2: AudioRecoveryBackoff (F02)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Create: `src/BabyMonitor.Application/Media/AudioRecoveryBackoff.cs`
- Create: `tests/BabyMonitor.Application.Tests/Media/AudioRecoveryBackoffTests.cs`
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs` (константа `AudioRecoveryRetryPeriod`, capture-capture retry `:1171/:1246-1248/:1289/:1326`, playback retry `:1532-1551`)
- Modify: `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`

**Interfaces:**
- Produces: `public sealed class AudioRecoveryBackoff` в `BabyMonitor.Application.Media`:
  - `AudioRecoveryBackoff(TimeSpan? initial = null, TimeSpan? max = null, double factor = 2.0)` (defaults 500 мс / 5 с / 2.0; validation: initial > 0, max >= initial, factor 1..4)
  - `TimeSpan CurrentDelay { get; }`, `TimeSpan NextDelay()` (возвращает текущий и увеличивает до cap), `void Reset()`
- Coordinator: локальные `captureBackoff` и `playbackBackoff` на attempt; при неудаче — `nextCaptureRetryAt = now + captureBackoff.NextDelay()` / `playbackRetryDelay = Task.Delay(playbackBackoff.NextDelay(), ...)`; при успешном старте capture/playback — `Reset()`.

- [ ] **Step 1: Написать тесты**:
  - `AudioRecoveryBackoffTests.NextDelay_растёт_500_1000_2000_4000_5000_и_дальше_5000` и `Reset_возвращает_500`.
  - Coordinator: `Child_во_время_звонка_пересоздаёт_capture_не_чаще_backoff` — `FakeAudioCapture.EnqueueStartFailure(CaptureUnavailable)` несколько раз; после 3 с fake-времени `harness.Capture.StartCalls <= 4` (а не 7+); после успешного старта следующий отказ снова ретраится через 500 мс.
  - Coordinator: `Parent_во_время_звонка_пересоздаёт_playback_не_чаще_backoff` — то же для `FakeAudioPlayback.StartCalls`.
- [ ] **Step 2: Запустить** фильтр по новым тестам — Expected: FAIL.
- [ ] **Step 3: Реализовать класс и подключить** в `RunChildMediaLoopAsync`/`RunParentMediaLoopAsync`, удалить неиспользуемую `AudioRecoveryRetryPeriod`.
- [ ] **Step 4: Запустить** `dotnet test ... --filter "FullyQualifiedName~AudioRecoveryBackoff|FullyQualifiedName~не_чаще_backoff"` — Expected: PASS.
- [ ] **Step 5: Commit** `fix(media): backoff переоткрытия аудиоустройства во время звонка`.

---

### Task 3: First-frame timeout и terminal cleanup (F03, F04)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs` (`StartMediaWatchdog`/`OnMediaWatchdogTick` `:2139-2213`; `PublishConnected` `:2331`; parent loop `:1493-1500,1578-1582,1757-1760`; child loop `:1195-1200` если нужно)
- Modify: `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`

**Interfaces:**
- `StartMediaWatchdog(..., DateTimeOffset connectedAt, bool isReconnect)`; новый `private static readonly TimeSpan ReconnectFirstFrameTimeout = TimeSpan.FromSeconds(8);`; для проверки первого кадра — `var mediaTimeout = isReconnect ? ReconnectFirstFrameTimeout : _healthMonitor.MediaTimeout;` и `now - connectedAt >= mediaTimeout`. `connectedAt` фиксируется при `PublishConnected()` каждой попытки и передаётся в media loop.
- В parent loop: отдельный `using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(mediaCts.Token);` для `ReceiveAudioAsync(receiveCts.Token)`; при `TerminalFailure` отменять только `receiveCts` (`CancelAndObserveAsync(receiveCts, moveTask)`), не `mediaCts`; `await received.DisposeAsync()` обернуть в `try/catch (Exception ex) { Log.Warn(...); }` без подмены `AttemptOutcome`.

- [ ] **Step 1: Написать/обновить тесты**:
  - `Parent_на_reconnect_медленный_первый_кадр_не_срывает_попытку_за_2с`: установить сессию, сэмулировать обрыв, на второй попытке после Connected подождать 3 с fake-времени, затем подать первый кадр — состояние не Failed, `StartCalls == 2`, затем MediaFlowing.
  - `Parent_терминальная_ошибка_ретрая_playback_не_маскируется_SessionLost` — заменить/усилить существующий `Parent_не_recoverable_ошибка_ретрая_playback_даёт_terminal_Failed`: проверить `Failed.Error.Code == AudioErrorCodes.PlaybackUnavailable`.
  - Существующий `Parent_без_первого_аудиокадра_уходит_в_reconnect_по_watchdog` оставить для первичной попытки (2 с).
- [ ] **Step 2: Запустить** новые тесты — Expected: FAIL (3 с срывает попытку; ошибка может подмениться).
- [ ] **Step 3: Реализовать** изменения в координаторе.
- [ ] **Step 4: Запустить** `dotnet test ... --filter "FullyQualifiedName~first|FullyQualifiedName~медленный_первый_кадр|FullyQualifiedName~не_маскируется"` — Expected: PASS.
- [ ] **Step 5: Commit** `fix(media): grace-таймаут первого кадра на reconnect и безопасное завершение попытки`.

---

### Task 4: Ночная надёжность — установленная сессия не уходит в terminal Failed (F11, F12)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Application/Monitoring/ReconnectPolicy.cs` (новый `GetReconnectDelay(int attempt)`)
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs` (`RunSessionAsync` `:629-741`, `WaitForLanNetworkAsync`/`FailUnrecoveredNetwork` `:2733-2780`)
- Modify: `tests/BabyMonitor.Application.Tests/Monitoring/ReconnectPolicyTests.cs`
- Modify: `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`

**Interfaces:**
- `ReconnectPolicy.GetReconnectDelay(int attempt)`: `attempt >= 1`, без верхнего предела; задержка считается с `Math.Min(attempt, MaxAttempts)` и тем же jitter/cap. `CanAttempt`/`GetDelay` не меняют семантику.
- `RunSessionAsync`: `var established = false;` → после попытки `established |= outcome.MediaFlowing;` (также попытка, вернувшая SetupFailure/SessionLost после Connected, считается установленной; фиксируется отдельным флагом при `PublishConnected`). Для `established`:
  - сеть: `WaitForLanNetworkAsync(runToken, publishReconnecting: true, waitUntilNetwork: true)` ждёт бесконечно (поллинг 250 мс), не вызывает `FailUnrecoveredNetwork` и не тратит `MaxNetworkLossRetries`;
  - число попыток не ограничивается `MaxAttempts`: `if (!established && !_reconnectPolicy.CanAttempt(retryIndex)) FailReconnect(...)`; задержка — `established ? GetReconnectDelay(retryIndex) : GetDelay(retryIndex)`;
  - `FailUnrecoveredNetwork` остаётся только для первичного старта/первичного ожидания сети.
- Первичный запуск (нет установленной сессии) сохраняет текущий fast-fail и `MaxAttempts` там, где они применимы.

- [ ] **Step 1: Написать тесты**:
  - `ReconnectPolicyTests.GetReconnectDelay_не_падает_после_MaxAttempts_и_держит_кап` — `attempt=100` возвращает не больше `MaxDelay`, `attempt=1` валиден.
  - Coordinator (заменяет `Child_исчерпание_попыток_переподключения_даёт_Failed_по_policy` по D1): `Child_установленная_сессия_ретраит_бесконечно_до_Stop` — `maxAttempts: 2`, 10 последовательных отказов старта транспорта → состояние `Reconnecting`/`Degraded`, не `Failed`; `StopAsync` → `Stopped`.
  - Coordinator (заменяет `Parent_alarm_сохраняется_при_terminal_Failed_после_долгой_потери_WiFi` по D1/D2): `Parent_долгая_потеря_WiFi_ждёт_сеть_и_восстанавливается` — offline, transport fail → Reconnecting; `harness.Time.Advance(TimeSpan.FromMinutes(5))` → всё ещё Reconnecting (не Failed), alarm активен; connectivity online → MediaFlowing, alarm снимается.
  - `Stop_во_время_долгого_ожидания_сети_завершает_loop` — из Reconnecting offline `StopAsync` → Stopped, без зависания.
- [ ] **Step 2: Запустить** новые тесты — Expected: FAIL (сейчас Failed после лимита/60 с).
- [ ] **Step 3: Реализовать** `GetReconnectDelay` и `RunSessionAsync`/`WaitForLanNetworkAsync`.
- [ ] **Step 4: Запустить** все тесты `MonitoringMediaCoordinatorTests` и `ReconnectPolicyTests` — Expected: PASS (остальные существующие тесты не ломаются).
- [ ] **Step 5: Commit** `feat(reliability): установленная сессия переживает длительную потерю сети без terminal Failed`.

---

### Task 5: Jitter seed и 100-цикловый стресс-тест (F14, F38)

**Recommended Skill:** `superpowers:test-driven-development` / `superpowers:systematic-debugging` (если тест вскроет дефект)

**Files:**
- Modify: `src/BabyMonitor.Application/Monitoring/ReconnectPolicy.cs` (необязательный `int jitterSeed = 0` в конструкторе; `DeterministicUnit(attempt, jitterSeed)`)
- Modify: `src/BabyMonitor.App/Composition/MediaSessionFactory.cs` (создавать `new ReconnectPolicy(jitterSeed: Random.Shared.Next())`)
- Modify: `tests/BabyMonitor.Application.Tests/Monitoring/ReconnectPolicyTests.cs`
- Modify: `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`

**Interfaces:**
- `public ReconnectPolicy(int maxAttempts = 5, TimeSpan? initialDelay = null, TimeSpan? maxDelay = null, double factor = 2.0, double jitterRatio = 0.2, int jitterSeed = 0)` — сигнатура обратно совместима; `GetDelay(attempt)` и `GetReconnectDelay(attempt)` используют `jitterSeed`; при `seed=0` поведение прежнее для существующих тестов.

- [ ] **Step 1: Написать тесты**:
  - `ReconnectPolicyTests.Jitter_с_разными_seed_различается_а_с_одним_детерминирован`.
  - `MonitoringMediaCoordinatorTests.Parent_сто_циклов_обрыва_сети_восстанавливают_MediaFlowing_без_Failed_и_утечки`: цикл 100× (`transport.Fail(media_flow_lost)` → advance fake time через backoff → новый transport/frame → MediaFlowing); assertions: ни одного `Failed`, `Reconnecting`/`MediaFlowing` есть в каждом цикле, счётчики `ReceivedFrames` растут, число незакрытых fake-сессий не растёт (по счётчикам Dispose fake-сессий), время последнего цикла ограничено.
- [ ] **Step 2: Запустить** тест — Expected: FAIL или падение по лимиту/ресурсам (если зелёный с первого раза — зафиксировать, что старый дефект не воспроизводится на текущем HEAD, и оставить тест как regression guard).
- [ ] **Step 3: Реализовать** jitterSeed; если стресс-тест красный — диагностика по `superpowers:systematic-debugging` (искать утечку/незакрытые сессии/не сброшенный retry), исправить минимально.
- [ ] **Step 4: Запустить** тест и полный `MonitoringMediaCoordinatorTests` + `ReconnectPolicyTests` — Expected: PASS.
- [ ] **Step 5: Commit** `test(reliability): 100-цикловый reconnect и per-instance jitter`.

---

### Task 6: AudioLevelDetector — RMS-окно, гистерезис, чувствительность и авто-калибровка (F07, F08, D13)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Create: `src/BabyMonitor.Application/Media/AudioSensitivityPreset.cs` (enum + `AudioSensitivityPresets`)
- Create: `src/BabyMonitor.Application/Abstractions/Audio/IAudioDetectionSettings.cs`
- Modify: `src/BabyMonitor.Application/Media/AudioLevelOptions.cs`
- Modify: `src/BabyMonitor.Application/Media/AudioLevelDetector.cs`
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs` (необязательный параметр конструктора `IAudioDetectionSettings? detectionSettings = null`; обновление детектора при смене настроек)
- Create: `tests/BabyMonitor.Application.Tests/Media/AudioSensitivityPresetsTests.cs`
- Modify: `tests/BabyMonitor.Application.Tests/Media/AudioLevelDetectorTests.cs`, `AudioLevelOptionsTests.cs`, `MediaTestFakes.cs`, `MonitoringMediaCoordinatorTests.cs`
- Modify: `docs/superpowers/specs/2026-12-14-call-resilience-and-audio-ducking-design.md` (уточнение §6: RMS-окно, атака 200 мс, «подряд ниже Quiet», пресеты, авто-калибровка)

**Interfaces:**
- `public enum AudioSensitivityPreset { VeryLow = 0, Low = 1, Normal = 2, High = 3, VeryHigh = 4 }` и `public static class AudioSensitivityPresets` в `BabyMonitor.Application.Media`:
  - `public static AudioLevelOptions CreateOptions(AudioSensitivityPreset preset, bool autoCalibrate)`
  - `public static double GetLoudThresholdDb(AudioSensitivityPreset preset)` — `-24, -27, -30, -33, -36` dBFS; quiet = loud − 8; attack/hold = `AudioLevelOptions.DefaultAttackFrames` / `DefaultHoldFrames`.
- `public interface IAudioDetectionSettings { AudioLevelOptions Current { get; } }` в `BabyMonitor.Application.Abstractions.Audio` (реализация в App кэширует immutable options и заменяет ссылку при смене настроек; координатор сравнивает `ReferenceEquals` и вызывает `UpdateOptions`).
- `AudioLevelOptions`: `DefaultAttackFrames = 10` (200 мс вместо 60 мс); новые параметры конструктора в конец: `bool autoCalibrate = false`, `double noiseFloorMarginDb = 12` (валидация margin конечный 3..30).
- `AudioLevelDetector`: ring buffer средних квадратов `AttackFrames`; `attentionRmsDb = 10*log10(avgMeanSquare / FullScale^2)` (тишина = `-Infinity`); `public double? NoiseFloorDb { get; }`; `public void UpdateOptions(AudioLevelOptions options)` (не сбрасывает текущее состояние attention).
  - Эффективные пороги: `effectiveLoud = LoudThresholdDb`; если `AutoCalibrate && NoiseFloorDb is { } floor`, то `effectiveLoud = max(LoudThresholdDb, floor + NoiseFloorMarginDb)` (фон ограничен −60…−20 dBFS, margin 12); `effectiveQuiet = effectiveLoud - (LoudThresholdDb - QuietThresholdDb)`.
  - Авто-калибровка: при `!IsAttentionActive` и `attentionRmsDb < LoudThresholdDb` обновлять `_noiseFloorDb = _noiseFloorDb is null ? clamp(rms, -60, -20) : _noiseFloorDb + 0.02 * (clamp(rms) - _noiseFloorDb)`; при активном attention фон не обучается.
  - Вход: окно заполнено `AttackFrames` кадрами и `attentionRmsDb >= effectiveLoud`. Выход: `_consecutiveQuietFrames`, при `attentionRmsDb >= effectiveQuiet` сброс в 0, иначе инкремент и при `>= HoldFrames` — false. `LevelPercent` по-прежнему по peak.

- [ ] **Step 1: Написать тесты**:
  - `AudioSensitivityPresetsTests`: пресеты дают пороги `-24/-27/-30/-33/-36`, quiet = loud − 8, `autoCalibrate` пробрасывается; невалидный enum → `ArgumentOutOfRangeException`.
  - `RMS_окно_не_включает_attention_от_одиночных_пиков_в_разных_кадрах`: 10 кадров с одним full-scale сэмплом и тишиной (окно 200 мс RMS ≈ −36.8 dBFS < −30) → false.
  - `DefaultAttackFrames_громких_кадров_подряд_включают_attention` (обновить `Три_громких_кадра_подряд_включают_attention` на цикл `AudioLevelOptions.DefaultAttackFrames`); `Короткий_стук_100мс_не_включает_attention` (5 громких кадров, затем тишина) → false; `Плач_200мс_включает_attention`.
  - `Промежуточный_уровень_сбрасывает_счётчик_выхода`: `holdFrames: 5`, громкий burst → attention; 4 тихих кадра → attention; 1 промежуточный (между Quiet и Loud) → attention; ещё 4 тихих → attention (не выключился); 5-й тихий подряд → false.
  - `Авто_калибровка_поднимает_порог_при_шумном_фоне`: `autoCalibrate: true`, 100+ кадров фонового шума ~−42 dBFS → эффективный порог ~−30…−28; звук −29 dBFS не включает attention, а −18 dBFS включает; `Фон_не_обучается_во_время_attention`.
  - `UpdateOptions_меняет_чувствительность_на_лету`: переключение `Normal` → `VeryHigh` позволяет более тихому звуку включить attention без пересоздания детектора; `VeryLow` требует более громкого.
  - Coordinator: `Parent_пресет_чувствительности_применяется_на_лету` — `FakeAudioDetectionSettings.Current` меняется с Normal на VeryHigh, тот же поток кадров, attention появляется только после смены; `Parent_авто_калибровка_включена_в_настройках_по_умолчанию` (проверить, что App-store создаёт options с `AutoCalibrate=true`, можно тестом `AudioDetectionSettingsStore` в Architecture/App? — если недоступно, проверить фабрику опций в Application-тесте).
- [ ] **Step 2: Запустить** `dotnet test ... --filter "FullyQualifiedName~AudioLevelDetectorTests|FullyQualifiedName~AudioSensitivityPresetsTests"` — Expected: FAIL на новых тестах.
- [ ] **Step 3: Реализовать** presets/options/detector/coordinator; обновить существующие тесты, закреплявшие атаку 3 кадра, на `DefaultAttackFrames` (пояснить в коммите по D4).
- [ ] **Step 4: Запустить** тесты детектора и `MonitoringMediaCoordinatorTests` — Expected: PASS.
- [ ] **Step 5: Commit** `feat(audio): RMS-окно, 200 мс атака, пресеты чувствительности и авто-калибровка фона`.

---

### Task 6A: Оффлайн-нейросетевой детектор плача на телефоне (D14, обязательный пункт)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `Directory.Packages.props`, `src/BabyMonitor.Infrastructure/BabyMonitor.Infrastructure.csproj` — добавить `Microsoft.ML.OnnxRuntime` (последняя стабильная 1.x с Android native libs; проверить лицензию MIT, уязвимости, `dotnet list ... package --vulnerable`; версия и проверка фиксируются в `DECISIONS.md` и `THIRD-PARTY-NOTICES.md`)
- Create: `src/BabyMonitor.Application/Abstractions/Audio/ICryClassifier.cs`
- Create: `src/BabyMonitor.Application/Abstractions/Audio/ICryDetectionSettings.cs`
- Create: `src/BabyMonitor.Application/Media/CryAttentionPolicy.cs`
- Create: `src/BabyMonitor.Application/Media/Pcm48kTo16kResampler.cs`
- Create: `src/BabyMonitor.Application/Media/CryDetector.cs`
- Create: `src/BabyMonitor.Infrastructure/Audio/OnnxCryClassifier.cs`
- Create: `src/BabyMonitor.App/Assets/cry_yamnet_int8.onnx` (оффлайн-модель, вшита в APK; квантованная INT8 YAMNet/AudioSet или эквивалентная компактная ONNX-модель с классом `Baby cry, infant cry`) и `src/BabyMonitor.App/Assets/cry_labels.txt` (карта меток)
- Create: `src/BabyMonitor.App/Composition/CryModelAssets.cs` (чтение asset-байтов за один раз, без сети)
- Modify: `src/BabyMonitor.App/Composition/MediaSessionFactory.cs` (создать `OnnxCryClassifier` из вшитой модели; при ошибке загрузки — `null`, DSP-only fallback; передать в координатор)
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs` (опциональные `ICryClassifier? cryClassifier`, `ICryDetectionSettings? crySettings`; для Parent создать `CryDetector`, вызывать `PushFrame` после `Decode`, комбинировать attention; освобождать в `finally`; без classifier — поведение как раньше)
- Create: `tests/BabyMonitor.Application.Tests/Media/CryAttentionPolicyTests.cs`, `Pcm48kTo16kResamplerTests.cs`, `CryDetectorTests.cs`
- Create: `tests/BabyMonitor.Infrastructure.Tests/Audio/OnnxCryClassifierTests.cs`
- Create: `docs/product/cry-model-card.md` (источник модели, лицензия, SHA-256, input/output shape, индекс класса, метрики оценки, ограничения, приватность «PCM только в RAM»); Modify: `THIRD-PARTY-NOTICES.md`
- Create: `tests/BabyMonitor.Architecture.Tests/CryModelAssetTests.cs` (asset присутствует, SHA-256 совпадает с контрактом, в labels есть `Baby cry, infant cry`, в коде загрузки модели нет сетевых классов)
- Modify: `docs/superpowers/specs/2026-12-14-call-resilience-and-audio-ducking-design.md`, `docs/operations/device-test-checklist-v0.3.0.md`

**Interfaces:**
- `public interface ICryClassifier : IDisposable { bool IsAvailable { get; } Result<float> ClassifyCry(ReadOnlySpan<float> samples16k); }` в `BabyMonitor.Application.Abstractions.Audio`; возвращает вероятность 0..1; ошибка инференса — `Result.Failure` с safe-кодом (без аудио/PII).
- `public interface ICryDetectionSettings { bool CryAiEnabled { get; } }` в `BabyMonitor.Application.Abstractions.Audio` (реализуется `AudioDetectionSettingsStore` из Task 19; ключ `cry_ai_enabled`, по умолчанию `true`).
- `AudioSensitivityPresets.GetCryThresholds(AudioSensitivityPreset preset)` → `(double Enter, double Exit)`: VeryLow 0.75/0.55, Low 0.65/0.45, Normal 0.55/0.35, High 0.45/0.25, VeryHigh 0.35/0.20.
- `public sealed class CryAttentionPolicy` в `BabyMonitor.Application.Media`: `CryAttentionPolicy(double enterThreshold, double exitThreshold, int confirmations = 2)`; `void UpdateThresholds(double enter, double exit)`; `bool Observe(float probability)` (вход после `confirmations` подряд значений `>= enter`, выход при `< exit`, гистерезис; не бросает на NaN — считает 0); `bool IsActive { get; }`; `void Reset()`.
- `public static class Pcm48kTo16kResampler`: `static float[] ResampleWindow(ReadOnlySpan<short> pcm48k)` — вход ровно `WindowSamples48k = 46_800` (0.975 с 48 кГц mono 16-bit), выход `15_600` float32 в `[-1, 1]` (оконно-сглаженный FIR-фильтр нижних частот + децимация 3:1, без протекания алиасов в речевой полосе; документировать коэффициенты).
- `public sealed class CryDetector : IAsyncDisposable` в `BabyMonitor.Application.Media`:
  - `CryDetector(ICryClassifier classifier, ICryDetectionSettings settings, Func<AudioSensitivityPreset> presetProvider, TimeProvider timeProvider, TimeSpan? analysisInterval = null)` (default 200 мс)
  - свойства `bool IsAvailable { get; }`, `bool IsReady { get; }` (окно набрано и есть хотя бы один успешный инференс), `float LastProbability { get; }`, `bool IsCryConfirmed { get; }`
  - `void PushFrame(ReadOnlySpan<byte> pcm16_48k)` — копирует 20-мс кадр в ring buffer последних `WindowSamples48k`; потокобезопасно (lock/volatile).
  - `Task StartAsync(CancellationToken)`, `Task StopAsync()`, `Task AnalyzeOnceAsync(CancellationToken)` (для детерминированных тестов; вызывается фоновым циклом каждые 200 мс), `ValueTask DisposeAsync()`.
  - В фоновом цикле: при накопленном окне и `settings.CryAiEnabled` — ресемплинг, `classifier.ClassifyCry`, `policy.UpdateThresholds` из `presetProvider()`, `policy.Observe`; при `Result.Failure`/исключении — `IsAvailable = false`, повтор через 5 с, fallback DSP; после успеха — `IsAvailable = true`.
- `OnnxCryClassifier`: `public OnnxCryClassifier(byte[] modelBytes, OnnxCryModelContract contract)` где `public sealed record OnnxCryModelContract(string InputName, string OutputName, int CryClassIndex, int WindowSamples = 15_600)`; загрузка из `byte[]` (asset уже в памяти — сеть не используется), `InferenceSession.Run` на `ReadOnlySpan<float>`; модель и сессия `IDisposable`, без логов аудио.
- Coordinator: `attention = cryDetector is { IsReady: true } && settings.CryAiEnabled && cryDetector.IsAvailable ? dspAttention && cryDetector.IsCryConfirmed : dspAttention;` (во время warm-up/без модели — DSP fallback, как в D14).

- [ ] **Step 1: Тесты**:
  - `Pcm48kTo16kResamplerTests`: длина входа/выхода; синус 1 кГц сохраняет частоту/амплитуду в пределах допуска; высокочастотный тон 20 кГц подавляется ≥ 40 дБ; нулевой/полномасштабный вход не выходит за `[-1,1]`.
  - `CryAttentionPolicyTests`: вход только после 2 подтверждений `>= enter`; один высокий кадр не активирует; выход только `< exit`; промежуточная вероятность удерживает; `UpdateThresholds` и `Reset` работают; NaN → 0.
  - `CryDetectorTests` (fake `ICryClassifier` + fake time): `PushFrame` накапливает окно, `AnalyzeOnceAsync` вызывает классификатор с 15 600 сэмплами; `IsReady` false до первого успешного анализа; `IsCryConfirmed` при вероятности 0.9 два раза; смена пресета меняет пороги; `CryAiEnabled=false` → инференс не вызывается, `IsReady=false`; ошибка классификатора → `IsAvailable=false` и повтор через 5 с; `StopAsync`/`DisposeAsync` завершают фоновый цикл без утечек.
  - Coordinator: `Parent_ИИ_подтверждает_плач_и_дукает_плеер` (fake classifier 0.9; DSP громкий → attention true), `Parent_ИИ_отклоняет_громкий_ТВ_и_не_дукает` (DSP громкий, вероятность 0.05 → attention false), `Parent_при_недоступном_ИИ_работает_DSP_fallback` (fake classifier failure → attention true по DSP), `Parent_во_время_прогрева_ИИ_работает_DSP_fallback`.
  - `OnnxCryClassifierTests`: модель из asset загружается (`InferenceSession` создаётся, input name/shape `[1,15600]`, output содержит cry-класс), тишина даёт вероятность < 0.5, ошибки входа возвращают typed failure без исключения наружу.
  - `CryModelAssetTests` (Architecture): asset `cry_yamnet_int8.onnx` лежит в `src/BabyMonitor.App/Assets`, SHA-256 равен константе в `CryModelAssets`, `cry_labels.txt` содержит `Baby cry, infant cry`; в `CryModelAssets`/`MediaSessionFactory` нет `HttpClient`/URL-загрузок модели.
- [ ] **Step 2: Запустить** `dotnet test ... --filter "FullyQualifiedName~Cry"` — Expected: FAIL (типов/asset нет).
- [ ] **Step 3:** Подготовить оффлайн-модель: взять YAMNet (Apache-2.0), сконвертировать в ONNX (INT8-квантование для размера/CPU), проверить лицензию и внести в `THIRD-PARTY-NOTICES.md`, положить `cry_yamnet_int8.onnx` и `cry_labels.txt` в `src/BabyMonitor.App/Assets` (BuildAction AndroidAsset), заполнить `docs/product/cry-model-card.md` (источник, SHA-256, shapes, метрики оценки на отложенном наборе: recall плача ≥ 0.85, ложные на речи/ТВ/шуме ≤ 5% окон; если не достигает — модель не включается по умолчанию, решение владельца). Добавить пакет `Microsoft.ML.OnnxRuntime` в `Directory.Packages.props`/Infrastructure и реализовать классы/реземплер/детектор/интеграцию.
- [ ] **Step 4:** `dotnet test ... --filter "FullyQualifiedName~Cry|FullyQualifiedName~Parent_ИИ|FullyQualifiedName~Parent_при_недоступном"` + `dotnet build ... -c Release` — Expected: PASS, 0/0. Проверить, что в исходниках загрузки модели нет сетевых вызовов (только `Assets.Open`/`byte[]`), модель работает оффлайн.
- [ ] **Step 5:** Добавить device-пункт: «Авиарежим/без Wi‑Fi: ИИ-плач работает локально; ТВ/речь/шум не duck-ит, плач duck-ит; тумблер ИИ выключает классификатор и остаётся DSP; CPU/батарея за 8 ч в норме; проверить APK на arm64-v8a/armeabi-v7a содержит `libonnxruntime.so` и asset».
- [ ] **Step 6: Commit** `feat(ai): оффлайн-нейродетектор плача (ONNX Runtime, модель в APK) с DSP-fallback`.

---

### Task 7: Конфигурируемый audio source захвата (F09)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Create: `src/BabyMonitor.Application/Abstractions/Audio/AudioCaptureProfile.cs`
- Modify: `src/BabyMonitor.Application/Abstractions/Audio/AudioCaptureOptions.cs`
- Modify: `src/BabyMonitor.Platform.Android/Audio/AndroidAudioCapture.cs`
- Create: `tests/BabyMonitor.Application.Tests/Audio/AudioCaptureOptionsTests.cs` (или существующий тест-файл опций)
- Modify: `docs/operations/device-test-checklist-v0.3.0.md` (строка замера VoiceCommunication vs Microphone/UNPROCESSED)

**Interfaces:**
- `public enum AudioCaptureProfile { VoiceCommunication = 0, Microphone = 1 }` в `BabyMonitor.Application.Abstractions.Audio`.
- `AudioCaptureOptions(AudioFormat? format = null, int preferredBufferMilliseconds = 100, AudioCaptureProfile profile = AudioCaptureProfile.VoiceCommunication)`; `public AudioCaptureProfile Profile { get; }`; невалидный enum → `ArgumentOutOfRangeException`.
- `AndroidAudioCapture`: `StartAsync` использует `options.Profile` для выбора `AudioSource.VoiceCommunication`/`AudioSource.Microphone`; конструктор сохраняет возможность явного override (`AudioSource? audioSourceOverride = null`) для тестов/будущего; default = null → по `options.Profile`.

- [ ] **Step 1: Написать тесты** опций: `По_умолчанию_profile_VoiceCommunication`, `Profile_Microphone_сохраняется`, `Некорректный_profile_бросает`.
- [ ] **Step 2: Запустить** тест — Expected: FAIL.
- [ ] **Step 3: Реализовать** enum/опцию и маппинг в адаптере (без изменения default-поведения до device-замеров).
- [ ] **Step 4: Запустить** тест + build — Expected: PASS.
- [ ] **Step 5: Commit** `feat(audio): настраиваемый audio source захвата`.

---

### Task 8: Opus — валидация, пропуск битого кадра, FEC по RTP-разрыву (F16)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Application/Abstractions/Audio/IAudioCodec.cs` (новый метод с default-реализацией)
- Modify: `src/BabyMonitor.Infrastructure/Audio/ConcentusAudioCodec.cs`
- Modify: `src/BabyMonitor.Application/Abstractions/Realtime/ReceivedAudioFrame.cs`
- Create: `src/BabyMonitor.Infrastructure/Realtime/RtpSequenceTracker.cs`
- Modify: `src/BabyMonitor.Infrastructure/Realtime/SipsorceryRealtimeTransportSession.cs` (`OnRtpPacketReceived`)
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs` (decode-ветка `:1630-1653`)
- Modify: `tests/BabyMonitor.Infrastructure.Tests/Audio/ConcentusAudioCodecTests.cs`
- Create: `tests/BabyMonitor.Infrastructure.Tests/Realtime/RtpSequenceTrackerTests.cs`
- Modify: `tests/BabyMonitor.Application.Tests/Media/MediaTestFakes.cs` и `MonitoringMediaCoordinatorTests.cs`

**Interfaces:**
- `IAudioCodec`: добавить `int Decode(ReadOnlySpan<byte> encoded, Span<byte> pcmDestination, bool decodeFec) => Decode(encoded, pcmDestination);` (default-реализация сохраняет существующие реализации/фейки). `ConcentusAudioCodec` переопределяет, вызывает `_decoder.Decode(encoded, samples, FrameSamples, decodeFec)`.
- `ReceivedAudioFrame(ReadOnlyMemory<byte> payload, int lostFramesBefore = 0)`; `public int LostFramesBefore { get; }`; `lostFramesBefore` в 0..8, отрицательное/больше 8 → `ArgumentOutOfRangeException`.
- `public sealed class RtpSequenceTracker` в `BabyMonitor.Infrastructure.Realtime`:
  - `public int Observe(ushort sequenceNumber)` — возвращает число потерянных кадров перед текущим (1..8), дубликаты/старые/огромный скачок → 0 и сброс базы; первый вызов → 0.
- `SipsorceryRealtimeTransportSession`: в `OnRtpPacketReceived` вызвать `_rtpSequenceTracker.Observe((ushort)rtpPacket.Header.SequenceNumber)` и передать `lostFramesBefore` в `new ReceivedAudioFrame(payload.ToArray(), lost)`.
- Coordinator decode: если `received.Current.LostFramesBefore > 0`, вызвать `_codec.Decode(payload.Span, pcmBuffer, decodeFec: true)` и обработать полученный PCM (write/детектор/телеметрия recovered); затем обычный `Decode(..., false)`. Если любой `Decode` бросает `ArgumentException`/`OpusException` (`MapAudioFailure`), не возвращать `SessionLost`, а записать dropped-счётчик (Task 9) и пропустить кадр (`continue`); иные исключения — как раньше через adapter failure.

- [ ] **Step 1: Написать тесты**:
  - `ConcentusAudioCodecTests.Decode_слишком_длинный_кадр_бросает_ArgumentException_без_падения`.
  - `RtpSequenceTrackerTests.Первый_кадр_0_последовательные_0_разрыв_1_и_5_даёт_1_и_4_дубликат_0_скачок_назад_0`.
  - `MonitoringMediaCoordinatorTests.Parent_битый_Opus_кадр_пропускается_без_SessionLost_и_следующий_играет` — fake codec бросает на первом кадре; состояние остаётся MediaFlowing, второй кадр записан.
  - `Parent_потеря_RTP_кадра_вызывает_FEC_декод` — fake transport delivers frame with `LostFramesBefore=1`; fake codec фиксирует 2 вызова Decode (сначала `decodeFec=true`, затем `false`).
- [ ] **Step 2: Запустить** новые тесты — Expected: FAIL.
- [ ] **Step 3: Реализовать** интерфейсы/трекер/интеграцию.
- [ ] **Step 4: Запустить** тесты Infrastructure + Application — Expected: PASS.
- [ ] **Step 5: Commit** `fix(codec): валидация Opus, пропуск битых кадров и FEC по разрыву RTP`.

---

### Task 9: Телеметрия качества и пресеты Opus (F42)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Infrastructure/Audio/ConcentusAudioCodec.cs` (`OpusCodecOptions` пресеты)
- Modify: `src/BabyMonitor.Application/Media/MediaSessionTelemetry.cs`
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs` (счётчики dropped/recovered, `BuildTelemetryLocked`)
- Modify: `src/BabyMonitor.Application/Diagnostics/DiagnosticsReportBuilder.cs` (только если нужно показать новые поля; строки — в `strings.xml` App при добавлении)
- Modify: `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`, `tests/BabyMonitor.Infrastructure.Tests/Audio/ConcentusAudioCodecTests.cs`, `tests/BabyMonitor.Application.Tests/Diagnostics/DiagnosticsReportBuilderTests.cs` (если есть)

**Interfaces:**
- `OpusCodecOptions`: добавить `public static OpusCodecOptions Constrained { get; }` — 16 000 bps, complexity 3, UseInbandFec=true, PacketLossPercent=15; `Default` не менять.
- `MediaSessionTelemetry`: добавить `long DroppedFrames { get; }`, `long RecoveredFrames { get; }` с валидацией `>= 0` (параметры конструктора в конец с default 0, чтобы не ломать вызовы); coordinator инкрементит Dropped при пропуске битого кадра, Recovered при успешном FEC-декоде; `BuildTelemetryLocked` передаёт их; снимок `MediaSessionTelemetry` остаётся без аудио/PII.
- Выбор пресета остаётся `Default` до device-замеров; решение о переходе фиксируется в `DECISIONS.md` по результатам Task 24.

- [ ] **Step 1: Написать тесты**:
  - `ConcentusAudioCodecTests.Пресет_Constrained_валиден_и_кодирует_roundtrip`.
  - `MediaSessionTelemetryTests`/координатор: `Parent_телеметрия_считает_dropped_и_recovered_кадры` (fake codec бросает → dropped=1; кадр с LostFramesBefore=1 → recovered≥1); `MediaSessionTelemetry` отклоняет отрицательные.
- [ ] **Step 2: Запустить** тесты — Expected: FAIL.
- [ ] **Step 3: Реализовать** пресет, поля, счётчики.
- [ ] **Step 4: Запустить** тесты и build — Expected: PASS.
- [ ] **Step 5: Commit** `feat(codec): пресет Constrained и счётчики dropped/recovered в телеметрии`.

---

### Task 10: Запись в AudioTrack вне общего _trackGate (F17)

**Recommended Skill:** `superpowers:subagent-driven-development` (platform-only; поведенческий тест недоступен без Android runtime — фиксируем platform-only в чеклисте)

**Files:**
- Modify: `src/BabyMonitor.Platform.Android/Audio/AndroidAudioPlaybackSession.cs` (`WriteFrameAsync` `:411-472`, `PauseOutput`, `StopCoreAsync`, `ApplyOutputVolume`, `ResumeOutputOnce`)
- Modify: `docs/operations/device-test-checklist-v0.3.0.md`

**Interfaces:**
- Ввести отдельный `object _writeGate` только для сериализации `AudioTrack.Write`; `Pause/Flush/SetVolume/Play/Release` больше не ждут writer-поток: команды управления выполняются под `_trackGate` (короткий gate), а `Write` — под `_writeGate`; перед и после записи проверять `IsOutputSuspendedOrStopped()`/`_stopped` вне и внутри gate; при `Stop`/`PauseOutput` `Pause/Flush` не блокируются ожиданием записи (запись прерывается `NonBlocking`-свойством и проверкой флага). Публичные контракты `IAudioPlaybackSession` не меняются.

- [ ] **Step 1:** Внести изменение gate-структуры, добавить комментарий «почему» (Stop/PauseOutput не ждут Write).
- [ ] **Step 2:** `dotnet build ... -c Release` — Expected: 0/0.
- [ ] **Step 3:** Добавить пункт в device-чеклист: «Во время звонка/Stop при заполненном AudioTrack пауза/остановка не зависает >1 с (API 24–36, два OEM)».
- [ ] **Step 4: Commit** `fix(audio): не держать _trackGate во время блокирующей записи AudioTrack`.

---

### Task 11: Тестируемость Android-хелперов и guard-тесты (F05)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Create: `src/BabyMonitor.Application/Media/DecodeThrottle.cs` (или `src/BabyMonitor.Application/Qr/DecodeThrottle.cs`, чтобы не смешивать media и QR — выбрать `BabyMonitor.Application.Pairing.DecodeThrottle`)
- Create: `tests/BabyMonitor.Application.Tests/Pairing/DecodeThrottleTests.cs`
- Modify: `src/BabyMonitor.Platform.Android/Qr/QrCameraScanner.cs` (использовать `DecodeThrottle` вместо `_lastDecodeAtMilliseconds`)
- Modify: `tests/BabyMonitor.Architecture.Tests/SolutionStructureTests.cs` (зафиксировать, что новые чистые хелперы в slnx/тестах; при желании — `MobileCodeQualityTests` для отсутствия Android-типов в Application)
- Modify: `DECISIONS.md` (D12: почему не добавляем Android-раннер/NuGet, как покрываем адаптеры)

**Interfaces:**
- `public sealed class DecodeThrottle` в `BabyMonitor.Application.Pairing`: `DecodeThrottle(TimeSpan minInterval); bool TryAcquire(long nowMilliseconds); void Reset();` — первый вызов true, затем true только если `now - last >= interval`; `Reset` сбрасывает.

- [ ] **Step 1: Написать тесты** `DecodeThrottleTests`: `Первый_кадр_декодируется`, `Повтор_раньше_интервала_пропускается`, `После_интервала_декодируется`, `Reset_разрешает_первый_кадр`.
- [ ] **Step 2: Запустить** — Expected: FAIL.
- [ ] **Step 3: Реализовать** `DecodeThrottle` и перевести `QrCameraScanner` (сохранить `DecodeThrottleMilliseconds = 100` как значение интервала), удалить мёртвые поля/константы.
- [ ] **Step 4: Запустить** тесты + build — Expected: PASS.
- [ ] **Step 5: Commit** `refactor(android): вынести DecodeThrottle в тестируемый слой`.

---

### Task 12: CI — порог покрытия (F15)

**Recommended Skill:** нет тестового фреймворка; изменение CI проверяется локальным прогоном шага

**Files:**
- Modify: `.github/workflows/ci.yml` (после шагов test, перед upload)
- Modify: `docs/superpowers/specs/2026-12-16-family-product-gold-audit.md` (при расхождении порога — нет)

**Interfaces:**
- В CI на ubuntu: `dotnet tool install --global dotnet-reportgenerator-globaltool`; `reportgenerator -reports:TestResults/**/coverage.cobertura.xml -targetdir:coverage -reporttypes:TextSummary`; bash-шаг читает `coverage/Summary.txt`, парсит строку `Line coverage: NN.N%` и падает, если `< 60` (exit 1 с сообщением). Никаких новых NuGet в csproj.

- [x] **Step 1:** Добавить шаги в `ci.yml` после тестовых шагов; не включать в `release.yml`.
- [x] **Step 2:** Локально выполнить эквивалент на текущей сборке (если инструмент доступен) или проверить YAML `python -c "import yaml..."` — Expected: синтаксис валиден; пороговая логика проверена на `Summary.txt` вручную (например, значение ниже 60 → exit 1).
- [x] **Step 3: Commit** `ci: порог покрытия 60% по строкам`.

---

### Task 13: Декомпозиция координатора, часть 1 — MediaSessionWatchdog (F13)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Create: `src/BabyMonitor.Application/Media/MediaSessionWatchdog.cs`
- Create: `tests/BabyMonitor.Application.Tests/Media/MediaSessionWatchdogTests.cs`
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs` (убрать `StartMediaWatchdog`/`OnMediaWatchdogTick`, делегировать)

**Interfaces:**
- `public sealed class MediaSessionWatchdog : IDisposable` в `BabyMonitor.Application.Media`:
  - `MediaSessionWatchdog(DeviceRole role, SessionHealthMonitor healthMonitor, TimeProvider timeProvider, DateTimeOffset connectedAt, bool isReconnect, Action<Error> onFailure, Action onAlarm)`
  - `void Start(bool[] mediaFlowing, bool[] heartbeatSeen, long attemptGeneration)` — создаёт таймер `MediaWatchdogPeriod` и при срабатывании проверяет heartbeat/first-frame/media-stall с учётом D2; при срабатывании вызывает `onFailure`/`onAlarm`; `Dispose()` останавливает таймер. Логика 1-в-1 переносится из `OnMediaWatchdogTick`.

- [ ] **Step 1:** Тесты `MediaSessionWatchdogTests`: нет первого heartbeat за timeout → `heartbeat_missed`; первый кадр не пришёл за `MediaTimeout` на первичной попытке и за `ReconnectFirstFrameTimeout` на reconnect; media stall после появления кадров → `media_flow_lost` + `onAlarm`; повторный tick не вызывает `onFailure` дважды (TrySetResult-семантика сохраняется вызывающим — callback получает только один раз).
- [ ] **Step 2:** Запустить — Expected: FAIL.
- [ ] **Step 3:** Перенести код, подключить в координаторе; существующие тесты watchdog должны остаться зелёными.
- [ ] **Step 4:** Запустить `MonitoringMediaCoordinatorTests` + `MediaSessionWatchdogTests` — Expected: PASS.
- [ ] **Step 5: Commit** `refactor(media): вынести watchdog сессии в MediaSessionWatchdog`.

---

### Task 14: Декомпозиция координатора, часть 2 — телеметрия/снимки и partial-файлы (F13)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Create: `src/BabyMonitor.Application/Media/MediaSessionTelemetryState.cs`
- Create: `tests/BabyMonitor.Application.Tests/Media/MediaSessionTelemetryStateTests.cs`
- Split: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs` → `MonitoringMediaCoordinator.cs` (поля/ctor/публичные методы), `MonitoringMediaCoordinator.Attempts.cs`, `MonitoringMediaCoordinator.MediaLoops.cs`, `MonitoringMediaCoordinator.Publishing.cs` (partial class, без изменения поведения)
- Modify: `tests/BabyMonitor.Architecture.Tests/MobileCodeQualityTests.cs` (guard: файл в `src/BabyMonitor.Application/Media/` — максимум 1200 строк; `MonitoringMediaCoordinator*.cs` — partial partial-файлы без полей состояния дублей)

**Interfaces:**
- `MediaSessionTelemetryState` в Application.Media: держит счётчики (`sentFrames`, `receivedFrames`, `reconnectAttempts`, `droppedFrames`, `recoveredFrames`, `startedAt`), методы `Reset(DateTimeOffset now)`, `RecordSent()`, `RecordReceived()`, `RecordReconnectAttempt()`, `RecordDropped()`, `RecordRecovered()`, `MediaSessionTelemetry Build(TimeProvider timeProvider, DateTimeOffset? lastMediaFrameAt)`; потокобезопасно (Interlocked); coordinator использует его.

- [ ] **Step 1:** Тесты `MediaSessionTelemetryStateTests`: инкременты, `Build` считает uptime через `TimeProvider`, отрицательных значений не бывает, повторный `Reset` обнуляет.
- [ ] **Step 2:** Запустить — Expected: FAIL.
- [ ] **Step 3:** Реализовать класс и заменить счётчики координатора; разбить файл на partial-части механически (без логических изменений), проверить, что `git diff -w` не меняет поведение.
- [ ] **Step 4:** Запустить все тесты Application + Architecture (включая новый guard по размеру файла) — Expected: PASS.
- [ ] **Step 5: Commit** `refactor(media): телеметрия в отдельном классе и partial-разбиение координатора`.

---

### Task 15: Тревога в DND/тихом режиме (F18)

**Recommended Skill:** `superpowers:test-driven-development` (для guard-тестов) + device-проверка

**Files:**
- Modify: `src/BabyMonitor.App/AndroidManifest.xml` (`ACCESS_NOTIFICATION_POLICY`, `USE_FULL_SCREEN_INTENT`)
- Modify: `src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs` (alarm channel `:771-793`, `ShowParentAlarmNotification`/`PopulateParentAlarmNotification` `:1277`, `CreateAlarmNotificationChannelApi26`)
- Create: `src/BabyMonitor.Platform.Android/Notifications/AndroidNotificationPolicyAccess.cs`
- Modify: `src/BabyMonitor.App/MonitoringActivity.cs`, `src/BabyMonitor.App/Resources/layout/activity_monitoring.xml`, `src/BabyMonitor.App/Resources/values/strings.xml`
- Modify: `tests/BabyMonitor.Architecture.Tests/AndroidManifestTests.cs` (ожидаемые permissions)
- Modify: `docs/operations/device-test-checklist-v0.3.0.md`

**Interfaces:**
- `AndroidNotificationPolicyAccess`: `bool IsGranted(Context context)` (через `NotificationManager.IsNotificationPolicyAccessGranted`), `void OpenSettings(Context context)` (Intent `Settings.ActionNotificationPolicyAccessSettings`, fallback `Settings.ActionNotificationListenerSettings`? основной intent с `AddFlags(ActivityFlags.NewTask)`), `bool IsFullScreenAllowed(Context context)`? не обязательно; минимум первые два.
- Service: при создании alarm-канала — `if (manager.IsNotificationPolicyAccessGranted) channel.SetBypassDnd(true);`; для alarm-уведомления — `builder.SetFullScreenIntent(fullScreenPendingIntent, true)` с PendingIntent на full-screen/launch intent; без permission/access — не вызывать SetBypassDnd (fallback high-importance).
- MonitoringActivity (только Parent): карточка/кнопка «Разрешить тревогу в тихом режиме», статус «Разрешено»/«Не разрешено», клик открывает системные настройки; обновлять статус в `OnResume`. Строки — `monitoring_dnd_title/body/button/status_granted/status_not_granted`.
- Manifest tests обновить под 2 новых permission (и guard в `AndroidManifestTests`).

- [ ] **Step 1:** Обновить `AndroidManifestTests` на новые permissions (тест сначала падает, так как в манифесте их нет) + Architecture guard-тест строк/ресурсов (имена `monitoring_dnd_*` есть в `strings.xml`).
- [ ] **Step 2:** Запустить тесты — Expected: FAIL.
- [ ] **Step 3:** Внести изменения manifest/service/helper/UI/строки.
- [ ] **Step 4:** Запустить Architecture/AndroidManifest тесты + build — Expected: PASS.
- [ ] **Step 5:** Добавить device-пункт в чеклист: «Parent, DND включён; разрешение DND выдано → звонок/потеря связи поднимает alarm поверх DND; без разрешения → high-importance уведомление; на экране Monitoring кнопка ведёт в настройки и статус обновляется».
- [ ] **Step 6: Commit** `feat(alarm): доступ к DND и full-screen intent для критической тревоги`.

---

### Task 16: Строки сервиса в ресурсы (F35)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Create: `src/BabyMonitor.Application/Abstractions/Monitoring/ForegroundStringKeys.cs` (константы имён ресурсов)
- Create: `src/BabyMonitor.Platform.Android/Resources/AndroidStringResources.cs` (резолв по имени через `Resources.GetIdentifier(name, "string", PackageName)`, fallback-параметр)
- Modify: `src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs` (убрать константы `:48-66`, брать строки через helper)
- Modify: `src/BabyMonitor.Platform.Android/ForegroundServices/AndroidForegroundSessionHost.cs` (сообщения пользователю — тоже через helper/ресурсы)
- Modify: `src/BabyMonitor.App/Resources/values/strings.xml` (добавить все ключи сервиса/хоста)
- Create/Modify: `tests/BabyMonitor.Architecture.Tests/AndroidStringResourceTests.cs` — для каждого ключа `ForegroundStringKeys` проверить наличие `<string name="...">` в `strings.xml`; проверить, что в `MonitoringForegroundService.cs` нет русских строковых литералов (regex по строкам с кириллицей вне комментариев).

**Interfaces:**
- `public static class ForegroundStringKeys` в `BabyMonitor.Application.Abstractions.Monitoring`: константы для всех текущих строк сервиса (`ChannelName`, `ChannelDescription`, `TitleChild`, `TitleParent`, `TextRunning`, `TextConnecting`, `TextMediaFlowing`, `TextDegraded`, `TextReconnecting`, `TextStopped`, `AlarmTitle`, `AlarmText`, `AlarmAcknowledgeLabel`, `AlarmStopLabel`, `ActionStopLabel`, `NotificationChannel*` и сообщения хоста из `AndroidForegroundSessionHost`). Значения — имена `snake_case` ресурсов.
- `AndroidStringResources`: `static string Get(Context context, string name, string fallback)`; `static string GetRequired(Context context, string name)` (кидает `InvalidOperationException` при отсутствии — чтобы guard-тест и runtime ловили отсутствие). Сервис получает строки один раз в `OnCreate`/при построении уведомления из `context`.

- [ ] **Step 1:** Написать Architecture-тест на наличие всех ключей и отсутствие кириллических литералов в сервисе — Expected: FAIL.
- [ ] **Step 2:** Добавить ключи в `strings.xml` и константы `ForegroundStringKeys`.
- [ ] **Step 3:** Реализовать `AndroidStringResources`, заменить константы/литералы в service и host.
- [ ] **Step 4:** Запустить Architecture-тесты + build — Expected: PASS.
- [ ] **Step 5: Commit** `refactor(android): строки сервиса и foreground-хоста в strings.xml`.

---

### Task 17: Возврат в активную сессию и понятный role-mismatch (F19, F20, F25)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Create: `src/BabyMonitor.Application/Monitoring/MainScreenModel.cs`
- Create: `tests/BabyMonitor.Application.Tests/Monitoring/MainScreenModelTests.cs`
- Modify: `src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs` (`PopulateNotification` `:1386-1401` — contentIntent на `MonitoringActivity` через `SetClassName(PackageName, "BabyMonitor.App.MonitoringActivity")` и extra `babymonitor.role`)
- Modify: `src/BabyMonitor.App/MonitoringActivity.cs` (`ExtraRole` использовать общую константу `MonitoringIntentKeys.Role`)
- Create: `src/BabyMonitor.Application/Monitoring/MonitoringIntentKeys.cs` (`public const string Role = "babymonitor.role"`)
- Create: `src/BabyMonitor.App/Composition/MainComposition.cs` (`CreateHost(PermissionActivity)` по образцу `MonitoringComposition`)
- Modify: `src/BabyMonitor.App/MainActivity.cs` (`OnResume` — обновлять `MainScreenModel`; баннер/кнопка «Мониторинг идёт · Открыть» → `MonitoringActivity` с ролью)
- Modify: `src/BabyMonitor.App/Resources/layout/activity_main.xml` (баннер `main_active_session`, `visibility=gone`)
- Modify: `src/BabyMonitor.App/Resources/values/strings.xml` (`main_active_session_open`, `main_active_session_format`/текст)
- Modify: `src/BabyMonitor.App/MonitoringActivity.cs`, `activity_monitoring.xml`, `MonitoringScreenModel.cs` (показ `monitoring_role_mismatch` при `IsRoleMismatch`; в модели можно оставить булев флаг, Activity маппит в строку; добавить `TextView monitoring_notice` с `accessibilityLiveRegion="polite"`)
- Modify: `tests/BabyMonitor.Application.Tests/Monitoring/MonitoringScreenModelTests.cs` (`IsRoleMismatch` остаётся true, `StartAsync` не вызывает host)

**Interfaces:**
- `public sealed class MainScreenModel : IDisposable` в `BabyMonitor.Application.Monitoring`:
  - `MainScreenModel(IForegroundSessionHost host)`, `DeviceRole? ActiveRole { get; }`, `bool HasActiveSession { get; }`, `event EventHandler? Changed`, `Task RefreshAsync(CancellationToken cancellationToken)`, `void Dispose()`.
  - `RefreshAsync`: `GetSnapshotAsync`; если успех и снимок не терминальный (`ForegroundSessionSnapshot.IsTerminal == false`) — `ActiveRole = snapshot.Role`, `HasActiveSession = true`; иначе false. `NotRunning` — не ошибка, false.
- `MonitoringIntentKeys.Role` — единая константа extra для `MonitoringActivity.ExtraRole` и service contentIntent.

- [ ] **Step 1:** Тесты `MainScreenModelTests`: активный Parent Running → `HasActiveSession true`, `ActiveRole Parent`; терминальный/Stopped/NotRunning → false; `Changed` поднимается при Refresh.
- [ ] **Step 2:** Тест `MonitoringScreenModelTests.При_чужой_активной_сессии_Start_не_вызывается_и_виден_конфликт_роли` (дополнить, если нет) — Expected: FAIL/уточнение.
- [ ] **Step 3:** Реализовать модель, intent-ключ, composition и UI; в service contentIntent — компонент `BabyMonitor.App.MonitoringActivity` с extra роли (для `Snapshot.Role`).
- [ ] **Step 4:** Запустить Application-тесты + build — Expected: PASS.
- [ ] **Step 5: Commit** `feat(ui): возврат в активную сессию из уведомления и главного экрана, пояснение конфликта ролей`.

---

### Task 18: Pairing UX — Back-guard, шаги, завершающая подсказка (F21, F22, F32)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Create: `src/BabyMonitor.Application/Pairing/PairingStepMapper.cs`
- Create: `tests/BabyMonitor.Application.Tests/Pairing/PairingStepMapperTests.cs`
- Modify: `src/BabyMonitor.App/PairingActivity.cs` (`OnOptionsItemSelected` `:135-148`, `MapStep` `:849-856`, `MapHintString` `:858-881`, `OnCreate`/lifecycle)
- Modify: `src/BabyMonitor.App/Resources/values/strings.xml` (при необходимости `pairing_step_format` без изменения; новый текст ошибки/подсказки не нужен)
- Modify: `docs/operations/device-test-checklist-v0.3.0.md` (Back/predictive back)

**Interfaces:**
- `public readonly record struct PairingStep(int Number, int Total);`
- `public static class PairingStepMapper`:
  - `public static PairingStep? For(PairingFlowState state)` — `Idle`/`WaitingForPeerResponse` → `(1,2)`, `AwaitingUserConfirmation` → `(2,2)`, `Completed`/`Failed` → `null`.
- `PairingActivity`: `private void HandleBackRequest()` — если `!IsBusy()` вызвать `CancelPairingAndFinish()`, иначе ничего (как ActionBar Home); зарегистрировать на API 33+ `OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(OnBackInvokedDispatcher.PriorityDefault, callback)` с тем же методом, fallback `public override void OnBackPressed()`; отменить регистрацию в `OnDestroy`. `MapStep` делегирует в `PairingStepMapper`; `MapHintString` больше не содержит недостижимую ветку `Completed` (оставить скрытие note на Completed).

- [ ] **Step 1:** Тесты `PairingStepMapperTests`: `Idle_и_WaitingForPeerResponse_это_шаг_1_из_2`, `AwaitingUserConfirmation_это_шаг_2_из_2`, `Completed_и_Failed_без_шага`.
- [ ] **Step 2:** Запустить — Expected: FAIL.
- [ ] **Step 3:** Реализовать маппер, подключить в Activity; добавить Back-guard; удалить мёртвую ветку Completed в `MapHintString`.
- [ ] **Step 4:** Запустить тесты + build — Expected: PASS.
- [ ] **Step 5:** Device-чеклист: «Back во время сопряжения не закрывает экран при busy; после завершения/Idle Back отменяет сопряжение».
- [ ] **Step 6: Commit** `fix(pairing): Back-guard, реальные шаги 1–2 и чистка подсказок`.

---

### Task 19: Ночной режим, индикатор Child, чувствительность и проверка звука (F23, F24, F34, D13)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Create: `src/BabyMonitor.App/Composition/AudioDetectionSettingsStore.cs` (реализация `IAudioDetectionSettings` и `ICryDetectionSettings` поверх `babymonitor_ui`: `audio_sensitivity` int по умолчанию `Normal`, `audio_auto_calibrate` bool по умолчанию `true`, `cry_ai_enabled` bool по умолчанию `true`; кэш `AudioLevelOptions`, замена ссылки при изменении; методы `SetSensitivity`, `SetAutoCalibrate`, `SetCryAiEnabled`)
- Modify: `src/BabyMonitor.App/BabyMonitorApplication.cs` (создать store в `OnCreate` и передать в `MediaSessionFactory`)
- Modify: `src/BabyMonitor.App/Composition/MediaSessionFactory.cs` (принять `IAudioDetectionSettings` и передать в `MonitoringMediaCoordinator`)
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs` (child loop: `AudioLevelDetector` уровень по захваченному PCM, `UpdateAudioLevelPercent` для Child, локально, без отправки; сброс при Stop — существующий механизм)
- Modify: `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs` (заменить `Child_держит_AudioLevelPercent_ноль_во_время_media_flow` по D8 на `Child_локальный_уровень_растёт_на_громких_кадрах_и_сбрасывается_Stop`)
- Modify: `src/BabyMonitor.App/MonitoringActivity.cs` (`showAudioLevel` для обеих ролей; ночной димминг: `DimScreenKey = "dim_screen"`, чекбокс `monitoring_dim_screen`, `Window.Attributes.ScreenBrightness = 0.15f` с восстановлением прежнего значения; Parent-секция «Чувствительность»: `SeekBar` 0..4 → `AudioSensitivityPreset`, подпись пресета, чекбокс «Подстраиваться под фоновый шум», чекбокс «Распознавать плач (ИИ)» (`monitoring_cry_ai`, по умолчанию включён), запись через `AudioDetectionSettingsStore`; одноразовый диалог «Проверьте звук» после первого успешного старта с флагом `sound_check_shown`)
- Modify: `src/BabyMonitor.App/Resources/layout/activity_monitoring.xml` (чекбокс `monitoring_dim_screen`; секция уровня доступна и Child; Parent-секция `monitoring_sensitivity_section`: `SeekBar monitoring_sensitivity`, `TextView monitoring_sensitivity_value`, `CheckBox monitoring_auto_calibrate`, `CheckBox monitoring_cry_ai`)
- Modify: `src/BabyMonitor.App/Resources/values/strings.xml` (`monitoring_dim_screen`, `monitoring_sensitivity_title`, `monitoring_sensitivity_value_format`, `monitoring_sensitivity_very_low/low/normal/high/very_high`, `monitoring_auto_calibrate`, `monitoring_cry_ai`, `monitoring_sensitivity_note`, `monitoring_sound_check_title/message/ok`)
- Modify: `tests/BabyMonitor.Architecture.Tests/ScreenRedesignTests.cs` (guard: id/строки секции чувствительности существуют, у SeekBar есть contentDescription)
- Modify: `docs/operations/device-test-checklist-v0.3.0.md`

**Interfaces:**
- `AudioDetectionSettingsStore`: `public AudioLevelOptions Current { get; private set; }`; `public AudioSensitivityPreset Sensitivity { get; }`; `public bool AutoCalibrate { get; }`; `public bool CryAiEnabled { get; }`; `public void SetSensitivity(AudioSensitivityPreset preset)`; `public void SetAutoCalibrate(bool enabled)`; `public void SetCryAiEnabled(bool enabled)`; при изменении `Current = AudioSensitivityPresets.CreateOptions(Sensitivity, AutoCalibrate)`. `Current` создаётся в конструкторе; координатор сравнивает ссылку на каждом кадре Parent и вызывает `levelDetector.UpdateOptions(settings.Current)`; `CryAiEnabled` читается `CryDetector`/координатором.
- Child loop: после успешного `ReadAsync` в `pcmBuffer` (до кодирования) создать/использовать `AudioLevelDetector` (только `LevelPercent`), вызывать `UpdateAudioLevelPercent(levelDetector.LevelPercent, mediaCts.Token)` с тем же throttle 100 мс; attention для Child не используется.
- MonitoringActivity: `private const string DimScreenKey = "dim_screen";`, `ReadDimScreenPreference()`, `ApplyScreenDim()`, восстанавливать `window.Attributes.ScreenBrightness = BrightnessDefault` в `OnPause`/`OnDestroy`; `SeekBar.ProgressChanged` → `store.SetSensitivity((AudioSensitivityPreset)progress)`; чекбокс авто-калибровки → `store.SetAutoCalibrate(checked)`; чекбокс ИИ → `store.SetCryAiEnabled(checked)`; сохранять значения в `babymonitor_ui` через store.
- Sound check dialog: `ShowSoundCheckIfNeeded()` после перехода снимка в `MediaFlowing`/Running впервые (pref `sound_check_shown=false` → показать `AlertDialog` с одной кнопкой, записать `true`); текст объясняет: если плеер приглушается от тихого шума — уменьшите чувствительность, если не реагирует на плач — увеличьте или включите автонастройку.

- [ ] **Step 1:** Тесты координатора: `Child_локальный_уровень_растёт_на_громких_кадрах_и_сбрасывается_Stop` (подать громкие PCM-кадры в fake capture, проверить `AudioLevelPercent > 0` в snapshot Child; после Stop — 0); убедиться, что Parent-уровень не изменился от Child-теста.
- [ ] **Step 2:** Guard-тест ресурсов/разметки секции чувствительности (id и строки существуют, SeekBar доступен TalkBack) — Expected: FAIL.
- [ ] **Step 3:** Реализовать store/фабрику/уровень Child + UI (чекбокс/яркость/чувствительность/авто-калибровка/диалог/строки).
- [ ] **Step 4:** Запустить тесты + build — Expected: PASS.
- [ ] **Step 5:** Device-чеклист: «Ночной режим сохраняется и восстанавливает яркость; Child показывает локальный уровень без утечки звука; диалог проверки звука показывается один раз; чувствительность и авто-калибровка применяются на лету (Очень низкая требует громкого плача, Очень высокая реагирует на тихий, при фоновом вентиляторе/ТВ нет ложного ducking); тумблер ИИ выключает нейроклассификатор и остаётся DSP; в авиарежиме классификатор работает оффлайн».
- [ ] **Step 6: Commit** `feat(family): ночной режим, локальный индикатор Child, чувствительность, ИИ-тумблер и проверка звука`.

---

### Task 20: Edge-to-edge ActionBar и доступность карточек ролей (F26, F27)

**Recommended Skill:** `superpowers:test-driven-development` (guard-тесты)

**Files:**
- Modify: `src/BabyMonitor.App/EdgeToEdgeInsets.cs` (`:47-58` — применять insets к `window.DecorView`, а не только `android.R.id.Content`; сохранить базовые paddings DecorView; не дублировать padding на Content)
- Modify: `src/BabyMonitor.App/Resources/layout/activity_main.xml` (убрать `android:contentDescription` у `role_child` `:67` и `role_parent` `:99`, оставить clickable/focusable; TalkBack читает title+hint)
- Modify: `tests/BabyMonitor.Architecture.Tests/ScreenRedesignTests.cs` (guard: у карточек ролей нет contentDescription на контейнере; заголовки/подсказки присутствуют)
- Modify: `docs/operations/device-test-checklist-v0.3.0.md`

**Interfaces:**
- `EdgeToEdgeInsets.Apply`: `var decor = window.DecorView;` базовые paddings берутся у decor; listener устанавливается на decor; `SetPadding(base + insets)`. На API <30 поведение прежнее (return до применения).
- `activity_main.xml`: `role_child`/`role_parent` без `contentDescription`; дочерние `TextView` читаются TalkBack.

- [ ] **Step 1:** Guard-тесты в `ScreenRedesignTests`: `Карточки_ролей_не_содержат_contentDescription_и_читают_hint` (парсит `activity_main.xml`: у `@+id/role_child`/`role_parent` нет `android:contentDescription`, есть `@string/role_child_hint`/`role_parent_hint`); тест на `EdgeToEdgeInsets` — проверить, что в исходнике используется `DecorView` (source-guard, как остальные platform-guard-тесты).
- [ ] **Step 2:** Запустить — Expected: FAIL.
- [ ] **Step 3:** Внести изменения XML/EdgeToEdgeInsets.
- [ ] **Step 4:** Запустить Architecture-тесты + build — Expected: PASS.
- [ ] **Step 5:** Device-чеклист: «API 30–36: ActionBar/заголовок не заезжает под status bar/вырез; крупный шрифт/ландшафт; TalkBack читает карточку роли с пояснением».
- [ ] **Step 6: Commit** `fix(ui): insets для ActionBar и доступность карточек ролей`.

---

### Task 21: Тексты, диагностика и прогресс обновления (F28, F29, F30, F31, F33)

**Recommended Skill:** `superpowers:test-driven-development` (guard-тесты ресурсов)

**Files:**
- Modify: `src/BabyMonitor.App/Resources/values/strings.xml`:
  - `diagnostics_telemetry_format`: `Метрики: отправлено {0} · получено {1} · переподключений {2} · время работы {3}` (убрать `↑↓`);
  - `diagnostics_media_note`: `Диагностика показывает состояние звука и связи без аудиоданных и личных данных.`;
  - `pairing_paste_hint`: `Если камера не сработала, вставьте текст QR-кода в поле ниже.`;
  - новый `pairing_paste_field_hint`: `Вставьте текст QR-кода`;
  - `onboarding_body`: добавить «Без аккаунта и облака: звук идёт напрямую по Wi-Fi и не записывается.»;
  - удалить `monitoring_status_initial` (`:17`), оставить `monitoring_state_initial` (`:28`).
- Modify: `src/BabyMonitor.App/Resources/layout/activity_monitoring.xml` (`@string/monitoring_state_initial`)
- Modify: `src/BabyMonitor.App/Resources/layout/activity_pairing.xml` (`:189` hint → `@string/pairing_paste_field_hint`)
- Modify: `src/BabyMonitor.App/Resources/layout/activity_update.xml` (убрать `accessibilityLiveRegion` у `update_progress_text`; у `ProgressBar` `importantForAccessibility="no"` и убрать contentDescription)
- Modify: `src/BabyMonitor.App/UpdateActivity.cs` (убрать обновление `_progress.ContentDescription`; на переходе порогов 25/50/75/100 вызывать `_progressText.AnnounceForAccessibility(...)` с форматированной строкой процента; видимый текст можно обновлять каждый процент)
- Modify: `tests/BabyMonitor.Architecture.Tests/ThemeResourcesTests.cs`/`ScreenRedesignTests.cs` (guard: `monitoring_status_initial` отсутствует; `pairing_paste_field_hint` используется; `update_progress_text` без liveRegion; `onboarding_body` содержит «Без аккаунта»)
- Modify: `tests/BabyMonitor.App`? — нет App-тестов; guard-тесты в Architecture достаточно.
- Modify: `docs/operations/device-test-checklist-v0.3.0.md`

**Interfaces:** новых типов нет; имена ресурсов — как выше.

- [ ] **Step 1:** Написать/обновить guard-тесты ресурсов и раскладок — Expected: FAIL.
- [ ] **Step 2:** Внести строки/лейауты/код Activity.
- [ ] **Step 3:** Запустить Architecture-тесты + build — Expected: PASS.
- [ ] **Step 4:** Device-чеклист: «TalkBack не читает стрелки/англицизмы; прогресс озвучивается на вехах; onboarding озвучивает приватность».
- [ ] **Step 5: Commit** `fix(ui): понятные тексты, доступность прогресса и чистка дублей строк`.

---

### Task 22: TrustedPeerSelector при нескольких устройствах (F41)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Application/Media/MediaSessionErrorCodes.cs` (добавить `public const string MultipleTrustedPeers = "media.multiple_trusted_peers";`)
- Create: `src/BabyMonitor.Application/Media/TrustedPeerSelector.cs`
- Create: `tests/BabyMonitor.Application.Tests/Media/TrustedPeerSelectorTests.cs`
- Modify: `src/BabyMonitor.App/Composition/MediaSessionFactory.cs` (`:64-73`)
- Modify: `src/BabyMonitor.App/Resources/values/strings.xml` (`media_session_multiple_trusted_peers`)
- Modify: `tests/BabyMonitor.Application.Tests/Media/MediaSessionErrorCodesTests.cs` (если есть; иначе новый тест)

**Interfaces:**
- `public static class TrustedPeerSelector` в `BabyMonitor.Application.Media`:
  - `public static Result<PairedDevice> Select(IReadOnlyList<PairedDevice> devices, DeviceRole localRole)`
  - 0 подходящих (`LocalRole == localRole`) → `Failure(NoTrustedPeer)`; >1 → `Failure(MultipleTrustedPeers)`; 1 → `Success(device)`. Выбор не зависит от `PairedAt`.
- `MediaSessionFactory` использует `TrustedPeerSelector.Select(devices.Value, role)`; при ошибке маппит код в строку ресурса: `NoTrustedPeer` → `media_session_no_trusted_peer`, `MultipleTrustedPeers` → `media_session_multiple_trusted_peers` («Найдено несколько сопряжённых устройств. Оставьте одно в разделе «Сопряжение» и повторите.»).

- [ ] **Step 1:** Тесты `TrustedPeerSelectorTests`: 0 → `NoTrustedPeer`; 1 → success; 2 для одной роли → `MultipleTrustedPeers`; 2 разных ролей → success для каждой; порядок/`PairedAt` не влияет.
- [ ] **Step 2:** Запустить — Expected: FAIL.
- [ ] **Step 3:** Реализовать селектор, код ошибки, интеграцию и строку.
- [ ] **Step 4:** Запустить тесты + build — Expected: PASS.
- [ ] **Step 5: Commit** `fix(media): явная ошибка при нескольких доверенных устройствах для роли`.

---

### Task 23: Документация и статусы находок (F43)

**Recommended Skill:** `verification-before-completion`

**Files:**
- Modify: `README.md` (статус «Семейный продукт»: код готов, device-прогон — по чеклисту; убрать устаревшее «не является рабочей радионяней» после подтверждения Task 24 или сформулировать честно до него)
- Modify: `CHANGELOG.md` `[Unreleased]` (все изменения задач 1–22 + Verification)
- Modify: `DECISIONS.md` (D1–D14 из спеки, включая отказ от Android-раннера, разрешённый владельцем `Microsoft.ML.OnnxRuntime` и оффлайн-модель, FEC, политика бесконечного reconnect, multiple trusted peers, DND, версия/лицензия модели)
- Modify: `THIRD-PARTY-NOTICES.md` (OnnxRuntime MIT + модель YAMNet и её лицензия/источник), создать/обновить `docs/product/cry-model-card.md` (оффлайн-модель в APK, SHA-256, метрики оценки, ограничения, «PCM обрабатывается только в RAM, сеть не используется»)
- Modify: `docs/product/roadmap.md`, `docs/product/vision.md` (если затронуты пользовательские возможности/статусы)
- Modify: `docs/operations/device-test-checklist-v0.3.0.md` (все новые device-пункты)
- Modify: `D:\Harness\Work-1\family-product-audit-2026-12-16.md` (статусы F01–F43: «исправлено кодом/тестом», «device-only — ожидает владельца»)
- Modify: `TASK.md` (итог, чем проверено, device-прогон честно)

**Interfaces:** нет.

- [ ] **Step 1:** Обновить документы по списку выше, не заявляя device-PASS.
- [ ] **Step 2:** Запустить `git diff --check`, полный build/test, format-check на копии без `global.json`, `dotnet list ... package --vulnerable --include-transitive` — Expected: чисто/0/0/зелёные.
- [ ] **Step 3:** Провести независимое ревью субагентом против спеки/аудита; исправить замечания.
- [ ] **Step 4: Commit** `docs: закрытие аудита «Семейный продукт — золотой стандарт»`.

---

### Task 24: Device-матрица и фиксация результатов (F06, F10, F36, F37, F39, F40; также замеры F09/F42)

**Recommended Skill:** `verification-before-completion`

**Исполнитель:** владелец на реальных устройствах (агент не может выполнить; до этого момента device-пункты остаются NOT RUN).

**Files:**
- Modify: `docs/operations/device-test-checklist-v0.3.0.md` (отметки/ссылки на протокол)
- Create: `docs/operations/device-test-results-2026-12-16.md` (новая матрица: устройства, OEM, Android, сборка, дата, PASS/FAIL, замечания)
- Modify: `docs/operations/device-test-results-2026-11-08.md` (ссылка на актуальный протокол)

**Проверки (все обязательны):**
- [ ] **Step 1 (F06):** Звонок на Parent во время «Звук передаётся» и звонок на Child: сессия не Failed, после звонка звук восстанавливается; проверить на двух устройствах и обоих направлениях звонка.
- [ ] **Step 2 (F10, F09, F42, D13, D14):** Parent + музыка/аудиокнига: тихий шум не duck-ит, плач duck-ит, громкость возвращается; наушники/Bluetooth; проверить все 5 пресетов чувствительности (Очень низкая не реагирует на умеренный плач, Очень высокая реагирует на тихий) и авто-калибровку при фоновом вентиляторе/ТВ (нет ложного ducking, плач всё равно duck-ит); **в авиарежиме/без Wi‑Fi**: ИИ-модель из APK работает оффлайн, речь/ТВ/шум не duck-ит, плач duck-ит, тумблер ИИ и fallback на DSP проверены, CPU/батарея за 8 ч в норме; проверить APK содержит `cry_yamnet_int8.onnx` и `libonnxruntime.so` для ABI; сравнить `VoiceCommunication` vs `Microphone` по слышимости/уровню; зафиксировать битрейт/потери из телеметрии (dropped/recovered) для решения по пресету Opus.
- [ ] **Step 3 (F36):** Bluetooth/наушники/смена маршрута, входящий/исходящий звонок, экран выключен.
- [ ] **Step 4 (F37, F39):** 100 reconnect-циклов (после Task 5), 8h soak, battery drain без зарядки (фиксировать %/ч, °C), TalkBack, camera↔camera, edge-to-edge API 24–36, DND-тревога/full-screen, ночной режим, Back-guard, Child-индикатор, звуковая проверка, невидимость аудио в логах.
- [ ] **Step 5 (F40):** media-only alarm (кадры стоят, control жив) и звук/вибрация/DND alarm-канала (при разрешённом и запрещённом DND-доступе).
- [ ] **Step 6:** Заполнить протокол результатами; FAIL-пункты оформить новыми находками с `файл:строка | severity | ...`; обновить README/аудит статусом после фактического прогона.

---

## Self-review плана

- **Покрытие:** все F01–F43 сопоставлены в таблице трассировки; device-only вынесены в Task 24 и не объявлены выполненными заранее.
- **Порядок:** Task 1 → 2 → 3 → 4 → 5 → 6 → 6A → 7 → 8 → 9 → 10 → 11 → 12 → 13 → 14 → 15 → 16 → 17 → 18 → 19 → 20 → 21 → 22 → 23 → 24. Зависимости: Task 3 опирается на Task 1/2 в тех же файлах (последовательные коммиты); Task 4/5 — на Task 3; Task 6A — на Task 6; Task 19 UI использует `AudioDetectionSettingsStore`, общий для D13 и `ICryDetectionSettings`; Task 9 — на Task 8; Task 13/14 — рефакторинг после стабилизации Task 1–12; Task 16 нужен для Task 15/21 guard-тестов; Task 24 — после Task 1–22.
- **Типы:** `PlaybackFocusState`/`AttentionEndResult`, `AudioRecoveryBackoff`, `AudioSensitivityPresets`/`AudioSensitivityPreset`, `IAudioDetectionSettings`, `ICryDetectionSettings`, `ICryClassifier`, `CryAttentionPolicy`, `Pcm48kTo16kResampler`, `CryDetector`, `OnnxCryClassifier`/`OnnxCryModelContract`, `AudioDetectionSettingsStore`, `DecodeThrottle`, `RtpSequenceTracker`, `TrustedPeerSelector`, `MediaSessionWatchdog`, `MediaSessionTelemetryState`, `MainScreenModel`, `PairingStepMapper`, `MonitoringIntentKeys`, `ForegroundStringKeys` определены в Interfaces своих задач; последующие задачи на них ссылаются по точным именам.
- **Review Focus:** для каждого из пяти классов рисков есть задача с тестом (Task 1–3/24; 4–5/24; 6/15/24; 8/9; 17/22).
