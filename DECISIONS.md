# Решения

> Только дописывается. Принятое решение не редактируется: передумали — новый пункт
> со ссылкой на старый.

## Формат

```
## ГГГГ-ММ-ДД — <название>

**Что решили:** ...
**Почему:** причина, которая перевешивает остальные.
**Как реализовали:** файлы, классы, миграции.
**Что теперь нельзя:** чего это решение лишает.
```

---

## 2026-11-23 — Сценарии вынесены в отдельные бланки

**Что решили:** четыре бланка `TASK.md` — корневой (обычная правка) и по одному на сценарий:
разобраться, с нуля, приёмка. Общие файлы остаются в корне.

**Почему:** требования у сценариев разные. Разбор запрещает правки, задача с нуля требует вопросов
и спеки, приёмка — сначала выяснить состояние. Один общий бланк заставлял вычёркивать лишние поля
и провоцировал агента работать по инерции.

**Как реализовали:** ядро (цель, «что нельзя», прогресс, открытые вопросы) продублировано в каждом
бланке и заморожено — так человек заполняет один файл сверху вниз, а агент читает один файл.
Первая строка каждого бланка — `Сценарий:`, активен ровно один.

**Что теперь нельзя:** добавлять пятый сценарий, не убрав один из существующих.
Выносить общее ядро в отдельный файл — проверено, хуже: два открытых файла или ручное копирование.

---

## Пример

## 2026-11-20 — Схема на модуль вместо отдельной БД

**Что решили:** одна база, у каждого модуля своя схема. Между схемами не обращаемся.

**Почему:** Express ограничен 10 ГБ на базу, MSDTC нет. При этом модули должны выделяться в сервисы.

**Как реализовали:** свой `DbContext` на модуль, свои миграции, обращение к соседям только через Contracts.

**Что теперь нельзя:** делать JOIN между модулями и читать чужие таблицы напрямую.

---

## 2026-12-14 — Код ошибки отделён от пользовательского текста

**Что решили:** основной UI показывает только человеческое сообщение; технический код
остаётся на экране диагностики. Форматирование централизовано в
`BabyMonitor.Application.Results.UserErrorFormatter`.

**Почему:** строки вида `pairing.invalid_qr: QR повреждён` пугают пользователя и не помогают
ему; код нужен поддержке, а не родителю ночью. Это также убирает дублирование формата в
четырёх Activity.

**Как реализовали:** `ForUser` возвращает message/fallback без кода, `ForDiagnostics` —
`code: message`; строки `*_error_format` удалены, Activities переведены на форматтер.

**Что теперь нельзя:** добавлять в основной UI префикс технического кода или новую копию
формата ошибки в Activity.

---

## 2026-12-14 — Процессные документы хранятся в Git

**Что решили:** `AGENTS.md` — короткий процессный контракт («шесть триггеров»), подробный
гайд — `AGENTS_baby_monitor.md`; `backend.md`, `prompts.md`, `DECISIONS.md` и бланки
`01-разобраться`/`02-с-нуля`/`03-приёмка` коммитятся в репозиторий.

**Почему:** работу нужно продолжать на другой машине без потери правил, плана и одобрений.
Architecture-тест документации теперь проверяет маркеры процесса в `AGENTS.md` и ключевые
разделы в `AGENTS_baby_monitor.md`.

**Как реализовали:** файлы добавлены в Git; `AgentsDocumentationTests` обновлён под новую
структуру без ослабления проверок.

**Что теперь нельзя:** держать правила/план/одобрения только в локальной рабочей копии или
удалять подробный гайд без переноса его разделов.

---

## 2026-12-14 — Диагностика для поддержки без PII

**Что решили:** кнопка «Скопировать диагностику» собирает plain-text отчёт на устройстве и
кладёт в буфер обмена. Отчёт содержит роль, версию, состояние foreground/media, ошибку,
health, telemetry и число доверенных устройств; fingerprint, IP, sessionId, аудио и секреты
не включаются. Копирование доступно только после построенного snapshot.

**Почему:** без экспорта поддержка не может разобрать проблему по словам пользователя; при этом
диагностика не должна превращаться в канал утечки.

**Как реализовали:** `BabyMonitor.Application.Diagnostics.DiagnosticsReportBuilder` (чистый
текст, тесты), `DiagnosticsActivity` + `ClipboardManager`; guard на null snapshot.

**Что теперь нельзя:** добавлять в отчёт идентификаторы peer/IP/аудио или копировать заглушку до
первого Refresh.

---

## 2026-12-14 — Энергосбережение без нового permission

**Что решили:** карточка на экране мониторинга открывает системный экран
`IGNORE_BATTERY_OPTIMIZATION_SETTINGS`, при недоступности — карточку приложения. Новый
`REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` не запрашиваем.

**Почему:** на Huawei/Xiaomi foreground service может быть убит OEM-оптимизацией; пользователю
нужен путь в настройки, но dangerous/Play-sensitive permission ради этого не оправдан.

**Как реализовали:** `MonitoringActivity` + fallback `ACTION_APPLICATION_DETAILS_SETTINGS`;
при permission denied показывается кнопка «Открыть настройки приложения».

**Что теперь нельзя:** добавлять новые permission для battery guidance без отдельного ADR и
device-проверки.

---

## 2026-12-15 — Правила кода мобильного проекта в MOBILE.md

**Что решили:** правила кода и проверок для этого репозитория — `MOBILE.md`, основанный на
`AGENTS_baby_monitor.md` и `.specify/memory/constitution.md`. `AGENTS.md` ссылается на
`MOBILE.md`; `backend.md` остаётся историческим шаблоном микросервиса и не применяется.

**Почему:** `backend.md` описывает SQL Server/T-SQL, EF Core, IIS, Razor/WPF и Docker,
которых в Android-приложении нет. Его правила про nullable, `sealed`, async и тесты полезны,
но мобильные правила (жизненный цикл Android, permissions, foreground service, TalkBack,
приватность аудио) должны быть основным источником.

**Как реализовали:** создан `MOBILE.md`; обновлены `AGENTS.md`, `AgentsDocumentationTests`,
README; `backend.md` не изменялся и помечен как неприменимый в `AGENTS.md`.

**Что теперь нельзя:** требовать от агента чтения `backend.md` как обязательного правила кода
или переносить в проект SQL Server/EF/IIS/Razor/WPF-требования из него.

---

## 2026-12-15 — Встроенные анализаторы без AnalysisLevel=latest-recommended

**Что решили:** включить `EnableNETAnalyzers=true` и `EnforceCodeStyleInBuild=true`, но не
включать `AnalysisLevel=latest-recommended`; в CI и release добавить
`dotnet format BabyMonitor.slnx --verify-no-changes --no-restore`.

**Почему:** пробный build с `AnalysisLevel=latest-recommended` дал 58 ошибок (warnings as
errors), большинство из которых — ложные для конвенций проекта: CA1707 на русские имена
тестов с `_`, CA1716/CA1711/CA1000 на существующие `Error`/`*Permission`/`Result<T>`,
CA1068 на приватные методы с несколькими CancellationToken. Включать их без пользы для
мобильного качества нельзя. `EnforceCodeStyleInBuild` на текущем коде проходит чисто и
ловит расхождения `.editorconfig`.

**Как реализовали:** `Directory.Build.props` (+2 свойства), `ci.yml` и `release.yml`
(шаг `Check formatting` после Build), нормализованы BOM и порядок `using`.

**Что теперь нельзя:** включать `AnalysisLevel=latest-recommended` или отключать
`TreatWarningsAsErrors` без отдельного разбора и точечных исключений в `.editorconfig`.

---

## 2026-12-15 — Phase 2: границы инженерного стандарта

**Что решили:** Phase 2 не меняет поведение и не дробит крупные device-tested классы
(`MonitoringMediaCoordinator`, `QrCameraScanner`, `MonitoringForegroundService`,
`PairingActivity`); миграция `xunit 2.x → v3` и полная замена реальных `Task.Delay` в
таймерных тестах остаются отдельным техдолгом.

**Почему:** эти классы прошли device-проверки media/audio и требуют отдельного плана и
реального прогона; миграция тестового фреймворка не должна смешиваться с гигиеной сборки.
В Phase 2 важнее закрепить мобильные правила, включить format/анализаторы, убрать мёртвый
код и reflection из тестов, добавить guard'ы.

**Как реализовали:** 2.1 (правила/quality gates), 2.2 (код-гигиена), 2.3 (тесты/guard'ы),
2.4 (документы); build Release 0/0, 789 тестов, format clean, vuln scan чистый.

**Что теперь нельзя:** выдавать Phase 2 за разрешение менять media transport, pairing,
пороги attention или делать крупный рефакторинг ядра без отдельной спеки/плана и
device-прогона.

---

## 2026-12-16 — Актуальное число тестов (795/795) после Phase 3

**Что решили:** актуальное число тестов — **795/795**: +6 `StoreReadinessTests` (Phase 3),
Architecture — 110; Domain 48, Application 405, Infrastructure 232. Запись о 789 тестах
(2026-12-15, Phase 2) — историческая на момент Phase 2; она не переписывается.

**Почему:** добавление guard-тестов `StoreReadinessTests` увеличило общее число тестов с 789 до
795; актуальный gate — `dotnet build BabyMonitor.slnx -c Release` 0/0 и
`dotnet test --no-build -c Release` 795/795.

**Как реализовали:** guard-тесты `StoreReadinessTests` (6) и правки аудита соответствия
(`docs/superpowers/specs/2026-12-16-compliance-audit-fixes-design.md`,
`docs/superpowers/plans/2026-12-16-compliance-audit-fixes.md`).

**Что теперь нельзя:** ссылаться на 789 как на актуальное число тестов; переписывать историческую
запись Phase 2.
---

## 2026-12-16 — исправление находок ревью (feature/gold-standard)

**Что решили:** целевая ветка исправлений — feature/gold-standard (содержит fix/call-ducking
как предка 49477b2); hotfix для v0.6.x при отдельном требовании владельца — cherry-pick.
Восстанавливаем QuietThresholdDb (−38 dBFS) и гистерезис детектора поверх текущего
LevelPercent; AudioLevelOptions отвергает NaN/±Infinity/порог > 0 (ранее зафиксированный
контракт −Infinity признан ошибочным). Для вибрации тревоги Parent добавляем
android.permission.VIBRATE в манифест и expected-список guard-теста (осознанное расширение).
Строки UI/уведомлений по возможности передаём из ресурсов App; платформенное ограничение
Platform.Android (доступ к ресурсам App) фиксируем явно, если не решается без протаскивания
Android-контекста в Application. Ошибки best-effort очистки координатора наблюдаем через
необязательный cleanupFailureObserver без изменения исхода сессии.

**Почему:** исправляем блокеры восстановления playback/фокуса и watchdog-контракты, найденные
ревью; ошибочный контракт −Infinity и отсутствие порога выхода противоречат спеке §2.2;
вибрация канала тревоги без VIBRATE не работает.

**Как реализовали:** см. docs/superpowers/specs/2026-12-16-review-fixes-design.md и
docs/superpowers/plans/2026-12-16-review-fixes.md.

**Что теперь нельзя:** молча менять пороги attention/контракты тестов без записи в DECISIONS;
добавлять permissions без обновления guard-теста и обоснования.
**Дополнение 2026-12-16 (реализация):** строки уведомлений/тревоги MonitoringForegroundService
остаются константами в Platform.Android — у сервиса нет доступа к Resources/values/strings.xml
проекта App без протаскивания Android-контекста/ресурсов в Application; платформенное ограничение
зафиксировано здесь, пользовательские строки App/Activity — в strings.xml. Все тесты после
исправлений: 810/810 (Domain 48, Architecture 110, Infrastructure 232, Application 420).


**Дополнение 2026-12-16 (финализация после повторного ревью):** по замечаниям ревью доработаны:
stale-завершения `RunMediaSessionAsync` (проверка поколения перед публикацией Failed/Running,
освобождение созданного сеанса в catch/failure через `ReleaseOwnedSessionAsync`, ожидание
предыдущей `_mediaLifetime` перед новым стартом); `AcknowledgeParentAlarm` при `None` в
живом foreground-сервисе не трогает звук/уведомление, а на не-foreground сервисе снимает stale
alarm-уведомление, звук и вызывает `StopSelf(startId)`; запись `AudioTrack` переведена на
`WriteMode.NonBlocking` с коротким `_trackGate` на вызов и паузой 5 мс при заполненном
буфере; не-recoverable ошибки `ReadAsync` capture и `WriteAsync` playback дают терминальный
`Failed`. Добавлены тесты: non-recoverable ReadAsync/WriteAsync → terminal Failed (2) и
stale/повторный ack политики (2). Актуальный прогон: build Release 0/0, тесты **814/814**
(Domain 48, Architecture 110, Infrastructure 232, Application 424); `dotnet format
--verify-no-changes` на копии без `global.json` — exit 0; `dotnet list package --vulnerable
--include-transitive` — уязвимых пакетов нет.

## 2026-12-16 — «Семейный продукт» и разделение с Store-этапом

**Что решили:** по решению владельца («давай разделим, сейчас реализуем и фиксируем везде
реализацию "Семейный продукт", а затем уже стор») сначала закрываем семейные инженерные и
UI/UX-находки аудита `store-readiness-audit-2026-12-16.md` (разделы 1–2), а Store-находки
(раздел 3) выносим в отдельный следующий этап. Реализовано: ack тревоги Parent на экране
через `IForegroundSessionHost.AcknowledgeParentAlarmAsync` → action сервиса; диалог
подтверждения Stop; assertive live-region тревоги; статус `IsIgnoringBatteryOptimizations`
без новых permissions; KeepScreenOn в `SharedPreferences` `babymonitor_ui/keep_screen_on`;
WindowInsets helper для API 30+ (на 35+ edge-to-edge принудительный, вызов
`SetDecorFitsSystemWindows` не нужен) и `windowLightNavigationBar` через values-v27/night-v27;
пошаговые подсказки Pairing; человекочитаемые ошибки диагностики; русские строки;
NSD bounded Stop/Dispose и общий executor; QR throttle 10 Гц; AudioRecord zero-read pause/fault;
AudioTrack adaptive backoff; откат частичной регистрации connectivity; host disposed guard;
cleanup observer для `MonitoringMediaSession`; удаление APK обновления на всех путях; строки
App-сообщений в `strings.xml`.

**Почему:** семейный продукт должен быть предсказуемым в ночном использовании и не оставлять
пользователя один на один с тревогой/остановом/настройками батареи; инженерные правки снижают
риск зависаний, busy-spin, утечек ресурсов и лишнего расхода батареи до выхода в Store.

**Как реализовали:** `docs/superpowers/specs/2026-12-16-family-product-design.md`,
`docs/superpowers/plans/2026-12-16-family-product.md`; тесты Application/Architecture
(836/836 на 2026-12-16), platform-only изменения проверены сборкой и вынесены в device-checklist §G.
Ревью-доработки 2026-12-16: ack через binder/`EnsureBoundAsync` (не `StartService` из фона),
локальный ack-снимок в `MonitoringScreenModel` (`ForegroundSessionSnapshot` получил `init`-свойства
для `with`), bounded NSD Stop с повторным ожиданием lock, освобождение `NsdServiceInfo`,
Connectivity-флаги под `_gate`, один IME-отступ (`AdjustNothing` на API 30+ при `AdjustResize` для
API < 30), `installNotCompletedMessage` обязателен, частичное освобождение ресурсов в
`MediaSessionFactory`.

**Что теперь нельзя:** смешивать Store-документы/флейвор/листинг с семейным этапом и объявлять
Store-готовность; менять пороги attention, роли, transport/pairing или добавлять permissions
без отдельного решения; заявлять device-прогон новых функций без реального прогона.

**Отложено осознанно:** крупный рефакторинг `MonitoringMediaCoordinator`; изменение
`ReconnectPolicy.MaxAttempts`; смена audio source/адаптивный Opus без device-замеров; выбор
нескольких trusted peer и локальный индикатор Child; английская локализация; все Store-пункты
раздела 3 аудита (выбор магазина, store-флейвор без `REQUEST_INSTALL_PACKAGES`/updater,
юридические документы/URL/контакты, ассеты, Play-декларации, closed testing, 16 KB/bundletool,
лицензия SIPSorcery, полная device-матрица).

---

## 2026-12-16 — Оффлайн-нейродетектор плача: OnnxRuntime 1.22.1 и модель YAMNet INT8

**Что решили:** встроить в APK оффлайн-модель YAMNet (Apache-2.0) в ONNX, квантованную в INT8
(cry_yamnet_int8.onnx, 4 981 490 байт, SHA-256 dfd1982cc29ca31248493185f070b096aa3e913e2f1b2fd3bbd99758b7c399d0),
и таблицу меток AudioSet (cry_labels.txt, 521 класс, индекс Baby cry, infant cry = 20, берётся из
меток). Инференс — Microsoft.ML.OnnxRuntime 1.22.1 (MIT, единственный разрешённый D12/D14 пакет),
нативные библиотеки Android/win-x64 входят в пакет; в 1.22.1 исправлено выравнивание 16 КБ
libonnxruntime4j_jni.so (в 1.20.1 — XA0141). Проверка dotnet list ... package --vulnerable
--include-transitive — уязвимостей нет. Модель загружается из asset через AssetManager без сети;
PCM 48 кГц → 16 кГц (FIR, децимация 3:1), анализ раз в 200 мс в фоновой задаче; пороги подтверждения
по пресетам чувствительности; при ошибке/выключенном тумблере — DSP-fallback.

**Почему:** прямое требование владельца (D14) снизить ложные ducking от ТВ/речи/шума, сохранив
работу в авиарежиме без облака и записи звука.

**Как реализовали:** docs/product/cry-model-card.md, THIRD-PARTY-NOTICES.md,
src/BabyMonitor.App/Composition/CryModelAssets.cs, MediaSessionFactory.cs,
src/BabyMonitor.Infrastructure/Audio/OnnxCryClassifier.cs (OnnxCryModelContract),
src/BabyMonitor.Application/Media/{CryAttentionPolicy,CryDetector,Pcm48kTo16kResampler}.cs,
MonitoringMediaCoordinator.cs, AudioSensitivityPreset.cs (GetCryThresholds), тесты
Cry*Tests, OnnxCryClassifierTests, CryModelAssetTests.

**Что теперь нельзя:** загружать модель из сети или из файловой системы вне APK; логировать или
сохранять PCM; менять контракт модели без обновления SHA-256 в CryModelAssets и модели-карты;
менять версию OnnxRuntime без повторной проверки лицензии/уязвимостей/16 КБ.

**Ограничение:** метрики на отложенном наборе (recall ≥ 0.85, ложные ≤ 5% окон) в окружении
сборки не измерены — санити-проверки в модели-карте; включение по умолчанию и калибровка — за
владельцем.

---

## 2026-12-16 — Конфигурируемый audio source захвата (F09)

**Что решили:** ввести в Application enum `AudioCaptureProfile { VoiceCommunication = 0,
Microphone = 1 }` и свойство `AudioCaptureOptions.Profile` (параметр конструктора `profile`,
по умолчанию `VoiceCommunication`); невалидное значение enum отклоняется
`ArgumentOutOfRangeException`. `Platform.Android.AndroidAudioCapture` при `StartAsync` выводит
`AudioSource` из `options.Profile` (`VoiceCommunication` → `AudioSource.VoiceCommunication`,
`Microphone` → `AudioSource.Mic` — имя члена в Android-биндах), сохраняя явный override
`AudioSource? audioSourceOverride = null` в конструкторе для тестов и будущего.

**Почему:** аудит F09 — VoiceCommunication включает AEC/NS/AGC на части устройств, но не был
сравнен с Microphone/UNPROCESSED; по D12 смена audio source без device-замеров запрещена.
Конфигурация делает профиль измеряемой настройкой без изменения поведения по умолчанию.

**Как реализовали:** `src/BabyMonitor.Application/Abstractions/Audio/AudioCaptureProfile.cs`,
`AudioCaptureOptions.cs`, `AndroidAudioCapture.cs`; тесты `AudioCaptureOptionsTests`
(Application), запись F09 в `docs/operations/device-test-checklist-v0.3.0.md` §H.

**Что теперь нельзя:** менять профиль по умолчанию (`VoiceCommunication`) без device-замеров и
решения владельца; логировать или сохранять PCM; добавлять в Application Android-типы.

**Ограничение:** device-сравнение профилей не выполнялось — замер в чеклисте, статус not run.

---

## 2026-12-16 — Тестируемость Android-адаптеров без раннера (D12)

**Что решили:** чистую логику Android-обвязки выносим в тестируемые helper-классы
Application/Infrastructure и покрываем unit-тестами; Android-раннеры тестов и новые NuGet
(кроме разрешённого D14 `Microsoft.ML.OnnxRuntime`) не добавляем. В Task 11 thottling
декодирования QR вынесен из `QrCameraScanner` в `BabyMonitor.Application.Pairing.DecodeThrottle`
(`DecodeThrottle(TimeSpan minInterval)`, `bool TryAcquire(long nowMilliseconds)`, `void Reset()`;
первый вызов `true`, далее `true` только если `now - last >= interval`, `Reset` сбрасывает),
состояние — через `Interlocked`. `QrCameraScanner` сохраняет `DecodeThrottleMilliseconds = 100`
как значение интервала и вызывает helper; поле `_lastDecodeAtMilliseconds`/метод `ShouldDecodeNow`
удалены. Architecture-тесты покрывают расположение helper-класса и его теста и то, что сканер
использует helper (без инлайн-throttling).

**Почему:** аудит F05 — Android-адаптеры без раннера не тестировались; раннер/эмулятор и новые
пакеты в CI дороже и хрупче, чем вынос чистой логики в тестируемый слой. Throttling — чистая
политика по времени, unit-тесты дают детерминированное покрытие без камеры.

**Как реализовали:** `src/BabyMonitor.Application/Pairing/DecodeThrottle.cs`,
`tests/BabyMonitor.Application.Tests/Pairing/DecodeThrottleTests.cs`,
`src/BabyMonitor.Platform.Android/Qr/QrCameraScanner.cs`,
`tests/BabyMonitor.Architecture.Tests/SolutionStructureTests.cs`; запись в спеку
`2026-12-16-family-product-gold-audit.md` (D12).

**Что теперь нельзя:** возвращать инлайн-throttling в `QrCameraScanner`; добавлять Android-раннер
тестов или NuGet-пакеты без отдельного решения владельца (кроме разрешённого D14).

---

## 2026-12-17 — «Семейный продукт — золотой стандарт»: решения D1–D14 (сводка по аудиту F01–F43)

**Что решили:** по итогам аудита `family-product-audit-2026-12-16.md` приняты и реализованы
решения D1–D14 (полный текст — `docs/superpowers/specs/2026-12-16-family-product-gold-audit.md`
§3; частично уже записаны выше — D12, D14, F09). Сводка для трассировки:

- **D1 (F11, F12).** Установленная сессия отличена от первичного старта:
  `established = MediaFlowing || (connectedThisRun && SessionLost)`. Для установленной сессии
  потеря сети/heartbeat/media даёт `Degraded`/`Reconnecting` и бесконечные повторные попытки
  с backoff и cap 30 с до явного `Stop`; ожидание LAN-сети не ограничено 60 с и не расходует
  `MaxNetworkLossRetries`. Первичный старт сохраняет `MaxAttempts` и fast-fail.
  `ReconnectPolicy.GetReconnectDelay(int attempt)` считает задержку с `Math.Min(attempt, MaxAttempts)`
  без верхнего предела числа попыток; `CanAttempt`/`GetDelay` не изменились.
- **D2 (F03).** Первый медиакадр: первичная попытка — `MediaTimeout` (2 с), reconnect —
  `ReconnectFirstFrameTimeout` (8 с); отсчёт от `PublishConnected()` соответствующей попытки
  (`MediaSessionWatchdog`).
- **D3 (F02).** `AudioRecoveryBackoff` (500 мс → 1 → 2 → 4 → 5 с cap), сброс после успешного старта
  capture/playback; больше не пересоздаёт `AudioRecord`/`AudioTrack` 2 раза в секунду во время
  звонка.
- **D4 (F07, F08).** Attention — по RMS-окну `AttackFrames` кадров (по умолчанию 10 = 200 мс) в dBFS;
  `LevelPercent` остаётся сглаженным peak-индикатором. Пороги по умолчанию −30/−38 dBFS
  (гистерезис 8 дБ); выход — только после `HoldFrames` (75 = 1.5 с) подряд кадров ниже quiet;
  промежуточный кадр сбрасывает счётчик.
- **D5 (F41).** `TrustedPeerSelector.Select(devices, localRole)`: 0 подходящих → `NoTrustedPeer`,
  >1 → `MultipleTrustedPeers` (`media.multiple_trusted_peers`), ровно 1 → успех без зависимости
  от `PairedAt`; `MediaSessionFactory` маппит ошибку в `media_session_no_trusted_peer` /
  `media_session_multiple_trusted_peers`. Молчаливый выбор последнего peer запрещён.
- **D6 (F18).** Alarm-канал: `SetBypassDnd(true)` только при выданном `AccessNotificationPolicy`
  (манифест `ACCESS_NOTIFICATION_POLICY`); full-screen intent (`USE_FULL_SCREEN_INTENT`) —
  только при `CanUseFullScreenIntent()` (API 34+), иначе high-importance heads-up; карточки
  Parent «Тревога в тихом режиме» и «Тревога на заблокированном экране» со статусом и кнопкой в
  системные настройки (`AndroidNotificationPolicyAccess`). Проверка — device (API 24–36).
- **D7 (F23).** Ночной режим — чекбокс «Ночью приглушать экран» (`dim_screen` в `babymonitor_ui`),
  `ScreenBrightness = 0.15f`, восстановление прежней яркости в `OnPause`/`OnDestroy`.
- **D8 (F24).** Child получает локальный `AudioLevelPercent` (тот же детектор по захваченному PCM,
  только локальный снапшот, без передачи/записи звука) и показывает индикатор.
- **D9 (F34).** Одноразовый диалог «Проверьте звук» после первого успешного старта (флаг
  `sound_check_shown` в `babymonitor_ui`).
- **D10 (F35).** Строки `MonitoringForegroundService` и `AndroidForegroundSessionHost` — в
  `strings.xml` (`ForegroundStringKeys` + `AndroidStringResources.GetRequired` с резолвом по
  имени ресурса); Architecture-тест проверяет наличие всех ключей и отсутствие кириллических
  литералов в сервисе/хосте. Платформенное ограничение доступа сервиса к ресурсам App снято
  через `Resources.GetIdentifier(name, "string", PackageName)`.
- **D11 (F16).** `ReceivedAudioFrame.LostFramesBefore` (0..8) вычисляется `RtpSequenceTracker`;
  при разрыве RTP координатор сначала вызывает `IAudioCodec.Decode(..., decodeFec: true)`, затем
  обычный декод; битый/слишком длинный кадр пропускается (`DroppedFrames`) без `SessionLost`;
  `RecoveredFrames` — после успешного FEC-декода; поля добавлены в `MediaSessionTelemetry`.
- **D12 (F05, F15).** Android-раннеры тестов/эмулятор не добавляем: чистая логика вынесена в
  тестируемые helper-классы (`PlaybackFocusState`, `AudioRecoveryBackoff`, `DecodeThrottle`,
  `RtpSequenceTracker`, `TrustedPeerSelector`, `MediaSessionWatchdog`,
  `MediaSessionTelemetryState`, `PairingStepMapper`, `MainScreenModel`), Android-обвязка
  покрыта guard-тестами ресурсов/манифеста/исходников и device-чеклистом. В CI добавлен порог
  покрытия 60 % по строкам (ReportGenerator TextSummary, `dotnet tool`, не NuGet-пакет).
- **D13 (F07/F08/F10).** Пять пресетов чувствительности Parent (`Очень низкая` −24, `Низкая`
  −27, `Средняя` −30 по умолчанию, `Высокая` −33, `Очень высокая` −36 dBFS; quiet = loud − 8)
  и переключатель «Подстраиваться под фоновый шум» (по умолчанию включён): EMA фона по кадрам вне
  attention с шагом 0.02, `effectiveLoud = max(пресет, фон + 12 дБ)`, фон ограничен −60…−20 dBFS,
  сброс при новом старте, во время attention не обучается. Настройки — `babymonitor_ui`
  (`audio_sensitivity`, `audio_auto_calibrate`), применяются на лету через
  `IAudioDetectionSettings`/`UpdateOptions`.
- **D14 (оффлайн-нейродетектор плача).** Модель YAMNet INT8 ONNX (`cry_yamnet_int8.onnx`,
  4 981 490 байт, SHA-256 `dfd1982c…c399d0`, Apache-2.0) и карта меток AudioSet (`cry_labels.txt`,
  521 класс, `Baby cry, infant cry` = 20) вшиты в APK как assets; загрузка из локального asset-потока,
  без сети/облака/аккаунта; PCM обрабатывается только в RAM. Пакет `Microsoft.ML.OnnxRuntime` 1.22.1
  (MIT) — единственный новый NuGet, разрешённый владельцем (прямое указание отменило ограничение D12
  только для него; в 1.22.1 исправлено выравнивание 16 КБ `libonnxruntime4j_jni.so`). Вход — 0.975 с
  (15 600 сэмплов 16 кГц mono float32) после ресемплера 48→16 кГц (FIR, децимация 3:1); анализ — раз в
  200 мс в фоновой задаче; подтверждение плача — `CryAttentionPolicy` (2 инференса подряд ≥ enter,
  выход < exit; пороги по пресету VeryLow 0.75/0.55 … VeryHigh 0.35/0.20); attention Parent —
  `dspLoud && cryConfirmed` при готовом и включённом ИИ, иначе DSP-fallback (warm-up, ошибка загрузки/
  инференса, выключенный тумблер «Распознавать плач (ИИ)»); после ошибки — повтор через 5 с.
  Модель, лицензия, SHA-256, метрики и ограничения — `docs/product/cry-model-card.md` и
  `THIRD-PARTY-NOTICES.md`. Метрики на отложенном наборе (recall ≥ 0.85, ложные ≤ 5 % окон)
  **не измерены**; включение по умолчанию/калибровка — за владельцем после device-проверки (Task 24).

**Почему:** закрыть все 43 находки аудита с предсказуемым ночным поведением и без заявления
неподтверждённых device-результатов.

**Как реализовали:** задачи 1–23 плана `docs/superpowers/plans/2026-12-16-family-product-gold.md`
(коммиты `d0e3602..HEAD`), отчёты — `.superpowers/sdd/2026-12-16-family-product-gold/task-*-report.md`;
статусы находок — `D:\Harness\Work-1\family-product-audit-2026-12-16.md` (§8).

**Что теперь нельзя:** возвращать terminal Failed для установленной сессии до явного Stop;
снимать внешнюю фокусную паузу при завершении attention; молча выбирать peer при нескольких
доверенных устройствах; загружать модель плача из сети или из файловой системы вне APK; логировать
или сохранять PCM; менять пресет/пороги чувствительности или audio source по умолчанию без
device-замеров; заявлять device-PASS без реального прогона владельцем; добавлять новые NuGet/
Android-раннеры без отдельного решения владельца (кроме разрешённого D14).

**Ограничение:** device-сценарии (F06, F10, F36–F40 и замеры F09/F42/D13/D14) не выполнялись —
пункты §F–§H `docs/operations/device-test-checklist-v0.3.0.md` ждут владельца (Task 24).

## 2026-12-22 — Настройки Parent → Child: signaling v2, усиление/гейт на Child, ИИ на обоих (D15)

**Контекст.** Владелец сообщил, что настройки Parent «чувствительность микрофона», «подстраиваться
под фоновый шум» и «распознавать плач (ИИ)» не работали никогда с момента внедрения, и указал на
доставку настроек на Child. Разведка подтвердила: настройки жили только в Parent-хранилище и влияли
лишь на `attention` → ducking чужих плееров; в signaling не было сообщения настроек, Child-цикл
использовал дефолтный детектор и захват без обработки, классификатор создавался только на Parent.

**Решение (одобрено владельцем 2026-12-22).**
- **Signaling v2:** `CurrentVersion = 2`; кадры `Settings=9`, `SettingsAck=10`, `CryState=11`,
  `CryStateAck=12`; payload 3 байта (`version=1, preset, flags`) и 2 байта (`version=1, flags`),
  строгая валидация; старые APK отклоняются на handshake (`UnsupportedVersion`).
- **Доставка:** Parent шлёт `Settings` после connect и при изменении любого из 3 полей, повторяет
  до `SettingsAck` (интервал 1 с); Child применяет снимок на лету и отвечает `SettingsAck`.
- **Child:** `ChildAudioProcessor` — усиление PCM по 5 пресетам (0.5/1√2/1/√2/2) с клиппингом и
  адаптивный шумовой гейт (EMA фона 0.02 вверх / 0.25 вниз, порог `min(фон+6 дБ, −30 dBFS)`,
  ослабление 0.2) до Opus-кодирования и локального индикатора; классификатор плача дублируется
  на Child, состояние `(Active, Confirmed)` уходит `CryState` (повтор 1 с) и подтверждается
  `CryStateAck`.
- **Parent:** `CombineAttention`: при выключенном ИИ — DSP; при активном Parent- или Child-ИИ
  требуется подтверждение любого активного классификатора; если ни один не активен — DSP-fallback.
- **Авто-калибровка D13 уточнена:** `effectiveLoud = max(пресет, фон + 12 дБ + смещение пресета)`,
  смещение = пресет − (−30 дБ); обучение фона при `windowRmsDb < effectiveLoud` (а не только ниже
  порога пресета) — пресеты снова различимы при любом фоне.
- **UI/диагностика:** бейдж Parent «Тихо / Громкий звук / Плач» (Calm Night, light/night),
  в снимок добавлены Parent-only поля `AttentionActive`, `PeerConfirmedSettings`, `ChildCryActive`,
  `ChildCryConfirmed`; «Диагностика» показывает подтверждение настроек Child и ИИ плача Child.

**Почему:** без канала доставки на Child настройки не могли влиять на микрофон/звук ребёнка;
подтверждения в обе стороны дают наблюдаемость синхронизации; новая формула авто-калибровки
убирает маскировку пресетов, из-за которой слайдер не давал эффекта.

**Что теперь нельзя:** менять формат payload v2 без новой версии протокола; отправлять настройки
в обход аутентифицированного TLS-signaling; ослаблять строгую валидацию reserve-битов; включать
гейт выше потолка −30 dBFS без device-проверки.

**Как реализовали:** спека `docs/superpowers/specs/2026-12-22-parent-settings-child-delivery-design.md`,
план `docs/superpowers/plans/2026-12-22-parent-settings-child-delivery.md`; тесты — 1350/1350;
device-проверка доставки/усиления/гейта/ИИ — за владельцем (чеклист §F–§I).

---

## 2026-12-23 — Настройки Parent на Child: исправление доставки, гейт передачи по плачу, шумоподавитель, индикация Child (D16)

**Контекст.** После v0.7.7 на устройствах настройки Parent по-прежнему не действовали. Разведка
4 субагентов подтвердила дефекты: подписка Child на `SettingsReceived` — только после
`PublishConnected`/`capture.StartAsync` (ранние `Settings` теряются); повтор `Settings` привязан
к декодированным PCM-кадрам (без потока кадров повтора нет); ветка паузы Child не применяет
настройки; захват/передача не гейтятся; `CryDetector` Child получает обработанный кадр; на Child
нет индикации; ошибка `SettingsAck` завершает сессию; шумовой гейт слаб; v0.7.7 не проверялась
на устройствах.

**Решение (одобрено владельцем 2026-12-23, ответы на вопросы).**
- **Доставка:** Parent повторяет `Settings` отдельным циклом по `TimeProvider` (1 с) независимо
  от кадров до `SettingsAck`; Child подписывается на `SettingsReceived` до старта media-цикла;
  настройки применяются в начале каждой итерации Child-цикла (включая ветку паузы); ошибка
  `SettingsAck` не завершает сессию; `ChildAppliedSettings` публикуется после применения.
- **Гейт передачи по плачу:** `CryTransmitGate(TimeProvider, hold=10 с)`: при включённом и
  доступном ИИ передача закрыта до `Confirmed`, открыта при `Confirmed` и hold после него;
  при выключенном ИИ/недоступном классификаторе — всегда открыта (безопасный fallback).
  Микрофон слушает всегда (иначе детектор слеп), гейтится только кодирование/отправка.
- **Сырой PCM:** `CryDetector` Child получает кадр до gain/шумоподавления.
- **Parent:** пока Child-ИИ активен (`ChildCryActive && !ChildCryConfirmed`) и `CryState` свежий
  (≤3 с), медиа-стол не тревожит; при пропаже `CryState` — обычная логика потери медиа/тревоги.
- **Шумоподавитель:** адаптивный подавитель с мягким коленом: EMA фона (спад 0.25, рост 0.02,
  clamp −60…−20 dBFS), порог `min(фон + 6 дБ, −30 dBFS)`, MinGain 0.03, плавные attack 0.4 /
  release 0.6; при `AutoCalibrate=false` подавления нет (только preset gain).
- **Индикация Child:** Child-only поля снимка `ChildCryStatus`, `ChildAppliedSettings`,
  `ChildTransmitGateOpen`; строка на экране Child «ИИ плача: … · Настройки: … · Передача: …»
  (строки в `strings.xml`, live-region, светлая/ночная тема).
- Протокол signaling v2 не менялся; новых NuGet-пакетов нет.

**Почему:** без ранней подписки и таймерного повтора настройки не доходили до Child; без гейта
передачи Parent слышал весь шум; реальный подавитель и сырой PCM в детекторе делают настройки
и ИИ плача осмысленными; без индикации Child владелец не видел состояние.

**Что теперь нельзя:** гейтить захват микрофона Child по плачу (детектор должен слышать);
включать гейт передачи при недоступном классификаторе/выключенном ИИ; возвращать отправку
`Settings` на кадровый путь; трактовать закрытый гейт как потерю медиа без окна свежести
`CryState`.

**Как реализовали:** спека `docs/superpowers/specs/2026-12-23-parent-settings-delivery-fix-design.md`,
план `docs/superpowers/plans/2026-12-23-parent-settings-delivery-fix.md`; тесты Application
776/776, Infrastructure 322/322, Domain 48/48, Architecture 250/250 (в репозитории), build
Release на ASCII-копии 0 warnings/0 errors, format exit 0, vuln чисто, `git diff --check` чист;
device-проверки — за владельцем (чеклист §J–§K), коммит/пуш/релиз — по отдельному указанию.

---

## 2026-12-23 — Окно «О программе», шаринг ссылки на последний релиз, выпуск v0.7.8 (D17)

**Контекст.** Владелец: убрать с главного экрана кнопку обновлений и информацию о программе,
перенести в отдельное окно «О программе», добавить туда шаринг ссылки на скачивание и установку
последнего релиза GitHub, выпустить релиз и проследить CI/CD; коммит и push обязательны.
В текущем UI отдельного экрана «Настройки» и окна «О программе» не было; единственная точка входа
обновлений — `updates_button` на главном экране; версия показывалась на `UpdateActivity` и в
«Диагностике». Шаринга в проекте не было.

**Решение (одобрено владельцем 2026-12-23).**
- Новый экран `AboutActivity` (`Exported=false`, ActionBar up, `ScrollView` + `bg_card`,
  `EdgeToEdgeInsets.Apply`): название, версия из `PackageManager`, описание, кнопка «Обновления»
  → `UpdateActivity`, кнопка «Поделиться ссылкой на последний релиз» — `Intent.ActionSend` +
  `Intent.CreateChooser` с `AppUpdateLinks.LatestReleasePageUrl`
  (`https://github.com/Dzirt089/baby-monitor/releases/latest`); если обработчик ACTION_SEND
  отсутствует/недоступен — копирование ссылки в буфер обмена и Toast.
- Главный экран: `updates_button` удалена, добавлена `about_button` «О программе»; фоновая
  автопроверка и диалог «Доступно обновление» остаются (диалог по-прежнему открывает
  `UpdateActivity` через `OpenUpdateScreen(checkImmediately: true)`).
- Ссылка вынесена в Application-константу `AppUpdateLinks.LatestReleasePageUrl`; в App/строках
  URL не хардкодится.
- Guard-тесты: `AboutScreenGuardTests`, `AppUpdateLinksTests`; обновлены `ThemeResourcesTests`
  (список экранов), `ScreenRedesignTests` (About в inner-экранах с up/bg_card), удалены
  неиспользуемые строки `updates_button`/`cd_updates_button`.
- Релиз v0.7.8 (versionCode 708) включает изменения D16 (доставка настроек, гейт по плачу,
  шумоподавитель, индикация Child) и D17; коммит, push в `main`, CI, тег `v0.7.8`, Release
  workflow с проверкой ассетов.

**Почему:** «О программе» — отдельное информационное окно, не смешанное с основным сценарием
выбора роли; ShareSheet даёт пользователю ссылку на установку без ручного поиска релиза;
Application-константа сохраняет границу слоёв и единый источник URL.

**Что теперь нельзя:** хардкодить URL релиза в App/строках (только `AppUpdateLinks`); возвращать
`updates_button` на главный экран; терять fallback на буфер при недоступном шаринге.

**Как реализовали:** спека `docs/superpowers/specs/2026-12-23-about-screen-and-release-design.md`,
план `docs/superpowers/plans/2026-12-23-about-screen-and-release.md`; тесты — Domain 48,
Application 778, Infrastructure 322, Architecture 261 (всего **1409/1409**); build Release на
ASCII-копии 0 warnings/0 errors; format exit 0; vuln чисто; `git diff --check` чист.
Device-проверка About/шаринга — за владельцем (чеклист §L).

---

## 2026-12-24 — Фоновая устойчивость: не рвать связь и не тревожить на фоновых заминках (D18)

**Контекст.** После v0.7.9 (аудит «золотой стандарт») владелец: при блокировке экрана или
сворачивании приложения (не закрытии) у Parent/Child сразу теряется связь и на Parent срабатывает
тревога; раньше в фоне всё работало. Разведка 4 субагентов подтвердила три регрессии:
1) `ControlSendTimeout = 2 с` + `RunParentSettingsLoopAsync`/начальная отправка Settings стали
фатальными (`SessionLost`/`failure.TrySetResult`) — фоновая задержка TLS-записи рвала сессию;
2) подавление media-watchdog на закрытом гейте ИИ плача требовало свежести `CryState`/паузы
≤3 с — фоновая пауза кадров/CryState >3 с давала `MediaFlowLost` и мгновенную тревогу Parent;
3) ошибка записи heartbeat-ping сразу вызывала `FailSession` + `Abort()` signaling — обрыв у
обоих; P01 удерживал тревогу до «Понял».

**Решение (одобрено владельцем 2026-12-24).**
- `ParentSettingsSender` (новый класс Application/Media): одна попытка отправки Settings
  ограничена 2 с и отменяется по таймауту, но таймаут/ошибка **не фатальны** — периодический
  цикл повторяет отправку; одновременно зависших отправок не больше 4, при исчерпании редкая
  проба не чаще 30 с; ошибки наблюдаются rate-limited без PII. Реальная потеря — через
  `transport.StateChanged`, heartbeat-таймаут и watchdog.
- `IsChildCryGatePausedLocked`: Parent — по состоянию `_childCryActive && !_childCryConfirmed`
  (живучесть — heartbeat/ParentLossAlarm), Child — окно `ChildGatePauseFreshTimeout = 15 с`;
  `ChildCryStateFreshTimeout = 3 с` оставлен только для `CombineAttention`.
- `SendHeartbeatPingAsync`: ошибка записи ping не вызывает `FailSession`; потерю определяет
  `heartbeatTimeout` (15 с → `HeartbeatMissed`). `SendControlFrameAsync` при отменённом
  вызывающим токене трактует любую ошибку записи как `OperationCanceledException` без
  `FailSession`/`Abort`.
- Протокол signaling v2 не менялся; новых пакетов нет; `MediaLoops.cs` разгружен
  (≤1200 строк guard'а).

**Почему:** фоновая задержка планировщика/Wi‑Fi — штатное явление; обрыв и тревога должны
определяться устойчивой потерей (heartbeat 15 с, watchdog), а не одиночной задержкой записи.

**Что теперь нельзя:** делать таймаут/ошибку отправки Settings фатальной; привязывать
подавление media-stall на закрытом гейте к 3-секундной свежести; вызывать `FailSession` из
ошибки записи heartbeat-ping; трактовать отмену control-write как отказ канала.

**Как реализовали:** спека `docs/superpowers/specs/2026-12-24-background-session-resilience-design.md`,
план `docs/superpowers/plans/2026-12-24-background-session-resilience.md`; тесты — Domain 48,
Application 893, Infrastructure 352, Architecture 317 (**1610/1610**); build Release на
ASCII-копии 0 warnings/0 errors; format exit 0; `git diff --check` чист.
Device-проверка фоновой работы (блокировка/сворачивание/Doze) — за владельцем (чеклист §M).

---

## 2026-12-25 — Ducking по фактическому PCM и устойчивость control-write Parent (D19)

**Контекст.** После v0.7.11 владелец сообщил о двух регрессиях: (A) при подключённой паре
Child+Parent и включённых аудиокниге/звонке перестал приглушаться звук другого плеера при
подаче звука от радионяни; (B) при включённом ИИ плаче на заблокированном экране или
свёрнутой радионяне рвётся связь именно у Parent. Причины: `CombineAttention` подавлял
attention при включённом ИИ плаче, неподтверждённом/устаревшем `CryState` Child и в hold-окне
`CryTransmitGate`; `PlaybackFocusState.UpdateCallState(false)` не сбрасывал `AttentionActive`;
ошибка `CryStateAck` и любой не-отменённый сбой control-записи завершали сессию (`FailSession`),
а зависшая запись держала общий `_sendLock` и блокировала чтение pong/heartbeat.

**Решение (одобрено владельцем 2026-12-25).**
- Attention/ducking Parent считается только по фактической громкости декодированного PCM
  (`AudioLevelDetector.Process` → `SetAttention`); `CombineAttention`, `ChildCryStateFreshTimeout`
  и `_lastChildCryStateAt` удалены. `CryDetector` Parent остаётся для диагностики
  `CryAiDiagnostics` и бейджа «Плач»; `CryTransmitGate` на Child остаётся фильтром передачи
  (при выключенном/недоступном ИИ передача открыта). Поля `_childCryActive/_childCryConfirmed/
  _childCryStateReceived` сохранены для снимка/UI и `IsChildCryGatePausedLocked`.
- `PlaybackFocusState.UpdateCallState(false)` при окончании звонка сбрасывает `AttentionActive`,
  сохраняя `AttentionDesired`; writer loop повторно запрашивает duck-focus, но attention без
  громкого PCM не включается. Удержание focus для API 24–25 отслеживается отдельным флагом
  `_attentionFocusHeld` (сбрасывается в `EndAttention`/`Reset` и не сбрасывается окончанием
  звонка), поэтому legacy-focus освобождается и после звонка.
- `PumpParentControlAsync` не завершает попытку по ошибке/таймауту `CryStateAck`: исключение
  наблюдается через `NotifyCleanupFailure`, pump продолжает работу.
- `SipsorceryTransportOptions.ControlWriteTimeout` (по умолчанию 5 с, > 0, не связан с
  `HeartbeatTimeout`) ограничивает одну control-запись; при живом соединении транзиентная
  ошибка/таймаут наблюдаются и пробрасываются вызывающему без `FailSession`/`Abort`; после
  таймаута ожидается завершение отменённой send-задачи, после чего освобождается `_sendLock`
  (при кооперативной отмене потока; если поток игнорирует `CancellationToken`, вызов/`Stop`/
  `DisposeAsync` могут ждать до `Abort`/heartbeat-таймаута — остаточный риск); отмена вызывающим —
  `OperationCanceledException`; закрытый канал/не `Connected` по-прежнему даёт
  `FailSession(MediaFlowLost)`/`RealtimeTransportClosedException`. `SendHeartbeatPingAsync`
  использует тот же путь. Pong отправляется одной фоновой задачей с последним payload
  (`GetPumpTasks`), не блокируя цикл чтения control-канала.
- Протокол signaling v2, формат кадров, роли и pairing не менялись; новых NuGet-пакетов нет.

**Почему:** громкий PCM — достоверный признак того, что пользователь слышит звук, который нужно
приглушить (ИИ-гейт уже отфильтровал передачу на Child); фоновая заминка control-записи —
штатное явление, и обрыв/тревога должны определяться устойчивой потерей (heartbeat 15 с,
watchdog, закрытие соединения), а не одиночной задержкой записи.

**Что теперь нельзя:** возвращать зависимость attention/ducking от `CryDetector`/`CryState`
Parent; завершать сессию Parent из ошибки/таймаута `CryStateAck` или control-записи при живом
соединении; отправлять pong синхронно внутри цикла чтения; убирать таймаут control-записи или
освобождение `_sendLock` после него; менять протокол v2/роли/pairing под эти исправления.

**Как реализовали:** спека `docs/superpowers/specs/2026-12-25-fix-ducking-parent-resilience-design.md`,
план `docs/superpowers/plans/2026-12-25-fix-ducking-parent-resilience.md`; тесты — Domain 48,
Application 900, Infrastructure 366, Architecture 317 (**1631/1631**); build Release 0
warnings/0 errors; `git diff --check` чист. Device-проверка ducking/hold и фоновой работы
Parent — за владельцем (чеклист §N); коммит/тег не создавались.

---

## 2026-12-26 — Удержание CPU в фоне на время сессии мониторинга (D20)

**Контекст.** Владелец подтвердил: при включённом ИИ распознавания плача на Parent сворачивание
приложения или блокировка телефона обрывает связь Child↔Parent (и поднимает тревогу). Причина:
при закрытом ИИ-гейте Child не шлёт RTP-кадров (в v0.7.12 у Parent нет активного аудиовыхода), а
`MonitoringForegroundService` держал только FGS-тип `mediaPlayback` без явного удержания CPU —
`WAKE_LOCK` в манифесте отсутствовал. Система (Huawei/EMUI PowerGenie) замораживала фоновый
процесс, таймеры/сокеты замирали, и через `HeartbeatTimeout = 15 с` сессия рвалась. При
выключенном ИИ звук шёл непрерывно, и фон работал стабильно.

**Решение (одобрено владельцем 2026-12-26).**
- `MonitoringForegroundService` удерживает `PowerManager.WakeLock` (`WakeLockFlags.Partial`, тег
  `babymonitor:monitoring`) с момента успешного `StartForeground` активной сессии и до
  `StopSession`/`OnDestroy`/терминального `Failed`; acquire/release идемпотентны и обёрнуты в
  try/catch с безопасным `Log.Warn` (только тип исключения, без PII), ошибка не роняет сервис.
  Один объект WakeLock с `SetReferenceCounted(false)`: повторный `ActionStart` не копит счётчик,
  а release выполняется только для фактически взятого lock и не утекает после stop/failure.
- `AndroidManifest.xml`: `<uses-permission android:name="android.permission.WAKE_LOCK" />` —
  normal permission, без runtime-запроса и без изменения опасных permissions.
- Обновлены `AndroidManifestTests.ExpectedPermissions` и store-документы, перечисляющие
  разрешения (`docs/store/data-safety-ru.md`, `docs/legal/privacy-policy-ru.md`).

**Почему partial wake lock, а не Wi‑Fi lock и без смены FGS-типа:** для `HeartbeatTimeout = 15 с`
достаточно бодрствующего CPU и штатной доставки пакетов в LAN; `WifiLock` с
`WIFI_MODE_FULL_HIGH_PERF` устарел/не действует на новых API и не требуется. FGS-типы
(`microphone`/`mediaPlayback`) соответствуют ролям и остаются прежними; новый сервис/тип не
нужен. Удержание ограничено временем жизни активной сессии, а не постоянно.

**Риски/ограничения:** wake lock расходует батарею в фоне (приемлемо: только на время сессии,
которая и так держит FGS/аудио); на OEM-устройствах (Huawei/EMUI) возможны дополнительные
ограничения питания — итоговая проверка на устройстве за владельцем; без реального прогона
device-сценарий не считается проверенным.

**Что теперь нельзя:** удерживать wake lock после `StopSession`/`OnDestroy`/`Failed`; брать
wake lock до успешного `StartForeground`; делать acquire/release фатальными для сервиса;
добавлять Wi‑Fi lock или менять FGS-типы под эту задачу без отдельного решения.

**Как реализовали:** спека `docs/superpowers/specs/2026-12-26-cry-gate-background-stability-design.md`
(раздел D), план `docs/superpowers/plans/2026-12-26-cry-gate-background-stability.md` (Task 4);
guard-тест `AndroidManifestTests.Manifest_содержит_только_ожидаемые_permissions` (RED→GREEN),
Architecture-тесты зелёные; build Release — 0 warnings/0 errors; `git diff --check` чист.
Device-проверка (Parent + ИИ, свернуть/заблокировать 10+ минут) — за владельцем.

---

## 2027-01-01 — Настройки батареи, мастер первого запуска и выбор темы (D21)

**Контекст.** Владелец попросил вынести из «Режима родителя» пункты «Работа в фоне»,
«Автозагрузка» и «Косвенный запуск» в отдельный пункт «Настройки» → «Настройка батареи»,
сделать настройки доступными всем ролям, максимально автоматизировать настройку батареи при
первом запуске и добавить выбор темы. Отдельного экрана настроек и выбора темы не было;
карточка батареи жила в `MonitoringActivity`, а настройка батареи/OEM-ограничений требовала
ручных действий пользователя.

**Решение (одобрено владельцем 2027-01-01).**
- Новый экран `SettingsActivity` (`activity_settings.xml`) открывается кнопкой «Настройки»
  (`main_settings_button`) на главном экране до выбора роли и доступен обеим ролям. Разделы:
  «Настройка батареи» (перенесённая из `MonitoringActivity` карточка и пункты «Работа в фоне»,
  «Автозагрузка», «Косвенный запуск», статусы, кнопка повторного запуска мастера) и «Тема»
  (`theme_system`/`theme_light`/`theme_dark`, по умолчанию «Как в системе»). В мониторинге
  остаются «Не гасить экран» (`KeepScreenOn`) и остальные настройки сессии.
- `BatterySetupActivity` (`activity_battery_setup.xml`) — мастер из 3 шагов («Батарея»,
  «Автозагрузка», «Косвенный запуск»), открывается один раз после обучения: в `MainActivity`
  после `TutorialSettingsStore.IsSeen`, если флаг `battery_setup_seen` в `babymonitor_ui` ещё не
  стоит; повторный вход — из «Настройки» → «Мастер настройки батареи». `MarkSeen` — на
  «Готово», «Пропустить», Back на первом шаге и Up/Home; текущий шаг сохраняется в
  `OnSaveInstanceState`. Шаги открывают системные/OEM-экраны только по кнопке; микрофон и
  мониторинг после перезагрузки мастер не запускает.
- `Platform.Android/Power/AndroidBatterySettings`: публичные статусы
  `IsIgnoringBatteryOptimizations` и `IsBackgroundRestricted` (API 28+); переходы
  `TryOpenBatteryOptimizationSettings` (`ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS`),
  `TryOpenAutostartSettings` и `TryOpenSecondaryLaunchSettings` — только переходы в явные
  OEM-component-intent из community-списка (Huawei/Honor, Xiaomi/Redmi/POCO, Samsung,
  OPPO/OnePlus/Realme/Vivo) с fallback на сведения о приложении; OEM-переключатели публичного
  API не имеют, поэтому их состояние не читается и показывается честная строка
  `settings_battery_status_check_settings` («Проверьте переключатель в системных настройках»).
  Единый маппинг статуса батареи — `Presentation/BatteryStatusText`; общее уведомление
  недоступности системного экрана — `Presentation/SettingsUnavailableToast`. `resolveActivity`
  не используется, новые permissions и `<queries>` не добавляются, catch сужен до
  `ActivityNotFoundException`/`SecurityException` с безопасным логом (имя типа, Debug).
- Новые разрешения не добавляются: `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` — restricted
  permission с требованиями Google Play/Data Safety, а `RECEIVE_BOOT_COMPLETED` не нужен и
  вводил бы в заблуждение, потому что автозапуск микрофона/мониторинга после reboot по
  `MOBILE.md` не выполняется. Системные и OEM-экраны только открываются по действию
  пользователя, автоматически тумблеры не переключаются.
- Тема: `ThemeMode { System, Light, Dark }` и `ThemeSettingsStore` (`babymonitor_ui`, ключ
  `theme_mode`, дефолт `system`). `Presentation/ThemedActivity` переопределяет
  `Configuration.UiMode` в `AttachBaseContext` через `UiMode.NightMask`/`UiMode.NightYes`/
  `UiMode.NightNo` и `CreateConfigurationContext` (для System конфигурация не меняется),
  используя существующие `values`/`values-night` и `Theme.BabyMonitor`; AppCompat не
  используется. `EnsureThemeCurrent()`/`_themeRecreateRequested` в `OnResume` однократно
  пересоздают Activity при смене режима и выходят до `base.OnResume()` и побочных действий;
  `PermissionActivity` и `TutorialActivity` наследуют `ThemedActivity`, новые экраны —
  `PermissionActivity`.

**Почему:** владелец хочет минимум действий для пользователя, не знающего, где включать
фон/автозагрузку/OEM-ограничения, но без опасных разрешений и без обещаний реального
автозапуска после перезагрузки. Переходы в системные/OEM-экраны с fallback и честным статусом
безопасны и не требуют `<queries>`; ручной override `UiMode` в `AttachBaseContext` работает на
API 24–36 без AppCompat и не требует дублировать цветовые токены.

**Риски/ограничения:** OEM-компоненты взяты из community-источников и могут отличаться на
конкретных прошивках — реальные экраны «Автозагрузка»/«Косвенный запуск» и fallback требуют
device-проверки на Huawei/Honor и хотя бы Xiaomi/Samsung/другом OEM; переключение темы на всех
экранах, системная смена темы, мастер (поворот/Back/Up/повторный вход) и отсутствие цикла
пересоздания также проверяются только на устройстве. Без реального прогона device-сценарии не
считаются проверенными (статус PASS не заявляется).

**Что теперь нельзя:** добавлять `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`, `RECEIVE_BOOT_COMPLETED`
или иные новые permissions/`<queries>` под эту задачу; запускать микрофон/мониторинг
автоматически после перезагрузки; читать OEM-состояние как публичный API или обещать
автозагрузку; использовать AppCompat/AndroidX Material либо `setApplicationNightMode` как
основу темы; пересоздавать Activity в `OnResume` без раннего выхода до `base.OnResume()` и
побочных действий; объявлять device-проверку выполненной без реального прогона.

**Как реализовали:** спека `docs/superpowers/specs/2027-01-01-settings-battery-theme-design.md`,
план `docs/superpowers/plans/2027-01-01-settings-battery-theme.md`; guard-тест
`SettingsBatteryThemeGuardTests` и обновлённые guard-тесты экранов/ресурсов/manifest; build
Release на ASCII-копии 0 warnings/0 errors; тесты — Domain 48/48, Architecture 333/333,
Infrastructure 366/366, Application 909/909, всего **1656/1656**;
`dotnet format --verify-no-changes --no-restore` exit 0; уязвимых пакетов нет. Device-проверка —
за владельцем (чеклист §P);
коммит/пуш/релиз не выполнялись (отдельного указания нет).
