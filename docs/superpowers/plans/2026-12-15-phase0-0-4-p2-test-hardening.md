# План 0.4 + P2 — усиление guard-тестов и P2-фиксы src

**Статус:** выполнено (Phase 0.4/P2 реализованы и запушены; ожидаемые числа тестов 699 — историческая веха, актуальный gate — 795/795, см. CHANGELOG/TASK).

## Шаги
1. `tests/BabyMonitor.Application.Tests/Results/UserErrorFormatterTests.cs` — добавить тесты:
   - null/пустой код в `ForUser` → только message без `:`;
   - null код в `ForDiagnostics` → только message;
   - message с двоеточием в `ForUser` → без обрезки.
2. `tests/BabyMonitor.Application.Tests/Monitoring/ParentAlarmNotificationPolicyTests.cs` — добавить:
   - Acknowledge → Update(false) → Update(true);
   - параллельный стресс-тест (Parallel.For) с финальными проверками.
3. P2-фиксы в `src/` (включены в этот же набор, не только тесты):
   - `src/BabyMonitor.App/DiagnosticsActivity.cs` — пустой отчёт → `diagnostics_copy_unavailable`,
     кнопка копирования отключена во время загрузки и до первого снимка;
     `strings.xml`: `diagnostics_copy_label` = «Диагностика радионяни».
   - `src/BabyMonitor.App/MonitoringActivity.cs` — `AudioErrorCodes.CapturePermissionDenied`
     в `IsPermissionError` (кнопка «Открыть настройки»).
   - `src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs`:
     - `AcknowledgeParentAlarm` снимает звук/уведомление только при `Cancel`; при `None`
       (запоздалый PendingIntent) ничего не трогает, чтобы не заглушить новую тревогу;
     - `StartParentAlarmSound` / `StopParentAlarmSound` — поколение `_alarmSoundGeneration`:
       присвоение ringtone/handler и `Play()` под `_sync` только для актуального поколения,
       `Stop` инкрементирует поколение; `finally` сбрасывает `_alarmSoundStarting` лишь для
       своего поколения.
4. Запуск:
   `dotnet build ...\BabyMonitor.slnx -c Release -v:q`
   `dotnet test ...\BabyMonitor.slnx --no-build -c Release -v:q`
   из workdir `C:\Users\teho19\AppData\Local\Temp\gigatool\sdk11`. Ожидается 699/699, 0 warnings/errors.
5. Проверить `git status`: изменения только в рамках этой задачи. Без коммитов.
