# 008 Exit Report — Release readiness & distribution (черновик)

> Черновик. Статусы owner-gated пунктов честные: ничего из внешнего не закрыто фиктивно.
> Стор не публикован; AAB/CI и внешние проверки — на другой машине.
> Актуализировано 2026-12-24: v0.7.10 (2026-12-24), 1606/1606 автотестов.

## Что готово

- **Phase 0–3** выполнены: базовая цепочка, UI/тема, инженерный стандарт, подготовка к стору.
- **Side-load releases** работают: v0.2.0/v0.3.0/v0.3.1 (и далее v0.4.x–v0.7.8) через GitHub
  Releases — подписанный APK + SHA-256 + `update-manifest.json` (с v0.5.0).
- **Release gates**: restore, build Release (warnings as errors), тесты, format, vuln scan,
  architecture tests, CI, coverage gate 60% (в CI и release verify), проверки APK/AAB
  (`zipalign -c -P 16`, fail-closed 16 KB ELF с установкой `binutils`, `apksigner`/`jarsigner`,
  `bundletool validate`/`dump manifest`), tag==props и ancestry на `main`, release notes из
  `CHANGELOG.md`. Lock-файлы NuGet не включены (требуется перегенерация под CI SDK 10.0.400 —
  решение владельца).
- **Документы Phase 3**: legal (privacy, terms/disclaimer), store-досье (README, listing,
  data-safety, assets checklist), store-release-runbook; в store README добавлены технические поля
  T012 (`minSdk 24`, `targetSdk 36`, `Content rating`), в privacy/data-safety — временный кэш APK.
- **AAB-сборка**: dry-run и подписанный store AAB в release workflow (артефакты
  `release-dry-run-aab`, `store-aab`; AAB не публикуется в GitHub Release). Сами шаги workflow
  проверяются на другой машине/CI (signing secrets и Android SDK здесь недоступны).
- **Release-документы 008**: release-runbook (rollback/hotfix/incident/post-release smoke),
  store-release-runbook, THIRD-PARTY-NOTICES (Manrope/OFL + транзитивный граф), SECURITY.md,
  CONTRIBUTING.md, threat model v0.7.8 актуализированы; owner-gated пункты не закрыты.

## Что owner-gated / blocked

- **T004** — ротация secrets/keystore: только владелец.
- **T006** — решение по лицензии проекта.
- **T010** — публичная видимость репозитория/релизов.
- **T011** — Google Play/маркеты/платные сервисы.
- **T013** — version policy и major 1.0.0.
- **AC-006** — signing chain/secrets rotation (проверка — владелец).
- **AC-009** — решение владельца по публичности/Play/major.
- Выбор магазина, контактный email/сайт, публикация, **Play App Signing** — owner-gated.
- Стор **не опубликован**: публикация, загрузка AAB, заполнение Data Safety/FGS — только
  владелец вручную после решения.

## Риски

- **SIPSorcery Additional Use Restriction** — лицензия с дополнительным ограничением
  использования; **проверить перед публикацией** (владелец/юрист).
- **`REQUEST_INSTALL_PACKAGES`** и side-load автообновление могут конфликтовать с политикой
  магазина (Google Play).
- **Play App Signing** / смена подписи: приложение из Play подписано сертификатом магазина,
  side-load APK из GitHub Releases — постоянным release keystore проекта; из-за разных подписей
  side-load APK не сможет обновляться поверх установленного из Play (нужен выбор канала или
  переустановка). На side-load APK Play App Signing не влияет; см.
  `docs/operations/store-release-runbook.md` §5.
- **Device-матрица 007**: OEM/soak/a11y/calls/BT/TalkBack и т. п. не пройдены — не заявлять
  выполненными.
- **Юридическая проверка** privacy/terms владельцем/юристом до публикации.
- Контакты (email/сайт) не указаны; контакт — GitHub Issues.

## Ограничения

- Store approval, device-проверки и юридическая экспертиза не выполнялись здесь; внешние
  проверки (Android/AAB/CI/store/device) — на другой машине у владельца.
- В этом окружении бегут только build/test/format-подобные проверки (SDK 11); AAB/подпись,
  YAML-lint workflow и store-review — на другой машине.
- Не отмечены выполненными: T003 (нет полной процедуры ротации keystore/dry-run после неё),
  T007 (SIPSorcery restriction помечена, но лицензия проекта — T006 — не решена),
  T013 (version policy 1.0.0). T005 (rollback) и T014 (incident runbook) описаны в
  `docs/operations/release-runbook.md` и `store-release-runbook.md` (процедуры не проверялись на
  реальном инциденте/rollback — owner); T015 (финальный release checklist/шаблон заметок) —
  добавлены post-release smoke и генерация заметок из CHANGELOG в release workflow.
  T010/T011 остаются blocked, AC-006/AC-009 — открыты.

## Что осталось сделать на другой машине

Полный чек-лист с командами — `02-с-нуля/TASK.md`, раздел «Что осталось на другой машине».

1. **Получить ветку:** `main`, ожидаемый HEAD `0d73106` (v0.7.8) или новее
   (`git fetch origin main`, `git checkout main`, `git pull --ff-only origin main`).
2. **Локальный gate:** .NET SDK `10.0.400` из `global.json`, Android workload, JDK 17+, Android SDK
   platform `android-36` / build-tools `36.0.0`; выполнить:
   `dotnet restore BabyMonitor.slnx`,
   `dotnet build BabyMonitor.slnx --no-restore -c Release`,
   `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore`,
   `dotnet list BabyMonitor.slnx package --vulnerable --include-transitive`,
   `dotnet test BabyMonitor.slnx --no-build -c Release`. Ожидается: build 0/0, format exit 0,
   уязвимых пакетов нет, тесты **1606/1606** (Domain 48, Application 891, Infrastructure 350,
   Architecture 317, включая `StoreReadinessTests` 15/15).
3. **Android/AAB dry-run без секретов:** `dotnet publish src/BabyMonitor.App/BabyMonitor.App.csproj
   -c Release -f net10.0-android --no-restore -p:AndroidPackageFormat=aab -p:AndroidKeyStore=false
   -o artifacts/dry-run-aab`; проверить наличие `*.aab` и `base/manifest/AndroidManifest.xml`.
4. **GitHub Actions dry-run AAB:** Actions → Release → Run workflow → `main`;
   проверить artifact `release-dry-run-aab` (7 дней), отсутствие GitHub Release и production-подписи.
5. **GitHub Actions signed store AAB (владелец):** secrets Environment `release`
   (`ANDROID_KEYSTORE_BASE64`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`,
   `ANDROID_KEYSTORE_PASSWORD`), секция `## [<VERSION>]` в `CHANGELOG.md`, тег `vMAJOR.MINOR.PATCH`
   на `main`, совпадающий с `Directory.Build.props`;
   проверить artifact `store-aab` (14 дней, `app-release.aab.sha256`), `Create GitHub Release`
   только с APK/sha256/update-manifest, подпись не `CN=Android Debug`; в логе verify/release —
   `zipalign -c -P 16`, ELF 16 KB, `bundletool validate`/`dump manifest`; локально:
   `sha256sum -c app-release.aab.sha256`, `jarsigner -verify`, `unzip -l ... base/manifest/AndroidManifest.xml`.
6. **Стор (владелец, вручную):** выбор магазина/контактов/видимости, юридическая проверка
   privacy/terms и SIPSorcery Additional Use Restriction, решение по `REQUEST_INSTALL_PACKAGES`/
   side-load автообновлению и Play App Signing, ассеты по `docs/store/assets-checklist.md` (512×512,
   1024×500, 2–8 реальных скриншотов), листинг/Data Safety/FGS declarations, ручная загрузка AAB,
   стор-ревью и публикация.
7. **Device-матрица 007:** OEM/soak/a11y/calls/BT/TalkBack и остальные незакрытые device-проверки.
8. **Открытые задачи 008:** T004/T006/T010/T011/T013 (owner-gated/blocked), AC-006/AC-009,
   а также T003/T007 (требуют решений владельца); T005/T014 — процедуры rollback/incident
   добавлены в `release-runbook.md`, но не проверялись на реальном инциденте (owner).
