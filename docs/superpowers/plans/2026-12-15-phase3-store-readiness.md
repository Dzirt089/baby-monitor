# План Phase 3: подготовка к публикации в сторе

**Спека:** `docs/superpowers/specs/2026-12-15-phase3-store-readiness-design.md`
**Ветка:** `feature/gold-standard`
**Порядок:** подпункты отдельными коммитами/push через тестера → писателя кода → ревьюера.
**Проверки:** все внешние проверки (Android-сборка/AAB/CI/store/device) будут на другой
машине; здесь выполняем доступные build/test/format/vuln и честно фиксируем ограничения.
**Статус:** 3.1–3.4 выполнены и запушены (`b323b78`, `9fd3cf3`, HEAD `9dc141f`); ревью MERGE, тесты 795/795.
Осталось только на другой машине/владельцем — чек-лист с командами:
`02-с-нуля/TASK.md` (раздел «Что осталось на другой машине») и
`docs/operations/008-exit-report.md`.

## 3.1. Юридические документы и store-досье

- Тестер: guard-тесты `StoreReadinessTests` на наличие/маркеры legal/store документов
  (сначала падают).
- Писатель:
  - `docs/legal/privacy-policy-ru.md`, `docs/legal/terms-and-disclaimer-ru.md`;
  - `docs/store/README.md`, `listing-ru.md`, `data-safety-ru.md`, `assets-checklist.md`;
  - `docs/operations/store-release-runbook.md` (часть про документы/ссылки; AAB-раздел
    дополняется в 3.2).
- Ревьюер: факты совпадают с кодом (permissions, trusted store, GitHub Releases, no
  analytics/ads/accounts, allowBackup=false); нет выдуманных email/реквизитов; owner-gated
  перечислены; документы на русском, без юридических гарантий.
- Проверка: guard-тесты зелёные, ссылки/пути валидны. Коммит/push.

## 3.2. AAB-сборка в workflow

- Тестер: guard-тесты `StoreReadinessTests` на `release.yml`: dry-run AAB (`workflow_dispatch`,
  `AndroidPackageFormat=aab`, `AndroidKeyStore=false`, upload-artifact `release-dry-run-aab`),
  signed store AAB в release job (Environment release, `AndroidKeyStore=true`, jar/unzip
  verify, sha256, upload-artifact `store-aab`), AAB отсутствует в `gh release create`,
  APK/update-manifest не изменены.
- Писатель:
  - изменить `.github/workflows/release.yml`: verify dry-run AAB + upload; release signed
    store AAB + verify + sha256 + upload artifact; summary/подписи;
  - дополнить `docs/operations/store-release-runbook.md` разделом AAB (где artifact, как
    проверить SHA-256/jarsigner, ручная загрузка в выбранный магазин, Play App Signing и
    side-load совместимость).
- Ревьюер: YAML-синтаксис/отступы, шаги не ломают существующий APK release и update-manifest,
  секреты не утекают в логи/артефакты, AAB не публикуется в GitHub Release.
- Проверка: build/test/format локально; YAML/Android AAB — на другой машине/CI. Коммит/push.

## 3.3. 008, release runbook и README

- Писатель/доки:
  - `docs/operations/008-exit-report.md` — готовность 008, owner-gated, риски (SIPSorcery
    restriction, REQUEST_INSTALL_PACKAGES, Play App Signing, отсутствие контактов, device
    matrix 007, store choice);
  - `.specify/specs/008-release-readiness/tasks.md` — отметить только реально выполненные
    doc-задачи, owner-gated оставить;
  - `docs/operations/release-runbook.md` — нейтральная видимость репозитория, ссылка на
    store runbook/AAB;
  - `README.md` — ссылки на legal/store docs и порядок подготовки AAB;
  - `THIRD-PARTY-NOTICES.md` — сверка пакетов/версий (по факту), пометка про SIPSorcery
    Additional Use Restriction.
- Тестер: guard на ссылки README/008/exit report и на то, что owner-gated не закрыты
  фиктивно (например, T010/T011 остаются blocked, AC-006/AC-009 не `[x]`).
- Ревьюер: честность статусов, нет выдуманных закрытых AC/задач, документы согласованы.
- Проверка: guard-тесты. Коммит/push.

## 3.4. Финализация

- Обновить `02-с-нуля/TASK.md` (прогресс, критерии, итог), `CHANGELOG.md` (Phase 3).
- Финальная проверка здесь: `dotnet build -c Release`, `dotnet test --no-build -c Release`,
  `dotnet format --verify-no-changes --no-restore` на копии без global.json,
  `dotnet list package --vulnerable --include-transitive`.
- Явно записать, что Android/AAB/CI/store/device-проверки выполняются на другой машине.
- Коммит/push.

## Риски

- Юридические тексты — черновики; владелец/юрист должен проверить перед публикацией.
- `REQUEST_INSTALL_PACKAGES` и side-load автообновление могут конфликтовать с политикой
  магазина; менять поведение/флейворы без решения владельца нельзя.
- Play App Signing меняет сертификат подписи → side-load автообновление может перестать
  принимать обновления; зафиксировать в runbook/exit report.
- AAB-шаги нельзя полноценно проверить без signing secrets и Android SDK на этой машине;
  проверка — на другой машине/CI.
- SIPSorcery Additional Use Restriction и отсутствие email/сайта поддержки — owner/legal
  review до публикации.
