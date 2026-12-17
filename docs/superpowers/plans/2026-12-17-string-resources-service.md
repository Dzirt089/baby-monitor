# Строки сервиса и foreground-хоста в ресурсы (Task 16 / F35) — plan

1. Написать `AndroidStringResourceTests.cs` (падающий): все ключи `ForegroundStringKeys` есть в
   `strings.xml`; в `MonitoringForegroundService.cs` и `AndroidForegroundSessionHost.cs` нет русских
   строковых литералов (regex по кириллице вне комментариев).
2. Добавить ключи в `src/BabyMonitor.App/Resources/values/strings.xml` и создать
   `ForegroundStringKeys` в `src/BabyMonitor.Application/Abstractions/Monitoring/`.
3. Реализовать `AndroidStringResources` (`Get`, `GetRequired`) в
   `src/BabyMonitor.Platform.Android/Resources/`, заменить константы/литералы в
   `MonitoringForegroundService` и `AndroidForegroundSessionHost`.
4. Запустить Architecture.Tests + build Release (0/0) + test --no-build (все зелёные).
5. `git diff --check`, commit `refactor(android): строки сервиса и foreground-хоста в strings.xml`,
   отчёт `task-16-report.md`.