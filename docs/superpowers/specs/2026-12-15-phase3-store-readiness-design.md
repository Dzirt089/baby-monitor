# 2026-12-15 — Phase 3: подготовка к публикации в сторе

**Статус:** выполнено — 3.1–3.4 реализованы и запушены (коммиты `b323b78`, `9fd3cf3`, `9dc141f`);
внешние проверки (Android/AAB/CI/стор/устройства) — на другой машине (владелец).
Исходно: принято в реализацию (владелец: «Продолжай по плану, спекам, какая фаза
следующая. Все проверки будут проводиться на другой машине»).

## Цель

Подготовить репозиторий к публикации приложения в сторе без публикации, без работы с
секретами/keystore и без выбора магазина за владельца: юридические документы, store-досье,
AAB-сборка в workflow (dry-run и подписанный store-артефакт) и актуализация release-документов.

## Основа

- `MOBILE.md`, `AGENTS_baby_monitor.md`, `.specify/memory/constitution.md`.
- `.specify/specs/008-release-readiness/spec.md`, `plan.md`, `tasks.md` (AC-006..AC-009,
  T003, T005, T007-T009, T012, T014, T015, T017).
- `docs/operations/release-runbook.md`, ADR-0008/0009/0010/0012.
- Реальные факты кода: permissions/manifest, SharedPreferences trusted store, GitHub Releases
  update source, отсутствие аккаунтов/аналитики/рекламы, `allowBackup=false`, AAB уже
  собирается .NET Android, но не воспроизводится workflow.

## Что входит в Phase 3

### 3.1. Юридические документы и store-досье (docs)

- `docs/legal/privacy-policy-ru.md` — политика конфиденциальности на русском по фактам кода:
  аудио не пишется/не хранится/не отправляется в облако; нет аккаунтов, аналитики, рекламы;
  локальные данные (trusted store: публичный SPKI/fingerprint/роль/время, настройки
  автообновления); разрешения (микрофон только Child, камера только QR, уведомления,
  foreground service, LAN, INTERNET только для проверки/скачивания обновлений с GitHub
  Releases); `allowBackup=false`; удаление данных через очистку данных/удаление приложения;
  контакт — GitHub Issues репозитория; применимость к родителям/взрослым, не для детей.
  Пометка «черновик для проверки владельцем/юристом», без выдуманных реквизитов/email.
- `docs/legal/terms-and-disclaimer-ru.md` — условия использования и дисклеймер: приложение
  «как есть», не медицинское изделие, не заменяет наблюдение взрослого, зависит от Wi-Fi/
  OEM-ограничений, обновления side-load/GitHub Releases, отсутствие гарантий; без выдуманных
  юридических реквизитов; пометка о проверке владельцем.
- `docs/store/listing-ru.md` — название, короткое (≤80 символов) и полное описание, категория
  (Parenting/Tools), теги, контакт/поддержка (GitHub Issues), privacy URL (после merge в
  `main`: `https://github.com/Dzirt089/baby-monitor/blob/main/docs/legal/privacy-policy-ru.md`),
  отсутствие рекламы/покупок/аккаунтов, дисклеймер; варианты для Google Play/RuStore.
- `docs/store/data-safety-ru.md` — таблица permission → использование → collected/shared:
  «No data collected/shared», локальные данные не покидают устройство; camera/mic не
  сохраняются; интернет только GitHub Releases; FGS declarations (microphone/mediaPlayback);
  риск `REQUEST_INSTALL_PACKAGES` и `INTERNET` для Play; пометка owner-gated решение по
  флейвору/автообновлению; без утверждения, что форма уже отправлена.
- `docs/store/assets-checklist.md` — что нужно подготовить владельцу: 512×512 icon, 1024×500
  feature graphic, 2–8 скриншотов телефона (нужны реальные устройства/эмулятор на другой
  машине), тексты/локализация; существующие adaptive icon/mipmap; никаких фейковых скриншотов.
- `docs/store/README.md` — индекс store-досье, owner-gated решения (магазин, публикация,
  контактный email/сайт, платные аккаунты, Play App Signing, `REQUEST_INSTALL_PACKAGES`,
  major-версия, публичность), различия Google Play/RuStore, ссылки на документы.

### 3.2. AAB-сборка в workflow (без публикации и без секретов в репо)

- `.github/workflows/release.yml`, verify job (`workflow_dispatch`):
  - шаг «Publish unsigned dry-run AAB (manual dispatch only)»:
    `dotnet publish src/BabyMonitor.App/BabyMonitor.App.csproj -c Release -f net10.0-android
    --no-restore -p:AndroidPackageFormat=aab -p:AndroidKeyStore=false -o artifacts/dry-run-aab`
    (без публикации в GitHub Release);
  - upload-artifact `release-dry-run-aab` (`artifacts/dry-run-aab/*.aab`, 7 дней, error если нет);
  - расширить summary dry-run: APK и AAB — только диагностика, без production-подписи/релиза.
- `.github/workflows/release.yml`, release job (только tag push, Environment release):
  - шаг «Publish signed store AAB» после APK/verify (использует тот же временный keystore и
    signing env-переменные): `dotnet publish ... -p:AndroidPackageFormat=aab -p:AndroidKeyStore=true
    ... -o artifacts/store-aab` (те же `BabyMonitorVersion*`);
  - проверка: `jarsigner -verify` (или доступный проверочный инструмент) на AAB, наличие
    `base/manifest/AndroidManifest.xml` в zip (`unzip -l`), SHA-256 → `app-release.aab.sha256`;
  - upload-artifact `store-aab` (14 дней, `if-no-files-found: error`), **не** добавлять AAB в
    GitHub Release и не менять update-manifest.json — side-load APK/автообновление не ломаем;
  - не менять `AndroidPackageFormat` по умолчанию в csproj, не менять ApplicationId.
- Если sha256/имя файла AAB отличается от ожидаемого — использовать glob (`*.aab`), не
  хардкодить имя.

### 3.3. Release-документы и 008

- `docs/operations/store-release-runbook.md` — пошаговая инструкция владельцу/другой машине:
  сборка AAB (workflow/локально), где скачать artifact/store-aab, проверка SHA-256,
  ручная загрузка в выбранный магазин (Play Console/RuStore — owner-gated), Data Safety,
  privacy URL, FGS declaration, signing/Play App Signing и влияние на side-load
  автообновление, rollback/incident ссылки; никаких публичных действий агента.
- `docs/operations/008-exit-report.md` — что готово по 008, что owner-gated/blocked, риски
  публикации (SIPSorcery Additional Use Restriction — проверить перед публикацией,
  `REQUEST_INSTALL_PACKAGES`, смена подписи Play App Signing, отсутствие email/сайта,
  незакрытая device-матрица 007), честные ограничения.
- Обновить `.specify/specs/008-release-readiness/tasks.md`: отметить выполненные doc-задачи
  (T003, T005, T007, T008, T009, T012, T014, T015, T017 — только если артефакт реально
  создан); owner-gated T004/T006/T010/T011/T013 оставить как есть/blocked. Не закрывать
  AC-006/AC-009 без владельца; AC-007/AC-008 отметить частично/по факту.
- `README.md`: ссылки на `docs/legal/*`, `docs/store/*`, `docs/operations/store-release-runbook.md`,
  пометка про AAB-artifact и owner-gated публикацию; исправить устаревшее «Private repo» в
  `docs/operations/release-runbook.md` на нейтральное «видимость репозитория — по решению
  владельца» (если не противоречит фактическому состоянию).
- `THIRD-PARTY-NOTICES.md`: сверить версии пакетов с `Directory.Packages.props`/
  `dotnet list package --include-transitive`; при расхождении — дописать, не удаляя лицензии;
  явно отметить SIPSorcery Additional Use Restriction как пункт проверки владельцем перед
  публикацией.

### 3.4. Guard-тесты и финализация

- `tests/BabyMonitor.Architecture.Tests/StoreReadinessTests.cs`:
  - существуют обязательные документы (`privacy-policy-ru.md`, `terms-and-disclaimer-ru.md`,
    `listing-ru.md`, `data-safety-ru.md`, `assets-checklist.md`, `store/README.md`,
    `store-release-runbook.md`, `008-exit-report.md`);
  - privacy policy содержит ключевые факты (аудио не записывается/не отправляется, нет
    аккаунтов/аналитики/рекламы, локальный trusted store, GitHub Releases, контакт);
  - data-safety содержит «No data collected», FGS microphone/mediaPlayback и риск
    `REQUEST_INSTALL_PACKAGES`;
  - `release.yml` содержит `AndroidPackageFormat=aab`/`AndroidKeyStore=false` dry-run и
    `store-aab` upload/verify, при этом GitHub Release по-прежнему получает APK/SHA/update-manifest,
    а AAB не добавляется в `gh release create`;
  - `README.md` ссылается на legal/store docs; TASK/008 ссылки согласованы.
- `02-с-нуля/TASK.md`: критерии, прогресс, итог; `CHANGELOG.md`: Phase 3 (подготовка к стору).
- Финальная проверка в этом окружении: build Release, все тесты, format (копия без global.json
  или CI), vuln scan. **Все проверки на другой машине** (включая Android/AAB/device/store
  review) выполняются владельцем; в отчёте честно указать, что выполнено здесь, а что — там.

## Границы

- Не публиковать приложение, не создавать аккаунты/платные сервисы, не выбирать магазин за
  владельца, не менять видимость репозитория/релизов.
- Не трогать signing secrets/Environment `release`/keystore, не менять ApplicationId/
  versionCode/подпись; не менять `global.json`; не добавлять NuGet-пакеты.
- Не менять media transport, pairing, роли, протокол, пороги attention, UX-сценарии.
- Не заявлять store approval/device-проверки/юридическую экспертизу выполненными.
- Юридические тексты — черновики для проверки владельцем/юристом; не выдумывать реквизиты.

## Критерии приёмки

- Созданы и связаны legal/store документы; privacy/data-safety соответствуют фактическому
  поведению кода; нет выдуманных контактов/реквизитов; owner-gated пункты явно перечислены.
- AAB dry-run и signed store artifact шаги добавлены в release workflow; APK/update-manifest
  не сломаны; AAB не попадает в GitHub Release; YAML/линтеры проверяются на другой машине.
- 008 tasks/exit report/README/release runbook обновлены честно; owner-gated не закрыты
  фиктивно.
- StoreReadinessTests зелёные; build Release 0 warnings/0 errors; все тесты зелёные; format
  clean (копия/CI); vuln scan чистый; изменения запушены в `feature/gold-standard`.
