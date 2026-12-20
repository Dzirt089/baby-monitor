# План: сброс устаревшего AudioLevelPercent при переходе в Reconnecting

Одобрение: поручение владельца 2026-12-20 — «На двух устройствах проверить работоспособность
программы радионяня, устраняя найденные проблемы. Протестировать все тщательно.»

- [x] 1. Добавить в `MonitoringMediaCoordinatorTests` тест
  `Parent_при_переходе_в_Reconnecting_сбрасывает_AudioLevelPercent_в_ноль`; запустить — Expected: FAIL.
  Факт: FAIL (Expected 0, Actual 99).
- [x] 2. В `MonitoringMediaCoordinator.Publishing.cs` в `PublishReconnecting` сбрасывать
  `_audioLevelPercent = 0` под lock транзишена.
- [x] 3. Прогнать Application-тесты и полный `dotnet test` — Expected: PASS.
  Факт: 1020/1020 (Domain 48, Architecture 143, Infrastructure 244, Application 585).
- [x] 4. Build Release 0/0, `dotnet format --verify-no-changes` (exit 0), vuln scan чист; проверить дифф.
- [x] 5. Пересобрать подписанный APK (SHA-256 `cf79dcc9…`), установить на оба устройства, повторить
  сценарий обрыва связи и убедиться, что Parent показывает «Уровень звука: 0%» в «Переподключение…».
  Факт: при выключенном Wi-Fi Child — Parent «Уровень звука: 0%», тревога «связь потеряна»;
  после возврата Wi-Fi — «звук передаётся» (46%).
