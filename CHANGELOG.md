# Changelog

Все заметные изменения проекта описываются в этом файле.
Формат основан на [Keep a Changelog](https://keepachangelog.com/ru/1.1.0/),
версионирование — [SemVer](https://semver.org/lang/ru/).

## [0.7.14] - 2027-01-02

### Added

- **Экран «Настройки»** (`SettingsActivity`, кнопка «Настройки» на главном экране, доступна
  обеим ролям): раздел «Настройка батареи» и выбор темы.
- **Настройка батареи:** пункты «Работа в фоне» (статус оптимизации батареи и переход в
  системные настройки), «Автозагрузка» и «Косвенный запуск» (переходы в OEM-экраны
  Huawei/Honor/Xiaomi/Samsung/OPPO/OnePlus/Realme/Vivo с fallback на сведения о приложении),
  кнопка повторного запуска мастера.
- **Мастер настройки батареи при первом запуске** (`BatterySetupActivity`, 3 шага: «Батарея»,
  «Автозагрузка», «Косвенный запуск»): открывается один раз после обучения, шаги можно
  пропустить, повторный запуск — из «Настроек».
- **Выбор темы** в «Настройках»: «Как в системе» (по умолчанию), «Светлая», «Тёмная»;
  применяется ко всем экранам без AppCompat.

### Changed

- **Карточка батареи перенесена** из «Режима родителя» (`MonitoringActivity`) в «Настройки» →
  «Настройка батареи»; «Не гасить экран» и остальные настройки мониторинга остались на месте.
- Новых разрешений манифеста и `<queries>` нет: системные/OEM-экраны только открываются,
  автозапуск мониторинга после перезагрузки не выполняется.

### Verification (2027-01-02)

- Build Release на ASCII-копии — 0 warnings/0 errors; `dotnet test BabyMonitor.slnx --no-build -c Release` —
  Domain 48/48, Architecture 333/333, Infrastructure 366/366, Application 909/909, всего
  **1656/1656**; `dotnet format --verify-no-changes --no-restore` — exit 0;
  `dotnet list ... package --vulnerable --include-transitive` — уязвимых пакетов нет.
- Device-проверки (OEM-экраны, мастер, смена темы на всех экранах) не выполнялись — ожидают
  владельца (чеклист §P); статус PASS не заявляется.
- Релиз v0.7.14 (versionCode 714) от 2027-01-02; тег v0.7.14.

## [0.7.13] - 2026-12-26

### Fixed

- **Обрыв связи Parent в фоне при включённом ИИ плаче:**
  - при закрытом ИИ-гейте передачи (ИИ активен, плач не подтверждён) Child отправляет Opus-кадры
    тишины (нулевой PCM) вместо полного молчания: захваченный звук микрофона по-прежнему не
    покидает Child, но Parent сохраняет активный медиапоток и аудиовыход (как при выключенном ИИ);
  - `CryState` Child отправляется через bounded-канал и отдельный pump вне 20-мс аудио-цикла:
    ошибка/таймаут отправки наблюдаются и не завершают попытку, очистка не подвешивается,
    поздняя ошибка «брошенной» отправки после отмены наблюдается;
  - `CryDetector` не пересчитывает неизменённое по содержимому окно (тишина/застывшие кадры) и
    сбрасывает кэш окна при выключении ИИ; повторы после ошибки через 5 с сохранены;
  - `MonitoringForegroundService` удерживает `PARTIAL_WAKE_LOCK` (`babymonitor:monitoring`) на
    время активной foreground-сессии и отпускает его при `StopSession`/`OnDestroy`/ошибке;
    в манифест добавлен `WAKE_LOCK` (normal permission), обновлены политика конфиденциальности,
    data-safety и ADR D20.
- Tests: Application — `Child_при_включённом_ИИ_без_подтверждённого_плача_отправляет_только_тишину_без_звука_микрофона`,
  `Child_при_подтверждённом_плаче_отправляет_кадры_и_переходит_на_тишину_после_истечения_hold`,
  `ChildCryStateResilienceTests` (ошибка/зависание/остановка/поздняя ошибка CryState),
  `CryDetectorTests` (неизменённое окно, новые кадры, повтор после ошибки, переоценка после
  повторного включения ИИ), `AndroidManifestTests` (WAKE_LOCK).

### Verification (2026-12-26)

- Build Release — 0 warnings/0 errors; тесты — Domain 48, Architecture 317, Infrastructure 366,
  Application 909, всего **1640/1640**; `dotnet format --verify-no-changes --no-restore` — exit 0;
  уязвимых пакетов нет; `git diff --check` чист; `MediaLoops.cs` 1167 строк (≤ 1200).
- Device-проверки (Parent + ИИ плача: свернуть/заблокировать на 10+ минут) не выполнялись —
  ожидают владельца (чеклист §O).
- Релиз v0.7.13 (versionCode 713) от 2026-12-26; тег v0.7.13.

## [0.7.12] - 2026-12-25

### Fixed

- **Ducking в паре Child+Parent (регрессия v0.7.11):** attention Parent снова определяется
  фактической громкостью декодированного PCM (`AudioLevelDetector.Process`), а не подтверждением
  ИИ/свежестью `CryState` Child: `CombineAttention` и зависимость attention от
  `CryDetector.IsCryConfirmed`/`_lastChildCryStateAt` удалены. При включённом ИИ плача громкий
  звук от радионяни (плач, речь, ТВ, шум) снова duck-ит другой плеер, в том числе в hold-окне
  `CryTransmitGate`; тихий PCM attention не включает. `CryDetector` Parent остаётся для
  диагностики `CryAiDiagnostics` и бейджа «Плач», гейт передачи по ИИ-плачу остаётся на Child.
  `PlaybackFocusState.UpdateCallState(false)` при завершении звонка сбрасывает `AttentionActive`
  (сохраняя `AttentionDesired`), поэтому после звонка focus запрашивается повторно. Для API 24–25
  удержание focus отслеживается отдельно (`_attentionFocusHeld`), поэтому `EndAttention` освобождает
  legacy-focus и после окончания звонка.
- **Живучесть Parent в фоне при включённом ИИ плаче:** ошибка/таймаут отправки `CryStateAck`
  больше не завершает сессию Parent (`PumpParentControlAsync` наблюдает исключение через
  `NotifyCleanupFailure` и продолжает pump). В транспорте `SipsorceryTransportOptions.ControlWriteTimeout`
  (по умолчанию 5 с) ограничивает одну control-запись; транзиентная ошибка/таймаут при живом
  соединении наблюдаются и пробрасываются вызывающему без `FailSession`/`Abort`; после таймаута
  `_sendLock` освобождается после завершения отменённой send-задачи при кооперативной отмене потока
  (если поток игнорирует `CancellationToken`, `Stop`/`DisposeAsync` могут ждать до `Abort`/heartbeat-таймаута);
  закрытый канал по-прежнему даёт `Failed`/`MediaFlowLost`.
  Отправка pong вынесена из цикла чтения в одну отслеживаемую фоновую задачу (`GetPumpTasks`),
  поэтому зависшая control-запись не блокирует обработку входящих pong/heartbeat. Протокол
  signaling v2, роли и pairing не менялись.
- Tests: новые/обновлённые регрессионные сценарии — Application: `Parent_громкий_PCM_...`,
  `Parent_тихий_PCM_...`, `Parent_устаревший_Child_CryState_не_снимает_attention_по_громкому_PCM`,
  `Окончание_звонка_сбрасывает_AttentionActive_но_сохраняет_желание_attention`,
  `После_окончания_звонка_EndAttention_всё_равно_просит_abandon_удержанного_focus`,
  `EndAttention_без_grant_и_после_Reset_не_просит_abandon`, 3 теста в
  `BackgroundResilienceTests` (ошибка/зависание `CryStateAck`, закрытый гейт); Infrastructure:
  `ControlWriteTimeout` default/custom/отказ, `I12`–`I22` в `SipsorcerySessionHardeningTests`.

### Verification (2026-12-25)

- Build Release — 0 warnings/0 errors; тесты — Domain 48, Application 900, Infrastructure 366,
  Architecture 317, всего **1631/1631**; `git diff --check` чист.
- Device-проверки ducking/hold и фоновой работы Parent (блокировка экрана/сворачивание,
  реальный плеер/звонок) не выполнялись — ожидают владельца (чеклист §N).
- Релиз v0.7.12 (versionCode 712) от 2026-12-25; тег v0.7.12.

## [0.7.11] - 2026-12-24

### Fixed

- **Фоновая устойчивость сессии (регрессия v0.7.9):** при блокировке экрана или сворачивании
  приложения (не закрытии) у Parent/Child больше не теряется связь и не срабатывает тревога на
  Parent на фоновых заминках:
  - таймаут/ошибка отправки `Settings` Parent → Child (2 с на попытку) больше не завершает
    попытку — периодический цикл повторяет отправку; число одновременно зависших отправок
    ограничено (`ParentSettingsSender`, cooldown 30 с), ошибки наблюдаются безопасно (без PII);
  - подавление media-watchdog на закрытом гейте ИИ плача Child больше не зависит от
    3-секундной свежести `CryState`: Parent подавляет по состоянию (`Active && !Confirmed`,
    живучесть — heartbeat 15 с/ParentLossAlarm), Child — окно 15 с; 3 с остались только для
    подтверждения attention;
  - ошибка записи heartbeat-ping не вызывает немедленный `FailSession`/`Abort`: потерю
    control-канала определяет heartbeat-таймаут (15 с, `HeartbeatMissed`);
  - отмена control-write (таймаут Settings) в транспорте трактуется как отмена без
    `FailSession`/`Abort` (даже если запись завершилась `IOException` после отмены токена).
- `MediaLoops.cs` разгружен вынесением отправки Settings в `ParentSettingsSender.cs`
  (лимит 1200 строк guard-теста соблюдён).

### Verification (2026-12-24)

- Build Release (ASCII-копия, как в CI) — 0 warnings/0 errors; тесты — Domain 48, Application 893,
  Infrastructure 352, Architecture 317, всего **1610/1610**; `dotnet format --verify-no-changes
  --no-restore` — exit 0; уязвимых пакетов нет; `git diff --check` чист.
- Device-проверки фоновой работы (блокировка экрана/сворачивание, Doze, 8h soak) не выполнялись —
  ожидают владельца (чеклист §M).

## [0.7.10] - 2026-12-24

### Fixed

- **Сборка release APK/AAB:** native-ассеты `Microsoft.ML.OnnxRuntime` для host-RID
  (linux-x64 и др., 4 KB ELF) исключены из Android-приложения через `ExcludeAssets="native"`;
  в APK/AAB попадает только Android AAR (OnnxRuntime arm64-v8a/x86_64, 16 KB-выравнивание),
  поэтому release-проверка `zipalign -P 16` и 16 KB ELF проходит на Linux-раннере
  (`v0.7.9` не опубликован: release упал на этой проверке).
- **Аудит 2026-12-24 по золотому стандарту коммерческой продуктовой инженерии** (отчёт
  `docs/operations/audit-2026-12-24-gold-standard-commercial.md`):
  - Child: закрытый гейт передачи по плачу больше не роняет `media flow` в watchdog через
    `MediaTimeout` (ожидаемая пауза подавляет media stall при живом захвате);
  - `MonitoringMediaCoordinator`: терминальные/Stopping-снимки доставляются последовательно
    и вне `_terminalPublicationGate` (блокирующийся подписчик не вешает Stop/Dispose);
    изоляция исключений подписчиков; `SetupFailure` установленной сессии публикует
    Degraded/Reconnecting и синхронизирует доменное состояние; таймаут setup ограничивает
    `StartAsync` capture/playback; ошибка периодической отправки Settings не теряется;
    `StartAsync` после терминального снимка возвращает `invalid_state`; Stop во время Starting
    доводит доменную сессию до терминальной; `ParentLossAlarm.Reset` синхронизирован;
    `CombineAttention` учитывает свежесть `CryState` Child; ветка паузы Child обновляет
    гейт/статус/`CryState`; ack-каналы bounded; `SettingsAck` отправляется только после
    применения настроек; устранена гонка `ChildRuntimeSettings` (потеря SettingsAck без
    нового кадра); `Bye` от peer маппится в `SessionClosed`/`PeerClosed`.
  - Транспорт/TLS: `FailSession` закрывает signaling-сокет и отменяет control-отправки
    (heartbeat-таймаут не блокируется `_sendLock`); `DisposeAsync`/`CloseCoreAsync` доводят
    освобождение в `finally`; кадр signaling пишется одним буфером, ошибка протокола закрывает
    соединение; исключения подписчиков control-событий изолированы; `setLocalDescription`
    ограничен токеном; сервер сигналинга принимает handshake параллельно с per-source
    лимитом pending и cooldown после неудачного handshake (защита от DoS одного rogue-пира),
    `BindAddress` конфигурируем;
    redirect-проверки обновлений выполняются вручную с `AllowAutoRedirect=false`; кэш
    устаревших APK чистится по TTL и при старте; `OnnxCryClassifier` не ловит OOM и валидирует
    размерность входа.
  - Platform.Android: терминальная тревога Parent остаётся со звуком до «Понял»; alarm
    intent ведёт в `MonitoringActivity` активной роли; NSD-ошибки завершают очереди и
    обрабатывают `DropOldest`; endpoint из NSD валидируется как локальный и на порт signaling;
    LAN-проверка видит все сети (Wi-Fi без интернета при активном cellular), ошибка
    регистрации callback отличается от отсутствия LAN и повторяется; гонка
    `OnServiceAttached`/`Dispose` устранена, `_bindCompletion` завершается ошибкой.
  - Pairing/диагностика: `Dispose` сессий/моделей не даёт `ObjectDisposedException` и не
    утечает эфемерный ключ/транскрипты; `DiagnosticsReportBuilder` содержит privacy-safe
    окружение и время; экран/отчёт диагностики показывает «н/д» до первого `CryState` от Child;
    для несовместимой версии протокола добавлен совет обновить оба устройства.
  - UI/UX: игнорируется снимок чужой роли; бейдж «Тихо» только при `MediaFlowing`; обновление
    баннера активной сессии по `SnapshotChanged`; жизненный цикл диалога обновления;
    подсказка звука по `MediaFlowing`; поворот `UpdateActivity` не теряет загрузку; установка
    заблокирована (fail-closed) при активном мониторинге/неизвестном статусе и дополнительно
    перепроверяет активный мониторинг непосредственно перед установкой после загрузки (ADR-0008);
    показ размера и release notes, подтверждение загрузки по мобильной сети; передача найденного обновления
    без повторной проверки и persisted 24h throttle; обучение отмечается после показа,
    сохраняет шаг и поддерживает пропуск; preflight проверяет trusted peer и LAN до запроса
    разрешений; кликабельная ссылка релиза и исправленный ShareSheet; мелкие исправления
    доступности/ресурсов (ripple-маска, contentDescription, dp, удалённые мёртвые строки).
  - Документация/CI: Data Safety и privacy-политика синхронизированы с manifest (+ guard);
    release workflow проверяет `zipalign -c -P 16`/ELF 16 KB (fail-closed)/`bundletool
    validate`/`dump manifest`, tag==props и ancestry на main, формирует notes из CHANGELOG,
    идемпотентен, coverage gate 60 % в release verify; добавлены `SECURITY.md`,
    `CONTRIBUTING.md`, актуализированы threat model, runbooks (rollback/hotfix/incident/
    post-release smoke), `THIRD-PARTY-NOTICES.md`, README/vision/roadmap/exit report.
- Tests: стабилизирован `TlsSignalingServerAcceptTests` — тестовый `HandshakeTimeout` увеличен
  с 500 мс до 2 с, чтобы TLS-handshake не флейкал `signaling_timeout` на нагруженных CI-раннерах.
- Tests: устранены флейки тестов координатора (управляемое время/сигналы вместо фиксированных
  циклов `PumpAsync`), добавлены TDD-тесты на гонки и отказы.

### Known / owner-gated

- Полный device-прогон новых исправлений (гейт плача Child, доставка настроек, тревога/DND,
  звонки/ducking, Bluetooth, 8h soak, 100 reconnect-циклов, battery, TalkBack) не выполнялся —
  ожидает владельца по чеклисту §F–§L.
- Решения владельца: `RECORD_AUDIO` в едином APK против конституции и `uses-feature microphone`;
  Store-флейвор/Play App Signing; публичные URL политики/условий/контакты; «No data collected»
  vs запросы к GitHub (IP/UA); ABI/R8/размер APK; lock-файлы NuGet (нужна перегенерация под CI
  SDK 10.0.400); лицензии NuGet-компонентов в APK; защита main/release environment; U19
  (пользовательские тексты ошибок в Application/Updates → ресурсы App).
- CI workflow с новыми проверками синтаксически проверен локально, но реальный прогон на
  GitHub Actions (SDK 10.0.400, Android SDK, bundletool, `gh release`) не выполнялся.

## [0.7.8] - 2026-12-23

### Added

- **Окно «О программе»:** новый экран `AboutActivity` — версия приложения, краткое описание,
  кнопка «Обновления» (перенесена с главного экрана) и кнопка «Поделиться ссылкой на последний
  релиз» (`Intent.ActionSend` + системный ShareSheet со ссылкой
  `https://github.com/Dzirt089/baby-monitor/releases/latest`); при отсутствии приложения для
  шаринга ссылка копируется в буфер обмена. На главном экране кнопка «Обновления» заменена на
  «О программе».
- **Индикация Child:** строка состояния на экране Child — «ИИ плача: … · Настройки: … ·
  Передача: по плачу/открыта» (строки из `strings.xml`, live-region, светлая/ночная тема).
- **Гейт передачи по плачу (Child):** `CryTransmitGate` — при включённом ИИ плача звук
  кодируется и отправляется только при подтверждённом плаче/капризах и удерживается 10 с после
  последнего подтверждения; при выключенном ИИ или недоступном классификаторе передача всегда
  открыта (безопасный fallback). Микрофон продолжает слушать для детектора.

### Changed

- **Доставка настроек Parent → Child:** `Settings` повторяются отдельным циклом по `TimeProvider`
  каждые 1 с независимо от аудиокадров (до `SettingsAck`), а не по факту декодирования кадра;
  Child подписывается на `SettingsReceived` до старта media-цикла; настройки применяются в
  начале каждой итерации цикла, включая ветку паузы/тишины.
- **Шумовой подавитель Child:** вместо жёсткого гейта ×0.2 — адаптивный подавитель с мягким
  коленом (soft-knee, MinGain 0.03), плавными attack/release и порогом `min(фон + 6 дБ, −30 dBFS)`.
- `ChildAppliedSettings` в снимке публикуется после фактического применения настроек в цикле.

### Fixed

- Ошибка отправки `SettingsAck` на Child больше не завершает сессию (безопасный лог, повтор
  `Settings` от Parent).
- Детектор плача Child получает сырой PCM до усиления/шумоподавления.
- Parent не считает медиапоток потерянным, пока ИИ плача Child активен, плач не подтверждён и
  `CryState` свежий (≤3 с); при пропаже `CryState` — обычная логика тревоги.
- Гонка завершения Parent-попытки: `mediaCts` не освобождается до остановки цикла Settings
  (без `ObjectDisposedException`).
- `MediaSessionSnapshot`: новые Child-only поля `ChildCryStatus`, `ChildAppliedSettings`,
  `ChildTransmitGateOpen` (для Parent запрещены).

### Verification (2026-12-23)

- Build Release (ASCII-копия, как в CI) — 0 warnings/0 errors; тесты — Domain 48, Application 778,
  Infrastructure 322, Architecture 261, всего **1409/1409**; `dotnet format --verify-no-changes
  --no-restore` — exit 0; уязвимых пакетов нет; `git diff --check` чист.
- Device-проверки доставки настроек/гейта/шумоподавителя/индикации Child и окна «О программе»
  (ShareSheet, буфер обмена, TalkBack) не выполнялись — ожидают владельца (чеклист §J–§L).

## [0.7.7] - 2026-12-22

### Added

- **Доставка настроек Parent → Child (signaling v2):** Parent передаёт на Child чувствительность
  (усиление PCM по 5 пресетам), «подстраиваться под фоновый шум» (адаптивный шумовой гейт) и
  тумблер «Распознавать плач (ИИ)»; Child применяет настройки на лету до Opus-кодирования.
  Обмен подтверждается в обе стороны: `Settings` → `SettingsAck`, `CryState` → `CryStateAck`;
  без подтверждения Parent повторяет `Settings` (интервал 1 с), Child периодически повторяет
  `CryState`.
- **ИИ плача на Child:** оффлайн-классификатор YAMNet INT8 создаётся и на детском устройстве;
  подтверждение плача Child учитывается в attention Parent вместе с Parent-классификатором.
- **Индикация состояния Parent:** бейдж «Тихо» / «Громкий звук» / «Плач» (Calm Night,
  светлая и ночная темы, live-region для TalkBack).
- **Диагностика доставки:** экран и отчёт «Диагностика» показывают подтверждённые Child-ом
  настройки и состояние ИИ плача Child.

### Breaking

- Signaling protocol v2 несовместим с v1: `CurrentVersion = 2`, новые кадры `Settings=9`,
  `SettingsAck=10`, `CryState=11`, `CryStateAck=12`; старые APK отклоняются на handshake
  (`UnsupportedVersion`). Обновляйте Child и Parent одновременно.

### Changed

- **Протокол signaling v2:** новые кадры `Settings=9`, `SettingsAck=10`, `CryState=11`,
  `CryStateAck=12` (payload 3/2 байта, строгая валидация); `CurrentVersion = 2`, старые APK
  отклоняются на handshake (`UnsupportedVersion`).
- **Авто-калибровка фона Parent:** эффективный порог `max(пресет, фон + 12 дБ + смещение пресета)`,
  фон обучается и при уровне выше порога пресета — пресеты чувствительности остаются различимыми
  при любом фоне, слайдер снова влияет на порог.
- `AudioDetectionSettingsStore`: поля настроек volatile (видимость между потоками UI и аудио).

### Fixed

- Настройки Parent «чувствительность», «подстраиваться под фоновый шум», «распознавать плач (ИИ)»
  больше не работают «в пустоту»: доставляются на Child и применяются к звуку; на Parent видны
  в индикации состояния и диагностике.

### Verification (2026-12-22)

- Build Release (ASCII-копия, как в CI) — 0 warnings/0 errors; тесты — Domain 48, Application 733,
  Infrastructure 322, Architecture 247, всего **1350/1350**; `dotnet format --verify-no-changes
  --no-restore` на копии без `global.json` — exit 0; уязвимых пакетов нет; `git diff --check` чист.
- Device-проверки доставки настроек, усиления/гейта и ИИ на реальных устройствах не выполнялись —
  ожидают владельца (чеклист §F–§I).

## [0.7.6] - 2026-12-22

### Added

- **Обучение и справка:** новый экран обучения из 4 коротких шагов открывается один раз при первом
  запуске (флаг `tutorial_seen` в `babymonitor_ui`) и повторно по кнопке «Обучение» или знаку
  вопроса `?`; длинные пояснения убраны с главного экрана.
- **Дизайн «Тихая ночь» (Calm Night):** тёплая светлая палитра и сине-графитовая ночная тема,
  крупная типографика Manrope (API 26+, системный fallback для API 24–25), радиусы 20–24 dp,
  карточки и кнопки с обновлёнными контрастными токенами.
- **Экраны:** крупные карточки ролей с иконками, stepper сопряжения с прогрессом, hero-карточка
  статуса мониторинга и кнопка «Понял», кольцо уровня звука Child, карточный список доверенных
  устройств и аккуратный прогресс обновлений.

### Changed

- **Обновления по мобильной сети:** проверка и скачивание обновлений больше не требуют Wi-Fi/LAN;
  работают по Wi-Fi, Ethernet или мобильной сети, а при отсутствии интернета ошибка приходит из
  HTTP-слоя (`updates.network`). Строки экрана «Обновления» обновлены.
- Главный экран больше не показывает постоянную «стену текста»: подсказки и описание сценария
  перенесены в обучение; кнопки «?» и «Обучение» открывают его в любой момент.

### Verification (2026-12-22)

- Build Release — 0 warnings/0 errors; тесты — Domain 48, Architecture 239, Infrastructure 266,
  Application 645, всего **1198/1198**; `dotnet format --verify-no-changes --no-restore` на
  временной копии без `global.json` — exit 0; уязвимых пакетов нет; `git diff --check` чист.
- Figma MCP: `plugin not connected`; работа выполнена без Figma. Проверка на устройстве/эмуляторе
  не выполнялась.

## [0.7.5] - 2026-12-22

### Fixed

- **Release workflow: проверка подписи APK:** разбор вывода `apksigner verify --print-certs`
  теперь поддерживает и старый формат (`Signer #1 certificate ...`), и новый формат
  build-tools 37 (`V3.0 Signer: certificate ...`); добавлен architecture guard-тест на оба
  формата. Выпуск v0.7.4 остановился на этом шаге до публикации (GitHub Release не создан);
  тег `v0.7.4` оставлен без изменений, исправление выпущено как `v0.7.5`.

### Verification (2026-12-22)

- Build Release — 0 warnings/0 errors; тесты — Domain 48, Architecture 235, Infrastructure 266,
  Application 645, всего **1194/1194**; уязвимых пакетов нет; `git diff --check` чист;
  `dotnet format --verify-no-changes --no-restore` на временной копии без `global.json` — exit 0.
- Парсинг `apksigner` build-tools 36 и 37 и проверки AAB (`jarsigner`/`keytool`) проверены
  локально на подписанном APK v0.7.3 и artifact `store-aab` v0.7.3.

## [0.7.4] - 2026-12-22

### Fixed

- **Аудит v0.7.3 (2026-12-22), доказанные дефекты:** исправлены навигация из постоянного
  уведомления (action + intent-filter вместо несуществующего CLR-имени Activity), сохранение
  standalone-тревоги Parent при bind-only экземпляре сервиса, отложенное освобождение
  native-ресурсов аудио при таймауте read/write loop, отзыв доверенного устройства с остановкой
  активной сессии, гонки публикации terminal/Stopping/live-снимков, потеря reconnect-таймаутов
  после восстановления сети, сброс кри-диагностики/уровня звука в terminal `Failed`,
  reorder в `RtpSequenceTracker`, гонка ICE gathering, дедупликация `PublishReconnecting`,
  общая отмена `StartAsync`, гонки audio focus и ducking, DND-bypass/fallback настроек,
  устаревший media-callback после Stop, тема API 24–26, пустая Parent-карточка, сохранение
  сценария сопряжения при повороте, сохранение APK при `UnknownSourcesRequired`, persisted-статус
  установки, гонка `UpdateViewModel`, pinning сертификата и проверки метаданных AAB/APK в release
  workflow, валидация манифеста обновлений, локализация пользовательских строк Platform.Android,
  guard-тесты строк/манифеста/форматирования/пакетов/Store-readiness, тестовая гигиена и
  синхронизация документации.
- **Исправлен подсчёт тестов в записи v0.7.0:** Domain 48, Architecture 142, Infrastructure 244,
  Application 584 — всего 1018/1018 (ранее ошибочно указано 1019/1019).
- **Замечания независимого ревью 2026-12-22 закрыты:** гонки координатора/аудио/UI, отложенная
  очистка аудио без блокировки Stop/Dispose, DND-канал с версионированным id, явный ActionStop
  снимает standalone alarm, GoAsync/фон в receiver, переиспользование сохранённого APK, строгие
  guard-тесты и сканеры строк, locking/async-документация.
- **Находки финального независимого аудита 2026-12-22 (цикл 2) закрыты:** `PublishReconnecting`
  не теряет переход/сброс при занятом gate, `PublishTransition` сверяет актуальность снимка перед
  доставкой, общий static lock для SharedPreferences статуса установки и очистка только после
  принятой доставки, отложенная аудио-очистка сохраняется и ограниченно дожидается в `DisposeAsync`,
  QR-рендер PairingActivity без мёртвого поля и с повторной попыткой после ошибки, `TASK.md`
  нормализован в LF и уточнены ссылки/комментарии документации.

### Verification (2026-12-22)

- Build Release — 0 warnings/0 errors; тесты — Domain 48, Architecture 234, Infrastructure 266,
  Application 645, всего **1193/1193**; `git diff --check` — без ошибок и без CRLF-warning
  (включая `TASK.md`).
- `dotnet format --verify-no-changes --no-restore` локально недоступен из-за pinned SDK 10.0.400
  (установлен 11.0.101); на временной копии без `global.json` (SDK 11.0.101) — exit 0;
  ограничение зафиксировано в `docs/operations/audit-2026-12-22-unproven-and-decisions.md`.

## [0.7.3] - 2026-12-20

### Fixed

- **Падение приложения при «Скачать и установить» на экране «Обновления»**: `UpdateActivity`
  вызывал `GetString(update_progress_percent_format, downloadPercent)` — Android-перегрузку с
  Java-`String.format`, которая падала с `UnknownFormatConversionException: Conversion = 'End of
  String'` на .NET-строке «Загрузка обновления: {0}%» при первом кадре прогресса (а также в
  озвучке TalkBack). Теперь форматирование через `string.Format(..., GetString(id),
  downloadPercent)`; добавлен architecture-guard-тест `AndroidFormatStringUsageTests`.

## [0.7.2] - 2026-12-20

### Added

- **Диагностика ИИ плача Parent**: в снимок media-сеанса и экран/отчёт «Диагностика» добавлены
  состояние гейта ИИ плача (`активен` / `окно не набрано` / `недоступен (DSP-fallback)` /
  `выключен`), вероятность класса «плач» последнего инференса и подтверждение плача политикой —
  без аудиоданных и персональных данных; позволяет отличить DSP-fallback от ложного
  подтверждения на устройстве.

### Fixed

- **Уровень звука Parent при обрыве связи**: при переходе сессии в `Reconnecting` снимок
  сбрасывает `AudioLevelPercent` в 0 — индикатор «Уровень звука» больше не показывает
  последнее значение при потере связи (device-прогон 2026-12-20, Huawei BTK-W09 + CTR-LX1,
  v0.7.1).

## [0.7.1] - 2026-12-18

### Fixed

- **Release workflow (store AAB)**: шаг `Publish signed store AAB` выбирает только
  `artifacts/store-aab/*-Signed.aab`: `dotnet publish -p:AndroidPackageFormat=aab` выпускает
  ещё неподписанный `.aab` и APK, из-за чего прежний `ls artifacts/store-aab/*.aab` ломал
  `test -s` и ронял релиз v0.7.0; `Upload store AAB` теперь загружает только подписанный AAB и
  checksum. Проверка подписи использует `jarsigner -verify` без `-strict` (self-signed
  Android-сертификат даёт exit 4 под `-strict`); debug-сертификат по-прежнему отклоняется.
## [0.7.0] - 2026-12-17

### Added

- **«Семейный продукт — золотой стандарт» (2026-12-17, аудит `family-product-audit-2026-12-16.md`, задачи 1–23)**:
  - **Надёжность ночного сеанса (D1/D2/D3):** установленная сессия мониторинга не уходит в terminal
    Failed при длительной потере Wi‑Fi/heartbeat/media — публикует `Degraded`/`Reconnecting` и
    повторяет попытки бесконечно с backoff до 30 с до явного Stop (`ReconnectPolicy.GetReconnectDelay`
    без верхнего предела попыток; первичный старт сохраняет fast-fail и `MaxAttempts`);
    grace-таймаут первого кадра на reconnect — 8 с от `PublishConnected` вместо 2 с; backoff
    переоткрытия аудиоустройства во время звонка 500 мс → 1 → 2 → 4 → 5 с (`AudioRecoveryBackoff`);
    per-instance jitter seed (`ReconnectPolicy(jitterSeed)`); 100-цикловый reconnect stress-тест.
  - **Детектор громкости/плача (D4, D13):** RMS-окно последних 200 мс (10 кадров) вместо peak-only;
    промежуточный кадр сбрасывает счётчик выхода; гистерезис −30/−38 dBFS, удержание 1.5 с;
    5 пресетов чувствительности `Очень низкая…Очень высокая` (−24…−36 dBFS) и авто-калибровка фона
    (EMA, порог `max(пресет, фон+12 дБ)`), применение на лету.
  - **Оффлайн-нейродетектор плача (D14):** YAMNet INT8 в ONNX вшит в APK
    (`assets/cry_yamnet_int8.onnx`, `cry_labels.txt`), инференс через `Microsoft.ML.OnnxRuntime`
    1.22.1 (MIT, единственный разрешённый владельцем новый пакет), ресемплер 48→16 кГц,
    `CryAttentionPolicy` с порогами по пресету, анализ раз в 200 мс в фоновой задаче, DSP-fallback
    при недоступной модели/ошибке inference, тумблер «Распознавать плач (ИИ)»; модель, SHA-256,
    лицензия и ограничения — `docs/product/cry-model-card.md`, `THIRD-PARTY-NOTICES.md`.
  - **Opus-кодек (F16/F42):** валидация длины кадра, пропуск битого кадра без `SessionLost`,
    FEC-декод по разрыву RTP (`RtpSequenceTracker`, `ReceivedAudioFrame.LostFramesBefore`),
    счётчики `DroppedFrames`/`RecoveredFrames` в `MediaSessionTelemetry`, пресет
    `OpusCodecOptions.Constrained` (16 kbps, in-band FEC) — активным остаётся `Default` до
    device-замеров.
  - **Тревога и DND (D6):** `ACCESS_NOTIFICATION_POLICY` и `USE_FULL_SCREEN_INTENT`; alarm-канал
    получает `SetBypassDnd(true)` только при выданном доступе; full-screen intent на API 34+
    только при `CanUseFullScreenIntent()`, иначе high-importance fallback; карточки Parent
    «Тревога в тихом режиме» и «Тревога на заблокированном экране» со статусом и кнопкой в
    системные настройки (`AndroidNotificationPolicyAccess`).
  - **Возврат в активную сессию (F19/F20/F25):** contentIntent постоянного уведомления ведёт в
    `MonitoringActivity` с ролью (`MonitoringIntentKeys.Role`); главный экран показывает баннер
    «Мониторинг идёт · Открыть» (`MainScreenModel`); при активной сессии другой роли Start
    заблокирован с понятным пояснением.
  - **Pairing (F21/F22/F32):** системный/predictive Back guard `IsBusy()` → `CancelPairingAndFinish`;
    шаги «Шаг 1 из 2»/«Шаг 2 из 2» по `PairingStepMapper`; убрана мёртвая ветка подсказки Completed.
  - **Ночной режим, Child-индикатор, проверка звука (D7/D8/D9):** чекбокс «Ночью приглушать экран»
    (`dim_screen`, `ScreenBrightness = 0.15f`, восстановление в `OnPause`/`OnDestroy`); локальный
    индикатор уровня Child по захваченному PCM (только локально, без передачи); одноразовый диалог
    «Проверьте звук» после первого успешного старта (`sound_check_shown`).
  - **UI/доступность (F26–F31/F33):** insets применяются к `DecorView` (ActionBar не заезжает под
    status bar/вырез); карточки ролей читаются TalkBack с заголовком и пояснением; убраны стрелки
    `↑↓` и англицизмы из диагностики, дубль hint поля вставки, дубль `monitoring_status_initial`;
    onboarding сообщает «без аккаунта и облака, звук не записывается»; прогресс обновления
    озвучивается на вехах 25/50/75/100 %; строки `MonitoringForegroundService` и
    `AndroidForegroundSessionHost` вынесены в `strings.xml` через `AndroidStringResources` с
    guard-тестом (`ForegroundStringKeys`).
  - **Тестируемость и инженерия (F05/F13/F15):** `DecodeThrottle` вынесен в Application;
    координатор разбит на partial-части и `MediaSessionWatchdog`/`MediaSessionTelemetryState`;
    guard-тесты ресурсов/манифеста/исходников; порог покрытия 60 % по строкам в CI
    (ReportGenerator TextSummary); без Android-раннеров (D12).
  - **Несколько доверенных устройств (D5/F41):** `TrustedPeerSelector` возвращает typed ошибку
    `media.multiple_trusted_peers` вместо молчаливого выбора последнего peer; строка-подсказка в
    `strings.xml`.
  - **Конфигурируемый audio source захвата (F09):** `AudioCaptureProfile { VoiceCommunication,
    Microphone }` в `AudioCaptureOptions`; профиль по умолчанию не изменён до device-замеров.
- **Семейный продукт (2026-12-16)**: доведение радионяни для семьи перед Store-этапом.
  - Monitoring (Parent): кнопка «Понял» на экране для активной неподтверждённой тревоги
    (команда идёт через `IForegroundSessionHost` в сервис и работает без шторки уведомлений);
    диалог подтверждения «Остановить»; assertive live-region для тревоги; статус фактической
    оптимизации батареи (`PowerManager.IsIgnoringBatteryOptimizations`) с перепроверкой в OnResume;
    опция «Не гасить экран» (KeepScreenOn) с сохранением в `SharedPreferences`.
  - Pairing: пошаговые подсказки по `PairingFlowState` и индикатор «Шаг N из 3»; live-region
    статуса/ошибки; корректный hint поля вставки QR (маскирование сохранено); scrim подсказки камеры.
  - Diagnostics/Updates: человекочитаемая ошибка в UI вместо сырого кода (код остаётся в копируемом
    отчёте); русские подписи вместо `Foreground/Media/reconnect/uptime/Peer`; live-region статусов
    и ошибок; числовой процент загрузки обновления.
  - UI/темы: явная обработка WindowInsets (systemBars/displayCutout/IME) на API 30+ и
    forced edge-to-edge Android 15+; `windowLightNavigationBar` для светлой/тёмной темы API 27+;
    `roundIcon` в манифесте.
  - Надёжность: NSD Stop/Dispose — bounded-ожидание и корректный отказ от параллельного
    освобождения ресурсов, переиспользуемый executor resolve на API 34+; QR-сканер декодирует
    не чаще ~10 Гц; при `AudioRecord.Read==0` пауза и bounded typed fault; адаптивный backoff
    `AudioTrack` при `written==0`; откат частичной регистрации NetworkCallback; guard `_disposed`
    в foreground host; cleanup observer для `MonitoringMediaSession`; удаление скачанного APK
    обновления на всех путях ошибки/отмены; строки `MediaSessionFactory`/`UpdateViewModel` в
    `strings.xml`; русские строки media-ошибок в ресурсах.
  - Ревью-доработки (2026-12-16): ack тревоги через привязанный сервис (`EnsureBoundAsync` +
    binder) вместо `StartService`, binder-ack не вызывает `StopSelf` на привязанном сервисе без
    foreground-сессии; локальный ack-снимок в `MonitoringScreenModel` с guard от перезаписи
    нового/терминального снимка; освобождение `NsdServiceInfo`, включая остатки очереди при
    остановке; `LastError` сохраняется после Stopped; флаги Connectivity под `_gate`;
    `EdgeToEdgeInsets` отключает системный `AdjustResize` на API 30+ (один IME-отступ);
    Stop-диалог без необработанных `async void`; нейтральный статус батареи при пустом
    `PackageName`; обязательный `installNotCompletedMessage`; освобождение частично созданных
    ресурсов в `MediaSessionFactory`.
- **Point-and-safety Phase 0**: понятный первый запуск, человеческие сообщения об ошибках,
  экспорт диагностики для поддержки и энергосбережение.
  - Карточка онбординга на главном экране: объяснение сценария «два телефона / одна Wi‑Fi»,
    ролей Child/Parent и что делать при первом запуске.
  - `UserErrorFormatter`: технические коды ошибок скрыты из основного UI и остаются только
    в диагностике; строки-сообщения очищены от кодов.
  - Удалён тупик «продолжить без сопряжения»; отмена сопряжения работает корректно.
  - Карточка энергосбережения с fallback-текстом и кнопка перехода в системные настройки
    при `permission denied`.
  - Экспорт диагностики (`DiagnosticsReportBuilder`, кнопка «Скопировать диагностику»):
    роль, состояние foreground-сессии, Media, последняя безопасная ошибка, Health, телеметрия,
    доверенные устройства и версия приложения — без аудио, секретов и PII.
  - Тревога Parent: ongoing high-importance уведомление, действие «Понял» (Acknowledge),
    повторяющийся alarm-Ringtone (API 28+ looping, API 24–27 повтор через Handler) и
    live region для TalkBack.
  - Кнопка «Открыть настройки» при отказе в разрешении, включая `AudioErrorCodes.CapturePermissionDenied`.
- **Gold-standard Phase 1 (тема, редизайн и индикатор звука)**: платформенная тема `Theme.BabyMonitor`
  со светлой и тёмной палитрой (`values/`, `values-night/`), токены, стили кнопок
  Primary/Secondary/Text с disabled-состояниями, карточки, поля ввода и drawable индикатора
  уровня без `Xamarin.Google.Android.Material`.
  - Редизайн пяти экранов: кликабельные карточки ролей Child/Parent с акцентными контейнерами,
    карточки Pairing/Diagnostics/Updates, моноширинный код подтверждения, стилизованные кнопки
    и поле ввода, ActionBar up на внутренних экранах и удаление нижних кнопок «Назад»
    у Monitoring/Diagnostics/Updates.
  - Русские подписи состояний media на Monitoring и Diagnostics вместо сырых имён enum.
  - Живой индикатор уровня звука ребёнка на экране Monitoring для Parent: сглаженный
    `AudioLevelDetector.LevelPercent` (0..100, шкала −60..0 dBFS, быстрая атака/медленный спад),
    `MediaSessionSnapshot.AudioLevelPercent`; для Child секция скрыта. Attention-пороги не менялись.
- **Gold-standard Phase 3 (подготовка к публикации в сторе)**: юридические документы,
  store-досье и AAB-сборка в release workflow без публикации и без секретов.
  - Политика конфиденциальности и условия/дисклеймер (`docs/legal/privacy-policy-ru.md`,
    `docs/legal/terms-and-disclaimer-ru.md`), store-досье (`docs/store/`): листинг, Data Safety,
    чек-лист ассетов; runbook подготовки к стору (`docs/operations/store-release-runbook.md`)
    и exit report 008 (`docs/operations/008-exit-report.md`) — черновики с owner-gated пунктами.
  - `release.yml`: dry-run AAB (`workflow_dispatch`, artifact `release-dry-run-aab`) и
    signed store AAB (Environment `release`, `jarsigner -verify`, `unzip` manifest,
    `app-release.aab.sha256`, artifact `store-aab`); AAB не добавляется в GitHub Release,
    APK/update-manifest не изменены.
  - Guard-тесты `StoreReadinessTests` (6) на обязательные документы, маркеры privacy/Data Safety,
    ссылки README и честный owner-gated статус 008; 008 tasks/spec закрыты только по факту,
    T010/T011 и AC-006/AC-009 остаются открытыми.
  - README, `docs/operations/release-runbook.md` и `THIRD-PARTY-NOTICES.md` (сверка версий,
    пометка SIPSorcery Additional Use Restriction) актуализированы.

### Changed

- **Gold-standard Phase 2 (инженерный стандарт мобильного проекта)**: правила кода
  закреплены в `MOBILE.md`; `AGENTS.md` ссылается на него, `backend.md` помечен как
  неприменимый шаблон микросервиса.
  - Включены `EnableNETAnalyzers` и `EnforceCodeStyleInBuild`; в CI и release добавлен
    gate `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore`.
  - `MonitoringActivity` логирует ошибки инициализации/команд без PII; `InitializeAsync`
    в Pairing/Diagnostics переведён с `async void` на `async Task`; в MainActivity убран
    лишний `Task.Run`; удалены мёртвые строки уведомлений; `QuietThresholdDb` позже возвращён
    для гистерезиса (см. Fixed 2026-12-16).
  - Тесты переведены с reflection на публичные API; добавлены `AudioLevelOptionsTests`,
    проверки `DiagnosticsReportBuilder`/`UserErrorFormatter`, регрессии `AudioLevelPercent`,
    manifest guards и `MobileArchitectureGuardsTests` (включая запрет `async void` в
    библиотечных проектах и полноту таблицы состояний).

### Changed

- **«Семейный продукт — золотой стандарт» (2026-12-17):** `AndroidAudioPlaybackSession` использует
  чистый `PlaybackFocusState` (F01: внешний `Loss` не снимается при окончании attention; вывод не
  возобновляется до `Gain`/окончания звонка); запись `AudioTrack` вынесена из-под общего
  `_trackGate` в отдельный `_writeGate` (F17); Diagnostic-строки и строки сервиса — в `strings.xml`;
  Camera QR не декодирует чаще `DecodeThrottle` (10 Гц); обновлены `DECISIONS.md` (D1–D14),
  `docs/product/roadmap.md`, `docs/product/vision.md`, `device-test-checklist-v0.3.0.md` (§F–§I) и
  внешний файл аудита (статусы F01–F43). Device-пункты не заявлены PASS.

### Fixed

- **Исправления после device-прогона 2026-12-17 (API 31)**: `EdgeToEdgeInsets` возвращает `WindowInsets.Consumed`, устраняя двойной отступ ActionBar и обрезку заголовков Home/Pairing/Update; `MonitoringForegroundService` создаёт `AndroidNotificationPolicyAccess` лениво в `OnCreate` (устранён `NotSupportedException` первого запуска); CI корректно разбирает `Line coverage` с ведущими пробелами в `Summary.txt`.
- **Исправления по золотому стандарту 2026-12-17**: терминальный отказ попытки не маскируется
  отменой/ошибкой `DisposeAsync` (F04: отменяется только receive-подписка, не `mediaCts`);
  битый/слишком длинный Opus-кадр не превращается в `SessionLost` (F16); `SetAttention(false)` не
  снимает внешнюю фокусную паузу (F01); backoff аудиовосстановления не churn'ит устройства во время
  звонка (F02); `TrustedPeerSelector` не выбирает молча второй peer (F41).
- **Исправления по ревью 2026-12-16 (call/ducking/gold-standard)**:
  - MonitoringMediaCoordinator: один переиспользуемый retry-таймер playback (восстановление
    работает при непрерывном потоке кадров 20 мс), терминальный Failed для не-recoverable
    ошибок StartAsync, ReadAsync (capture) и WriteAsync (playback) в циклах восстановления,
    очистка pendingReleases, наблюдатель ошибок best-effort очистки (cleanupFailureObserver),
    throttled-публикация AudioLevelPercent (~10 Гц) без 1-секундной задержки.
  - AudioLevelOptions/AudioLevelDetector: восстановлен QuietThresholdDb (−38 dBFS) и
    гистерезис; пороги отвергают NaN/±Infinity; LevelPercent сохранён.
  - AndroidAudioPlaybackSession: SetAttention — идемпотентное желаемое состояние с
    повторным запросом focus (rate-limit 1 с), LossTransientCanDuck приглушает собственный
    вывод вместо полной паузы, SetWillPauseWhenDucked(false), сброс _focusLost при
    освобождении focus/звонке, focus-callback без блокировки на _trackGate, duck-громкость
    и возобновление в writer loop, запись через WriteMode.NonBlocking короткими вызовами
    под _trackGate без удержания lock на время ожидания устройства.
  - MonitoringForegroundService: идемпотентное подтверждение тревоги после перезапуска
    сервиса (снимает stale standalone alarm и вызывает StopSelf(startId)), атомарная защита
    старта media-сеанса, владение CTS в задаче старта, проверка поколения перед публикацией
    результата старта, освобождение созданного сеанса при отмене/ошибке старта и ожидание
    предыдущей _mediaLifetime перед новым стартом, публикация/уведомления/Ringtone на
    main Looper, защита подписчиков SnapshotChanged, ParentAlarmAcknowledged в снимке/UI
    и постоянном уведомлении, VIBRATE в манифесте и guard-тесте.
  - MonitoringActivity: OperationCanceledException не вылетает из async-команд при
    OnDestroy; DiagnosticsReportBuilder выводит роль по-русски; спека/отчёт ревью
    docs/superpowers/specs/2026-12-16-review-fixes-design.md.
- **Гонка старт/стоп звука тревоги**: `StartParentAlarmSound`/`StopParentAlarmSound`
  используют generation token и атомарный захват под `_sync` — два одновременных вызова
  не создают два Ringtone/Handler, а остановка не оставляет запущенный звук.
- **Запоздалый «Понял» не глушит новую тревогу**: `AcknowledgeParentAlarm` при `Cancel`
  останавливает звук и снимает alarm-уведомление, при `None` в живом foreground-сервисе
  ничего не трогает, а на не-foreground сервисе идемпотентно снимает stale alarm-уведомление,
  останавливает звук и вызывает `StopSelf(startId)`.
- **Копирование пустой диагностики**: `DiagnosticsActivity` проверяет отчёт на
  `IsNullOrWhiteSpace` и показывает `diagnostics_copy_unavailable`; кнопка копирования
  отключена во время загрузки и до первого снимка.
- **Уникальные подписи**: `diagnostics_copy_label` больше не дублирует `diagnostics_copy`
  (метка буфера — «Диагностика радионяни»).

### Verification

- **«Семейный продукт — золотой стандарт» (2026-12-17):** build Release — 0 warnings/0 errors;
  `dotnet test --no-build -c Release` — Domain 48, Architecture 142, Infrastructure 244,
  Application 584, всего **1018/1018**; `dotnet format --verify-no-changes --no-restore` на
  временной копии без `global.json` — exit 0 (после исправления 9 FINALNEWLINE и порядка using в
  `QrCameraScanner.cs`); `git diff --check` — чисто;
  `dotnet list package --vulnerable --include-transitive` — уязвимых пакетов нет (exit 0).
  Частичный device-прогон на одном устройстве (Huawei MIS-LX9, Android 12 / API 31): установка,
  запуск без crash, Home/Pairing/Update, исправленный edge-to-edge и отсутствие обрезания текста —
  см. `docs/operations/device-test-results-2026-12-17.md`; парные сценарии (звонки/ducking/ИИ/DND/
  ночной режим/Back/Child/TalkBack/OnnxRuntime в APK, 100 циклов/8h soak/battery) **NOT RUN** —
  нужен второй телефон, пункты §F–§I ожидают владельца (Task 24).
- Build Release: 0 warnings, 0 errors. Тесты (прогон после «Семейного продукта» и ревью-доработок):
  Domain 48, Architecture 119, Application 437, Infrastructure 232 — всего **836/836**;
  `dotnet format --verify-no-changes --no-restore` на временной копии без `global.json` —
  exit 0; `dotnet list package --vulnerable --include-transitive` — уязвимых пакетов нет.
- Device-проверки Phase 1/2/3 и новых семейных функций (не заявлены как выполненные):
  светлая/тёмная тема и контраст, Android 15/16 edge-to-edge и WindowInsets, TalkBack/live-region,
  индикатор уровня звука на реальном плаче/шуме, OEM-шрифты, кнопка «Понял» на экране, диалог
  Stop, KeepScreenOn, статус батареи, шаги сопряжения, прогресс обновления, roundIcon;
  локальный `dotnet format` требует SDK 10.0.400 из `global.json`, штатный gate — в CI.
  Android/AAB publish, YAML/release workflow, GitHub Actions, реальные скриншоты/устройства,
  стор-ревью и юридическая проверка privacy/terms — на другой машине/владельцем.
  Store-этап (раздел 3 аудита: флейвор без auto-update, legal/URL/контакты, ассеты, Play-декларации,
  closed testing, 16 KB/bundletool) отложен по решению владельца.

## [0.6.0] - 2026-12-14

### Added

- **Ducking музыки/аудиокниги по громкости ребёнка (Parent)**: PCM анализируется детектором
  пика (−30 dBFS, attack 60 мс, hold 1.5 с). На громкий плач/крик радионяня запрашивает
  `AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK`, и соблюдающие focus плееры приглушаются, а радионяня
  остаётся слышимой поверх них; после стихания focus освобождается и плеер возвращает громкость.
  Тихий шум ниже −38 dBFS и одиночные щелчки внимание не включают.

### Fixed

- **Телефонный звонок больше не обрывает media-сессию**: потеря audio focus на Parent и
  недоступность микрофона на Child считаются локальной паузой аудио, а не потерей связи.
  Transport/heartbeat продолжают работать, playback/capture пересоздаются после звонка,
  reconnect-бюджет не расходуется; Child на время недоступности микрофона отправляет кадры
  тишины, чтобы media flow Parent не считался потерянным. Состояние на время паузы — Degraded,
  после восстановления — MediaFlowing.

### Verification

- Build Release: 0 warnings, 0 errors. Тесты: Domain 48, Application 327, Architecture 59,
  Infrastructure 232 — всего **666/666**.

### Device status

- v0.6.0 device-test pending: входящий/исходящий звонок на Parent и на Child, ducking
  музыки/аудиокниги, Bluetooth/наушники, DND. Пороги −30/−38 dBFS могут требовать калибровки
  под конкретный микрофон.
- Передача звука Child→Parent подтверждена владельцем на v0.3.1 (Huawei nova Y90 + nova 13 Pro,
  Android 12); v0.5.0 auto-update device-test остаётся pending. Остальная 007-матрица
  (8h soak, 100 циклов, TalkBack, OEM) не заявлена.

## [0.5.0] - 2026-11-09

### Added

- **Автообновление приложения (009, ADR-0012)**: репозиторий публичный по решению владельца; приложение
  проверяет обновления из публичных GitHub Releases (asset update-manifest.json + подписанный APK).
  - кнопка «Проверить обновления» и автоматическая проверка при запуске (не чаще 1 раза в 24 часа,
    только Wi-Fi/LAN, отключаемо чекбоксом, настройка сохраняется);
  - сверка packageId, schemaVersion, versionCode (только новее), размера и SHA-256 манифеста;
    обязательная проверка, что signing certificate SHA-256 APK совпадает с установленным приложением;
  - скачивание APK только по Wi-Fi в cache, прогресс; установка только через PackageInstaller с
    обязательным подтверждением пользователя; при запрете «неизвестных источников» открывается экран
    настроек; silent/background install запрещён;
  - UI «Обновления»: текущая/доступная версия, статус, typed ошибки, кнопки проверки/установки,
    чекбокс авто-проверки; при авто-проверке — диалог «Доступно обновление»;
  - release workflow генерирует и прикладывает update-manifest.json к каждому release (с v0.5.0).
- Новая иконка приложения (адаптивная, monochrome для Android 13+): «детский монитор» с месяцем,
  звуковыми волнами и heart-индикатором; legacy/adaptive/monochrome ресурсы, preview в artifacts.
- Тесты: Domain AppVersion (48), Application coordinator (318), Infrastructure source/downloader (232),
  Architecture 59; всего **657/657**.

### Security

- Нет токенов/секретов в APK; HTTPS system trust + проверка финального redirect URI (https/host
  allowlist); typed отказы для downgrade/equal,
  package mismatch, hash mismatch, signature mismatch, unsupported schema; установка только
  user-confirmed; REQUEST_INSTALL_PACKAGES — единственный новый permission (не dangerous).
- Манифест **не подписан**: компрометация GitHub-аккаунта может подменить version/sha256/size/notes;
  trust anchor — проверка подписи APK против установленной (чужой APK не установится), плюс
  MaxApkSizeBytes/versionCode/downgrade. Подпись manifest — future work. Residual: GitHub
  availability/redirect, CA-компрометация (signature anchor сохраняется), Huawei unknown-sources UX —
  device-only.

### Device status

- v0.5.0 device-test pending: установить на оба Huawei, опубликовать v0.5.1, проверить manual/auto
  check, SHA/signature, PackageInstaller установку, Wi-Fi-only и отключение; затем обновить docs/009.
  Ранее: 007 T053 PASS, 100-cycle attempt 6 PASS/7 FAIL (не заявляется), остальная 007-матрица partial.

## [0.4.7] - 2026-11-08

### Fixed

- **Auto-reconnect после Wi-Fi flap (T053)**: быстрые setup-отказы network_unavailable/wifi_unavailable
  (пока Wi-Fi assoc-ится) исчерпывали MaxAttempts/backoff и давали terminal Failed за секунды (device:
  10 s flap → оба Failed за 139 s, ручной рестарт). Теперь reconnect-loop имеет LAN-gate через
  IConnectivityMonitor: без сети attempt не запускается (Child не поднимает listener/advertise, Parent
  не тратит discovery/candidates), MaxAttempts/backoff не расходуются; bounded ожидание 60 s с поллингом
  250 ms через TimeProvider; network-loss setup-отказы не расходуют MaxAttempts (отдельный bounded
  MaxNetworkLossRetries=5); после возврата сети — сброс retryIndex/backoff и обычный attempt.
  Offline >60 s → честный terminal realtime.network_unavailable. Stop/Dispose/network-change прерывают
  ожидание; Parent alarm сбрасывается после восстановления MediaFlowing.
- **Device evidence (v0.4.4)**: 10 s Wi-Fi flap → оба terminal Failed за 139 s (T053); после фикса нужен
  device-retest.

### Verification

- Debug/Release build 0 warnings; format clean; vuln scan чистый; тесты **560/560**
  (Domain 38, Application 291, Infrastructure 172, Architecture 59); независимое review APPROVE; CI зелёный.
- **Device v0.4.7 T053 retest PASS** (оба Huawei на adb): Child Wi-Fi off 10 s → auto-recovery обеих
  MediaFlowing через 26 s от начала flap (16 s после включения), без ручного рестарта; ещё 3 цикла —
  26/29/26 s, без terminal Failed/crash; alarm во время outage снялся после восстановления.
- **Device v0.4.7 UI**: Home/background FGS PASS (обе flowing + FGS alive после 20 s в фоне); Child clean
  Stop → Stopped + notification removed, Parent standalone alarm (ожидаемо); Parent clean Stop → Stopped,
  alarm снят, уведомления очищены; crash buffers пусты. Media-only alarm/звук-вибрация-DND/calls/BT/
  TalkBack/100 cycles/8h soak/OEM — NOT RUN (100-cycle прогон выполняется).

## [0.4.6] - 2026-11-08

### Fixed / hardened

(Содержит изменения, подготовленные для v0.4.5; релиз v0.4.5 не опубликован — см. примечание ниже.)

- **Строгий порядок Starting/Stopping (T048)**: StartAsync публикует Starting до запуска RunAsync;
  StopAsync дожидается публикации Starting (bounded watchdog 5 s через TimeProvider), terminal-публикация
  сериализована с Stopping; stale Stopping после terminal не публикуется; regression strict-order,
  no-events-after-terminal, 100-итерационный stress, bounded Stop при блокирующем подписчике.
  XML-doc SnapshotChanged: handlers не блокируют и не бросают.
- **Parent discovery walk cleanup (T051)**: non-OCE pending MoveNext не маскирует typed ошибку и не мешает
  Dispose; cleanup best-effort.
- **Semantic architecture test (T049)**: Socket/UdpClient/TcpListener/TcpClient/SslStream/Ssl*Options/
  HttpClient/HttpMessageHandler/WebRequest только Infrastructure/Signaling|Realtime; Socket word-boundary,
  комментарии вырезаются.
- **T007a/T007b (v0.4.4)**: LAN peer resilience (Child Accept retry, Parent candidate enumeration,
  async-iterator fix) и failed-handshake cooldown; **T042/T006/T046 (v0.4.2)**: churn optimization,
  TLS/signaling tests, Child waits for Parent.

### Verification

- Debug/Release build 0 warnings; format clean; vuln scan чистый; тесты **555/555**
  (Domain 38, Application 286, Infrastructure 172, Architecture 59); независимое review APPROVE;
  CI зелёный (PR #26).
- Device v0.4.4 two-device (T040/T043 partial): live telemetry PASS, alarm ≤5 s + terminal Failed
  standalone alarm (id=1004, importance HIGH) PASS, screen-off 90 s PASS, recovery manual PASS;
  **T053 auto-reconnect 10 s flap FAIL** — известный дефект, исправление в работе.
  Sound/vibration/DND/calls/BT/TalkBack/100 cycles/8h soak — NOT RUN.

### Примечание о теге v0.4.5

Тег **v0.4.5** был ошибочно создан на pre-release main (77879c8) из-за неудавшегося merge PR #26;
release workflow v0.4.5 завершился failure (в CHANGELOG на том коммите нет [0.4.5]), поэтому
**GitHub Release v0.4.5 не опубликован**. Тег не двигается и не удаляется без явного решения владельца;
v0.4.6 — корректный релиз. После явного подтверждения владельца orphan-тег v0.4.5 можно удалить.

## [0.4.5] - 2026-11-08

### Fixed / hardened

- **Строгий порядок Starting при конкурентном Stop (T048)**: StopAsync дожидается публикации
  Starting (bounded watchdog 5 s) и только затем публикует Stopping; RunAsync по-прежнему стартует
  только после Starting. XML-doc SnapshotChanged фиксирует контракт: подписчики не блокируют поток
  публикации и не пропускают исключения.
- **Parent discovery walk cleanup (T051)**: non-OCE исключение в pending MoveNextAsync больше не
  маскирует исходную typed ошибку и не мешает Dispose; cleanup best-effort не пробрасывает исключения;
  regression-тест (InvalidOperationException на MoveNext → typed media.adapter_failure, dispose вызван).
- **Semantic architecture test (T049)**: запрещены Socket/UdpClient/TcpListener/TcpClient/SslStream/
  Ssl*Options/HttpClient/HttpMessageHandler/WebRequest вне Infrastructure/Signaling|Realtime; Socket
  матчится по границам слова, комментарии вырезаются; +тест матчера.

### Verification

- Debug/Release build 0 warnings; format clean; vuln scan чистый; тесты **555/555**
  (Domain 38, Application 286, Infrastructure 172, Architecture 59); независимое review — после PR.
- **Device v0.4.4 two-device (T040/T043, partial)**: обе Huawei на adb; MediaFlowing обе; метрики
  Diagnostics живые (Child ↑14775↓0 uptime 5:00, Parent ↑0↓14827 uptime 5:12); Wi-Fi Child off → Parent
  alarm ≤5 s (high-importance notification id=1004, channel parent_alarm, importance HIGH, category=err),
  после bounded retries terminal Failed realtime.signaling_timeout, FGS остановлен, standalone alarm
  сохраняется; Child Failed typed discovery.wifi_unavailable; screen-off 90 s — обе flowing без crash;
  после возврата Wi-Fi и ручного рестарта — MediaFlowing обе.
- **Известный дефект (T053)**: auto-reconnect после 10 s Wi-Fi off не восстановился за 139 s — оба сеанса
  терминально Failed (ручной рестарт); нужно network-aware ожидание/сброс attempts. Sound/vibration/DND
  alarm, calls/BT/TalkBack, 100 cycles, 8h soak — NOT RUN.

## [0.4.4] - 2026-11-08

### Fixed / hardened

- **LAN peer resilience (T007a)**: rogue/silent TCP-peer на Child или rogue mDNS candidate на Parent
  больше не срывает старт с первой попытки:
  - Child повторяет listener.AcceptAsync после peer-level отказов (unauthorized_peer/tls_failure/
    signaling_timeout) до 5 раз с паузой 250 ms (TimeProvider), затем typed SetupFailure;
  - Parent перебирает до 5 discovered candidates в одной discovery-сессии при transient connect-
    отказах (peer_unavailable/tls_failure/unauthorized_peer/signaling_timeout/media_path_absent/
    media_flow_lost); non-retryable коды — terminal как раньше;
  - обнаружен и исправлен реальный баг: Dispose async-iterator при незавершённом MoveNextAsync
    бросал NotSupportedException и затирал typed ошибку — walk отменяется через linked CTS.
- **Failed-handshake rate-limit (T007b)**: после неудачного TLS/handshake listener выдерживает
  cooldown (SignalingOptions.FailedHandshakeCooldown, default 250 ms, TimeProvider) до следующего
  Accept; успешный accept без задержки; Stop/Dispose/cancellation не зависают; rate-limit не
  является полной защитой от flood (OS backlog — residual risk).

### Verification

- Debug/Release build 0 warnings; format clean; vuln scan чистый; тесты **549/549**
  (Domain 38, Application 281, Infrastructure 172, Architecture 58); независимое review — после PR.
- Device: v0.4.4 rogue/flood single-device PASS-partial — 3 rogue TCP connect+close → Child остаётся
  Connecting (retry/cooldown), 5 суммарных → terminal FailStartup tls_failure (bounded DoS residual
  H3/T052, trust не обходится); crash buffer пуст. Двухдевайсовые T040/T043 — после возвращения
  Parent-телефона; v0.4.3 single-device sanity PASS.

## [0.4.3] - 2026-11-08

### Fixed

- **Инверсия порядка событий Starting/Advertising**: RunAsync мог опубликовать Advertising/Connected
  раньше, чем StartAsync вызывал обработчик Starting (Task.Run запускался до invoke). Это давало
  flaky-падение Release workflow v0.4.2 на тесте SnapshotChanged и могло показать UI состояние
  Starting после Advertising. Теперь RunAsync ждёт gate, который открывается только после вызова
  обработчика Starting (в finally — исключение подписчика не подвешивает run); Stop/Dispose/
  cancellation семантика сохранена.
- Regression-тесты: Starting при медленном подписчике приходит первым; Stop во время публикации
  Starting не зависает.

### Verification

- Debug/Release build 0 warnings; format clean; vuln scan чистый; тесты **538/538**
  (Domain 38, Application 275, Infrastructure 167, Architecture 58); Application.Tests прогнаны
  и в Debug, и в Release (275/275).
- Device: v0.4.3 single-device (nova Y90, no Parent) install/start PASS — Running/Media Connecting
  >20 s без Failed/crash; двухдевайсовые T040/T043 pending.

## [0.4.2] - 2026-11-08

### Fixed

- **Child не ждал Parent**: при запуске Child-сеанса без доступного Parent listener применял
  HandshakeTimeout к ожиданию TCP-подключения и через ~10 s завершался terminal
  realtime.signaling_timeout вместо состояния Advertising. Теперь ожидание TCP-peer не ограничено
  таймаутом (только Stop/Dispose/cancellation); HandshakeTimeout применяется только после TCP
  accept — к TLS+hello+identity assertion. Single-device smoke v0.4.1 на nova Y90 выявил дефект.
- **Churn live-refresh**: coordinator публикует снимок ~1 раз/с; FGS больше не вызывает
  NotificationManager.Notify, если визуально ничего не изменилось (fingerprint роль/состояние/
  media-состояние/alarm/код ошибки), MonitoringActivity не делает повторный setText для неизменённых
  строк. Функциональность уведомлений/статусов сохранена; battery-эффект проверяется в 8h soak (T042).

### Added (tests/hardening, без изменения поведения)

- Прямые тесты TlsPeerCertificateValidator (valid/CA/expired/not-yet-valid/EKU/RSA/P-384/null/
  malformed/границы срока/FixedTimeProvider); клиент отклоняет hello_ack с unsupported version;
  SDP-лимит 256 KiB после аутентификации (header-only, payload не читается/не аллоцируется);
  semantic architecture test: SslStream/TcpListener/TcpClient/Ssl*Options только в
  Infrastructure/Signaling|Realtime (cleartext TCP в других слоях запрещён).

### Verification

- Debug/Release build 0 warnings; format clean; vuln scan чистый; тесты 536/536
  (Domain 38, Application 273, Infrastructure 167, Architecture 58); независимое ревью — после PR.

### Device status

- v0.4.2 **T046 single-device retest PASS** (nova Y90 без Parent): Child остаётся Running/Media Connecting
  >40 s, без terminal signaling_timeout, crash buffer пуст. Live counters/terminal alarm/media-only/
  sound-vibration-DND — T040/T043 после возвращения второго телефона (pending).

## [0.4.1] - 2026-11-08

### Fixed

- **Diagnostics telemetry «замирала»**: снимок с telemetry/uptime/health обновлялся только при смене
  состояния сеанса (device smoke v0.4.0). Coordinator теперь публикует live-refresh snapshot каждую
  секунду во время run (State/Error не меняются); после Stop/Dispose таймер останавливается.
  Device-retest v0.4.1 (live counters) — pending.
- **Бесконечный Reconnecting при исчезнувшем peer**: повторные попытки discovery/connect ждали peer
  без таймаута, MaxAttempts не исчерпывался. Добавлен reconnectAttemptTimeout (default 20 s, только
  для retry-попыток): timeout → typed realtime.signaling_timeout → retry → после MaxAttempts
  terminal Failed. Первичная попытка не ограничена. Device-retest v0.4.1 (terminal Failed + alarm)
  — pending (до фикса Parent висел в Reconnecting >60 s).
- **Parent alarm scoping**: terminal Failed Parent поднимает loss-тревогу только для loss-кодов
  (peer_unavailable/signaling_timeout/heartbeat_missed/media_flow_lost/media_path_absent/
  network_unavailable/tls_failure); локальные ошибки (unauthorized_peer/unsupported_version/audio.*/
  media.adapter_failure) больше не показывают «Связь потеряна!».

### Device smoke v0.4.0 (pre-fix) и статус v0.4.1

Замечание: loss-коды discovery (wifi_unavailable/resolve_failed/service_not_found) теперь дают
«Связь потеряна!» и на initial-попытке, когда ребёнок ещё ни разу не был найден — это product decision
(уточнить текст/поведение в 007 T045).

На v0.4.0 (Huawei nova Y90 + nova 13 Pro, Android 12) было проверено: install/launch, старт
Child+Parent, MediaFlowing, alarm при Wi-Fi Child off (Parent ≤3 s: «Связь потеряна!», high-importance
notification), Child typed Failed discovery.wifi_unavailable, crash buffer пуст. Device smoke выявил
дефекты, исправленные в v0.4.1 (stale telemetry, бесконечный Reconnecting, alarm scoping).
**Device-retest v0.4.1 (live counters, terminal Failed standalone alarm, sound/vibration/DND,
media-only alarm) — pending (T040); до него эти фичи на устройстве не заявляются проверенными.**
Подробности: docs/operations/device-test-results-2026-11-08.md.

## [0.4.0] - 2026-11-08

### Added

- **Control heartbeat** в signaling-сессии: периодический ping/pong по существующему TLS
  control-каналу (HeartbeatInterval 5 s, HeartbeatTimeout 15 s — единый порог из
  SipsorceryTransportOptions передаётся в Application/health; TimeProvider), событие
  `IRealtimeTransportSession.HeartbeatReceived`, typed `realtime.heartbeat_missed` при потере
  control-канала (независимо от media flow). Mixed-version совместим: v0.3.x уже отвечает pong
  на ping (protocol v1 не менялся), поэтому heartbeat работает с обновлённой стороной; для
  собственного alarm/health на старой стороне нужно обновление (рекомендуется обновить обе).
- **ParentLossAlarm в media-сеансе**: локальная тревога Parent при потере control heartbeat ИЛИ
  media flow (alarm-порог 15 s; media-loss фиксируется watchdog-ом), `MediaSessionSnapshot.ParentAlarmActive`,
  отдельное high-importance alarm-уведомление «Связь потеряна!» (звук/вибрация) и статус на экране
  мониторинга; тревога не зависит от ответа Child и видна также при терминальном Failed Parent.
- **Telemetry counters (частично)**: `MediaSessionTelemetry` в снимке сеанса (отправленные/принятые
  кадры, reconnect-попытки, uptime, последний media frame); строка метрик в экране «Диагностика»
  (без аудио/секретов). Lost/underruns/silence/buffer depth/encode-decode counters — 007 follow-up.
- SessionHealthMonitor учитывает heartbeat (Control Degraded/Lost) отдельно от media stall;
  heartbeat watchdog и first-frame media watchdog дают typed Degraded/Reconnecting.

### Known limitations

- Device-проверка v0.4.0 (heartbeat/pong на реальных устройствах, срабатывание тревоги, звук/
  вибрация канала, новые метрики) **ещё не выполнена**: после перезагрузки одного из тестовых
  телефонов пропал adb (нужно подтвердить USB-отладку/подключить кабель). v0.3.1 device pass
  (звук/owner confirmation) остаётся в силе; эти фичи — 007 phase 2.
- Автоматизированный 100-цикловый reconnect-тест на v0.3.1 оказался неустойчивым из-за поведения
  Wi-Fi драйвера Huawei (переассоциация ~25-28 s после toggle; после 8 циклов — typed Failed
  вследствие исчерпания reconnect-политики). Методика и повтор — 007 (не заявляется пройденным).
- На момент 0.4.0 ParentAlarmActive для терминального Failed Parent выставляется при любом терминальном
  отказе (включая локальные ошибки audio/adapter) — scoping только loss-кодов и текст тревоги — 007 follow-up.
- Пороги heartbeat/alarm — defaults (5/15 s, alarm 15 s; App composition передаёт 15 s в health);
  настройка/тюнинг по device-метрикам — 007. Смешанные версии: v0.3.x отвечает pong, но сама не
  поднимает heartbeat alarm.

## [0.3.1] - 2026-11-08

### Fixed

- UI мониторинга мог показать устаревший снимок «Мониторинг активен» после того, как media-сеанс
  уже завершился typed-ошибкой (гонка: результат StartAsync применялся поверх более нового Failed
  снимка). Теперь модель применяет актуальный host.Current и отображает код ошибки
  (например, media.no_trusted_peer) — обнаружено smoke-проверкой release APK v0.3.0 на эмуляторе.
- Регрессионный тест на гонку StartAsync/Failed в MonitoringScreenModel.

### Verified on devices

- 2026-11-08, Huawei nova Y90 (Child) + Huawei nova 13 Pro (Parent), Android 12: сопряжение
  офлайн QR (paste-fallback), одинаковый verification code, trusted store; MediaFlowing на обоих;
  Parent AudioTrack started (USAGE_MEDIA/CONTENT_TYPE_SPEECH); **владелец подтвердил слышимость**;
  reconnect Wi-Fi off/on → MediaFlowing; screen-off 12 с — передача продолжается; Stop снимает
  уведомления/AudioTrack. Battery/BT/calls/TalkBack/OEM — 007 (см. device results).

## [0.3.0] - 2026-11-08

**Кодовая база 005 phase 2: signaling/media/audio реализованы; на момент релиза слышимость ещё не
была подтверждена (подтверждена владельцем на v0.3.1, 2026-11-08).**

### Added

- Аутентифицированный signaling: TCP + TLS 1.2/1.3 с mutual authentication на эфемерных ECDSA
  P-256 сертификатах и app-layer identity assertion (ECDSA Keystore), pinning peer по SHA-256
  SubjectPublicKeyInfo из trusted store; версионированный протокол (hello/offer/answer/ping/pong/bye),
  лимиты сообщений и таймауты; cleartext/TLS-bypass запрещены (ADR-0007 Accepted, вариант A).
- Media: WebRTC audio-only (SIPSorcery 10.0.17), Opus 48 kHz mono 20 ms, DTLS-SRTP, ICE host-only,
  bounded drop-oldest очереди; Opus codec (Concentus) за портом IAudioCodec.
- Android audio: AudioRecord (Child capture) и AudioTrack (Parent playback, audio focus/route,
  focus loss/regain) за портами IAudioCapture/IAudioPlayback; connectivity monitor (Wi-Fi/Ethernet)
  для reconnect.
- Application: MonitoringMediaCoordinator (Child send / Parent receive, reconnect по ReconnectPolicy,
  media-stall watchdog, typed errors, immutable snapshots) + интеграция в foreground service и UI
  (состояние «Подключение…»/«Звук передаётся»/«Переподключение…»/ошибка в уведомлении и на экранах).
- Application composition root (Android Application) + MediaSessionFactory; trusted peer из trusted store.

### Security

- Signaling/media не используют cleartext; TLS validation не отключается, кастомный callback только
  для pinning в Signaling-адаптере; identity assertion связывает TLS-канал с доверенной identity.
- Аудиоданные и SDP не логируются и не сохраняются на диск (architecture tests); private keys —
  Android Keystore; аудио не записывается и не отправляется никуда, кроме peer.

### Known limitations (device-проверки ещё не выполнены)

- На момент 0.3.0 реальная слышимость/задержка/echo/audio focus/route и Android SslStream +
  SIPSorcery ICE/DTLS/Opus не были подтверждены; подтверждены на v0.3.1 (2026-11-08, Huawei nova Y90
  + nova 13 Pro) — см. [0.3.1] Verified on devices; остальные сценарии — 007.
- Автоматическое переподключение после установленной сессии реализовано кодом и unit/loopback
  tests; реальная потеря Wi-Fi/смена IP — device-прогон.
- Media path absent до первого аудиокадра детектируется watchdog-ом (typed media_flow_lost →
  Degraded/Reconnecting); реальная индикация/переподключение на устройствах — device-прогон.
- ParentLossAlarm в media-интеграцию пока не подключён; control heartbeat (ping) не отправляется
  (детект по transport state + media watchdog/first-frame timeout); telemetry counters (FR-022)
  не выделены — 007.
- OEM/Doze/8h soak/battery, TalkBack, Bluetooth/headset matrix — 007.
- LAN-availability: одиночный TCP connect+close или rogue mDNS-реклама могут временно помешать
  старту сеанса (typed Failed; trust/pinning не обходится); bounded retry/rate-limit — 007 (H5).
- Приложение не является медицинским изделием.

## [0.2.0] - 2026-11-08

**Тестовая сборка для проверки на реальных устройствах.** Приложение пока **не является рабочей
радионяней**: передача звука не реализована (005 phase 2), сетевой signaling и автоматическое
переподключение runtime-сессии отсутствуют.

### Added

- Экраны выбора роли и мониторинга с foreground service, постоянным уведомлением и действием
  «Остановить» (003/006 phase 1).
- Безопасное сопряжение двух устройств через офлайн QR: Child создаёт одноразовое приглашение и
  показывает QR → Parent сканирует и показывает QR ответа → Child сканирует ответ; обе стороны
  показывают одинаковый 6-значный verification code и подтверждают. Сканирование QR камерой
  (ZXing.Net, ADR-0011), доверенные устройства (просмотр/забыть/сопрячь заново), экран диагностики
  (004/006 phase 2).
- Обнаружение детского устройства в LAN через NSD/DNS-SD (адаптер; UI-интеграция — в 005) (002).
- Политики надёжности сессии: reconnect/backoff, health monitor, локальная тревога Parent
  (005 phase 1; runtime-интеграция — в 005 phase 2).

### Security

- Pairing-протокол ECDSA/ECDH P-256, private keys в Android Keystore (non-exportable), trusted store
  только с публичными identity/fingerprint/ролью/временем.
- QR приглашения (одноразовый token, TTL 5 минут) не логируется и не показывается текстом; кадры
  камеры не сохраняются и не отправляются; paste-поле маскируется и очищается после применения.
- `allowBackup=false`; cleartext/TLS-обходов нет.
- Исправлен interop ECDSA-подписей: Android Keystore возвращает DER, BCL ожидает IEEE P1363 —
  протокол принимает обе стандартные кодировки (regression tests).

### Fixed

- Android Keystore adapter: приведение private key через `JavaCast` (результат `GetKey` —
  `IKeyInvoker`) — реальная подпись больше не падает с `keystore_unavailable`.
- UI: дублирование инструкций на экране сопряжения, состояние ошибки после истечения приглашения,
  обработка отмены на экране диагностики, forget/re-pair без «тупика».

### Known limitations

- Передача звука/media, сетевой signaling и автоматическое переподключение runtime-сессии не
  реализованы: 005 phase 2.
- Реальный QR-обмен камерой между двумя устройствами, camera/OEM matrix, permission flows
  12+/13+/14+, TalkBack, 8-часовой soak — **не проверены**; эта сборка предназначена для
  первого device-прогона владельцем (см. docs/operations/device-test-checklist-v0.2.0.md).
- Офлайн-QR pairing создаёт **локальное** доверие: взаимное подтверждение peer появится только с
  аутентифицированным signaling в 005 phase 2; до этого сетевой проверки peer и повторных
  подключений нет.
- Приложение не является медицинским изделием и не заменяет наблюдение взрослого.

## [0.1.0] - 2026-10-20

Bootstrap-фаза репозитория: solution/каркас, docs/ADR, CI/CD, release-by-tag, contract test suite
для `IRealtimeTransport` (001 phase 1).
