# План — исправление 5 замечаний ревью Platform.Android (2026-12-16)

**Спека:** `docs/superpowers/specs/2026-12-16-platform-android-review-fixes-design.md`
**Одобрение:** прямое указание владельца в текущей задаче (read-write обход 5 замечаний; build/test
отложены основному агенту; App/Application/tests не трогать).

## Шаг 1. Foreground ack (medium)
- `ForegroundServices/MonitoringForegroundService.cs`: вынести общую логику `AcknowledgeParentAlarm`
  в приватный helper; добавить публичный `AcknowledgeParentAlarm()` (вызов через binder); путь
  `OnStartCommand/ActionAlarmAcknowledge` сохранить.
- `ForegroundServices/AndroidForegroundSessionHost.cs`: `AcknowledgeParentAlarmAsync` — будить
  `EnsureBoundAsync` и вызывать `service.AcknowledgeParentAlarm()`; Failure `ServiceUnavailable`
  при недоступности/ошибке; Success — после вызова. Отмена — как в соседних методах.

## Шаг 2. StopAsync: гарантированный Stopped
- `Discovery/NsdPeerDiscovery.cs`, `Discovery/NsdPeerAdvertiser.cs`: после отмены/таймаута
  первичной попытки ждать lock с `CancellationToken.None` до его получения; не возвращаться без
  освобождения. Убрать ветку `return` без Stopped.

## Шаг 3. NsdServiceInfo dispose
- `Discovery/NsdPeerDiscovery.cs`: в `ResolveWithCallbackAsync` освобождать `resolved` из
  `ServiceInfoCallback` в `finally` после `CreatePeer`; в `ResolveLoopAsync` освобождать входящий
  `serviceInfo` после использования (и чтения имени для ForgetService).

## Шаг 4. LastError при Failed → Stopped
- `Discovery/NsdPeerDiscovery.cs` (и `NsdPeerAdvertiser.cs` для согласованности): XML-доком на
  `LastError` зафиксировать сохранение последней ошибки после перехода в Stopped.

## Шаг 5. Флаги регистрации под `_gate`
- `Connectivity/AndroidConnectivityMonitor.cs`: `_wifiRegistered`/`_ethernetRegistered` под `_gate`,
  Android API вне lock.

## Шаг 6. Проверка
- `git diff --check` по изменённым файлам.
