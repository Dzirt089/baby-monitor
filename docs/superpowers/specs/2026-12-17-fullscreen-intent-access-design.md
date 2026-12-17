# Full-screen intent access (review I-1) — design

**Date:** 2026-12-17  
**Task:** Task 15 review follow-up (I-1, M-1, M-2)  
**Branch:** feature/gold-standard

## Problem
Android 14+ (API 34+) treats USE_FULL_SCREEN_INTENT as special access; without checking
NotificationManager.CanUseFullScreenIntent() the alarm degrades silently to heads-up and the
Parent UI has no route to Settings.ActionManageAppUseFullScreenIntent.

## Design
- AndroidNotificationPolicyAccess gains CanUseFullScreenIntent() (true on API < 34, system check on 34+) and OpenFullScreenIntentSettings() (ACTION_MANAGE_APP_USE_FULL_SCREEN_INTENT on 34+, fallback app details, guarded, no crash).
- MonitoringForegroundService calls SetFullScreenIntent only when CanUseFullScreenIntent() is true; otherwise leaves high-importance heads-up fallback and logs a warning.
- Parent MonitoringActivity shows a full-screen alarm card (status + button) analogous to the DND card, refreshed in OnResume; strings in strings.xml.
- Minor fixes: trailing newline in AndroidNotificationPolicyAccess.cs, alarm notification category CategoryAlarm.
- Guard tests assert manifest permission, helper APIs, service guard, UI ids/strings and source references; device checklist adds API 34+ steps.
