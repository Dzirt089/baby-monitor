# Падение приложения при «Скачать и установить» на экране «Обновления» (String.format)

## Причина
Device-прогон 2026-12-20 (Huawei CTR-LX1 Child, v0.7.1): на экране «Обновления» после
«Проверить обновления» (найдена 0.7.2) нажатие «Скачать и установить» роняет приложение:
`java.util.UnknownFormatConversionException: Conversion = 'End of String'` из
`android.content.res.Resources.getString(Resources.java:624)` → `java.lang.String.format`.
Причина: `UpdateActivity` (строки 216 и 272) вызывает
`GetString(Resource.String.update_progress_percent_format, downloadPercent)` — Android-перегрузку
`Context.getString(int, Object...)`, которая форматирует строку **Java-форматом** (`%s`, `%d`,
`%%`). А ресурс `update_progress_percent_format` = «Загрузка обновления: {0}%» записан в
.NET-формате `{0}` и содержит одиночный `%` в конце — Java-форматтер видит хвостовой `%` как
начало спецификатора и бросает `UnknownFormatConversionException` при первом же кадре загрузки
(прогресс текста). То же во втором вызове — `AnnounceProgressMilestone` (озвучка TalkBack).

Остальные форматные строки приложения (`monitoring_audio_level_value_format`, `diagnostics_*`,
`pairing_*`, `update_current_version_format` и т.д.) уже форматируются безопасно:
`string.Format(CultureInfo..., GetString(Resource.String.<name>), args)` — `GetString` берётся с
одним аргументом. Проблема только в двух вызовах `UpdateActivity`.

## Решение
Заменить оба вызова на `string.Format(CultureInfo.CurrentCulture,
GetString(Resource.String.update_progress_percent_format), downloadPercent)` (как у
`monitoring_audio_level_value_format` в `MonitoringActivity`, но с `CurrentCulture` для
единообразия с остальными строками `UpdateActivity`).

Добавить guard-тест архитектуры: в `src/BabyMonitor.App` запрещён паттерн
`GetString(Resource.String.<name>, ...)` с аргументами (Java-формат), допустим только
`GetString(Resource.String.<name>)` + `string.Format`. Guard ловит этот класс ошибок на этапе
тестов, т.к. UI-тестов на Activity нет.

## Проверка
- Guard-тест `AndroidFormatStringUsageTests.GetString_с_аргументами_не_используется_для_строк_ресурсов`:
  до правки падает на `UpdateActivity.cs:216,272`, после — проходит.
- `dotnet test BabyMonitor.slnx -c Release`, build Release/Debug 0/0, format, vuln, diff --check.
- Device (телефон Huawei CTR-LX1): после установки исправленной сборки (v0.7.3) «Обновления» →
  «Проверить обновления» → «Скачать и установить» на более новой версии не роняет приложение
  (проверяется на следующем релизе); для немедленной проверки — откат на 0.7.2/установка 0.7.3.
