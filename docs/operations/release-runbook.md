# Release runbook (ручные действия владельца)

Документ фиксирует, что уже настроено и что осталось сделать до первого release.
Секреты и keystore в репозиторий не попадают.

## Уже настроено

- Репозиторий `Dzirt089/baby-monitor`, default branch `main`; репозиторий **публичный** по
  решению владельца (см. README и [store-release-runbook](store-release-runbook.md)).
- Workflows `CI` и `Release` зарегистрированы на default branch; `Dependabot alerts` и
  `automated security fixes` включены; Actions default permissions = read.
- Environment `release` создан.
- Repository variable `RELEASE_SIGNING_CERT_SHA256` настроена (публичный SHA-256 сертификата
  release keystore, сверенный с подписанным APK v0.7.3; в Git/логи секреты не попадают).
- Environment secrets `release`: `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEY_ALIAS`,
  `ANDROID_KEY_PASSWORD`, `ANDROID_KEYSTORE_PASSWORD` (значения записаны, в Git/логи не попадают).
- Постоянный release keystore создан вне репозитория, в защищённом хранилище владельца
  (путь, alias и пароли в репозиторий не записываются): RSA 4096, срок 100 лет.
  **Обязательно сделать offline-бэкап keystore и паролей.** Потеря keystore делает обновления
  приложения невозможными.
- Milestone `MVP` создан; labels `type:*`, `area:*`, `status:blocked`, `skip-changelog` созданы.

## Переменная `RELEASE_SIGNING_CERT_SHA256` (обязательна)

Release workflow сверяет SHA-256 сертификата подписи release APK и store AAB с
`vars.RELEASE_SIGNING_CERT_SHA256`. Переменная (не секрет) задаётся в GitHub:
Settings → Secrets and variables → Actions → Variables — на уровне репозитория или environment
`release` (если задана на обоих уровнях, действует environment; release job использует
`environment: release`). Это публичный отпечаток сертификата release keystore; менять его без
ротации keystore нельзя.

Как получить SHA-256 сертификата (64 hex-символа):

- из keystore (локально, вне репозитория):
  `keytool -list -v -keystore release.keystore -alias "$ANDROID_KEY_ALIAS"` — строка `SHA256: ...`
  в блоке сертификата;
- из подписанного APK: `apksigner verify --print-certs <signed.apk>` — строка
  `Signer #1 certificate SHA-256 digest: ...` (или
  `keytool -printcert -jarfile <signed.apk>` — строка `SHA256: ...`);
- из подписанного AAB: `keytool -printcert -jarfile <signed.aab>` — строка `SHA256: ...`;
  если keytool не открывает файл по расширению `.aab`, извлеките сертификат:
  `unzip -l <signed.aab> 'META-INF/*'` → `unzip -p <signed.aab> META-INF/<signer>.RSA > signer.rsa`
  (подойдёт `.RSA`, `.EC` или `.DSA`) → `keytool -printcert -file signer.rsa`.

Нормализация: workflow удаляет пробелы и двоеточия и приводит обе строки к нижнему регистру
(`tr -d '[:space:]:' | tr '[:upper:]' '[:lower:]'`), поэтому допустимы как `AA:BB:...` из
keytool/apksigner, так и сплошные 64 hex-символа в любом регистре. Для AAB дополнительно
проверяется длина 64 символа. Значение можно задать из CLI:
`gh variable set RELEASE_SIGNING_CERT_SHA256 --body "<64 hex>"` (для environment —
`gh variable set RELEASE_SIGNING_CERT_SHA256 --env release --body "<64 hex>"`).

Без переменной или при пустом/несовпадающем значении release job падает до публикации: шаги
«Verify APK metadata and signing certificate» и «Publish signed store AAB» завершаются ошибкой
`vars.RELEASE_SIGNING_CERT_SHA256 is not configured; refusing to publish` / несовпадения
отпечатка с `exit 1`, GitHub Release не создаётся.

## Защита репозитория и GitHub-ограничения

Историческая запись: на момент bootstrap (2026-11-08) репозиторий был private на GitHub Free,
поэтому branch protection / repository rulesets, required reviewers для environments и secret
scanning/push protection были недоступны (ответ API: «Upgrade to GitHub Pro or make this
repository public»), и release environment существовал без manual approval gate.

Сейчас репозиторий **публичный** (решение владельца, см. README/ADR-0012), поэтому на GitHub Free
доступны:
- branch protection / repository rulesets для `main` (запрет force-push/удаления, required
  checks/PR review — по усмотрению владельца);
- required reviewers для Environment `release` (manual approval gate);
- secret scanning и push protection.

**Решение владельца:** включение этих protections не подтверждено репозиторием и должно быть
проверено/включено владельцем в Settings → Rulesets / Environments → `release` → Required
reviewers. Пока они не включены, `main` защищён процессом (PR + зелёный CI), а подпись/публикация
запускаются push-ом тега без manual approval; тег создаёт владелец или делегированный агент
(только v0.x, см. раздел ниже). Релизный workflow не создаёт и не двигает теги.

## Тестовые сборки v0.x и полномочия агента (2026-11-08)

Владелец делегировал агенту создание тегов `vMAJOR.MINOR.PATCH` и GitHub Releases при условиях
(режим «максимальная автономия с предохранителями»):

- тег создаётся только после merge PR в `main`, зелёных локальных проверок (build Debug/Release,
  все тесты, format, vuln scan) и **зелёного CI** (проверка через `gh` CLI, после `gh auth login`);
- теги не двигаются, force-push запрещён; major-версия (1.0.0+) и удаление тегов/релизов/веток с
  историей — только с явного разрешения владельца;
- signing secrets / Environment `release` / keystore — только владелец; агент **не имеет доступа**
  к значениям secrets. Push тега запускает подпись и публикацию Release в CI; manual approval
  действует только если владелец включил required reviewers для Environment `release` (доступно на
  публичном репозитории). Пока gate не включён, делегирование ограничено тестовыми сборками v0.x и
  условиями выше; major-версия и production-релиз — только по явному «да» владельца;
- release notes и CHANGELOG обязаны быть честными: никаких заявлений о работающей радионяне, пока
  владелец не подтвердил звук на двух устройствах;
- тестовые сборки v0.x используют постоянный release keystore (тот же сертификат) — это разрешено
  владельцем для side-load по ADR-0008 и обеспечивает обновление «поверх»;
- после каждого релиза — краткий отчёт: что проверено, что BLOCKED, какие device-AC ждут прогона
  владельца, + чек-лист device-тестов.

## Release (v0.x — по делегированию выше; 1.0.0+ — только с явного разрешения владельца)

1. Обновить `CHANGELOG.md`: раздел `## [X.Y.Z]` (он же станет телом GitHub Release; при отсутствии
   секции используется `--generate-notes`). Обновить `Directory.Build.props`
   (`BabyMonitorVersionMajor/Minor/Patch`) — тег обязан совпадать с ним, а коммит тега должен быть
   в истории `main` (workflow проверяет оба условия и падает с `exit 1` при расхождении).
2. Убедиться, что `main` зелёный и PR смержен; локальные quality gates (`MOBILE.md` §6) и
   `dotnet restore BabyMonitor.slnx` проходят.
3. Создать тег `vX.Y.Z` на commit в `main` и запушить его: владелец или делегированный агент
   (v0.x; теги не двигаются). Release создаёт workflow, а не агент вручную.
4. Проверить run workflow `Release`: verify (restore, build, format, vuln scan,
   тесты, coverage gate 60%, architecture tests, dry-run APK/AAB при ручном запуске) → release
   job (Environment release), подпись постоянным keystore, `zipalign -c -P 16`, 16 KB ELF,
   проверка сертификата/versionCode, SHA-256, `bundletool validate`/`dump manifest`, GitHub Release
   с APK, checksum и `update-manifest.json`. GitHub Release создаётся идемпотентно (повторный
   запуск обновляет ассеты/заметки существующего релиза). Дополнительно release job собирает
   **подписанный store AAB** (artifact `store-aab`, 14 дней) и verify job (при ручном запуске) —
   **diagnostic unsigned AAB** (artifact `release-dry-run-aab`, 7 дней). AAB не прикладывается к
   GitHub Release и не заменяет side-load APK: он готовится только для ручной публикации в магазин
   владельцем. Подробности — в [store-release-runbook](store-release-runbook.md).
5. Если secrets или переменная `RELEASE_SIGNING_CERT_SHA256` отсутствуют — release job падает
   до публикации (by design).
6. После публикации выполнить **post-release smoke** (раздел ниже) и зафиксировать результат.

## Post-release smoke (после каждого релиза)

Выполняет владелец или делегированный агент (без доступа к secrets) сразу после зелёного release
run; при любом провале — не объявлять релиз проверенным, зафиксировать и перейти к hotfix/incident.

1. GitHub Release: скачать `*-Signed.apk`, `app-release.apk.sha256`, `update-manifest.json`;
   проверить `sha256sum -c app-release.apk.sha256`, совпадение `versionName`/`versionCode`/
   `packageId`/`apkAssetName`/`sizeBytes` в `update-manifest.json` с тегом и `Directory.Build.props`;
   проверить, что `https://github.com/Dzirt089/baby-monitor/releases/latest/download/update-manifest.json`
   отдаёт новый манифест.
2. Подпись: `apksigner verify --print-certs <apk>` — ровно один signer, SHA-256 совпадает с
   `vars.RELEASE_SIGNING_CERT_SHA256` и с ожидаемым release keystore; DN не `CN=Android Debug`.
   AAB (artifact `store-aab`): `sha256sum -c app-release.aab.sha256`, `jarsigner -verify`,
   в логе release job есть `bundletool validate` и проверка метаданных из самого AAB.
3. Установка/обновление на тестовом устройстве (если доступно): установить APK, проверить запуск,
   экран «О программе»/версию, обновление с предыдущей версии (если есть), сопряжение/мониторинг/
   Stop — только реальный прогон считается PASS; иначе честно указать NOT RUN и причину.
4. Записать итог (что проверено, что BLOCKED/NOT RUN, какие device-AC ждут владельца) в отчёт
   релиза/TASK; тело GitHub Release должно отражать реальный статус, без заявлений о непроверенном
   (см. правило о честных release notes ниже).

## Rollback (side-load APK)

- **Штатный путь — hotfix с версией выше** (см. ниже): Android не позволяет установить APK с
  меньшим `versionCode` поверх более новой версии (`INSTALL_FAILED_VERSION_DOWNGRADE`), и
  приложение-автообновление также требует строго больший `versionCode`.
- Если нужно откатиться именно на предыдущий APK (крайний случай):
  1. Найти предыдущий GitHub Release с подписанным APK и `app-release.apk.sha256`; проверить SHA-256
     и подпись (`apksigner verify --print-certs`), убедиться, что сертификат тот же release keystore
     (смена keystore = несовместимая подпись, потребуется удаление приложения).
  2. Удалить текущую версию приложения на устройствах (или использовать отдельное тестовое
     устройство): при удалении теряются trusted store, настройки и Keystore-ключи, поэтому после
     отката потребуется повторное сопряжение.
  3. Установить предыдущий APK (side-load, разрешить установку из неизвестных источников).
  4. Зафиксировать причину отката и уведомить пользователей честно (GitHub Release/Issue); не
     удалять и не двигать тег/релиз без явного решения владельца.
- Для store-канала (Google Play / RuStore) см. [store-release-runbook](store-release-runbook.md) §6:
  Play не откатывает установленную версию — используется остановка rollout и новый AAB с большим
  `versionCode`.

## Hotfix

1. Ветка/PR от актуального `main` (или от тега проблемного релиза, если `main` ушёл вперёд и
   содержит лишние изменения — согласовать с владельцем), минимальный фикс + regression-тест
   (сначала падающий, затем код), без scope creep.
2. Поднять PATCH-версию в `Directory.Build.props` (`BabyMonitorVersionMajor/Minor/Patch`) и
   добавить секцию `## [X.Y.Z]` в `CHANGELOG.md` (Fixed/Changed, честные ограничения).
3. Прогнать quality gates `MOBILE.md` §6 локально и на CI; дождаться зелёного CI и ревью.
4. Смержить PR в `main`, создать и запушить тег `vX.Y.Z` (теги не двигаются), дождаться release
   workflow (подпись/проверки/AAB), выполнить post-release smoke и сообщить о фиксе.
5. Если проблема затрагивает подпись/секреты — только владелец (ротация keystore/secrets, см.
   ограничения ниже); смена keystore ломает обновление «поверх» и требует решения владельца.

## Incident response (критический дефект / утечка / компрометация)

1. **Остановить распространение:** владелец при необходимости останавливает staged rollout в
   магазине (Play: Halt rollout), снимает/помечает релиз (удаление тега/релиза — только владелец)
   или готовит hotfix; side-load пользователи получают только явно опубликованный hotfix.
2. **Оценить влияние:** какие версии/устройства затронуты, есть ли утечка секретов/аудио/ключей;
   сохранить доказательства (логи без секретов/PII/аудио), не публиковать эксплуатационные детали
   до исправления.
3. **Секреты/ключи:** при подозрении на компрометацию signing secrets/keystore — владелец
   ротирует их; учитывать, что смена подписи несовместима с обновлением «поверх» (потребуется
   решение по каналу/переустановке или новый ApplicationId — только владелец). Никогда не
   коммитить секреты/keystore в репозиторий; при утечке токенов GitHub — отозвать.
4. **Исправление:** hotfix по процедуре выше; regression-тест/guard-тест; обновить threat model
   (`docs/security/pairing-threat-model.md`) и CHANGELOG при необходимости.
5. **Уведомление:** честное сообщение в GitHub Release/Issue или GitHub Security Advisory (для
   уязвимостей — приватно через `SECURITY.md`), без заявлений о непроверенном; указать, что
   исправлено, какие версии затронуты и что делать пользователям.
6. **Разбор:** зафиксировать причину/меры/остаточные риски в отчёте; для security-инцидентов —
   проверить, что обновлённые тесты/guard-тесты ловят регресс.

## Правила

- Никогда не коммитить keystore, пароли, base64 keystore и signing properties.
- Не публиковать debug-signed APK как production Release (workflow это блокирует).
- Не создавать/не двигать теги из workflow; тег создаёт владелец или делегированный агент
  (v0.x по этому runbook), теги не двигаются.
- До первого release проверить ApplicationId `io.github.dzirt089.babymonitor` (ADR-0010).

## Ссылки

- [store-release-runbook.md](store-release-runbook.md) — подготовка и ручная загрузка AAB в
  магазин (owner-gated); artifacts `release-dry-run-aab` / `store-aab`.
- [008-exit-report.md](008-exit-report.md) — статусы 008 и owner-gated риски.
- [../security/pairing-threat-model.md](../security/pairing-threat-model.md) — threat model
  (сопряжение, signaling v2, обновления, локальный ИИ плача, special access, диагностика).
- [SECURITY.md](../../SECURITY.md) — приватное раскрытие уязвимостей.
- [device-test-checklist-v0.3.0.md](device-test-checklist-v0.3.0.md) — device-чеклист
  §F–§L для post-release/device проверок.
