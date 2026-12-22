# Цикл 2: исправление находок независимого аудита 2026-12-22

Владелец полностью одобрил исправление пунктов 1–6 финального независимого аудита.
Основание: `docs/operations/audit-2026-12-22-unproven-and-decisions.md`, отчёт аудита от 2026-12-22.

## Границы

Исправляются только шесть находок независимого аудита:
1. `PublishReconnecting` при занятом `_terminalPublicationGate` не теряет переход в Reconnecting и сброс live-полей.
2. `PublishTransition` не доставляет устаревшее non-terminal событие после `Stopping`.
3. `AndroidUpdateInstallStatusStore`/`UpdateInstallStatusSource`: общий static lock для одного SharedPreferences и очистка persisted-статуса только при фактически принятой доставке.
4. Audio `StopAsync`/`DisposeAsync`: отложенная очистка после таймаута наблюдается и ограниченно дожидается в `DisposeAsync`; комментарии контракта синхронизированы.
5. `TASK.md` нормализован в LF; формулировка `CHANGELOG.md` о `git diff --check` точна.
6. Мелкие расхождения комментариев/документов и `PairingActivity`: убрать мёртвое поле `RenderTask`, сбрасывать `RequestedPayload` при ошибке QR, чтобы повторный Render мог перерисовать QR; обновить комментарий AutoCancel и ссылки в docs.

## Инварианты

- Сначала падающие тесты/guard-тесты (RED), затем минимальные production-правки (GREEN), затем независимое ревью.
- Тесты не ослабляются; существующие контракты сохраняются.
- Роли Child/Parent, приватность, границы слоёв и отсутствие новых пакетов не меняются.
- Device-only/неподтверждённые пункты по-прежнему не трогаются.

## Критерии готовности

- RED-прогон подтверждает падение новых тестов по ожидаемым причинам.
- `dotnet build BabyMonitor.slnx -c Release` — 0 warnings/0 errors.
- `dotnet test BabyMonitor.slnx --no-build -c Release` — все тесты зелёные.
- `git diff --check` — без ошибок и без CRLF-warning для `TASK.md`.
- `dotnet list ... package --vulnerable --include-transitive` — чисто.
- Независимый агент проверяет итоговый дифф и закрытие всех шести пунктов; новые Critical/High/Medium не остаются.
