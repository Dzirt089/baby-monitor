# План: детектор громкости и ducking плееров

**Спека:** `docs/superpowers/specs/2026-12-14-call-resilience-and-audio-ducking-design.md` §1.2, §2.2
**Ветка:** `fix/call-ducking`
**Цель:** тихий шум ребёнка не влияет на музыку; громкий плач/крик приглушает чужой плеер,
радионяня остаётся слышимой поверх него; после громкого звука плеер возвращается к норме.

## Шаги

1. **Тесты детектора уровня.**
   - Файл: `tests/BabyMonitor.Application.Tests/Media/AudioLevelDetectorTests.cs`.
   - Сценарии: тишина/тихий шум → false; 3 громких кадра подряд → true; одиночный щелчок →
     false; удержание после громкого → true до истечения hold; гистерезис между порогами.
   - Критерий: тесты падают, пока детектора нет.

2. **Код детектора.**
   - Файл: `src/BabyMonitor.Application/Media/AudioLevelDetector.cs`.
   - `AudioLevelOptions` (threshold dBFS, attack/hold в кадрах), `Process(ReadOnlySpan<byte>)`
     → `bool IsAttentionActive`.
   - Только BCL, без Android, без аллокаций на кадр.
   - Критерий: шаг 1 зелёный.

3. **Порт playback: `SetAttention(bool)`.**
   - Файлы: `src/BabyMonitor.Application/Abstractions/Audio/IAudioPlaybackSession.cs`,
     `tests/.../Media/MediaTestFakes.cs`.
   - Fake фиксирует вызовы; тесты координатора могут проверить переходы.
   - Критерий: сборка Application и тестов.

4. **Тест координатора: громкий звук включает attention, тихий — нет.**
   - Файл: `tests/.../Media/MonitoringMediaCoordinatorTests.cs`.
   - Parent в MediaFlowing; fake codec отдаёт громкий PCM → после 3 кадров `SetAttention(true)`;
     затем тихий PCM на hold-период → `SetAttention(false)`.
   - Критерий: тест падает до правки координатора.

5. **Код координатора: анализ PCM и SetAttention.**
   - Файл: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs`.
   - В parent media loop после `Decode` вызывать `AudioLevelDetector.Process`;
     при смене состояния — `playback.SetAttention(...)`.
   - Критерий: шаг 4 зелёный; существующие тесты не ломаются.

6. **Android: ducking вместо постоянного focus.**
   - Файл: `src/BabyMonitor.Platform.Android/Audio/AndroidAudioPlaybackSession.cs`.
   - Не держать `AUDIOFOCUS_GAIN` постоянно; при `SetAttention(true)` запрашивать
     `AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK` (API 26+) / legacy-эквивалент; при `false` —
     освобождать. Проверять `AudioManager.Mode` (Ringtone/InCall/InCommunication) и не
     конкурировать со звонком; на звонке ставить вывод на паузу.
   - Критерий: сборка Platform.Android, architecture tests зелёные.

7. **Проверка и фиксация.**
   - `dotnet build` и `dotnet test` (SDK 11, см. отчёт окружения).
   - Commit, push ветки.
   - Критерий: вывод команд приложен; push успешен.

## Риски

- Порог −30 dBFS может не подойти конкретному микрофону/устройству; это измеряемая настройка,
  калибровка — на реальных устройствах.
- Ducking зависит от того, соблюдает ли чужой плеер audio focus; некомплаентные плееры не
  приглушаются (ограничение Android, не баг приложения).
- Проверка на реальном Android обязательна: unit-тесты моделируют PCM и вызовы порта.
