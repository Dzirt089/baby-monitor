# Full-screen intent access — plan

1. Update theme/resource and manifest guard tests for new full-screen card/strings and helper API names.
2. Implement AndroidNotificationPolicyAccess.CanUseFullScreenIntent/OpenFullScreenIntentSettings with API 34 guards and fallbacks.
3. Guard SetFullScreenIntent in MonitoringForegroundService; switch alarm category to CategoryAlarm.
4. Add Parent full-screen card to MonitoringActivity, layout and strings.xml; refresh in OnCreate/OnResume.
5. Update device checklist section G (API 34+ full-screen access).
6. Build Release 0/0, test --no-build Release all green, git diff --check, commit, update task-15-report.md.
