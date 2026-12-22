# Аудит v0.7.3: исправление доказанных дефектов — дизайн

Дата: 2026-12-22. Основание: аудит `main` `7a4569b` (v0.7.3), одобрение владельца
«Приступай к исправлению всех доказанных проблем».

## Границы

Исправляются только доказанные по исходникам/сборке дефекты и отклонения из отчёта аудита.
Пункты, которые нельзя доказать без устройства/Play/GitHub-настроек, а также решения,
требующие изменения конституции или архитектуры ролей, не трогаются и фиксируются в
`docs/operations/audit-2026-12-22-unproven-and-decisions.md`.

## Обязательные инварианты

- Роли Child/Parent и приватность не меняются: Parent не запрашивает микрофон, аудио не пишется
  и не логируется, секреты/PII не попадают в логи и диагностику.
- Границы слоёв `Domain -> Application -> Infrastructure -> Platform.Android -> App` сохраняются.
- Ожидаемые отказы — `Result`/`Error`; пустой `catch`, `async void` вне UI-событий,
  `.Result`/`.Wait()`, `DateTime.Now/UtcNow` в production-коде не добавляются.
- Каждое изменение поведения закрывается сначала падающим тестом/guard-тестом, затем кодом.
  Тест не переписывается под код.
- Device-only сценарии не объявляются PASS; фиксируется, что именно требует устройства.

## Исправляемые группы

1. **Media coordinator / Realtime**: гонки публикации terminal/Stopping/live-снимков,
   потеря reconnect-таймаутов после сети, сброс кри-диагностики в terminal `Failed`,
   тесты через `SnapshotChanged`, `RtpSequenceTracker` при reorder, гонка ICE gathering,
   дедупликация `PublishReconnecting`, отмена одним ожидающим `StartAsync`.
2. **Updates / release / CI**: persisted-статус установки и его подтверждение, сохранение APK
   при `UnknownSourcesRequired`, pinning сертификата, проверка метаданных AAB/единственности APK,
   гонка `UpdateViewModel` и необработанные исключения, валидация манифеста, ошибки receiver,
   проверки CI/coverage и release.
3. **Audio**: отложенное освобождение native/CTS при живом read/write loop, гонки audio focus,
   атомарная синхронизация `_duckApplied`, корректный `RequestAudioFocus` с освобождением request.
4. **Android service/UI**: корректный contentIntent уведомления, сохранение standalone alarm,
   остановка активной сессии при «Забыть устройство», DND-bypass и fallback настроек,
   устаревший media-callback после Stop, тема API 24–26, пустая карточка Parent,
   сохранение сценария сопряжения при повороте, логирование в UI-catch, кеш списка диагностики,
   вынос синхронного I/O/QR с UI-потока.
5. **Строки, guard-тесты, документация**: перенос пользовательских строк Platform.Android в
   `strings.xml` и расширение guard-тестов, исправление слабых guard-тестов
   (format string, manifest, package management, store readiness), TDD-гигиена тестов,
   негативные тесты pairing/ONNX, семантика `SessionHealth`, синхронизация
   README/CHANGELOG/TASK/roadmap и планов.

## Критерии готовности

- Все новые тесты сначала падают по ожидаемой причине, затем проходят после минимального кода.
- `dotnet build BabyMonitor.slnx -c Release` — 0 warnings/0 errors.
- `dotnet test BabyMonitor.slnx --no-build -c Release` — все тесты зелёные.
- `dotnet list ... package --vulnerable --include-transitive` — чисто.
- `git diff --check` — чисто.
- `dotnet format --verify-no-changes --no-restore` — запускается при доступном SDK 10.0.400;
  если SDK недоступен, это честно фиксируется.
- После всех правок отдельный независимый агент проводит аудит проекта и диффа.
