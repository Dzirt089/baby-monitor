# План: устойчивость сессии к телефонному звонку

**Спека:** `docs/superpowers/specs/2026-12-14-call-resilience-and-audio-ducking-design.md` §1.1, §2.1
**Ветка:** `fix/call-ducking`
**Цель:** локальная недоступность микрофона/динамика не рвёт media-сессию; после звонка
звук возвращается сам.

## Шаги

1. **Тест: Parent переживает потерю playback при старте.**
   - Файлы: `tests/BabyMonitor.Application.Tests/Media/MediaTestFakes.cs`,
     `tests/BabyMonitor.Application.Tests/Media/MonitoringMediaCoordinatorTests.cs`.
   - Fake playback получает очередь ошибок старта; тест: первый `StartAsync` →
     `PlaybackUnavailable`, затем успех.
   - Критерий: сессия не `Failed`, не запускается reconnect, после восстановления
     `MediaFlowing`; `Playback.StartCalls >= 2`.

2. **Код: parent setup не падает терминально на `PlaybackUnavailable`.**
   - Файл: `src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs`.
   - `RunParentAttemptAsync`: при `PlaybackUnavailable`/`AdapterFailed` продолжить
     в media loop с `playback = null`; `BufferUnavailable`/`InvalidState` — как раньше.
   - Критерий: шаг 1 зелёный.

3. **Тест и код: parent media loop пересоздаёт playback.**
   - Файл: `MonitoringMediaCoordinator.cs`.
   - При ошибке `WriteAsync` (`PlaybackUnavailable`/`AdapterFailed`) освободить
     текущую сессию, опубликовать `Degraded`, продолжить принимать кадры
     (`MarkMediaFrame`, `ReportPeerAlive`), пробовать `_playback.StartAsync` не чаще
     `AudioRecoveryRetryPeriod` (500 мс).
   - После успешной записи — `PublishMediaFlowing`.
   - Критерий: тест «mid-session write failure → recover без reconnect» зелёный.

4. **Тест: Child переживает `CaptureUnavailable` при старте и в media loop.**
   - Fake capture получает очередь ошибок старта; тест на старт и на mid-session
     `IOException`.
   - Критерий: transport не закрывается, reconnect не запускается, `Capture.StartCalls >= 2`,
     после восстановления `MediaFlowing`.

5. **Код: child setup и media loop пересоздают capture, шлют тишину.**
   - Файл: `MonitoringMediaCoordinator.cs`.
   - Пока capture недоступен: каждые 20 мс Encode/ SendAudio нулевого PCM-кадра,
     `RecordSentFrame`/`MarkMediaFrame`; `Degraded` один раз; retry `_capture.StartAsync`
     не чаще 500 мс; `CapturePermissionDenied`/`BufferUnavailable` — терминально.
   - Критерий: шаг 4 зелёный.

6. **Android: focus loss не является fault.**
   - Файл: `src/BabyMonitor.Platform.Android/Audio/AndroidAudioPlaybackSession.cs`.
   - `OnAudioFocusLost` только pause/flush и `_focusLost=1`; `ThrowIfUnavailable` не
     учитывает focus; `TryStart` при отказе focus стартует suspended; периодический
     retry focus; `OnAudioFocusGained` возобновляет.
   - Критерий: сборка Platform.Android; существующие тесты координатора не меняются.

7. **Проверка и фиксация.**
   - `dotnet build --no-restore` (через SDK 11, см. отчёт окружения).
   - `dotnet test --no-build`.
   - `git add` только файлы задачи, commit, push ветки.
   - Критерий: вывод команд приложен; push успешен.

## Риски

- Пересоздание capture/playback может конфликтовать с текущим `finally`-освобождением:
  освобождение должно быть идемпотентным и относиться к последней сессии.
- Тишина во время недоступности микрофона маскирует отсутствие звука: состояние
  `Degraded` публикуется, чтобы UI не показывал «звук идёт».
- Реальный звонок проверяется только на устройствах; unit-тесты моделируют отказ
  адаптера, а не Android audio focus.
