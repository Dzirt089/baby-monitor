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
public sealed partial class MonitoringMediaCoordinator : IDisposable, IAsyncDisposable
{
    private const int ShortFingerprintLength = 8;
    private const int Sha256HexLength = 64;

    private const int MaxPeerAcceptAttempts = 5;
    private const int MaxPeerConnectCandidates = 5;

    private static readonly TimeSpan AlarmWatchdogPeriod = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LiveSnapshotRefreshPeriod = TimeSpan.FromSeconds(1);

    /// <summary>Сколько гейт передачи Child удерживается открытым после последнего подтверждения плача.</summary>
    private static readonly TimeSpan CryTransmitHoldDuration = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Максимальный возраст последнего CryState Child для подтверждения attention (M11):
    /// устаревший сигнал не подтверждает голос/плач; на обнаружение обрыва сессии не влияет.
    /// </summary>
    private static readonly TimeSpan ChildCryStateFreshTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Допуск ожидаемой паузы Child на закрытом гейте передачи по ИИ плача (v0.7.11):
    /// выровнен с heartbeat-таймаутом, чтобы фоновая заминка capture не рвала сессию, но
    /// реальная остановка захвата всё ещё приводила к срабатыванию watchdog после окна.
    /// </summary>
    private static readonly TimeSpan ChildGatePauseFreshTimeout = TimeSpan.FromSeconds(15);
    private const int AudioLevelPublishIntervalMilliseconds = 100;
    private static readonly TimeSpan PeerRetryPause = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan PeerCandidateWaitTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>Верхняя граница ожидания публикации Starting в Stop (защита от блокирующего подписчика).</summary>
    private static readonly TimeSpan StartupPublicationTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Верхняя граница доставки Stopping/Failed/Stopped подписчикам: подписчик, не вернувший
    /// управление, не должен вешать StopAsync/DisposeAsync и reconnect/media-цикл.
    /// </summary>
    private static readonly TimeSpan StopPhaseDeliveryTimeout = TimeSpan.FromSeconds(1);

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

    /// <summary>
    /// Последовательная очередь доставки stop/terminal-снимков (Stopping → Stopped/Failed):
    /// каждый следующий delivery task ждёт завершения предыдущего, поэтому подписчики не
    /// вызываются параллельно и порядок сохраняется; StopAsync/DisposeAsync ждут не дольше
    /// <see cref="StopPhaseDeliveryTimeout"/>, а хвост очереди продолжает работу в фоне.
    /// </summary>
    private readonly object _stopPhaseDeliverySync = new();
    private Task _stopPhaseDeliveryTail = Task.CompletedTask;

    /// <summary>true — доставка терминального (Stopped/Failed) снимка уже началась.</summary>
    private bool _stopPhaseTerminalDeliveryStarted;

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
    private readonly MediaSessionTelemetryState _telemetry;

    private MediaSessionSnapshot? _snapshot;
    private MonitoringSession? _session;
    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _attemptCts;
    private Task? _runTask;
    private TaskCompletionSource<Result<MediaSessionSnapshot>>? _startTcs;
    private int _startWaiterCount;
    private TaskCompletionSource? _startingPublicationGate;
    private bool _stopRequested;
    private bool _disposed;
    private RealtimeTransportState? _transportState;
    private bool _captureActive;
    private bool _playbackActive;
    private bool _mediaAlarmActive;
    private long _attemptGeneration;
    private int _audioLevelPercent;
    private CryAiDiagnostics? _cryAiDiagnostics;
    private bool _attentionActive;
    private AudioDetectionSettingsSnapshot? _peerConfirmedSettings;
    private bool _childCryActive;
    private bool _childCryConfirmed;
    private bool _childCryStateReceived;
    private DateTimeOffset? _lastChildCryStateAt;
    private CryAiDiagnosticsState? _childCryStatus;
    private AudioDetectionSettingsSnapshot? _childAppliedSettings;
    private bool _childTransmitGateOpen;
    private bool _childTransmitPaused;
    private DateTimeOffset? _lastChildTransmitPausedAt;
    private long _controlStateVersion;
    private long _publishedControlStateVersion;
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
        _telemetry = new MediaSessionTelemetryState(timeProvider);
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
    /// Актуальность снимка проверяется перед каждым подписчиком; между проверкой и вызовом
    /// подписчика возможна узкая гонка с параллельной Stop-публикацией — снимок трактуется как
    /// состояние на момент публикации.
    /// </summary>
    public event EventHandler<MediaSessionSnapshot>? SnapshotChanged;

    /// <summary>
    /// Запускает media-сеанс. Успех возвращается, когда Child начал advertising (listener запущен,
    /// сервис опубликован) либо Parent начал discovery; дальнейший прогресс наблюдается через
    /// <see cref="SnapshotChanged"/>. Повторный Start во время активного сеанса идемпотентен.
    /// </summary>
    /// <param name="cancellationToken">
    /// Отмена ожидания готовности; если других ожидающих StartAsync нет, отмена останавливает
    /// запущенный сеанс.
    /// </param>
    /// <returns>Снимок готовности либо типизированная ошибка.</returns>
    /// <exception cref="OperationCanceledException">Ожидание запуска отменено вызывающим кодом.</exception>
    public async Task<Result<MediaSessionSnapshot>> StartAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource<Result<MediaSessionSnapshot>> startTcs;
        MediaSessionSnapshot? startingSnapshot = null;
        SnapshotDispatcher? startingHandler = null;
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
                if (_stopRequested
                    || _snapshot is { State: MediaSessionState.Stopping }
                    || _snapshot is { IsTerminal: true })
                {
                    return Result<MediaSessionSnapshot>.Failure(new Error(
                        MediaSessionErrorCodes.InvalidState,
                        "Media-сеанс останавливается или завершён; дождитесь состояния Stopped."));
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
                _stopPhaseTerminalDeliveryStarted = false;
                _healthMonitor.Reset();
                _transportState = null;
                _captureActive = false;
                _playbackActive = false;
                _mediaAlarmActive = false;
                _telemetry.Reset(_timeProvider.GetUtcNow());
                _audioLevelPercent = 0;
                _cryAiDiagnostics = null;
                _attentionActive = false;
                _peerConfirmedSettings = null;
                _childCryActive = false;
                _childCryConfirmed = false;
                _childCryStateReceived = false;
                _lastChildCryStateAt = null;
                _childCryStatus = null;
                _childAppliedSettings = null;
                _childTransmitGateOpen = false;
                ResetChildTransmitPauseLocked();
                _controlStateVersion++;
                _lastAudioLevelPublishAtUnixMilliseconds = -1;
                _session = MonitoringSession.Create(Guid.NewGuid().ToString("N"), _role, _timeProvider);
                startTcs = new TaskCompletionSource<Result<MediaSessionSnapshot>>(
                    TaskCreationOptions.RunContinuationsAsynchronously);
                _startTcs = startTcs;
                _runCts = new CancellationTokenSource();
                var runToken = _runCts.Token;
                startingSnapshot = SetSnapshotLocked(MediaSessionState.Starting, null);
                startingHandler = CaptureSnapshotDispatcher();
                _startWaiterCount = 0;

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

            _startWaiterCount++;
        }

        var waiterReleased = false;
        try
        {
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
                // Отмена ожидания одним вызывающим не должна отменять общий запуск, пока на него
                // ждут другие; сеанс останавливаем, только когда ожидающих не осталось.
                waiterReleased = true;
                if (ReleaseStartWaiter(startTcs, stopWhenLast: true, out var runCts, out var runTask))
                {
                    await CancelRunAndWaitAsync(runCts, runTask);
                }

                throw;
            }
        }
        finally
        {
            if (!waiterReleased)
            {
                ReleaseStartWaiter(startTcs, stopWhenLast: false, out _, out _);
            }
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
        SnapshotDispatcher? stoppingHandler = null;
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

                if (_session is { } session && !session.IsTerminal)
                {
                    EnsureSessionRoleStateForStopLocked(session);
                    if (IsStoppableState(session.State))
                    {
                        session.BeginStopping();
                    }
                }

                // Остановка снимает live-индикаторы: в Stopping/Stopped не должно оставаться
                // последнего уровня звука, кри-диагностики и состояния доставки настроек Child.
                _audioLevelPercent = 0;
                _cryAiDiagnostics = null;
                _attentionActive = false;
                _peerConfirmedSettings = null;
                _childCryActive = false;
                _childCryConfirmed = false;
                _childCryStateReceived = false;
                _lastChildCryStateAt = null;
                _childCryStatus = null;
                _childAppliedSettings = null;
                _childTransmitGateOpen = false;
                ResetChildTransmitPauseLocked();
                _controlStateVersion++;
                _lastAudioLevelPublishAtUnixMilliseconds = -1;
                stoppingSnapshot = SetSnapshotLocked(MediaSessionState.Stopping, null);
                stoppingHandler = CaptureSnapshotDispatcher();
            }

            runTask = _runTask;
            runCts = _runCts;
            startingGate = _startingPublicationGate;
        }

        if (!alreadyTerminal)
        {
            // T048 (MEDIUM-A/B PR #26): гейт берём ДО отмены run, иначе RunAsync успевает
            // опубликовать terminal раньше Stopping. Под тем же гейтом публикуется Stopping
            // и сериализуются live-снимки; по TimeProvider-таймауту gate принудительно
            // открывается, чтобы Stop оставался bounded даже при подписчике, который не вернул
            // управление (нарушение контракта SnapshotChanged).
            bool gateAcquired;
            try
            {
                using var gateWaitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var gateWaitTask = _terminalPublicationGate.WaitAsync(gateWaitCts.Token);
                gateAcquired = await WaitGateTaskWithTimeoutAsync(
                    _terminalPublicationGate,
                    gateWaitTask,
                    gateWaitCts,
                    StartupPublicationTimeout,
                    cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Отмена ожидания гейта не должна оставлять сеанс в Stopping: отменяем run.
                CancelQuietly(runCts);
                throw;
            }

            var publishStopping = false;
            Task? stoppingDeliveryTask = null;
            try
            {
                CancelQuietly(runCts);
                if (startingGate is not null)
                {
                    await AwaitStartingPublicationOrForceAsync(startingGate, cancellationToken);
                }

                lock (_sync)
                {
                    // RunAsync мог терминально завершиться (например, отменённый init): stale
                    // Stopping после terminal не публикуем.
                    publishStopping = stoppingSnapshot is not null
                        && _snapshot is { IsTerminal: false };
                }

                if (publishStopping && stoppingHandler is not null)
                {
                    // Ставим Stopping в последовательную очередь до освобождения terminal-гейта,
                    // чтобы Finalize не мог поставить/доставить Stopped раньше Stopping; сам вызов
                    // подписчика выполняется вне _terminalPublicationGate.
                    stoppingDeliveryTask = EnqueueStopPhaseDelivery(stoppingSnapshot!, stoppingHandler);
                }
            }
            finally
            {
                if (gateAcquired)
                {
                    _terminalPublicationGate.Release();
                }
            }

            if (stoppingDeliveryTask is not null)
            {
                // Доставка вне _terminalPublicationGate: блокирующийся подписчик не вешает Stop.
                await WaitForStopPhaseDeliveryAsync(stoppingDeliveryTask);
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
                    await FailUnrecoveredNetwork(retryIndex);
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
                _telemetry.RecordReconnectAttempt();
            }

            // Первичной считается только попытка до установления сессии: после сети
            // established-сессия обязана идти как reconnect с setup timeout и isReconnect=true.
            var initialAttempt = !established && retryIndex == 0;
            var outcome = _role is DeviceRole.Child
                ? await RunChildAttemptAsync(runToken, initialAttempt)
                : await RunParentAttemptAsync(runToken, initialAttempt);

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
                await FailTerminal(outcome.Error!);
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
                        await FailUnrecoveredNetwork(retryIndex);
                        return;
                    }

                    retryIndex = 0;
                    continue;
                }

                if (retryIndex == 0 && !established)
                {
                    await FailStartup(outcome.Error!);
                    return;
                }

                // M03: SetupFailure установленной сессии (в т.ч. после PublishConnected, когда
                // доменное состояние уже Connected) — не терминальный отказ: до backoff/повтора
                // публикуем Degraded и Reconnecting, синхронизируя снимок и доменное состояние.
                PublishDegraded(outcome.Reason);
                PublishReconnecting();

                retryIndex++;
                if (!established && !_reconnectPolicy.CanAttempt(retryIndex))
                {
                    await FailReconnect(outcome.Error!);
                    return;
                }

                continue;
            }

            networkLossRetries = 0;

            // Сессия установилась (transport Connected) и потеряна — включая случай, когда первый
            // аудиокадр так и не пришёл (first-frame watchdog): это может быть сетевой media path,
            // поэтому применяем reconnect, а не терминальный Failed на первой же попытке.
            PublishDegraded(outcome.Reason);
            PublishReconnecting();
            retryIndex = outcome.MediaFlowing ? 1 : retryIndex + 1;
            if (!established && !_reconnectPolicy.CanAttempt(retryIndex))
            {
                await FailReconnect(outcome.Error!);
                return;
            }
        }
    }
}
