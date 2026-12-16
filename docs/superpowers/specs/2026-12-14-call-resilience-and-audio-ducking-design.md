# 2026-12-14 — Устойчивость к звонку и ducking плееров

**Статус:** реализовано 2026-12-14; актуализировано 2026-12-16 по итогам ревью (см.
`docs/superpowers/specs/2026-12-16-review-fixes-design.md`).

## 1. Проблема

### 1.1 Обрыв связи при телефонном звонке

На Parent адаптер `AndroidAudioPlaybackSession` запрашивает `AUDIOFOCUS_GAIN` на всю сессию.
При входящем/исходящем звонке Android забирает focus, адаптер ставит fault
`PlaybackUnavailable`, а `WriteAsync` начинает бросать исключение. Координатор
`MonitoringMediaCoordinator` маппит это в `SessionLost(MediaFlowLost)` и запускает
reconnect. Пока звонок активен, каждая новая попытка снова не получает focus; за
`MaxAttempts` (5) попытки исчерпываются, сессия уходит в terminal `Failed`,
foreground service вызывает `StopSession()`. После окончания звонка восстанавливаться
некому.

На Child звонок может прервать `AudioRecord` (устройство занято/микрофон замьючен).
`CaptureUnavailable`/`AdapterFailed` аналогично трактуется как потеря media flow и
запускает reconnect, который за время звонка исчерпывает попытки.

Корневая ошибка: **локальная недоступность аудиоустройства приравнена к сетевому
разрыву**. Сеть, transport и heartbeat при этом живы.

### 1.2 Нет приглушения плееров

- Уровень PCM ребёнка нигде не измеряется: нет RMS/peak/dBFS, порогов и сглаживания.
- `AndroidAudioPlaybackSession` постоянно держит `AUDIOFOCUS_GAIN`, то есть по правилам
  Android претендует на монопольное воспроизведение, а не на сосуществование с плеером.
- Ducking других приложений не запрашивается; `SetWillPauseWhenDucked(true)` и
  `LossTransientCanDuck` трактуются как полная пауза.
- Громкость `AudioTrack` не управляется.

Нужно: радионяня работает вместе с музыкой/аудиокнигой; при громком звуке ребёнка
(плач, крик), а не при тихом шуме, плеер приглушается, а радионяня остаётся слышимой
поверх него.

## 2. Решение

### 2.1 Локальный аудиосбой — восстановимый, а не разрыв сессии

1. `AndroidAudioPlaybackSession`:
   - потеря audio focus (LOSS/LOSS_TRANSIENT/LOSS_TRANSIENT_CAN_DUCK) переводит вывод
     в **suspended**: `AudioTrack.Pause/Flush`, кадры отбрасываются, но fault не
     ставится и `WriteAsync` не бросает;
   - при возврате focus (`GAIN`) вывод возобновляется;
   - если focus не дали при старте (идёт звонок), сессия всё равно стартует в
     suspended-состоянии; периодический retry перезапрашивает focus, пока он не
     вернётся;
   - terminal fault остаётся только для реальной ошибки записи в устройство.
2. `MonitoringMediaCoordinator`:
   - при `PlaybackUnavailable`/`AdapterFailed` в parent media loop сессия не теряется:
     playback-сессия освобождается, кадры продолжают приниматься и подтверждают
     жизнь peer-а, playback пересоздаётся с периодом `AudioRecoveryRetryPeriod`;
   - при `CaptureUnavailable`/`AdapterFailed` в child media loop capture
     освобождается и пересоздаётся; пока микрофон недоступен, Child отправляет
     кадры тишины 20 мс, чтобы media flow Parent не считался потерянным;
   - на время восстановления публикуется `Degraded`; после успешного возобновления —
     `MediaFlowing`;
   - `CapturePermissionDenied` и `BufferUnavailable` остаются терминальными для
     setup: это не временное состояние звонка.
3. Reconnect-политика применяется только к transport/heartbeat/network-ошибкам.
   Звонок больше не расходует `MaxAttempts`.

### 2.2 Детектор громкости и ducking

1. В Application появляется чистый (без Android) `AudioLevelDetector`:
   - считает peak/RMS PCM16 mono в dBFS;
   - порог входа `LoudThresholdDb` (по умолчанию −30 dBFS), порог выхода
     `QuietThresholdDb` (по умолчанию −38 dBFS) — гистерезис;
   - атака: не менее `AttackFrames` подряд выше порога (по умолчанию 3 кадра = 60 мс),
     чтобы одиночный щелчок не приглушал музыку;
   - удержание `HoldDuration` (по умолчанию 1.5 с) после последнего громкого кадра.
2. `ParentAudioAttentionController` (Application) связывает детектор с портом
   `IAudioPlaybackSession.SetAttention(bool)`:
   - `true` — ребёнок громкий: пора приглушить другие приложения;
   - `false` — тихо: вернуть им нормальную громкость.
3. `AndroidAudioPlaybackSession`:
   - больше не держит `AUDIOFOCUS_GAIN` постоянно;
   - на `SetAttention(true)` запрашивает `AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK`
     (API 26+) / legacy-эквивалент; плееры, соблюдающие focus, приглушаются;
   - на `SetAttention(false)` освобождает focus, плееры возвращают громкость;
   - собственная громкость остаётся на системной громкости media-потока; при
     необходимости применяется программное усиление с ограничением (limiter),
     чтобы не было клиппинга;
   - при звонке (focus lost) ducking не запрашивается и не конкурирует с вызовом.
4. UI/уведомление получают признак `AudioAttentionActive` (громкий звук ребёнка),
   чтобы состояние было наблюдаемым. Это не меняет State сессии.

## 3. Границы

- Новых NuGet-пакетов нет.
- Android-типы не пересекают границу Application: порт `IAudioPlaybackSession`
  объявляет только `SetAttention(bool)`.
- Аудио не пишется на диск, не логируется, PCM не попадает в telemetry.
- `AudioRecord`/`AudioTrack` остаются только в `Platform.Android/Audio`.
- Роли не меняются: Child только capture, Parent только playback.
- Существующие пороги heartbeat/reconnect не меняются.

## 4. Критерии приёмки

1. Parent: потеря focus во время звонка не приводит к `SessionLost`, reconnect,
   `Failed` и остановке foreground service. После звонка звук возобновляется
   автоматически.
2. Child: ошибка `AudioRecord` во время звонка не рвёт transport; после звонка
   capture пересоздаётся, media flow возобновляется.
3. Звонок на любом из двух устройств не исчерпывает `MaxAttempts`.
4. Тихий шум (ниже порога) не приглушает плеер; громкий плач приглушает и удерживает
   приглушение не менее `HoldDuration`.
5. После окончания громкого звука плеер возвращается к нормальной громкости.
6. Permission denied и несовместимый формат по-прежнему дают терминальную ошибку.
7. `dotnet build` и `dotnet test` зелёные; architecture tests не нарушены.

## 5. Что проверить на реальных устройствах

- Входящий звонок на Parent во время MediaFlowing: связь не рвётся, после звонка звук
  возвращается.
- Входящий звонок на Child: Parent не уходит в Failed, после звонка звук возвращается.
- Музыка/аудиокнига на Parent: тихий шум не duck-ит, плач duck-ит; после плача
  громкость плеера возвращается.
- Наушники/Bluetooth: ducking и focus ведут себя предсказуемо.

## 6. Фактическая реализация и уточнения (2026-12-16)

- Позиции §2.1/§2.2 реализованы в `MonitoringMediaCoordinator`,
  `AndroidAudioPlaybackSession`, `AudioLevelDetector`/`AudioLevelOptions`; уточнения и
  исправления по ревью — `docs/superpowers/specs/2026-12-16-review-fixes-design.md`.
- Гистерезис детектора: вход — не менее `AttackFrames` кадров подряд `>= LoudThresholdDb`;
  удержание — `HoldFrames`; пока уровень `>= QuietThresholdDb`, удержание не сбрасывается;
  выход — только после `HoldFrames` подряд ниже `QuietThresholdDb`. Пороги отвергают
  `NaN`/`±Infinity`/значения `> 0`; `LevelPercent` не изменил семантику.
- Attention/ducking: `SetAttention(bool)` — идемпотентное желаемое состояние; focus
  запрашивается с `SetWillPauseWhenDucked(false)` и повторяется не чаще 1 раза в секунду;
  `LossTransientCanDuck` снижает собственную громкость (`DuckVolume = 0.2`) вместо паузы;
  `Loss`/`LossTransient` и телефонный звонок по `AudioManager.Mode` ставят вывод на паузу с
  отбрасыванием устаревших кадров. Вместо программного усиления/limiter собственный вывод
  играет на системной громкости media-потока (усиление не добавлялось).
- Запись в `AudioTrack` — `WriteMode.NonBlocking` короткими вызовами под `_trackGate` без
  удержания lock на время ожидания устройства: Stop/Pause/Flush и focus-callback не
  блокируются writer-потоком.
- Не-recoverable ошибки `StartAsync`/`ReadAsync`/`WriteAsync` в циклах восстановления дают
  терминальный `Failed` с исходным кодом ошибки; recoverable ошибки (`CaptureUnavailable`,
  `PlaybackUnavailable`, `AdapterFailed`) продолжают ретраиться с публикацией `Degraded`.
- Детектор громкости (уточнение §2.2 по D4/D13, 2026-12-16): вход в attention — по RMS-энергии
  окна последних `AttackFrames` кадров (`attentionRmsDb = 10*log10(avgMeanSquare / FullScale^2)`,
  тишина = `-∞`; одиночные пики не набирают энергию окна); атака по умолчанию —
  `AudioLevelOptions.DefaultAttackFrames = 10` кадров (200 мс вместо 60 мс). Выход — гистерезис на
  уровне кадра: кадр `>= QuietThresholdDb` сбрасывает счётчик, attention снимается только после
  `HoldFrames` кадров подряд ниже эффективного порога выхода. `LevelPercent` остаётся сглаженным
  peak-индикатором. Пресеты чувствительности Parent (`AudioSensitivityPreset` /
  `AudioSensitivityPresets`): пороги входа −24/−27/−30/−33/−36 dBFS (`VeryLow`…`VeryHigh`),
  выход на 8 дБ ниже. Авто-калибровка фона (`AudioLevelOptions.AutoCalibrate`, по D13 включена по
  умолчанию в настройках App; маржа `NoiseFloorMarginDb = 12`, допустимо 3..30 дБ): EMA с шагом
  0.02 по кадрам вне attention, оценка `NoiseFloorDb` ограничена −60…−20 dBFS, эффективный порог
  входа = max(порог пресета, фон + маржа), эффективный выход = эффективный вход − 8 дБ; при
  attention фон не обучается. `AudioLevelDetector.UpdateOptions` применяет новые настройки без
  сброса attention; координатор принимает необязательный `IAudioDetectionSettings`, сравнивает
  ссылку `Current` на каждом кадре Parent и обновляет детектор на лету; новый детектор на старте
  сеанса/попытки сбрасывает оценку фона.
- Device-проверки §5 остаются ручными: чеклист
  `docs/operations/device-test-checklist-v0.3.0.md`, раздел F; PASS на устройстве не заявлен.

- **D14 (оффлайн-нейродетектор плача, 2026-12-16).** В Parent добавлен локальный ONNX-классификатор
  плача (`ICryClassifier` / `OnnxCryClassifier`, `Microsoft.ML.OnnxRuntime` 1.22.1, MIT) с моделью
  YAMNet INT8 в APK asset (`Assets/cry_yamnet_int8.onnx`, `Assets/cry_labels.txt`, SHA-256 и контракт
  в `CryModelAssets`, чтение через `AssetManager` без сети). Вход модели — `waveform` float32
  `[15 600]` (0.975 с 16 кГц), выход `output_0` `[frames, 521]`, класс `Baby cry, infant cry` берётся
  из карты меток (индекс 20). `Pcm48kTo16kResampler` (FIR 65 отводов, срез 7 кГц, Блэкман, децимация
  3:1) получает окно 48 кГц 46 800 сэмплов; `CryDetector` копит последние 0.975 с и раз в 200 мс в
  фоновой задаче вызывает классификатор; `CryAttentionPolicy` подтверждает плач после 2 подряд
  значений ≥ порога входа и снимает при < порога выхода, пороги из пресета
  (`AudioSensitivityPresets.GetCryThresholds`: VeryLow 0.75/0.55, Low 0.65/0.45, Normal 0.55/0.35,
  High 0.45/0.25, VeryHigh 0.35/0.20). Attention Parent = `dspLoud && cryConfirmed` при готовом и
  доступном ИИ; иначе (warm-up, ошибка загрузки/инференса, выключенный тумблер
  `ICryDetectionSettings.CryAiEnabled`) — DSP-fallback; после ошибки инференса повтор через 5 с.
  Без `ICryClassifier` поведение прежнее (DSP-only). Метрики на отложенном наборе в окружении сборки
  не измерены — см. `docs/product/cry-model-card.md` и device-чеклист раздела H; решение о
  включении по умолчанию — за владельцем.
