using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Connectivity;
using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Presentation-agnostic координатор media-сеанса наблюдения (005 phase 2d): связывает
/// discovery/advertising, signaling/media-порты и audio-порты в один управляемый сеанс,
/// выполняет ограниченное переподключение по <see cref="ReconnectPolicy"/> и публикует
/// immutable <see cref="MediaSessionSnapshot"/>.
/// </summary>
/// <remarks>
/// <para>
/// Роли строго асимметричны. Child: signaling listener → NSD advertisement → приём доверенного
/// peer → захват микрофона → Opus encode → отправка кадров в transport. Parent: discovery →
/// подключение к найденному Child → воспроизведение → приём кадров → Opus decode → запись в
/// playback. Child не создаёт playback, Parent не создаёт capture.
/// </para>
/// <para>
/// Доверие к peer и pinning настраиваются composition root-ом внутри adapters; координатор
/// принимает endpoint только из discovery и не подменяет identity. Полный fingerprint peer
/// в снимки не попадает: только первые 8 hex-символов, если composition root передал его
/// исключительно для отображения.
/// </para>
/// <para>
/// Application не логирует, не видит Android/SIPSorcery/JSON и не хранит аудиоданные дольше
/// одного кадра. Все циклы привязаны к cancellation token; run task принадлежит координатору и
/// ожидается в StopAsync/DisposeAsync.
/// </para>
/// <para>
/// Control и media health проверяются независимо (FR-001/FR-002 007). Heartbeat приходит из
/// <see cref="IRealtimeTransportSession.HeartbeatReceived"/> (pong) и обновляет
/// <see cref="SessionHealthMonitor"/>; отсутствие первого heartbeat или потеря контрольного канала
/// ведут к typed <see cref="RealtimeTransportErrorCodes.HeartbeatMissed"/> и Degraded/Reconnecting.
/// Media health оценивается watchdog-таймером TimeProvider (stall media flow → Degraded/Reconnecting).
/// ParentLossAlarm для Parent поднимается локально по TimeProvider (независимо от ответа Child);
/// её состояние публикуется в <see cref="MediaSessionSnapshot.ParentAlarmActive"/> без смены State.
/// </para>
/// <para>
/// Владение ресурсами: координатор освобождает сессии, которые сам создал (listener, advertiser,
/// discovery, transport, capture, playback), но не освобождает инжектированные порты-фабрики и
/// <see cref="IConnectivityMonitor"/> — их владелец composition root (foreground service).
/// </para>
/// </remarks>
public sealed class MonitoringMediaCoordinator : IDisposable, IAsyncDisposable
{
    private const int ShortFingerprintLength = 8;
    private const int Sha256HexLength = 64;

    private const int MaxPeerAcceptAttempts = 5;
    private const int MaxPeerConnectCandidates = 5;

    private static readonly TimeSpan MediaWatchdogPeriod = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// D2: на reconnect-попытке первый аудиокадр ждётся дольше первичного MediaTimeout (2 с):
    /// медленный старт Child или пересоздание playback не должны срывать попытку за 2 с.
    /// </summary>
    private static readonly TimeSpan ReconnectFirstFrameTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan AlarmWatchdogPeriod = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LiveSnapshotRefreshPeriod = TimeSpan.FromSeconds(1);
    private const int AudioLevelPublishIntervalMilliseconds = 100;
    private static readonly TimeSpan PeerRetryPause = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan PeerCandidateWaitTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>Верхняя граница ожидания публикации Starting в Stop (защита от блокирующего подписчика).</summary>
    private static readonly TimeSpan StartupPublicationTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Сколько reconnect-loop ждёт восстановления LAN, не расходуя MaxAttempts/backoff (T053):
    /// короткий Wi-Fi flap (10–30 s) не должен приводить к terminal Failed.
    /// </summary>
    private static readonly TimeSpan NetworkWaitTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Период поллинга LAN-состояния во время ожидания восстановления сети.</summary>
    private static readonly TimeSpan NetworkWaitPollPeriod = TimeSpan.FromMilliseconds(250);

    /// <summary>Лимит последовательных network-loss setup-отказов без расхода MaxAttempts.</summary>
    private const int MaxNetworkLossRetries = 5;

    private readonly object _sync = new();

    /// <summary>
    /// Сериализует публикацию Stopping (StopAsync) и терминального снимка (FinalizeRunAsync),
    /// чтобы порядок Starting→Stopping→Stopped не нарушался при конкурентном Stop (T048).
    /// Семафор намеренно не освобождается в Dispose: вызовы после Dispose не должны бросать.
    /// </summary>
    private readonly SemaphoreSlim _terminalPublicationGate = new(1, 1);

    private readonly DeviceRole _role;
    private readonly IPeerDiscovery _discovery;
    private readonly IPeerAdvertiser _advertiser;
    private readonly IRealtimeTransport _transport;
    private readonly IRealtimeTransportListener _listener;
    private readonly IAudioCapture _capture;
    private readonly IAudioPlayback _playback;
    private readonly IAudioCodec _codec;
    private readonly IConnectivityMonitor _connectivity;
    private readonly ReconnectPolicy _reconnectPolicy;
    private readonly TimeSpan _reconnectAttemptTimeout;
    private readonly TimeProvider _timeProvider;
    private readonly SessionHealthMonitor _healthMonitor;
    private readonly ParentLossAlarm _parentLossAlarm;
    private readonly string? _peerFingerprintShort;
    private readonly Action<Exception>? _cleanupFailureObserver;
    private readonly IAudioDetectionSettings? _detectionSettings;
    private readonly ICryClassifier? _cryClassifier;
    private readonly ICryDetectionSettings? _crySettings;

    private MediaSessionSnapshot? _snapshot;
    private MonitoringSession? _session;
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _attemptCts;
    private Task? _runTask;
    private TaskCompletionSource<Result<MediaSessionSnapshot>>? _startTcs;
    private TaskCompletionSource? _startingPublicationGate;
    private bool _stopRequested;
    private bool _disposed;
    private RealtimeTransportState? _transportState;
    private bool _captureActive;
    private bool _playbackActive;
    private bool _mediaAlarmActive;
    private long _attemptGeneration;
    private long _sentFrames;
    private long _receivedFrames;
    private long _droppedFrames;
    private long _recoveredFrames;
    private int _reconnectAttempts;
    private long _lastMediaFrameAtUnixMilliseconds = -1;
    private DateTimeOffset _telemetryStartedAt;
    private int _audioLevelPercent;
    private long _lastAudioLevelPublishAtUnixMilliseconds = -1;
    private bool _connectedThisRun;
    private int _cryClassifierDisposed;

    /// <summary>Создаёт координатор media-сеанса для одной роли.</summary>
    /// <param name="role">Роль локального устройства: Child или Parent.</param>
    /// <param name="discovery">Порт поиска Child (используется только ролью Parent).</param>
    /// <param name="advertiser">Порт публикации Child (используется только ролью Child).</param>
    /// <param name="transport">Порт transport-соединения; identity peer настраивается composition root-ом.</param>
    /// <param name="listener">Порт ожидания доверенного peer; identity peer настраивается composition root-ом.</param>
    /// <param name="capture">Порт захвата микрофона (только Child).</param>
    /// <param name="playback">Порт воспроизведения (только Parent).</param>
    /// <param name="codec">Кодек Opus: encode для Child, decode для Parent.</param>
    /// <param name="connectivity">Порт network callbacks: смена сети перезапускает устаревшие операции.</param>
    /// <param name="reconnectPolicy">Единая политика backoff для автоматического переподключения.</param>
    /// <param name="timeProvider">Инжектированное время (fake в тестах).</param>
    /// <param name="peerFingerprintSha256">
    /// Полный SHA-256 fingerprint доверенного peer из composition root-а. Используется только для
    /// отображения (в снимок попадают первые 8 hex-символов) и не влияет на pinning/identity:
    /// решение о доверии принимает adapter. null — fingerprint неизвестен.
    /// </param>
    /// <param name="heartbeatTimeout">
    /// Порог потери control heartbeat для <see cref="SessionHealthMonitor"/> (heartbeat watchdog).
    /// null — default монитора (10 s). Composition root передаёт значение transport options
    /// (например, 15 s), чтобы coordinator и transport использовали единый порог; иначе watchdog
    /// мог бы сработать раньше/позже транспортного heartbeat-контроля.
    /// </param>
    /// <param name="parentAlarmThreshold">
    /// Порог локальной тревоги Parent по отсутствию heartbeat/media. null — default
    /// <see cref="ParentLossAlarm"/> (15 s).
    /// </param>
    /// <param name="reconnectAttemptTimeout">
    /// Таймаут setup-фазы попыток переподключения (retryIndex &gt; 0): discovery/accept/connect.
    /// null — 20 s. По истечении попытка завершается typed
    /// <see cref="RealtimeTransportErrorCodes.SignalingTimeout"/>, чтобы MaxAttempts исчерпывался и
    /// сеанс уходил в terminal Failed. Первичная попытка (retryIndex = 0) этим таймаутом не
    /// ограничивается: пользователь может искать Child долго.
    /// </param>
    /// <param name="cleanupFailureObserver">
    /// Необязательный наблюдатель ошибок best-effort очистки адаптеров (Stop/Dispose/Close).
    /// Вызывается с исключением без изменения исхода остановки; composition root передаёт
    /// безопасный лог типа исключения. null — ошибки очистки не наблюдаются.
    /// </param>
    /// <param name="detectionSettings">
    /// Необязательный источник настроек детектора громкости Parent (D13: пресет чувствительности
    /// и авто-калибровка). На каждом кадре Parent координатор сравнивает ссылку
    /// <see cref="IAudioDetectionSettings.Current"/> и при смене применяет настройки к детектору на
    /// лету (<see cref="AudioLevelDetector.UpdateOptions"/>). null — настройки по умолчанию.
    /// </param>
    /// <param name="cryClassifier">
    /// Необязательный локальный нейроклассификатор плача Parent (D14). Если задан, координатор на
    /// каждой попытке Parent создаёт <see cref="CryDetector"/>, подаёт ему PCM после декодирования
    /// и при готовом/доступном ИИ комбинирует DSP-attention с подтверждением плача; при ошибке
    /// загрузки/инференса автоматически остаётся DSP-fallback. null — поведение прежнее (DSP-only).
    /// Владение: координатор освобождает классификатор в <see cref="DisposeAsync"/>.
    /// </param>
    /// <param name="crySettings">
    /// Необязательный источник тумблера «Распознавать плач (ИИ)» (D14). null — ИИ считается
    /// включённым, если передан <paramref name="cryClassifier"/>.
    /// </param>
    /// <exception cref="ArgumentException">Роль Unknown/неизвестна или fingerprint некорректен.</exception>
    /// <exception cref="ArgumentNullException">Любой обязательный порт/политика/время равны null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Пороги heartbeat/alarm не положительны.</exception>
    public MonitoringMediaCoordinator(
        DeviceRole role,
        IPeerDiscovery discovery,
        IPeerAdvertiser advertiser,
        IRealtimeTransport transport,
        IRealtimeTransportListener listener,
        IAudioCapture capture,
        IAudioPlayback playback,
        IAudioCodec codec,
        IConnectivityMonitor connectivity,
        ReconnectPolicy reconnectPolicy,
        TimeProvider timeProvider,
        string? peerFingerprintSha256 = null,
        TimeSpan? heartbeatTimeout = null,
        TimeSpan? parentAlarmThreshold = null,
        TimeSpan? reconnectAttemptTimeout = null,
        Action<Exception>? cleanupFailureObserver = null,
        IAudioDetectionSettings? detectionSettings = null,
        ICryClassifier? cryClassifier = null,
        ICryDetectionSettings? crySettings = null)
    {
        if (role is not (DeviceRole.Child or DeviceRole.Parent))
        {
            throw new ArgumentException("Координатор media-сеанса требует роль Child или Parent.", nameof(role));
        }

        ArgumentNullException.ThrowIfNull(discovery);
        ArgumentNullException.ThrowIfNull(advertiser);
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(playback);
        ArgumentNullException.ThrowIfNull(codec);
        ArgumentNullException.ThrowIfNull(connectivity);
        ArgumentNullException.ThrowIfNull(reconnectPolicy);
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (reconnectAttemptTimeout is { } attemptTimeout && attemptTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(reconnectAttemptTimeout),
                attemptTimeout,
                "Таймаут попытки переподключения должен быть больше нуля.");
        }

        if (peerFingerprintSha256 is not null)
        {
            if (peerFingerprintSha256.Length != Sha256HexLength || !peerFingerprintSha256.All(char.IsAsciiHexDigit))
            {
                throw new ArgumentException(
                    "Fingerprint peer должен быть SHA-256 в hex (64 символа).",
                    nameof(peerFingerprintSha256));
            }

            _peerFingerprintShort = peerFingerprintSha256[..ShortFingerprintLength].ToLowerInvariant();
        }

        _role = role;
        _discovery = discovery;
        _advertiser = advertiser;
        _transport = transport;
        _listener = listener;
        _capture = capture;
        _playback = playback;
        _codec = codec;
        _connectivity = connectivity;
        _reconnectPolicy = reconnectPolicy;
        _reconnectAttemptTimeout = reconnectAttemptTimeout ?? TimeSpan.FromSeconds(20);
        _timeProvider = timeProvider;
        _healthMonitor = new SessionHealthMonitor(timeProvider, heartbeatTimeout: heartbeatTimeout);
        _parentLossAlarm = new ParentLossAlarm(timeProvider, parentAlarmThreshold);
        _cleanupFailureObserver = cleanupFailureObserver;
        _detectionSettings = detectionSettings;
        _cryClassifier = cryClassifier;
        _crySettings = crySettings;
        _parentLossAlarm.AlarmChanged += OnParentAlarmChanged;
        _connectivity.NetworkChanged += OnNetworkChanged;
    }

    /// <summary>Роль локального устройства, для которой создан координатор.</summary>
    public DeviceRole Role => _role;

    /// <summary>
    /// Последний снимок media-сеанса; null до первого <see cref="StartAsync"/>. Health внутри
    /// снимка пересчитывается при чтении, чтобы presentation получал актуальную оценку.
    /// </summary>
    public MediaSessionSnapshot? Snapshot
    {
        get
        {
            lock (_sync)
            {
                return _snapshot is null ? null : CreateSnapshotLocked(_snapshot.State, _snapshot.Error);
            }
        }
    }

    /// <summary>
    /// Уведомление об изменении состояния media-сеанса (immutable снимок). Подписчики не должны
    /// блокировать поток публикации и не пропускать исключения наружу: события поднимаются из
    /// media/reconnect-циклов и таймеров, и заблокированный/бросивший подписчик задерживает
    /// публикацию состояний и Stop. Порядок событий Start→Stop сериализуется координатором.
    /// </summary>
    public event EventHandler<MediaSessionSnapshot>? SnapshotChanged;

    /// <summary>
    /// Запускает media-сеанс. Успех возвращается, когда Child начал advertising (listener запущен,
    /// сервис опубликован) либо Parent начал discovery; дальнейший прогресс наблюдается через
    /// <see cref="SnapshotChanged"/>. Повторный Start во время активного сеанса идемпотентен.
    /// </summary>
    /// <param name="cancellationToken">Отмена ожидания готовности; отмена останавливает запущенный сеанс.</param>
    /// <returns>Снимок готовности либо типизированная ошибка.</returns>
    /// <exception cref="OperationCanceledException">Ожидание запуска отменено вызывающим кодом.</exception>
    public async Task<Result<MediaSessionSnapshot>> StartAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource<Result<MediaSessionSnapshot>> startTcs;
        MediaSessionSnapshot? startingSnapshot = null;
        EventHandler<MediaSessionSnapshot>? startingHandler = null;
        TaskCompletionSource? startGate = null;

        lock (_sync)
        {
            if (_disposed)
            {
                return Result<MediaSessionSnapshot>.Failure(new Error(
                    MediaSessionErrorCodes.InvalidState,
                    "Координатор media-сеанса уже освобождён."));
            }

            if (_runTask is { IsCompleted: false })
            {
                if (_snapshot is { State: MediaSessionState.Stopping })
                {
                    return Result<MediaSessionSnapshot>.Failure(new Error(
                        MediaSessionErrorCodes.InvalidState,
                        "Media-сеанс останавливается; дождитесь состояния Stopped."));
                }

                if (_startTcs is null)
                {
                    return _snapshot is null
                        ? Result<MediaSessionSnapshot>.Failure(new Error(
                            MediaSessionErrorCodes.InvalidState,
                            "Состояние media-сеанса противоречиво: нет ни запуска, ни снимка."))
                        : Result<MediaSessionSnapshot>.Success(CreateSnapshotLocked(_snapshot.State, _snapshot.Error));
                }

                startTcs = _startTcs;
            }
            else
            {
                _stopRequested = false;
                _healthMonitor.Reset();
                _transportState = null;
                _captureActive = false;
                _playbackActive = false;
                _mediaAlarmActive = false;
                Interlocked.Exchange(ref _sentFrames, 0);
                Interlocked.Exchange(ref _receivedFrames, 0);
                Interlocked.Exchange(ref _droppedFrames, 0);
                Interlocked.Exchange(ref _recoveredFrames, 0);
                Volatile.Write(ref _reconnectAttempts, 0);
                Interlocked.Exchange(ref _lastMediaFrameAtUnixMilliseconds, -1);
                _audioLevelPercent = 0;
                _lastAudioLevelPublishAtUnixMilliseconds = -1;
                _telemetryStartedAt = _timeProvider.GetUtcNow();
                _session = MonitoringSession.Create(Guid.NewGuid().ToString("N"), _role, _timeProvider);
                startTcs = new TaskCompletionSource<Result<MediaSessionSnapshot>>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                _startTcs = startTcs;
                _runCts = new CancellationTokenSource();
                var runToken = _runCts.Token;
                startingSnapshot = SetSnapshotLocked(MediaSessionState.Starting, null);
                startingHandler = SnapshotChanged;

                // RunAsync не должен успеть опубликовать Advertising/Connected раньше события
                // Starting: Task.Run стартует только после публикации первого снимка (T047).
                startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var gate = startGate;
                _startingPublicationGate = gate;
                _runTask = Task.Run(
                    async () =>
                    {
                        await gate.Task.ConfigureAwait(false);
                        await RunAsync(runToken).ConfigureAwait(false);
                    },
                    CancellationToken.None);
            }
        }

        try
        {
            if (startingSnapshot is not null)
            {
                startingHandler?.Invoke(this, startingSnapshot);
            }
        }
        finally
        {
            // Гейт открывается всегда: даже если подписчик SnapshotChanged бросил исключение,
            // принадлежащий координатору RunAsync не должен зависнуть (T047).
            startGate?.TrySetResult();
        }

        try
        {
            return await startTcs.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Отмена ожидания Start означает, что вызывающий код больше не нуждается в сеансе:
            // не оставляем бесхозный фоновый запуск.
            await CancelRunAndWaitAsync();
            throw;
        }
    }

    /// <summary>
    /// Останавливает media-сеанс: отменяет reconnect loop, освобождает transport/listener/audio/
    /// discovery/advertiser и ожидает завершения принадлежащей координатору run task.
    /// </summary>
    /// <param name="cancellationToken">Ограничение ожидания остановки; отмена не оставляет сеанс в Stopping.</param>
    /// <returns>Терминальный снимок медиасеанса либо типизированная ошибка.</returns>
    /// <exception cref="OperationCanceledException">Ожидание остановки отменено вызывающим кодом.</exception>
    public async Task<Result<MediaSessionSnapshot>> StopAsync(CancellationToken cancellationToken)
    {
        Task? runTask;
        CancellationTokenSource? runCts;
        TaskCompletionSource? startingGate;
        MediaSessionSnapshot? stoppingSnapshot = null;
        EventHandler<MediaSessionSnapshot>? stoppingHandler = null;
        var alreadyTerminal = false;

        lock (_sync)
        {
            if (_disposed)
            {
                return Result<MediaSessionSnapshot>.Failure(new Error(
                    MediaSessionErrorCodes.InvalidState,
                    "Координатор media-сеанса уже освобождён."));
            }

            if (_snapshot is null)
            {
                return Result<MediaSessionSnapshot>.Failure(new Error(
                    MediaSessionErrorCodes.InvalidState,
                    "Media-сеанс ещё не запускался."));
            }

            if (_snapshot.IsTerminal)
            {
                alreadyTerminal = true;
            }
            else if (!_stopRequested)
            {
                _stopRequested = true;

                if (_session is { } session && !session.IsTerminal && IsStoppableState(session.State))
                {
                    session.BeginStopping();
                }

                stoppingSnapshot = SetSnapshotLocked(MediaSessionState.Stopping, null);
                stoppingHandler = SnapshotChanged;
            }

            runTask = _runTask;
            runCts = _runCts;
            startingGate = _startingPublicationGate;
        }

        if (!alreadyTerminal)
        {
            CancelQuietly(runCts);
        }

        if (!alreadyTerminal)
        {
            // T048 (MEDIUM-A/B PR #26): Stopping публикуется под семафором, который держит и
            // FinalizeRunAsync для terminal-снимка. Семафор берём ДО ожидания gate, чтобы
            // RunAsync не мог опубликовать Stopped раньше Stopping; по TimeProvider-таймауту gate
            // принудительно открывается, чтобы Stop оставался bounded даже при подписчике, который
            // не вернул управление (нарушение контракта SnapshotChanged).
            await _terminalPublicationGate.WaitAsync(cancellationToken);
            try
            {
                if (startingGate is not null)
                {
                    await AwaitStartingPublicationOrForceAsync(startingGate, cancellationToken);
                }

                var publishStopping = false;
                lock (_sync)
                {
                    // RunAsync мог терминально завершиться (например, отменённый setup): stale
                    // Stopping после terminal не публикуем.
                    publishStopping = stoppingSnapshot is not null
                        && _snapshot is { IsTerminal: false };
                }

                if (publishStopping)
                {
                    stoppingHandler?.Invoke(this, stoppingSnapshot!);
                }
            }
            finally
            {
                _terminalPublicationGate.Release();
            }
        }

        if (runTask is not null && !runTask.IsCompleted)
        {
            try
            {
                await runTask.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                // Run task отменён ручным Stop — штатное завершение.
            }
        }

        lock (_sync)
        {
            var snapshot = _snapshot;
            if (snapshot is null)
            {
                return Result<MediaSessionSnapshot>.Success(new MediaSessionSnapshot(_role, MediaSessionState.Stopped));
            }

            return Result<MediaSessionSnapshot>.Success(CreateSnapshotLocked(snapshot.State, snapshot.Error));
        }
    }

    private async Task AwaitStartingPublicationOrForceAsync(
        TaskCompletionSource startingGate,
        CancellationToken cancellationToken)
    {
        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var timeoutTask = Task.Delay(StartupPublicationTimeout, _timeProvider, waitCts.Token);
        var completed = await Task.WhenAny(startingGate.Task, timeoutTask);
        waitCts.Cancel();
        if (completed == startingGate.Task)
        {
            await startingGate.Task;
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();

        // Подписчик Starting не вернул управление дольше StartupPublicationTimeout: принудительно
        // открываем gate, чтобы RunAsync завершился и Stop не завис (MEDIUM-B PR #26).
        startingGate.TrySetResult();
    }

    /// <summary>
    /// Запрашивает остановку и освобождает подписку на network callbacks. Не блокирует ожидание
    /// завершения run task: для гарантированного освобождения ресурсов используйте
    /// <see cref="DisposeAsync"/>. Идемпотентно.
    /// </summary>
    public void Dispose()
    {
        CancellationTokenSource? runCts;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _stopRequested = true;
            runCts = _runCts;
            _startTcs?.TrySetResult(Result<MediaSessionSnapshot>.Failure(new Error(
                MediaSessionErrorCodes.InvalidState,
                "Координатор media-сеанса освобождён до готовности запуска.")));
        }

        _parentLossAlarm.AlarmChanged -= OnParentAlarmChanged;
        _connectivity.NetworkChanged -= OnNetworkChanged;
        CancelQuietly(runCts);
    }

    /// <summary>
    /// Освобождает координатор и ожидает завершения принадлежащего ему run task (все адаптеры
    /// освобождаются внутри run task). Идемпотентно; после вызова StartAsync/StopAsync возвращают
    /// типизированную ошибку invalid_state, исключения ObjectDisposedException не бросаются.
    /// </summary>
    /// <returns>Задача освобождения.</returns>
    public async ValueTask DisposeAsync()
    {
        Dispose();

        Task? runTask;
        lock (_sync)
        {
            runTask = _runTask;
        }

        if (runTask is not null)
        {
            try
            {
                await runTask;
            }
            catch (OperationCanceledException)
            {
                // Run task завершился отменой — штатное завершение освобождения.
            }
        }

        // D14: классификатор плача принадлежит координатору (создан composition root-ом под
        // конкретную сессию) и освобождается после завершения run task, когда детектор уже
        // остановлен; ошибка освобождения не должна подменять исход DisposeAsync.
        if (_cryClassifier is not null && Interlocked.Exchange(ref _cryClassifierDisposed, 1) == 0)
        {
            try
            {
                _cryClassifier.Dispose();
            }
            catch (Exception exception)
            {
                NotifyCleanupFailure(exception);
            }
        }
    }

    private async Task RunAsync(CancellationToken runToken)
    {
        Error? unexpected = null;
        ITimer? alarmTimer = null;
        if (_role is DeviceRole.Parent)
        {
            // Тревога Parent оценивается локально по TimeProvider независимо от media watchdog:
            // watchdog работает только внутри media loop, а потеря peer-а должна быть видна и во
            // время reconnect-попыток (FR-002 007).
            alarmTimer = _timeProvider.CreateTimer(
                _ => EvaluateParentAlarm(),
                null,
                AlarmWatchdogPeriod,
                AlarmWatchdogPeriod);
        }

        // Live-refresh снимка: telemetry/uptime/alarm меняются и без смены State, поэтому
        // диагностика должна получать актуальные counters, не дожидаясь transition (device-test v0.4.0).
        var liveRefreshTimer = _timeProvider.CreateTimer(
            _ => PublishLiveRefresh(),
            null,
            LiveSnapshotRefreshPeriod,
            LiveSnapshotRefreshPeriod);

        try
        {
            await RunSessionAsync(runToken);
        }
        catch (OperationCanceledException) when (runToken.IsCancellationRequested)
        {
            // Ручной Stop/Dispose отменил сеанс: штатное завершение.
        }
        catch (Exception exception)
        {
            unexpected = MapAdapterFailure(exception);
        }
        finally
        {
            alarmTimer?.Dispose();
            liveRefreshTimer.Dispose();
            await FinalizeRunAsync(unexpected);
        }
    }

    private async Task RunSessionAsync(CancellationToken runToken)
    {
        var retryIndex = 0;
        var networkLossRetries = 0;
        var established = false;
        _connectedThisRun = false;

        while (true)
        {
            runToken.ThrowIfCancellationRequested();

            // T053: пока LAN-сеть недоступна, attempt не запускаем (Child не поднимает
            // listener/advertise, Parent не тратит candidates) и НЕ расходуем MaxAttempts/backoff.
            // Ждём восстановления сети: для первичного запуска bounded (короткий Wi-Fi flap
            // переживается без terminal Failed), для установленной сессии — бесконечно (D1).
            if (!await IsLanNetworkAvailableAsync(runToken))
            {
                if (!await WaitForLanNetworkAsync(runToken, publishReconnecting: retryIndex > 0, waitUntilNetwork: established))
                {
                    FailUnrecoveredNetwork(retryIndex);
                    return;
                }

                retryIndex = 0;
                networkLossRetries = 0;
            }

            if (retryIndex > 0)
            {
                var delay = established
                    ? _reconnectPolicy.GetReconnectDelay(retryIndex)
                    : _reconnectPolicy.GetDelay(retryIndex);
                await Task.Delay(delay, _timeProvider, runToken);
                Interlocked.Increment(ref _reconnectAttempts);
            }

            var outcome = _role is DeviceRole.Child
                ? await RunChildAttemptAsync(runToken, retryIndex == 0)
                : await RunParentAttemptAsync(runToken, retryIndex == 0);

            // D1 (F11, F12): установленной считается сессия, в которой звук уже шёл (MediaFlowing)
            // или попытка подключилась (PublishConnected) и потеряла сессию (SessionLost, включая
            // first-frame watchdog). SetupFailure после Connected на первичном старте (например,
            // capture_permission_denied) остаётся первичным fast-fail'ом по D1 и отмечен ниже.
            established = established
                || outcome.MediaFlowing
                || (_connectedThisRun && outcome.Kind is AttemptKind.SessionLost);

            if (outcome.Kind is AttemptKind.Canceled)
            {
                return;
            }

            if (outcome.Kind is AttemptKind.Stale)
            {
                // Сеть изменилась до установления сессии: повторяем setup без расхода попытки.
                continue;
            }

            if (outcome.Kind is AttemptKind.TerminalFailure)
            {
                FailTerminal(outcome.Error!);
                return;
            }

            if (outcome.Kind is AttemptKind.SetupFailure)
            {
                if (IsNetworkLossError(outcome.Error!))
                {
                    // Сеть пропала во время setup (wifi_unavailable/network_unavailable): это не
                    // исчерпание политики, а сетевой флэп. Ждём восстановления сети (для
                    // установленной сессии — бесконечно, D1) и начинаем backoff заново, не
                    // расходуя MaxAttempts (T053).
                    networkLossRetries++;
                    if ((!established && networkLossRetries > MaxNetworkLossRetries)
                        || !await WaitForLanNetworkAsync(runToken, publishReconnecting: retryIndex > 0, waitUntilNetwork: established))
                    {
                        FailUnrecoveredNetwork(retryIndex);
                        return;
                    }

                    retryIndex = 0;
                    continue;
                }

                if (retryIndex == 0 && !established)
                {
                    FailStartup(outcome.Error!);
                    return;
                }

                retryIndex++;
                if (!established && !_reconnectPolicy.CanAttempt(retryIndex))
                {
                    FailReconnect(outcome.Error!);
                    return;
                }

                continue;
            }

            networkLossRetries = 0;

            // Первичный отказ самого аудио-устройства (микрофон/динамик/буфер) — это не сетевой
            // разрыв: сообщаем typed error, не запуская reconnect-цикл. Сетевые потери (включая
            // first-frame watchdog «звука нет») уходят в reconnect ниже. Для установленной сессии
            // такой fast-fail не применяется (D1).
            if (retryIndex == 0
                && !established
                && !outcome.MediaFlowing
                && outcome.Error is { } mediaError
                && IsDeviceAudioFailure(mediaError))
            {
                FailStartup(mediaError);
                return;
            }

            // Сессия установилась (transport Connected) и потеряна — включая случай, когда первый
            // аудиокадр так и не пришёл (first-frame watchdog): это может быть сетевой media path,
            // поэтому применяем reconnect, а не терминальный Failed на первой же попытке.
            PublishDegraded(outcome.Reason);
            PublishReconnecting();
            retryIndex = outcome.MediaFlowing ? 1 : retryIndex + 1;
            if (!established && !_reconnectPolicy.CanAttempt(retryIndex))
            {
                FailReconnect(outcome.Error!);
                return;
            }
        }
    }

    private async Task<AttemptOutcome> RunChildAttemptAsync(CancellationToken runToken, bool initial)
    {
        using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(runToken);
        var ct = attemptCts.Token;
        RegisterAttempt(attemptCts);
        var attemptGeneration = Interlocked.Increment(ref _attemptGeneration);

        IRealtimeTransportListenerSession? listener = null;
        IPeerAdvertiserSession? advertiser = null;
        IRealtimeTransportSession? transport = null;
        IAudioCaptureSession? capture = null;
        var heartbeatSeen = new bool[1];
        EventHandler? heartbeatHandler = null;
        var setupTimedOut = new bool[1];
        using CancellationTokenSource? setupTimeoutCts = initial
            ? null
            : CancellationTokenSource.CreateLinkedTokenSource(ct);
        using ITimer? setupTimeoutTimer = setupTimeoutCts is null
            ? null
            : _timeProvider.CreateTimer(
                _ =>
                {
                    Volatile.Write(ref setupTimedOut[0], true);
                    CancelQuietly(setupTimeoutCts);
                },
                null,
                _reconnectAttemptTimeout,
                Timeout.InfiniteTimeSpan);
        var setupToken = setupTimeoutCts?.Token ?? ct;

        try
        {
            var listenerResult = await _listener.StartAsync(PeerDiscoveryConstants.ProvisionalTransportPort, setupToken);
            if (!listenerResult.IsSuccess)
            {
                return AttemptOutcome.SetupFailure(listenerResult.Error!);
            }

            listener = listenerResult.Value;
            setupToken.ThrowIfCancellationRequested();

            if (listener.BoundPort != PeerDiscoveryConstants.ProvisionalTransportPort)
            {
                return AttemptOutcome.SetupFailure(new Error(
                    MediaSessionErrorCodes.InvalidState,
                    "Signaling listener занял порт, отличный от публикуемого discovery; Parent не сможет подключиться."));
            }

            var advertiserResult = await _advertiser.StartAsync(
                new PeerAdvertisement(DeviceRole.Child, PeerDiscoveryConstants.CurrentProtocolVersion),
                setupToken);
            if (!advertiserResult.IsSuccess)
            {
                return AttemptOutcome.SetupFailure(advertiserResult.Error!);
            }

            advertiser = advertiserResult.Value;
            PublishAdvertising(initial);
            SignalStarted();
            PublishChildConnecting();

            // Rogue/silent TCP-peer на initial attempt: peer-level отказ не должен терминально
            // срывать старт. Listener-сессия пригодна для повтора (см. adapter contract), поэтому
            // повторяем Accept ограниченное число раз с короткой паузой (T007a).
            var accepted = await AcceptPeerWithRetriesAsync(listener, setupToken);
            if (!accepted.IsSuccess)
            {
                return AttemptOutcome.SetupFailure(accepted.Error!);
            }

            transport = accepted.Value;
            // Heartbeat-подписка сразу после создания transport-сессии и до PublishConnected/capture:
            // первый pong не теряется в окне между handshake и запуском media loop (L7).
            _healthMonitor.Reset();
            heartbeatHandler = (_, _) => OnHeartbeat(heartbeatSeen);
            transport.HeartbeatReceived += heartbeatHandler;
            UpdateTransportState(transport.State);
            var connectedAt = PublishConnected();

            var captureResult = await _capture.StartAsync(new AudioCaptureOptions(_codec.Format), ct);
            if (captureResult.IsSuccess)
            {
                capture = captureResult.Value;
                SetCaptureActive(true);
            }
            else if (!IsRecoverableAudioFailure(captureResult.Error!))
            {
                return AttemptOutcome.SetupFailure(captureResult.Error!);
            }

            // Recoverable-отказ capture (микрофон занят звонком) не срывает сессию: media loop
            // отправит кадры тишины и пересоздаст capture после освобождения микрофона.
            setupTimeoutTimer?.Dispose();

            var childMediaLoop = RunChildMediaLoopAsync(
                transport,
                capture,
                runToken,
                ct,
                heartbeatSeen,
                attemptGeneration,
                connectedAt,
                isReconnect: !initial);
            // Владение capture переходит media loop-у: он освобождает и исходную, и пересозданную
            // сессию, поэтому outer finally не должен делать это повторно.
            capture = null;
            return await childMediaLoop;
        }
        catch (OperationCanceledException) when (runToken.IsCancellationRequested)
        {
            return AttemptOutcome.Canceled;
        }
        catch (OperationCanceledException)
        {
            return Volatile.Read(ref setupTimedOut[0])
                ? AttemptOutcome.SetupFailure(CreateReconnectTimeoutError())
                : AttemptOutcome.Stale;
        }
        catch (Exception exception)
        {
            return AttemptOutcome.SetupFailure(MapAdapterFailure(exception));
        }
        finally
        {
            UnregisterAttempt(attemptCts);
            await ReleaseCaptureAsync(capture);
            SetCaptureActive(false);
            if (transport is not null && heartbeatHandler is not null)
            {
                transport.HeartbeatReceived -= heartbeatHandler;
            }

            await ReleaseTransportAsync(transport);
            await ReleaseAdvertiserAsync(advertiser);
            await ReleaseListenerAsync(listener);
        }
    }

    private async Task<AttemptOutcome> RunParentAttemptAsync(CancellationToken runToken, bool initial)
    {
        using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(runToken);
        var ct = attemptCts.Token;
        RegisterAttempt(attemptCts);
        var attemptGeneration = Interlocked.Increment(ref _attemptGeneration);

        IPeerDiscoverySession? discovery = null;
        IRealtimeTransportSession? transport = null;
        IAudioPlaybackSession? playback = null;
        var heartbeatSeen = new bool[1];
        EventHandler? heartbeatHandler = null;
        var setupTimedOut = new bool[1];
        using CancellationTokenSource? setupTimeoutCts = initial
            ? null
            : CancellationTokenSource.CreateLinkedTokenSource(ct);
        using ITimer? setupTimeoutTimer = setupTimeoutCts is null
            ? null
            : _timeProvider.CreateTimer(
                _ =>
                {
                    Volatile.Write(ref setupTimedOut[0], true);
                    CancelQuietly(setupTimeoutCts);
                },
                null,
                _reconnectAttemptTimeout,
                Timeout.InfiniteTimeSpan);
        var setupToken = setupTimeoutCts?.Token ?? ct;

        try
        {
            var discoveryResult = await _discovery.StartAsync(setupToken);
            if (!discoveryResult.IsSuccess)
            {
                return AttemptOutcome.SetupFailure(discoveryResult.Error!);
            }

            var discoverySession = discoveryResult.Value;
            discovery = discoverySession;
            PublishDiscovering(initial);
            SignalStarted();

            var discoveryFailure = discoverySession.LastError;
            EventHandler<PeerDiscoveryStateChangedEventArgs> discoveryHandler = (_, args) =>
            {
                if (args.State is PeerDiscoveryState.Failed)
                {
                    discoveryFailure = args.Error ?? discoverySession.LastError;
                }
            };

            // Rogue/silent mDNS candidate не должен терминально срывать старт: перебираем
            // discovered peers ограниченное число раз, держа discovery-сессию до конца перебора
            // (T007a). Число попыток bounded; иначе — SetupFailure с последней typed ошибкой.
            IRealtimeTransportSession? connectedTransport = null;
            Error? lastConnectError = null;
            var attemptedCandidates = 0;
            using var discoveryWalkCts = CancellationTokenSource.CreateLinkedTokenSource(setupToken);
            var peers = discoverySession.DiscoverPeersAsync(discoveryWalkCts.Token)
                .GetAsyncEnumerator(discoveryWalkCts.Token);
            Task<bool>? pendingMove = null;
            discoverySession.StateChanged += discoveryHandler;
            try
            {
                while (true)
                {
                    bool hasNext;
                    if (lastConnectError is null)
                    {
                        hasNext = await peers.MoveNextAsync();
                    }
                    else
                    {
                        // После transient connect-отказа ждём следующий candidate ограниченное время;
                        // если его нет, terminal SetupFailure с последней typed ошибкой.
                        using var peerWaitCts = CancellationTokenSource.CreateLinkedTokenSource(discoveryWalkCts.Token);
                        var moveTask = peers.MoveNextAsync().AsTask();
                        pendingMove = moveTask;
                        var waitTask = Task.Delay(PeerCandidateWaitTimeout, _timeProvider, peerWaitCts.Token);
                        if (await Task.WhenAny(moveTask, waitTask) == waitTask)
                        {
                            peerWaitCts.Cancel();
                            await waitTask;
                            // Async iterator нельзя Dispose-ить с незавершённым MoveNext: отменяем
                            // walk-токен и дожидаемся отмены перед выходом из перебора.
                            await discoveryWalkCts.CancelAsync();
                            try
                            {
                                await moveTask;
                            }
                            catch (OperationCanceledException)
                            {
                                // Ожидание следующего candidate отменено нами.
                            }

                            pendingMove = null;
                            return AttemptOutcome.SetupFailure(lastConnectError);
                        }

                        peerWaitCts.Cancel();
                        hasNext = await moveTask;
                        pendingMove = null;
                    }

                    if (!hasNext)
                    {
                        return AttemptOutcome.SetupFailure(lastConnectError
                            ?? discoveryFailure
                            ?? new Error(
                                DiscoveryErrorCodes.ServiceNotFound,
                                "Детское устройство не найдено в локальной сети."));
                    }

                    attemptedCandidates++;
                    PublishParentConnecting();
                    var connectResult = await _transport.ConnectAsync(peers.Current.Endpoint, setupToken);
                    if (connectResult.IsSuccess)
                    {
                        connectedTransport = connectResult.Value;
                        break;
                    }

                    lastConnectError = connectResult.Error!;
                    if (!IsTransientConnectRejection(lastConnectError))
                    {
                        return AttemptOutcome.SetupFailure(lastConnectError);
                    }

                    if (attemptedCandidates >= MaxPeerConnectCandidates)
                    {
                        return AttemptOutcome.SetupFailure(lastConnectError);
                    }
                }
            }
            catch (OperationCanceledException) when (runToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException) when (Volatile.Read(ref setupTimedOut[0]))
            {
                return AttemptOutcome.SetupFailure(CreateReconnectTimeoutError());
            }
            catch (OperationCanceledException)
            {
                return AttemptOutcome.Stale;
            }
            finally
            {
                discoverySession.StateChanged -= discoveryHandler;
                try
                {
                    await discoveryWalkCts.CancelAsync();
                    if (pendingMove is { } pending)
                    {
                        try
                        {
                            await pending;
                        }
                        catch (Exception)
                        {
                            // Pending MoveNextAsync мог завершиться non-OCE (malformed discovery):
                            // исход попытки уже определён выше, cleanup не маскирует его.
                        }
                    }
                }
                finally
                {
                    try
                    {
                        await peers.DisposeAsync();
                    }
                    catch (Exception)
                    {
                        // Best effort: Dispose async-iterator не подменяет исходную typed ошибку;
                        // исключения cleanup не пробрасываем и другие ресурсы не пропускаем.
                    }
                }
            }

            if (connectedTransport is null)
            {
                return AttemptOutcome.SetupFailure(lastConnectError ?? new Error(
                    DiscoveryErrorCodes.ServiceNotFound,
                    "Детское устройство не найдено в локальной сети."));
            }

            // Discovery больше не нужен: освобождаем NSD-ресурсы после успешного connect.
            await ReleaseDiscoveryAsync(discovery);
            discovery = null;

            transport = connectedTransport;
            // Heartbeat-подписка сразу после создания transport-сессии и до playback:
            // первый pong не теряется в окне между handshake и запуском media loop (L7).
            _healthMonitor.Reset();
            heartbeatHandler = (_, _) => OnHeartbeat(heartbeatSeen);
            transport.HeartbeatReceived += heartbeatHandler;
            UpdateTransportState(transport.State);
            var connectedAt = PublishConnected();

            var playbackResult = await _playback.StartAsync(new AudioPlaybackOptions(_codec.Format), ct);
            if (playbackResult.IsSuccess)
            {
                playback = playbackResult.Value;
                SetPlaybackActive(true);
            }
            else if (!IsRecoverableAudioFailure(playbackResult.Error!))
            {
                return AttemptOutcome.SetupFailure(playbackResult.Error!);
            }

            // Recoverable-отказ playback (звонок занял audio focus) не срывает сессию: media loop
            // продолжит принимать кадры и пересоздаст playback, когда устройство освободится.
            setupTimeoutTimer?.Dispose();

            var parentMediaLoop = RunParentMediaLoopAsync(
                transport,
                playback,
                runToken,
                ct,
                heartbeatSeen,
                attemptGeneration,
                connectedAt,
                isReconnect: !initial);
            // Владение playback переходит media loop-у: он освобождает и исходную, и пересозданную
            // сессию, поэтому outer finally не должен делать это повторно.
            playback = null;
            return await parentMediaLoop;
        }
        catch (OperationCanceledException) when (runToken.IsCancellationRequested)
        {
            return AttemptOutcome.Canceled;
        }
        catch (OperationCanceledException)
        {
            return Volatile.Read(ref setupTimedOut[0])
                ? AttemptOutcome.SetupFailure(CreateReconnectTimeoutError())
                : AttemptOutcome.Stale;
        }
        catch (Exception exception)
        {
            return AttemptOutcome.SetupFailure(MapAdapterFailure(exception));
        }
        finally
        {
            UnregisterAttempt(attemptCts);
            await ReleasePlaybackAsync(playback);
            SetPlaybackActive(false);
            if (transport is not null && heartbeatHandler is not null)
            {
                transport.HeartbeatReceived -= heartbeatHandler;
            }

            await ReleaseTransportAsync(transport);
            await ReleaseDiscoveryAsync(discovery);
        }
    }

    private async Task<Result<IRealtimeTransportSession>> AcceptPeerWithRetriesAsync(
        IRealtimeTransportListenerSession listener,
        CancellationToken cancellationToken)
    {
        var lastError = new Error(
            RealtimeTransportErrorCodes.SignalingTimeout,
            "Доверенный peer не подключился.");
        for (var attempt = 1; ; attempt++)
        {
            var accepted = await listener.AcceptAsync(cancellationToken);
            if (accepted.IsSuccess)
            {
                return accepted;
            }

            lastError = accepted.Error!;
            if (!IsTransientPeerRejection(lastError) || attempt >= MaxPeerAcceptAttempts)
            {
                return Result<IRealtimeTransportSession>.Failure(lastError);
            }

            await Task.Delay(PeerRetryPause, _timeProvider, cancellationToken);
        }
    }

    private async Task<AttemptOutcome> RunChildMediaLoopAsync(
        IRealtimeTransportSession transport,
        IAudioCaptureSession? capture,
        CancellationToken runToken,
        CancellationToken ct,
        bool[] heartbeatSeen,
        long attemptGeneration,
        DateTimeOffset connectedAt,
        bool isReconnect)
    {
        var failure = new TaskCompletionSource<Error>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mediaFlowing = false;
        var audioDegraded = false;
        var currentCapture = capture;
        var captureBackoff = new AudioRecoveryBackoff();
        var nextCaptureRetryAt = _timeProvider.GetUtcNow();
        if (capture is null)
        {
            nextCaptureRetryAt += captureBackoff.NextDelay();
        }

        var pendingReleases = new List<Task>();

        EventHandler<RealtimeTransportStateChangedEventArgs> transportHandler = (_, args) =>
        {
            UpdateTransportState(args.State);
            if (args.State is RealtimeTransportState.Failed or RealtimeTransportState.Closed)
            {
                failure.TrySetResult(args.Error ?? transport.LastError ?? CreateMediaFlowLostError());
            }
        };

        transport.StateChanged += transportHandler;
        try
        {
            UpdateTransportState(transport.State);
            if (transport.State is RealtimeTransportState.Failed or RealtimeTransportState.Closed)
            {
                return AttemptOutcome.SessionLost(
                    transport.LastError ?? CreateMediaFlowLostError(),
                    DisconnectReason.TransportError,
                    mediaFlowing: false);
            }

            using var mediaCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var mediaFlowingFlag = new bool[1];
            using var watchdog = StartMediaWatchdog(
                failure,
                mediaFlowingFlag,
                heartbeatSeen,
                attemptGeneration,
                connectedAt,
                isReconnect);
            var pcmFrameBytes = _codec.Format.Frame20MsBytes;
            var pcmBuffer = new byte[pcmFrameBytes];
            var encodedBuffer = new byte[_codec.MaxEncodedBytes];

            try
            {
                while (!mediaCts.IsCancellationRequested)
                {
                    PruneCompleted(pendingReleases);
                    if (failure.Task.IsCompleted)
                    {
                        var failureError = await failure.Task;
                        return AttemptOutcome.SessionLost(
                            failureError,
                            ReasonFromError(failureError),
                            mediaFlowing);
                    }

                    if (currentCapture is null)
                    {
                        // Микрофон занят звонком: не рвём transport, а шлём кадры тишины, чтобы
                        // media flow Parent не считался потерянным, и периодически пробуем снова.
                        var silenceError = await TrySendSilenceFrameAsync(
                            transport,
                            pcmBuffer,
                            encodedBuffer,
                            mediaCts.Token);
                        if (silenceError is not null)
                        {
                            return AttemptOutcome.SessionLost(
                                silenceError,
                                ReasonFromError(silenceError),
                                mediaFlowing);
                        }

                        if (!audioDegraded)
                        {
                            PublishDegraded(DisconnectReason.MediaFlowLost);
                            audioDegraded = true;
                        }

                        if (!mediaFlowing)
                        {
                            mediaFlowing = true;
                            Volatile.Write(ref mediaFlowingFlag[0], true);
                        }

                        var now = _timeProvider.GetUtcNow();
                        if (now >= nextCaptureRetryAt)
                        {
                            nextCaptureRetryAt = now + captureBackoff.NextDelay();
                            var captureRetry = await _capture.StartAsync(
                                new AudioCaptureOptions(_codec.Format),
                                mediaCts.Token);
                            if (captureRetry.IsSuccess)
                            {
                                currentCapture = captureRetry.Value;
                                captureBackoff.Reset();
                                SetCaptureActive(true);
                                PublishMediaFlowing();
                                audioDegraded = false;
                            }
                            else if (!IsRecoverableAudioFailure(captureRetry.Error!))
                            {
                                return AttemptOutcome.TerminalFailure(captureRetry.Error!);
                            }
                        }

                        await Task.Delay(TimeSpan.FromMilliseconds(20), _timeProvider, mediaCts.Token);
                        continue;
                    }

                    Task<int> readTask;
                    try
                    {
                        readTask = currentCapture.ReadAsync(pcmBuffer, mediaCts.Token).AsTask();
                    }
                    catch (Exception) when (mediaCts.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(mediaCts.Token);
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        var startError = MapCaptureFailure(exception);
                        if (!IsRecoverableAudioFailure(startError))
                        {
                            return AttemptOutcome.TerminalFailure(startError);
                        }

                        var failedCapture = currentCapture;
                        currentCapture = null;
                        SetCaptureActive(false);
                        nextCaptureRetryAt = _timeProvider.GetUtcNow() + captureBackoff.NextDelay();
                        pendingReleases.Add(ReleaseCaptureAsync(failedCapture));
                        continue;
                    }

                    var completed = await Task.WhenAny(readTask, failure.Task);
                    if (completed == failure.Task)
                    {
                        var error = await failure.Task;
                        await CancelAndObserveAsync(mediaCts, readTask);
                        return AttemptOutcome.SessionLost(error, ReasonFromError(error), mediaFlowing);
                    }

                    int bytesRead;
                    try
                    {
                        bytesRead = await readTask;
                    }
                    catch (OperationCanceledException) when (mediaCts.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception) when (mediaCts.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(mediaCts.Token);
                    }
                    catch (Exception exception)
                    {
                        var readError = MapCaptureFailure(exception);
                        if (!IsRecoverableAudioFailure(readError))
                        {
                            return AttemptOutcome.TerminalFailure(readError);
                        }

                        var failedCapture = currentCapture;
                        currentCapture = null;
                        SetCaptureActive(false);
                        nextCaptureRetryAt = _timeProvider.GetUtcNow() + captureBackoff.NextDelay();
                        pendingReleases.Add(ReleaseCaptureAsync(failedCapture));
                        continue;
                    }

                    // Контракт платформенного адаптера: 0 байт означает конец потока захвата
                    // (0 возвращается только после StopAsync), а не «данных пока нет».
                    if (bytesRead == 0)
                    {
                        return AttemptOutcome.SessionLost(
                            new Error(AudioErrorCodes.CaptureUnavailable, "Захват микрофона завершился."),
                            DisconnectReason.MediaFlowLost,
                            mediaFlowing);
                    }

                    if (bytesRead < 0 || bytesRead > pcmBuffer.Length || bytesRead % pcmFrameBytes != 0)
                    {
                        return AttemptOutcome.SessionLost(
                            new Error(AudioErrorCodes.AdapterFailed, "Захват вернул PCM-блок некорректного размера."),
                            DisconnectReason.MediaFlowLost,
                            mediaFlowing);
                    }

                    for (var offset = 0; offset < bytesRead; offset += pcmFrameBytes)
                    {
                        mediaCts.Token.ThrowIfCancellationRequested();
                        int encodedBytes;
                        try
                        {
                            encodedBytes = _codec.Encode(pcmBuffer.AsSpan(offset, pcmFrameBytes), encodedBuffer);
                        }
                        catch (Exception) when (mediaCts.IsCancellationRequested)
                        {
                            throw new OperationCanceledException(mediaCts.Token);
                        }
                        catch (Exception exception)
                        {
                            return AttemptOutcome.SessionLost(
                                MapAudioFailure(exception),
                                DisconnectReason.MediaFlowLost,
                                mediaFlowing);
                        }

                        if (encodedBytes <= 0 || encodedBytes > encodedBuffer.Length)
                        {
                            return AttemptOutcome.SessionLost(
                                new Error(AudioErrorCodes.AdapterFailed, "Кодек вернул Opus-кадр некорректного размера."),
                                DisconnectReason.MediaFlowLost,
                                mediaFlowing);
                        }

                        try
                        {
                            await transport.SendAudioAsync(encodedBuffer.AsMemory(0, encodedBytes), mediaCts.Token);
                        }
                        catch (OperationCanceledException) when (mediaCts.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (RealtimeTransportClosedException)
                        {
                            return AttemptOutcome.SessionLost(
                                transport.LastError ?? CreateMediaFlowLostError(),
                                DisconnectReason.TransportError,
                                mediaFlowing);
                        }
                        catch (Exception) when (mediaCts.IsCancellationRequested)
                        {
                            throw new OperationCanceledException(mediaCts.Token);
                        }
                        catch (Exception exception)
                        {
                            return AttemptOutcome.SessionLost(
                                MapAdapterFailure(exception),
                                DisconnectReason.TransportError,
                                mediaFlowing);
                        }

                        RecordSentFrame();
                        _healthMonitor.MarkMediaFrame();
                        if (!mediaFlowing)
                        {
                            mediaFlowing = true;
                            Volatile.Write(ref mediaFlowingFlag[0], true);
                            PublishMediaFlowing();
                            audioDegraded = false;
                        }
                        else if (audioDegraded)
                        {
                            PublishMediaFlowing();
                            audioDegraded = false;
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (runToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                return AttemptOutcome.SessionLost(
                    CreateNetworkChangedError(),
                    DisconnectReason.NetworkChanged,
                    mediaFlowing);
            }
            catch (Exception exception)
            {
                return AttemptOutcome.SessionLost(
                    MapAdapterFailure(exception),
                    DisconnectReason.TransportError,
                    mediaFlowing);
            }

            return AttemptOutcome.SessionLost(
                CreateNetworkChangedError(),
                DisconnectReason.NetworkChanged,
                mediaFlowing);
        }
        finally
        {
            transport.StateChanged -= transportHandler;
            foreach (var pendingRelease in pendingReleases)
            {
                await pendingRelease;
            }

            await ReleaseCaptureAsync(currentCapture);
        }
    }

    private async Task<AttemptOutcome> RunParentMediaLoopAsync(
        IRealtimeTransportSession transport,
        IAudioPlaybackSession? playback,
        CancellationToken runToken,
        CancellationToken ct,
        bool[] heartbeatSeen,
        long attemptGeneration,
        DateTimeOffset connectedAt,
        bool isReconnect)
    {
        var failure = new TaskCompletionSource<Error>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mediaFlowing = false;
        var audioDegraded = false;
        var attentionActive = false;
        var appliedDetectionOptions = _detectionSettings?.Current;
        var levelDetector = new AudioLevelDetector(appliedDetectionOptions);
        var cryDetector = CreateCryDetector();
        var playbackBackoff = new AudioRecoveryBackoff();
        var pendingReleases = new List<Task>();

        EventHandler<RealtimeTransportStateChangedEventArgs> transportHandler = (_, args) =>
        {
            UpdateTransportState(args.State);
            if (args.State is RealtimeTransportState.Failed or RealtimeTransportState.Closed)
            {
                failure.TrySetResult(args.Error ?? transport.LastError ?? CreateMediaFlowLostError());
            }
        };

        transport.StateChanged += transportHandler;
        try
        {
            UpdateTransportState(transport.State);
            if (transport.State is RealtimeTransportState.Failed or RealtimeTransportState.Closed)
            {
                return AttemptOutcome.SessionLost(
                    transport.LastError ?? CreateMediaFlowLostError(),
                    DisconnectReason.TransportError,
                    mediaFlowing: false);
            }

            using var mediaCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(mediaCts.Token);
            if (cryDetector is not null)
            {
                await cryDetector.StartAsync(mediaCts.Token).ConfigureAwait(false);
            }

            var mediaFlowingFlag = new bool[1];
            using var watchdog = StartMediaWatchdog(
                failure,
                mediaFlowingFlag,
                heartbeatSeen,
                attemptGeneration,
                connectedAt,
                isReconnect);
            var pcmBuffer = new byte[_codec.Format.Frame20MsBytes];
            // Переиспользуемый буфер FEC-восстановления (одна аллокация на попытку, без churn
            // по кадрам); заполняется только при разрыве RTP-нумерации.
            var fecBuffer = new byte[_codec.Format.Frame20MsBytes];
            // Отдельный receiveCts для перечисления: при TerminalFailure отменяется только оно,
            // а mediaCts остаётся живым для остальных операций попытки.
            var received = transport.ReceiveAudioAsync(receiveCts.Token).GetAsyncEnumerator(receiveCts.Token);
            Task<bool>? moveTask = null;
            Task? playbackRetryDelay = null;
            try
            {
                try
                {
                    while (true)
                    {
                        PruneCompleted(pendingReleases);
                        mediaCts.Token.ThrowIfCancellationRequested();
                        if (moveTask is null)
                        {
                            try
                            {
                                moveTask = received.MoveNextAsync().AsTask();
                            }
                            catch (Exception) when (mediaCts.IsCancellationRequested)
                            {
                                throw new OperationCanceledException(mediaCts.Token);
                            }
                            catch (Exception exception) when (exception is not OperationCanceledException)
                            {
                                return AttemptOutcome.SessionLost(
                                    MapAdapterFailure(exception),
                                    DisconnectReason.TransportError,
                                    mediaFlowing);
                            }
                        }

                        Task completed;
                        if (playback is null)
                        {
                            // Один переиспользуемый таймер на период восстановления: приходящие
                            // кадры не сбрасывают срок попытки и не создают новый таймер на кадр.
                            playbackRetryDelay ??= Task.Delay(playbackBackoff.NextDelay(), _timeProvider, mediaCts.Token);
                            completed = await Task.WhenAny(moveTask, failure.Task, playbackRetryDelay);
                        }
                        else
                        {
                            completed = await Task.WhenAny(moveTask, failure.Task);
                        }

                        if (completed == failure.Task)
                        {
                            var error = await failure.Task;
                            await CancelAndObserveAsync(mediaCts, moveTask);
                            return AttemptOutcome.SessionLost(error, ReasonFromError(error), mediaFlowing);
                        }

                        if (playback is null
                            && playbackRetryDelay is not null
                            && (ReferenceEquals(completed, playbackRetryDelay) || playbackRetryDelay.IsCompleted))
                        {
                            playbackRetryDelay = null;
                            // Transport может молчать (Child тоже переживает звонок) или кадры идут
                            // непрерывно: возвращаем playback по наступившему сроку, не дожидаясь паузы.
                            if (!audioDegraded)
                            {
                                PublishDegraded(DisconnectReason.MediaFlowLost);
                                audioDegraded = true;
                            }

                            var retryResult = await _playback.StartAsync(
                                new AudioPlaybackOptions(_codec.Format),
                                mediaCts.Token);
                            if (retryResult.IsSuccess)
                            {
                                playback = retryResult.Value;
                                playbackBackoff.Reset();
                                SetPlaybackActive(true);
                                if (attentionActive)
                                {
                                    playback.SetAttention(true);
                                }

                                if (mediaFlowing)
                                {
                                    PublishMediaFlowing();
                                    audioDegraded = false;
                                }
                            }
                            else if (!IsRecoverableAudioFailure(retryResult.Error!))
                            {
                                // F04: отменяем только receive-подписку, не mediaCts, чтобы отмена
                                // не влияла на исход попытки и last-error не подменялся.
                                await CancelAndObserveAsync(receiveCts, moveTask);
                                return AttemptOutcome.TerminalFailure(retryResult.Error!);
                            }

                            continue;
                        }

                        bool hasNext;
                        try
                        {
                            hasNext = await moveTask;
                        }
                        catch (OperationCanceledException) when (mediaCts.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception) when (mediaCts.IsCancellationRequested)
                        {
                            throw new OperationCanceledException(mediaCts.Token);
                        }
                        catch (Exception exception)
                        {
                            return AttemptOutcome.SessionLost(
                                MapAdapterFailure(exception),
                                DisconnectReason.TransportError,
                                mediaFlowing);
                        }
                        finally
                        {
                            moveTask = null;
                        }

                        if (!hasNext)
                        {
                            var error = transport.LastError ?? CreateMediaFlowLostError();
                            return AttemptOutcome.SessionLost(error, ReasonFromError(error), mediaFlowing);
                        }

                        // Принятый кадр — подтверждение жизни peer-а для ParentLossAlarm и telemetry.
                        RecordReceivedFrame();
                        if (_role is DeviceRole.Parent)
                        {
                            _parentLossAlarm.ReportPeerAlive();
                        }

                        _healthMonitor.MarkMediaFrame();

                        var payload = received.Current.Payload;
                        mediaCts.Token.ThrowIfCancellationRequested();

                        // Один битый/не декодируемый Opus-кадр (ArgumentException) пропускается без
                        // SessionLost: повреждённый кадр не должен рвать сессию (F16). Счётчик
                        // dropped-кадров формирует telemetry (Task 9); в Task 8 кадр просто
                        // пропускается. Прочие исключения декодера — как раньше, adapter failure.
                        // При разрыве RTP-нумерации in-band FEC сначала восстанавливает предыдущий
                        // кадр из текущего, и восстановленный PCM проходит полный pipeline
                        // (детектор, write), затем обычным декодом формируется текущий кадр.
                        AttemptOutcome? terminalOutcome = null;

                        // Декодирует кадр в buffer; возвращает длину PCM, либо null, если кадр
                        // пропускается (битый — без SessionLost) или сессия должна завершиться
                        // (terminalOutcome заполнен adapter failure'ом).
                        int? TryDecodeFrame(ReadOnlySpan<byte> encoded, bool decodeFec, byte[] destination)
                        {
                            int decodedLength;
                            try
                            {
                                decodedLength = _codec.Decode(encoded, destination, decodeFec);
                            }
                            catch (Exception) when (mediaCts.IsCancellationRequested)
                            {
                                throw new OperationCanceledException(mediaCts.Token);
                            }
                            catch (ArgumentException)
                            {
                                // Битый/не декодируемый кадр пропускается без SessionLost (F16);
                                // счётчик dropped-кадров идёт в telemetry (F42).
                                Interlocked.Increment(ref _droppedFrames);
                                return null;
                            }
                            catch (Exception exception)
                            {
                                terminalOutcome = AttemptOutcome.SessionLost(
                                    MapAudioFailure(exception),
                                    DisconnectReason.MediaFlowLost,
                                    mediaFlowing);
                                return null;
                            }

                            if (decodedLength <= 0 || decodedLength > destination.Length)
                            {
                                terminalOutcome = AttemptOutcome.SessionLost(
                                    new Error(AudioErrorCodes.AdapterFailed, "Кодек вернул PCM-блок некорректного размера."),
                                    DisconnectReason.MediaFlowLost,
                                    mediaFlowing);
                                return null;
                            }

                            return decodedLength;
                        }

                        // Прогоняет один декодированный PCM-блок через pipeline (детектор, attention,
                        // playback write, media-состояние). Возвращает false, если цикл должен
                        // пропустить оставшуюся часть кадра; terminalOutcome заполняется при
                        // невосстановимом отказе playback.
                        async ValueTask<bool> ProcessDecodedPcmAsync(byte[] pcm, int length)
                        {
                            if (_detectionSettings is not null)
                            {
                                var currentDetectionOptions = _detectionSettings.Current;
                                if (!ReferenceEquals(appliedDetectionOptions, currentDetectionOptions))
                                {
                                    // D13: смена пресета/авто-калибровки применяется на лету, без
                                    // перезапуска сеанса; состояние attention детектора не сбрасывается.
                                    appliedDetectionOptions = currentDetectionOptions;
                                    levelDetector.UpdateOptions(currentDetectionOptions);
                                }
                            }

                            // D14: ИИ-детектор плача получает каждый декодированный кадр PCM (только RAM)
                            // и анализирует окно в собственной фоновой задаче, не в аудио-цикле 20 мс.
                            cryDetector?.PushFrame(pcm.AsSpan(0, length));

                            var dspAttention = levelDetector.Process(pcm.AsSpan(0, length));
                            var attention = CombineAttention(dspAttention, cryDetector);
                            if (_role is DeviceRole.Parent)
                            {
                                UpdateAudioLevelPercent(levelDetector.LevelPercent, mediaCts.Token);
                            }

                            if (attention != attentionActive)
                            {
                                attentionActive = attention;
                                playback?.SetAttention(attention);
                            }

                            if (playback is null)
                            {
                                // Локальный playback недоступен (звонок занял устройство): кадр
                                // отбрасывается, но media flow и peer-alive остаются подтверждёнными.
                                if (!audioDegraded)
                                {
                                    PublishDegraded(DisconnectReason.MediaFlowLost);
                                    audioDegraded = true;
                                }

                                if (!mediaFlowing)
                                {
                                    mediaFlowing = true;
                                    Volatile.Write(ref mediaFlowingFlag[0], true);
                                }

                                return false;
                            }

                            var activePlayback = playback;
                            Error? playbackError = null;
                            try
                            {
                                await activePlayback.WriteAsync(pcm.AsMemory(0, length), mediaCts.Token);
                            }
                            catch (OperationCanceledException) when (mediaCts.IsCancellationRequested)
                            {
                                throw;
                            }
                            catch (Exception) when (mediaCts.IsCancellationRequested)
                            {
                                throw new OperationCanceledException(mediaCts.Token);
                            }
                            catch (Exception exception)
                            {
                                playbackError = MapPlaybackFailure(exception);
                            }

                            if (playbackError is not null)
                            {
                                if (!IsRecoverableAudioFailure(playbackError))
                                {
                                    terminalOutcome = AttemptOutcome.TerminalFailure(playbackError);
                                    return false;
                                }

                                playback = null;
                                SetPlaybackActive(false);
                                pendingReleases.Add(ReleasePlaybackAsync(activePlayback));
                                if (!audioDegraded)
                                {
                                    PublishDegraded(DisconnectReason.MediaFlowLost);
                                    audioDegraded = true;
                                }

                                return false;
                            }

                            if (!mediaFlowing)
                            {
                                mediaFlowing = true;
                                Volatile.Write(ref mediaFlowingFlag[0], true);
                                PublishMediaFlowing();
                                audioDegraded = false;
                            }
                            else if (audioDegraded)
                            {
                                PublishMediaFlowing();
                                audioDegraded = false;
                            }

                            return true;
                        }

                        if (received.Current.LostFramesBefore > 0)
                        {
                            // Разрыв RTP-нумерации: in-band FEC-восстановление предыдущего кадра.
                            // Не декодируемый FEC-кадр — пропуск всего кадра без SessionLost.
                            if (TryDecodeFrame(payload.Span, decodeFec: true, fecBuffer) is not { } fecDecoded)
                            {
                                if (terminalOutcome is { } fecTerminal)
                                {
                                    return fecTerminal;
                                }

                                continue;
                            }

                            // FEC-декод успешен: предыдущий кадр восстановлен (F42).
                            Interlocked.Increment(ref _recoveredFrames);

                            if (!await ProcessDecodedPcmAsync(fecBuffer, fecDecoded))
                            {
                                if (terminalOutcome is { } fecProcessTerminal)
                                {
                                    return fecProcessTerminal;
                                }

                                continue;
                            }
                        }

                        if (TryDecodeFrame(payload.Span, decodeFec: false, pcmBuffer) is not { } currentDecoded)
                        {
                            if (terminalOutcome is { } decodeTerminal)
                            {
                                return decodeTerminal;
                            }

                            continue;
                        }

                        if (!await ProcessDecodedPcmAsync(pcmBuffer, currentDecoded))
                        {
                            if (terminalOutcome is { } processTerminal)
                            {
                                return processTerminal;
                            }

                            continue;
                        }
                    }
                }
                catch (OperationCanceledException) when (runToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    return AttemptOutcome.SessionLost(
                        CreateNetworkChangedError(),
                        DisconnectReason.NetworkChanged,
                        mediaFlowing);
                }
                catch (Exception exception)
                {
                    return AttemptOutcome.SessionLost(
                        MapAdapterFailure(exception),
                        DisconnectReason.TransportError,
                        mediaFlowing);
                }
            }
            finally
            {
                try
                {
                    await received.DisposeAsync();
                }
                catch (Exception exception)
                {
                    // F04: ошибка DisposeAsync перечисления (например, после отмены) не должна
                    // подменять исход попытки — TerminalFailure остаётся терминальным.
                    NotifyCleanupFailure(exception);
                }
            }
        }
        finally
        {
            transport.StateChanged -= transportHandler;
            foreach (var pendingRelease in pendingReleases)
            {
                await pendingRelease;
            }

            await ReleasePlaybackAsync(playback);
            if (cryDetector is not null)
            {
                try
                {
                    await cryDetector.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    // Очистка фонового ИИ-детектора не подменяет исход попытки (D14: ошибка
                    // классификатора не роняет сессию); наблюдатель получает тип исключения.
                    NotifyCleanupFailure(exception);
                }
            }
        }
    }

    private CryDetector? CreateCryDetector()
    {
        if (_cryClassifier is null || _role is not DeviceRole.Parent)
        {
            return null;
        }

        return new CryDetector(
            _cryClassifier,
            _crySettings ?? AlwaysEnabledCryDetectionSettings.Instance,
            CurrentSensitivityPreset,
            _timeProvider);
    }

    private AudioSensitivityPreset CurrentSensitivityPreset()
    {
        var loudThresholdDb = _detectionSettings?.Current.LoudThresholdDb
            ?? AudioLevelOptions.DefaultLoudThresholdDb;
        return AudioSensitivityPresets.FromLoudThresholdDb(loudThresholdDb);
    }

    private bool CombineAttention(bool dspAttention, CryDetector? cryDetector)
    {
        if (cryDetector is null
            || !cryDetector.IsReady
            || !(_crySettings?.CryAiEnabled ?? true)
            || !cryDetector.IsAvailable)
        {
            return dspAttention;
        }

        return dspAttention && cryDetector.IsCryConfirmed;
    }

    /// <summary>Источник настроек ИИ по умолчанию: классификатор включён, если тумблер не передан.</summary>
    private sealed class AlwaysEnabledCryDetectionSettings : ICryDetectionSettings
    {
        public static AlwaysEnabledCryDetectionSettings Instance { get; } = new();

        public bool CryAiEnabled => true;
    }

    private async Task<Error?> TrySendSilenceFrameAsync(
        IRealtimeTransportSession transport,
        byte[] pcmBuffer,
        byte[] encodedBuffer,
        CancellationToken token)
    {
        Array.Clear(pcmBuffer);
        int encodedBytes;
        try
        {
            encodedBytes = _codec.Encode(pcmBuffer, encodedBuffer);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return MapAudioFailure(exception);
        }

        if (encodedBytes <= 0 || encodedBytes > encodedBuffer.Length)
        {
            return new Error(
                AudioErrorCodes.AdapterFailed,
                "Кодек вернул Opus-кадр тишины некорректного размера.");
        }

        try
        {
            await transport.SendAudioAsync(encodedBuffer.AsMemory(0, encodedBytes), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (RealtimeTransportClosedException)
        {
            return transport.LastError ?? CreateMediaFlowLostError();
        }
        catch (Exception exception)
        {
            return MapAdapterFailure(exception);
        }

        RecordSentFrame();
        _healthMonitor.MarkMediaFrame();
        return null;
    }

    private async Task FinalizeRunAsync(Error? unexpected)
    {
        // Публикация терминального снимка сериализуется с публикацией Stopping (StopAsync):
        // порядок Starting→Stopping→Stopped и отсутствие событий после terminal (T048 MEDIUM-A).
        await _terminalPublicationGate.WaitAsync();
        try
        {
            FinalizeRunCore(unexpected);
        }
        finally
        {
            _terminalPublicationGate.Release();
        }
    }

    private void FinalizeRunCore(Error? unexpected)
    {
        // Терминальный Stopped не должен показывать тревогу; для Parent+Failed флаг форсируется
        // при построении снимка. Reset вне _sync: AlarmChanged-обработчик сам берёт _sync.
        _parentLossAlarm.Reset();
        CancellationTokenSource? runCts;
        MediaSessionSnapshot? terminalSnapshot = null;
        EventHandler<MediaSessionSnapshot>? handler = null;

        lock (_sync)
        {
            runCts = _runCts;
            _runCts = null;
            _attemptCts = null;
            _transportState = null;
            _captureActive = false;
            _playbackActive = false;
            _mediaAlarmActive = false;
            _healthMonitor.Reset();
            _audioLevelPercent = 0;
            _lastAudioLevelPublishAtUnixMilliseconds = -1;

            if (_session is { } session && !session.IsTerminal)
            {
                if (_stopRequested)
                {
                    if (session.State is MonitoringState.Stopping)
                    {
                        session.MarkStopped();
                    }

                    terminalSnapshot = SetSnapshotLocked(MediaSessionState.Stopped, null);
                }
                else
                {
                    var error = unexpected ?? new Error(
                        MediaSessionErrorCodes.AdapterFailure,
                        "Media-сеанс завершился без явной причины.");
                    if (session.State is MonitoringState.Stopping)
                    {
                        session.MarkStopped();
                    }
                    else
                    {
                        session.MarkFailed(DisconnectReason.TransportError);
                    }

                    terminalSnapshot = SetSnapshotLocked(MediaSessionState.Failed, error);
                }
            }
            else if (_snapshot is { } current && !current.IsTerminal)
            {
                terminalSnapshot = SetSnapshotLocked(
                    _stopRequested ? MediaSessionState.Stopped : MediaSessionState.Failed,
                    _stopRequested ? null : unexpected ?? new Error(
                        MediaSessionErrorCodes.AdapterFailure,
                        "Media-сеанс завершился без явной причины."));
            }

            handler = SnapshotChanged;
        }

        // Разблокируем StartAsync, если запуск так и не дошёл до готовности.
        var startFailure = terminalSnapshot is { State: MediaSessionState.Failed } failed
            ? Result<MediaSessionSnapshot>.Failure(failed.Error!)
            : Result<MediaSessionSnapshot>.Failure(new Error(
                MediaSessionErrorCodes.InvalidState,
                "Запуск media-сеанса завершился до готовности."));
        _startTcs?.TrySetResult(startFailure);

        runCts?.Dispose();

        if (terminalSnapshot is not null)
        {
            handler?.Invoke(this, terminalSnapshot);
        }
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        CancellationTokenSource? attempt;
        lock (_sync)
        {
            if (_disposed || _runTask is null || _runTask.IsCompleted)
            {
                return;
            }

            attempt = _attemptCts;
        }

        try
        {
            attempt?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Попытка уже завершилась и освободила CTS: отменять нечего.
        }
    }

    private void RegisterAttempt(CancellationTokenSource attemptCts)
    {
        lock (_sync)
        {
            _attemptCts = attemptCts;
        }
    }

    private void UnregisterAttempt(CancellationTokenSource attemptCts)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_attemptCts, attemptCts))
            {
                _attemptCts = null;
            }
        }
    }

    private async Task CancelRunAndWaitAsync()
    {
        Task? runTask;
        CancellationTokenSource? runCts;
        lock (_sync)
        {
            _stopRequested = true;
            runTask = _runTask;
            runCts = _runCts;
        }

        CancelQuietly(runCts);

        if (runTask is not null && !runTask.IsCompleted)
        {
            try
            {
                await runTask;
            }
            catch (OperationCanceledException)
            {
                // Отмена запуска — ожидаемое завершение.
            }
        }
    }

    private static void CancelQuietly(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Сеанс уже завершился и освободил CTS: отменять нечего.
        }
    }

    private static async Task CancelAndObserveAsync(CancellationTokenSource cts, Task pending)
    {
        await cts.CancelAsync();
        try
        {
            await pending;
        }
        catch (OperationCanceledException)
        {
            // Ожидание кадра отменено нами — исход сеанса уже определён ошибкой transport/media.
        }
    }

    private void OnHeartbeat(bool[] heartbeatSeen)
    {
        // Обработчик вызывается потоком транспорта: только короткие неблокирующие обновления.
        Volatile.Write(ref heartbeatSeen[0], true);
        _healthMonitor.MarkHeartbeat();
        _parentLossAlarm.ReportPeerAlive();
    }

    private void EvaluateParentAlarm()
    {
        if (Volatile.Read(ref _disposed) || Volatile.Read(ref _stopRequested))
        {
            return;
        }

        if (_role is DeviceRole.Parent)
        {
            _parentLossAlarm.Evaluate();
        }
    }

    private void OnParentAlarmChanged(object? sender, bool raised)
    {
        MediaSessionSnapshot? snapshot = null;
        EventHandler<MediaSessionSnapshot>? handler = null;
        lock (_sync)
        {
            if (_disposed
                || _role is not DeviceRole.Parent
                || _stopRequested
                || _session is null
                || _snapshot is not { } current)
            {
                return;
            }

            // Alarm меняет только флаг в снимке: State/Error/Health остаются прежними, чтобы UI
            // показывал тревогу в текущем состоянии сеанса (MediaFlowing/Degraded/Reconnecting).
            var updated = CreateSnapshotLocked(current.State, current.Error);
            if (updated.ParentAlarmActive == current.ParentAlarmActive)
            {
                return;
            }

            _snapshot = updated;
            snapshot = updated;
            handler = SnapshotChanged;
        }

        if (snapshot is not null)
        {
            handler?.Invoke(this, snapshot);
        }
    }

    private void ActivateMediaAlarm(long attemptGeneration)
    {
        if (_role is not DeviceRole.Parent)
        {
            return;
        }

        MediaSessionSnapshot? snapshot = null;
        EventHandler<MediaSessionSnapshot>? handler = null;
        lock (_sync)
        {
            if (_disposed
                || _stopRequested
                || Volatile.Read(ref _attemptGeneration) != attemptGeneration
                || _session is null
                || _snapshot is not { } current)
            {
                return;
            }

            // Media watchdog текущей попытки: тревога Parent поднимается по media loss независимо
            // от heartbeat (FR-002 007) и публикуется без смены State; state Degraded/Reconnecting
            // увидит флаг в следующих снимках.
            _mediaAlarmActive = true;
            var updated = CreateSnapshotLocked(current.State, current.Error);
            if (updated.ParentAlarmActive == current.ParentAlarmActive)
            {
                return;
            }

            _snapshot = updated;
            snapshot = updated;
            handler = SnapshotChanged;
        }

        if (snapshot is not null)
        {
            handler?.Invoke(this, snapshot);
        }
    }

    private void PublishLiveRefresh()
    {
        MediaSessionSnapshot? snapshot = null;
        EventHandler<MediaSessionSnapshot>? handler = null;
        lock (_sync)
        {
            if (_disposed
                || _stopRequested
                || _session is null
                || _snapshot is not { } current
                || current.IsTerminal)
            {
                return;
            }

            // State/Error не меняются: обновляются только live-производные (telemetry, uptime,
            // health, ParentAlarmActive). Формирование снимка под _sync даёт консистентный набор.
            snapshot = CreateSnapshotLocked(current.State, current.Error);
            _snapshot = snapshot;
            handler = SnapshotChanged;
        }

        if (snapshot is not null)
        {
            handler?.Invoke(this, snapshot);
        }
    }

    private ITimer StartMediaWatchdog(
        TaskCompletionSource<Error> failure,
        bool[] mediaFlowing,
        bool[] heartbeatSeen,
        long attemptGeneration,
        DateTimeOffset connectedAt,
        bool isReconnect)
    {
        var startedAt = _timeProvider.GetUtcNow();
        return _timeProvider.CreateTimer(
            _ => OnMediaWatchdogTick(
                failure,
                mediaFlowing,
                heartbeatSeen,
                attemptGeneration,
                startedAt,
                connectedAt,
                isReconnect),
            null,
            MediaWatchdogPeriod,
            MediaWatchdogPeriod);
    }

    private void OnMediaWatchdogTick(
        TaskCompletionSource<Error> failure,
        bool[] mediaFlowing,
        bool[] heartbeatSeen,
        long attemptGeneration,
        DateTimeOffset startedAt,
        DateTimeOffset connectedAt,
        bool isReconnect)
    {
        if (Volatile.Read(ref _disposed))
        {
            return;
        }

        var now = _timeProvider.GetUtcNow();
        var health = _healthMonitor.Evaluate(_role);

        // Control heartbeat проверяется независимо от media flow (FR-001/FR-002 007): сначала
        // «ни одного heartbeat с начала попытки», затем «heartbeat был, но control-канал потерян».
        // Typed heartbeat_missed отделён от media stall: это разные причины деградации.
        if (!Volatile.Read(ref heartbeatSeen[0]))
        {
            if (now - startedAt >= _healthMonitor.HeartbeatTimeout)
            {
                failure.TrySetResult(CreateHeartbeatMissedError());
            }
        }
        else if (health.Control is SessionChannelState.Lost)
        {
            failure.TrySetResult(CreateHeartbeatMissedError());
        }

        if (_role is DeviceRole.Parent)
        {
            // Локальная тревога Parent не зависит от Child: evaluator использует только TimeProvider.
            _parentLossAlarm.Evaluate();
        }

        if (!Volatile.Read(ref mediaFlowing[0]))
        {
            // Первый аудиокадр ещё не пришёл: если media path не подтвердился за порог, это
            // «signaling поднят, звука нет» — Degraded/Reconnecting (FR-018/FR-021). Проверка
            // отдельная от SessionHealthMonitor, потому что при полном отсутствии кадров media
            // оценивается как Inactive, а не Stalled. Порог отсчитывается от PublishConnected
            // попытки; на reconnect-попытке он увеличен (D2), чтобы медленный старт Child или
            // пересоздание playback не срывали попытку за 2 с.
            var mediaTimeout = isReconnect ? ReconnectFirstFrameTimeout : _healthMonitor.MediaTimeout;
            if (now - connectedAt >= mediaTimeout
                && failure.TrySetResult(new Error(
                    RealtimeTransportErrorCodes.MediaFlowLost,
                    "Media path не подтвердился: первый аудиокадр не пришёл.")))
            {
                ActivateMediaAlarm(attemptGeneration);
            }

            return;
        }

        if (health.Media is AudioFlowState.Stalled
            && failure.TrySetResult(new Error(
                RealtimeTransportErrorCodes.MediaFlowLost,
                "Media flow остановился: аудиокадры не поступают.")))
        {
            ActivateMediaAlarm(attemptGeneration);
        }
    }

    private void PublishAdvertising(bool initial)
    {
        if (!initial)
        {
            return;
        }

        MediaSessionSnapshot? snapshot = null;
        EventHandler<MediaSessionSnapshot>? handler = null;
        lock (_sync)
        {
            if (_disposed || _stopRequested)
            {
                return;
            }

            if (_session is { } session && session.State is MonitoringState.Idle)
            {
                session.BeginAdvertising();
            }

            if (_snapshot?.State is MediaSessionState.Connecting or MediaSessionState.Connected
                or MediaSessionState.MediaFlowing or MediaSessionState.Degraded
                or MediaSessionState.Reconnecting)
            {
                return;
            }

            snapshot = SetSnapshotLocked(MediaSessionState.Advertising, null);
            handler = SnapshotChanged;
        }

        if (snapshot is not null)
        {
            handler?.Invoke(this, snapshot);
        }
    }

    private void PublishDiscovering(bool initial)
    {
        if (!initial)
        {
            return;
        }

        MediaSessionSnapshot? snapshot = null;
        EventHandler<MediaSessionSnapshot>? handler = null;
        lock (_sync)
        {
            if (_disposed || _stopRequested)
            {
                return;
            }

            if (_session is { } session && session.State is MonitoringState.Idle)
            {
                session.BeginDiscovery();
            }

            if (_snapshot?.State is MediaSessionState.Connecting or MediaSessionState.Connected
                or MediaSessionState.MediaFlowing or MediaSessionState.Degraded
                or MediaSessionState.Reconnecting)
            {
                return;
            }

            snapshot = SetSnapshotLocked(MediaSessionState.Discovering, null);
            handler = SnapshotChanged;
        }

        if (snapshot is not null)
        {
            handler?.Invoke(this, snapshot);
        }
    }

    private void PublishChildConnecting()
    {
        PublishTransition(MediaSessionState.Connecting, null, session =>
        {
            if (session.State is MonitoringState.Advertising)
            {
                session.EnterPairing();
            }

            if (session.State is MonitoringState.Pairing)
            {
                session.BeginConnecting();
            }
            else if (session.State is MonitoringState.Reconnecting)
            {
                session.BeginConnecting();
            }
        });
    }

    private void PublishParentConnecting()
    {
        PublishTransition(MediaSessionState.Connecting, null, session =>
        {
            if (session.State is MonitoringState.Discovering)
            {
                session.EnterPairing();
            }

            if (session.State is MonitoringState.Pairing)
            {
                session.BeginConnecting();
            }
            else if (session.State is MonitoringState.Reconnecting)
            {
                session.BeginConnecting();
            }
        });
    }

    private DateTimeOffset PublishConnected()
    {
        // Момент PublishConnected — точка отсчёта ожидания первого кадра (D2): первичная
        // попытка ждёт MediaTimeout, reconnect-попытка — ReconnectFirstFrameTimeout.
        // Флаг фиксирует, что в этом run-е сессия была установлена (D1): последующие ошибки
        // сети/setup в reconnect не должны приводить к terminal Failed.
        var connectedAt = _timeProvider.GetUtcNow();
        _connectedThisRun = true;
        PublishTransition(MediaSessionState.Connected, null, session =>
        {
            if (session.State is MonitoringState.Connecting)
            {
                session.MarkConnected();
            }
        });
        return connectedAt;
    }

    private void PublishMediaFlowing()
    {
        if (_role is DeviceRole.Parent)
        {
            lock (_sync)
            {
                // Media loss alarm снимается восстановленным потоком до публикации MediaFlowing.
                _mediaAlarmActive = false;
            }

            // Reset + ReportPeerAlive: тревога снимается без окна ложного срабатывания —
            // сброшенная история last-alive сразу подтверждается жизнью peer-а (FR-002 007).
            _parentLossAlarm.Reset();
            _parentLossAlarm.ReportPeerAlive();
        }

        PublishTransition(MediaSessionState.MediaFlowing, null, session =>
        {
            if (session.State is MonitoringState.Connected or MonitoringState.Degraded)
            {
                session.MarkMediaFlowing();
            }
        });
    }

    private void PublishDegraded(DisconnectReason reason)
    {
        // MarkDegraded принимает только причины деградации; typed error (например peer_unavailable)
        // сохраняется в снимке Failed при исчерпании попыток, а КА фиксирует транспортную деградацию.
        var degradationReason = reason is DisconnectReason.HeartbeatTimeout or DisconnectReason.MediaFlowLost
            or DisconnectReason.TransportError or DisconnectReason.NetworkChanged or DisconnectReason.PeerClosed
            ? reason
            : DisconnectReason.TransportError;

        PublishTransition(MediaSessionState.Degraded, null, session =>
        {
            if (session.State is MonitoringState.Connected or MonitoringState.MediaFlowing)
            {
                session.MarkDegraded(degradationReason);
            }
        });
    }

    private void PublishReconnecting()
    {
        PublishTransition(MediaSessionState.Reconnecting, null, session =>
        {
            if (session.State is MonitoringState.Degraded)
            {
                session.BeginReconnecting();
            }
        });
    }

    private void FailStartup(Error error)
    {
        PublishTransition(MediaSessionState.Failed, error, session =>
        {
            if (!session.IsTerminal)
            {
                session.MarkFailed(DisconnectReason.ConnectFailed);
            }
        });

        _startTcs?.TrySetResult(Result<MediaSessionSnapshot>.Failure(error));
    }

    private void FailTerminal(Error error)
    {
        PublishTransition(MediaSessionState.Failed, error, session =>
        {
            if (!session.IsTerminal)
            {
                session.MarkFailed(DisconnectReason.MediaFlowLost);
            }
        });

        _startTcs?.TrySetResult(Result<MediaSessionSnapshot>.Failure(error));
    }

    private void FailReconnect(Error error)
    {
        PublishTransition(MediaSessionState.Failed, error, session =>
        {
            if (session.IsTerminal)
            {
                return;
            }

            if (session.State is MonitoringState.Reconnecting)
            {
                session.MarkReconnectFailed(DisconnectReason.ReconnectExhausted);
            }
            else
            {
                session.MarkFailed(DisconnectReason.ReconnectExhausted);
            }
        });
    }

    private void SignalStarted()
    {
        var startTcs = _startTcs;
        if (startTcs is null)
        {
            return;
        }

        var snapshot = Snapshot;
        if (snapshot is not null)
        {
            startTcs.TrySetResult(Result<MediaSessionSnapshot>.Success(snapshot));
        }
    }

    private void PublishTransition(
        MediaSessionState state,
        Error? error,
        Action<MonitoringSession>? domainTransition)
    {
        MediaSessionSnapshot? snapshot = null;
        EventHandler<MediaSessionSnapshot>? handler = null;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (_stopRequested && !IsStopPhaseState(state))
            {
                // Позднее обновление после начала ручной остановки игнорируется: сеанс уже Stopping.
                return;
            }

            if (_session is null)
            {
                return;
            }

            domainTransition?.Invoke(_session);
            snapshot = SetSnapshotLocked(state, error);
            handler = SnapshotChanged;
        }

        if (snapshot is not null)
        {
            handler?.Invoke(this, snapshot);
        }
    }

    private MediaSessionSnapshot? SetSnapshotLocked(MediaSessionState state, Error? error)
    {
        if (_session is null)
        {
            return null;
        }

        var snapshot = CreateSnapshotLocked(state, error);
        if (_snapshot is { } current
            && current.State == state
            && Equals(current.Error, error))
        {
            return null;
        }

        _snapshot = snapshot;
        return snapshot;
    }

    private MediaSessionSnapshot CreateSnapshotLocked(MediaSessionState state, Error? error)
    {
        var health = _session is null ? null : BuildHealthLocked();
        return new MediaSessionSnapshot(
            _role,
            state,
            error,
            _peerFingerprintShort,
            health,
            _session?.Id,
            _session is null ? null : BuildTelemetryLocked(),
            IsParentAlarmActiveLocked(state, error),
            _audioLevelPercent);
    }

    /// <summary>
    /// Записывает уровень звука Parent под тем же lock, что и терминальный снимок: поздний кадр
    /// не должен перезаписать 0 после остановки, освобождения или терминального снимка.
    /// Публикация снимка throttled (~10 Гц), чтобы UI-индикатор обновлялся без ожидания
    /// секундного live-refresh и без события на каждый 20-мс кадр.
    /// </summary>
    private void UpdateAudioLevelPercent(int level, CancellationToken token)
    {
        MediaSessionSnapshot? snapshot = null;
        EventHandler<MediaSessionSnapshot>? handler = null;
        var nowUnixMilliseconds = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_sync)
        {
            if (_disposed
                || _stopRequested
                || token.IsCancellationRequested
                || _snapshot is null
                || _snapshot.IsTerminal)
            {
                return;
            }

            _audioLevelPercent = Math.Clamp(level, 0, 100);
            if (_lastAudioLevelPublishAtUnixMilliseconds >= 0
                && nowUnixMilliseconds - _lastAudioLevelPublishAtUnixMilliseconds
                    < AudioLevelPublishIntervalMilliseconds)
            {
                return;
            }

            _lastAudioLevelPublishAtUnixMilliseconds = nowUnixMilliseconds;
            snapshot = CreateSnapshotLocked(_snapshot.State, _snapshot.Error);
            _snapshot = snapshot;
            handler = SnapshotChanged;
        }

        if (snapshot is not null)
        {
            handler?.Invoke(this, snapshot);
        }
    }

    private static void PruneCompleted(List<Task> pendingTasks)
    {
        for (var index = pendingTasks.Count - 1; index >= 0; index--)
        {
            if (pendingTasks[index].IsCompleted)
            {
                pendingTasks.RemoveAt(index);
            }
        }
    }

    private bool IsParentAlarmActiveLocked(MediaSessionState state, Error? error) =>
        _role is DeviceRole.Parent
        && (_parentLossAlarm.IsRaised
            || _mediaAlarmActive
            || (state is MediaSessionState.Failed && error is not null && IsLossError(error)));

    private MediaSessionTelemetry BuildTelemetryLocked()
    {
        var lastMediaFrameAtMilliseconds = Interlocked.Read(ref _lastMediaFrameAtUnixMilliseconds);
        DateTimeOffset? lastMediaFrameAt = lastMediaFrameAtMilliseconds >= 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(lastMediaFrameAtMilliseconds)
            : null;
        var uptime = _timeProvider.GetUtcNow() - _telemetryStartedAt;
        return new MediaSessionTelemetry(
            Interlocked.Read(ref _sentFrames),
            Interlocked.Read(ref _receivedFrames),
            Volatile.Read(ref _reconnectAttempts),
            uptime < TimeSpan.Zero ? TimeSpan.Zero : uptime,
            lastMediaFrameAt,
            Interlocked.Read(ref _droppedFrames),
            Interlocked.Read(ref _recoveredFrames));
    }

    private void RecordSentFrame()
    {
        Interlocked.Increment(ref _sentFrames);
        RecordMediaFrameTimestamp();
    }

    private void RecordReceivedFrame()
    {
        Interlocked.Increment(ref _receivedFrames);
        RecordMediaFrameTimestamp();
    }

    private void RecordMediaFrameTimestamp() =>
        Interlocked.Exchange(
            ref _lastMediaFrameAtUnixMilliseconds,
            _timeProvider.GetUtcNow().ToUnixTimeMilliseconds());

    private SessionHealth BuildHealthLocked()
    {
        var transportControl = _transportState switch
        {
            RealtimeTransportState.Connected => SessionChannelState.Connected,
            RealtimeTransportState.Failed or RealtimeTransportState.Closed => SessionChannelState.Lost,
            _ => SessionChannelState.Unknown
        };

        // Control-канал оценивается по heartbeat независимо от media flow: heartbeat Degraded/Lost
        // ухудшает health, даже если transport ещё формально Connected. Пока heartbeat не измерялся
        // (Unknown), сохраняется транспортная оценка, чтобы UI не показывал ложную потерю.
        var heartbeat = _healthMonitor.Evaluate(_role);
        var control = transportControl is SessionChannelState.Lost
            ? SessionChannelState.Lost
            : heartbeat.Control switch
            {
                SessionChannelState.Lost => SessionChannelState.Lost,
                SessionChannelState.Degraded => SessionChannelState.Degraded,
                _ => transportControl
            };

        return new SessionHealth(control, heartbeat.Media, _captureActive, _playbackActive);
    }

    private void UpdateTransportState(RealtimeTransportState state)
    {
        lock (_sync)
        {
            _transportState = state;
        }
    }

    private void SetCaptureActive(bool active)
    {
        lock (_sync)
        {
            _captureActive = active;
        }
    }

    private void SetPlaybackActive(bool active)
    {
        lock (_sync)
        {
            _playbackActive = active;
        }
    }

    private static bool IsStopPhaseState(MediaSessionState state) =>
        state is MediaSessionState.Stopping or MediaSessionState.Stopped or MediaSessionState.Failed;

    private static bool IsStoppableState(MonitoringState state) =>
        state is MonitoringState.Discovering or MonitoringState.Advertising or MonitoringState.Pairing
            or MonitoringState.Connecting or MonitoringState.Connected or MonitoringState.MediaFlowing
            or MonitoringState.Degraded or MonitoringState.Reconnecting;

    private static Error CreateNetworkChangedError() => new(
        RealtimeTransportErrorCodes.NetworkUnavailable,
        "Сеть изменилась; media-соединение пересоздаётся.");

    private static Error CreateMediaFlowLostError() => new(
        RealtimeTransportErrorCodes.MediaFlowLost,
        "Media flow потерян.");

    private static Error CreateHeartbeatMissedError() => new(
        RealtimeTransportErrorCodes.HeartbeatMissed,
        "Control heartbeat не поступает: связь с peer потеряна.");

    private static Error CreateReconnectTimeoutError() => new(
        RealtimeTransportErrorCodes.SignalingTimeout,
        "Повторное подключение не завершилось за отведённое время.");

    /// <summary>
    /// Коды, при которых terminal Failed Parent означает потерю peer-а (тревога уместна).
    /// Включает transport/signaling-потери, потери на retry-фазе discovery (Wi-Fi off, resolve,
    /// service_not_found) и закрытие сессии. Отказ доверия (unauthorized_peer/unsupported_version),
    /// локальные audio-сбои и adapter_failure не являются потерей связи и не включают loss-тревогу.
    /// </summary>
    private static bool IsLossError(Error error) =>
        error.Code is RealtimeTransportErrorCodes.PeerUnavailable
            or RealtimeTransportErrorCodes.SignalingTimeout
            or RealtimeTransportErrorCodes.HeartbeatMissed
            or RealtimeTransportErrorCodes.MediaFlowLost
            or RealtimeTransportErrorCodes.MediaPathAbsent
            or RealtimeTransportErrorCodes.NetworkUnavailable
            or RealtimeTransportErrorCodes.TlsFailure
            or RealtimeTransportErrorCodes.SessionClosed
            or DiscoveryErrorCodes.WifiUnavailable
            or DiscoveryErrorCodes.ResolveFailed
            or DiscoveryErrorCodes.ServiceNotFound;

    /// <summary>
    /// Peer-level отказ Accept, после которого listener-сессия остаётся пригодной для повтора:
    /// недоверенный peer, TLS/malformed handshake, таймаут ожидания (T007a).
    /// </summary>
    private static bool IsTransientPeerRejection(Error error) =>
        error.Code is RealtimeTransportErrorCodes.UnauthorizedPeer
            or RealtimeTransportErrorCodes.TlsFailure
            or RealtimeTransportErrorCodes.SignalingTimeout;

    /// <summary>
    /// Peer-level отказ connect для discovered candidate: rogue/silent mDNS peer не должен
    /// терминально срывать старт; пробуем следующий candidate (T007a).
    /// </summary>
    private static bool IsTransientConnectRejection(Error error) =>
        error.Code is RealtimeTransportErrorCodes.PeerUnavailable
            or RealtimeTransportErrorCodes.TlsFailure
            or RealtimeTransportErrorCodes.UnauthorizedPeer
            or RealtimeTransportErrorCodes.SignalingTimeout
            or RealtimeTransportErrorCodes.MediaPathAbsent
            or RealtimeTransportErrorCodes.MediaFlowLost;

    /// <summary>
    /// Ошибки setup, означающие потерю локальной сети (а не отказ peer-а/policy): такие попытки
    /// не расходуют MaxAttempts, а ждут восстановления connectivity (T053).
    /// </summary>
    private static bool IsNetworkLossError(Error error) =>
        error.Code is RealtimeTransportErrorCodes.NetworkUnavailable
            or DiscoveryErrorCodes.WifiUnavailable;

    private static Error CreateNetworkWaitTimeoutError() => new(
        RealtimeTransportErrorCodes.NetworkUnavailable,
        "Сеть недоступна дольше допустимого: не удалось дождаться восстановления подключения.");

    private async Task<bool> IsLanNetworkAvailableAsync(CancellationToken cancellationToken)
    {
        var snapshot = await _connectivity.GetSnapshotAsync(cancellationToken);
        return snapshot.IsSuccess && snapshot.Value.HasLanNetwork;
    }

    private async Task<bool> WaitForLanNetworkAsync(
        CancellationToken runToken,
        bool publishReconnecting,
        bool waitUntilNetwork = false)
    {
        if (publishReconnecting)
        {
            // UI должен видеть «переподключаемся», а не зависший MediaFlowing; для первичного
            // запуска молчим, чтобы не публиковать промежуточные состояния до Advertising.
            PublishDegraded(DisconnectReason.NetworkChanged);
            PublishReconnecting();
        }

        // waitUntilNetwork (D1, F12): установленная сессия ждёт сеть бесконечно (поллинг
        // NetworkWaitPollPeriod), не уходя в terminal Failed по NetworkWaitTimeout.
        var deadline = _timeProvider.GetUtcNow() + NetworkWaitTimeout;
        while (waitUntilNetwork || _timeProvider.GetUtcNow() < deadline)
        {
            await Task.Delay(NetworkWaitPollPeriod, _timeProvider, runToken);
            if (await IsLanNetworkAvailableAsync(runToken))
            {
                return true;
            }
        }

        return false;
    }

    private void FailUnrecoveredNetwork(int retryIndex)
    {
        var error = CreateNetworkWaitTimeoutError();
        if (retryIndex == 0)
        {
            FailStartup(error);
            return;
        }

        PublishDegraded(DisconnectReason.NetworkChanged);
        PublishReconnecting();
        FailReconnect(error);
    }

    /// <summary>
    /// Локальные audio-отказы, которые можно пережить без разрыва сессии: устройство занято
    /// звонком/другим приложением и освободится позже. Сетевые и контрактные ошибки сюда не входят.
    /// </summary>
    private static bool IsRecoverableAudioFailure(Error error) =>
        error.Code is AudioErrorCodes.CaptureUnavailable
            or AudioErrorCodes.PlaybackUnavailable
            or AudioErrorCodes.AdapterFailed;

    private static bool IsDeviceAudioFailure(Error error) =>
        error.Code is AudioErrorCodes.CaptureUnavailable
            or AudioErrorCodes.PlaybackUnavailable
            or AudioErrorCodes.BufferUnavailable
            or AudioErrorCodes.AdapterFailed;

    private static Error MapAdapterFailure(Exception exception) => exception switch
    {
        TimeoutException => new Error(
            RealtimeTransportErrorCodes.SignalingTimeout,
            "Операция media-тракта не уложилась в отведённое время."),
        InvalidSessionTransitionException or InvalidOperationException or ArgumentException => new Error(
            MediaSessionErrorCodes.AdapterFailure,
            "Нарушен контракт media-адаптера."),
        _ => new Error(
            MediaSessionErrorCodes.AdapterFailure,
            "Media-адаптер завершился ошибкой.")
    };

    private static Error MapAudioFailure(Exception exception) => exception switch
    {
        TimeoutException => new Error(
            AudioErrorCodes.AdapterFailed,
            "Аудиоадаптер не уложился в отведённое время."),
        _ => new Error(
            AudioErrorCodes.AdapterFailed,
            "Аудиоадаптер завершился ошибкой.")
    };

    private static Error MapCaptureFailure(Exception exception) => exception switch
    {
        IOException => new Error(
            AudioErrorCodes.CaptureUnavailable,
            "Захват микрофона прерван ошибкой аудиоустройства."),
        ArgumentException => new Error(
            AudioErrorCodes.InvalidState,
            "Нарушен контракт захвата микрофона."),
        _ => new Error(
            AudioErrorCodes.AdapterFailed,
            "Захват микрофона завершился ошибкой.")
    };

    private static Error MapPlaybackFailure(Exception exception) => exception switch
    {
        IOException => new Error(
            AudioErrorCodes.PlaybackUnavailable,
            "Воспроизведение прервано ошибкой аудиоустройства."),
        ObjectDisposedException => new Error(
            AudioErrorCodes.InvalidState,
            "Воспроизведение остановлено до записи кадра."),
        ArgumentException => new Error(
            AudioErrorCodes.InvalidState,
            "Нарушен контракт воспроизведения."),
        _ => new Error(
            AudioErrorCodes.AdapterFailed,
            "Воспроизведение завершилось ошибкой.")
    };

    private static DisconnectReason ReasonFromError(Error error) => error.Code switch
    {
        RealtimeTransportErrorCodes.NetworkUnavailable => DisconnectReason.NetworkChanged,
        RealtimeTransportErrorCodes.MediaFlowLost => DisconnectReason.MediaFlowLost,
        RealtimeTransportErrorCodes.HeartbeatMissed => DisconnectReason.HeartbeatTimeout,
        RealtimeTransportErrorCodes.MediaPathAbsent => DisconnectReason.MediaFlowLost,
        RealtimeTransportErrorCodes.SessionClosed => DisconnectReason.PeerClosed,
        RealtimeTransportErrorCodes.PeerUnavailable => DisconnectReason.ConnectFailed,
        RealtimeTransportErrorCodes.SignalingTimeout => DisconnectReason.ConnectFailed,
        RealtimeTransportErrorCodes.TlsFailure => DisconnectReason.ConnectFailed,
        RealtimeTransportErrorCodes.UnauthorizedPeer => DisconnectReason.ConnectFailed,
        RealtimeTransportErrorCodes.UnsupportedVersion => DisconnectReason.ConnectFailed,
        RealtimeTransportErrorCodes.InvalidState => DisconnectReason.TransportError,
        AudioErrorCodes.CapturePermissionDenied => DisconnectReason.MediaFlowLost,
        AudioErrorCodes.CaptureUnavailable => DisconnectReason.MediaFlowLost,
        AudioErrorCodes.PlaybackUnavailable => DisconnectReason.MediaFlowLost,
        AudioErrorCodes.AdapterFailed => DisconnectReason.MediaFlowLost,
        AudioErrorCodes.BufferUnavailable => DisconnectReason.MediaFlowLost,
        AudioErrorCodes.InvalidState => DisconnectReason.MediaFlowLost,
        DiscoveryErrorCodes.WifiUnavailable => DisconnectReason.NetworkChanged,
        DiscoveryErrorCodes.ServiceNotFound => DisconnectReason.ConnectFailed,
        DiscoveryErrorCodes.ResolveFailed => DisconnectReason.ConnectFailed,
        DiscoveryErrorCodes.PermissionDenied => DisconnectReason.ConnectFailed,
        DiscoveryErrorCodes.NsdUnavailable => DisconnectReason.ConnectFailed,
        DiscoveryErrorCodes.InvalidTxt => DisconnectReason.ConnectFailed,
        _ => DisconnectReason.TransportError
    };

    private async Task ReleaseCaptureAsync(IAudioCaptureSession? session)
    {
        if (session is null)
        {
            return;
        }

        await TryStopAsync(session.StopAsync);
        await ReleaseAsync(session);
    }

    private async Task ReleasePlaybackAsync(IAudioPlaybackSession? session)
    {
        if (session is null)
        {
            return;
        }

        await TryStopAsync(session.StopAsync);
        await ReleaseAsync(session);
    }

    private async Task ReleaseDiscoveryAsync(IPeerDiscoverySession? session)
    {
        if (session is null)
        {
            return;
        }

        await TryStopAsync(session.StopAsync);
        await ReleaseAsync(session);
    }

    private async Task ReleaseAdvertiserAsync(IPeerAdvertiserSession? session)
    {
        if (session is null)
        {
            return;
        }

        await TryStopAsync(session.StopAsync);
        await ReleaseAsync(session);
    }

    private async Task ReleaseTransportAsync(IRealtimeTransportSession? session)
    {
        if (session is null)
        {
            return;
        }

        try
        {
            await session.CloseAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            // Закрытие best-effort: ниже DisposeAsync обязан освободить ресурсы сессии.
            NotifyCleanupFailure(exception);
        }

        await ReleaseAsync(session);
    }

    private async Task ReleaseListenerAsync(IRealtimeTransportListenerSession? session) =>
        await ReleaseAsync(session);

    private async Task TryStopAsync(Func<CancellationToken, Task> stop)
    {
        try
        {
            await stop(CancellationToken.None);
        }
        catch (Exception exception)
        {
            // Stop — best-effort: DisposeAsync ниже обязан освободить ресурсы сеанса. Application
            // не логирует (нет ILogger); наблюдатель очистки получает исключение для безопасного
            // лога типа на стороне composition root.
            NotifyCleanupFailure(exception);
        }
    }

    private async Task ReleaseAsync(IAsyncDisposable? resource)
    {
        if (resource is null)
        {
            return;
        }

        try
        {
            await resource.DisposeAsync();
        }
        catch (Exception exception)
        {
            // Освобождение best-effort: сбой одного Dispose не должен блокировать освобождение
            // остальных ресурсов сеанса. Contract DisposeAsync адаптеров не предполагает исключений;
            // наблюдатель очистки получает исключение для безопасного лога типа.
            NotifyCleanupFailure(exception);
        }
    }

    private void NotifyCleanupFailure(Exception exception)
    {
        var observer = _cleanupFailureObserver;
        if (observer is null)
        {
            return;
        }

        try
        {
            observer(exception);
        }
        catch (Exception)
        {
            // Наблюдатель диагностики не должен ломать очистку ресурсов сеанса.
        }
    }

    private enum AttemptKind
    {
        Canceled,
        Stale,
        SetupFailure,
        TerminalFailure,
        SessionLost
    }

    private readonly record struct AttemptOutcome(
        AttemptKind Kind,
        Error? Error,
        DisconnectReason Reason,
        bool MediaFlowing)
    {
        public static AttemptOutcome Canceled => new(AttemptKind.Canceled, null, DisconnectReason.ManualStop, false);

        public static AttemptOutcome Stale => new(AttemptKind.Stale, null, DisconnectReason.NetworkChanged, false);

        public static AttemptOutcome SetupFailure(Error error) =>
            new(AttemptKind.SetupFailure, error, DisconnectReason.ConnectFailed, false);

        public static AttemptOutcome TerminalFailure(Error error) =>
            new(AttemptKind.TerminalFailure, error, DisconnectReason.MediaFlowLost, false);

        public static AttemptOutcome SessionLost(Error error, DisconnectReason reason, bool mediaFlowing) =>
            new(AttemptKind.SessionLost, error, reason, mediaFlowing);
    }
}
