# 2026-12-14 — Phase 0.2: безопасность и поддержка (подспека)

**Статус:** выполнено (Phase 0.2 реализована и запушена).
**Родительская спека:** `docs/superpowers/specs/2026-12-14-phase0-truth-and-safety-design.md` (пункты 4, 6, 7).
**План:** `docs/superpowers/plans/2026-12-14-phase0-0-2-safety-and-support.md`.

## Цель

Дать семье и поддержке два практических пути без новых зависимостей и разрешений:
копируемый текстовый отчёт диагностики и понятный выход в системные настройки,
если радионяня может уснуть либо разрешение запрещено.

## Что входит

1. **Диагностика одной кнопкой.** Чистый статический builder в
   `BabyMonitor.Application.Diagnostics.DiagnosticsReportBuilder.Build(...)` собирает текст:
   заголовок, версия, роль, foreground-состояние, media-состояние, число доверенных устройств,
   ошибка (`код: сообщение`), health (control/media/capture/playback или `н/д`),
   телеметрия (`sent/received/reconnect/uptime` или `н/д`).
   Формат задан красным тестом `DiagnosticsReportBuilderTests`.
2. **Кнопка «Скопировать диагностику»** на экране диагностики. Отчёт кладётся в
   `ClipboardManager` через `ClipData.NewPlainText`; успех и отказ подтверждаются Toast.
3. **Карточка «Чтобы радионяня не уснула»** на экране мониторинга с кнопкой открытия
   `Settings.ActionIgnoreBatteryOptimizationSettings`; fallback — карточка приложения,
   затем Toast. Без нового dangerous permission.
4. **Кнопка «Открыть настройки»** под текстом ошибки мониторинга; видна только при
   permission denied (микрофон, уведомления, discovery).

## Границы / запреты

- Новых NuGet-пакетов, permissions и Android-типов в Application нет.
- Роли, криптография, media/session-логика и формат протокола не меняются.
- В отчёт не попадают полный/короткий fingerprint peer, IP, sessionId, аудио и секреты.

## Критерии приёмки

- `DiagnosticsReportBuilderTests` зелёные без правки теста.
- `dotnet build -c Release` без предупреждений; все тесты зелёные.
- Кнопки не роняют Activity при отказе clipboard/настроек; провал обработан Toast.

## Риски

- OEM-настройки батареи могут не открыться — два fallback-уровня и Toast.
- Копирование в clipboard может быть недоступно (OEM/политика) — Toast без падения.
- Копирование отчёта доступно только при построенном snapshot: если `Snapshot` ещё не построен
  (до первого Refresh), отчёт не собирается и не копируется, показывается Toast
  `diagnostics_copy_unavailable`.
