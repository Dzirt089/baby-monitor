# 2026-12-16 — исправление замечаний ревью слоя Platform.Android (5 пунктов)

**Статус:** в работе (прямое указание владельца в текущей задаче; build/test не запускаются
в этом шаге — их выполняет основной агент).
**Ветка:** `feature/gold-standard`.
**Источник:** независимое ревью слоя `src/BabyMonitor.Platform.Android` (5 замечаний).
**Правила:** `MOBILE.md` (§4 стиль, nullable/warnings-as-errors, XML-доки на русском; §6 тесты,
но тесты/App/Application в этом шаге не трогаются по прямому указанию владельца).

## Цель

Устранить 5 замечаний ревью без изменения контрактов Application и без запуска `dotnet`
(проверка — `git diff --check`).

## Решения по пунктам

1. `AndroidForegroundSessionHost.AcknowledgeParentAlarmAsync`: убрать `StartService(intent)`
   (на Android 8+ в фоне возможен IllegalStateException/BackgroundStartNotAllowed). Подтверждение
   идёт через уже привязанный сервис (`EnsureBoundAsync`, тот же маршрут, что GetSnapshotAsync).
   В `MonitoringForegroundService` добавить публичный `AcknowledgeParentAlarm()` для вызова через
   binder; общую логику вынести в приватный helper. `Result.Success` — только после вызова
   сервиса; при недоступности сервиса/ошибке — Failure `ServiceUnavailable`. Отмена токена —
   как в соседних методах (ThrowIfCancellationRequested + проброс в `EnsureBoundAsync`).
   Не найденные в фоне сценарии (stale standalone alarm) продолжают идти через PendingIntent
   `ActionAlarmAcknowledge` сервиса — этот путь не меняем. Fallback `StartForegroundService` не
   нужен.
2. `NsdPeerDiscovery`/`NsdPeerAdvertiser` StopAsync: после отмены/таймаута первичного ожидания
   не возвращаться без освобождения; дождаться `_stopLock`/`_stopGate` с `CancellationToken.None`
   (сам Stop ограничен `StopTimeout`), чтобы после возврата состояние гарантированно было `Stopped`.
3. `NsdPeerDiscovery.ResolveWithCallbackAsync`: `NsdServiceInfo`, пришедший из
   `ServiceInfoCallback` (listener), освобождать после копирования полей в `DiscoveredPeer`
   (в `finally`); входящий `serviceInfo` освобождается владельцем — в `ResolveLoopAsync` после
   использования (имя копируется/читается до dispose). Без double-dispose и use-after-dispose.
4. Переход `Failed → Stopped` сохраняет `LastError` осознанно (не ломает диагностику):
   документируем это XML-доком свойства `LastError` в реализации. Контракт Application не
   меняется (Application в этом шаге не трогаем).
5. `AndroidConnectivityMonitor.ReleaseCallbacks`: флаги `_wifiRegistered`/`_ethernetRegistered`
   читать/сбрасывать под `_gate`, а вызовы Android API (`UnregisterNetworkCallback`,
   `Dispose`) выполнять вне lock, чтобы исключить deadlock с callback-потоками.

## Критерии приёмки

- `git diff --check` по изменённым файлам чист.
- Правки только в `src/BabyMonitor.Platform.Android`; App/Application/tests не изменены.
- Нет `dotnet build/test/format`, нет commit/push в этом шаге.
