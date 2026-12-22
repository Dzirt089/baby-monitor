# План «Тихая ночь» и обучение

Спека: `docs/superpowers/specs/2026-12-22-calm-night-tutorial-design.md`.

1. **RED-тесты (архитектура/ресурсы)**: зафиксировать новые требования — на главном нет постоянных
   onboarding/role_note/hints/media_note, есть `main_help_button` и `main_tutorial_button`,
   есть `TutorialActivity`/`activity_tutorial.xml` (edge-to-edge, exported=false, ActionBar Up),
   в `babymonitor_ui` ключ `tutorial_seen`, оба входа открывают обучение; тесты палитры/стилей
   обновить под Calm Night.
2. **Calm Night foundation**: colors light/night, dimens, styles (крупная типографика, радиусы),
   drawables (bg_card/bg_info_card/bg_role_*/buttons/input/level_meter, иконки ролей и помощи,
   кольцо уровня), шрифт Manrope (font + values-v26/styles.xml), темы status/navigation bar.
3. **Главный экран и Tutorial**: переписать `activity_main.xml` и `MainActivity.cs` (help `?`,
   кнопка «Обучение», флаг `tutorial_seen`, автопроверка обновлений после обучения), добавить
   `TutorialActivity.cs`, `activity_tutorial.xml`, `TutorialSettingsStore`, строки.
4. **Сопряжение и мониторинг**: stepper и крупные карточки в `activity_pairing.xml` +
   актуализация шага в `PairingActivity.cs`; hero-статус, крупная кнопка «Понял», шкала/кольцо
   уровня в `activity_monitoring.xml` и `MonitoringActivity.cs` (без ломки логики).
5. **Диагностика/обновления/доверенные устройства**: карточная вёрстка и подписи в
   `activity_diagnostics.xml`, `activity_update.xml`, глобальные стили/цвета.
6. **Строки и guard-тесты**: обновить `ScreenRedesignTests`, `ThemeResourcesTests`,
   `AndroidManifestTests` (новый Activity), проверить отсутствие дублей/all-caps/русских литералов.
7. **Верификация**: build Release, полный `dotnet test`, format-check на копии без `global.json`,
   vuln scan, `git diff --check`; при успехе обновить CHANGELOG/README/roadmap/TASK и отчитаться.
   Коммит/пуш не выполнять без отдельной просьбы владельца (в текущем запросе её нет).
