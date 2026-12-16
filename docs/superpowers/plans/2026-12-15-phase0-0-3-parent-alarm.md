# План 0.3 — Тревога, которую нельзя проспать

**Статус:** выполнено (Phase 0.3 реализована и запушена; ожидаемые числа тестов — исторические вехи, актуальный gate — 795/795, см. CHANGELOG/TASK).

## Цель
Политика уведомления-тревоги Parent (чистая, тестируемая) + повторяющийся звук, ongoing-уведомление,
действие «Понял», новый высокий канал без звука (звук играем сами).

## Шаги
1. `src/BabyMonitor.Application/Monitoring/ParentAlarmNotificationAction.cs` — enum `None, Raise, Cancel`.
2. `src/BabyMonitor.Application/Monitoring/ParentAlarmNotificationPolicy.cs` — sealed, `IsActive`,
   `IsAcknowledged`, `Update(bool)`, `Acknowledge()`, `Reset()`, блокировка `_sync`, XML-доки на русском.
   Контракт:
   - `Update(true)` при неактивной и неподтверждённой → `Raise`, `IsActive=true`.
   - `Update(true)` при активной → `None`; при подтверждённой (`IsActive=false, IsAcknowledged=true`) → `None`.
   - `Update(false)` при активной → `Cancel`, сброс; при подтверждённой → `Cancel`, сброс acknowledged;
     иначе → `None`.
   - `Acknowledge()` при активной → `Cancel`, `IsActive=false`, `IsAcknowledged=true`; иначе `None`.
   - `Reset()` → `IsActive=false`, `IsAcknowledged=false`.
3. `MonitoringForegroundService`:
   - Поле `_parentAlarmPolicy` вместо `_parentAlarmActive`; `_keepParentAlarmOnStop` сохранить.
   - `ActionAlarmAcknowledge` + обработка в `OnStartCommand` (остановить звук, снять уведомление,
     сбросить keep, `Acknowledge()`).
   - Уведомление: `SetOngoing(true)`, `SetAutoCancel(false)`, действие «Понял» (PendingIntent на сервис).
   - Канал `babymonitor_parent_alarm_v2`: High, вибрация, без звука. Legacy API 24–25: только Vibrate.
   - Звук: `RingtoneManager` (Alarm → Notification fallback), USAGE_ALARM/SONIFICATION; API 28+
     `IsLooping=true`; API 24–27 повтор через `Handler` (5 с). Остановка/освобождение при
     acknowledge/cancel/restart/OnDestroy, без пустых catch.
   - При cancel/dismiss/restart — остановка звука; keep (терминальный Failed) — уведомление остаётся,
     звук останавливается при OnDestroy.
4. `activity_monitoring.xml`: `accessibilityLiveRegion="polite"` на `monitoring_status` и `monitoring_error`.
5. Build + test в workdir `C:\Users\teho19\AppData\Local\Temp\gigatool\sdk11`.
