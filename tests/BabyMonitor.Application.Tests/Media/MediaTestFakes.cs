using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Connectivity;
using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Управляемое время с ручными таймерами: Task.Delay(delay, timeProvider, ct) и таймеры
/// координатора срабатывают только при <see cref="Advance"/>, поэтому reconnect-тесты детерминированы
/// и не спят реальное время.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly object _sync = new();
    private readonly List<ManualTimer> _timers = new();
    private DateTimeOffset _now = new(2026, 11, 8, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow()
    {
        lock (_sync)
        {
            return _now;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);

        var timer = new ManualTimer(this, callback, state, dueTime, period);
        lock (_sync)
        {
            timer.ScheduleLocked(_now);
            _timers.Add(timer);
        }

        return timer;
    }

    /// <summary>Хук после callback таймера (гонки Release/таймаут в тестах).</summary>
    public Action<TimeSpan>? AfterTimerCallback { get; set; }

    /// <summary>Продвигает управляемое время и выполняет все наступившие таймеры.</summary>
    public void Advance(TimeSpan delta)
    {
        DateTimeOffset now;
        lock (_sync)
        {
            _now += delta;
            now = _now;
        }

        while (true)
        {
            ManualTimer? due;
            lock (_sync)
            {
                due = _timers.FirstOrDefault(timer => timer.IsDueLocked(now));
            }

            if (due is null)
            {
                TestSignalHub.Notify();
                return;
            }

            due.Fire(now);
            TestSignalHub.Notify();
        }
    }

    /// <summary>Количество запланированных, ещё не сработавших таймеров.</summary>
    public int PendingTimerCount
    {
        get
        {
            lock (_sync)
            {
                return _timers.Count;
            }
        }
    }

    internal object Sync => _sync;

    internal DateTimeOffset NowLocked => _now;

    internal void RemoveLocked(ManualTimer timer) => _timers.Remove(timer);

    internal sealed class ManualTimer : ITimer
    {
        private readonly ManualTimeProvider _owner;
        private readonly TimerCallback _callback;
        private readonly object? _state;
        private readonly TimeSpan _dueTime;
        private TimeSpan _period;
        private DateTimeOffset? _dueAt;
        private bool _disposed;

        public ManualTimer(
            ManualTimeProvider owner,
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period)
        {
            _owner = owner;
            _callback = callback;
            _state = state;
            _dueTime = dueTime;
            _period = period;
        }

        internal void ScheduleLocked(DateTimeOffset now) =>
            _dueAt = _dueTime == Timeout.InfiniteTimeSpan
                ? null
                : now + (_dueTime < TimeSpan.Zero ? TimeSpan.Zero : _dueTime);

        internal bool IsDueLocked(DateTimeOffset now) =>
            !_disposed && _dueAt is { } due && due <= now;

        internal void Fire(DateTimeOffset now)
        {
            TimerCallback callback;
            object? state;
            lock (_owner.Sync)
            {
                if (_disposed)
                {
                    return;
                }

                if (_period > TimeSpan.Zero)
                {
                    _dueAt = now + _period;
                }
                else
                {
                    _disposed = true;
                    _owner.RemoveLocked(this);
                }

                callback = _callback;
                state = _state;
            }

            callback(state);
            _owner.AfterTimerCallback?.Invoke(_dueTime);
        }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_owner.Sync)
            {
                if (_disposed)
                {
                    return false;
                }

                _period = period;
                _dueAt = dueTime == Timeout.InfiniteTimeSpan ? null : _owner.NowLocked + dueTime;
                return true;
            }
        }

        public void Dispose()
        {
            lock (_owner.Sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _owner.RemoveLocked(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Fake IPeerDiscovery: отдаёт новые сессии и позволяет добавить обнаруженный peer.</summary>
internal sealed class FakePeerDiscovery : IPeerDiscovery
{
    private readonly object _sync = new();
    private TaskCompletionSource<int> _startSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int StartCalls { get; private set; }

    public Error? StartError { get; set; }

    /// <summary>Peer, автоматически добавляемый в каждую новую discovery-сессию (retry-тесты).</summary>
    public DiscoveredPeer? AutoPeer { get; set; }

    public List<FakePeerDiscoverySession> Sessions { get; } = new();

    public FakePeerDiscoverySession? LastSession { get; private set; }

    public Task<Result<IPeerDiscoverySession>> StartAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource<int> signal;
        FakePeerDiscoverySession? session = null;
        Error? error;
        lock (_sync)
        {
            StartCalls++;
            error = StartError;
            if (error is null)
            {
                session = new FakePeerDiscoverySession();
                if (AutoPeer is { } autoPeer)
                {
                    session.AddPeer(autoPeer);
                }

                LastSession = session;
                Sessions.Add(session);
            }

            signal = _startSignal;
            _startSignal = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        signal.TrySetResult(StartCalls);

        return error is null
            ? Task.FromResult(Result<IPeerDiscoverySession>.Success(session!))
            : Task.FromResult(Result<IPeerDiscoverySession>.Failure(error));
    }

    public async Task WaitForStartAsync(int callNumber)
    {
        while (true)
        {
            Task signal;
            lock (_sync)
            {
                if (StartCalls >= callNumber)
                {
                    return;
                }

                signal = _startSignal.Task;
            }

            await signal.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }
}

/// <summary>Одна discovery-сессия: канал обнаруженных peer-ов и учёт Stop/Dispose.</summary>
internal sealed class FakePeerDiscoverySession : IPeerDiscoverySession
{
    private readonly Channel<DiscoveredPeer> _peers = Channel.CreateUnbounded<DiscoveredPeer>();

    public PeerDiscoveryState State { get; private set; } = PeerDiscoveryState.Discovering;

    public Error? LastError { get; private set; }

    public event EventHandler<PeerDiscoveryStateChangedEventArgs>? StateChanged;

    public int StopCalls { get; private set; }

    public int DisposeCalls { get; private set; }

    /// <summary>Исключение, которое enumerator бросает на следующем MoveNext после выдачи peer-а.</summary>
    public Exception? EnumerationException { get; set; }

    /// <summary>Исключение, которое бросает DisposeAsync (проверка наблюдателя cleanup).</summary>
    public Exception? DisposeException { get; set; }

    /// <summary>Исключение при освобождении async-итератора DiscoverPeersAsync.</summary>
    public Exception? EnumeratorDisposeException { get; set; }

    public void AddPeer(DiscoveredPeer peer)
    {
        _peers.Writer.TryWrite(peer);
        TestSignalHub.Notify();
    }

    public async IAsyncEnumerable<DiscoveredPeer> DiscoverPeersAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var peer in _peers.Reader.ReadAllAsync(cancellationToken))
            {
                yield return peer;
                if (EnumerationException is { } failure)
                {
                    throw failure;
                }
            }
        }
        finally
        {
            if (EnumeratorDisposeException is { } failure)
            {
                throw failure;
            }
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        StopCalls++;
        State = PeerDiscoveryState.Stopped;
        _peers.Writer.TryComplete();
        StateChanged?.Invoke(this, new PeerDiscoveryStateChangedEventArgs(PeerDiscoveryState.Stopped));
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        _peers.Writer.TryComplete();
        if (DisposeException is { } failure)
        {
            throw failure;
        }

        return ValueTask.CompletedTask;
    }

    public void Fail(Error error)
    {
        LastError = error;
        State = PeerDiscoveryState.Failed;
        StateChanged?.Invoke(this, new PeerDiscoveryStateChangedEventArgs(PeerDiscoveryState.Failed, error));
    }
}

/// <summary>Fake IPeerAdvertiser: фиксирует advertisement и освобождение сессии.</summary>
internal sealed class FakePeerAdvertiser : IPeerAdvertiser
{
    public int StartCalls { get; private set; }

    public PeerAdvertisement? LastAdvertisement { get; private set; }

    public Error? StartError { get; set; }

    private readonly Queue<Error> _startFailures = new();

    public FakePeerAdvertiserSession? LastSession { get; private set; }

    /// <summary>Ставит ошибку для следующего StartAsync (после неё StartError/успех снова действуют).</summary>
    public void EnqueueStartFailure(Error error) => _startFailures.Enqueue(error);

    public Task<Result<IPeerAdvertiserSession>> StartAsync(
        PeerAdvertisement advertisement,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(advertisement);
        StartCalls++;
        LastAdvertisement = advertisement;
        Error? failure = _startFailures.Count > 0 ? _startFailures.Dequeue() : StartError;
        if (failure is not null)
        {
            return Task.FromResult(Result<IPeerAdvertiserSession>.Failure(failure));
        }

        LastSession = new FakePeerAdvertiserSession();
        return Task.FromResult(Result<IPeerAdvertiserSession>.Success(LastSession));
    }
}

/// <summary>Одна advertise-сессия: учёт Stop/Dispose и состояния.</summary>
internal sealed class FakePeerAdvertiserSession : IPeerAdvertiserSession
{
    public PeerAdvertisementState State { get; private set; } = PeerAdvertisementState.Advertising;

    public Error? LastError => null;

    public event EventHandler<PeerAdvertisementStateChangedEventArgs>? StateChanged;

    public int StopCalls { get; private set; }

    public int DisposeCalls { get; private set; }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        StopCalls++;
        State = PeerAdvertisementState.Stopped;
        StateChanged?.Invoke(this, new PeerAdvertisementStateChangedEventArgs(PeerAdvertisementState.Stopped));
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        return ValueTask.CompletedTask;
    }
}

/// <summary>Fake IRealtimeTransport: записывает endpoint и отдаёт настроенные сессии.</summary>
internal sealed class FakeRealtimeTransport : IRealtimeTransport
{
    public int ConnectCalls { get; private set; }

    public List<TransportEndpoint> Endpoints { get; } = new();

    public Func<CancellationToken, Task<Result<IRealtimeTransportSession>>>? ConnectHandler { get; set; }

    public Task<Result<IRealtimeTransportSession>> ConnectAsync(
        TransportEndpoint endpoint,
        CancellationToken cancellationToken)
    {
        ConnectCalls++;
        Endpoints.Add(endpoint);
        return ConnectHandler is { } handler
            ? handler(cancellationToken)
            : Task.FromResult(Result<IRealtimeTransportSession>.Success(new FakeRealtimeTransportSession()));
    }
}

/// <summary>
/// Fake transport-сессия: отправленные Opus-кадры, канал принятых кадров и управляемый переход
/// в Failed/Closed (StateChanged + LastError).
/// </summary>
internal sealed class FakeRealtimeTransportSession : IRealtimeTransportSession
{
    private readonly object _sync = new();
    private readonly List<byte[]> _sentFrames = new();
    private readonly List<AudioDetectionSettingsSnapshot> _sentSettings = new();
    private readonly List<AudioDetectionSettingsSnapshot> _sentSettingsAcks = new();
    private readonly List<CrySignal> _sentCryStates = new();
    private readonly List<CrySignal> _sentCryStateAcks = new();
    private readonly Channel<ReceivedAudioFrame> _received = Channel.CreateUnbounded<ReceivedAudioFrame>();

    public RealtimeTransportState State { get; private set; } = RealtimeTransportState.Connected;

    public Error? LastError { get; private set; }

    public event EventHandler<RealtimeTransportStateChangedEventArgs>? StateChanged;

    public event EventHandler? HeartbeatReceived;

    public event EventHandler<AudioDetectionSettingsSnapshot>? SettingsReceived;

    public event EventHandler<AudioDetectionSettingsSnapshot>? SettingsAckReceived;

    public event EventHandler<CrySignal>? CryStateReceived;

    public event EventHandler<CrySignal>? CryStateAckReceived;

    public int SendAudioCalls { get; private set; }

    public int SendSettingsCalls { get; private set; }

    public int SendSettingsAckCalls { get; private set; }

    public int SendCryStateCalls { get; private set; }

    public int SendCryStateAckCalls { get; private set; }

    public int CloseCalls { get; private set; }

    public int DisposeCalls { get; private set; }

    public int HeartbeatCount { get; private set; }

    public IReadOnlyList<byte[]> GetSentFrames()
    {
        lock (_sync)
        {
            return _sentFrames.Select(frame => frame.ToArray()).ToArray();
        }
    }

    public IReadOnlyList<AudioDetectionSettingsSnapshot> GetSentSettings()
    {
        lock (_sync)
        {
            return _sentSettings.ToArray();
        }
    }

    public IReadOnlyList<AudioDetectionSettingsSnapshot> GetSentSettingsAcks()
    {
        lock (_sync)
        {
            return _sentSettingsAcks.ToArray();
        }
    }

    public IReadOnlyList<CrySignal> GetSentCryStates()
    {
        lock (_sync)
        {
            return _sentCryStates.ToArray();
        }
    }

    public IReadOnlyList<CrySignal> GetSentCryStateAcks()
    {
        lock (_sync)
        {
            return _sentCryStateAcks.ToArray();
        }
    }

    /// <summary>
    /// Необязательная реализация отправки Settings: позволяет смоделировать зависшую или
    /// управляемую отправку (при установке <see cref="SendSettingsCalls"/> растёт, снимок не пишется).
    /// </summary>
    public Func<AudioDetectionSettingsSnapshot, CancellationToken, Task>? SendSettingsHandler { get; set; }

    public Task SendSettingsAsync(
        AudioDetectionSettingsSnapshot settings,
        CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            EnsureOpen();
            SendSettingsCalls++;
            if (SendSettingsHandler is null)
            {
                _sentSettings.Add(settings);
            }
        }

        TestSignalHub.Notify();
        return SendSettingsHandler is { } handler
            ? handler(settings, cancellationToken)
            : Task.CompletedTask;
    }

    /// <summary>
    /// Исключение, которым завершается следующий <see cref="SendSettingsAckAsync"/>: используется
    /// для проверки, что ошибка отправки подтверждения не рвёт сессию Child.
    /// </summary>
    public Exception? SettingsAckException { get; set; }

    /// <summary>Необязательная реализация отправки SettingsAck (например, блокирующая pump).</summary>
    public Func<AudioDetectionSettingsSnapshot, CancellationToken, Task>? SendSettingsAckHandler { get; set; }

    public Task SendSettingsAckAsync(
        AudioDetectionSettingsSnapshot settings,
        CancellationToken cancellationToken)
    {
        Exception? failure;
        Func<AudioDetectionSettingsSnapshot, CancellationToken, Task>? handler;
        lock (_sync)
        {
            EnsureOpen();
            SendSettingsAckCalls++;
            failure = SettingsAckException;
            handler = SendSettingsAckHandler;
            if (failure is null && handler is null)
            {
                _sentSettingsAcks.Add(settings);
            }
        }

        TestSignalHub.Notify();
        if (failure is not null)
        {
            return Task.FromException(failure);
        }

        return handler is null
            ? Task.CompletedTask
            : handler(settings, cancellationToken);
    }

    private Exception? _sendCryStateException;
    private Func<CrySignal, CancellationToken, Task>? _sendCryStateHandler;

    /// <summary>
    /// Исключение, которым завершается следующая <see cref="SendCryStateAsync"/>: используется
    /// для проверки, что ошибка отправки CryState Child не рвёт сессию.
    /// </summary>
    public Exception? SendCryStateException
    {
        get
        {
            lock (_sync)
            {
                return _sendCryStateException;
            }
        }
        set
        {
            lock (_sync)
            {
                _sendCryStateException = value;
            }
        }
    }

    /// <summary>
    /// Необязательная реализация отправки CryState: позволяет смоделировать зависшую или
    /// управляемую отправку (при установленном handler снимок в журнал не пишется). Чтение и
    /// запись синхронизированы: тесты меняют handler из теста и изнутри самого handler.
    /// </summary>
    public Func<CrySignal, CancellationToken, Task>? SendCryStateHandler
    {
        get
        {
            lock (_sync)
            {
                return _sendCryStateHandler;
            }
        }
        set
        {
            lock (_sync)
            {
                _sendCryStateHandler = value;
            }
        }
    }

    public Task SendCryStateAsync(CrySignal signal, CancellationToken cancellationToken)
    {
        Exception? failure;
        Func<CrySignal, CancellationToken, Task>? handler;
        lock (_sync)
        {
            EnsureOpen();
            SendCryStateCalls++;
            failure = _sendCryStateException;
            handler = _sendCryStateHandler;
            if (failure is null && handler is null)
            {
                _sentCryStates.Add(signal);
            }
        }

        TestSignalHub.Notify();
        if (failure is not null)
        {
            return Task.FromException(failure);
        }

        return handler is null
            ? Task.CompletedTask
            : handler(signal, cancellationToken);
    }

    private Func<CrySignal, CancellationToken, Task>? _sendCryStateAckHandler;

    /// <summary>
    /// Необязательная реализация отправки CryStateAck (например, блокирующая pump). Чтение и
    /// запись синхронизированы с pump: тесты меняют handler из теста и изнутри самого handler.
    /// </summary>
    public Func<CrySignal, CancellationToken, Task>? SendCryStateAckHandler
    {
        get
        {
            lock (_sync)
            {
                return _sendCryStateAckHandler;
            }
        }
        set
        {
            lock (_sync)
            {
                _sendCryStateAckHandler = value;
            }
        }
    }

    public Task SendCryStateAckAsync(CrySignal signal, CancellationToken cancellationToken)
    {
        Func<CrySignal, CancellationToken, Task>? handler;
        lock (_sync)
        {
            EnsureOpen();
            SendCryStateAckCalls++;
            handler = _sendCryStateAckHandler;
            if (handler is null)
            {
                _sentCryStateAcks.Add(signal);
            }
        }

        TestSignalHub.Notify();
        return handler is null
            ? Task.CompletedTask
            : handler(signal, cancellationToken);
    }

    public ValueTask SendAudioAsync(ReadOnlyMemory<byte> encodedAudioFrame, CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            if (State is RealtimeTransportState.Failed or RealtimeTransportState.Closed)
            {
                throw new RealtimeTransportClosedException();
            }

            SendAudioCalls++;
            _sentFrames.Add(encodedAudioFrame.ToArray());
        }

        TestSignalHub.Notify();
        return ValueTask.CompletedTask;
    }

    public async IAsyncEnumerable<ReceivedAudioFrame> ReceiveAudioAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var frame in _received.Reader.ReadAllAsync(cancellationToken))
        {
            yield return frame;
        }
    }

    public Task CloseAsync(CancellationToken cancellationToken)
    {
        CloseCalls++;
        State = RealtimeTransportState.Closed;
        _received.Writer.TryComplete();
        StateChanged?.Invoke(this, new RealtimeTransportStateChangedEventArgs(RealtimeTransportState.Closed));
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        _received.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    public void PushEncodedFrame(byte[] encoded, int lostFramesBefore = 0)
    {
        if (encoded.Length == 0)
        {
            throw new ArgumentException("Opus-кадр не может быть пустым.", nameof(encoded));
        }

        _received.Writer.TryWrite(new ReceivedAudioFrame(encoded, lostFramesBefore));
        TestSignalHub.Notify();
    }

    public void Fail(Error error)
    {
        State = RealtimeTransportState.Failed;
        LastError = error;
        _received.Writer.TryComplete();
        StateChanged?.Invoke(this, new RealtimeTransportStateChangedEventArgs(RealtimeTransportState.Failed, error));
        TestSignalHub.Notify();
    }

    public void FailSilently(Error error)
    {
        State = RealtimeTransportState.Failed;
        LastError = error;
        _received.Writer.TryComplete();
        TestSignalHub.Notify();
    }

    /// <summary>Имитирует полученный control heartbeat (pong) от peer.</summary>
    public void RaiseHeartbeat()
    {
        HeartbeatCount++;
        HeartbeatReceived?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Имитирует полученный от peer кадр Settings.</summary>
    public void RaiseSettingsReceived(AudioDetectionSettingsSnapshot settings)
    {
        SettingsReceived?.Invoke(this, settings);
        TestSignalHub.Notify();
    }

    /// <summary>Имитирует полученный от peer кадр SettingsAck.</summary>
    public void RaiseSettingsAckReceived(AudioDetectionSettingsSnapshot settings)
    {
        SettingsAckReceived?.Invoke(this, settings);
        TestSignalHub.Notify();
    }

    /// <summary>Имитирует полученный от peer кадр CryState.</summary>
    public void RaiseCryStateReceived(CrySignal signal)
    {
        CryStateReceived?.Invoke(this, signal);
        TestSignalHub.Notify();
    }

    /// <summary>Имитирует полученный от peer кадр CryStateAck.</summary>
    public void RaiseCryStateAckReceived(CrySignal signal)
    {
        CryStateAckReceived?.Invoke(this, signal);
        TestSignalHub.Notify();
    }

    private void EnsureOpen()
    {
        if (State is RealtimeTransportState.Failed or RealtimeTransportState.Closed)
        {
            throw new RealtimeTransportClosedException();
        }
    }
}

/// <summary>Fake IRealtimeTransportListener: порт, очередь ошибок старта, фабрика принятых сессий.</summary>
internal sealed class FakeRealtimeTransportListener : IRealtimeTransportListener
{
    private readonly object _sync = new();
    private readonly Queue<Error> _startFailures = new();
    private readonly Queue<Error> _acceptFailures = new();
    private TaskCompletionSource<int> _startSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<int> _acceptSignal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int BoundPort { get; set; } = PeerDiscoveryConstants.ProvisionalTransportPort;

    public int StartCalls { get; private set; }

    public List<int> RequestedPorts { get; } = new();

    public List<FakeRealtimeTransportListenerSession> Sessions { get; } = new();

    public Func<FakeRealtimeTransportSession>? TransportFactory { get; set; }

    public int AcceptCalls { get; private set; }

    public FakeRealtimeTransportSession? LastAcceptedTransport { get; private set; }

    public void EnqueueStartFailure(Error error)
    {
        lock (_sync)
        {
            _startFailures.Enqueue(error);
        }
    }

    /// <summary>Ставит peer-level отказ для следующего AcceptAsync (listener остаётся пригодным).</summary>
    public void EnqueueAcceptFailure(Error error)
    {
        lock (_sync)
        {
            _acceptFailures.Enqueue(error);
        }
    }

    public Task<Result<IRealtimeTransportListenerSession>> StartAsync(int port, CancellationToken cancellationToken)
    {
        TaskCompletionSource<int> signal;
        Error? failure = null;
        FakeRealtimeTransportListenerSession? session = null;
        lock (_sync)
        {
            StartCalls++;
            RequestedPorts.Add(port);
            if (_startFailures.Count > 0)
            {
                failure = _startFailures.Dequeue();
            }
            else
            {
                session = new FakeRealtimeTransportListenerSession(this, BoundPort);
                Sessions.Add(session);
            }

            signal = _startSignal;
            _startSignal = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        signal.TrySetResult(StartCalls);
        TestSignalHub.Notify();

        return failure is null
            ? Task.FromResult(Result<IRealtimeTransportListenerSession>.Success(session!))
            : Task.FromResult(Result<IRealtimeTransportListenerSession>.Failure(failure));
    }

    public async Task WaitForStartAsync(int callNumber)
    {
        while (true)
        {
            Task signal;
            lock (_sync)
            {
                if (StartCalls >= callNumber)
                {
                    return;
                }

                signal = _startSignal.Task;
            }

            await signal.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    public async Task<FakeRealtimeTransportSession> WaitForAcceptAsync(int callNumber)
    {
        while (true)
        {
            Task signal;
            lock (_sync)
            {
                if (AcceptCalls >= callNumber && LastAcceptedTransport is { } transport)
                {
                    return transport;
                }

                signal = _acceptSignal.Task;
            }

            await signal.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    internal Result<IRealtimeTransportSession> AcceptNextTransport()
    {
        lock (_sync)
        {
            AcceptCalls++;
            if (_acceptFailures.Count > 0)
            {
                return Result<IRealtimeTransportSession>.Failure(_acceptFailures.Dequeue());
            }

            var transport = TransportFactory?.Invoke() ?? new FakeRealtimeTransportSession();
            LastAcceptedTransport = transport;
            var signal = _acceptSignal;
            _acceptSignal = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            signal.TrySetResult(AcceptCalls);
            TestSignalHub.Notify();
            return Result<IRealtimeTransportSession>.Success(transport);
        }
    }
}

/// <summary>Одна listener-сессия: принимает peer по фабрике теста.</summary>
internal sealed class FakeRealtimeTransportListenerSession : IRealtimeTransportListenerSession
{
    private readonly FakeRealtimeTransportListener _listener;

    public FakeRealtimeTransportListenerSession(FakeRealtimeTransportListener listener, int boundPort)
    {
        _listener = listener;
        BoundPort = boundPort;
    }

    public int BoundPort { get; }

    public int DisposeCalls { get; private set; }

    public Task<Result<IRealtimeTransportSession>> AcceptAsync(CancellationToken cancellationToken) =>
        Task.FromResult(_listener.AcceptNextTransport());

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        return ValueTask.CompletedTask;
    }
}

/// <summary>Fake IAudioCapture: старт, параметры, сессия с каналом PCM-кадров.</summary>
internal sealed class FakeAudioCapture : IAudioCapture
{
    public int StartCalls { get; private set; }

    public AudioCaptureOptions? LastOptions { get; private set; }

    public Error? StartError { get; set; }

    /// <summary>Очередь исходов StartAsync: null — успех, Error — отказ. Пустая — используется StartError.</summary>
    public Queue<Error?> StartErrorSequence { get; } = new();

    public List<FakeAudioCaptureSession> Sessions { get; } = new();

    public FakeAudioCaptureSession? LastSession { get; private set; }

    /// <summary>Исключение платформенного адаптера, возникающее при каждом ReadAsync.</summary>
    public Exception? ReadException { get; set; }

    /// <summary>
    /// Необязательный хук, вызываемый при успешном старте capture до возврата результата:
    /// позволяет смоделировать событие transport (например, ранний Settings), пришедшее до
    /// старта media-цикла Child.
    /// </summary>
    public Action? OnStarted { get; set; }

    /// <summary>
    /// Необязательная реализация старта capture: позволяет смоделировать зависание адаптера
    /// и проверить, что применяется setup-токен reconnect-попытки.
    /// </summary>
    public Func<AudioCaptureOptions, CancellationToken, Task<Result<IAudioCaptureSession>>>? StartHandler { get; set; }

    public Task<Result<IAudioCaptureSession>> StartAsync(
        AudioCaptureOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        StartCalls++;
        LastOptions = options;
        if (StartHandler is { } handler)
        {
            return handler(options, cancellationToken);
        }

        var startError = StartErrorSequence.Count > 0 ? StartErrorSequence.Dequeue() : StartError;
        if (startError is { } error)
        {
            return Task.FromResult(Result<IAudioCaptureSession>.Failure(error));
        }

        LastSession = new FakeAudioCaptureSession(options.Format) { ReadException = ReadException };
        Sessions.Add(LastSession);
        OnStarted?.Invoke();
        TestSignalHub.Notify();
        return Task.FromResult(Result<IAudioCaptureSession>.Success(LastSession));
    }
}

/// <summary>Одна capture-сессия: PCM-кадры из канала и учёт Stop/Dispose.</summary>
internal sealed class FakeAudioCaptureSession : IAudioCaptureSession
{
    private readonly Channel<byte[]> _frames = Channel.CreateUnbounded<byte[]>();

    public FakeAudioCaptureSession(AudioFormat format) => Format = format;

    public AudioFormat Format { get; }

    /// <summary>Исключение платформенного адаптера (IOException/AndroidAudioAdapterException).</summary>
    public Exception? ReadException { get; set; }

    /// <summary>
    /// Необязательная реализация чтения: позволяет смоделировать отменяемую задачу, которая
    /// завершается non-OCE исключением (проверка CancelAndObserveAsync).
    /// </summary>
    public Func<Memory<byte>, CancellationToken, ValueTask<int>>? ReadHandler { get; set; }

    public int ReadCalls { get; private set; }

    public int StopCalls { get; private set; }

    public int DisposeCalls { get; private set; }

    /// <summary>Исключение, возникающее при StopAsync (проверка наблюдателя очистки).</summary>
    public Exception? StopException { get; set; }

    public void PushPcm(params byte[][] frames)
    {
        foreach (var frame in frames)
        {
            _frames.Writer.TryWrite(frame);
        }

        TestSignalHub.Notify();
    }

    public async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken)
    {
        ReadCalls++;
        TestSignalHub.Notify();
        if (destination.Length < Format.Frame20MsBytes)
        {
            throw new ArgumentException("Буфер меньше одного кадра 20 мс.", nameof(destination));
        }

        if (ReadHandler is { } handler)
        {
            return await handler(destination, cancellationToken);
        }

        if (ReadException is { } failure)
        {
            throw failure;
        }

        while (await _frames.Reader.WaitToReadAsync(cancellationToken))
        {
            if (_frames.Reader.TryRead(out var frame))
            {
                var length = Math.Min(frame.Length, destination.Length);
                frame.AsSpan(0, length).CopyTo(destination.Span);
                return length;
            }
        }

        return 0;
    }

    /// <summary>Завершает поток PCM без StopAsync: следующее ReadAsync вернёт 0 (конец потока).</summary>
    public void CompleteStream() => _frames.Writer.TryComplete();

    public Task StopAsync(CancellationToken cancellationToken)
    {
        StopCalls++;
        _frames.Writer.TryComplete();
        if (StopException is { } failure)
        {
            throw failure;
        }

        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        _frames.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Fake IAudioPlayback: старт, параметры, сессия с записанными PCM-блоками.</summary>
internal sealed class FakeAudioPlayback : IAudioPlayback
{
    public int StartCalls { get; private set; }

    public AudioPlaybackOptions? LastOptions { get; private set; }

    public Error? StartError { get; set; }

    /// <summary>Очередь исходов StartAsync: null — успех, Error — отказ. Пустая — используется StartError.</summary>
    public Queue<Error?> StartErrorSequence { get; } = new();

    public List<FakeAudioPlaybackSession> Sessions { get; } = new();

    public FakeAudioPlaybackSession? LastSession { get; private set; }

    /// <summary>Исключение платформенного адаптера, возникающее при каждом WriteAsync.</summary>
    public Exception? WriteException { get; set; }

    /// <summary>
    /// Необязательная реализация старта playback: позволяет смоделировать зависание адаптера
    /// и проверить, что применяется setup-токен reconnect-попытки.
    /// </summary>
    public Func<AudioPlaybackOptions, CancellationToken, Task<Result<IAudioPlaybackSession>>>? StartHandler { get; set; }

    public Task<Result<IAudioPlaybackSession>> StartAsync(
        AudioPlaybackOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        StartCalls++;
        LastOptions = options;
        if (StartHandler is { } handler)
        {
            return handler(options, cancellationToken);
        }

        var startError = StartErrorSequence.Count > 0 ? StartErrorSequence.Dequeue() : StartError;
        if (startError is { } error)
        {
            return Task.FromResult(Result<IAudioPlaybackSession>.Failure(error));
        }

        LastSession = new FakeAudioPlaybackSession(options.Format) { WriteException = WriteException };
        Sessions.Add(LastSession);
        TestSignalHub.Notify();
        return Task.FromResult(Result<IAudioPlaybackSession>.Success(LastSession));
    }
}

/// <summary>Одна playback-сессия: записанные PCM 20 мс блоки и учёт Stop/Dispose.</summary>
internal sealed class FakeAudioPlaybackSession : IAudioPlaybackSession
{
    private readonly object _sync = new();
    private readonly List<byte[]> _written = new();

    public FakeAudioPlaybackSession(AudioFormat format) => Format = format;

    public AudioFormat Format { get; }

    /// <summary>Исключение платформенного адаптера (IOException/AndroidAudioAdapterException).</summary>
    public Exception? WriteException { get; set; }

    public int WriteCalls { get; private set; }

    public int StopCalls { get; private set; }

    public int DisposeCalls { get; private set; }

    private readonly List<bool> _attentionChanges = new();

    public IReadOnlyList<bool> GetAttentionChanges()
    {
        lock (_sync)
        {
            return _attentionChanges.ToArray();
        }
    }

    public void SetAttention(bool active)
    {
        lock (_sync)
        {
            _attentionChanges.Add(active);
        }
    }

    public IReadOnlyList<byte[]> GetWrittenPcm()
    {
        lock (_sync)
        {
            return _written.Select(block => block.ToArray()).ToArray();
        }
    }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> pcm, CancellationToken cancellationToken)
    {
        if (WriteException is { } failure)
        {
            throw failure;
        }

        lock (_sync)
        {
            WriteCalls++;
            _written.Add(pcm.ToArray());
        }

        TestSignalHub.Notify();
        return ValueTask.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        StopCalls++;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        return ValueTask.CompletedTask;
    }
}

/// <summary>Fake IAudioCodec: фиксирует длины PCM/Opus кадров, encode → 2 байта, decode → 20 мс PCM.</summary>
internal sealed class FakeAudioCodec : IAudioCodec, IDisposable
{
    private readonly object _sync = new();
    private readonly List<int> _encodedPcmLengths = new();
    private readonly List<byte[]> _encodedPcm = new();
    private readonly List<int> _encodedPcmMaxAbs = new();
    private readonly List<int> _decodedFrameLengths = new();
    private readonly List<bool> _decodeFecFlags = new();

    public AudioFormat Format => AudioFormat.Default;

    public int MaxEncodedBytes => 1275;

    public int DisposeCalls { get; private set; }

    public byte[] EncodedPayload { get; set; } = [0xAA, 0xBB];

    public byte[] DecodedPayloadFill { get; set; } = [0x55];

    /// <summary>Очередь исключений Decode: непустая — следующий вызов Decode бросает его.</summary>
    public Queue<Exception> DecodeFailures { get; } = new();

    public IReadOnlyList<int> GetEncodedPcmLengths()
    {
        lock (_sync)
        {
            return _encodedPcmLengths.ToArray();
        }
    }

    /// <summary>Копии PCM-кадров, поступивших в <see cref="Encode"/> (до сжатия Opus).</summary>
    public IReadOnlyList<byte[]> GetEncodedPcm()
    {
        lock (_sync)
        {
            return _encodedPcm.Select(pcm => pcm.ToArray()).ToArray();
        }
    }

    /// <summary>
    /// Максимальная абсолютная амплитуда PCM (0..32767) каждого кадра, поступившего в
    /// <see cref="Encode"/>: позволяет проверить, что при закрытом гейте кодируется только тишина.
    /// </summary>
    public IReadOnlyList<int> GetEncodedPcmMaxAbs()
    {
        lock (_sync)
        {
            return _encodedPcmMaxAbs.ToArray();
        }
    }

    public IReadOnlyList<int> GetDecodedFrameLengths()
    {
        lock (_sync)
        {
            return _decodedFrameLengths.ToArray();
        }
    }

    /// <summary>Флаги decodeFec в порядке вызовов Decode (false — обычный декод, true — FEC).</summary>
    public IReadOnlyList<bool> GetDecodeFecFlags()
    {
        lock (_sync)
        {
            return _decodeFecFlags.ToArray();
        }
    }

    public int Encode(ReadOnlySpan<byte> pcm, Span<byte> encodedDestination)
    {
        var maxAbs = 0;
        for (var offset = 0; offset + sizeof(short) <= pcm.Length; offset += sizeof(short))
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm[offset..]);
            var abs = Math.Abs((int)sample);
            if (abs > maxAbs)
            {
                maxAbs = abs;
            }
        }

        lock (_sync)
        {
            _encodedPcmLengths.Add(pcm.Length);
        }

        if (pcm.Length != Format.Frame20MsBytes)
        {
            throw new ArgumentException("Ожидался ровно один PCM-кадр 20 мс.", nameof(pcm));
        }

        lock (_sync)
        {
            _encodedPcm.Add(pcm.ToArray());
            _encodedPcmMaxAbs.Add(maxAbs);
        }

        EncodedPayload.AsSpan().CopyTo(encodedDestination);
        TestSignalHub.Notify();
        return EncodedPayload.Length;
    }

    public void Dispose() => DisposeCalls++;

    public int Decode(ReadOnlySpan<byte> encoded, Span<byte> pcmDestination) =>
        Decode(encoded, pcmDestination, decodeFec: false);

    public int Decode(ReadOnlySpan<byte> encoded, Span<byte> pcmDestination, bool decodeFec)
    {
        Exception? failure;
        lock (_sync)
        {
            _decodedFrameLengths.Add(encoded.Length);
            _decodeFecFlags.Add(decodeFec);
            failure = DecodeFailures.Count > 0 ? DecodeFailures.Dequeue() : null;
        }

        if (failure is not null)
        {
            throw failure;
        }

        var length = Math.Min(Format.Frame20MsBytes, pcmDestination.Length);
        pcmDestination[..length].Fill(DecodedPayloadFill[0]);
        TestSignalHub.Notify();
        return length;
    }
}

/// <summary>
/// Fake IAudioDetectionSettings: тест заменяет ссылку Current (новая immutable запись), а
/// координатор применяет настройки детектору на лету по сравнению ссылок.
/// </summary>
internal sealed class FakeAudioDetectionSettings : IAudioDetectionSettings
{
    public AudioLevelOptions Current { get; set; } = new();
}

/// <summary>
/// Fake ICryClassifier: отдаёт заранее заданную вероятность или очередь типизированных
/// результатов и считает вызовы/длины окна.
/// </summary>
internal sealed class FakeCryClassifier : ICryClassifier
{
    private readonly object _sync = new();
    private readonly Queue<Result<float>> _results = new();
    private readonly List<int> _sampleLengths = new();
    private readonly List<float> _callMaxAbs = new();
    private float _probability = 0.9f;

    public bool IsAvailable { get; set; } = true;

    /// <summary>Все вызовы возвращают типизированную ошибку инференса.</summary>
    public bool AlwaysFail { get; set; }

    public int CallCount { get; private set; }

    public int DisposeCalls { get; private set; }

    public IReadOnlyList<int> SampleLengths
    {
        get
        {
            lock (_sync)
            {
                return _sampleLengths.ToArray();
            }
        }
    }

    /// <summary>
    /// Максимальная абсолютная амплитуда (в единицах −1…1) переданного классификатору окна по
    /// каждому вызову: позволяет проверить, что Child подаёт в детектор сырой PCM до усиления.
    /// </summary>
    public IReadOnlyList<float> CallMaxAbs
    {
        get
        {
            lock (_sync)
            {
                return _callMaxAbs.ToArray();
            }
        }
    }

    public void SetProbability(float probability)
    {
        _probability = probability;
        TestSignalHub.Notify();
    }

    public void Enqueue(Result<float> result)
    {
        lock (_sync)
        {
            _results.Enqueue(result);
        }
    }

    public Result<float> ClassifyCry(ReadOnlySpan<float> samples16k)
    {
        var maxAbs = 0f;
        foreach (var sample in samples16k)
        {
            var abs = Math.Abs(sample);
            if (abs > maxAbs)
            {
                maxAbs = abs;
            }
        }

        lock (_sync)
        {
            CallCount++;
            _sampleLengths.Add(samples16k.Length);
            _callMaxAbs.Add(maxAbs);
            if (AlwaysFail)
            {
                TestSignalHub.Notify();
                return Result<float>.Failure(new Error("audio.cry.inference_failed", "Ошибка инференса."));
            }

            var result = _results.Count > 0 ? _results.Dequeue() : Result<float>.Success(_probability);
            TestSignalHub.Notify();
            return result;
        }
    }

    public void Dispose() => DisposeCalls++;
}

/// <summary>Fake ICryDetectionSettings: тумблер «Распознавать плач (ИИ)».</summary>
internal sealed class FakeCryDetectionSettings : ICryDetectionSettings
{
    public bool CryAiEnabled { get; set; } = true;
}

/// <summary>Fake IConnectivityMonitor: тест поднимает NetworkChanged вручную.</summary>
internal sealed class FakeConnectivityMonitor : IConnectivityMonitor
{
    private readonly object _sync = new();
    private readonly Queue<Result<NetworkSnapshot>> _snapshotSequence = new();

    public event EventHandler? NetworkChanged;

    public int DisposeCalls { get; private set; }

    public Result<NetworkSnapshot> SnapshotResult { get; set; } = Result<NetworkSnapshot>.Success(new NetworkSnapshot(true));

    /// <summary>Ставит снимок для следующего GetSnapshotAsync (приоритетнее SnapshotResult).</summary>
    public void EnqueueSnapshot(Result<NetworkSnapshot> snapshot)
    {
        lock (_sync)
        {
            _snapshotSequence.Enqueue(snapshot);
        }
    }

    public void GoOffline() => SnapshotResult = Result<NetworkSnapshot>.Success(new NetworkSnapshot(false));

    public void GoOnline() => SnapshotResult = Result<NetworkSnapshot>.Success(new NetworkSnapshot(true));

    public Task<Result<NetworkSnapshot>> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            return Task.FromResult(
                _snapshotSequence.Count > 0 ? _snapshotSequence.Dequeue() : SnapshotResult);
        }
    }

    public ValueTask DisposeAsync()
    {
        DisposeCalls++;
        NetworkChanged = null;
        return ValueTask.CompletedTask;
    }

    public void RaiseNetworkChanged() => NetworkChanged?.Invoke(this, EventArgs.Empty);
}
