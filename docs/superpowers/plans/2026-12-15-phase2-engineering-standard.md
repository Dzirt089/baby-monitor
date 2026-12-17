# План Phase 2: инженерный стандарт мобильного проекта

**Статус:** выполнено (Phase 2 реализована и запушена; ожидаемые числа тестов — исторические вехи, актуальный gate — 795/795, см. CHANGELOG/TASK).
**Спека:** `docs/superpowers/specs/2026-12-15-phase2-engineering-standard-design.md`
**Ветка:** `feature/gold-standard`
**Порядок:** подпункты отдельными коммитами/push через тестера → писателя кода → ревьюера.

## 2.1. Мобильные правила и quality gates

- Тестер: guard-тесты `AgentsDocumentationTests` / новый тест на `MOBILE.md` (файл есть,
  ключевые разделы, `AGENTS.md` ссылается на `MOBILE.md` и не требует `backend.md` как
  обязательное правило), тест на `Directory.Build.props` (`EnforceCodeStyleInBuild`,
  `EnableNETAnalyzers`).
- Писатель:
  - создать корневой `MOBILE.md` с мобильными правилами (без SQL/EF/IIS/Razor/WPF/Docker);
  - обновить `AGENTS.md` (триггер 1 и таблица → `MOBILE.md`; `backend.md` оставить как
    исторический шаблон с пометкой «не применять»);
  - `Directory.Build.props`: `EnableNETAnalyzers=true`, `EnforceCodeStyleInBuild=true`;
  - исправить `dotnet format`-расхождения: BOM/кодировка `MediaStateLabels.cs` и
    `MonitoringForegroundService.cs`, порядок `using` в `MonitoringActivity.cs`;
  - добавить шаг `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore` в
    `.github/workflows/ci.yml` (после Build) и `release.yml` (verify job после Build).
- Ревьюер: мобильные правила не противоречат `AGENTS_baby_monitor.md`/конституции; CI не
  ломает существующие шаги; `dotnet format` реально чист (временная копия с SDK 11);
  Build Release + тесты.
- Проверка: Release build 0 warnings/0 errors, все тесты, `dotnet format` на копии без
  `global.json`, `dotnet list package --vulnerable`. Коммит/push.

## 2.2. Код-гигиена

- Тестер: guard-тесты на отсутствие молчаливых `catch` в `MonitoringActivity`, отсутствие
  лишнего `Task.Run` в `MainActivity`, `InitializeAsync` в Pairing/Diagnostics — не
  `async void`, отсутствие `QuietThresholdDb` и мёртвых `notification_*` строк.
- Писатель:
  - `MonitoringActivity`: безопасный `Log.Warn` в `InitializeAsync`/`ExecuteAsync`;
  - `PairingActivity`/`DiagnosticsActivity`: `InitializeAsync` → `async Task` с полем
    `_initialization` (как в Monitoring), настоящие UI events `BeginForget`/`BeginConsume`
    оставить `async void` с try/catch и поясняющим комментарием;
  - `MainActivity`: убрать `Task.Run` вокруг `CheckAutomaticAsync`;
  - удалить неиспользуемые `notification_*` из `strings.xml` и `QuietThresholdDb` из
    `AudioLevelOptions`/доков `AudioLevelDetector`; поправить тесты, если они создавали
    options с этим параметром (сейчас не создают).
- Ревьюер: поведение не изменилось; логи без секретов; `OnDestroy`/lifetime не сломаны;
  сборка/тесты.
- Проверка: Release build + все тесты. Коммит/push.

## 2.3. Тесты и guard-тесты

- Тестер: убрать reflection из `AudioLevelDetectorTests` и `MonitoringMediaCoordinatorTests`
  (прямые публичные API), добавить тесты из спеки §2.3 (AudioLevelOptions, таблица состояний
  или guard, регрессия позднего кадра, DiagnosticsReportBuilder health/приоритет/без sessionId,
  UserErrorFormatter null/whitespace, manifest exported/cleartext/targetSdk, architecture guard
  `async void` в библиотечных проектах). Все новые тесты сначала должны падать там, где
  проверяют новое поведение/guard.
- Писатель: минимальные правки под падающие тесты; если какой-то guard требует чистого
  контракта (например, таблица состояний) — вынести минимальный чистый helper в Application/
  App без изменения поведения и без Android-типов в Application.
- Ревьюер: тесты не подогнаны, не ослаблены; новые проверки имеют смысл; 0 warnings/errors;
  format clean; все тесты зелёные; 3 прогона подряд на флаки (хотя бы затронутые классы).
- Проверка: Release build + все тесты + format. Коммит/push.

## 2.4. Документы и итог

- Обновить `DECISIONS.md` (MOBILE.md вместо backend.md; анализаторы и отказ от
  `latest-recommended` с 58 CA-ошибками; отложенный распил крупных классов).
- Обновить `CHANGELOG.md` (инженерный стандарт, счётчики тестов), `02-с-нуля/TASK.md`
  (прогресс, критерии, итог), при необходимости README ссылку на MOBILE.md.
- Финальная проверка: build Release, tests, format на копии/CI, vuln scan, git status clean,
  push. Коммит/push.

## Риски

- `dotnet format` в локальном окружении требует SDK 10.0.400; проверка через временную копию
  с SDK 11 и штатный CI gate.
- Включение `EnforceCodeStyleInBuild` может добавить ошибки в новых правках — проверять
  после каждого шага.
- Удаление `QuietThresholdDb` меняет сигнатуру конструктора `AudioLevelOptions`; внешних
  потребителей нет, внутренние вызовы используют именованные аргументы.
- Распил крупных классов откладывается осознанно (device-tested ядро); зафиксировать в
  DECISIONS и не пытаться сделать «заодно».
