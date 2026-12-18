# План: исправить сборку store AAB в Release workflow и выпустить v0.7.1

- [x] 1. Добавить в `StoreReadinessTests` проверку, что шаг `Publish signed store AAB` и
   `Upload store AAB` используют `*-Signed.aab`; запустить тест — Expected: FAIL.
- [x] 2. Поправить `.github/workflows/release.yml`: выбирать только `*-Signed.aab`, считать
   `sha256sum` по нему и загружать только его вместе с checksum.
- [x] 3. Запустить Architecture-тесты — Expected: PASS.
- [x] 4. Поднять версию до `0.7.1` (`Directory.Build.props`, `README.md`, roadmap), добавить
   раздел `## [0.7.1] - 2026-12-18` в `CHANGELOG.md`.
- [x] 5. Прогнать локальные build Release/Debug, тесты, vuln scan; закоммитить и запушить в main.
6. Дождаться зелёного CI для коммита; создать и запушить тег `v0.7.1`.
7. Дождаться успешного Release workflow (verify + publish signed release) и проверить
   созданный GitHub Release с APK, checksum и update-manifest.json.
