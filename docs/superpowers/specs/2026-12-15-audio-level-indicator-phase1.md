# Спецификация: подпункт 1.2 «Индикатор уровня звука», Phase 1

**Статус:** выполнено (подпункт 1.2 реализован; ожидаемые числа тестов в плане — исторические вехи, актуальный gate — 795/795, см. CHANGELOG/TASK).

## Цель

Показывать на экране мониторинга (роль Parent) сглаженный уровень громкости принимаемого звука (0..100 %)
на основе пика PCM16-кадра, не меняя логику attention-порогов.

## Изменения

1. `AudioLevelDetector.LevelPercent` — double-сглаживание dBFS → 0..100, EMA атака 0.35 / спад 0.06.
2. `MediaSessionSnapshot.audioLevelPercent = 0` — валидация 0..100, свойство `AudioLevelPercent`.
3. `MonitoringMediaCoordinator` — поле `_audioLevelPercent`, обновление в Parent media loop, сброс в Start/финализации.
4. UI Monitoring: `monitoring_audio_level_section` / `monitoring_audio_level` / `monitoring_audio_level_label`,
   string-ресурсы `monitoring_audio_level_label`, `monitoring_audio_level_value_format`.

## Ограничения

- Attention-логика и пороги не изменяются.
- Без новых NuGet/Android-типов в Application.
- Существующие тесты не ослабляются; новые тесты добавляются.

## UI-контракт

- У Parent секция индикатора видна и при остановленном мониторинге (показывает 0%), у Child скрыта.
- Подпись уровня обновляется без `accessibilityLiveRegion` (чтобы TalkBack не читал каждую секунду);
  текущее значение доступно как текст подписи при фокусе.
