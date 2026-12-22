# Tasks: 009 — App auto-update

## Phase 1 — Contracts/Domain
- [x] T001 Domain AppVersion + version comparison tests.
- [x] T002 Application records/ports/error codes (AppUpdateManifest, source/downloader/installer/
  version/settings ports) + XML-doc.
- [x] T003 Application AppUpdateCoordinator (check/download/install, любая сеть, 24h throttle,
  enabled flag, TimeProvider) + unit tests (fakes).

## Phase 2 — Infrastructure
- [x] T004 GitHubReleaseUpdateSource (manifest URL constant, HttpClient, JSON schema v1, HTTPS,
  timeout, typed errors) + tests.
- [x] T005 ApkUpdateDownloader (stream to cache, SHA-256/size verify, cleanup on failure) + tests.

## Phase 3 — Platform.Android
- [x] T006 AndroidAppVersionProvider, AndroidUpdateSettingsStore (SharedPreferences), DI/composition.
- [x] T007 AndroidApkUpdateInstaller: cert SHA-256 compare, package/version checks, PackageInstaller +
  запуск системного confirmation EXTRA_INTENT, unknown-sources intent; манифест REQUEST_INSTALL_PACKAGES;
  FileProvider не используется.
- [-] T008 Signature verification: pure comparer вынесен в Application + tests; Android installer/receiver
  device-only (pending T013); automated instrumentation нет.

## Phase 4 — UI
- [x] T009 UpdateActivity/ViewModel: current/latest, check button, status/error, download+install button,
  auto-check checkbox; strings; a11y.
- [x] T010 Auto-check on app launch (once/24h, по любой сети, non-blocking) + update dialog; button on
  main/role screen; disable works.

## Phase 5 — Release/integration
- [ ] T011 (manifest generation готов, release pending) version 0.5.0; release.yml generates/uploads update-manifest.json; verify asset URL.
- [ ] T012 README/ADR-0012/roadmap/CHANGELOG/threat notes; tests/gates; independent review; CI.
- [ ] T013 Release v0.5.0 → install both phones → publish v0.5.1 → device test update flow
  (manual + auto, Wi-Fi/мобильная сеть, disable, signature/hash negative only unit) → document.

## Verification Log

| Дата | Проверка | Результат |
|---|---|---|
| 2026-11-09 | 009 final code gates (after review fixes) | Domain 48, Application 318, Infrastructure 232, Architecture 59 = 657/657; Debug/Release 0 warnings; format clean; vuln OK; BLOCKER PendingUserAction fix + comparer/limits/redirect/timeout fixes; app icon |
| — | — | — |