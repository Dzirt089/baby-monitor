# План исправления Release workflow (v0.7.5)

Спека: `docs/superpowers/specs/2026-12-22-release-apksigner-format-fix-design.md`.

1. RED: добавить architecture-тест разбора вывода apksigner для старого и V3-формата; убедиться,
   что он падает на текущем workflow.
2. GREEN: исправить извлечение signer count / DN / SHA-256 в `.github/workflows/release.yml`.
3. Поднять версию до `0.7.5` (`Directory.Build.props`, versionCode 705), добавить раздел
   `## [0.7.5] - 2026-12-22` в CHANGELOG, обновить README/roadmap/TASK и счётчик тестов.
4. Проверить локально сгенерированный APK/AAB-скрипт на реальных APK v0.7.3 и AAB artifact
   (форматы build-tools 36/37, keytool, jarsigner), прогнать build/test/vuln/diff-check/format.
5. Коммит + push в `main`, дождаться зелёного CI; создать и запушить тег `v0.7.5`; проследить
   Release workflow (verify → release) до успеха и проверить артефакты GitHub Release.
