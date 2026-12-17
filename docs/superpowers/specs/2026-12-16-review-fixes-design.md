# 2026-12-16 — исправление находок ревью веток fix/call-ducking и feature/gold-standard

**Статус:** реализовано 2026-12-16 в `feature/gold-standard` (одобрение владельца: «Создай новую Task.md и приступай»; см. `TASK.md`).
**Источник:** `review-findings-call-ducking-gold-standard.md` (ревью 2026-12-16).
**Целевая ветка:** `feature/gold-standard` (содержит код `fix/call-ducking` — база `49477b2`).
**Правила:** `MOBILE.md`, `AGENTS_baby_monitor.md`, `.specify/memory/constitution.md`.

## 1. Цель

Устранить дефекты, найденные независимым ревью, в порядке приоритета: сначала блокеры
восстановления связи и ducking, затем надёжность foreground-сервиса и тревоги Parent, затем
гигиена кода/UI и расхождения со спецификациями. Поведение чинится по принципу
«падающий тест → минимальная правка → зелёный прогон», без добавления NuGet-пакетов и без
изменения ролей, transport, pairing-криптографии и протокола.

## 2. Границы и ограничения

- Не менять: media transport/протокол signaling, pairing-криптографию, роли Child/Parent,
  ApplicationId/versionCode/подпись, `global.json`, signing secrets, owner-gated статусы store.
- Не добавлять NuGet-пакеты; не менять пороги attention по умолчанию без отдельного решения
  (значения по умолчанию сохраняются: loud −30 dBFS, quiet −38 dBFS, attack 3, hold 75).
- Не писать собственный encryption/jitter buffer/транспорт; не логировать и не сохранять PCM/Opus,
  pairing-токены, ключи, полные fingerprints, IP и имена.
- `Domain`/`Application` не знают Android/JSON/DI/`ILogger`; Android-типы остаются в
  `Platform.Android`/`App`; строки UI — в `Resources/values/strings.xml` (для Service без доступа
  к App-ресурсам допускается явно документированное платформенное ограничение или передача строк
  из composition root).
- Существующие тесты, фиксирующие ошибочный контракт (`−Infinity` как допустимый порог,
  отсутствие `QuietThresholdDb`), меняются осознанно вместе с исправлением контракта и записью в
  `DECISIONS.md`; остальные тесты под код не подгоняются.
- Реальные device-проверки (звонки, focus/ducking, AudioRecord, Doze/DND/OEM, edge-to-edge)
  выполняются владельцем на другой машине; в отчётах их нельзя объявлять пройденными.

## 3. Технические требования

### 3.1. Восстановление playback у Parent (critical)

Дефект: `MonitoringMediaCoordinator.cs:1510` пересоздаёт `Task.Delay(500ms)` на каждой итерации
цикла; при штатном потоке кадров 20 мс таймер никогда не выигрывает `Task.WhenAny`, playback не
пересоздаётся, а лишние таймеры накапливаются.

Требования:
1. В parent media loop хранить единый дедлайн следующей попытки (`nextPlaybackRetryAt`) и один
   переиспользуемый pending retry-таск/таймер; приходящие кадры не создают новый таймер и не
   отменяют приближение срока попытки.
2. Пока playback отсутствует, попытка `_playback.StartAsync` выполняется не чаще
   `AudioRecoveryRetryPeriod` (500 мс) и не зависит от наличия/отсутствия входящих кадров.
3. После успешного пересоздания playback, если attention активен, состояние attention
   восстанавливается на новом адаптере; после записи кадра состояние возвращается в
   `MediaFlowing`, `audioDegraded` сбрасывается в обеих ветках (устранить дублирующий
   `PublishMediaFlowing` на следующем кадре — также в child loop).
4. Регрессионный тест: при поступлении кадров каждые 20 мс (fake-time) и ошибке
   `PlaybackUnavailable`/`IOException` playback пересоздаётся в пределах 500–1000 мс и пишет
   кадр; без потока кадров поведение также сохраняется.

### 3.2. Audio focus, звонок и ducking (high/medium)

Дефекты: `AndroidAudioPlaybackSession.cs:206` (не сбрасывается `_focusLost`), `:557`/`:447`
(`LossTransientCanDuck` — полная пауза, `SetWillPauseWhenDucked(true)`), `:223` (рассинхронизация
attention при отказе focus/звонке), `:376` (lock вокруг блокирующего `AudioTrack.Write`).

Требования:
1. `SetAttention(bool)` — идемпотентное абсолютное желаемое состояние. При `false` focus
   освобождается, `_focusLost` сбрасывается, вывод возобновляется (если не звонок). При `true`
   запрашивается `AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK`; `SetWillPauseWhenDucked(false)`.
2. `LossTransientCanDuck` не ставит воспроизведение на паузу: радионяня остаётся слышимой, при
   необходимости снижается собственная громкость (duck) с последующим восстановлением на `Gain`.
   `Loss`/`LossTransient` и телефонный звонок (`AudioManager.Mode` Ringtone/InCall/InCommunication)
   по-прежнему переводят вывод в паузу с отбрасыванием устаревших кадров.
3. Если фокус не выдан (занят звонком/другим приложением) или идёт звонок, желаемое attention не
   теряется: адаптер повторяет запрос не чаще 1 раза в секунду и после окончания звонка, пока
   координатор сообщает `attention = true`; координатор не остаётся в рассинхроне с адаптером.
4. Audio-focus callback не блокируется на `_trackGate` и не ждёт блокирующую запись: callback
   только выставляет атомарные флаги; `Pause`/`Flush`/`Play`/изменение громкости и запись
   выполняются в writer loop/координаторе. Lock не удерживается на время блокирующего
   `AudioTrack.Write` (использовать non-blocking write/короткие чанки с проверкой флагов и
   отмены), чтобы `Stop`/звонок не могли вызвать ANR.
5. `StopAsync`/`DisposeAsync` остаются идемпотентными и завершаются за `StopTimeout`; после
   остановки вызовы `WriteAsync`/`SetAttention` не бросают неожиданных исключений и не трогают
   освобождённые ресурсы.
6. Проверка: сборка `Platform.Android`, architecture tests, новый тест/проверка контракта
   port-а (attention/восстановление), device-checklist для звонка/наушников/BT/сторонних плееров.

### 3.3. Терминальные ошибки восстановления и ресурсы (medium/low)

Дефекты: `MonitoringMediaCoordinator.cs:1232`/`:1537` игнорируют код ошибки `StartAsync`;
`:1269`/`:1309`/`:1682` накапливают `pendingReleases`; `AudioLevelOptions.cs:34` пропускает
`-Infinity`; `MonitoringMediaCoordinator.cs:2834+` молча глотают ошибки очистки.

Требования:
1. В циклах восстановления capture/playback ошибка `StartAsync` проверяется через
   `IsRecoverableAudioFailure`: ретраить только `CaptureUnavailable`/`PlaybackUnavailable`/
   `AdapterFailed`; `CapturePermissionDenied`/`BufferUnavailable`/`InvalidState` и прочие
   не-recoverable ведут к терминальному `Failed` с типизированной ошибкой в снимке (не
   бесконечный `Degraded`). Добавить `AttemptKind.TerminalFailure` (или эквивалент) и тесты.
2. `pendingReleases` не растёт бесконечно: удалять завершённые задачи/освобождать ресурсы по
   мере завершения; добавить тест с несколькими последовательными сбоями.
3. `AudioLevelOptions` отвергает `NaN`, `±Infinity` и порог > 0 (`double.IsFinite`);
   `QuietThresholdDb` ниже `LoudThresholdDb`; обновить `AudioLevelOptionsTests` и
   `DECISIONS.md` (осознанное изменение ранее зафиксированного контракта `-Infinity`).
4. Ошибки best-effort очистки не глотать молча: добавить необязательный наблюдатель
   (`Action<Exception>? cleanupFailureObserver` или эквивалент) с вызовом из `TryStopAsync`/
   `ReleaseAsync`/`ReleaseTransportAsync`, подключить в composition root к безопасному логу только
   типа исключения; тест на вызов наблюдателя. Поведение остановки остаётся best-effort.

### 3.4. Гистерезис детектора громкости (medium)

Дефекты: в fix-ветке `QuietThresholdDb` объявлен, но не используется
(`AudioLevelDetector.cs:44`); в gold-ветке `QuietThresholdDb` удалён из `AudioLevelOptions.cs`,
при этом принятая спека §2.2 требует порог выхода и гистерезис.

Требование (единый контракт для обеих веток):
1. Вернуть/сохранить `QuietThresholdDb` (по умолчанию −38 dBFS, ниже `LoudThresholdDb`) и
   реализовать гистерезис: вход — `>= LoudThresholdDb` не менее `AttackFrames` подряд;
   удержание — `HoldFrames`; пока уровень `>= QuietThresholdDb`, attention не снимается
   (промежуточный уровень −38…−30 dBFS не гасит и не обнуляет удержание); выход — после
   `HoldFrames` подряд ниже `QuietThresholdDb`. `HoldFrames = 0` и `AttackFrames` сохраняют
   текущую семантику.
2. Тесты: активный attention + промежуточные кадры (например амплитуда 700, ≈ −33 dBFS) —
   attention остаётся true дольше `HoldFrames`; затем тишина — снимается через `HoldFrames`;
   прежние сценарии атаки/hold/повторного включения остаются зелёными.
3. Индикатор `LevelPercent` (gold) не меняет семантику; спека остаётся источником правды.

### 3.5. Foreground service, тревога Parent и UI (high/medium/low)

Дефекты: `MonitoringForegroundService.cs:656` (ack после перезапуска сервиса), `:225` (гонка
старта), `:397` (dispose CTS + неожидаемый `_mediaLifetime`), `:459` (фоновый поток для
Android API/подписчиков), `:597`+manifest (нет `VIBRATE`), `:61` coordinator/UI 1 Гц,
`MonitoringActivity.cs:101` (`async void` + OCE), `:280` (UI после «Понял»),
`DiagnosticsReportBuilder.cs:52` (enum-имя), `MonitoringForegroundService.cs:47` (строки).

Требования:
1. **Acknowledge тревоги идемпотентен**: action `ALARM_ACKNOWLEDGE` всегда снимает
   alarm-уведомление и останавливает звук, если тревога в текущем процессе не активна/уже
   подтверждена (stale PendingIntent после перезапуска сервиса), и не убивает новую активную
   тревогу (если политика активна — `Cancel`, политика сбрасывается штатно). Если сервис был
   запущен только этим action (не foreground/не привязан), вызвать `StopSelf(startId)`, чтобы не
   оставлять фоновый сервис. Добавить unit-тест политики и (где возможно) тест/проверку
   сценария.
2. **Сериализация старта/стопа**: `StartMediaSession` атомарно (под одним lock) проверяет
   активный/стартующий сеанс и не запускает второй при повторном `ActionStart`, пока идёт
   `CreateAsync`; CTS освобождается в `finally` задачи старта после её завершения, а не в
   `StopMediaSession` во время работы; `_mediaLifetime` наблюдается (без fire-and-forget и без
   перезаписи потерянных задач); `StopMediaSession`/`OnDestroy` отменяют и дожидаются/наблюдают
   завершение best-effort с безопасным логом типа ошибки.
3. **Потокобезопасность Android API**: обновления уведомления, alarm-политики, запуск
   `Ringtone`/`Handler` и вызов `SnapshotChanged` выполняются на главном Looper (например,
   `Handler(Looper.MainLooper)` post) либо строго в main-thread контексте; вызов подписчиков
   защищён try/catch с безопасным логом; события после `OnDestroy` не публикуются.
4. **Вибрация**: добавить `android.permission.VIBRATE` в `AndroidManifest.xml` и в ожидаемый
   список `AndroidManifestTests` (осознанное расширение guard-теста), либо убрать
   `EnableVibration(true)` и обещание вибрации; выбранный вариант зафиксировать в
   `DECISIONS.md`.
5. **Индикатор уровня**: публиковать throttled-снимок с `AudioLevelPercent` не реже ~10 Гц
   (отдельный период/таймер, не 1-секундный live-refresh), не создавая нагрузку на UI и не
   ломая контракт `MediaSessionSnapshot`; тест: при кадрах уровень публикуется до истечения 1 с,
   после Stop — не публикуется.
6. **UI ack**: после «Понял» статус/уведомление не должны продолжать утверждать активную
   тревогу: либо добавить acknowledged-состояние в `ForegroundSessionSnapshot`/уведомление,
   либо явно сбрасывать отображаемый alarm-статус после подтверждения; покрыть тестом
   Application/ресурсов или явно отметить platform-only сценарий.
7. **MonitoringActivity**: `ExecuteAsync`/`InitializeAsync` ловят `OperationCanceledException`
   (или обработчики не используют `async void` без try/catch), отмена `_lifetime` в `OnDestroy`
   не приводит к необработанному исключению UI-потока; сохранить логирование только типа
   исключения.
8. **Диагностика и строки**: в `DiagnosticsReportBuilder` роль выводится по-русски
   («Ребёнок»/«Родитель»), тест обновлён; пользовательские строки уведомлений/тревоги
   вынести в ресурсы App и передавать в сервис через composition root/провайдер строк либо
   зафиксировать платформенное ограничение в `DECISIONS.md` и убрать дублирование, насколько
   возможно; новые строки — в `strings.xml`.

## 4. Критерии приёмки

1. Все находки отчёта закрыты или явно переведены в owner-gated/device-only с записью в
   `DECISIONS.md`; ни одна не удалена из отчёта без исправления/решения.
2. Новые регрессионные тесты сначала падают на текущем коде, затем проходят; существующие
   поведенческие тесты не ослаблены; изменения контрактов (`-Infinity`, `VIBRATE`,
   `QuietThresholdDb`) отражены в тестах и `DECISIONS.md`.
3. `dotnet build BabyMonitor.slnx -c Release` — 0 warnings/0 errors; все тесты зелёные
   (Application/Domain/Infrastructure/Architecture, включая обновлённые guard-тесты);
   `dotnet format --verify-no-changes`; `dotnet list ... package --vulnerable` — чисто;
   `git diff --check` чист.
4. Android-проект компилируется (в доступном окружении — если Android workload недоступен,
   честно зафиксировать, что не проверялось); architecture tests не нарушены.
5. Обновлены `CHANGELOG.md`, активный `TASK.md` (фактический вывод команд, `Одобрение плана:`),
   при необходимости `DECISIONS.md` и device-checklist; коммиты и push в `feature/gold-standard`
   после каждого завершённого шага плана.
6. Device-only чеклист (не утверждать выполненным без прогона): звонок на Parent и Child во
   время `MediaFlowing` (связь не рвётся, звук возвращается), звонок при старте playback,
   музыка/аудиокнига (тихий шум не duck-ит, плач duck-ит, возврат громкости), `LossTransientCanDuck`,
   наушники/Bluetooth, тревога Parent (экран выключен, Doze, DND, «Понял» после kill сервиса),
   Android 13+ notifications, Android 14+ FGS, edge-to-edge/тёмная тема/TalkBack.

## 5. Риски и решения

- **Android focus/ducking непредсказуем на OEM**: unit-тестами не покрывается; минимизировать
  состояние, добавить device-чеклист и безопасные логи типов ошибок; не заявлять PASS без
  устройства.
- **Изменение lock/записи AudioTrack**: риск регрессии Stop/underurn; покрыть Stop-таймаутом,
  сохранить bounded-буфер и идемпотентность, проверить на устройстве.
- **Восстановление гистерезиса в gold**: конфликт с phase1/phase2 изменениями детектора
  (`LevelPercent`); реализовывать поверх текущего `LevelPercent`, не откатывая индикатор.
- **Main-thread marshaling в сервисе**: не блокировать main Looper ожиданием координатора;
  публиковать только короткие операции/снимки, тяжёлое — как сейчас в фоне.
- **Строковые ресурсы для Platform.Android**: если доступ к App-ресурсам невозможен без
  изменения слоёв, зафиксировать ограничение и централизовать строки, не протаскивая
  Android-контекст в Application.
