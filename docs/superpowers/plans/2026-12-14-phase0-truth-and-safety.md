# План Phase 0: правда и безопасность

**Статус:** выполнено (Phase 0 реализована и запушена; ожидаемые числа тестов — исторические вехи, актуальный gate — 795/795, см. CHANGELOG/TASK).
**Спека:** `docs/superpowers/specs/2026-12-14-phase0-truth-and-safety-design.md`
**Ветка:** `feature/gold-standard`
**Порядок:** каждый подпункт — отдельный коммит и push.

## 0.1. Правда и ошибки

1. `strings.xml`: убрать префикс `{0}:` из `pairing_error_format`, `monitoring_error_format`,
   `update_error_format`; обновить `role_note`/`role_media_note`, убрать «v0.3.0/не подтверждено».
2. `activity_main.xml`: короткий блок «Как это работает» (два телефона, одна Wi-Fi) и
   описания ролей; без новых зависимостей.
3. `PairingActivity`: удалить кнопку «Продолжить без сопряжения»; добавить «Отменить
   сопряжение» с вызовом `Cancel()` и `Finish()`.
4. Тесты/сборка: `dotnet build -c Release`, `dotnet test`.
   Критерий: в UI нет кода ошибки; тупика нет; тесты зелёные.

## 0.2. Безопасность и поддержка

5. `MonitoringActivity`/layout: карточка «Чтобы радионяня не уснула» + кнопка открытия
   `Settings.ActionIgnoreBatteryOptimizationSettings` с fallback на карточку приложения.
6. `DiagnosticsActivity`: кнопка «Скопировать диагностику»; чистый builder отчёта в App
   (без PII/аудио), тест на состав отчёта, если компонент удаётся сделать чистым.
7. `MonitoringActivity`: при ошибке permission denied — кнопка «Открыть настройки»
   (`Settings.ActionApplicationDetailsSettings`).
8. Сборка/тесты.

## 0.3. Тревога

9. `MonitoringForegroundService`: alarm notification `SetOngoing(true)`, `SetAutoCancel(false)`,
   действие «Понял» (новый action), повторяющийся звук через `Ringtone`/`MediaPlayer`
   с остановкой при подтверждении/снятии тревоги.
10. `activity_monitoring.xml`: `accessibilityLiveRegion="polite"` на строке статуса;
    content description тревоги.
11. Сборка/тесты; device-проверка не заявляется без прогона.

## 0.4. Онбординг и роли

12. Финальная полировка главного экрана: заголовок, две карточки ролей, подсказка
    «сначала выберите роль на каждом телефоне».
13. Сборка/тесты, push, отчёт.

## Риски

- Повторяющийся звук: остановка при `Stop`/`Понял`/потере тревоги; не оставлять Ringtone
  после destroy.
- Настройки батареи на OEM могут не открыться — fallback обязателен.
- Не включать fingerprint/IP/аудио в копируемую диагностику.
