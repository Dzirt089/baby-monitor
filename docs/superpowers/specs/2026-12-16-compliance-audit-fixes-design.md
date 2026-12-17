# 2026-12-16 — устранение отклонений аудита соответствия проекта планам

**Статус:** принято в работу по прямому указанию владельца: «что было по плану, что сделано —
проверь проект на соответствие. Найденные отклонения фиксируй и устраняй. После этого пуш и
коммить в гит. Работай с субагентами» (2026-12-16).

## Цель

Устранить фактические отклонения, найденные при сверке Phase 0–3 и 008 с утверждёнными
спеками/планами, не меняя поведение приложения, transport/pairing/роли/пороги/UX и
owner-gated решения.

## Найденные отклонения

### Major
- `02-с-нуля/TASK.md`: обещание «Ниже вставлен вывод команд» не выполнено — блока вывода нет.
- `docs/operations/store-release-runbook.md` §5: противоречие/опечатка про Play App Signing
  и side-load-обновления («обновления surface могут не приниматься» + «влияет только на
  установку из магазина»).
- 008 T012 отмечена `[x]`, но в store-досье не указаны target API и content rating
  (возрастной рейтинг), требуемые чек-листом T012.

### Minor
- `MonitoringForegroundService.DisposeMediaSessionAsync`: пустой `catch (Exception) { }`;
  ожидаемые `OperationCanceledException`/`ObjectDisposedException` без пояснения/лога.
- Неиспользуемые ресурсы темы: `level_meter_radius`, `input_radius`, `card_radius`,
  `button_radius`, `stroke_width`, `touch_target_min_height`, `space_xs/s/m/l`,
  `screen_padding`, цвет `error`; `level_meter.xml` хардкодит `6dp`; в
  `activity_monitoring.xml` (battery card), `activity_diagnostics.xml`, `activity_update.xml`
  захардкожен `16dp` вместо `@dimen/card_padding`.
- `DECISIONS.md`: устаревшее «789 тестов» после добавления 6 `StoreReadinessTests` (сейчас 795).
- `CHANGELOG.md`: перечень полей `DiagnosticsReportBuilder` неполный (нет Media/Health/Telemetry).
- `docs/legal/privacy-policy-ru.md` и `docs/store/data-safety-ru.md`: не отражён временный
  кэш скачанного APK обновления (`CacheDir`).
- README: нет прямых ссылок на terms и остальные store-документы.
- 008 `spec.md`: AC-007/AC-008 без пометки частичного выполнения; шапка/статусы устарели.
- `docs/product/roadmap.md`, `docs/operations/release-runbook.md`: устаревшие статусы/видимость
  репозитория (v0.4.7 / «private»).
- Phase 0–2 specs/plans: нет явного статуса выполнения/историчности ожидаемых чисел 699/720.
- Phase 3 spec/plan: статус «принято в реализацию» / нет последнего HEAD `9dc141f`.
- `StoreReadinessTests`: нет проверки согласованности `TASK.md` с 008/чек-листом.
- `release.yml`: `jarsigner -verify` без `-strict`/проверки `jar verified`; dry-run AAB не
  очищает потенциально debug-подписанный `*-Signed.aab` (в отличие от dry-run APK).

## Границы

- Не менять media transport, pairing-криптографию, роли, протокол, пороги attention, UX-сценарии,
  `ApplicationId`/`versionCode`/подпись, `global.json`, signing secrets, owner-gated статусы
  (`T010`/`T011` = `- [-]`, `AC-006`/`AC-009` = `- [ ]`).
- Не добавлять NuGet-пакеты; не заявлять внешние/device/store-проверки выполненными.
- Юридические документы остаются черновиками для проверки владельцем/юристом.

## Критерии приёмки

- Все отклонения выше устранены; `TASK.md` содержит фактический вывод контрольных команд.
- `dotnet build BabyMonitor.slnx -c Release` — 0 warnings/0 errors.
- `dotnet test BabyMonitor.slnx --no-build -c Release` — 795/795, `StoreReadinessTests` 6/6.
- `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore` на копии без `global.json` — exit 0.
- `dotnet list BabyMonitor.slnx package --vulnerable --include-transitive` — уязвимых нет.
- Изменения проверены ревьюером, закоммичены и запушены в `feature/gold-standard`.
