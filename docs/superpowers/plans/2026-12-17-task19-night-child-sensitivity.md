# Task 19 — план реализации

**Дизайн:** `docs/superpowers/specs/2026-12-17-task19-night-child-sensitivity-design.md`.

1. **RED (Application).** Заменить `Child_держит_AudioLevelPercent_ноль_во_время_media_flow` на
   `Child_локальный_уровень_растёт_на_громких_кадрах_и_сбрасывается_Stop`: Child-сессия, в fake
   capture подаются кадры PCM с громким заполнением (`0x7F` → сэмпл 32639, почти 0 dBFS), после
   продвижения fake-времени ждём `Snapshot.AudioLevelPercent > 0`, затем `StopAsync` → 0.
2. **RED (Architecture).** Guard-тест в `ScreenRedesignTests`: id/строки секции чувствительности и
   чекбокса ночного режима существуют, у `SeekBar` есть `contentDescription`, строки объявлены в
   `strings.xml`, в `MonitoringActivity.cs` есть `DimScreenKey`, `ApplyScreenDim`, `sound_check_shown`,
   запись через store.
3. Прогон точечных тестов: RED (нет id/строк; Child-уровень 0).
4. **GREEN.** Child loop: `AudioLevelDetector` + `UpdateAudioLevelPercent`; `AudioDetectionSettingsStore`;
   `MediaSessionFactory`/`BabyMonitorApplication`; UI/разметка/строки.
5. Прогон тестов, full build Release, full test `--no-build` Release, `git diff --check`.
6. Device-чеклист (пункт Task 19), отчёт, коммит `feat(family): ночной режим, локальный индикатор
   Child, чувствительность, ИИ-тумблер и проверка звука`.
