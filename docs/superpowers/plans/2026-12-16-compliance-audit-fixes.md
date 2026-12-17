# План устранения отклонений аудита (2026-12-16)

**Спека:** `docs/superpowers/specs/2026-12-16-compliance-audit-fixes-design.md`
**Ветка:** `feature/gold-standard`
**Одобрение:** прямым указанием владельца 2026-12-16 («проверь проект на соответствие… найденные
отклонения фиксируй и устраняй… пуш и коммить… работай с субагентами»).

## Шаг 1. Guard-тест (тестер)

- Дополнить существующие проверки `tests/BabyMonitor.Architecture.Tests/StoreReadinessTests.cs`
  (без добавления новых тестовых методов, чтобы сохранить 795 тестов):
  - в `README_и_008_не_скрывают_owner_gated_статус`: проверить, что `02-с-нуля/TASK.md`
    содержит раздел «Что осталось на другой машине» и ссылки на `docs/operations/008-exit-report.md`
    и `.specify/specs/008-release-readiness/tasks.md`;
  - в `Store_listing_и_assets_чеклист_содержат_обязательные_поля` (или privacy/data-safety):
    проверить наличие target API (`targetSdk`/`minSdk`), content rating/возрастной рейтинг и
    упоминание кэша APK в privacy/data-safety.
  - в `Release_workflow_собирает_AAB_и_не_публикует_его_в_релиз`: проверить `-strict`/`jar verified`
    в шаге `Publish signed store AAB` (если тест не ломает существующие маркеры).
- Сначала получить падающий прогон, зафиксировать вывод.

## Шаг 2. Код и ресурсы (писатель)

- `MonitoringForegroundService.cs`: безопасно логировать неожиданные исключения в
  `DisposeMediaSessionAsync`; для ожидаемых отмен/`ObjectDisposedException` добавить пояснение
  и безопасный лог/явную обработку без пустых catch (без PII/секретов).
- `Resources/values/dimens.xml`, `colors.xml`, drawable layouts: использовать
  `@dimen/level_meter_radius` в `level_meter.xml`, заменить хардкод `16dp` на `@dimen/card_padding`
  в карточках monitoring battery / diagnostics / update; удалить реально неиспользуемые ресурсы
  (`rg` по всему `src/` и проверка тестов).
- Не менять поведение/UI-структуру.

## Шаг 3. Workflow (писатель)

- `.github/workflows/release.yml`:
  - `Publish signed store AAB`: `jarsigner -verify -strict`, явная проверка `jar verified`
    (и сохранение проверки отсутствия `CN=Android Debug`), не печатать секреты;
  - `Publish unsigned dry-run AAB`: условно удалять `*-Signed.aab`, если есть unsigned `*.aab`
    (как в dry-run APK, не допускать пустой artifact);
  - сохранить порядок шагов и отсутствие AAB в GitHub Release.

## Шаг 4. Документы и статусы (писатель)

- `02-с-нуля/TASK.md`: добавить фактический вывод контрольных команд (вместо обещания),
  отметить аудит/исправления 2026-12-16.
- `docs/operations/store-release-runbook.md` §5: исправить формулировку Play App Signing ↔
  side-load (разные подписи каналов, опечатка, без противоречия).
- `docs/store/README.md` (и при необходимости `listing-ru.md`): явно указать target API
  (`minSdk 24`, `targetSdk 36` — сверить с манифестом/проектом) и content rating/возрастной
  рейтинг (заполняет владелец; не для детей; не медицинское изделие) — подтвердить T012.
- `docs/legal/privacy-policy-ru.md`, `docs/store/data-safety-ru.md`: добавить факт временного
  внутреннего кэша скачанного APK обновления (сверить с `ApkUpdateDownloader`/composition).
- `README.md`: добавить прямые ссылки на terms и store-документы.
- `.specify/specs/008-release-readiness/spec.md`: пометить AC-007/AC-008 частично/по факту
  (чекбоксы не закрывать фиктивно), обновить шапку/статусы.
- `docs/superpowers/specs/2026-12-15-phase3-store-readiness-design.md`,
  `docs/superpowers/plans/2026-12-15-phase3-store-readiness.md`: статус выполнен, HEAD `9dc141f`.
- Phase 0–2 specs/plans: добавить явный статус выполнения и пометку историчности ожидаемых
  чисел 699/720 (не переписывать историю).
- `docs/product/roadmap.md`: актуализировать дату/текущую фазу v0.6.0 и статус 008 (owner-gated
  остатки), не закрывая 007/008 фиктивно.
- `docs/operations/release-runbook.md`: нейтрализовать устаревшую фразу «пока репозиторий private».
- `DECISIONS.md`: зафиксировать актуальное число 795 тестов (append-only, с пояснением +6).
- `CHANGELOG.md`: дополнить перечень полей диагностики (Media/Health/Telemetry) и при
  необходимости обновить счётчики после финальных проверок.

## Шаг 5. Проверка и публикация

- Тестер/ревьюер проверяют изменения и тесты; писатель исправляет замечания.
- Локальные команды (workdir SDK 11):
  - `dotnet build BabyMonitor.slnx -c Release -v:q`;
  - `dotnet test BabyMonitor.slnx --no-build -c Release -v:q`;
  - `dotnet format` на копии без `global.json` — exit 0;
  - `dotnet list BabyMonitor.slnx package --vulnerable --include-transitive` — чисто;
  - `rg` на битую кодировку, `git diff --check`.
- Коммит и push в `feature/gold-standard`. Внешние проверки (Android/AAB/CI/store/device) —
  на другой машине.
