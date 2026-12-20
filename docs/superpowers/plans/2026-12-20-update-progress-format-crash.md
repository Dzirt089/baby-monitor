# План: исправить падение «Скачать и установить» (String.format) и выпустить v0.7.3

Одобрение: поручение владельца 2026-12-20 — «не смог обновить версию, нажал скачать и установить
- вылетела ошибка!» / «на телефоне проверь, на планшете новая версия уже стоит».

- [ ] 1. Добавить Architecture guard-тест `AndroidFormatStringUsageTests` (запрет
  `GetString(Resource.String.<name>, ...)` с аргументами в `src/BabyMonitor.App`); запустить —
  Expected: FAIL на `UpdateActivity.cs:216,272`.
- [ ] 2. Исправить оба вызова в `UpdateActivity.cs` на `string.Format(CultureInfo.CurrentCulture,
  GetString(Resource.String.update_progress_percent_format), downloadPercent)`.
- [ ] 3. Прогнать Architecture-тест — Expected: PASS; полный `dotnet test` — PASS.
- [ ] 4. Поднять версию до `0.7.3` (`Directory.Build.props`, `README.md`, `docs/product/roadmap.md`),
  добавить раздел `## [0.7.3] - 2026-12-20` в `CHANGELOG.md`, обновить `TASK.md`.
- [ ] 5. Build Release/Debug 0/0, format, vuln scan, `git diff --check`; коммит и push в `main`.
- [ ] 6. Дождаться зелёного CI для коммита; создать и запушить тег `v0.7.3`.
- [ ] 7. Дождаться успешного Release workflow (verify + publish signed release); проверить
  GitHub Release (APK, checksum, update-manifest.json).
- [ ] 8. Скачать релизные артефакты, установить v0.7.3 на телефон Child (CTR-LX1) и планшет Parent
  (BTK-W09), проверить версию/подпись; проверить, что экран «Обновления» больше не роняет
  приложение (на телефоне: «Обновления» → «Проверить обновления» → «У вас последняя версия»).
