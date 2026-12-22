# Ревью зоны D: production-исправления — дизайн

Дата: 2026-12-22. Основание: прямое указание владельца в чате — реализовать
production-исправления зоны D по находкам ревью, тесты не менять,
`dotnet build/test` не запускать (проверит главный агент).

## Границы

- Меняются production-файлы:
  - `src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs`
  - `src/BabyMonitor.Platform.Android/Security/AndroidTrustedDeviceStore.cs`
  - `src/BabyMonitor.App/PairingActivity.cs`
- `AndroidNotificationPolicyAccess.cs` и `PairingComposition.cs` не требуют правок:
  текущий fallback `OpenSettings` уже ведёт в настройки уведомлений/приложения,
  остановка сессии при «Забыть устройство» уже вызывается из `PairingActivity.ForgiveAsync`.
- Тесты, ресурсы и строки не меняются.

## Решения

1. **DND-bypass канал.**
   - Два разных id: базовый `babymonitor_parent_alarm_v3` (без `SetBypassDnd`) и
     bypass `babymonitor_parent_alarm_bypass_v3` (`SetBypassDnd(true)`).
   - Выбор id — `GetAlarmChannelId()` по `_notificationPolicyAccess?.IsGranted() == true`;
     тот же helper используется в `CreateAlarmNotificationChannelApi26` и
     `BuildParentAlarmNotificationApi26`.
   - `CreateAlarmNotificationChannelApi26` всегда создаёт базовый канал без bypass и
     дополнительно bypass-канал, когда доступ выдан. При отзыве доступа выбирается
     базовый канал, который уже существует и не имеет bypass.
   - Новые id (`_v3`) выбраны потому, что Android не меняет `bypassDnd` у уже созданного
     канала: старый `babymonitor_parent_alarm_v2` на обновлённых устройствах мог быть
     создан с `bypassDnd=true`, и использовать его как «базовый без bypass» нельзя.
   - Строковые ресурсы `AlarmChannelName`/`AlarmChannelDescription` не меняются и
     используются для обоих каналов.
2. **Явный ActionStop.**
   - `StopSession(bool explicitStop = false)`; ветка `case ActionStop` вызывает
     `StopSession(explicitStop: true)`.
   - `DismissParentAlarmOnStop()` (bind-only OnDestroy и Failed Parent с keep) сохраняет
     ownership/keep-guard без изменений.
   - Добавлен overload `DismissParentAlarmOnStop(bool explicitStop)`: при `explicitStop`
     снимает звук/политику/standalone alarm даже при `_snapshot == null` и сбрасывает
     `_keepParentAlarmOnStop`; при `false` делегирует в существующий ownership-guard.
3. **PairingActivity ConfigChanges.** Убран `ConfigChanges.UiMode`; остаются
   `Orientation | ScreenSize | KeyboardHidden`, чтобы смена темы пересоздавала Activity.
4. **AndroidTrustedDeviceStore.** Instance `_sync` заменён общим `private static readonly
   object PreferencesLock = new();` для всех экземпляров, работающих с одним
   `SharedPreferences` (`babymonitor_security`); `Task.Run` и отмена сохранены.

## Риски и device-only

- DND-bypass, вибрация, heads-up и full-screen требуют проверки на реальном устройстве
  (API 26+ с доступом и без доступа, выдача/отзыв доступа в настройках).
- Поведение каналов при обновлении со старой версии (`v2`) и удаление старого канала
  намеренно не выполняются; старый канал остаётся неиспользуемым.
- Гонка смены доступа между созданием канала и `BuildParentAlarmNotification` в пределах
  одного вызова маловероятна; базовый канал всегда создаётся, поэтому отзыв доступа
  безопасен.
- Сборка/тесты не запускались по указанию владельца.
