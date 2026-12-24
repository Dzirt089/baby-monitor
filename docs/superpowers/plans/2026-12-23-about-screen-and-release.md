# План: окно «О программе», шаринг ссылки на релиз, выпуск v0.7.8

Спека: `docs/superpowers/specs/2026-12-23-about-screen-and-release-design.md`.

1. RED: `AppUpdateLinksTests` (URL последнего релиза); `AboutScreenGuardTests` (Activity/layout/
   строки/шаринг), обновления существующих guard-тестов под удаление `updates_button` и новый
   `activity_about.xml`. Тесты сначала падают.
2. GREEN Application: `AppUpdateLinks` (константа `LatestReleasePageUrl`).
3. GREEN App/UI: `AboutActivity` + `activity_about.xml` + строки `about_*` в `strings.xml`;
   главный экран: замена `updates_button` на `about_button`; удаление `OpenUpdates` из Main и
   перенос перехода в `AboutActivity`; шаринг `Intent.ActionSend` + `CreateChooser` с fallback на
   буфер обмена; доступность/темы по Calm Night.
4. Guard-тесты: обновить `ThemeResourcesTests` (список экранов), `ScreenRedesignTests` (Main id,
   inner screens with up/bg_card), `CalmNightDesignTests` (кнопки Main).
5. Проверки на ASCII-копии: `dotnet build BabyMonitor.slnx -c Release` (0/0),
   `dotnet test BabyMonitor.slnx --no-build -c Release`, `dotnet format --verify-no-changes
   --no-restore`, vuln scan, `git diff --check`.
6. Независимое ревью (субагент), исправление замечаний, повторный прогон.
7. Релиз v0.7.8 (708): `Directory.Build.props`, перенос CHANGELOG `[Unreleased]` →
   `[0.7.8] - 2026-12-23`, README, roadmap, DECISIONS, device-checklist §L, TASK.md.
8. Коммит всех изменений (D16 + About), push `main`, дождаться зелёного CI workflow; тег
   `v0.7.8` + push тега; отслеживать Release workflow до успеха; проверить GitHub Release
   (APK, checksum, update-manifest.json); при ошибках исправлять и повторять.
