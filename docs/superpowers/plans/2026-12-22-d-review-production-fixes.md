# План: ревью зоны D — production-исправления

Дата: 2026-12-22. Спека: `docs/superpowers/specs/2026-12-22-d-review-production-fixes-design.md`.

1. `MonitoringForegroundService.cs`:
   - добавить `AlarmChannelIdBypass`, новые базовый/bypass id `_v3`;
   - добавить `GetAlarmChannelId()` по `_notificationPolicyAccess?.IsGranted() == true`;
   - перестроить `CreateAlarmNotificationChannelApi26`: базовый канал всегда, bypass-канал с
     `SetBypassDnd(true)` только для bypass-id; первый `new NotificationChannel(...)` — с
     выбранным id;
   - `BuildParentAlarmNotificationApi26` использовать `GetAlarmChannelId()`;
   - `StopSession(bool explicitStop = false)`, ветка `ActionStop` → `explicitStop: true`;
   - `DismissParentAlarmOnStop(bool explicitStop)` с отменой alarm при явном stop и
     сохранением ownership/keep-guard в parameterless-методе.
2. `PairingActivity.cs`: убрать `ConfigChanges.UiMode` из `[Activity]`.
3. `AndroidTrustedDeviceStore.cs`: static lock `PreferencesLock` вместо instance `_sync`.
4. Проверить diff и `git diff --check`; `dotnet build/test` не запускать.
