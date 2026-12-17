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
- 2026-12-15 — Phase 3.1–3.3 выполнены и запушены (commit `b323b78`): legal/store документы,
  guard-тесты `StoreReadinessTests` (6/6 зелёные), AAB dry-run + signed store artifact в
  release workflow, 008 tasks/exit report, README/runbook/notices обновлены честно; ревью MERGE.
- 2026-12-15 — Phase 3.4 финализация: TASK/CHANGELOG, контрольные проверки, push.
- 2026-12-16 — аудит соответствия проекта планам и исправление отклонений (owner:
  «проверь проект на соответствие… устраняй… пуш и коммить»); спека
  `docs/superpowers/specs/2026-12-16-compliance-audit-fixes-design.md`, план
  `docs/superpowers/plans/2026-12-16-compliance-audit-fixes.md`.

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

- [x] Созданы legal/store документы; факты совпадают с кодом; owner-gated перечислены; нет выдуманных контактов.
- [x] AAB dry-run и signed store artifact добавлены в release workflow; APK/update-manifest не сломаны; AAB не в GitHub Release.
- [x] 008 tasks/exit report/README/release runbook/notices обновлены честно; owner-gated не закрыты фиктивно.
- [x] StoreReadinessTests зелёные; build Release 0/0; все тесты зелёные; format clean (копия/CI); vuln scan чистый.
- [x] Изменения запушены в feature/gold-standard; внешние проверки отмечены как выполняемые на другой машине.

## Итог

- **Сделано:**
  - legal/store документы (`docs/legal/privacy-policy-ru.md`, `terms-and-disclaimer-ru.md`,
    `docs/store/README.md`, `listing-ru.md`, `data-safety-ru.md`, `assets-checklist.md`),
    store runbook (`docs/operations/store-release-runbook.md`) и exit report 008
    (`docs/operations/008-exit-report.md`) — черновики с фактами из кода, owner-gated и
    дисклеймерами, без выдуманных email/реквизитов;
  - `StoreReadinessTests` (6 guard-тестов) — зелёные;
  - `release.yml`: AAB dry-run (workflow_dispatch, `release-dry-run-aab`) и signed store AAB
    (`store-aab`, jarsigner/unzip/sha256, Environment release) — AAB не в GitHub Release,
    APK/update-manifest не изменены;
  - 008 tasks (T008/T009/T012/T017 подтверждены, T010/T011 остаются `- [-]`), spec.md
    (AC-006/AC-009 остаются `- [ ]`), README/release-runbook/THIRD-PARTY-NOTICES честно обновлены.
- **Чем проверено:** `StoreReadinessTests` 6/6; `dotnet build BabyMonitor.slnx -c Release` — 0/0;
  `dotnet test --no-build -c Release` — 795/795 (Domain 48, Architecture 110, Infrastructure 232,
  Application 405); `rg` по битой кодировке пуст; `git diff --check` чист. Ниже вставлен вывод команд.

```text
$ dotnet test tests\BabyMonitor.Architecture.Tests\BabyMonitor.Architecture.Tests.csproj --filter "FullyQualifiedName~StoreReadinessTests" -v:q
Пройден!   : не пройдено     0, пройдено     6, пропущено     0, всего     6 - BabyMonitor.Architecture.Tests.dll (net10.0)

$ dotnet build BabyMonitor.slnx -c Release -v:q
Сборка успешно завершена.
    Предупреждений: 0
    Ошибок: 0

$ dotnet test BabyMonitor.slnx --no-build -c Release -v:q
Пройден!   : не пройдено     0, пройдено    48, пропущено     0, всего    48 - BabyMonitor.Domain.Tests.dll (net10.0)
Пройден!   : не пройдено     0, пройдено   110, пропущено     0, всего   110 - BabyMonitor.Architecture.Tests.dll (net10.0)
Пройден!   : не пройдено     0, пройдено   232, пропущено     0, всего   232 - BabyMonitor.Infrastructure.Tests.dll (net10.0)
Пройден!   : не пройдено     0, пройдено   405, пропущено     0, всего   405 - BabyMonitor.Application.Tests.dll (net10.0)
TEST_EXIT=0  (итого 795/795)

$ dotnet format BabyMonitor.slnx --verify-no-changes --no-restore -v:q   # свежая копия без bin/obj/.git/global.json
FORMAT_EXIT=0

$ dotnet list BabyMonitor.slnx package --vulnerable --include-transitive
Все 9 проектов: «не содержит уязвимых пакетов для текущих источников». VULN_EXIT=0
```
- **Проверить на другой машине:** см. раздел «Что осталось на другой машине» ниже —
  Android/AAB publish (dry-run и signed), YAML/release workflow, GitHub Actions, реальные
  скриншоты/устройства, стор-ревью, юридическая проверка privacy/terms владельцем/юристом.
- **Решение:** `DECISIONS.md`

## Что осталось на другой машине

> Все внешние проверки — на другой машине (владелец). В этом окружении выполнялись только
> build/test/format/vuln на SDK 11; Android/AAB/CI/store/device здесь не проверялись.

### 1. Получить ветку

```bash
git clone --branch feature/gold-standard https://github.com/Dzirt089/baby-monitor.git
cd baby-monitor
# или в существующем клоне:
git fetch origin feature/gold-standard
git checkout feature/gold-standard
git pull --ff-only origin feature/gold-standard
git log --oneline -3   # ожидается 9fd3cf3 (или новее) и b323b78
```

**Требования:** .NET SDK `10.0.400` из `global.json` (`dotnet --version`), Android workload
(`dotnet workload install android`), JDK 17+ (CI — Temurin 21), Android SDK platform `android-36`,
build-tools `36.0.0`, platform-tools; при необходимости задать `ANDROID_HOME`/`ANDROID_SDK_ROOT`.

### 2. Локальный gate (обязательно)

```bash
dotnet workload restore BabyMonitor.slnx   # если android workload ещё не установлен
dotnet restore BabyMonitor.slnx
dotnet build BabyMonitor.slnx --no-restore -c Release
dotnet format BabyMonitor.slnx --verify-no-changes --no-restore
dotnet list BabyMonitor.slnx package --vulnerable --include-transitive
dotnet test BabyMonitor.slnx --no-build -c Release
```

Ожидается: build — 0 ошибок / 0 предупреждений; format — exit 0; vuln — уязвимых пакетов нет;
тесты — **795/795** (Domain 48, Architecture 110, Infrastructure 232, Application 405),
включая `StoreReadinessTests` 6/6.

### 3. Android / AAB dry-run (unsigned, без секретов)

```bash
dotnet publish src/BabyMonitor.App/BabyMonitor.App.csproj \
  -c Release -f net10.0-android --no-restore \
  -p:AndroidPackageFormat=aab -p:AndroidKeyStore=false \
  -o artifacts/dry-run-aab
ls artifacts/dry-run-aab/*.aab
unzip -l artifacts/dry-run-aab/*.aab | grep 'base/manifest/AndroidManifest.xml'
```

Ожидается: AAB собирается; это диагностический unsigned/dry-run артефакт, не для публикации.

### 4. GitHub Actions: dry-run AAB

Actions → **Release** → **Run workflow** → ветка `feature/gold-standard` (`workflow_dispatch`).
Проверить: verify job зелёный; artifact `release-dry-run-aab` (хранение 7 дней); GitHub Release
не создан; production-подпись не использовалась.

### 5. GitHub Actions: signed store AAB (владелец, после настройки Environment `release`)

- Secrets Environment `release`: `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEY_ALIAS`,
  `ANDROID_KEY_PASSWORD`, `ANDROID_KEYSTORE_PASSWORD` (только в GitHub, не в репозиторий).
- В `CHANGELOG.md` должна быть секция `## [<VERSION>]` для нового тега; тег
  `vMAJOR.MINOR.PATCH` создаёт/пушит владелец.
- После run: artifact `store-aab` (14 дней, с `app-release.aab.sha256`); `Create GitHub Release`
  содержит только APK/sha256/update-manifest (без `.aab`/`store-aab`); подпись не `CN=Android Debug`.
- Скачать и проверить:

```bash
sha256sum -c app-release.aab.sha256
jarsigner -verify artifacts/store-aab/*.aab
jarsigner -verify -verbose -certs artifacts/store-aab/*.aab | grep 'CN=Android Debug'   # не должно находиться
unzip -l artifacts/store-aab/*.aab | grep 'base/manifest/AndroidManifest.xml'
```

### 6. Стор (вручную, owner-gated)

- Выбрать магазин (Google Play / RuStore / только GitHub Releases), контактный email/сайт,
  юридические реквизиты, видимость репозитория; решить `REQUEST_INSTALL_PACKAGES`/side-load
  автообновление vs политика магазина и Play App Signing (влияние на сертификат side-load).
- Проверить владельцем/юристом `docs/legal/privacy-policy-ru.md` и
  `terms-and-disclaimer-ru.md`, а также SIPSorcery Additional Use Restriction.
- Подготовить ассеты по `docs/store/assets-checklist.md` (иконка 512×512, feature graphic
  1024×500, 2–8 реальных скриншотов), заполнить листинг по `docs/store/listing-ru.md`,
  Data Safety и FGS declarations по `docs/store/data-safety-ru.md`; загрузить AAB вручную;
  стор-ревью и публикация — только владелец.
- Закрыть device-матрицу 007 (OEM/soak/a11y/calls/BT/TalkBack и др.).

### 7. Открытые задачи 008

- Owner-gated/blocked: **T004, T006, T010, T011, T013**; критерии **AC-006, AC-009** остаются
  открытыми (`- [ ]`).
- Не закрыты и требуют решений/полных процедур: **T003** (ротация keystore/dry-run после неё),
  **T005** (rollback), **T007** (лицензия/third-party после решения T006), **T014** (полный
  incident runbook), **T015** (финальный release checklist).
- Подробности: `docs/operations/008-exit-report.md`, `.specify/specs/008-release-readiness/tasks.md`.
