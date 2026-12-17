# Строки сервиса и foreground-хоста в ресурсы (F35, Task 16) — design

**Date:** 2026-12-17
**Task:** Task 16 (F35) плана «Семейный продукт — золотой стандарт»
**Branch:** feature/gold-standard

## Problem
`MonitoringForegroundService` содержит русские строковые константы (`ChannelName`, `TitleChild`,
`TextRunning`, `AlarmTitle`, `AlarmText`, ...), а `AndroidForegroundSessionHost` — пользовательские
сообщения об ошибках. Строки уровня платформы не хардкодятся (MOBILE.md §3: строки — в
`Resources/values/strings.xml`). Платформа-слой не должен нести кириллических литералов, которые
дублируют переводимые ресурсы App-слоя.

## Контекст ограничений
- `BabyMonitor.Platform.Android` НЕ ссылается на `BabyMonitor.App` — ресурсы превышают оба сборки.
  Резолв строк — по имени через `Resources.GetIdentifier(name, "string", PackageName)` из
  Application-констант, с fallback-параметром на случай отсутствия ресурса (runtime) и
  `GetRequired`, который кидает `InvalidOperationException` (чтобы guard-тест и runtime ловили
  отсутствие ключа).
- Новые строки Task 15 (full-screen alarm, DND) уже в `strings.xml` — их переносим тоже, чтобы в
  сервисе/хосте не осталось ни одного кириллического литерала.
- Task 21 позже чистит пользовательские тексты в остальных местах (App/UI) — в Task 16 трогаем
  только сервис/хост.

## Разобранные литералы сервиса (`MonitoringForegroundService`)
Найдены в `ForegroundServices/MonitoringForegroundService.cs`:
- Константы уведомления: `ChannelName`, `ChannelDescription`, `TitleChild`, `TitleParent`,
  `TextRunning`, `TextConnecting`, `TextMediaFlowing`, `TextDegraded`, `TextReconnecting`,
  `TextStopped`, `ActionStopLabel`, `MediaFailureMessage`, `TextParentAlarm`,
  `AlarmChannelName`, `AlarmChannelDescription`, `AlarmTitle`, `AlarmText`, `AlarmAcknowledgeLabel`.
- Сообщения ошибок (кириллица вне констант): строка 231 `"Не удалось запустить..."`,
  строка 242 `"Media-сеанс недоступен: ..."` (в `Error`).

## Разобранные литералы хоста (`AndroidForegroundSessionHost`)
Сообщения пользователю в `Error` (кириллица): строки 93, 100, 141, 170, 193, 200, 207, 237, 262,
269, 297, 331, 375, 414, 422, 446, 485 — все переводим в `ForegroundStringKeys`.

## Ключи ресурсов (snake_case)
Группа `fg_` (foreground):
- `fg_channel_name`, `fg_channel_description`
- `fg_title_child`, `fg_title_parent`
- `fg_text_running`, `fg_text_connecting`, `fg_text_media_flowing`, `fg_text_degraded`,
  `fg_text_reconnecting`, `fg_text_stopped`, `fg_text_parent_alarm`
- `fg_action_stop_label`
- `fg_media_failure_message`
- `fg_alarm_channel_name`, `fg_alarm_channel_description`, `fg_alarm_title`, `fg_alarm_text`,
  `fg_alarm_acknowledge_label`
- Сервис-start ошибки: `fg_error_start_unavailable`, `fg_error_media_adapter_failure`
- Хост-ошибки: `fg_host_invalid_role`, `fg_host_background_start_denied`, `fg_host_already_running`,
  `fg_host_start_unconfirmed`, `fg_host_start_not_allowed`, `fg_host_start_failed`,
  `fg_host_not_running`, `fg_host_stop_unconfirmed`, `fg_host_stop_failed`,
  `fg_host_ack_failed`, `fg_host_disposed`, `fg_host_bind_failed`, `fg_host_bind_rejected`,
  `fg_host_bind_timeout`, `fg_host_service_stopped_by_system`

`ForegroundStringKeys` (в `BabyMonitor.Application.Abstractions.Monitoring`) содержит имя ресурса
для каждого ключа.

## Реализация
- `AndroidStringResources` (`Resources/AndroidStringResources.cs`):
  `static string Get(Context, string name, string fallback)` — `Resources.GetIdentifier`, при
  невалидном id возвращает fallback; `static string GetRequired(Context, string name)` — кидает
  `InvalidOperationException`.
- Сервис получает строки из `OnCreate`/при построении уведомления через `AndroidStringResources`
  (сервис — `Context`). Константы удаляются.

## Guard-тест `AndroidStringResourceTests`
- Для каждого `ForegroundStringKeys` ключа — наличие `<string name="...">` в `strings.xml`.
- В `MonitoringForegroundService.cs` и `AndroidForegroundSessionHost.cs` нет русских строковых
  литералов (regex по строкам с кириллицей вне комментариев).