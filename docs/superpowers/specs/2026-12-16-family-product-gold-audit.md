# 2026-12-16 — «Семейный продукт — золотой стандарт»: спека исправлений по аудиту

**Статус:** план составлен, ожидает одобрения владельца в активном `TASK.md`.
**Основание:** аудит `D:\Harness\Work-1\family-product-audit-2026-12-16.md` (43 находки).
**Правила:** `AGENTS.md`, `MOBILE.md`, `AGENTS_baby_monitor.md`, `.specify/memory/constitution.md`,
`DECISIONS.md`.
**Store-этап** (магазин, листинг, Play-декларации, юридические документы, ассеты, closed testing,
AAB/16 KB) в эту спеку не входит.

## 1. Цель

Закрыть все 43 находки аудита: сделать обе обязательные «фишки» (звонок не рвёт связь;
громкий звук ребёнка приглушает плеер) проверяемыми и надёжными, устранить ночные terminal-Failed
и resource-churn, поднять инженерный/UI-уровень до «золотого стандарта» для семьи.

## 2. Нумерованные находки

| ID | Находка аудита (файл:строка) | Severity |
|---|---|---|
| F01 | AndroidAudioPlaybackSession.cs:226 — SetAttention(false) снимает focusLost при внешнем Loss | medium |
| F02 | MonitoringMediaCoordinator.cs:70 — AudioRecoveryRetryPeriod 500 мс churn во время звонка | medium |
| F03 | MonitoringMediaCoordinator.cs:2195 — MediaTimeout 2 с от старта media loop на reconnect | medium |
| F04 | MonitoringMediaCoordinator.cs:1580 — отмена mediaCts маскирует TerminalFailure | low |
| F05 | BabyMonitor.slnx:9 — нет тестов App/Platform (Android-адаптеры) | high |
| F06 | device-test-checklist:106 — звонок Parent/Child не проверен на устройствах | high |
| F07 | AudioLevelDetector.cs:56 — только peak, а не RMS-окно | low |
| F08 | AudioLevelDetector.cs:83 — промежуточный уровень не сбрасывает счётчик выхода | low |
| F09 | AndroidAudioCapture.cs:37 — VoiceCommunication AEC/NS/AGC не сравнен с MIC/UNPROCESSED | low |
| F10 | device-test-checklist:108 — ducking не проверен на устройствах | high |
| F11 | ReconnectPolicy.cs:18 — maxAttempts=5 даёт terminal Failed ночью | high |
| F12 | MonitoringMediaCoordinator.cs:79 — NetworkWaitTimeout 60 с даёт terminal Failed | high |
| F13 | MonitoringMediaCoordinator.cs:51 — монолит 3029 строк | medium |
| F14 | ReconnectPolicy.cs:100 — jitter зависит только от номера попытки | low |
| F15 | .github/workflows/ci.yml:120 — покрытие без порога, нет Android-тестов | medium |
| F16 | ConcentusAudioCodec.cs:133 — нет FEC-декода, валидации длины, битый кадр рвёт сессию | low |
| F17 | AndroidAudioPlaybackSession.cs:437 — Write под общим _trackGate | low |
| F18 | MonitoringForegroundService.cs:782 — alarm-канал без DND bypass/full-screen | high |
| F19 | MonitoringForegroundService.cs:1393 — contentIntent ведёт на MainActivity | medium |
| F20 | MainActivity.cs:31 — нет баннера активной сессии/возврата | medium |
| F21 | PairingActivity.cs:135 — системный Back не перехвачен во время busy | medium |
| F22 | PairingActivity.cs:851 — шаг 3 из 3 недостижим, шаги не соответствуют этапам | low |
| F23 | MonitoringActivity.cs:216 — нет ночного приглушения экрана | medium |
| F24 | MonitoringActivity.cs:497 — у Child нет локального индикатора захвата | medium |
| F25 | MonitoringActivity.cs:524 — IsRoleMismatch блокирует Start молча | medium |
| F26 | EdgeToEdgeInsets.cs:47 — insets только на Content, ActionBar не учтён | medium |
| F27 | activity_main.xml:67 — contentDescription карточки скрывает hint от TalkBack | medium |
| F28 | strings.xml:136/145 + AndroidForegroundSessionHost.cs:93,141,485 — стрелки/англицизмы | low |
| F29 | activity_update.xml:62 — live-region на каждый 1%, мёртвый contentDescription | low |
| F30 | activity_pairing.xml:189 + strings.xml:94 — дубль hint и техническая фраза | low |
| F31 | strings.xml:5 — onboarding не говорит «без аккаунта/облака/записи звука» | low |
| F32 | PairingActivity.cs:644 — подсказка Completed скрыта, мёртвая ветка | low |
| F33 | strings.xml:28 — дубль monitoring_status_initial/monitoring_state_initial | low |
| F34 | strings.xml:26 — нет быстрой проверки звука после старта | low |
| F35 | MonitoringForegroundService.cs:48 — строки сервиса захардкожены | low |
| F36 | device-test-results:52 — звонок/BT/маршрут NOT RUN | high |
| F37 | device-test-results:53 — 100 циклов/8h soak/battery/TalkBack NOT RUN | high |
| F38 | device-test-results:128 — 100-cycle reconnect FAIL (6 PASS затем деградация) | high |
| F39 | device-test-results:51 — батарея измерена 8 мин на USB | high |
| F40 | device-test-results:126 — media-only alarm и звук/DND не проверены | high |
| F41 | MediaSessionFactory.cs:66 — молчаливый выбор последнего trusted peer | medium |
| F42 | ConcentusAudioCodec.cs:19 — фиксированный 32 kbps без адаптации/телеметрии | low |
| F43 | README.md:183 — статус «не рабочая радионяня» устарел | low |

## 3. Принятые продуктовые и технические решения

- **D1 (F11, F12).** Установленная сессия мониторинга не завершается terminal Failed из-за
  сети/heartbeat/media: она публикует `Degraded`/`Reconnecting` и повторяет попытки бесконечно
  с backoff, ограниченным по задержке (cap 30 с), до явного `Stop`. Первичный старт по-прежнему
  даёт typed `Failed` без бесконечных попыток. `ReconnectPolicy.MaxAttempts` сохраняет смысл
  для стартовой семантики и расчёта задержки; для установленной сессии добавляется
  `GetReconnectDelay(int attempt)` без верхнего предела числа попыток.
- **D2 (F03).** Первый медиакадр на первичном запуске ждётся `MediaTimeout` (2 с); на
  reconnect-попытке — `ReconnectFirstFrameTimeout` (8 с). Оба отсчитываются от момента
  `PublishConnected()` соответствующей попытки.
- **D3 (F02).** Backoff переоткрытия аудиоустройства: 500 мс → 1 с → 2 с → 4 с → 5 с (cap),
  сбрасывается после успешного старта capture/playback. Реализуется чистым классом
  `AudioRecoveryBackoff` в Application.
- **D4 (F07, F08).** Attention включается по RMS-энергии окна последних `AttackFrames` кадров в
  dBFS; `LevelPercent` остаётся сглаженным peak-индикатором. Порог входа по умолчанию −30 dBFS,
  выхода −38 dBFS (гистерезис 8 дБ). `DefaultAttackFrames` меняется с 3 (60 мс) на 10 (200 мс),
  чтобы короткий стук/щелчок не приглушал плеер, а плач срабатывал за 0,2 с. Выход — только
  после `HoldFrames` (75 = 1.5 с) подряд кадров ниже `QuietThresholdDb`; промежуточный кадр
  (`>= QuietThresholdDb`) сбрасывает счётчик тихих кадров.
- **D5 (F41).** При нескольких trusted peer для одной роли мониторинг не выбирает молча:
  `TrustedPeerSelector` возвращает typed ошибку `media.multiple_trusted_peers`; UI просит
  оставить одно устройство в экране «Сопряжение» (кнопка «Забыть устройство» уже есть).
- **D6 (F18).** Alarm-канал получает `SetBypassDnd(true)` только при выданном
  `AccessNotificationPolicy` (манифест `ACCESS_NOTIFICATION_POLICY`), плюс Parent-экран
  показывает карточку/кнопку «Разрешить тревогу в тихом режиме» и открывает системные настройки
  доступа к DND. Для критической тревоги добавляется full-screen intent (`USE_FULL_SCREEN_INTENT`)
  с device-проверкой; при отказе доступа система деградирует до high-importance уведомления.
- **D7 (F23).** Ночной режим — отдельный чекбокс «Ночью приглушать экран» рядом с KeepScreenOn,
  сохраняется в `babymonitor_ui` (`dim_screen`), применяет `ScreenBrightness = 0.15f` и
  восстанавливает прежнюю яркость в `OnPause/OnDestroy`. Тест — device + guard-тест ресурсов.
- **D8 (F24).** Child получает локальный `AudioLevelPercent` (тот же детектор по захваченному PCM,
  только локальный снапшот, без передачи/записи звука) и показывает индикатор в UI.
- **D9 (F34).** После первого успешного старта мониторинга один раз показывается диалог
  «Проверьте звук» (сохраняется флаг `sound_check_shown` в `babymonitor_ui`).
- **D10 (F35).** Строки сервиса выносятся в `strings.xml`; `MonitoringForegroundService` получает
  их через `AndroidStringResources` (поиск по имени ресурса в пакете, fallback на константу),
  Architecture-тест проверяет, что все запрошенные имена есть в `strings.xml`.
- **D11 (F16).** `ReceivedAudioFrame` получает `LostFramesBefore` (0..8); transport вычисляет
  разрыв RTP-последовательности через `RtpSequenceTracker`; при потере предыдущего кадра
  координатор сначала вызывает FEC-декод (`IAudioCodec.Decode(..., decodeFec: true)`), затем
  обычный декод текущего. Битый/слишком длинный кадр пропускается (не рвёт сессию), счётчик
  `RecoveredFrames`/`DroppedFrames` добавляется в `MediaSessionTelemetry` (F42).
- **D13 (чувствительность, F07/F08/F10).** Пользователь регулирует чувствительность детектора
  Parent 5 пресетами (как у Owlet/Cubo/Angelcare): `Очень низкая` (порог входа −24 dBFS),
  `Низкая` (−27), `Средняя` (−30, по умолчанию), `Высокая` (−33), `Очень высокая` (−36); порог
  выхода всегда на 8 дБ ниже. Дополнительно переключатель «Подстраиваться под фоновый шум»
  (по умолчанию включён, как auto-sensitivity у Dormi): медленная EMA фонового RMS по кадрам
  вне attention с шагом 0.02, эффективный порог входа = `max(порог пресета, фон + 12 дБ)`,
  ограничение фона −60…−20 dBFS, сброс при новом старте сеанса; при активном attention фон не
  обучается. Настройки хранятся в `babymonitor_ui` (`audio_sensitivity`,
  `audio_auto_calibrate`) и применяются на лету без перезапуска сеанса (обновление опций
  детектора на следующем кадре). UI — секция «Чувствительность» на экране Parent с текущим
  уровнем/подписью пресета; эффект виден по индикатору уровня и ducking.
- **D14 (нейросетевой детектор плача — входит в этап по прямому требованию владельца
  2026-12-16).** **Оффлайн-модель на телефон:** модель и таблица меток лежат внутри APK
  (`Resources`/`Assets`), загружаются один раз из локального asset-потока; никаких загрузок
  модели, аккаунта, облака и обращений в интернет нет — классификатор работает в авиарежиме и
  без Wi‑Fi. On-device классификатор плача работает только локально, без облака/аккаунта и
  без записи звука: PCM обрабатывается в памяти и отбрасывается. Инференс — ONNX Runtime
  (`Microsoft.ML.OnnxRuntime`, MIT) в `Infrastructure`; модель — YAMNet (Apache-2.0) в ONNX,
  класс `Baby cry, infant cry` из встроенной таблицы меток; индекс класса берётся из карты
  меток, а не захардкожен. Вход модели — 0.975 с (15 600 сэмплов 16 кГц mono float32 в
  диапазоне −1…1), получается из 48 кГц PCM ресемплером с антиалиасинговым фильтром;
  анализ — скользящим окном каждые 200 мс в фоновой задаче, не в аудио-цикле 20 мс.
  Решение attention: `dspLoud && cryConfirmed`, где `cryConfirmed` — гистерезис
  вероятности (`enter/exit` по пресету чувствительности: VeryLow 0.75/0.55, Low 0.65/0.45,
  Normal 0.55/0.35, High 0.45/0.25, VeryHigh 0.35/0.20), подтверждение 2 инференсами подряд на
  входе; при недоступности модели/ошибке инференса — автоматический fallback на DSP-only
  (`dspLoud`), ошибка не роняет сессию и логируется типом. Тумблер «Распознавать плач (ИИ)»
  (по умолчанию включён) в настройках Parent. Модель и лицензия фиксируются в
  `THIRD-PARTY-NOTICES.md` и `docs/product/cry-model-card.md` (источник, SHA-256, метрики
  оценки на отложенном наборе: recall плача ≥ 0.85, ложные срабатывания на речи/ТВ/шуме ≤ 5%
  окон; если порог не достигнут — модель не поставляется включённой, DSP остаётся основным).
  Прямое указание владельца отменяет ограничение D12 на новые NuGet только для
  `Microsoft.ML.OnnxRuntime`; Android-раннеры тестов по-прежнему не добавляем.
- **D12 (F05, F15).** Новые Android-раннеры/эмулятор и NuGet-пакеты (кроме разрешённого
  D14 `Microsoft.ML.OnnxRuntime`) не добавляются: чистая
  логика Android-адаптеров выносится в тестируемые helper-классы в Application/Infrastructure
  (PlaybackFocusState, AudioRecoveryBackoff, DecodeThrottle, RtpSequenceTracker,
  TrustedPeerSelector, Rtp/telemetry-счётчики), Android-обвязка покрывается guard-тестами
  ресурсов/манифеста и device-чеклистом. В CI добавляется порог покрытия 60% по строкам
  (проверка через TextSummary ReportGenerator).

## 4. Вне scope

- Store-готовность и всё из раздел 3 старого аудита (магазин, листинг, Play-декларации,
  юридические документы, ассеты, closed testing, 16 KB/AAB, SIPSorcery legal review).
- Расширение MVP: видео, облако/аккаунты, запись, talk-back, несколько одновременных Child/Parent.
- Реальные device-прогоны выполняет владелец на телефонах; агент готовит чеклист, сборку и
  фиксирует результаты только после получения подтверждения.

## 5. Критерии приёмки

1. Все F01–F43 закрыты: код/тесты/guard/документация либо (для device-only F06, F10, F36–F40)
   зафиксированный результат владельца; ни одна находка не потеряна (таблица трассировки в плане).
2. `dotnet build BabyMonitor.slnx -c Release` — 0 warnings/0 errors; `dotnet test` — все зелёные,
   включая новые regression-тесты; `dotnet format --verify-no-changes`; `git diff --check`.
3. Политика ночной надёжности: установленная сессия переживает длительную потерю сети и серию
   реконнектов без terminal Failed до явного Stop; первый кадр на reconnect не срывает попытку
   за 2 с; во время звонка backoff не пересоздаёт аудиоустройства 2 раза в секунду.
4. Ducking: RMS-детектор с атакой 200 мс, гистерезисом и удержанием, 5 пресетов чувствительности
   и авто-калибровкой фона, on-device нейросетевой классификатор плача с fallback на DSP,
   `GAIN_TRANSIENT_MAY_DUCK`; тихий шум/короткий стук/речь/ТВ не duck-ит, плач duck-ит и
   возвращает громкость; звонок и внешний Loss не снимают фокусную паузу до Gain/окончания
   звонка; device-чеклист дополнен.
5. UI: тревога доступна в DND/тихом режиме (с явным разрешением), уведомление ведёт в сессию,
   главный экран показывает активную сессию, Back-guard в сопряжении, ночной режим, Child-индикатор,
   ActionBar insets, доступность/тексты исправлены; все строки в `strings.xml`.
6. Docs: CHANGELOG, DECISIONS, README, roadmap/vision (если затронуты), device-checklist,
   `D:\Harness\Work-1\family-product-audit-2026-12-16.md` и статус-файл находок обновлены.
