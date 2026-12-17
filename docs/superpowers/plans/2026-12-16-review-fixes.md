# План исправления находок ревью (2026-12-16)

**Спека:** `docs/superpowers/specs/2026-12-16-review-fixes-design.md`
**Отчёт-источник:** `review-findings-call-ducking-gold-standard.md`
**Ветка/дерево:** `feature/gold-standard` (worktree `baby-monitor-gold-standard`); она содержит
код `fix/call-ducking` (база `49477b2`). Если владелец потребует hotfix для v0.6.x — отдельным
решением cherry-pick общих фиксов в `fix/call-ducking`.
**Одобрение:** до начала кода в активном `TASK` должна быть заполнена строка
`Одобрение плана:` (AGENTS.md триггер 3). Правка плана/спеки одобрением не является.

## Шаг 0. Подготовка

- Создать/обновить активный `TASK.md` (или новый бланк) со ссылками на спеку и план; получить
  `Одобрение плана:` владельца.
- Зафиксировать в `DECISIONS.md` решения: целевая ветка `feature/gold-standard`; осознанное
  изменение контракта `AudioLevelOptions` (`−Infinity` теперь ошибка); возврат
  `QuietThresholdDb`/гистерезиса; вариант с `VIBRATE` (добавить permission или убрать
  вибрацию); судьба строк Platform.Android.
- Раздать реализацию субагентам по AGENTS: тесты (падающие) → код → независимое ревью.

## Шаг 1. Падающие тесты Application (тестер)

Файлы:
- `tests/BabyMonitor.Application.Tests/Media/AudioLevelDetectorTests.cs`
- `tests/BabyMonitor.Application.Tests/Media/AudioLevelOptionsTests.cs`
- `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`

Добавить/обновить до реализации:
1. Гистерезис: после 3 громких кадров промежуточные кадры (амплитуда 700, ≈ −33 dBFS) не снимают
   attention дольше `HoldFrames`; тишина снимает ровно через `HoldFrames`; повтор прежних
   сценариев атаки/одиночного щелчка/повторного включения.
2. `AudioLevelOptions`: `QuietThresholdDb` по умолчанию −38, валидация `quiet < loud`, отказ на
   `NaN`/`±Infinity`/`> 0` для обоих порогов; заменить тест «−∞ допустима» на тест отказа
   (осознанное изменение контракта, отметка в `DECISIONS.md`).
3. Parent recovery при потоке кадров: `PlaybackUnavailable`/`IOException`, кадры каждые 20 мс
   fake-time — playback пересоздаётся за 500–1000 мс и пишет кадр; тест должен падать на
   текущем `Task.Delay`-коде.
4. Терминальные ошибки в циклах восстановления: `CapturePermissionDenied`/`BufferUnavailable`/
   `InvalidState` из `StartAsync` в media loop дают терминальный `Failed` с typed-ошибкой, а не
   бесконечный `Degraded`; recoverable ошибки продолжают ретраиться.
5. Нет дублирующего `PublishMediaFlowing`/лишнего события после первого кадра (parent и child).
6. `pendingReleases`: несколько последовательных сбоев capture/playback — число задач/ресурсов
   не растёт бесконечно (или освобождение происходит по ходу цикла).
7. Cleanup observer: ошибка `StopAsync`/`DisposeAsync` адаптера доходит до наблюдателя, не
   ломая остановку и не подменяя исход сессии.
8. Индикатор уровня (gold): при кадрах с уровнем снимок с `AudioLevelPercent` приходит раньше
   чем через 1 с; после Stop уровень не публикуется/сбрасывается.
9. `AudioLevelOptionsTests`/`AndroidManifestTests` обновить под выбранные решения (VIBRATE,
   строки, роль в диагностике — если применимо к Application-тестам).

Зафиксировать вывод падающего прогона (workdir SDK 11, см. `TASK.md`).

## Шаг 2. Application: детектор, координатор, очистка (писатель)

Файлы:
- `src/BabyMonitor.Application/Media/AudioLevelOptions.cs`
- `src/BabyMonitor.Application/Media/AudioLevelDetector.cs`
- `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs`
- `src/BabyMonitor.Application/Diagnostics/DiagnosticsReportBuilder.cs` (роль по-русски)
- composition root `src/BabyMonitor.App/Composition/*` (подключить cleanup observer, если он
  принят)

Работы:
1. `AudioLevelOptions`: вернуть `QuietThresholdDb` (−38 default), валидация finite + `quiet <
   loud`; `AudioLevelDetector.Process`: вход по loud/attack, удержание по hold, выход только после
   `HoldFrames` подряд ниже quiet; промежуточный уровень не сбрасывает attention; `LevelPercent`
   сохранить.
2. `MonitoringMediaCoordinator`:
   - parent loop: единый `nextPlaybackRetryAt` + один переиспользуемый retry-таск (не создавать
     `Task.Delay` на каждый кадр); ретрай не чаще 500 мс независимо от потока кадров;
     `audioDegraded` сбрасывать в обеих ветках; attention восстанавливать на новом playback
     (уже есть `SetAttention(true)`, проверить после исправления состояния адаптера);
   - child/parent recovery: проверять `StartAsync` через `IsRecoverableAudioFailure`; добавить
     `AttemptKind.TerminalFailure` (или эквивалент) и обработку в `RunSessionAsync` →
     терминальный `Failed` с исходной ошибкой; не расходовать reconnect-попытки на
     не-recoverable отказ;
   - `pendingReleases`: чистить завершённые задачи/освобождать по ходу цикла, не копить до конца
     попытки;
   - cleanup: добавить необязательный наблюдатель ошибок `StopAsync`/`DisposeAsync`/
     `CloseAsync` (тип исключения без PII) и вызывать его вместо пустого `catch`; поведение
     best-effort сохранить; `ReleaseAsync` не бросать наружу;
   - индикатор уровня: публиковать `AudioLevelPercent` с отдельным throttled-периодом (~10 Гц,
     через `TimeProvider`), не привязываясь к 1-секундному live-refresh; гасить после Stop/
     terminal; не плодить события без изменения уровня (если возможно).
3. `DiagnosticsReportBuilder`: роль «Ребёнок»/«Родитель» вместо `role.ToString()`, обновить
   тесты; остальные поля/приватность не менять.
4. Прогнать Application-тесты; коммит и push в `feature/gold-standard`.

## Шаг 3. Android playback: focus, звонок, ducking, lock (писатель)

Файл: `src/BabyMonitor.Platform.Android/Audio/AndroidAudioPlaybackSession.cs` (при необходимости
выделить чистый тестируемый helper состояния в Platform/Application без Android-типов).

Работы:
1. Ввести явное состояние: `attentionDesired`/`attentionActive`/`focusLost`/`callPaused`;
   `SetAttention(bool)` — абсолютное идемпотентное желаемое состояние:
   - `false`: сбросить desire, освободить focus, сбросить `_focusLost`, возобновить вывод, если не
     звонок;
   - `true`: запросить `AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK` с `SetWillPauseWhenDucked(false)`;
     при отказе/звонке сохранить desire и повторять запрос (не чаще 1 раз/с и после окончания
     звонка), не терять состояние при ошибке.
2. `OnAudioFocusChanged`: `LossTransientCanDuck` → снизить собственную громкость (duck), не
   ставить на паузу; `Gain` → восстановить громкость/снять `_focusLost`; `Loss`/`LossTransient`
   → пауза. Звонок по `AudioManager.Mode` — пауза/возобновление, после звонка восстановить
   желаемый attention.
3. Убрать блокировки: focus callback только атомарно выставляет флаги; `Pause`/`Flush`/`Play`/
   громкость и запись — в writer loop/координаторе; не держать `_trackGate` на время блокирующего
   `AudioTrack.Write` (non-blocking write/короткие чанки с проверкой флагов и отмены), чтобы
   Stop/звонок не зависали.
4. `StopAsync`/`DisposeAsync`: идемпотентность, таймаут, отсутствие обращений к освобождённым
   ресурсам, безопасные логи только типов ошибок (без PCM).
5. Проверка: сборка Platform.Android/available build, architecture tests; добавить/обновить
   unit-тест на выделенный state-helper, если он появится. Device-проверки — в чеклист, не
   объявлять выполненными. Коммит и push.

## Шаг 4. Foreground service, alarm, manifest, UI (писатель)

Файлы:
- `src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs`
- `src/BabyMonitor.App/MonitoringActivity.cs`
- `src/BabyMonitor.App/AndroidManifest.xml`
- `src/BabyMonitor.App/Resources/values/strings.xml` и затронутые layouts (если нужно)
- `tests/BabyMonitor.Architecture.Tests/AndroidManifestTests.cs`
- при добавлении поля снимка — `ForegroundSessionSnapshot`/`MonitoringScreenModel` и их тесты

Работы:
1. Alarm acknowledge:
   - `AcknowledgeParentAlarm`: если политика активна → `Cancel` (снять звук/уведомление,
     сбросить состояние); если политика не активна (fresh service после `StopSelf`) →
     идемпотентно снять stale alarm-уведомление и звук; не трогать новую активную тревогу;
   - если сервис не foreground и запущен только action-ом acknowledge — `StopSelf(startId)`;
   - не оставлять UI/ongoing-уведомление в состоянии «Связь потеряна!» после «Понял»: добавить
     acknowledged-признак/обновление текста (minimum: обновить уведомление и статус Activity).
2. Старт/стоп media-сеанса:
   - атомарный guard старта под lock (флаг «стартует»/generation), повторный `ActionStart` не
     создаёт второй сеанс; CTS создаётся/освобождается в задаче старта (`finally` после
     завершения), а не в `StopMediaSession` во время работы;
   - `_mediaLifetime` наблюдать/не перезаписывать потерянные задачи; `StopMediaSession` и
     `OnDestroy` отменяют и корректно завершают/логируют тип ошибки, без блокировки UI-потока;
   - `RunMediaSessionAsync` при отмене/ошибке освобождает созданный сеанс и CTS.
3. Main Looper: обновления уведомления/политики/запуск Ringtone и `SnapshotChanged` выполнять
   через `Handler(Looper.MainLooper)` (короткие операции); вызов подписчиков в try/catch с
   безопасным логом; после `OnDestroy` не публиковать.
4. Manifest/вибрация: по решению из `DECISIONS.md` добавить `VIBRATE` в манифест и
   `ExpectedPermissions` (или убрать `EnableVibration`); проверить, что guard-тест отражает
   осознанное изменение, а не ослабление.
5. `MonitoringActivity`: в `ExecuteAsync`/`InitializeAsync` обрабатывать
   `OperationCanceledException` (не давать async void ронять UI при `OnDestroy`); логировать
   только тип исключения; сохранить поведение кнопок/рендера.
6. Строки: вынести новые/изменённые пользовательские строки тревоги/уведомлений в
   `strings.xml` и передавать в сервис/хост, либо централизовать и зафиксировать
   платформенное ограничение; убрать дубли, не добавляя Android/Context в Application.
7. Обновить/добавить тесты: политика alarm (ack на свежем сервисе/ stale intent),
   `MonitoringActivity`/снимок ack (если применимо), manifest guard, ресурсные guard-тесты;
   platform-only части проверить сборкой и device-чеклистом.
8. Коммит и push.

## Шаг 5. Документы, полный прогон, ревью

- Обновить `docs/superpowers/specs/2026-12-14-call-resilience-and-audio-ducking-design.md`:
  зафиксировать фактическую реализацию гистерезиса/edge cases (если поведение уточнено),
  статус и ссылку на эту спеку; обновить `CHANGELOG.md`, `DECISIONS.md`, активный `TASK.md`
  с фактическим выводом команд.
- Обновить `docs/operations/device-test-checklist-*` пунктами: звонок на Parent/Child при
  `MediaFlowing` и при старте playback; ducking музыки/аудиокниги; `LossTransientCanDuck`;
  alarm «Понял» после kill сервиса; Doze/DND/вибрация; индикатор уровня; тёмная тема/TalkBack.
- Команды (workdir SDK 11, путь к `BabyMonitor.slnx`):
  - `dotnet build BabyMonitor.slnx -c Release -v:q` — 0/0;
  - `dotnet test BabyMonitor.slnx --no-build -c Release -v:q` — все зелёные (обновить число
    тестов в `DECISIONS.md`/`CHANGELOG.md`);
  - `dotnet format` на копии без `global.json` — exit 0;
  - `dotnet list BabyMonitor.slnx package --vulnerable --include-transitive` — чисто;
  - `git diff --check`, `rg` по битой кодировке/секретам.
- Независимое ревью изменений (отдельный субагент) против отчёта и спеки; исправить замечания;
  финальный коммит и push в `feature/gold-standard`.
- В итоговом отчёте честно перечислить, что выполнено, что device-only и что не проверялось
  (Android/AAB/CI/device). Не объявлять device-сценарии выполненными без прогона.

## Порядок и зависимости

1. Шаг 0 → Шаг 1 (падающие тесты) → Шаг 2 (Application) — общие дефекты audio/ducking стихают.
2. Шаг 3 (Android playback) зависит от контракта `SetAttention` из Шага 2/3 спеки, но может
   идти параллельно после согласования контракта; сначала тесты/helper, потом код.
3. Шаг 4 (service/UI/manifest) зависит от Шага 2 по снимку/уровню; выполняется после него.
4. Шаг 5 — после всех шагов; каждый шаг завершается коммитом и push (требование владельца).
