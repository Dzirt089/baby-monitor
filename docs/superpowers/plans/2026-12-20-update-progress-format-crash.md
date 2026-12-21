# План: исправить падение «Скачать и установить» (String.format) и выпустить v0.7.3

Одобрение: поручение владельца 2026-12-20 — «не смог обновить версию, нажал скачать и установить
- вылетела ошибка!» / «на телефоне проверь, на планшете новая версия уже стоит»; дополнено —
«и установи на другом телефоне новую версию, там 0,5,0 стоит и не хочет обновляться».

- [x] 1. Добавить Architecture guard-тест `AndroidFormatStringUsageTests` (запрет
  `GetString(Resource.String.<name>, ...)` с аргументами в `src/BabyMonitor.App`); запустить —
  Expected: FAIL на `UpdateActivity.cs:216,272`. — Выполнено: FAIL на `UpdateActivity.cs:216,272`.
- [x] 2. Исправить оба вызова в `UpdateActivity.cs` на `string.Format(CultureInfo.CurrentCulture,
  GetString(Resource.String.update_progress_percent_format), downloadPercent)`.
- [x] 3. Прогнать Architecture-тест — Expected: PASS; полный `dotnet test` — PASS. — PASS: 1045/1045.
- [x] 4. Поднять версию до `0.7.3` (`Directory.Build.props`, `README.md`, `docs/product/roadmap.md`),
  добавить раздел `## [0.7.3] - 2026-12-20` в `CHANGELOG.md`, обновить `TASK.md`.
- [x] 5. Build Release/Debug 0/0, format, vuln scan, `git diff --check`; коммит и push в `main`.
  — Коммит `7dcdd5b`, push `f748908..7dcdd5b`.
- [x] 6. Дождаться зелёного CI для коммита; создать и запушить тег `v0.7.3`. — CI run 50660024222
  success; тег `v0.7.3` запушен.
- [x] 7. Дождаться успешного Release workflow (verify + publish signed release); проверить
  GitHub Release (APK, checksum, update-manifest.json). — Release run 50660866702 success;
  скачано в `releases\v0.7.3`: APK 46 640 719 б SHA-256 `c2315033…bf4ca` (совпадает с манифестом),
  `app-release.apk.sha256`, `update-manifest.json` (versionName 0.7.3, versionCode 703).
- [x] 8. Скачать релизные артефакты, установить v0.7.3 на телефон Child (CTR-LX1, `WKUYD22914002755`)
  и Honor YAL-L21 (`BQL0220312001474`, было 0.5.0), проверить версию/подпись; проверить экран
  «Обновления». — Установлено на оба: 0.7.3 (703), подпись `7704f4de…` совпадает; на Honor экран
  «Обновления» открывается («Текущая версия: 0.7.3» → «У вас последняя версия»), падений нет.
  Планшет Parent BTK-W09 (`GYGYD23C25207390`, подключён 2026-12-21): установлен 0.7.3 (703),
  подпись совпадает, «Обновления» → «Проверить обновления» → «У вас последняя версия», падений
  нет. Все три устройства на 0.7.3.
- [x] 9. (2026-12-21) Установить v0.7.3 на два MIS-LX9: `4CZ9K25529002245` (0.5.0 → 0.7.3, `adb
  install -r`, подпись совпала) и `4CZ9K25529002279` (0.6.0 с отладочной подписью; с согласия
  владельца удалена, установлена 0.7.3, требуется повторное сопряжение). Оба запускаются,
  «Обновления» → «Проверить обновления» → «У вас последняя версия», падений нет.
