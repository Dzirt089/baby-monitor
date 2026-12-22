# Store release runbook (черновик)

> Черновик. Публикация в магазине, выбор магазина, контакты и подпись — **owner-gated**.
> Все шаги загрузки/отправки выполняет владелец вручную; агент не публикует приложение.

## 0. Предварительные owner-gated решения

Перед публикацией владелец фиксирует:

- выбор магазина (Google Play / RuStore / только GitHub Releases) и видимость репозитория;
- контактный email/сайт поддержки и юридические реквизиты;
- платные аккаунты/сервисы магазина;
- Play App Signing и влияние на side-load автообновление;
- `REQUEST_INSTALL_PACKAGES` / автообновление (оставить или менять флейвор);
- major-версия 1.0.0 и политика версионирования.

## 1. Документы

- Legal: [privacy-policy-ru.md](../legal/privacy-policy-ru.md),
  [terms-and-disclaimer-ru.md](../legal/terms-and-disclaimer-ru.md).
- Store: [README](../store/README.md), [listing-ru.md](../store/listing-ru.md),
  [data-safety-ru.md](../store/data-safety-ru.md),
  [assets-checklist.md](../store/assets-checklist.md).
- Release: [release-runbook.md](release-runbook.md).

## 2. Сборка AAB (вручную)

Независимая проверка сборки AAB без подписи (dry-run):

```powershell
dotnet publish src/BabyMonitor.App/BabyMonitor.App.csproj -c Release -f net10.0-android --no-restore -p:AndroidPackageFormat=aab -p:AndroidKeyStore=false -o artifacts/store-aab-dry-run
```

Подписанная store-сборка AAB использует постоянный keystore и secreты только из GitHub
Environment `release` (секреты в репозиторий не попадают):

- `ANDROID_KEYSTORE_BASE64`
- `ANDROID_KEY_ALIAS`
- `ANDROID_KEY_PASSWORD`
- `ANDROID_KEYSTORE_PASSWORD`

Подписанная сборка AAB (как и APK) также требует repo/environment variable
`RELEASE_SIGNING_CERT_SHA256` — SHA-256 сертификата release keystore для pinning подписи
(см. [release-runbook.md](release-runbook.md)); без неё release job падает до публикации.

AAB собирается в release workflow (см. `.github/workflows/release.yml`). Артефакты:

- `release-dry-run-aab` — диагностический unsigned AAB (только `workflow_dispatch`), хранение
  7 дней; без production-подписи, не для публикации; не прикладывается к GitHub Release.
- `store-aab` — подписанный AAB из release job (только push тега, Environment `release`),
  хранение 14 дней; в состав входит `app-release.aab.sha256`.

AAB **не** прикладывается к GitHub Release и не меняет `update-manifest.json` (side-load APK
не ломается). AAB не публикуется в GitHub Release вообще — он доступен только как artifact
workflow для ручной загрузки владельцем в выбранный магазин.

## 3. Скачивание и проверка артефакта

Скачать artifact workflow: GitHub → Actions → нужный run → блок `Artifacts` → `release-dry-run-aab`
(verify job, dry-run) или `store-aab` (release job).

Проверить артефакт:

- Сверить SHA-256: `sha256sum -c app-release.aab.sha256` (в каталоге с файлом и checksum);
  убедиться, что сообщение `OK` относится к скачанному файлу.
- Проверить подпись: `jarsigner -verify <файл>.aab`. Для store-артефакта убедиться, что
  сертификат **не** `CN=Android Debug` (workflow это уже проверяет): `jarsigner -verify -verbose -certs <файл>.aab`.
- Проверить содержимое: `unzip -l <файл>.aab` — должен присутствовать
  `base/manifest/AndroidManifest.xml`.

## 4. Ручная загрузка в магазин

- Загрузку AAB, заполнение листинга, Data Safety и FGS declarations выполняет **владелец**
  вручную в выбранном магазине (Google Play / RuStore — owner-gated).
- Ответы Data Safety: «No data collected», «No data shared» — см.
  [data-safety-ru.md](../store/data-safety-ru.md).
- `REQUEST_INSTALL_PACKAGES` и side-load автообновление — права, которые магазин может
  трактовать по-своему (policy owner-gated); решение по флейвору/автообновлению — владелец.
- AAB не публикуется в GitHub Release и не используется side-load автообновлением.

## 5. Play App Signing и side-load

- Play App Signing меняет/дополнительно подписывает APK магазина **сертификатом магазина**:
  приложение, установленное из Google Play, обновляется подписью магазина, а не release keystore
  проекта.
- Side-load APK из GitHub Releases подписан **постоянным release keystore проекта**. На
  side-load APK Play App Signing не влияет — его подпись не меняется.
- Подписи каналов **разные**, поэтому Android требует совпадения сертификата для обновления
  «поверх»: side-load APK **не сможет обновить** приложение, установленное из Play (и наоборот).
  Пользователь выбирает один канал установки (Play или GitHub Releases).
- Решение о публикации в Play и использовании Play App Signing — **owner-gated**.

## 6. Rollback / инцидент

- Rollback обычного релиза — установка предыдущей версии приложения; см.
  [release-runbook.md](release-runbook.md).
- Отзыв релиза/тега — только владелец.
- При критическом дефекте/утечке — согласованное исправление и честное уведомление
  (см. release-runbook).

## 7. Ссылки

- [docs/store/README.md](../store/README.md)
- [release-runbook.md](release-runbook.md)
- [008-exit-report.md](008-exit-report.md)
