# 2026-12-15 — Phase 1: Material 3-стиль, светлая/тёмная тема, редизайн и индикатор звука

**Статус:** выполнено (Phase 1 реализована и запушена; ожидаемые числа тестов в плане — исторические вехи, актуальный gate — 795/795, см. CHANGELOG/TASK).
Исходно: принято к реализации (решение владельца: платформенные виджеты, без
`Xamarin.Google.Android.Material`).

## Цель

Дать приложению цельный визуальный язык и понятные экраны: светлая и тёмная темы, цвета ролей,
карточки и кнопки в духе Material 3 на платформенных виджетах Android, осмысленная навигация без
дублирующих кнопок «Назад», живой индикатор уровня звука ребёнка на Parent.

## Решения

### 1. Тема и токены

- `values/themes.xml` — светлая тема `Theme.BabyMonitor` на `android:Theme.Material.Light`;
  `values-night/themes.xml` — тёмная на `android:Theme.Material`.
- Цветовые роли в `values/colors.xml` и `values-night/colors.xml`: `primary`, `on_primary`,
  `primary_container`, `on_primary_container`, `surface`, `surface_variant`, `on_surface`,
  `on_surface_variant`, `outline`, `error`, `success`; роли Child/Parent — акцентные контейнеры.
- Типографика: стили `TextAppearance.BabyMonitor.*` (headline/title/body/label/caption) на
  системном Roboto (`sans-serif`, `sans-serif-medium`), размеры в `sp`.
- Формы: карточки 16dp, кнопки pill/12dp, поля ввода 12dp; drawable-селекторы с ripple.
- ActionBar платформенный, стилизованный под surface/on_surface; на внутренних экранах —
  up-навигация (ActionBar home), нижние кнопки «Назад» убираются.
- `android:fitsSystemWindows="true"` на корнях экранов для корректных отступов system bars
  (включая edge-to-edge на Android 15+).

### 2. Компоненты

- `Widget.BabyMonitor.Button.Primary` — filled, primary/on_primary, minHeight 56dp.
- `Widget.BabyMonitor.Button.Secondary` — tonal/outlined, surface/primary, minHeight 56dp.
- `Widget.BabyMonitor.Button.Text` — текстовая кнопка без фона.
- Карточки: `@drawable/bg_card` (surface_variant, 16dp radius, 1dp stroke outline).
- Информационная карточка: `@drawable/bg_info_card` (primary_container).
- Поле ввода: `@drawable/bg_input` + padding.
- Индикатор уровня: `@drawable/level_meter` (track + progress) в `ProgressBar`.

### 3. Экраны

- **Home**: заголовок, карточка «Как это работает», две крупные кликабельные карточки ролей
  (Child/Parent) с заголовком и пояснением, вторичная кнопка «Обновления», сноска.
- **Pairing**: карточки QR/ответа/кода подтверждения, код подтверждения моноширинный,
  основные действия — primary, отмена — text/secondary; убрать визуальный шум.
- **Monitoring**: крупный статус, индикатор уровня звука (Parent), понятная строка роли/состояния
  без сырых enum-имён, ошибка + кнопка настроек, Start/Stop, диагностика, карточка батареи.
- **Diagnostics**: карточки секций, моноширинные технические значения при необходимости,
  «Скопировать диагностику» и «Обновить», без нижней «Назад».
- **Updates**: одна иерархия заголовков, кнопки в sentence case, без ALL CAPS.

### 4. Индикатор уровня звука

- `AudioLevelDetector` получает `LevelPercent` (0..100): нормализация dBFS от −60..0 с EMA
  (быстрая атака, медленный спад); `Process` по-прежнему возвращает attention.
- `MediaSessionSnapshot` получает `AudioLevelPercent` (по умолчанию 0); координатор обновляет
  его на каждом декодированном кадре Parent и публикует в live-refresh (~1 раз/с).
- На экране Monitoring — `ProgressBar` + подпись «Уровень звука»; для Child скрыт.
- Для тишины/тихого шума — низкий уровень, для плача/крика — высокий.

## Границы

- Новых NuGet-пакетов нет; `Xamarin.Google.Android.Material` не подключается.
- Android-типы не протекают в Application/Domain.
- Не меняются media transport, pairing-криптография, роли, протокол, пороги attention.
- Не добавляются опасные permissions.
- Стор-метаданные — Phase 3.

## Критерии приёмки

- Манифест использует `Theme.BabyMonitor`; есть `values-night` с тёмной темой; цвета/стили
  не захардкожены в layout-ах там, где есть токен.
- Все 5 экранов используют общие стили кнопок/карточек; нижние кнопки «Назад» удалены,
  up-навигация работает.
- В основном UI нет ALL CAPS-подписей и сырых enum-имён.
- Parent показывает индикатор уровня звука; Child — нет; значение меняется от громкости PCM.
- `dotnet build -c Release` и все тесты зелёные; device-проверки перечислены, но не заявлены.

## Риски

- Тёмная тема без AppCompat: проверить контраст и системные бары на API 24–36.
- Edge-to-edge на Android 15+ требует проверки отступов.
- 1 Гц live-refresh индикатора может быть недостаточно плавным; при необходимости — отдельный
  UI-тик без роста нагрузки.
- Реальный вид шрифтов/кнопок на OEM проверяется только на устройстве.
