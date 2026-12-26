# Устойчивость сессии Parent в фоне при включённом ИИ плаче — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development или superpowers:executing-plans, чтобы выполнять план по задачам. Шаги отмечать `- [ ]`.

**Goal:** связь Child↔Parent перестаёт обрываться при сворачивании/блокировке Parent, когда включено распознавание плача (ИИ) на Parent.

**Architecture:** при закрытом ИИ-гейте Child шлёт кадры тишины вместо полного молчания (Parent сохраняет активный медиапоток/аудиовыход); `CryState` Child отправляется отдельным нефатальным pump-ом вне аудио-цикла; `CryDetector` не пересчитывает неизменённое окно; `MonitoringForegroundService` удерживает `PARTIAL_WAKE_LOCK` на время активной сессии.

**Tech Stack:** C#/.NET for Android, xUnit, существующие hand-written fakes Application и Android-платформа; без новых NuGet-пакетов.

**Spec:** `docs/superpowers/specs/2026-12-26-cry-gate-background-stability-design.md`

## Global Constraints

- Не менять протокол signaling v2, pairing-криптографию, роли Child/Parent, ApplicationId/подпись, signing secrets.
- Не добавлять NuGet-пакеты; Android-типы не переносить в Domain/Application; PCM/Opus не логировать и не сохранять.
- Каждое изменение поведения — сначала падающий тест, затем минимальный код; существующие тесты не ослаблять (осознанные обновления под новое поведение перечислены в задачах).
- `MediaLoops.cs` не должен превышать 1200 строк (`MobileCodeQualityTests`).
- Не создавать commit/branch/tag/PR без отдельного указания владельца; device-сценарии не объявлять проверенными без реального прогона.

## Review Focus

- При закрытом гейте Child по сети идут только Opus-кадры тишины (нулевой PCM), захваченный звук не утекает; Parent получает непрерывный медиапоток и пишет тишину в `AudioTrack`.
- Ошибка/таймаут/зависание `SendCryStateAsync` на Child не завершает попытку и не блокирует 20-мс аудио-цикл; остановка попытки не подвешивает очистку.
- `CryDetector` не вызывает классификатор, если содержимое окна не изменилось после успешного анализа; повторы после ошибки и при новых кадрах работают как раньше.
- Wake lock берётся только на активную сессию сервиса и гарантированно отпускается при успешном/неуспешном завершении и `OnDestroy`.

---

### Task 1: Тишина как keepalive при закрытом гейте (Child)

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.MediaLoops.cs` (ветка захвата, ок. 443-516)
- Modify (при необходимости): `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Control.cs` (`TrySendSilenceFrameAsync`, ок. 160-209)
- Test: `tests/BabyMonitor.Application.Tests/Media/ChildCryGateCoordinatorTests.cs`
- Test-infra (при необходимости): fake-кодек в `tests/BabyMonitor.Application.Tests/Media/` (запись выходного PCM закодированных блоков)

**Interfaces:**
- Consumes: `TrySendSilenceFrameAsync(IRealtimeTransportSession, byte[] pcmBuffer, byte[] encodedBuffer, CancellationToken)`; `_codec.Encode`; `SendAudioAsync`; `MarkMediaFrame`.
- Produces: при `cryActive && !gateOpen` в ветке захвата Child отправляет кадр тишины (выделенный нулевой `silencePcmBuffer` на попытку, не `pcmBuffer` захвата), обновляет `mediaFlowing`/`PublishMediaFlowing`/`audioDegraded` тем же путём, что и обычный кадр.

- [ ] **Step 1: Обновить/добавить падающие тесты в `ChildCryGateCoordinatorTests.cs`**
  - `Child_при_включённом_ИИ_без_подтверждённого_плача_отправляет_только_тишину_без_звука_микрофона` (вместо `..._не_кодирует_и_не_отправляет_кадры`): после закрытия гейта на N кадрах захвата (PCM=1000) `SendAudioCalls` растёт на N; каждый закодированный блок после закрытия гейта содержит только нулевой PCM; ненулевой захваченный сигнал не закодирован.
  - `Child_при_подтверждённом_плаче_отправляет_кадры_и_переходит_на_тишину_после_истечения_hold`: после hold `SendAudioCalls` продолжает расти, но кодируемый PCM — нулевой; состояние не `Reconnecting`/`Failed`.
- [ ] **Step 2: RED** — `dotnet test BabyMonitor.slnx --filter "FullyQualifiedName~ChildCryGateCoordinatorTests"` (ожидаемые падения: при закрытом гейте кадров нет).
- [ ] **Step 3: GREEN** — в ветке захвата при закрытом гейте вызывать `TrySendSilenceFrameAsync` с отдельным нулевым буфером; ошибку отправки обрабатывать как в обычном аудио-пути (`SessionLost`); после успешной отправки — та же логика `mediaFlowing`/`PublishMediaFlowing`/`audioDegraded`. Захваченный звук не кодировать и не обнулять `pcmBuffer` до обработки детектором/уровнем.
- [ ] **Step 4: Прогон** — тот же фильтр, все зелёные.

---

### Task 2: `CryState` Child — bounded-канал и нефатальный pump

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.MediaLoops.cs` (Child-цикл: канал, throttle-enqueue вместо `TrySendChildCryStateAsync`, запуск/остановка pump; поднять `mediaCts` до внешнего `try`, чтобы отменить в `finally`)
- Modify: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Control.cs` (`PumpChildCryStateAsync`)
- Test: `tests/BabyMonitor.Application.Tests/Media/ChildCryGateCoordinatorTests.cs` или новый `ChildCryStateResilienceTests.cs`
- Test-infra: `FakeRealtimeTransportSession` — управляемая ошибка/зависание `SendCryStateAsync`

**Interfaces:**
- Consumes: `IRealtimeTransportSession.SendCryStateAsync(CrySignal, CancellationToken)`; `ControlResendInterval`; `ControlAckQueueCapacity`; `NotifyCleanupFailure(Exception)`; `CancelQuietly(CancellationTokenSource)`.
- Produces: `RunChildMediaLoopAsync` создаёт `Channel<CrySignal>` (bounded, DropOldest), `EnqueueChildCryState(signal)` (изменение — сразу, повтор — не чаще 1 с), `PumpChildCryStateAsync(transport, reader, token)`; ошибки отправки (кроме отмены токена) наблюдаются и не завершают попытку.

- [ ] **Step 1: Тесты RED**
  - `Child_ошибка_отправки_CryState_не_рвёт_сессию_и_следующий_CryState_доставляется` (transport бросает на первой отправке; сессия остаётся `Connected`, затем CryState доставлен).
  - `Child_зависшая_отправка_CryState_не_блокирует_аудио_цикл_и_не_рвёт_сессию` (первая отправка не завершается; кадры захвата продолжают кодироваться/отправляться; после снятия зависания/ошибки сессия жива).
  - `Child_остановка_во_время_зависшей_отправки_CryState_не_подвешивает_очистку` (Stop завершается за ограниченное время).
- [ ] **Step 2: RED** — фильтр по новым тестам.
- [ ] **Step 3: GREEN** — реализовать канал+pump; в `finally` Child-попытки: `TryComplete` канала, отмена `mediaCts` (через `CancelQuietly`), `await` pump с catch `OperationCanceledException`; `TrySendChildCryStateAsync` удалить/заменить.
- [ ] **Step 4: Прогон** — новые тесты + `ChildCryGateCoordinatorTests` + `ChildSettingsPauseBranchTests` + `BackgroundResilienceTests` зелёные; `MediaLoops.cs` ≤ 1200 строк.

---

### Task 3: `CryDetector` не пересчитывает неизменённое по содержимому окно

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Application/Media/CryDetector.cs`
- Test: `tests/BabyMonitor.Application.Tests/Media/CryDetectorTests.cs`

**Interfaces:**
- Consumes: `PushFrame(ReadOnlySpan<byte>)`, `AnalyzeOnceAsync(CancellationToken)`, `ICryClassifier.ClassifyCry`, `_nextRetryAt`.
- Produces: копия последнего проанализированного окна (`_hasAnalyzedWindow` + `_lastAnalyzedWindow`, под `_bufferSync`); при успешном предыдущем анализе (`_nextRetryAt is null`) и совпадении содержимого скопированного окна с копией `AnalyzeOnceAsync` выходит до ресемплинга и вызова классификатора. `ResetConfirmation()` (выключенный ИИ) сбрасывает `_hasAnalyzedWindow`, чтобы после повторного включения окно было переоценено.

- [ ] **Step 1: Тесты RED**
  - `Повторный_анализ_без_новых_кадров_не_вызывает_классификатор`;
  - `Повторный_анализ_с_неизменным_содержимым_окна_не_вызывает_классификатор` (steady-state: кадры тишины каждые 20 мс не меняют содержимое окна);
  - `После_повторного_включения_ИИ_окно_переоценивается_без_новых_кадров`;
  - `Новые_кадры_после_паузы_снова_запускают_инференс` (кадры с другим содержимым);
  - `После_ошибки_инференса_повтор_по_таймауту_выполняется_без_новых_кадров` (существующее поведение повтора через 5 с сохраняется).
- [ ] **Step 2: RED** — фильтр `CryDetectorTests`.
- [ ] **Step 3: GREEN** — минимальная правка `CryDetector`.
- [ ] **Step 4: Прогон** — `CryDetectorTests` и `ChildCryGateCoordinatorTests` зелёные.

---

### Task 4: `PARTIAL_WAKE_LOCK` на время активной сессии (Platform.Android) + ADR

**Recommended Skill:** `superpowers:test-driven-development`

**Files:**
- Modify: `src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs`
- Modify: `src/BabyMonitor.App/AndroidManifest.xml`
- Modify: `tests/BabyMonitor.Architecture.Tests/AndroidManifestTests.cs` (`ExpectedPermissions`)
- Modify: `tests/BabyMonitor.Architecture.Tests/StoreReadinessTests.cs` (если перечисляет разрешения)
- Modify: `DECISIONS.md` (D20), `docs/superpowers/specs/...` (при уточнении)
- Test: по возможности unit-тест очистки (если есть тестируемый helper); иначе guard-тест манифеста + ревью жизненного цикла.

**Interfaces:**
- Consumes: `Android.OS.PowerManager`, `WakeLock`; `MonitoringForegroundService.HandleStart/StartForegroundApi30/StopSession/OnDestroy`.
- Produces: поле `_wakeLock` (или небольшой internal-scope-обёртка), `AcquireWakeLock()` после успешного `StartForeground`, `ReleaseWakeLock()` идемпотентно в `StopSession`, `OnDestroy`, ветках отказа старта; `<uses-permission android:name="android.permission.WAKE_LOCK" />`; запись D20.

- [ ] **Step 1: Guard-тест манифеста** — обновить `ExpectedPermissions` (тест RED до правки manifest).
- [ ] **Step 2: Manifest + сервис** — добавить permission; acquire/release по жизненному циклу сервиса с try/catch-warn без падения сервиса; не удерживать после остановки/ошибки.
- [ ] **Step 3: ADR D20** в `DECISIONS.md` (измеренная необходимость, границы, риски).
- [ ] **Step 4: Прогон** — Architecture-тесты зелёные (в репозитории с `.git`).

---

### Task 5: Документация, полный прогон проверок (без релиза)

- [ ] Обновить `CHANGELOG.md` `[Unreleased]`, `docs/operations/device-test-checklist-v0.3.0.md` (пункт §O: Parent + ИИ, свернуть/заблокировать 10+ минут, тревоги нет, после разблокировки звук/ИИ работают), `TASK.md` прогресс.
- [ ] `dotnet build BabyMonitor.slnx -c Release` (ASCII-копия как в CI) — 0 warnings/0 errors.
- [ ] `dotnet test BabyMonitor.slnx --no-build -c Release` — все зелёные.
- [ ] `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore` (если доступен SDK).
- [ ] `dotnet list BabyMonitor.slnx package --vulnerable --include-transitive`.
- [ ] `git diff --check` чист.
- [ ] Коммит/пуш/тег/релиз — только по отдельному указанию владельца.
