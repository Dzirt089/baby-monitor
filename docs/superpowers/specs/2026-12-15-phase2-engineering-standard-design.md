# 2026-12-15 — Phase 2: инженерный стандарт мобильного проекта

**Статус:** выполнено (Phase 2 реализована и запушена; ожидаемые числа тестов в плане — исторические вехи, актуальный gate — 795/795, см. CHANGELOG/TASK).
Исходно: принято в реализацию (решение владельца: «Продолжаем Phase 2»; уточнение:
`backend.md` — шаблон микросервиса, к мобильному проекту целиком не применяется).

## Цель

Закрепить правила разработки именно для Android-приложения «Радионяня» и привести сборку,
CI, код и тесты к этим правилам без изменения поведения, протокола и media-транспорта.

## Основа правил

- `.specify/memory/constitution.md` — приватность, асимметрия ролей, границы зависимостей,
  надёжность и честность проверок (non-negotiable).
- `AGENTS_baby_monitor.md` — подробный гайд мобильного проекта (Android lifecycle, сервис,
  permissions, аудио, pairing, тестирование, quality gates).
- `.editorconfig` и `Directory.Build.props` — фактический стиль и строгие предупреждения.
- `backend.md` **не является** правилом этого проекта: это шаблон микросервиса (SQL Server/
  T-SQL, EF Core, IIS, Razor/WPF, Docker). Из него допустимы только общие C#-принципы, если
  они не противоречат `AGENTS_baby_monitor.md` (nullable, sealed, запрет `.Result/.Wait`,
  тесты сначала падают).

## Что входит в Phase 2

### 2.1. Мобильные правила и quality gates

1. Добавить `MOBILE.md` — краткие правила кода/проверок для мобильного проекта; обновить
   корневой `AGENTS.md` (триггеры ссылаются на `MOBILE.md`, а не требуют читать `backend.md`)
   и architecture-тест документации.
2. В `Directory.Build.props` явно включить `EnableNETAnalyzers=true` и
   `EnforceCodeStyleInBuild=true` (проверено: сборка остаётся 0 warnings/0 errors).
   `AnalysisLevel=latest-recommended` не включать: на текущем коде он даёт 58 ошибок, из них
   большинство — неприменимые к мобильному проекту CA1707 (русские имена тестов с `_`),
   CA1711/CA1716/CA1000 (имена существующих контрактов) и CA1068; решение и причина
   фиксируются в `DECISIONS.md`.
3. Устранить текущие расхождения `dotnet format`: BOM в `MediaStateLabels.cs` и
   `MonitoringForegroundService.cs`, порядок `using` в `MonitoringActivity.cs`.
4. Добавить `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore` в CI и release
   workflow (после build, до тестов).

### 2.2. Код-гигиена без изменения поведения

1. `MonitoringActivity`: в `InitializeAsync`/`ExecuteAsync` заменить молчаливые `catch` на
   безопасный `Log.Warn` с типом исключения (без PII/аудио) и сохранить `Render()`.
2. `PairingActivity`/`DiagnosticsActivity`: `InitializeAsync` перевести с `async void` на
   `async Task` с владельцем (как в `MonitoringActivity`); настоящие UI-event обработчики
   (`BeginForget`, `BeginConsume`) оставить `async void` с существующим `try/catch` и
   комментарием, что это UI-entry по правилу мобильного гайда.
3. `MainActivity`: убрать лишний `Task.Run` вокруг уже асинхронного
   `CheckAutomaticAsync(cancellationToken)`.
4. Удалить неиспользуемые `notification_*` строки из `Resources/values/strings.xml`:
   единственный источник текстов уведомлений сейчас — константы
   `MonitoringForegroundService` (Platform.Android не может ссылаться на ресурсы App).
5. Удалить неиспользуемую настройку `AudioLevelOptions.QuietThresholdDb` и поправить
   XML-доки `AudioLevelDetector`, чтобы не было ложного описания гистерезиса; поведение
   attention не меняется (порог входа и hold остаются прежними).
6. Крупные классы (`MonitoringMediaCoordinator`, `QrCameraScanner`,
   `MonitoringForegroundService`, `PairingActivity`) в этой фазе не дробятся: это
   device-tested media/UI-ядро; рефакторинг вынести в отдельную задачу с device-прогоном.

### 2.3. Тесты и guard-тесты

1. Убрать reflection из тестов публичного API: `AudioLevelDetectorTests` читает
   `detector.LevelPercent` напрямую; `MonitoringMediaCoordinatorTests` использует публичный
   конструктор `MediaSessionSnapshot(..., audioLevelPercent: ...)` и свойство
   `AudioLevelPercent`, без `GetConstructors/GetProperty`.
2. Добавить тесты:
   - `AudioLevelOptions` (валидация NaN/порогов/attack/hold, отсутствие удалённой опции);
   - `MediaStateLabels`/`MapForegroundState` — по возможности через чистый контракт/guard,
     чтобы таблица состояний не разошлась с enum;
   - регрессия `MonitoringMediaCoordinator`: поздний кадр/остановка не перезаписывают
     сброшенный `AudioLevelPercent`;
   - `DiagnosticsReportBuilder`: health-секция, приоритет ошибки foreground/media,
     отсутствие `sessionId`/секретов в отчёте;
   - `UserErrorFormatter`: null/пробельные fallback и code;
   - `AndroidManifestTests`: внутренние Activity/receiver `exported=false`, `MainActivity`
     launcher/exported, cleartext не включён, targetSdk согласован;
   - architecture guard: в Domain/Application/Infrastructure/Platform.Android запрещён
     `async void` (в App допустимы только UI event handlers).
3. Не ослаблять существующие guard-тесты и не переписывать зелёные тесты под код.

### 2.4. Документы и итог

- `DECISIONS.md`: мобильные правила вместо `backend.md`; выбранный режим анализаторов и
  причины отказа от `latest-recommended`; отложенный распил крупных классов.
- `CHANGELOG.md`, `02-с-нуля/TASK.md`: итог, счётчики тестов, честные ограничения проверок.

## Границы

- Не менять media transport, pairing-криптографию, роли Child/Parent, формат протокола,
  пороги attention, UX-сценарии, стор-метаданные.
- Не добавлять NuGet-пакеты и не обновлять `xunit 2.x` (миграция на v3 — отдельный техдолг).
- Не менять `global.json` (проект пиннит SDK 10.0.400; локальная проверка идёт через
  доступный SDK 11 в отдельной рабочей папке, это ограничение фиксируется честно).
- Не заявлять device-проверки выполненными без реального прогона.

## Критерии приёмки

- `MOBILE.md` есть; `AGENTS.md` и architecture-тест ссылаются на него; `backend.md` не
  требуется как правило кода.
- `EnforceCodeStyleInBuild=true` включён; `dotnet format --verify-no-changes` проходит.
- Молчаливых `catch` в `MonitoringActivity` нет; лишнего `Task.Run` в `MainActivity` нет;
  `InitializeAsync` в Pairing/Diagnostics — `async Task`; мёртвые строки и `QuietThresholdDb`
  удалены.
- Reflection в указанных тестах отсутствует; новые тесты/guard-тесты падают на старом
  поведении и зелёные после изменений.
- `dotnet build BabyMonitor.slnx -c Release` — 0 warnings/0 errors; все тесты зелёные;
  `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore` — чисто (на временной
  копии без `global.json`/в CI).
- `DECISIONS.md`, `CHANGELOG.md`, `TASK.md` обновлены; изменения запушены в
  `feature/gold-standard`.

## Риски

- Включение `EnforceCodeStyleInBuild` может поверхностно затронуть новые правки — сборка
  Release и format-run обязательны после каждого шага.
- Локальный `dotnet format` требует SDK 10.0.400 из `global.json`; в этом окружении
  проверяется на копии с SDK 11, а штатный gate — в CI.
- Удаление `QuietThresholdDb` меняет публичный конструктор `AudioLevelOptions`; внутренние
  вызовы используют именованные аргументы, внешних потребителей у приложения нет.
- Распил крупных классов откладывается осознанно, чтобы не трогать device-tested media-ядро
  без отдельного плана и device-прогона.
