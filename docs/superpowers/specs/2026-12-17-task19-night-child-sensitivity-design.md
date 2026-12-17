# Task 19 — дизайн: ночной режим, индикатор Child, чувствительность, ИИ-тумблер и проверка звука

**Спека:** `docs/superpowers/specs/2026-12-16-family-product-gold-audit.md` (D7, D8, D9, D13, D14).
**План:** `docs/superpowers/plans/2026-12-16-family-product-gold.md`, Task 19 (F23, F24, F34).
**Ветка:** `feature/gold-standard`, старт HEAD `601db4a`.

## Решения

1. **Локальный уровень Child (D8).** В `RunChildMediaLoopAsync` перед кодированием каждого кадра
   `pcmBuffer[offset..offset+pcmFrameBytes]` подаётся в `AudioLevelDetector` (только `LevelPercent`,
   attention не используется), затем вызывается существующий `UpdateAudioLevelPercent(level,
   mediaCts.Token)` с тем же throttle 100 мс. Детектор создаётся на попытку один раз, настройки
   по умолчанию (Child не имеет UI чувствительности). Сброс при Stop/Dispose/новом Start уже
   реализован в `FinalizeRunCore`/`StartAsync`. Уровень не покидает устройство (никаких изменений
   протокола/отправки).
2. **Хранилище настроек Parent (`AudioDetectionSettingsStore`, App/Composition).** Реализует
   `IAudioDetectionSettings` и `ICryDetectionSettings` поверх `SharedPreferences` `babymonitor_ui`:
   `audio_sensitivity` (int, по умолчанию `Normal` = 2), `audio_auto_calibrate` (bool, по умолчанию
   `true`), `cry_ai_enabled` (bool, по умолчанию `true`). Невалидное значение пресета из prefs
   трактуется как `Normal`. `_current` (`AudioLevelOptions`) создаётся в конструкторе через
   `AudioSensitivityPresets.CreateOptions` и заменяется новой ссылкой только при фактическом
   изменении значения (координатор сравнивает ссылку на каждом кадре Parent).
   `SetCryAiEnabled` пишет pref сразу, но не меняет ссылку `Current`.
3. **Фабрика и Application.** `BabyMonitorApplication` создаёт store в `OnCreate`, отдаёт его
   (внутренне) экрану Monitoring и передаёт в `MediaSessionFactory`. `MediaSessionFactory` принимает
   `IAudioDetectionSettings` + `ICryDetectionSettings` (совместимо с прежним конструктором с одним
   опциональным параметром) и передаёт их в `MonitoringMediaCoordinator`. Экран Monitoring получает
   тот же store из `Application`, чтобы UI и media-сессия видели одни настройки.
4. **UI Monitoring.** Секция уровня `monitoring_audio_level_section` показывается для обеих ролей.
   Рядом с KeepScreenOn добавлен чекбокс `monitoring_dim_screen` («Ночью приглушать экран», pref
   `dim_screen`): при включении `Window.Attributes.ScreenBrightness = 0.15f`, в `OnPause`/`OnDestroy`
   яркость восстанавливается (`BrightnessDefault`). Parent-секция `monitoring_sensitivity_section`
   (`gone` по умолчанию, видна только Parent): заголовок, `SeekBar monitoring_sensitivity` 0..4 с
   `contentDescription`, `TextView monitoring_sensitivity_value` (подпись пресета, live region
   polite), пояснение, `CheckBox monitoring_auto_calibrate`, `CheckBox monitoring_cry_ai`.
   Изменения сразу пишутся в store.
5. **Диалог «Проверьте звук» (D9).** После первого перехода экрана в `MediaFlowing` (по `media.State`)
   при `sound_check_shown=false` показывается одноразовый `AlertDialog` с одной кнопкой «Понятно»;
   флаг пишется в `babymonitor_ui`. Текст объясняет, как подстроить чувствительность/автонастройку.
6. **Строки** — в `strings.xml`: `monitoring_dim_screen`, `monitoring_sensitivity_title`,
   `monitoring_sensitivity_value_format`, `monitoring_sensitivity_very_low/low/normal/high/very_high`,
   `monitoring_auto_calibrate`, `monitoring_cry_ai`, `monitoring_sensitivity_note`,
   `monitoring_sound_check_title/message/ok`, `cd_monitoring_sensitivity`.

## Проверки (TDD)

- Application: `Child_локальный_уровень_растёт_на_громких_кадрах_и_сбрасывается_Stop` в
  `MonitoringMediaCoordinatorTests` (заменяет `Child_держит_AudioLevelPercent_ноль_во_время_media_flow`
  по D8); Parent-тесты уровня не меняются.
- Architecture: guard в `ScreenRedesignTests` — id/строки секции чувствительности и чекбокса
  ночного режима существуют, у `SeekBar` есть `contentDescription`, строки объявлены в `strings.xml`,
  в `MonitoringActivity` есть `DimScreenKey`, `ApplyScreenDim`, `sound_check_shown`, вызовы store.
- Device-чеклист (`docs/operations/device-test-checklist-v0.3.0.md`) — пункт Task 19 (без отметки).
