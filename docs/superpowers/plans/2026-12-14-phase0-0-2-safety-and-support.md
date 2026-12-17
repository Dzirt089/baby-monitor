# План Phase 0.2: безопасность и поддержка

**Статус:** выполнено (Phase 0.2 реализована и запушена; ожидаемые числа тестов — исторические вехи, актуальный gate — 795/795, см. CHANGELOG/TASK).
**Спека:** `docs/superpowers/specs/2026-12-14-phase0-0-2-safety-and-support-design.md`
**Родительский план:** `docs/superpowers/plans/2026-12-14-phase0-truth-and-safety.md`, раздел 0.2.
**Тест-контракт:** `tests/BabyMonitor.Application.Tests/Diagnostics/DiagnosticsReportBuilderTests.cs` (красный, не редактируется).

## Шаги

1. `src/BabyMonitor.Application/Diagnostics/DiagnosticsReportBuilder.cs` — новый `public static class`.
   - Проверки входа: `ArgumentException.ThrowIfNullOrWhiteSpace(appVersion)`,
     `ArgumentOutOfRangeException.ThrowIfNegative(trustedDeviceCount)`, роль только Child/Parent.
   - Строки: «Радионяня — диагностика», «Версия: », «Роль: », «Foreground: », «Media: »,
     «Доверенных устройств: », «Ошибка: », «Health: », «Телеметрия: ».
   - Ошибка через `UserErrorFormatter.ForDiagnostics`; health `control/media/capture/playback`
     или `Health: н/д`; телеметрия `sent/received/reconnect/uptime=hh:mm:ss` (total hours) или `н/д`.
   - Только `StringBuilder` и BCL; без fingerprint, IP, sessionId, аудио, секретов.

2. `strings.xml` — 10 новых строк (диагностика + карточка батареи + настройки).

3. `activity_diagnostics.xml` — `Button diagnostics_copy` (minHeight 56dp,
   contentDescription `cd_diagnostics_copy`) перед `diagnostics_back`.

4. `DiagnosticsActivity.cs` — подписка на клик, сборка отчёта, `ClipboardManager` +
   `ClipData.NewPlainText`, Toast «Диагностика скопирована» / «Не удалось скопировать»,
   без падения. Копирование только при построенном snapshot: если `Snapshot` ещё не построен,
   отчёт не собирается, показывается Toast `diagnostics_copy_unavailable`.

5. `activity_monitoring.xml` — карточка «Чтобы радионяня не уснула» (`bg_info_card`,
   padding 16dp, title/body/кнопка `monitoring_battery_settings`) и кнопка
   `monitoring_permission_settings` (visibility gone) под текстом ошибки.

6. `MonitoringActivity.cs` — клик батареи с двухуровневым fallback
   (`ActionIgnoreBatteryOptimizationSettings` → `ActionApplicationDetailsSettings` с `package:`
   → Toast); показ кнопки настроек только при permission denied. Media/session — не трогать.

7. Проверки:
   - `dotnet test ...\BabyMonitor.Application.Tests.csproj --filter "FullyQualifiedName~DiagnosticsReportBuilderTests" -v:q`
   - `dotnet build ...\BabyMonitor.slnx -c Release -v:q`
   - `dotnet test ...\BabyMonitor.slnx --no-build -c Release -v:q`
   Рабочая папка: `C:\Users\teho19\AppData\Local\Temp\gigatool\sdk11`.

## Риски

- Отчёт собирается только при наличии snapshot; до этого — Toast `diagnostics_copy_unavailable`,
  заглушка не копируется.
- OEM-настройки батареи: два fallback-уровня.
- Архитектурные тесты: Application не получает Android-типов и запрещённых зависимостей.
