# План цикла 2: находки независимого аудита 2026-12-22

Спека: `docs/superpowers/specs/2026-12-22-independent-audit-followup-design.md`.
Одобрение владельца: «Полностью одобряю. Запускай цепочку исправлений также, и с пулом субагентов».

## Зоны и параллельные агенты

### A. Media coordinator
- `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs`,
  `MonitoringMediaCoordinator.cs`, `MonitoringMediaCoordinator.Lifecycle.cs`
- Тесты: `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`,
  `tests/BabyMonitor.Architecture.Tests/RealtimeAuditGuardTests.cs`
- Пункты 1–2: `PublishReconnecting` при занятом gate (асинхронный gate / transition до gate) и
  повторная проверка актуальности снимка в `PublishTransition` перед доставкой после `Stopping`.

### B. Updates/store + docs/line endings
- `src/BabyMonitor.Platform.Android/Updates/AndroidUpdateInstallStatusStore.cs`,
  `src/BabyMonitor.App/Composition/UpdateInstallStatusSource.cs`, при необходимости интерфейсы/ViewModel
- Тесты: `tests/BabyMonitor.Architecture.Tests/UpdatesAuditGuardTests.cs` (или новые)
- Пункт 3: static lock SharedPreferences; очистка persisted-статуса только при принятой доставке.
- Пункт 5: нормализовать `TASK.md` в LF, уточнить `CHANGELOG.md:35`.
- Пункт 6 (docs): `docs/operations/audit-2026-12-22-unproven-and-decisions.md:17`,
  `docs/superpowers/specs/2026-12-22-zone-a-review-production-design.md:33`,
  комментарий AutoCancel в `MonitoringForegroundService.cs:1042-1043`.

### C. Audio
- `src/BabyMonitor.Platform.Android/Audio/AndroidAudioCaptureSession.cs`,
  `AndroidAudioPlaybackSession.cs`
- Тесты: `tests/BabyMonitor.Architecture.Tests/AudioLifecycleAuditTests.cs`
- Пункт 4: хранить задачу отложенной очистки, ограниченно дожидаться её в `DisposeAsync`,
  синхронизировать комментарии; не возвращать unbounded hang.

### D. UI Pairing
- `src/BabyMonitor.App/PairingActivity.cs`
- Тесты: `tests/BabyMonitor.Architecture.Tests/PairingUiAuditTests.cs`
- Пункт 6 (UI): убрать неиспользуемое поле `RenderTask`, при ошибке QR сбрасывать
  `RequestedPayload` (повторный Render должен пытаться снова), сохранить отмену/утилизацию.

## Порядок

1. RED-агенты по зонам A–D пишут компилируемые падающие тесты/guard-тесты; без параллельных
   сборок (bin/obj общие).
2. Главный агент собирает и запускает тесты, подтверждает ожидаемые RED-падения; ошибки тестов
   исправляются до GREEN.
3. GREEN-агенты по зонам вносят минимальные правки; главный собирает и запускает полный набор.
4. Независимые ревьюеры (не участники реализации) проверяют дифф, тесты и отсутствие регрессий;
   при находках — точечный цикл исправлений с тестами.
5. Финальная независимая проверка другим агентом: build/test/vuln/diff-check, закрытие пунктов 1–6,
   отсутствие новых Critical/High/Medium.

## Факт

- RED-волна: 13 падающих тестов/guard-тестов (Application 1, Architecture 12) подтверждены прогоном.
- GREEN-волна: все 6 пунктов закрыты; после независимого ревью закрыты остаточные замечания
  (SnapshotDispatcher/актуальность снимков, атомарный Clear статуса установки, QR без петли,
  флейка тестов, лимит 1200 строк). Build Release 0 warnings/0 errors; тесты 1193/1193
  (Domain 48, Architecture 234, Infrastructure 266, Application 645); vuln scan чист;
  `git diff --check` без ошибок и CRLF-warning.
