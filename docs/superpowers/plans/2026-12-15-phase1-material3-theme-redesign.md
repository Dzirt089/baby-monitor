# План Phase 1: тема, редизайн, индикатор звука

**Статус:** выполнено (Phase 1 реализована и запушена; ожидаемые числа тестов — исторические вехи, актуальный gate — 795/795, см. CHANGELOG/TASK).
**Спека:** `docs/superpowers/specs/2026-12-15-phase1-material3-theme-redesign-design.md`
**Ветка:** `feature/gold-standard`
**Порядок:** подпункты отдельными коммитами/push через тестера → писателя кода → ревьюера.

## 1.1. Фундамент темы

- Тестер: guard-тест на наличие `Theme.BabyMonitor` в манифесте, `values-night/themes.xml`,
  отсутствие ALL CAPS в пользовательских строках кнопок, отсутствие технических форматов
  `{0}: {1}` в основных error-строках (по возможности — архитектурный тест).
- Писатель: `values/colors.xml`, `values-night/colors.xml`, `values/themes.xml`,
  `values-night/themes.xml`, `values/dimens.xml`, `values/styles.xml`,
  drawable `bg_card.xml`, `bg_button_primary.xml`, `bg_button_secondary.xml`,
  `bg_button_text.xml`, `bg_input.xml`, `level_meter.xml`; `AndroidManifest` → theme;
  `strings.xml` → sentence case для кнопок; `fitsSystemWindows` на корнях.
- Тестер (дополнение): guard-тесты `Текст_на_информационных_карточках_использует_контрастный_токен`
  (TextView внутри `bg_info_card` → `@color/on_primary_container`) и
  `Ripple_кнопок_использует_полупрозрачные_токены` (`ripple_on_primary`/`ripple_primary`
  в светлой и тёмной палитре, альфа не `FF`/`00`, drawable с ripple ссылаются на них).
- Ревьюер: контраст/токены/совместимость API 24–36, отсутствие новых пакетов.
- Проверка: Release build + все тесты. Коммит/push.

## 1.2. Индикатор уровня звука

- Тестер: тесты `AudioLevelDetector.LevelPercent` (тишина ~0, громкий звук высокий,
  спад после тишины, границы 0..100), тест `MediaSessionSnapshot.AudioLevelPercent`
  (default 0, сохраняется в снимке).
- Писатель: `LevelPercent` в `AudioLevelDetector` (EMA, без изменения attention-логики);
  `AudioLevelPercent` в `MediaSessionSnapshot`; обновление в `MonitoringMediaCoordinator`
  из parent media loop; UI: подпись + `ProgressBar` на Monitoring, скрыт для Child.
- Ревьюер: потокобезопасность, отсутствие Android-типов в Application, 1 Гц refresh.
- Проверка: Release build + все тесты. Коммит/push.

## 1.3. Редизайн экранов и навигации

- Тестер: guard-тесты/проверки, что нижние кнопки «Назад» удалены из layout-ов внутренних
  экранов, что `MonitoringActivity` не показывает сырые enum-имена, что строки обновлений
  не ALL CAPS.
- Писатель:
  - `activity_main.xml` — карточки ролей (кликабельные), кнопка обновлений secondary;
  - `activity_pairing.xml` — карточки QR/кода, моноширинный код, кнопки стилей;
  - `activity_monitoring.xml` — hero-статус, индикатор звука, карточки, убрать нижнюю «Назад»;
  - `activity_diagnostics.xml` — карточки, убрать нижнюю «Назад»;
  - `activity_update.xml` — иерархия, убрать нижнюю «Назад»;
  - Activities: убрать привязки удалённых кнопок; включить ActionBar home/up на внутренних
    экранах (Pairing/Monitoring/Diagnostics/Updates); исправить строку диагностики на Monitoring;
    стили кнопок/карточек.
- Ревьюер: проверить, что логика не изменилась, id не потеряны, TalkBack/touch targets,
  build/test.
- Проверка: Release build + все тесты; device checklist. Коммит/push.

## Риски

- Без AppCompat DayNight: тема переключается через `values-night`; проверить смену на лету/перезапуск.
- ActionBar home: не сломать существующие `Finish()`/отмену сопряжения.
- Не менять поведение pairing/monitoring/update при переработке layout.
