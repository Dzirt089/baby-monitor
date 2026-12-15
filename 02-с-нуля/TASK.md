# Задача с нуля: Phase 2 — инженерный стандарт мобильного проекта

**Сценарий:** 02 — задача с нуля

---

## Ядро v1

**Цель:** закрепить и применить правила разработки именно для Android-приложения «Радионяня»: мобильный стандарт вместо микросервисного `backend.md`, встроенные анализаторы/форматирование в сборке и CI, безопасная код-гигиена и более сильные guard-тесты без изменения поведения, протокола и media-транспорта.

**Что нельзя:**
- не применять `backend.md` целиком: это шаблон микросервиса (SQL Server/T-SQL, EF Core, IIS, Razor/WPF, Docker), а не правила мобильного Android-проекта;
- не менять: media transport, pairing-криптографию, роли Child/Parent, формат протокола, пороги attention, UX-сценарии;
- не использовать: новые NuGet-пакеты, `Xamarin.Google.Android.Material`, опасные permissions, запись/логирование аудио, PII;
- не расширять: стор-метаданные, видео, облако, ML, многопользовательские сессии, крупный распил device-tested классов в этой фазе.

**Прогресс:**
- 2026-12-15 — Phase 1 завершён и запушен (730/730, ветка feature/gold-standard).
- 2026-12-15 — начат Phase 2: проведён read-only аудит сборки/анализаторов/зависимостей, кода и тестов; владелец уточнил, что эталон правил — мобильный проект, а не `backend.md`.
- 2026-12-15 — подпункт 2.1 «Мобильные правила и quality gates» готов и запушен: `MOBILE.md`, `AGENTS.md` → `MOBILE.md`, `EnableNETAnalyzers=true`/`EnforceCodeStyleInBuild=true`, format-правки, шаг `Check formatting` в CI/release, 735/735 зелёные, format clean.
- 2026-12-15 — подпункт 2.2 «Код-гигиена» готов и запушен: логирование catch в MonitoringActivity, прямой await в MainActivity, `InitializeAsync` → `async Task` в Pairing/Diagnostics, удалены мёртвые `notification_*` и `QuietThresholdDb`, 740/740 зелёные, format clean.
- 2026-12-15 — подпункт 2.3 «Тесты и guard-тесты» готов и запушен: убран reflection из тестов звука/координатора, добавлены AudioLevelOptionsTests, здоровье/приоритет ошибок/отсутствие секретов в DiagnosticsReportBuilderTests, null/whitespace в UserErrorFormatterTests, 3 регрессии AudioLevelPercent, manifest guards (exported/cleartext/targetSdk), MobileArchitectureGuardsTests (async void, таблица состояний), 789/789 зелёные, format clean.
- 2026-12-15 — подпункт 2.4 «Документы и итог» готов и запушен: обновлены DECISIONS.md, CHANGELOG.md, README.md, TASK.md; финальные проверки — build 0/0, 789/789, format exit 0 на копии, vuln scan чистый.

**Открытые вопросы:** `global.json` пиннит SDK 10.0.400, которого нет в локальном окружении; `dotnet format` проверяется на временной копии с SDK 11, штатный gate — в CI. `AnalysisLevel=latest-recommended` не включается из-за 58 CA-ошибок (в основном ложные для конвенций проекта); решение фиксируется в `DECISIONS.md`. Крупные классы не дробятся без отдельного плана и device-прогона.

---

## Вопросы и ответы

| # | Вопрос | Ответ |
|---|---|---|
| 1 | Что входит в Phase 2? | Инженерный стандарт мобильного проекта: правила, quality gates, код-гигиена, тесты/guard'ы, документы — владелец, 2026-12-15. |
| 2 | Какие правила применять? | `AGENTS_baby_monitor.md`, `.specify/memory/constitution.md`, `MOBILE.md`; `backend.md` — шаблон микросервиса, не применять целиком — владелец, 2026-12-15. |
| 3 | Можно ли менять поведение/проводить крупный рефакторинг? | Нет: Phase 2 без изменения поведения, media-ядро и крупные классы не трогаем без отдельного плана — spec Phase 2. |

## Эталон

`AGENTS_baby_monitor.md`, `.specify/memory/constitution.md`, `Directory.Build.props`, `.editorconfig`, `.github/workflows/ci.yml`, `MonitoringActivity.cs`, `PairingActivity.cs`, `DiagnosticsActivity.cs`, `AudioLevelOptions.cs`, `AudioLevelDetector.cs`, `MonitoringMediaCoordinatorTests.cs`, `AndroidManifestTests.cs`, `AgentsDocumentationTests.cs`.

## Что можно параллелить

| Единица работы | Файлы | Зависит от |
|---|---|---|
| 2.1 Мобильные правила и quality gates | MOBILE.md, AGENTS.md, Directory.Build.props, format-правки, workflows, AgentsDocumentationTests | — |
| 2.2 Код-гигиена | MonitoringActivity, PairingActivity, DiagnosticsActivity, MainActivity, strings.xml, AudioLevelOptions/Detector | 2.1 |
| 2.3 Тесты и guard'ы | AudioLevelDetectorTests, MonitoringMediaCoordinatorTests, новые guard/unit-тесты | 2.2 |
| 2.4 Документы и итог | DECISIONS.md, CHANGELOG.md, TASK.md, README.md | 2.1-2.3 |

## Спека

`docs/superpowers/specs/2026-12-15-phase2-engineering-standard-design.md`.

**Одобрение спеки:** 2026-12-15, владелец: «Продолжаем Phase 2» + уточнение «backend от микросервиса, а тут мобильное приложение. Поэтому надо найти подходящие правила под этот проект».

## План

`docs/superpowers/plans/2026-12-15-phase2-engineering-standard.md`.

**Одобрение плана:** 2026-12-15, владелец: «Продолжаем Phase 2» — приступаю по мобильным правилам.

## Критерии готовности

- [x] `MOBILE.md` создан; `AGENTS.md` и architecture-тест ссылаются на него; `backend.md` не требуется как правило кода.
- [x] `EnableNETAnalyzers=true` и `EnforceCodeStyleInBuild=true` включены; `dotnet format --verify-no-changes` проходит; format gate добавлен в CI/release.
- [x] Молчаливых `catch` в `MonitoringActivity` нет; лишнего `Task.Run` в `MainActivity` нет; `InitializeAsync` в Pairing/Diagnostics — `async Task`; мёртвые `notification_*` строки и `QuietThresholdDb` удалены.
- [x] Reflection из указанных тестов убран; новые тесты/guard'ы осмысленны и проходят; существующие тесты не ослаблены.
- [x] `dotnet build -c Release` — 0 warnings/0 errors; все тесты зелёные; format clean (временная копия/CI); vuln scan чистый.
- [x] `DECISIONS.md`, `CHANGELOG.md`, `TASK.md` обновлены; изменения запушены в `feature/gold-standard` после каждого подпункта.

## Итог

- **Сделано:** Phase 2 завершён: `MOBILE.md` как источник правил кода для Android-проекта (`AGENTS.md` → `MOBILE.md`, `backend.md` помечен как неприменимый шаблон микросервиса); включены `EnableNETAnalyzers` и `EnforceCodeStyleInBuild`, format gate в CI/release, устранены BOM/порядок using; код-гигиена (безопасное логирование catch в MonitoringActivity, прямой await в MainActivity, `InitializeAsync` → `async Task` в Pairing/Diagnostics, удалены мёртвые `notification_*` строки и `QuietThresholdDb`); тесты переведены с reflection на публичные API, добавлены AudioLevelOptionsTests, DiagnosticsReportBuilder/UserErrorFormatter кейсы, 3 регрессии AudioLevelPercent, manifest guards и MobileArchitectureGuardsTests.
- **Чем проверено:** `dotnet build BabyMonitor.slnx -c Release` — 0 предупреждений/0 ошибок; `dotnet test --no-build -c Release` — 789/789 (Domain 48, Architecture 104, Application 405, Infrastructure 232); ревью подпунктов 2.1-2.3 — MERGE; `dotnet format --verify-no-changes --no-restore` на временной копии с SDK 11 — exit 0 (штатный gate в CI/release); `dotnet list package --vulnerable --include-transitive` — уязвимых пакетов нет; коммиты aca13c3 (2.1), 373cbfc (2.2), 50a3334 (2.3), финальный коммит 2.4 в feature/gold-standard.
- **Проверить руками сверх критериев:** device-проверки Phase 1/2 (тема, edge-to-edge, TalkBack, индикатор звука, OEM-шрифты) остаются на реальном устройстве; локальный `dotnet format` требует SDK 10.0.400, штатный gate — в CI.
- **Решение:** `DECISIONS.md`
