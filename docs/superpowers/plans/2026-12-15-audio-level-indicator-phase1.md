# План: подпункт 1.2 «Индикатор уровня звука», Phase 1

**Статус:** выполнено (подпункт 1.2 реализован; ожидаемые 720 тестов — историческая веха, актуальный gate — 795/795, см. CHANGELOG/TASK).

1. `AudioLevelDetector`: `LevelPercent`, нормализация dBFS [-60..0] → [0..100], EMA attack 0.35 / release 0.06, clamp, Math.Round.
2. `MediaSessionSnapshot`: опциональный параметр `int audioLevelPercent = 0`, валидация 0..100, свойство.
3. `MonitoringMediaCoordinator`: поле `_audioLevelPercent` под `_sync`; запись через `UpdateAudioLevelPercent` (проверка `_disposed`/`_stopRequested`/отмены/терминального снимка, clamp 0..100), обновление после `levelDetector.Process` в Parent loop, передача в снимок, сброс в Start и финализации.
4. UI: strings, layout секция с ProgressBar (`@drawable/level_meter`, `@dimen/level_meter_height`, `minHeight=0dp`, `padding=0dp`, `maxHeight`), MonitoringActivity Render для Parent/Child.
5. Build + test из sdk11 workdir: ожидаются 0 warnings/0 errors, 720 тестов.

## Ограничения

- Существующие тесты не ослабляются; новые тесты добавляются.
- У Parent секция видна и при остановленном мониторинге (показывает 0%), у Child скрыта.
- Подпись обновляется без live-region (TalkBack не читает каждую секунду); значение доступно при фокусе.
