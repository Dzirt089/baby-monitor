# Release runbook (ручные действия владельца)

Документ фиксирует, что уже настроено и что осталось сделать до первого release.
Секреты и keystore в репозиторий не попадают.

## Уже настроено

- Репозиторий `Dzirt089/baby-monitor`, default branch `main` (видимость репозитория — по решению
  владельца; см. [store-release-runbook](store-release-runbook.md)).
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

## Ограничения плана GitHub (выявлены в bootstrap)

На private-репозитории GitHub Free (на момент bootstrap; актуальная видимость репозитория —
по решению владельца, см. [store-release-runbook](store-release-runbook.md)) недоступны:
- branch protection / repository rulesets (ответ API: «Upgrade to GitHub Pro or make this
  repository public»);
- required reviewers для environments («billing plan supports the required reviewers...»);
- secret scanning / push protection (нет GitHub Advanced Security).

Поэтому release environment существует, но **без manual approval gate**, а `main` защищён только
процессом (PR + зелёный CI), а не технически. Варианты закрытия:
1. GitHub Pro/Team для private-репозитория — включить rulesets, environment reviewers,
   secret scanning (если доступен в плане).
2. Оставить как есть: релиз инициируется push-ом тега; тег создаёт владелец или делегированный
   агент (только v0.x, см. раздел ниже), CI обязателен по процессу.

## Тестовые сборки v0.x и полномочия агента (2026-11-08)

Владелец делегировал агенту создание тегов `vMAJOR.MINOR.PATCH` и GitHub Releases при условиях
(режим «максимальная автономия с предохранителями»):

- тег создаётся только после merge PR в `main`, зелёных локальных проверок (build Debug/Release,
  все тесты, format, vuln scan) и **зелёного CI** (проверка через `gh` CLI, после `gh auth login`);
- теги не двигаются, force-push запрещён; major-версия (1.0.0+) и удаление тегов/релизов/веток с
  историей — только с явного разрешения владельца;
- signing secrets / Environment `release` / keystore — только владелец; агент **не имеет доступа**
  к значениям secrets. При этом push тега запускает подпись и публикацию Release в CI **без manual
  approval** (GitHub Free), поэтому делегирование ограничено тестовыми сборками v0.x и условиями
  выше; major-версия и production-релиз — только по явному «да» владельца;
- release notes и CHANGELOG обязаны быть честными: никаких заявлений о работающей радионяне, пока
  владелец не подтвердил звук на двух устройствах;
- тестовые сборки v0.x используют постоянный release keystore (тот же сертификат) — это разрешено
  владельцем для side-load по ADR-0008 и обеспечивает обновление «поверх»;
- после каждого релиза — краткий отчёт: что проверено, что BLOCKED, какие device-AC ждут прогона
  владельца, + чек-лист device-тестов.

## Release (v0.x — по делегированию выше; 1.0.0+ — только с явного разрешения владельца)

1. Обновить `CHANGELOG.md`: раздел `## [X.Y.Z]`.
2. Убедиться, что `main` зелёный и PR смержен.
3. Создать тег `vX.Y.Z` на commit в `main` и запушить его: владелец или делегированный агент
   (v0.x; теги не двигаются). Release создаёт workflow, а не агент вручную.
4. Проверить run workflow `Release`: verify → release job (Environment release), подпись
   постоянным keystore, проверка сертификата/versionCode, SHA-256, GitHub Release с APK и checksum.
   Дополнительно release job собирает **подписанный store AAB** (artifact `store-aab`, 14 дней)
   и verify job (при ручном запуске) — **diagnostic unsigned AAB** (artifact `release-dry-run-aab`,
   7 дней). AAB не прикладывается к GitHub Release и не заменяет side-load APK: он готовится
   только для ручной публикации в магазин владельцем. Подробности — в
   [store-release-runbook](store-release-runbook.md). Процедура APK release не меняется.
5. Если secrets или переменная `RELEASE_SIGNING_CERT_SHA256` отсутствуют — release job падает
   до публикации (by design).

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
