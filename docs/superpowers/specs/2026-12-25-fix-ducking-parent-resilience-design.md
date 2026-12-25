# Исправление регрессий: ducking в паре и обрыв Parent при ИИ плаче в фоне

Дата: 2026-12-25. Основание: владелец сообщил о двух проблемах после v0.7.11 (`2df829b`):
(A) при подключённой паре Child+Parent и включённых аудиокниге/звонке перестал
приглушаться звук другого плеера при подаче звука от радионяни;
(B) при включённой функции «Распознавать ИИ плач» на заблокированном экране или
свёрнутой радионяне рвётся связь именно у Parent.

## Подтверждённые причины (разбор main `2df829b`, v0.7.11)

### A. Ducking

1. `MonitoringMediaCoordinator.Control.cs:22-50` (`CombineAttention`) при включённом
   ИИ плача (по умолчанию `true`, `AudioDetectionSettingsStore.cs:28`) возвращает
   `dspAttention && confirmed`, где `confirmed` зависит от классификатора Parent или
   от свежего `CryState` Child. При `parentReady=true` и `IsCryConfirmed=false`, при
   `childActive=true, childConfirmed=false` или при устаревании `CryState` (>3 с)
   attention подавляется и `SetAttention(true)` не вызывается.
2. `CryTransmitGate` Child (`MediaLoops.cs:416-446`, `CryTransmitGate.cs:47-75`)
   уже фильтрует передачу по подтверждённому плачу и держит 10-секундное окно hold.
   В hold-окне звук на Parent воспроизводится, но `CrySignal` имеет
   `Active=true, Confirmed=false` — Parent повторно подавляет attention.
3. ИИ-гейт на Child и повторное подавление на Parent дублируют друг друга; к тому же
   классификаторы Parent/Child и свежесть `CryState` расходятся.
4. Для звонка: `PlaybackFocusState.UpdateCallState(false)` не сбрасывает
   `_attentionActive` при завершении звонка (сохраняет только `_focusLost`), поэтому
   после звонка возможен пропуск повторного запроса transient-may-duck, если система
   не прислала Loss-callback.

### B. Обрыв Parent в фоне при включённом ИИ плаче

1. С включённым ИИ плачем Child шлёт `CryState` ~1 раз в секунду, а Parent на каждый
   `CryState` шлёт `CryStateAck`. Ошибка `SendCryStateAckAsync` в
   `MonitoringMediaCoordinator.Control.cs:125-159` (`PumpParentControlAsync`) ставит
   `failure.TrySetResult(MediaFlowLost)` и завершает сессию.
2. `SipsorceryRealtimeTransportSession.SendControlFrameAsync` (`:437-469`) на любом
   не-отменённом исключении записи control-кадра вызывает `FailSession(MediaFlowLost)`
   и `Abort()` (`:505-526`); при фоновой заминке TLS-записи это рвёт сессию Parent.
3. Все control-отправки (Settings, CryStateAck, Ping, Pong) сериализуются одним
   `_sendLock` в `TlsSignalingConnection.SendFrameAsync` (`TlsSignalingConnection.cs:276-292`).
   У `CryStateAck` нет таймаута: зависшая запись держит lock, `ControlPumpAsync` на
   `Ping` синхронно ждёт `SendPongAsync` (`SipsorceryRealtimeTransportSession.cs:248-251`),
   перестаёт читать входящие `Pong` → через 15 с `HeartbeatMissed` и тревога Parent.
4. При закрытом ИИ-гейте Child медиакадров на Parent нет по замыслу; единственная
   жизнь Parent — heartbeat/pong и `CryState`. Поэтому заминка control-пути сразу
   выглядит как потеря связи именно у Parent и именно при ИИ плаче.
5. `ParentLossAlarm` не меняется: он корректно сбрасывается по heartbeat-pong; после
   исправления control-пути и чтения pong отдельного исключения для gate-pause не
   требуется.

## Решение

### A. Attention/ducking по фактическому звуку (Application)

- Attention Parent определяется фактической громкостью декодированного PCM:
  `AudioLevelDetector.Process` → `dspAttention` → `SetAttentionActive/playback.SetAttention`.
  Убрать `CombineAttention` и зависимость attention от `CryDetector.IsCryConfirmed`,
  `_childCryActive/_childCryConfirmed` и свежести `_lastChildCryStateAt`.
- `CryDetector` на Parent остаётся для диагностики (`CryAiDiagnostics`) и бейджа «Плач».
  `CryTransmitGate` на Child остаётся фильтром передачи по ИИ-плачу (ИИ выключен или
  классификатор недоступен → передача открыта).
- Поля `_childCryActive`, `_childCryConfirmed`, `_childCryStateReceived` сохраняются:
  они нужны для снимка, UI/диагностики и `IsChildCryGatePausedLocked`.
- Удалить неиспользуемую константу `ChildCryStateFreshTimeout` и поле
  `_lastChildCryStateAt` со сбросами; поправить XML-доки и комментарии.
- `PlaybackFocusState.UpdateCallState(false)` при завершении звонка сбрасывает
  `_attentionActive` (сохраняя `AttentionDesired`), чтобы writer loop повторил
  request focus после звонка.
- Осознанно обновить тесты, закреплявшие старое подавление attention по ИИ/свежести;
  добавить регрессию «тихий PCM при подтверждённом плаче не включает attention».

### B. Живучесть Parent в фоне при ИИ плаче (Application + Infrastructure)

- `PumpParentControlAsync`: ошибка/таймаут `SendCryStateAckAsync` не завершает
  попытку — безопасно наблюдаем через `NotifyCleanupFailure`, продолжаем pump.
  Сигнатуру сделать без `TaskCompletionSource<Error> failure`.
- `SipsorceryTransportOptions`: новый параметр `TimeSpan? controlWriteTimeout = null`
  и свойство `ControlWriteTimeout` (по умолчанию 5 с, > 0; отдельно от
  `HeartbeatTimeout`, без новой валидации «меньше heartbeat»).
- `SipsorceryRealtimeTransportSession.SendControlFrameAsync`:
  - ограничивать одну запись control-кадра `ControlWriteTimeout` через linked CTS
    и `Task.Delay(..., _timeProvider, ...)`;
  - отмена вызывающим — `OperationCanceledException` (как сейчас);
  - если соединение закрыто/сессия не `Connected` — сохранить `FailSession` и
    `RealtimeTransportClosedException` (контракт существующих тестов I01/loopback);
  - иначе (транзиентная ошибка/таймаут записи при живом соединении) — `ObserveFailure`
    и исключение вызывающему **без** `FailSession`/`Abort`; после таймаута дождаться
    завершения задачи записи, чтобы освободить `_sendLock`;
  - `SendHeartbeatPingAsync` пропускать через `SendControlFrameAsync` (таймаут
    применяется и к ping).
- `ControlPumpAsync`: отправку pong не ждать внутри цикла чтения. Одна активная
  фоновая задача pong хранит последний payload; при новом Ping во время записи
  отправляется последний после завершения текущей; ошибки pong наблюдаются без
  `FailSession`; задача включается в `GetPumpTasks()` для корректного закрытия.
- Протокол signaling v2, формат кадров, роли, pairing не меняются.

## Тесты (RED→GREEN)

### Application

- `MonitoringMediaCoordinatorTests`:
  - обновить `Parent_ИИ_отклоняет_громкий_ТВ_и_не_дукает` →
    `Parent_громкий_PCM_включает_attention_даже_если_ИИ_не_подтвердил_плач`
    (громкий PCM, классификатор 0.05, ждать `AttentionActive=true` и
    `playback.GetAttentionChanges()` содержит `true`);
  - обновить `Parent_CombineAttention_при_неподтверждённом_плаче_Child_подавляет_attention` →
    `Parent_громкий_PCM_при_неподтверждённом_CryState_Child_включает_attention`;
  - переименовать оставшиеся `Parent_CombineAttention_*` без изменения смысла
    проверок; добавить `Parent_тихий_PCM_при_подтверждённом_плаче_ИИ_и_Child_не_включает_attention`.
- `ChildCryStateFreshnessTests`: обновить
  `Parent_устаревший_Child_CryState_не_подтверждает_attention` →
  `Parent_устаревший_Child_CryState_не_снимает_attention_по_громкому_PCM`.
- `PlaybackFocusStateTests`: добавить
  `Окончание_звонка_сбрасывает_AttentionActive_но_сохраняет_желание_attention`.
- `BackgroundResilienceTests`:
  - `Parent_ошибка_отправки_CryStateAck_не_рвёт_сессию_и_следующий_ack_доставляется`;
  - `Parent_зависший_CryStateAck_не_останавливает_heartbeat_и_сессию_до_восстановления`;
  - `Parent_при_закрытом_гейте_ИИ_ошибка_CryStateAck_не_поднимает_тревогу_и_не_рвёт_сессию`.

### Infrastructure

- `SipsorceryTransportOptionsTests`: default `ControlWriteTimeout = 5 с`, custom
  значение, отказ при `<= 0`.
- `SipsorcerySessionHardeningTests`:
  - `I12_ошибка_записи_CryStateAck_не_переводит_сессию_в_Failed_и_следующий_control_кадр_отправляется`;
  - `I13_pong_от_peer_обрабатывается_пока_запись_CryStateAck_зависла`;
  - `I14_ошибка_записи_pong_не_рвёт_сессию_до_heartbeat_таймаута`;
  - `I15_таймаут_control_write_освобождает_sendLock_и_следующая_запись_проходит`.
- Сохранить зелёными существующие I01/I11, `Отмена_отправки_Settings_...`,
  `Ошибка_записи_heartbeat_ping_...`, loopback-тест закрытого канала.

## Критерии приёмки

- RED→GREEN: новые/обновлённые тесты сначала падают по ожидаемой причине, затем
  проходят после минимальных production-правок.
- В паре Child+Parent с включённым ИИ плачем громкий PCM от радионяни включает
  attention и дук-ит другой плеер; тихий PCM — нет.
- Ошибка/таймаут `CryStateAck` и фоновый сбой control-записи не рвут сессию Parent,
  не поднимают тревогу и не блокируют обработку pong; реальная потеря канала
  по-прежнему завершает сессию по heartbeat-таймауту/закрытию соединения.
- Build Release 0 warnings/0 errors; все тесты зелёные; `git diff --check` чист;
  новые NuGet-пакеты не добавлены; протокол v2/роли/pairing не изменены.
- Device-проверки (блокировка экрана/сворачивание/ducking на реальном устройстве)
  не объявляются выполненными без реального прогона владельцем.
- Коммит/пуш/тег/релиз — только по отдельному указанию владельца.

## Вне объёма и остаточные риски

- Симметричный фатальный путь `TrySendChildCryStateAsync` на Child не меняется в этой
  задаче (отдельный риск: ошибка отправки `CryState` в media-цикле Child завершает
  попытку).
- Не добавлять `WAKE_LOCK`/менять FGS-типы без отдельного измерения и ADR.
- Отмена TLS-записи по таймауту может оставить `SslStream` в неопределённом состоянии;
  при реальном повреждении потока ошибка чтения/heartbeat штатно переведёт сессию в
  `Failed` (не хуже текущего `Abort`).
