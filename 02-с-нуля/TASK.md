# Задача с нуля: Phase 0 — правда и безопасность

**Сценарий:** 02 — задача с нуля

---

## Ядро v1

**Цель:** довести радионяню от инженерного прототипа до продукта, которому семья доверяет ночное наблюдение: понятный первый запуск, человеческие ошибки, надёжная тревога, подсказки по энергосбережению и диагностика; публикация в сторе — следующим этапом.

**Что нельзя:**
- не менять: media transport, pairing-криптографию, роли Child/Parent, формат протокола;
- не использовать: новые NuGet-пакеты, опасные permissions, запись/логирование аудио, PII в диагностике;
- не расширять: видео, облако, ML, многопользовательские сессии, стор-метаданные в этой итерации.

**Прогресс:**
- 2026-12-14 — аудит UI/кода/продукта, подтверждены и отброшены ложные P0 (service генерируется, кодировка корректна).
- 2026-12-14 — созданы спека и план Phase 0, начата реализация 0.1.
- 2026-12-14 — 0.1 «Правда и ошибки»: `UserErrorFormatter`, очистка строк от кодов, онбординг-карточка, удаление тупика «без сопряжения», отмена сопряжения; build Release 0 warnings, тесты 679/679.
- 2026-12-14 — 0.2 «Безопасность и поддержка»: `DiagnosticsReportBuilder` + копирование отчёта, карточка энергосбережения с fallback, кнопка настроек при permission denied; build Release 0 warnings, тесты 686/686.
- 2026-12-15 — 0.3 «Тревога»: `ParentAlarmNotificationPolicy`, ongoing-уведомление, действие «Понял», повторяющийся alarm-Ringtone (API 28+ looping, 24–27 Handler), live region; build Release 0 warnings, тесты 693/693, ревью MERGE/OK (P2 — follow-up).
- 2026-12-15 — 0.4 «Финальная полировка + P2 ревьюера»: guard-тесты тестера, `diagnostics_copy_unavailable` на пустой отчёт, disabled-кнопка копирования при busy/без снимка, уникальный `diagnostics_copy_label`, `AudioErrorCodes.CapturePermissionDenied` в `IsPermissionError`, `AcknowledgeParentAlarm` снимает звук/уведомление только при `Cancel` (запоздалый ack не глушит новую тревогу), generation-token для старта/остановки alarm-звука; build Release 0 warnings, тесты 699/699, ревью MERGE/OK.

**Открытые вопросы:** повторяющийся звук тревоги и поведение OEM battery settings требуют device-прогона; пороги и формулы не меняются.

---

## Вопросы и ответы

| # | Вопрос | Ответ |
|---|---|---|
| 1 | Граница первой версии? | Семейный продукт, затем стор — владелец, 2026-12-14. |
| 2 | С чего начинаем? | Phase 0 «Правда и безопасность» — владелец, 2026-12-14. |

## Эталон

`MainActivity.cs`, `PairingActivity.cs`, `MonitoringActivity.cs`, `DiagnosticsActivity.cs`, `MonitoringForegroundService.cs`, `strings.xml`, layout-файлы.

## Что можно параллелить

| Единица работы | Файлы | Зависит от |
|---|---|---|
| 0.1 Правда и ошибки | strings.xml, activity_main.xml, PairingActivity.cs | — |
| 0.2 Безопасность/поддержка | MonitoringActivity.cs, DiagnosticsActivity.cs, layout | 0.1 |
| 0.3 Тревога | MonitoringForegroundService.cs, activity_monitoring.xml | — |
| 0.4 Онбординг | activity_main.xml, MainActivity.cs | 0.1 |

## Спека

`docs/superpowers/specs/2026-12-14-phase0-truth-and-safety-design.md`.

**Одобрение спеки:** 2026-12-14, владелец («Да, начинай Phase 0»).

## План

`docs/superpowers/plans/2026-12-14-phase0-truth-and-safety.md`.

**Одобрение плана:** 2026-12-14, владелец сказал «Да, начинай Phase 0» — приступаю.

## Критерии готовности

- [x] В основном UI нет технических кодов ошибок; код остаётся в диагностике.
- [x] На главном экране объяснены два телефона/одна Wi-Fi и роли; нет строк v0.3.0/не подтверждено.
- [x] Нет кнопки «Продолжить без сопряжения»; отмена сопряжения работает.
- [x] Карточка энергосбережения и кнопка в системные настройки.
- [x] Тревога ongoing, повторяющийся звук, «Понял», live region.
- [x] Диагностика копируется, без PII/аудио.
- [x] Permission denied ведёт в настройки приложения.
- [x] `dotnet build -c Release` и все тесты зелёные.

## Итог

- **Сделано:** Phase 0 (0.1–0.4) — онбординг, `UserErrorFormatter`, удаление тупика сопряжения,
  карточка энергосбережения и кнопка настроек, экспорт диагностики без PII/аудио, тревога
  ongoing/loop/ack/live region, guard-тесты и P2-фиксы ревьюера.
- **Чем проверено:** `dotnet build ... -c Release` — 0 warnings, 0 errors;
  `dotnet test ... --no-build -c Release` — 699/699 (Domain 48, Architecture 63, Application 356, Infrastructure 232).
- **Проверить руками сверх критериев:** звонок/потеря связи/тревога на устройстве, OEM battery settings, TalkBack.
- **Решение:** `DECISIONS.md`
