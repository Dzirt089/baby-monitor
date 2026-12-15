# Задача с нуля: Phase 1 — Material 3-стиль, темы, редизайн, индикатор звука

**Сценарий:** 02 — задача с нуля

---

## Ядро v1

**Цель:** дать приложению цельный визуальный язык и понятные экраны на платформенных виджетах: светлая/тёмная тема, карточки и кнопки в духе Material 3 без `Xamarin.Google.Android.Material`, редизайн пяти экранов, живой индикатор уровня звука ребёнка на Parent.

**Что нельзя:**
- не менять: media transport, pairing-криптографию, роли Child/Parent, формат протокола, пороги attention;
- не использовать: `Xamarin.Google.Android.Material` и новые NuGet-пакеты, опасные permissions, запись/логирование аудио, PII;
- не расширять: стор-метаданные, видео, облако, ML, многопользовательские сессии.

**Прогресс:**
- 2026-12-15 — Phase 0 завершён и запушен (699/699, ветка feature/gold-standard).
- 2026-12-15 — созданы спека и план Phase 1.
- 2026-12-15 — подпункт 1.1 «Фундамент темы» готов и запушен: платформенные светлая/тёмная темы, токены, стили кнопок и drawable, 709/709 зелёные.
- 2026-12-15 — подпункт 1.2 «Индикатор уровня звука» готов и запушен: `AudioLevelDetector.LevelPercent` (EMA −60..0 dBFS), `MediaSessionSnapshot.AudioLevelPercent`, обновление в Parent media loop под `_sync`, секция на Monitoring только для Parent, 720/720 зелёные.
- 2026-12-15 — подпункт 1.3 «Редизайн экранов и навигации» готов и запушен: общие стили кнопок/карточек/поля ввода, disabled-состояния, ActionBar up на 4 внутренних экранах, удалены нижние «Назад» у Monitoring/Diagnostics/Updates, русские подписи состояний, кликабельные карточки ролей, моноширинный код, 730/730 зелёные.

**Открытые вопросы:** вид тёмной темы и отступы edge-to-edge на Android 15+ проверяются на устройстве; плавность индикатора при 1 Гц live-refresh.

---

## Вопросы и ответы

| # | Вопрос | Ответ |
|---|---|---|
| 1 | Какая UI-библиотека? | Только платформенные виджеты Android, без Xamarin.Google.Android.Material — владелец, 2026-12-15. |
| 2 | Что входит в Phase 1? | Material 3-стиль, светлая/тёмная тема, редизайн экранов, индикатор уровня звука — владелец, 2026-12-15. |

## Эталон

`MainActivity.cs`, `PairingActivity.cs`, `MonitoringActivity.cs`, `DiagnosticsActivity.cs`, `UpdateActivity.cs`, `activity_*.xml`, `strings.xml`, `AuditResult`/`MediaSessionSnapshot`.

## Что можно параллелить

| Единица работы | Файлы | Зависит от |
|---|---|---|
| 1.1 Тема и токены | values/*, drawable/*, manifest, strings | — |
| 1.2 Индикатор звука | AudioLevelDetector.cs, MediaSessionSnapshot.cs, координатор, MonitoringActivity | 1.1 |
| 1.3 Редизайн экранов | activity_*.xml, Activities | 1.1, 1.2 |

## Спека

`docs/superpowers/specs/2026-12-15-phase1-material3-theme-redesign-design.md`.

**Одобрение спеки:** 2026-12-15, владелец («Продолжай Phase 1: Material 3, светлая/тёмная тема, редизайн экранов и индикатор уровня звука. Используй платформенные виджеты, без Xamarin.Google.Android.Material»).

## План

`docs/superpowers/plans/2026-12-15-phase1-material3-theme-redesign.md`.

**Одобрение плана:** 2026-12-15, владелец сказал «Продолжай Phase 1» — приступаю.

## Критерии готовности

- [x] Манифест использует `Theme.BabyMonitor`; есть `values-night`; цвета/стили токенами.
- [x] Все 5 экранов используют общие стили; нижние «Назад» удалены, up-навигация работает.
- [x] В UI нет ALL CAPS и сырых enum-имён.
- [x] Parent показывает индикатор уровня звука; Child — нет; значение следует за громкостью.
- [x] `dotnet build -c Release` и все тесты зелёные; device-проверки перечислены.
- [x] План, спека, тесты и изменения закоммичены и запушены после каждого подпункта.

## Итог

- **Сделано:** Phase 1 завершён: платформенная тема `Theme.BabyMonitor` со светлой/тёмной палитрой и токенами, общие стили кнопок (Primary/Secondary/Text с disabled-состояниями), карточек, поля ввода и level meter; редизайн Main/Pairing/Monitoring/Diagnostics/Updates; ActionBar up и удаление нижних «Назад»; русские подписи состояний media без сырых enum; индикатор уровня звука Parent (EMA, −60..0 dBFS) на Monitoring; guard-тесты темы и редизайна.
- **Чем проверено:** `dotnet build BabyMonitor.slnx -c Release` — 0 предупреждений/0 ошибок; `dotnet test --no-build -c Release` — 730/730 (Domain 48, Architecture 83, Application 367, Infrastructure 232), в т.ч. ThemeResourcesTests 10/10 и ScreenRedesignTests 10/10; ревью каждого подпункта — MERGE; коммиты 83ab0a9 (1.1), b8c169c (1.2), финальный коммит 1.3 в feature/gold-standard.
- **Проверить руками сверх критериев:** светлая/тёмная тема, Android 15 edge-to-edge, TalkBack, индикатор звука на реальном плаче/шуме, OEM-шрифты.
- **Решение:** `DECISIONS.md`
