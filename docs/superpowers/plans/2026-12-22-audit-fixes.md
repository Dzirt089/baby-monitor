# План исправления доказанных дефектов аудита v0.7.3

Дата: 2026-12-22. Спека: `docs/superpowers/specs/2026-12-22-audit-fixes-design.md`.
Одобрение владельца: «Приступай к исправлению всех доказанных проблем… Работай пуллом агентов,
с обязательной проверкой после TDD и после исправления всех — провести ДРУГИМ независимым агентом
аудит проекта».

## Общий порядок

1. Создать спеку, план, строку одобрения в `TASK.md` и документ неподтверждённых/device-only
   пунктов.
2. **Волна RED (параллельно, непересекающиеся файлы)**: агенты пишут только тесты/guard-тесты,
   запускают их и фиксируют ожидаемое падение.
3. **Волна GREEN (параллельно по тем же зонам)**: агенты вносят минимальные production-правки,
   добиваются зелёных тестов в своей зоне, запускают полный набор тестов.
4. **Волна REVIEW**: отдельные агенты на каждую зону проверяют дифф и тесты; замечания
   исправляются в рамках той же зоны.
5. **Интеграция и хвост**: строки/guard-тесты/документация/CI-остатки, полный build/test,
   проверка diff.
6. **Независимый аудит проекта другим агентом**: отдельный агент не участвовавший в правках
   проверяет проект и дифф; найденные проблемы докладываются владельцу до нового цикла.

## Зоны и файлы

### A. Media coordinator и Realtime
- `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator*.cs`
- `src/BabyMonitor.Infrastructure/Realtime/RtpSequenceTracker.cs`
- `src/BabyMonitor.Infrastructure/Realtime/SipsorceryMediaHandshake.cs`
- тесты: `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`,
  `tests/BabyMonitor.Infrastructure.Tests/Realtime/RtpSequenceTrackerTests.cs`
- Пункты: 5, 6, 7, 8, 17, 18; T1 (общая отмена StartAsync), T2 (дедупликация `PublishReconnecting`).

### B. Updates, release, CI
- `src/BabyMonitor.App/Composition/UpdateInstallStatusSource.cs`
- `src/BabyMonitor.App/Presentation/UpdateViewModel.cs`
- `src/BabyMonitor.App/UpdateActivity.cs`
- `src/BabyMonitor.Platform.Android/Updates/*`
- `src/BabyMonitor.Application/Updates/*`, `src/BabyMonitor.Infrastructure/Updates/*`
- `.github/workflows/release.yml`, `.github/workflows/ci.yml`
- тесты: `tests/BabyMonitor.Application.Tests/Updates/*`,
  `tests/BabyMonitor.Infrastructure.Tests/Updates/*`,
  `tests/BabyMonitor.Architecture.Tests/StoreReadinessTests.cs`
- Пункты: 9, 10, 11, 21; T8, T9, T24; CI/coverage/release guard.

### C. Audio
- `src/BabyMonitor.Platform.Android/Audio/*`
- `src/BabyMonitor.Application/Media/PlaybackFocusState.cs`
- тесты: `PlaybackFocusStateTests.cs`, новый `AudioLifecycleContractTests.cs` (Architecture).
- Пункты: 3, 16.

### D. Android service/UI
- `src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs`
- `src/BabyMonitor.Platform.Android/Notifications/AndroidNotificationPolicyAccess.cs`
- `src/BabyMonitor.App/MonitoringActivity.cs`, `PairingActivity.cs`, `DiagnosticsActivity.cs`
- `src/BabyMonitor.App/Resources/values*/themes.xml`
- `src/BabyMonitor.Application/Monitoring/MonitoringIntentKeys.cs`
- новые/точечные тесты Architecture: `ForegroundServiceAuditTests.cs`, `PairingUiAuditTests.cs`
  (без правки чужих зон).
- Пункты: 1, 2, 4, 13, 14, 15, 19, 20; UI-catch логи; кеш списка диагностики; вынос I/O/QR с UI.

### E. Строки, guard-тесты, тестовая гигиена, документация (после A–D или на непересекающихся файлах)
- `src/BabyMonitor.Platform.Android/Permissions/*`, `Qr/*`, `Discovery/*`, `Connectivity/*`,
  `Security/*`, `Resources/AndroidStringResources.cs`
- `src/BabyMonitor.App/Resources/values/strings.xml`
- `tests/BabyMonitor.Architecture.Tests/AndroidStringResourceTests.cs`,
  `AndroidFormatStringUsageTests.cs`, `AndroidManifestTests.cs`, `PackageManagementTests.cs`,
  `MobileCodeQualityTests.cs`
- `tests/BabyMonitor.Application.Tests/Pairing/PairingProtocolTests.cs`
- `tests/BabyMonitor.Infrastructure.Tests/Audio/OnnxCryClassifierTests.cs`
- `src/BabyMonitor.Domain/Sessions/SessionHealth.cs` + Domain-тесты
- `README.md`, `CHANGELOG.md`, `TASK.md`, `docs/product/roadmap.md`, планы/спеки
- Пункты: 12, T3–T7, T10–T12, T14–T18; документационные расхождения.
- Пункты, требующие устройства/решения владельца, только фиксируются в
  `docs/operations/audit-2026-12-22-unproven-and-decisions.md`.

## Проверка после каждой волны

- RED: агент запускает целевой тест и прикладывает вывод ожидаемого падения.
- GREEN: агент запускает целевой тест и полный `dotnet test BabyMonitor.slnx --no-build -c Release`
  (после build), прикладывает вывод.
- REVIEW: независимый агент проверяет, что тест действительно ловит дефект и правка минимальна;
  замечания фиксируются и закрываются.
