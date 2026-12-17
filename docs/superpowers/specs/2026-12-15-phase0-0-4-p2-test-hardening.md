# Спека 0.4 + P2 — усиление guard-тестов

**Статус:** выполнено (Phase 0.4/P2 реализованы; ожидаемые числа тестов в плане — исторические вехи, актуальный gate — 795/795, см. CHANGELOG/TASK).

## Цель
Усилить регрессионные guard-тесты форматтера ошибок и политики тревоги Parent без изменения `src/`.

## Кейсы

### UserErrorFormatterTests
- `ForUser` с `code: null` и `code: ""` при непустом message → только message, без `:`.
- `ForDiagnostics` с `code: null` → только message.
- `ForUser` с message, содержащим двоеточие → возвращается как есть, без обрезки.

### ParentAlarmNotificationPolicyTests
- Отдельный сценарий `Acknowledge → Update(false) → Update(true)`: `Cancel`, затем `Raise`.
- Стресс-тест конкурентности: 200–500 итераций параллельно (Update(true), Update(false),
  Acknowledge, Reset), без исключений; после `Reset()` + `Update(true)` → `Raise`,
  `IsActive=true`, `IsAcknowledged=false`.

## Ограничения
- Только тесты. `src/` не меняется. Без коммитов.
