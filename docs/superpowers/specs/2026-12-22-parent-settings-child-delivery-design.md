# Настройки Parent → Child (чувствительность, фоновый шум, ИИ плача) + протокол v2

Дата: 2026-12-22. Основание: владелец — настройки Parent «чувствительность микрофона»,
«подстраиваться под фоновый шум» и «распознавать плач (ИИ)» не работали никогда; подтверждена
гипотеза о доставке настроек с Parent на Child. Владелец одобрил: усиление PCM, адаптивный гейт,
классификатор на Parent и дублирование на Child, обмен с ответами в обе стороны, протокол v2,
новую формулу авто-калибровки, индикацию attention/плача в UI Parent.

## Подтверждённые причины (main `0b274f8`)

1. Доставки настроек Parent → Child нет: signaling не несёт сообщений настроек
   (`SignalingProtocol.cs:63-88`), `ControlPumpAsync` рвёт сессию на неизвестном сообщении
   (`SipsorceryRealtimeTransportSession.cs:174-220`), Child-цикл использует дефолтный детектор
   (`MediaLoops.cs:30`) и захват без обработки; классификатор плача создавался только для Parent
   (`MediaSessionFactory.cs:113-118`).
2. На Parent настройки влияли только на `attention` → ducking чужих плееров
   (`MediaLoops.cs:606-618,822-833` → `AndroidAudioPlaybackSession.cs:222-254,600-664`); звук,
   индикатор уровня, тревога и уведомления от них не зависели.
3. Авто-калибровка по умолчанию маскирует пресеты: `max(пресет, фон+12)`, фон до −20 dBFS,
   обучение только при `windowRmsDb < порог пресета` (`AudioLevelDetector.cs:131-137,174-183`).
4. Гейт ИИ по умолчанию сужал attention; при null/недоступном классификаторе тумблер не менял
   ничего; индикации attention/плача в UI не было.
5. `Sensitivity/AutoCalibrate/CryAiEnabled` не volatile.

## Решение

### 1. Протокол signaling v2 (Infrastructure)
- `SignalingProtocol.CurrentVersion = 2` (несовместимость старых APK — явный `UnsupportedVersion`).
- Новые типы кадров: `Settings = 9`, `SettingsAck = 10`, `CryState = 11`, `CryStateAck = 12`;
  `SignalingMessageKind`: `Settings = 7`, `SettingsAck = 8`, `CryState = 9`, `CryStateAck = 10`;
  лимит payload — `MaxControlBytes`.
- Payload (строгая валидация → `SignalingProtocolException`):
  - `Settings`/`SettingsAck`: `[version=1][preset 0..4][flags: bit0 autoCalibrate, bit1 cryAiEnabled,
    bits 2..7 = 0]` (3 байта).
  - `CryState`/`CryStateAck`: `[version=1][flags: bit0 active, bit1 confirmed, bits 2..7 = 0]`
    (2 байта).
- `TlsSignalingConnection`: `SendSettingsAsync`, `SendSettingsAckAsync`, `SendCryStateAsync`,
  `SendCryStateAckAsync`; декодирование новых кадров в `SignalingMessage` (payload в
  `ControlPayload`).
- `SipsorceryRealtimeTransportSession`: новые методы/события порта; в `ControlPumpAsync` новые
  ветки диспетчеризации; ошибки I/O/закрытие канала при отправке → `FailSession(MediaFlowLost)`.

### 2. Application-порт
- `AudioDetectionSettingsSnapshot` (record): `Sensitivity`, `AutoCalibrate`, `CryAiEnabled`;
  валидация `Enum.IsDefined(Sensitivity)`; `Default = (Normal, true, true)`.
- `CrySignal` (record): `Active`, `Confirmed`.
- `IRealtimeTransportSession`: `SendSettingsAsync`, `SendSettingsAckAsync`, `SendCryStateAsync`,
  `SendCryStateAckAsync`; события `SettingsReceived`, `SettingsAckReceived`, `CryStateReceived`,
  `CryStateAckReceived`.

### 3. Child: применение настроек
- `ChildAudioProcessor` (Application.Media, чистый, без Android):
  - `UpdateSettings(snapshot)`.
  - `ProcessFrame(Span<byte> pcm16)` (20 мс, 48 кГц, PCM16 LE, на месте):
    - оценка RMS кадра в dBFS (без аллокаций);
    - при `AutoCalibrate`: EMA фона (шаг 0.02, clamp −60…−20 dBFS; инициализация первым кадром;
      обучение только при `frameRmsDb < noiseFloor + MarginDb`); гейт: кадр ниже
      `noiseFloor + MarginDb` (Margin = 6 дБ) ослабляется в `GateAttenuation = 0.2`;
    - усиление по пресету: `AudioSensitivityPresets.GetCaptureGain`:
      `VeryLow 0.5`, `Low 0.70710678`, `Normal 1.0`, `High 1.41421356`, `VeryHigh 2.0`
      (шаг √2); клиппинг к диапазону `short`.
- Child-цикл (`RunChildMediaLoopAsync`): `ChildAudioProcessor` применяется к каждому кадру до
  Opus-кодирования и локального индикатора; настройки приходят сообщением `Settings` (снимок
  хранится в потокобезопасном состоянии), на каждое сообщение Child отвечает `SettingsAck`.
- Классификатор плача создаётся и на Child (`MediaSessionFactory` — без условия `role == Parent`);
  Child-цикл создаёт `CryDetector` по полученным настройкам (received `CryAiEnabled`/пресет),
  пушит обработанные кадры, наблюдает `Active = IsReady && IsAvailable && CryAiEnabled` и
  `Confirmed = IsCryConfirmed` и при изменении отправляет `CryState`; изменения состояния
  подтверждаются `CryStateAck`.
- Parent-цикл: после установки сессии и при каждом изменении снимка отправляет `Settings`
  (снимок: пресет из `Current.LoudThresholdDb`, `AutoCalibrate` из `Current`, `CryAiEnabled` из
  `ICryDetectionSettings`); `SettingsAckReceived` сохраняет подтверждённый снимок; `CryStateReceived`
  сохраняет `ChildCryActive/Confirmed` и отправляет `CryStateAck`.
- `CombineAttention`: при включённом ИИ и активном хотя бы одном ИИ (`parentReady ||
  childActive`) требовать подтверждение `(parentReady && parentConfirmed) || (childActive &&
  childConfirmed)`; если ни один ИИ не активен — DSP-fallback; при выключенном ИИ — DSP.
- `MediaSessionSnapshot`: новые необязательные поля (Parent-only):
  `AttentionActive`, `PeerConfirmedSettings` (`AudioDetectionSettingsSnapshot?`),
  `ChildCryActive`, `ChildCryConfirmed`. Сброс при Start/Reconnecting/Stopping/Failed.

### 4. Parent: формула авто-калибровки
- `effectiveLoudDb = max(LoudThresholdDb, noiseFloor + NoiseFloorMarginDb + presetOffset)`, где
  `presetOffset = LoudThresholdDb − DefaultLoudThresholdDb` (Normal −30 → 0; VeryLow +6 … VeryHigh −6).
- Обучение фона: при `AutoCalibrate && !IsAttentionActive && windowCount >= AttackFrames &&
  windowRmsDb < effectiveLoudDb` (использовать эффективный порог до обновления).
- `AudioDetectionSettingsStore`: `Sensitivity`, `AutoCalibrate`, `CryAiEnabled` — volatile поля.

### 5. UI Parent и диагностика
- На экране Parent — красивый бейдж состояния: «Тихо» / «Громкий звук» / «Плач» (пилюля с
  цветами Calm Night, light/night), live region, contentDescription; видим для Parent при
  активной сессии; источник — `CryAiDiagnostics.CryConfirmed` → «Плач», `AttentionActive` →
  «Громкий звук», иначе «Тихо».
- Диагностика: строки о подтверждении настроек Child (`PeerConfirmedSettings`) и состоянии ИИ
  плача Child (`ChildCryActive/ChildCryConfirmed`), в отчёте и на экране «Диагностика».

### Безопасность
- Сообщения идут по уже аутентифицированному TLS-каналу (pinned identity + assertion); payload —
  2–3 байта без секретов/PII; битый payload — `SignalingProtocolException` (сессия завершается
  штатно, как для остальных нарушений протокола).
- Протокол v2: старый peer отклоняется на handshake (`UnsupportedVersion`), смешанные версии не
  создают ложного впечатления работы.

## Критерии приёмки
- Тесты (RED→GREEN): кодек/протокол v2, loopback Settings/ack/CryState/ack, `ChildAudioProcessor`
  (усиление, гейт, клиппинг), `AudioLevelDetector` (новая формула, различимость пресетов,
  обучение при громком фоне), координатор (Parent шлёт настройки сразу и на изменение, ack,
  Child применяет и отвечает, Child-ИИ и объединение attention), snapshot-валидация,
  DiagnosticsReportBuilder, UI-guard-тесты.
- Build Release 0 warnings/0 errors, все тесты зелёные, format-check, vuln scan, `git diff --check`.
- Версия 0.7.7 (707), CHANGELOG/README/roadmap/DECISIONS/device-checklist/TASK обновлены;
  коммит, push, тег и зелёный Release workflow.
- Device-сценарии не объявляются выполненными без реального прогона.
