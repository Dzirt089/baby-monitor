# Настройки: «Настройка батареи», мастер первого запуска и выбор темы

Дата: 2027-01-01. Основание: владелец: «Необходимо доработать: 1) Добавить пункт об
включении в настройках работы в фоне, автозагрузки, косвенного запуска. К уже имеющимся
параметрам настроек. 2) При установки приложения, максимально автоматизировать добавление
данного приложения во все настройки батарейки (*и пункт 1) чтобы обеспечить минимум действий
для пользователя, который не знает как это настраивать. 3) Пункты эти вытащить из "Режим
родитель" в отдельный пункт "Настройки" - "Настройка батареи". Настройки все доступными
сделать для всех. 4) Добавить в настройки выбор темы, её нет сейчас.»

Ответы владельца на уточняющие вопросы (2027-01-01):
- «Работа в фоне», «Автозагрузка», «Косвенный запуск» — это пункты-переходы в системные
  экраны OEM с показом состояния там, где его можно определить; реального автозапуска
  мониторинга после перезагрузки нет.
- Автоматизация при установке — мастер при первом запуске (после обучения) без новых
  опасных разрешений: кнопки «Открыть» для системных экранов, проверка «Не ограничивать
  батарею», возврат к следующему шагу.
- В «Настройки» выносятся раздел «Настройка батареи» и выбор темы, доступные всем (Child и
  Parent); чувствительность, автокалибровка, ИИ плача, DND, полный экран, «не гасить экран»,
  «ночью приглушать» остаются на экране мониторинга как сейчас.
- Тема: «Системная / Светлая / Тёмная», по умолчанию «Системная», применяется ко всем экранам.

## 1. Цель и границы

Сделать настройку батареи и выбор темы доступными из отдельного пункта «Настройки» на
главном экране для всех ролей, вынести карточку батареи из «Режима родителя» и провести
пользователя через настройки батареи/OEM-разрешений при первом запуске с минимумом действий.

Не входит:
- новые разрешения манифеста (`REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`, `RECEIVE_BOOT_COMPLETED`,
  exact alarm и т.п.);
- реальный автозапуск мониторинга/микрофона после перезагрузки (действующее правило
  `MOBILE.md`: после reboot микрофон сам не стартует);
- автоматическое переключение системных тумблеров (Android этого не позволяет);
- AppCompat/AndroidX Material (запрещены `MOBILE.md`);
- изменения signaling v2, pairing-криптографии, ролей Child/Parent, ApplicationId/подписи,
  аудиопайплайна и приватности.

## 2. Ограничения платформы (проверено)

- Android не имеет хука «при установке»: автоматизация возможна только при первом запуске
  приложения по действию пользователя.
- Приложение не может само включать системные переключатели; можно открыть системный экран
  через `startActivity` и проверить часть статусов.
- Публично определяются: `PowerManager.IsIgnoringBatteryOptimizations(package)` (API 23+) и
  `ActivityManager.IsBackgroundRestricted()` (API 28+). Состояние OEM-переключателей
  «Автозагрузка»/«Косвенный запуск» публичного API не имеет — показываем честный статус
  «Проверьте в системных настройках».
- `startActivity` для явных component-intent не требует `<queries>`; `resolveActivity` не
  используем (официальная рекомендация — try/catch). Новые `<queries>` не нужны.
- `UiModeManager.setApplicationNightMode` доступен с API 31, не имеет режима «как в системе» и
  не покрывает API 24–30; AppCompatDelegate запрещён. Для единого поведения на API 24–36
  выбран ручной override `Configuration.UiMode` в `AttachBaseContext` с подменой base context
  (`CreateConfigurationContext`), который переключает существующие `values-night`-ресурсы.

## 3. Подходы и выбор

### Батарея и мастер
1. **Системный диалог батареи через `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`** — быстрее, но
   restricted permission для Google Play, требует ADR/декларации и меняет Data Safety;
   отклонено ответом владельца.
2. **Мастер при первом запуске без новых разрешений (выбрано)** — по шагам открывает
   системные экраны по кнопке, проверяет статус батареи, возвращает к следующему шагу.
3. **Только инструкция** — меньше автоматизации; отклонено.

OEM-экраны открываются цепочкой явных component-intent с fallback на сведения о приложении;
ошибки запуска перехватываются на границе адаптера.

### Тема
1. **AppCompatDelegate** — запрещён `MOBILE.md`.
2. **`UiModeManager.setApplicationNightMode` (API 31+)** — не покрывает 24–30, нет режима
   «как в системе»; только как дополнение, не как основа.
3. **Отдельные Light/Dark-темы с дублированием цветовых токенов** — потребует переписывать
   прямые `@color/...` во всех layout; рискованно и раздувает ресурсы.
4. **Override `Configuration.UiMode` в `ThemedActivity.AttachBaseContext` (выбрано)** —
   использует готовые `values`/`values-night` и темы `Theme.BabyMonitor`; для режима
   «Системная» конфигурация не трогается; при смене темы Activity пересоздаётся.

## 4. Экран «Настройки»

- Новая `SettingsActivity` (`[Activity(Label="@string/settings_title", Exported=false)]`,
  наследует `PermissionActivity`) и `activity_settings.xml`.
- Вход: новая кнопка `main_settings_button` на главном экране рядом с «О программе» /
  «Обучение» — доступна до выбора роли и обеим ролям. `MainActivity.OpenSettings()`.
- Layout: корень `ScrollView`, без `fitsSystemWindows`, `EdgeToEdgeInsets.Apply(this)`,
  ActionBar Up + `OnOptionsItemSelected(Home)`, кнопки только общих стилей, карточки
  `bg_card`/`bg_info_card` с контрастным цветом текста, live-region для статусов.
- Раздел «Настройка батареи»:
  - вводная карточка «Чтобы радионяня не уснула» (строки `settings_battery_title`,
    `settings_battery_body`, перенесённый смысл из мониторинга);
  - строка «Работа в фоне» (`settings_background_title`/`_body`): статус
    `settings_background_status` (live-region polite), кнопка `settings_background_open`
    открывает `ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS` с fallback на сведения о
    приложении. Тексты статуса (таблица «состояние → строка») вычисляются единым маппингом
    `Presentation/BatteryStatusText.GetResId` (общий для экрана настроек и мастера):
    - пустой `PackageName` → `settings_battery_status_unknown` («Не удалось определить —
      проверьте в настройках»);
    - `IsIgnoringBatteryOptimizations == false` → `settings_battery_status_optimized`
      («Система ограничивает батарею — разрешите работу в фоне»);
    - иначе `IsBackgroundRestricted == true` (API 28+) → `settings_battery_status_restricted`
      («Система ограничивает фоновую работу»);
    - иначе → `settings_battery_status_allowed` («Работа в фоне разрешена»);
  - строка «Автозагрузка» (`settings_autostart_title`/`_body`): статус (TextView
    `settings_autostart_status`) = единая строка `settings_battery_status_check_settings`
    («Проверьте переключатель в системных настройках»), кнопка `settings_autostart_open`
    открывает OEM-экран автозапуска с fallback на сведения о приложении;
  - строка «Косвенный запуск» (`settings_secondary_launch_title`/`_body`): статус (TextView
    `settings_secondary_launch_status`) = та же единая строка
    `settings_battery_status_check_settings`, кнопка `settings_secondary_launch_open` открывает
    OEM-экран запуска Huawei/Honor с fallback; отдельные строковые ключи
    `settings_autostart_status`/`settings_secondary_launch_status` не заводятся (это id
    TextView), как и `settings_battery_wizard_title`/`battery_wizard_status_check`;
  - кнопка `settings_battery_wizard_open` «Мастер настройки батареи» — повторно открывает
    мастер;
  - при недоступности системного экрана (`AndroidBatterySettings` вернул false) и настройки, и
    мастер показывают общее уведомление `Presentation/SettingsUnavailableToast` (строка
    `monitoring_settings_unavailable`) без дублирующих локальных toast-методов.
- Раздел «Тема»: `RadioGroup` `theme_group` с `theme_system` («Как в системе», по умолчанию),
  `theme_light` («Светлая»), `theme_dark` («Тёмная»); выбор сохраняется и применяется сразу;
  тач-цели ≥48dp, подписи из `strings.xml` (`settings_theme_title`, `settings_theme_system`,
  `settings_theme_light`, `settings_theme_dark`), без хардкода.
- Из `MonitoringActivity` и `activity_monitoring.xml` карточка батареи удаляется целиком
  (`monitoring_battery_*`, `RenderBatteryStatus`, `OpenBatterySettings`); старые ключи
  `monitoring_battery_title/body/open/status_*/cd_monitoring_battery_settings` удаляются или
  заменяются `settings_*` без мёртвых строк. `monitoring_keep_screen_on` и KeepScreenOn
  остаются в мониторинге. Общие `TryOpenApplicationSettings`/`TryStartSettings`/
  `ShowSettingsUnavailable` остаются для прав/DND/full-screen/Wi-Fi. Guard-тесты
  перенацеливаются и разделяются явно: battery-ассерты — на `SettingsActivity`/
  `activity_settings.xml`, KeepScreenOn-ассерты — на `MonitoringActivity`, не ослабляются.

## 5. Мастер настройки батареи при первом запуске

- Новая `BatterySetupActivity` (`[Activity(Label="@string/battery_wizard_title",
  Exported=false)]`) и `activity_battery_setup.xml` (оформление как Tutorial: шаг, заголовок,
  текст, статус, кнопки).
- Флаг `battery_setup_seen` в `babymonitor_ui` (`BatterySetupSettingsStore`), по образцу
  `TutorialSettingsStore`; `MarkSeen` при «Готово», «Пропустить», Back на первом шаге и Up/Home
  (Back на шагах 2–3 возвращает на предыдущий шаг).
- Запуск один раз: `MainActivity.OnResume` после обучения, когда `TutorialSettingsStore.IsSeen`
  (`tutorial_seen`) уже стоит, а `battery_setup_seen` — нет; защита от повторного старта в
  пределах экземпляра. Проверка/запуск мастера выполняется в `OnResume` после
  `RefreshActiveSession()` и **до** показа `_pendingUpdate` и `StartAutoUpdateCheck`; если
  мастер запущен — в этом `OnResume` диалог обновления не показывается, `_pendingUpdate` не
  сбрасывается, авто-проверка не стартует; после возврата из мастера следующий `OnResume`
  выполняет обычную логику. У обновившихся пользователей с уже пройденным обучением мастер
  откроется один раз при следующем запуске. При не завершённом обучении мастер не
  открывается.
- Шаги (3): «Батарея» (статус через `BatteryStatusText`, кнопка открытия настроек батареи,
  проверка в `OnResume`), «Автозагрузка» (кнопка открытия OEM-экрана), «Косвенный запуск»
  (кнопка открытия OEM-экрана Huawei/Honor); на шагах 2–3 статус —
  `settings_battery_status_check_settings`, при недоступном экране — `SettingsUnavailableToast`.
  После возврата из системного экрана пользователь нажимает «Далее»/«Готово»; шаги можно
  пропустить. Прогресс — «Шаг N из 3»; текущий шаг сохраняется в `OnSaveInstanceState` и
  восстанавливается в `OnCreate`.
- Мастер доступен повторно из «Настройки» → «Настройка батареи» → «Мастер настройки батареи».
- Микрофон/мониторинг после перезагрузки мастер не запускает.

## 6. Платформенный адаптер батареи

Новый `Platform.Android/Power/AndroidBatterySettings.cs` (по образцу
`AndroidNotificationPolicyAccess`):
- `IsIgnoringBatteryOptimizations(Context)`, `IsBackgroundRestricted(Context)` (API 28+);
- `TryOpenBatteryOptimizationSettings(Activity)` — `ActionIgnoreBatteryOptimizationSettings`
  → fallback `ActionApplicationDetailsSettings` c `package:` URI;
- `TryOpenAutostartSettings(Activity)` — перебор явных component-intent (все OEM-компоненты
  из community-источников, официальной гарантии нет; на устройстве проверяются владельцем):
  - Huawei: `com.huawei.systemmanager` /
    `com.huawei.systemmanager.startupmgr.ui.StartupNormalAppListActivity`,
    `com.huawei.systemmanager.appcontrol.activity.StartupAppControlActivity`,
    `com.huawei.systemmanager.optimize.process.ProtectActivity`;
  - Honor: `com.hihonor.systemmanager` /
    `com.hihonor.systemmanager.startupmgr.ui.StartupNormalAppListActivity`;
  - Xiaomi/Redmi/POCO: `com.miui.securitycenter` /
    `com.miui.permcenter.autostart.AutoStartManagementActivity`;
  - Samsung: `com.samsung.android.lool` /
    `com.samsung.android.sm.battery.ui.BatteryActivity`,
    `com.samsung.android.sm.ui.battery.BatteryActivity`,
    `com.samsung.android.sm.battery.ui.usage.CheckableAppListActivity`;
  - OPPO: `com.coloros.safecenter` /
    `com.coloros.safecenter.permission.startup.StartupAppListActivity`,
    `com.coloros.safecenter.startupapp.StartupAppListActivity`;
    `com.oppo.safe` / `com.oppo.safe.permission.startup.StartupAppListActivity`;
  - OnePlus: `com.oneplus.security` /
    `com.oneplus.security.chainlaunch.view.ChainLaunchAppListActivity`;
  - Realme: `com.oplus.safecenter` /
    `com.oplus.safecenter.startupapp.view.StartupAppListActivity`;
  - Vivo: `com.iqoo.secure` / `com.iqoo.secure.ui.phoneoptimize.AddWhiteListActivity`,
    `com.iqoo.secure` / `com.iqoo.secure.ui.phoneoptimize.BgStartUpManager`;
    `com.vivo.permissionmanager` /
    `com.vivo.permissionmanager.activity.BgStartUpManagerActivity`;
  - Meizu и прочие без подтверждённого компонента — сразу fallback на сведения о приложении;
- `TryOpenSecondaryLaunchSettings(Activity)` — экран Huawei/Honor (стартовый менеджер:
  Huawei `StartupNormalAppListActivity`, `StartupAppControlActivity`; Honor
  `StartupNormalAppListActivity`) с тем же fallback;
- fallback для обоих — `ActionApplicationDetailsSettings` с `package:` URI;
- перехват только `ActivityNotFoundException`/`SecurityException` на границе запуска с
  безопасным логом уровня Debug (только имя типа исключения, без PII); прочие ошибки не
  маскируются. `resolveActivity` не используется, новые разрешения и `<queries>` не
  добавляются. Список компонентов вынесен в один именованный массив в адаптере и проверяется
  guard-тестом по этим точным строкам (без выдуманных классов).

## 7. Тема

- `ThemeMode { System, Light, Dark }`, `ThemeSettingsStore` (`babymonitor_ui`, ключ
  `theme_mode` = `system|light|dark`, дефолт `system`).
- `Presentation/ThemedActivity : Activity`:
  - поле `_appliedThemeMode` записывается в `AttachBaseContext`, там же сбрасывается
    `_themeRecreateRequested`; для Light/Dark клонирует `Configuration`, выставляет `UiMode`
    через enum `UiMode.NightYes`/`UiMode.NightNo` с маской `UiMode.NightMask`
    (`(themed.UiMode & ~UiMode.NightMask) | nightBits`; устаревшие константы
    `Configuration.UiModeNight*` не используются) и подменяет base context через
    `CreateConfigurationContext`; для System — передаёт `newBase` без изменений;
  - `EnsureThemeCurrent()`: при `_themeRecreateRequested` сразу возвращает true; при
    `IsFinishing` или совпадении `ThemeSettingsStore.GetMode(this)` с `_appliedThemeMode` —
    false; иначе выставляет `_themeRecreateRequested = true`, вызывает `Recreate()` и
    возвращает true;
  - `OnResume`: вызывает `EnsureThemeCurrent()`; при true выходит до `base.OnResume()` и
    побочных действий экрана; иначе — `base.OnResume()`. Наследники (`PermissionActivity`,
    `MainActivity`, `MonitoringActivity`, `PairingActivity`, `UpdateActivity`,
    `SettingsActivity`, `BatterySetupActivity`) в своих `OnResume` также сначала вызывают
    `EnsureThemeCurrent()` и при true выходят до `base.OnResume()`/обновления состояния.
    Новый экземпляр после `Recreate()` получает актуальный режим в `AttachBaseContext`,
    поэтому цикла пересоздания нет. `PermissionActivity.OnResume` вызывает
    `EnsureThemeCurrent()` до `base.OnResume()` и `IsVisible = true`, поэтому при смене темы
    `IsVisible` не поднимется у старого экземпляра.
- `PermissionActivity : ThemedActivity`; `TutorialActivity : ThemedActivity` (вместо прямого
  `Activity`); новый `SettingsActivity`/`BatterySetupActivity` наследуют `PermissionActivity`.
- Смена темы в `SettingsActivity`: при программной установке `RadioGroup` в `OnCreate`
  подписка на `CheckedChange` выполняется после установки или с флагом подавления; обработчик
  игнорирует `checkedId == -1` и совпадение с текущим режимом, иначе сохраняет и вызывает
  `Recreate()`. При возврате на главный и другие экраны базовый `OnResume` пересоздаёт их с
  новой темой. Системная смена `uiMode` работает как сейчас (Activity не объявляют `UiMode` в
  `configChanges`).
- `values`/`values-night` темы и палитры не меняются; статус-бар/навигация берутся из темы.

## 8. Строки, документация, тесты

- Все пользовательские тексты — новые ключи `strings.xml` (без ALL CAPS, дублей, `GetString`
  с аргументами; формат через `string.Format(GetString(...), ...)`), старые ключи батареи
  переносятся/переименовываются без мёртвых строк.
- Статус батареи на экране настроек и в мастере вычисляется единым маппингом
  `Presentation/BatteryStatusText.GetResId`; для автозагрузки и косвенного запуска
  используется одна строка `settings_battery_status_check_settings` (отдельные строковые ключи
  `settings_autostart_status`/`settings_secondary_launch_status`/`settings_battery_wizard_title`/
  `battery_wizard_status_check` не заводятся; `settings_autostart_status`/
  `settings_secondary_launch_status` — только id TextView); при недоступности системного экрана
  оба экрана показывают общий `Presentation/SettingsUnavailableToast`. Дублирующие строки и
  методы не остаются.
- Обновляются guard-тесты (списки экранов `ThemeResourcesTests`, `ScreenRedesignTests`,
  `UiAuditAppTests`, `CalmNightDesignTests`, `AndroidManifestTests` — новые Activity
  `exported=false`, permissions прежние). Новый guard-тест `SettingsBatteryThemeGuardTests`
  фиксирует: кнопку «Настройки» и доступность всем ролям, перенос карточки батареи, новые
  пункты и статусы, адаптер без `resolveActivity` и новых permissions, мастер и флаг
  `battery_setup_seen`, стор темы и `ThemedActivity`/override, отсутствие AppCompat,
  наличие строк/лейаутов/доступности. Старые battery-проверки разделены: карточка батареи —
  на `SettingsActivity`/`activity_settings.xml`, `KeepScreenOn` — на `MonitoringActivity`.
- Обновить `TASK.md`, `DECISIONS.md`, `CHANGELOG.md`, README/roadmap при необходимости,
  чеклист device-проверок (OEM-экраны, мастер, тема) — без статуса PASS без реального прогона.

## 9. Результат проверки

- Build Release на ASCII-копии — 0 warnings/0 errors.
- `dotnet test BabyMonitor.slnx --no-build -c Release` — Domain 48/48, Architecture 333/333,
  Infrastructure 366/366, Application 909/909, всего **1656/1656**.
- `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore` — exit 0.
- `dotnet list BabyMonitor.slnx package --vulnerable --include-transitive` — уязвимых пакетов
  нет (exit 0).
- Device-проверки не выполнялись: реальные OEM-экраны (Huawei/Honor/Xiaomi/Samsung и др.),
  переключение темы на всех экранах и мастер на устройстве — ожидают владельца (чеклист
  `docs/operations/device-test-checklist-v0.3.0.md` §P), статус PASS не заявляется.
- Коммит/пуш/релиз не выполнялись — отдельного указания владельца не было.
