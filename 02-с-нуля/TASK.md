# Задача с нуля: Phase 3 — подготовка к публикации в сторе

**Сценарий:** 02 — задача с нуля

---

## Ядро v1

**Цель:** подготовить репозиторий к публикации «Радионяни» в сторе без публикации и без работы с секретами: юридические документы, store-досье, AAB-сборка в release workflow, актуализация 008/release-документов и guard-тесты. Все внешние проверки (Android/AAB/CI/стор/устройства) выполняются на другой машине.

**Что нельзя:**
- не публиковать приложение, не создавать аккаунты/платные сервисы, не выбирать магазин, не менять видимость репозитория/релизов за владельца;
- не применять `backend.md` (шаблон микросервиса); правила — `MOBILE.md`, `AGENTS_baby_monitor.md`, конституция;
- не менять signing secrets/Environment release/keystore, ApplicationId, versionCode, подпись, `global.json`;
- не менять media transport, pairing-криптографию, роли, протокол, пороги attention, UX-сценарии;
- не добавлять NuGet-пакеты, не заявлять store approval/device-проверки/юридическую экспертизу выполненными;
- не выдумывать email/сайт/реквизиты владельца; юридические тексты — черновики для проверки.

**Прогресс:**
- 2026-12-15 — Phase 0, Phase 1, Phase 2 завершены и запушены в feature/gold-standard.
- 2026-12-15 — начат Phase 3: аудит готовности 008/store, созданы спека и план.

**Открытые вопросы:** выбор магазина (Google Play / RuStore / только GitHub Releases), контактный email/сайт, публичность репозитория, `REQUEST_INSTALL_PACKAGES`/side-load автообновление vs Play-политика, Play App Signing и смена сертификата, SIPSorcery Additional Use Restriction, device-матрица 007 — всё owner-gated.

---

## Вопросы и ответы

| # | Вопрос | Ответ |
|---|---|---|
| 1 | Что входит в Phase 3? | Подготовка к стору: legal/privacy, store-досье, AAB-workflow, 008 docs, guard-тесты; без публикации — владелец, 2026-12-15. |
| 2 | Где проверять? | Все проверки будут на другой машине (владелец); здесь — доступные build/test/format/vuln и честные ограничения — владелец, 2026-12-15. |
| 3 | Можно ли выбирать магазин/контакты/менять подпись? | Нет, только подготовка и фиксация owner-gated решений — спека Phase 3. |

## Эталон

`docs/legal/*`, `docs/store/*`, `docs/operations/release-runbook.md`, `.github/workflows/release.yml`, `.specify/specs/008-release-readiness/*`, `MOBILE.md`, `AGENTS_baby_monitor.md`, `README.md`, `THIRD-PARTY-NOTICES.md`, `LICENSE`.

## Что можно параллелить

| Единица работы | Файлы | Зависит от |
|---|---|---|
| 3.1 Legal store-досье | docs/legal/*, docs/store/*, store-release-runbook (docs) | — |
| 3.2 AAB workflow | .github/workflows/release.yml, store-release-runbook | 3.1 |
| 3.3 008/release docs | 008 tasks/exit report, release-runbook, README, THIRD-PARTY-NOTICES | 3.1, 3.2 |
| 3.4 Guard-тесты и финал | StoreReadinessTests, TASK.md, CHANGELOG.md | 3.1-3.3 |

## Спека

`docs/superpowers/specs/2026-12-15-phase3-store-readiness-design.md`.

**Одобрение спеки:** 2026-12-15, владелец: «Продолжай по плану, спекам, какая фаза следующая. Все проверки будут проводиться на другой машине».

## План

`docs/superpowers/plans/2026-12-15-phase3-store-readiness.md`.

**Одобрение плана:** 2026-12-15, владелец: «Продолжай по плану, спекам…» — приступаю; публикация и owner-gated решения не выполняются.

## Критерии готовности

- [ ] Созданы legal/store документы; факты совпадают с кодом; owner-gated перечислены; нет выдуманных контактов.
- [ ] AAB dry-run и signed store artifact добавлены в release workflow; APK/update-manifest не сломаны; AAB не в GitHub Release.
- [ ] 008 tasks/exit report/README/release runbook/notices обновлены честно; owner-gated не закрыты фиктивно.
- [ ] StoreReadinessTests зелёные; build Release 0/0; все тесты зелёные; format clean (копия/CI); vuln scan чистый.
- [ ] Изменения запушены в feature/gold-standard; внешние проверки отмечены как выполняемые на другой машине.

## Итог

- **Сделано:**
- **Чем проверено:**
- **Проверить на другой машине:** Android/AAB publish (dry-run и signed), YAML/release workflow, GitHub Actions, реальные скриншоты/устройства, стор-ревью, юридическая проверка privacy/terms владельцем/юристом.
- **Решение:** `DECISIONS.md`
