# Окно «О программе», перенос обновлений, шаринг ссылки на релиз, выпуск v0.7.8

Дата: 2026-12-23. Основание: владелец — «Убери из настроек информацию о программе и кнопку
обновления. Перенеси в отдельное окно "О программе". Добавь туда функцию передачи ссылки для
скачивания и установки последнего релиза в мой гитхаб. И обнови с выпуском релиза. убедись что
нормально CI\CD прошел»; дополнительно: «закомить и запушь конечно же, незабудь».

## Текущее состояние (разведка)

- Отдельного экрана «Настройки» и окна «О программе» нет. Единственная точка входа обновлений —
  кнопка `updates_button` «Обновления» на главном экране (`activity_main.xml:144-151`,
  `MainActivity.cs:57,121-131` → `UpdateActivity`); на экране `UpdateActivity` — «Текущая
  версия: {0}» (`update_current_version_format`), статус, «Проверить обновления»,
  «Скачать и установить», чекбокс «Проверять автоматически раз в сутки».
- Фоновая автопроверка обновлений при запуске — в `MainActivity` (`OnResume`), при найденном
  обновлении показывается диалог «Доступно обновление» → «Обновить» → `UpdateActivity`.
- Версия приложения в UI — только в `DiagnosticsActivity` (`diagnostics_app_version_format`),
  берётся через `PackageManager` (`VersionName ?? "?"`).
- GitHub-ссылки зашиты в Infrastructure: `GitHubReleaseUpdateSource.ManifestUrl`
  (`.../releases/latest/download/update-manifest.json`), `ApkUpdateDownloader.ReleaseDownloadBaseUrl`
  (`.../releases/latest/download/`). Константы страницы последнего релиза
  (`https://github.com/Dzirt089/baby-monitor/releases/latest`) нет.
- Шаринга (`Intent.ActionSend`/`CreateChooser`) в проекте нет; есть копирование в буфер обмена
  (`DiagnosticsActivity`) и системные Intent.
- Guard-тесты: `ThemeResourcesTests` содержит явный список экранов (новый `activity_about.xml`
  обязателен в списке), `ScreenRedesignTests` — списки inner-экранов с Up и bg_card, фиксированные
  id/атрибуты Main; `CalmNightDesignTests` — точный список кнопок Main; `StringsAndGuardsAuditTests`
  запрещает русские литералы в C# App/Platform.
- В рабочей копии — незакоммиченные изменения прошлой задачи (D16: доставка настроек, гейт
  передачи по плачу, шумоподавитель, индикация Child; 1396/1396 тестов) и `[Unreleased]` в
  CHANGELOG. Релиз = v0.7.8 (708) и включает эти изменения.

## Решение

### 1. Окно «О программе»
- Новый экран `AboutActivity` (`[Activity(Label = "@string/about_label", Exported = false)]`,
  ActionBar up/Home → `Finish()`, `ScrollView` + `bg_card`, `EdgeToEdgeInsets.Apply(this)`),
  layout `activity_about.xml`, строки `about_*` в `Resources/values/strings.xml`.
- Содержимое:
  - название приложения и версия: «Версия приложения: {0}» (`about_version_format`), версия —
    из `PackageManager` (`VersionName ?? "?"`);
  - краткое описание: локальная радионяня без аккаунта и облака, звук не записывается;
  - кнопка «Обновления» (`about_updates_button`, стиль Secondary) → `UpdateActivity`
    (перенесённая кнопка обновления);
  - строка ссылки на последний релиз и кнопка «Поделиться ссылкой» (`about_share_button`,
    стиль Primary): `Intent.ActionSend` (`text/plain`) + `Intent.CreateChooser` с текстом
    `about_share_text_format` = «Радионяня — последний релиз: {0}» и `about_share_subject`;
  - fallback: `ActivityNotFoundException` → копирование ссылки в буфер обмена и Toast
    `about_link_copied`.
- Главный экран: кнопка `updates_button` удаляется, вместо неё — кнопка `about_button`
  «О программе» (тот же стиль `Widget.BabyMonitor.Button.Text`), открывает `AboutActivity`.
  Фоновая автопроверка и диалог «Доступно обновление» остаются на `MainActivity`
  (обновления по-прежнему достижимы из About и из диалога).
- `UpdateActivity` не меняет логику; её экран остаётся экраном обновлений.

### 2. Ссылка на последний релиз
- Новый Application-класс `BabyMonitor.Application.Updates.AppUpdateLinks`:
  `LatestReleasePageUrl = "https://github.com/Dzirt089/baby-monitor/releases/latest"`.
- `AboutActivity` формирует текст шаринга из `AppUpdateLinks.LatestReleasePageUrl` (без
  захардкоженного URL в App-слое).

### 3. Guard-тесты и юнит-тесты
- `AppUpdateLinksTests` (Application): URL страницы релиза корректен и ведёт на `releases/latest`
  репозитория `Dzirt089/baby-monitor`.
- `AboutScreenGuardTests` (Architecture): `AboutActivity` `Exported=false`, Home/Up, `ScrollView` +
  `EdgeToEdgeInsets.Apply`; `activity_about.xml` в списке экранов `ThemeResourcesTests`;
  `about_*` строки существуют и формат `{0}`; шаринг использует `Intent.ActionSend`,
  `Intent.CreateChooser`, `AppUpdateLinks.LatestReleasePageUrl`; кнопок «Назад» внизу нет;
  обновление списков `ScreenRedesignTests` (inner screens with up/bg_card, Main без
  `updates_button` и с `about_button`), `CalmNightDesignTests` (кнопки Main).

### 4. Релиз v0.7.8 и CI/CD
- `Directory.Build.props`: 0.7.8 (versionCode 708); `CHANGELOG.md`: `[Unreleased]` →
  `[0.7.8] - 2026-12-23`; обновить README, roadmap, DECISIONS, device-checklist, TASK.
- Проверки на ASCII-копии: `dotnet build BabyMonitor.slnx -c Release` (0 warnings/0 errors),
  4 тестовые сборки, `dotnet format --verify-no-changes --no-restore`, vuln scan,
  `git diff --check`.
- Коммит всех изменений (D16 + About), push в `main`; дождаться зелёного CI workflow
  (`.github/workflows/ci.yml`); поставить и запушить тег `v0.7.8`; отследить Release workflow
  (`.github/workflows/release.yml`: verify → подписанный APK → checksum → update-manifest.json →
  GitHub Release); проверить наличие ассетов релиза; при ошибках — исправить и повторить.
- Тэги не перемещаются; старые версии не трогаем.

## Что нельзя
- не менять: pairing-криптографию, роли Child/Parent, ApplicationId, signing secrets, протокол
  signaling v2, логику загрузки/установки обновлений;
- не добавлять NuGet-пакеты; не переносить Android-типы в Domain/Application;
- не логировать/сохранять PCM/Opus, токены, ключи, fingerprints, IP, персональные данные;
- не ослаблять существующие тесты; не удалять функциональность обновлений (переносится, а не
  исчезает);
- device-сценарии не объявлять выполненными без реального прогона.

## Критерии приёмки
- На главном экране нет кнопки «Обновления»; есть «О программе» → `AboutActivity`.
- Окно «О программе» показывает название/версию/описание, открывает обновления, умеет
  поделиться ссылкой на `https://github.com/Dzirt089/baby-monitor/releases/latest`
  (ShareSheet, fallback — буфер обмена).
- Все guard/юнит-тесты зелёные, build Release 0/0, format exit 0, vuln чисто, diff-check чист.
- Версия 0.7.8 (708), CHANGELOG/README/roadmap/DECISIONS/TASK/чеклист обновлены.
- Коммит и push в `main`, CI зелёный, тег `v0.7.8` запушен, Release workflow зелёный,
  GitHub Release содержит APK, checksum и update-manifest.json.
- Device-проверка окна «О программе» и шаринга — за владельцем (отмечено в чеклисте).
