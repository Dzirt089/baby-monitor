# План: фоновая устойчивость сессии (не рвать связь/тревогу на фоновых заминках), v0.7.11

Спека: `docs/superpowers/specs/2026-12-24-background-session-resilience-design.md`.

1. RED: обновить/добавить тесты Application/Infrastructure:
   - `PeriodicSettingsFailureTests` (сбой/таймаут Settings не роняет сессию, ретраи, восстановление);
   - `MediaGatePauseWatchdogTests` (окно 15 с; фоновая заминка ≤10 с не рвёт; Boy+Girl??);
   - `ParentCryGateMediaTests` (пропажа CryState при живом heartbeat не рвёт по media);
   - `SipsorcerySessionHardeningTests` (ошибка ping не FailSession до таймаута);
   - проверить `ParentSettingsSendHangTests` (M04) остаётся зелёным.
2. GREEN Application: `EnsureSettingsSentAsync`/начальная отправка/`RunParentSettingsLoopAsync`
   — ретраи без SessionLost; `IsChildCryGatePausedLocked` (Parent без свежести, Child —
   `ChildGatePauseFreshTimeout = 15 с`); наблюдаемость ошибок без PII.
3. GREEN Infrastructure: `SendHeartbeatPingAsync` — ошибка ping не вызывает `FailSession`;
   полагаться на `heartbeatTimeout` → `HeartbeatMissed`.
4. Проверки на ASCII-копии: `dotnet build BabyMonitor.slnx -c Release` (0/0),
   `dotnet test BabyMonitor.slnx --no-build -c Release`, `dotnet format --verify-no-changes
   --no-restore`, vuln scan, `git diff --check`.
5. Независимое ревью (субагент), исправления, повторный полный прогон.
6. Релиз v0.7.11 (711): `Directory.Build.props`, CHANGELOG `[0.7.11] - 2026-12-24`,
   README/roadmap/DECISIONS/device-checklist §M/TASK.
7. Коммит всех изменений, push `main`, дождаться зелёного CI; тег `v0.7.11` + push; Release
   workflow до успеха; проверить GitHub Release (APK, sha256, update-manifest.json).
