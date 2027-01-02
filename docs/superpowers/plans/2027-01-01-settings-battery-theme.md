# План: «Настройки» — «Настройка батареи», мастер первого запуска и выбор темы

Спека: `docs/superpowers/specs/2027-01-01-settings-battery-theme-design.md`.
Правила кода — `MOBILE.md`; работа пулом субагентов по MCP superpowers: RED → GREEN → ревью →
проверка. Без отдельного указания владельца коммит/пуш/релиз не выполнять.

## Task 1. RED-тесты (субагент-тестовик)

Файлы: обновить `tests/BabyMonitor.Architecture.Tests/ThemeResourcesTests.cs`,
`ScreenRedesignTests.cs`, `CalmNightDesignTests.cs`, `UiAuditAppTests.cs`,
`AndroidManifestTests.cs`; новый `tests/BabyMonitor.Architecture.Tests/SettingsBatteryThemeGuardTests.cs`.
- Зафиксировать: `main_settings_button` и переход в `SettingsActivity` с главного для всех;
  `activity_settings.xml` и `SettingsActivity` в списках экранов/Up/layouts/ScrollView/
  EdgeToEdgeInsets; перенос карточки батареи (в `activity_monitoring.xml` её нет и нет
  `monitoring_battery_*`; в `activity_settings.xml` есть `settings_background_status` с
  live-region/строкой/цветом и `settings_background_open`; `monitoring_keep_screen_on` и
  KeepScreenOn-проверки остаются в `activity_monitoring.xml`/`MonitoringActivity`, battery-
  часть старого теста `ThemeResourcesTests` разделяется и переносится на `SettingsActivity`);
  пункты «Работа в фоне» (`settings_background_*`), «Автозагрузка» (`settings_autostart_*`),
  «Косвенный запуск» (`settings_secondary_launch_*`), «Мастер настройки батареи»
  (`settings_battery_wizard_open`); статусы по таблице из спеки (§4) и
  `settings_battery_status_check_settings`; раздел «Тема» (`theme_group`/`theme_system`/
  `theme_light`/`theme_dark`), дефолт system; отсутствие новых permissions и AppCompat;
  адаптер `AndroidBatterySettings` без `resolveActivity`, с try/catch и точным списком OEM
  component-intent из спеки (§6), без выдуманных классов; `BatterySetupActivity`/
  `activity_battery_setup.xml`, флаг `battery_setup_seen`, запуск в `MainActivity.OnResume`
  после обучения и до `_pendingUpdate`/`StartAutoUpdateCheck`; `ThemeSettingsStore`/
  `theme_mode`, `ThemedActivity.AttachBaseContext`/`Configuration.UiMode`/
  `CreateConfigurationContext`/`_appliedThemeMode`/guarded `Recreate()`, наследование
  `PermissionActivity` и `TutorialActivity`, подавление программного `CheckedChange`;
  `TutorialSettingsStore.IsSeen`; отсутствие `battery_setup_seen`/`theme_mode` вне нужных
  сторов, строки и доступность.
- Проверка: `dotnet test BabyMonitor.slnx --filter ...` — новые/обновлённые тесты падают по
  ожидаемым причинам (RED), существующие guard-требования не ослаблены.

## Task 2. GREEN — сторы и база темы (субагент-исполнитель)

Файлы: `src/BabyMonitor.App/Composition/ThemeSettingsStore.cs`,
`src/BabyMonitor.App/Composition/BatterySetupSettingsStore.cs`,
`src/BabyMonitor.App/Composition/TutorialSettingsStore.cs`,
`src/BabyMonitor.App/Presentation/ThemedActivity.cs`,
`src/BabyMonitor.App/Presentation/PermissionActivity.cs`,
`src/BabyMonitor.App/TutorialActivity.cs`.
- `ThemeMode` System/Light/Dark, `theme_mode` в `babymonitor_ui`, дефолт System.
- `ThemedActivity`: `_appliedThemeMode` из `AttachBaseContext`; Light/Dark — `Configuration` +
  `UiMode` + `CreateConfigurationContext`, System — без изменений; `OnResume` —
  `!IsFinishing && mode != _appliedThemeMode` → `Recreate()` без `base.OnResume()`, иначе
  `base.OnResume()`; `PermissionActivity` и `TutorialActivity` наследуют `ThemedActivity`;
  `TutorialActivity` теряет прямое наследование `Activity` без изменения поведения.
- `TutorialSettingsStore.IsSeen(Context)` (чтение `tutorial_seen` без записи; существующие
  `TryConsumeFirstRun`/`MarkSeen` не менять); `BatterySetupSettingsStore` по образцу
  `TutorialSettingsStore` (`IsSeen`/`MarkSeen`, `battery_setup_seen`, `babymonitor_ui`).
- Критерий: тесты темы/стора зелёные, существующие Tutorial-тесты не сломаны.

## Task 3. GREEN — платформенный адаптер батареи (субагент-исполнитель)

Файл: `src/BabyMonitor.Platform.Android/Power/AndroidBatterySettings.cs`.
- Статусы: `IsIgnoringBatteryOptimizations`, `IsBackgroundRestricted` (API 28+).
- Лаунчеры: battery optimization (`ActionIgnoreBatteryOptimizationSettings` + fallback
  `ActionApplicationDetailsSettings`), OEM-автозагрузка (Huawei/Honor, Xiaomi, Samsung,
  OPPO/Realme/OnePlus, Vivo) и косвенный запуск Huawei/Honor; перебор component-intent,
  try/catch с безопасным логом, без `resolveActivity`, без новых разрешений/`<queries>`.
- Критерий: guard-тесты адаптера зелёные, сборка Platform.Android без предупреждений.

## Task 4. GREEN — экран «Настройки» и перенос батареи (субагент-исполнитель)

Файлы: новые `src/BabyMonitor.App/SettingsActivity.cs`,
`src/BabyMonitor.App/Resources/layout/activity_settings.xml`; изменить
`Resources/values/strings.xml`, `Resources/layout/activity_main.xml`,
`MainActivity.cs`, `Resources/layout/activity_monitoring.xml`, `MonitoringActivity.cs`.
- `activity_settings.xml`: `ScrollView`, карточки/кнопки общих стилей, разделы «Настройка
  батареи» и «Тема», статусы (`settings_background_status`, `settings_autostart_status`,
  `settings_secondary_launch_status`), кнопки (`settings_background_open`,
  `settings_autostart_open`, `settings_secondary_launch_open`,
  `settings_battery_wizard_open`), `RadioGroup` `theme_group` (`theme_system`/`theme_light`/
  `theme_dark`, 48dp+), live-region.
- `SettingsActivity`: EdgeToEdge, ActionBar Up, статус по таблице спеки §4
  (`PackageName` пуст / `IsIgnoringBatteryOptimizations` / `IsBackgroundRestricted`), открытие
  системных и OEM-экранов через `AndroidBatterySettings`, переключение темы с подавлением
  программного `CheckedChange`, сохранением и `Recreate()`, кнопка запуска мастера,
  `Exported=false`.
- `MainActivity`: кнопка `main_settings_button` рядом с «О программе», `OpenSettings()`;
  при запуске мастера — ранний выход из `OnResume` до показа `_pendingUpdate` и
  `StartAutoUpdateCheck`, сохраняя их на следующий `OnResume`.
- Убрать карточку батареи и её методы из `MonitoringActivity`/`activity_monitoring.xml`;
  сохранить права/DND/fullscreen/Wi-Fi; `monitoring_keep_screen_on`/KeepScreenOn остаются.
- Строки: точные ключи из спеки (`settings_battery_*`, `settings_background_*`,
  `settings_autostart_*`, `settings_secondary_launch_*`, `settings_theme_*`,
  `settings_title`, `cd_main_settings`, `cd_settings_*`), без дублей/ALL CAPS/русских
  литералов в C#; удалить/переименовать мёртвые ключи `monitoring_battery_*`.
- Критерий: guard-тесты экрана/строк/доступности/стилей зелёные; старые battery-проверки
  разделены (карточка → `SettingsActivity`, KeepScreenOn → `MonitoringActivity`).

## Task 5. GREEN — мастер батареи при первом запуске (субагент-исполнитель)

Файлы: новые `src/BabyMonitor.App/BatterySetupActivity.cs`,
`src/BabyMonitor.App/Resources/layout/activity_battery_setup.xml`; изменить `MainActivity.cs`,
`Resources/values/strings.xml`.
- 3 шага: «Батарея» (статус, открытие настроек, обновление в `OnResume`), «Автозагрузка»,
  «Косвенный запуск»; «Шаг N из 3», «Открыть», «Далее»/«Готово», «Пропустить»; Back на
  шаге >1 — назад, иначе завершить; Up/Home — завершить; сохранять шаг в Bundle; при
  завершении/пропуске/Back/Up — `MarkSeen`.
- `MainActivity.OnResume`: одноразовый запуск мастера, если `TutorialSettingsStore.IsSeen`
  (`tutorial_seen`) стоит, а `battery_setup_seen` — нет; защита от повторного запуска в
  пределах экземпляра; проверка после `RefreshActiveSession()` и до `_pendingUpdate`/
  `StartAutoUpdateCheck`; при запуске мастера ранний выход без сброса `_pendingUpdate` и без
  авто-проверки, обычная логика — на следующем `OnResume` после возврата; `Exported=false`,
  EdgeToEdge, ActionBar Up, кнопки/строки/доступность.
- Критерий: guard-тесты мастера/потока зелёные, существующие U15/U18 не ослаблены.

## Task 6. Ревью и документация

- Независимый ревьюер: перенос без потери функций, безопасность интентов/логов, отсутствие
  новых permissions, гонки `Recreate`/мастера, целостность guard-тестов, строки/доступность.
  Замечания закрыть в рабочем дереве и повторить проверки.
- Обновить `TASK.md` (прогресс/итог), `DECISIONS.md` (решение по теме/батарее/мастеру без
  новых разрешений), `CHANGELOG.md`, README/roadmap при необходимости, чеклист device-проверок
  (OEM-экраны Huawei/Honor/Xiaomi/Samsung, мастер, тема) — без проставления PASS.

## Task 7. Финальная верификация

- `dotnet build BabyMonitor.slnx -c Release` — 0 warnings/0 errors (при необходимости на
  ASCII-копии, как принято в проекте).
- `dotnet test BabyMonitor.slnx --no-build -c Release` — все тесты зелёные; отдельно
  Architecture guard-тесты.
- `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore` (если доступен SDK).
- `dotnet list BabyMonitor.slnx package --vulnerable --include-transitive`; `git diff --check`.
- Вставить реальный вывод команд в итог; device-сценарии (OEM-экраны, мастер, тема) не
  объявлять проверенными без реального прогона владельцем.
