# Фоновая устойчивость сессии: не рвать связь и не тревожить на фоновых заминках

Дата: 2026-12-24. Основание: владелец — после изменений v0.7.9/v0.7.10 при блокировке экрана
или сворачивании приложения (не закрытии) у Parent/Child сразу теряется связь и на Parent
срабатывает тревога; раньше в фоне всё работало; настройки «не засыпать экран» не помогают.

## Подтверждённые причины (main `5ee7f9a`, диапазон `0d73106..HEAD`, commit `66618cb`)

1. **Отправка Settings стала фатальной.** `ControlSendTimeout = 2 с`
   (`MonitoringMediaCoordinator.Control.cs:20`): `EnsureSettingsSentAsync`
   (`...MediaLoops.cs:649-730`) по таймауту или исключению возвращает false и выставляет
   `settingsSendError = MediaFlowLost`; начальная отправка (`:743-749`) даёт
   `AttemptOutcome.SessionLost`, а периодический `RunParentSettingsLoopAsync`
   (`Control.cs:95-119`) — `failure.TrySetResult(...)` → разрыв попытки. В v0.7.8 ошибка
   периодической отправки игнорировалась и повторялась. В фоне (Wi‑Fi power-save, засыпание CPU,
   задержка TLS-записи) одна задержка >2 с рвёт сессию; `FailSession` дополнительно абортит
   signaling-сокет (`SipsorceryRealtimeTransportSession.cs:493-514`,
   `TlsSignalingConnection.Abort()`), поэтому обрыв виден и у peer.
2. **Подавление watchdog по закрытому гейту истекает через 3 с.**
   `IsChildCryGatePausedLocked` (`MonitoringMediaCoordinator.Publishing.cs:1028-1049`):
   - Parent: требует `_lastChildCryStateAt` не старше `ChildCryStateFreshTimeout = 3 с`
     (`MonitoringMediaCoordinator.cs:69`); Child шлёт `CryState` из media-цикла (раз в 1 с),
     при фоновой паузе кадров >3 с подавление снимается → `MediaSessionWatchdog` через 2 с
     (`MediaTimeout`) вызывает `Fail(..., activateAlarm: true)` → мгновенная тревога Parent
     (`ActivateMediaAlarm`, `Lifecycle.cs:324-401`);
   - Child: требует свежести `_lastChildTransmitPausedAt` ≤3 с; остановка кадров захвата >3 с
     на закрытом гейте роняет попытку (закреплено `MediaGatePauseWatchdogTests`).
3. **Ошибка ping сразу рвёт транспорт.** `SendHeartbeatPingAsync`
   (`SipsorceryRealtimeTransportSession.cs:347-365`) ловит любое исключение и вызывает
   `FailSession(MediaFlowLost)`; `FailSession` теперь `Abort()`-ит signaling — короткий сбой
   control-записи в фоне убивает сессию у обоих. Раньше потерю определял порог pong (15 с).

## Решение

### 1. Settings Parent → Child: ретраи вместо обрыва (Application)
- `EnsureSettingsSentAsync` сохраняет ограничение одной попытки `ControlSendTimeout` (зависшая
  запись отменяется через linked CTS, чтобы не держать `settingsSendGate`), но таймаут/ошибка
  отправки — **неповод завершать попытку**: результат «не отправлено сейчас, повторить позже»,
  без `settingsSendError` как фатального исхода.
- Начальная отправка не возвращает `SessionLost` по таймауту/ошибке: попытка продолжает работу,
  watchdog уже стартует до неё (M04 сохранён), периодический цикл повторит отправку.
- `RunParentSettingsLoopAsync` продолжает цикл при неудаче (следующий тик через 1 с); не
  вызывает `failure.TrySetResult`. Реальная потеря связи приходит штатно: `transport.StateChanged`
  (Failed/Closed) → failure, heartbeat-таймаут 15 с, watchdog.
- Ошибки/таймауты отправки наблюдаются безопасно (без PII) через существующий наблюдатель
  очистки/лог, но не роняют сессию.

### 2. Подавление media-stall на закрытом гейте — по состоянию, а не по 3-секундной свежести
- Parent: `IsChildCryGatePausedLocked` = `_childCryActive && !_childCryConfirmed` (без проверки
  свежести `CryState`); сбрасывается штатно при Reconnecting/Stop/Failed. Живучесть Child
  контролируется heartbeat (15 с) и `ParentLossAlarm` (15 с), а не отсутствием медиапакетов.
- Child: для паузы по гейту отдельный допуск `ChildGatePauseFreshTimeout = 15 с` (выровнен с
  heartbeat-таймаутом): фоновая заминка не рвёт сессию, а реальная остановка захвата всё ещё
  приводит к срабатыванию watchdog после окна.
- `ChildCryStateFreshTimeout = 3 с` остаётся только для `CombineAttention` (устаревший CryState
  не подтверждает attention) — на разрыв сессии не влияет.

### 3. Heartbeat-ping: ошибка записи не фатальна
- `SendHeartbeatPingAsync`: исключение отправки ping наблюдаемо логируется/наблюдается, но не
  вызывает `FailSession`; потерю определяет существующий порог `heartbeatTimeout` (15 с →
  `HeartbeatMissed`). `FailSession` с `Abort()` остаётся для настоящих отказов (закрытие
  control-канала, heartbeat-таймаут, terminal ICE/media).

### 4. Тесты (RED→GREEN, осознанное обновление закреплённого поведения v0.7.9)
- `PeriodicSettingsFailureTests` → новое ожидание: устойчивый сбой/таймаут `SendSettings` не
  роняет сессию (остаётся MediaFlowing при живом heartbeat/media), повторы продолжаются, после
  восстановления адаптера Settings доставляются. Добавить тест «таймаут отправки Settings не
  рвёт сессию» (hang >2 с → потом успех).
- `ParentSettingsSendHangTests` (M04) сохраняется: watchdog стартует до отправки и переводит
  попытку из Connected при зависшем адаптере (first-frame timeout).
- `MediaGatePauseWatchdogTests`: второй тест — срабатывание после окна 15 с вместо 3 с; новый
  тест «фоновая заминка ≤10 с на закрытом гейте не рвёт сессию» (Child и Parent).
- `ParentCryGateMediaTests`: второй тест — при пропаже `CryState` с живым heartbeat сессия не
  рвётся по media (ожидаемая пауза); потеря определяется heartbeat-таймаутом/тревогой.
- `SipsorcerySessionHardeningTests`: новый тест — ошибка записи ping не вызывает немедленный
  `FailSession`/`Abort` (сессия живёт до heartbeat-таймаута); I01/I11 остаются.
- `ChildCryStateFreshnessTests` (attention) не меняется.

### 5. Релиз v0.7.11
- Version 0.7.11 (711), CHANGELOG `[0.7.11]`, README/roadmap/DECISIONS/TASK/чеклист.
- Проверки на ASCII-копии: build Release 0/0, все тестовые сборки, format, vuln, diff-check.
- Коммит, push `main`, CI green, тег `v0.7.11`, Release workflow green, проверить ассеты.

## Что нельзя
- не менять протокол signaling v2, pairing/криптографию, роли Child/Parent, ApplicationId,
  signing secrets; не добавлять NuGet-пакеты; не переносить Android-типы в Domain/Application;
- не логировать/сохранять PCM/Opus, токены, ключи, fingerprint, IP, персональные данные;
- не ослаблять тесты (изменения тестов — только под осознанно изменённое поведение);
- device-сценарии не объявлять выполненными без реального прогона.

## Критерии приёмки
- Таймаут/ошибка отправки `Settings` не переводит сессию в Degraded/Reconnecting/Failed.
- Фоновая заминка (пауза кадров/CryState/Capture ≤10 с) на закрытом гейте не рвёт сессию и не
  поднимает тревогу Parent; реальная потеря (heartbeat 15 с) по-прежнему обнаруживается.
- Ошибка ping не рвёт сессию до heartbeat-таймаута.
- Все тесты зелёные, build 0/0, format exit 0, vuln чисто, diff-check чист.
- Коммит/push, CI green, тег v0.7.11, Release workflow green и ассеты на месте.
