# 008 Exit Report — Release readiness & distribution (черновик)

> Черновик. Статусы owner-gated пунктов честные: ничего из внешнего не закрыто фиктивно.
> Стор не публикован; AAB/CI и внешние проверки — на другой машине.

## Что готово

- **Phase 0–3** выполнены: базовая цепочка, UI/тема, инженерный стандарт, подготовка к стору.
- **Side-load releases** работают: v0.2.0/v0.3.0/v0.3.1 (и далее v0.4.x–v0.6.0) через GitHub
  Releases — подписанный APK + SHA-256.
- **Release gates**: build Release (warnings as errors), тесты, format, vuln scan, architecture
  tests, CI.
- **Документы Phase 3**: legal (privacy, terms/disclaimer), store-досье (README, listing,
  data-safety, assets checklist), store-release-runbook; в store README добавлены технические поля
  T012 (`minSdk 24`, `targetSdk 36`, `Content rating`), в privacy/data-safety — временный кэш APK.
- **AAB-сборка**: dry-run и подписанный store AAB в release workflow (артефакты
  `release-dry-run-aab`, `store-aab`; AAB не публикуется в GitHub Release). Сами шаги workflow
  проверяются на другой машине/CI (signing secrets и Android SDK здесь недоступны).
- **Release-документы 008**: release-runbook, store-release-runbook, THIRD-PARTY-NOTICES
  актуализированы; owner-gated пункты не закрыты.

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
  T005 (rollback описан лишь частично), T007 (SIPSorcery restriction помечена, но лицензия проекта
  — T006 — не решена), T013 (version policy 1.0.0), T014 (incident runbook — черновик),
  T015 (финальный release checklist не создан). T010/T011 остаются blocked, AC-006/AC-009 — открыты.

## Что осталось сделать на другой машине

Полный чек-лист с командами — `02-с-нуля/TASK.md`, раздел «Что осталось на другой машине».

1. **Получить ветку:** `feature/gold-standard`, ожидаемый HEAD `9fd3cf3` или новее
   (`git fetch origin feature/gold-standard`, `git checkout feature/gold-standard`,
   `git pull --ff-only origin feature/gold-standard`).
2. **Локальный gate:** .NET SDK `10.0.400` из `global.json`, Android workload, JDK 17+, Android SDK
   platform `android-36` / build-tools `36.0.0`; выполнить:
   `dotnet restore BabyMonitor.slnx`, `dotnet build BabyMonitor.slnx --no-restore -c Release`,
   `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore`,
   `dotnet list BabyMonitor.slnx package --vulnerable --include-transitive`,
   `dotnet test BabyMonitor.slnx --no-build -c Release`. Ожидается: build 0/0, format exit 0,
   уязвимых пакетов нет, тесты **795/795** (включая `StoreReadinessTests` 6/6).
3. **Android/AAB dry-run без секретов:** `dotnet publish src/BabyMonitor.App/BabyMonitor.App.csproj
   -c Release -f net10.0-android --no-restore -p:AndroidPackageFormat=aab -p:AndroidKeyStore=false
   -o artifacts/dry-run-aab`; проверить наличие `*.aab` и `base/manifest/AndroidManifest.xml`.
4. **GitHub Actions dry-run AAB:** Actions → Release → Run workflow → `feature/gold-standard`;
   проверить artifact `release-dry-run-aab` (7 дней), отсутствие GitHub Release и production-подписи.
5. **GitHub Actions signed store AAB (владелец):** secrets Environment `release`
   (`ANDROID_KEYSTORE_BASE64`, `ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD`,
   `ANDROID_KEYSTORE_PASSWORD`), секция `## [<VERSION>]` в `CHANGELOG.md`, тег `vMAJOR.MINOR.PATCH`;
   проверить artifact `store-aab` (14 дней, `app-release.aab.sha256`), `Create GitHub Release`
   только с APK/sha256/update-manifest, подпись не `CN=Android Debug`; локально:
   `sha256sum -c app-release.aab.sha256`, `jarsigner -verify`, `unzip -l ... base/manifest/AndroidManifest.xml`.
6. **Стор (владелец, вручную):** выбор магазина/контактов/видимости, юридическая проверка
   privacy/terms и SIPSorcery Additional Use Restriction, решение по `REQUEST_INSTALL_PACKAGES`/
   side-load автообновлению и Play App Signing, ассеты по `docs/store/assets-checklist.md` (512×512,
   1024×500, 2–8 реальных скриншотов), листинг/Data Safety/FGS declarations, ручная загрузка AAB,
   стор-ревью и публикация.
7. **Device-матрица 007:** OEM/soak/a11y/calls/BT/TalkBack и остальные незакрытые device-проверки.
8. **Открытые задачи 008:** T004/T006/T010/T011/T013 (owner-gated/blocked), AC-006/AC-009,
   а также T003/T005/T007/T014/T015 (требуют решений/полных процедур владельца).
