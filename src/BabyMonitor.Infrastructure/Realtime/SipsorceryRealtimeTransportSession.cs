using System.Diagnostics;
using System.Net;
using System.Threading.Channels;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Infrastructure.Signaling;
using SIPSorcery.Net;

namespace BabyMonitor.Infrastructure.Realtime;

/// <summary>
/// Активная WebRTC audio-only сессия SIPSorcery за <see cref="IRealtimeTransportSession"/>.
/// Signaling-канал (TLS + identity assertion) остаётся открытым для control heartbeat (ping/pong),
/// bye и media-потока DTLS-SRTP/Opus. Heartbeat идёт периодически по <see cref="SipsorceryTransportOptions.HeartbeatInterval"/>;
/// отсутствие pong дольше <see cref="SipsorceryTransportOptions.HeartbeatTimeout"/> переводит сессию
/// в Failed с realtime.heartbeat_missed (независимо от media flow). Send/Receive используют
/// bounded-очереди с drop-oldest: при перегрузке старые кадры отбрасываются, latency не растёт
/// безгранично, а потоки сети не блокируются. Аудио не логируется и не сохраняется.
/// </summary>
public sealed class SipsorceryRealtimeTransportSession : IRealtimeTransportSession
{
    private const uint OpusFrameRtpUnits = SipsorceryMediaHandshake.OpusFrameRtpUnits;
    private static readonly TimeSpan GracefulCloseTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan PumpShutdownTimeout = TimeSpan.FromSeconds(2);

    private readonly object _sync = new();
    private readonly TlsSignalingConnection _signalingConnection;
    private readonly RTCPeerConnection _peerConnection;
    private readonly Channel<byte[]> _sendQueue;
    private readonly Channel<ReceivedAudioFrame> _receiveQueue;
    private readonly RtpSequenceTracker _rtpSequenceTracker = new();
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly CancellationToken _lifetimeToken;
    private readonly Action<Exception>? _failureObserver;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _heartbeatInterval;
    private readonly TimeSpan _heartbeatTimeout;
    private readonly TimeSpan _controlWriteTimeout;
    private readonly Task _sendPumpTask;
    private readonly Task _controlPumpTask;
    private readonly Task _heartbeatPumpTask;
    private Task? _pendingPingTask;
    private Task? _pendingPongTask;
    private byte[]? _pendingPongPayload;
    private bool _pongPending;
    private long _lastPongTimestamp;
    private int _state = (int)RealtimeTransportState.Connected;
    private int _closing;
    private Error? _lastError;
    private Task? _closeTask;
    private Task? _cleanupTask;

    internal SipsorceryRealtimeTransportSession(
        TlsSignalingConnection signalingConnection,
        RTCPeerConnection peerConnection,
        SipsorceryTransportOptions options,
        Action<Exception>? failureObserver = null)
    {
        ArgumentNullException.ThrowIfNull(signalingConnection);
        ArgumentNullException.ThrowIfNull(peerConnection);
        ArgumentNullException.ThrowIfNull(options);

        _signalingConnection = signalingConnection;
        _peerConnection = peerConnection;
        _failureObserver = failureObserver;
        _timeProvider = options.Signaling.TimeProvider;
        _heartbeatInterval = options.HeartbeatInterval;
        _heartbeatTimeout = options.HeartbeatTimeout;
        _controlWriteTimeout = options.ControlWriteTimeout;
        _lastPongTimestamp = _timeProvider.GetTimestamp();
        _lifetimeToken = _lifetimeCts.Token;

        _sendQueue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(options.SendQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
        _receiveQueue = Channel.CreateBounded<ReceivedAudioFrame>(new BoundedChannelOptions(options.ReceiveQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });

        _peerConnection.OnRtpPacketReceived += OnRtpPacketReceived;
        _peerConnection.onconnectionstatechange += OnConnectionStateChanged;
        _sendPumpTask = SendPumpAsync();
        _controlPumpTask = ControlPumpAsync();
        _heartbeatPumpTask = HeartbeatPumpAsync();
    }

    /// <inheritdoc />
    public RealtimeTransportState State => (RealtimeTransportState)Volatile.Read(ref _state);

    /// <inheritdoc />
    public Error? LastError
    {
        get
        {
            lock (_sync)
            {
                return _lastError;
            }
        }
    }

    /// <inheritdoc />
    public event EventHandler<RealtimeTransportStateChangedEventArgs>? StateChanged;

    /// <inheritdoc />
    public event EventHandler? HeartbeatReceived;

    /// <inheritdoc />
    public event EventHandler<AudioDetectionSettingsSnapshot>? SettingsReceived;

    /// <inheritdoc />
    public event EventHandler<AudioDetectionSettingsSnapshot>? SettingsAckReceived;

    /// <inheritdoc />
    public event EventHandler<CrySignal>? CryStateReceived;

    /// <inheritdoc />
    public event EventHandler<CrySignal>? CryStateAckReceived;

    /// <inheritdoc />
    public ValueTask SendAudioAsync(ReadOnlyMemory<byte> encodedAudioFrame, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (encodedAudioFrame.IsEmpty)
        {
            throw new ArgumentException("Отправляемый аудиокадр не может быть пустым.", nameof(encodedAudioFrame));
        }

        if (State is not RealtimeTransportState.Connected)
        {
            throw new RealtimeTransportClosedException("Transport-сессия не готова к отправке аудио.");
        }

        // Копия кадра до возврата управления: вызывающий вправе переиспользовать буфер.
        _sendQueue.Writer.TryWrite(encodedAudioFrame.ToArray());
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public Task SendSettingsAsync(AudioDetectionSettingsSnapshot settings, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(settings);
        EnsureConnected();
        return SendControlFrameAsync(
            token => _signalingConnection.SendSettingsAsync(settings, token),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task SendSettingsAckAsync(AudioDetectionSettingsSnapshot settings, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(settings);
        EnsureConnected();
        return SendControlFrameAsync(
            token => _signalingConnection.SendSettingsAckAsync(settings, token),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task SendCryStateAsync(CrySignal signal, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(signal);
        EnsureConnected();
        return SendControlFrameAsync(
            token => _signalingConnection.SendCryStateAsync(signal, token),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task SendCryStateAckAsync(CrySignal signal, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(signal);
        EnsureConnected();
        return SendControlFrameAsync(
            token => _signalingConnection.SendCryStateAckAsync(signal, token),
            cancellationToken);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<ReceivedAudioFrame> ReceiveAudioAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var frame in _receiveQueue.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            yield return frame;
        }
    }

    /// <inheritdoc />
    public Task CloseAsync(CancellationToken cancellationToken)
    {
        lock (_sync)
        {
            _closeTask ??= CloseCoreAsync(cancellationToken);
            return _closeTask;
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await CloseAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task SendPumpAsync()
    {
        try
        {
            await foreach (var frame in _sendQueue.Reader.ReadAllAsync(_lifetimeCts.Token).ConfigureAwait(false))
            {
                try
                {
                    _peerConnection.SendAudio(OpusFrameRtpUnits, frame);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // Граница адаптера: отказ media-стека преобразуется в типизированную ошибку сессии.
                    FailSession(SignalingErrors.MediaFlowLost());
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Lifetime отменён при локальном закрытии.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            FailSession(SignalingErrors.MediaFlowLost());
        }
    }

    private async Task ControlPumpAsync()
    {
        try
        {
            while (!_lifetimeCts.IsCancellationRequested)
            {
                var message = await _signalingConnection.ReceiveAsync(_lifetimeCts.Token).ConfigureAwait(false);
                switch (message.Kind)
                {
                    case SignalingMessageKind.Ping:
                        SchedulePong(message.ControlPayload);
                        break;
                    case SignalingMessageKind.Pong:
                        OnPongReceived();
                        break;
                    case SignalingMessageKind.Settings:
                        RaiseControlEvent(
                            SettingsReceived,
                            ControlPayloadCodec.DecodeAudioDetectionSettings(message.ControlPayload.Span));
                        break;
                    case SignalingMessageKind.SettingsAck:
                        RaiseControlEvent(
                            SettingsAckReceived,
                            ControlPayloadCodec.DecodeAudioDetectionSettings(message.ControlPayload.Span));
                        break;
                    case SignalingMessageKind.CryState:
                        RaiseControlEvent(
                            CryStateReceived,
                            ControlPayloadCodec.DecodeCrySignal(message.ControlPayload.Span));
                        break;
                    case SignalingMessageKind.CryStateAck:
                        RaiseControlEvent(
                            CryStateAckReceived,
                            ControlPayloadCodec.DecodeCrySignal(message.ControlPayload.Span));
                        break;
                    case SignalingMessageKind.Bye:
                        // Корректный Bye — штатное завершение peer-ом, а не обрыв media flow:
                        // код realtime.session_closed маппится в DisconnectReason.PeerClosed.
                        FailSession(SignalingErrors.SessionClosed());
                        return;
                    default:
                        FailSession(SignalingErrors.MediaFlowLost());
                        return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Lifetime отменён при локальном закрытии.
        }
        catch (SignalingConnectionClosedException)
        {
            FailSession(SignalingErrors.MediaFlowLost());
        }
        catch (SignalingProtocolException)
        {
            FailSession(SignalingErrors.MediaFlowLost());
        }
        catch (IOException)
        {
            FailSession(SignalingErrors.MediaFlowLost());
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            FailSession(SignalingErrors.MediaFlowLost());
        }
    }

    private async Task HeartbeatPumpAsync()
    {
        try
        {
            while (!_lifetimeToken.IsCancellationRequested)
            {
                await Task.Delay(_heartbeatInterval, _timeProvider, _lifetimeToken).ConfigureAwait(false);
                if (Volatile.Read(ref _closing) != 0 || State is not RealtimeTransportState.Connected)
                {
                    return;
                }

                // Порог считается от последнего подтверждённого pong; пока peer отвечает, elapsed мал.
                if (_timeProvider.GetElapsedTime(Volatile.Read(ref _lastPongTimestamp)) > _heartbeatTimeout)
                {
                    FailSession(SignalingErrors.HeartbeatMissed());
                    return;
                }

                var pendingPing = Volatile.Read(ref _pendingPingTask);
                if (pendingPing is null || pendingPing.IsCompleted)
                {
                    // Отправка ping не блокирует цикл проверки таймаута: залипший TLS-write
                    // не должен мешать независимой проверке heartbeat timeout.
                    Volatile.Write(ref _pendingPingTask, SendHeartbeatPingAsync());
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Lifetime отменён при локальном закрытии/отказе: цикл и таймер освобождены.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            FailSession(SignalingErrors.MediaFlowLost());
        }
    }

    private async Task SendHeartbeatPingAsync()
    {
        try
        {
            // Пустой control payload: ping не содержит данных/SDP/секретов, pong эхом возвращает его.
            await SendControlFrameAsync(
                token => _signalingConnection.SendPingAsync(ReadOnlyMemory<byte>.Empty, token),
                _lifetimeToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Lifetime отменён при закрытии/отказе сессии.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Разовая ошибка записи ping в фоне не рвёт сессию и не закрывает signaling.
            // Исключение уже наблюдается в SendControlFrameAsync; потерю control-канала определяет
            // существующий порог heartbeatTimeout → HeartbeatMissed.
        }
    }

    private void SchedulePong(ReadOnlyMemory<byte> payload)
    {
        lock (_sync)
        {
            if (Volatile.Read(ref _closing) != 0 || _lifetimeToken.IsCancellationRequested)
            {
                return;
            }

            // Храним последний payload: новые Ping во время записи обновляют его для
            // следующей отправки, а цикл чтения не ждёт завершения записи pong.
            _pendingPongPayload = payload.ToArray();
            _pongPending = true;
            if (_pendingPongTask is null || _pendingPongTask.IsCompleted)
            {
                var task = SendPendingPongsAsync();
                if (!task.IsCompleted)
                {
                    _pendingPongTask = task;
                }
            }
        }
    }

    private async Task SendPendingPongsAsync()
    {
        while (!_lifetimeToken.IsCancellationRequested)
        {
            byte[] payload;
            lock (_sync)
            {
                if (!_pongPending)
                {
                    _pendingPongTask = null;
                    _pendingPongPayload = null;
                    return;
                }

                payload = _pendingPongPayload!;
                _pongPending = false;
            }

            try
            {
                await SendControlFrameAsync(
                    token => _signalingConnection.SendPongAsync(payload, token),
                    _lifetimeToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
            {
                // Lifetime отменён при закрытии/отказе: фоновый pong завершается штатно.
                break;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Ошибка записи pong при живом соединении не рвёт сессию; исключение уже
                // наблюдается в SendControlFrameAsync, а потерю control-канала определяет
                // heartbeat-таймаут.
            }
        }

        lock (_sync)
        {
            _pendingPongTask = null;
            _pendingPongPayload = null;
            _pongPending = false;
        }
    }

    private void OnPongReceived()
    {
        Interlocked.Exchange(ref _lastPongTimestamp, _timeProvider.GetTimestamp());
        if (Volatile.Read(ref _closing) != 0 || State is not RealtimeTransportState.Connected)
        {
            return;
        }

        var handler = HeartbeatReceived;
        if (handler is null)
        {
            return;
        }

        foreach (var subscriber in handler.GetInvocationList())
        {
            try
            {
                ((EventHandler)subscriber)(this, EventArgs.Empty);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Исключение подписчика не является отказом транспорта.
                ObserveFailure(exception);
            }
        }
    }

    private void RaiseControlEvent<T>(EventHandler<T>? handler, T value)
    {
        if (Volatile.Read(ref _closing) != 0 || State is not RealtimeTransportState.Connected)
        {
            return;
        }

        InvokeSubscribers(handler, value);
    }

    private void InvokeSubscribers<T>(EventHandler<T>? handler, T value)
    {
        if (handler is null)
        {
            return;
        }

        foreach (var subscriber in handler.GetInvocationList())
        {
            try
            {
                ((EventHandler<T>)subscriber)(this, value);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Исключение одного подписчика изолировано и не должно прерывать control pump
                // или переводить транспорт в Failed.
                ObserveFailure(exception);
            }
        }
    }

    private void EnsureConnected()
    {
        if (State is not RealtimeTransportState.Connected)
        {
            throw new RealtimeTransportClosedException("Transport-сессия не готова к отправке control-сообщения.");
        }
    }

    /// <summary>
    /// Отправляет один control-кадр с ограничением <see cref="SipsorceryTransportOptions.ControlWriteTimeout"/>;
    /// транзиентная ошибка при живом соединении наблюдаема, закрытый канал сохраняет контракт Failed/closed.
    /// </summary>
    internal async Task SendControlFrameAsync(
        Func<CancellationToken, Task> send,
        CancellationToken cancellationToken)
    {
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetimeToken);
        Task sendTask;
        try
        {
            sendTask = send(linkedCts.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw TranslateSendFailure(exception, cancellationToken);
        }

        var timeoutTask = Task.Delay(_controlWriteTimeout, _timeProvider, linkedCts.Token);
        var completed = await Task.WhenAny(sendTask, timeoutTask).ConfigureAwait(false);
        if (!ReferenceEquals(completed, timeoutTask) || !timeoutTask.IsCompletedSuccessfully)
        {
            try
            {
                await AwaitSendTaskAsync(sendTask, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await CancelTimeoutTaskAsync(linkedCts, timeoutTask).ConfigureAwait(false);
            }

            return;
        }

        // Если запись успела завершиться успешно одновременно с таймером, кадр уже записан:
        // не подменяем результат на TimeoutException.
        if (sendTask.IsCompletedSuccessfully)
        {
            return;
        }

        // Таймаут записи при живом соединении не является отказом сессии: отменяем операцию
        // и дожидаемся send-задачи, чтобы освободить _sendLock signaling-соединения.
        linkedCts.Cancel();
        Exception? sendException = null;
        try
        {
            await sendTask.ConfigureAwait(false);
            return;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Ошибка отменённой записи наблюдаема, но не должна маскировать таймаут.
            sendException = exception;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(
                "Отправка control-сообщения отменена.",
                sendException,
                cancellationToken);
        }

        if (State is not RealtimeTransportState.Connected || _signalingConnection.IsClosed)
        {
            FailSession(SignalingErrors.MediaFlowLost());
            throw sendException is null
                ? new RealtimeTransportClosedException(
                    "Control-сообщение не отправлено: signaling-канал потерян.")
                : new RealtimeTransportClosedException(
                    "Control-сообщение не отправлено: signaling-канал потерян.",
                    sendException);
        }

        var timeoutException = new TimeoutException(
            $"Отправка control-сообщения превысила таймаут {_controlWriteTimeout}.",
            sendException);
        ObserveFailure(timeoutException);
        throw timeoutException;
    }

    private static async Task CancelTimeoutTaskAsync(
        CancellationTokenSource linkedCts,
        Task timeoutTask)
    {
        if (timeoutTask.IsCompleted)
        {
            return;
        }

        linkedCts.Cancel();
        try
        {
            await timeoutTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Отмена таймера после завершения записи — штатное освобождение ожидания.
        }
    }

    private async Task AwaitSendTaskAsync(Task sendTask, CancellationToken cancellationToken)
    {
        try
        {
            await sendTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw TranslateSendFailure(exception, cancellationToken);
        }
    }

    private Exception TranslateSendFailure(Exception exception, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            // Отмена вызывающим (например, таймаут отправки Settings) не является отказом сессии:
            // запись могла завершиться IOException/ObjectDisposedException после отмены токена —
            // возвращаем контрактную отмену без FailSession/Abort.
            return exception is OperationCanceledException
                ? exception
                : new OperationCanceledException(
                    "Отправка control-сообщения отменена.",
                    exception,
                    cancellationToken);
        }

        if (State is not RealtimeTransportState.Connected || _signalingConnection.IsClosed)
        {
            // Обрыв/закрытие signaling-канала (включая отказ сессии) сохраняет контракт
            // FailSession + RealtimeTransportClosedException.
            FailSession(SignalingErrors.MediaFlowLost());
            return new RealtimeTransportClosedException(
                "Control-сообщение не отправлено: signaling-канал потерян.",
                exception);
        }

        // Транзиентная ошибка записи при живом соединении: сессия остаётся Connected,
        // ошибка наблюдаема, вызывающий получает исходное исключение без FailSession/Abort.
        ObserveFailure(exception);
        return exception;
    }

    private void OnRtpPacketReceived(IPEndPoint remoteEndPoint, SDPMediaTypesEnum mediaType, RTPPacket rtpPacket)
    {
        if (mediaType != SDPMediaTypesEnum.audio)
        {
            return;
        }

        var payload = rtpPacket.Payload;
        if (payload is null || payload.Length == 0)
        {
            return;
        }

        // Разрыв RTP-последовательности сообщается координатору для in-band FEC-восстановления.
        var lostFramesBefore = _rtpSequenceTracker.Observe((ushort)rtpPacket.Header.SequenceNumber);

        // Bounded drop-oldest: при перегрузке старые кадры теряются, transport-поток не блокируется.
        _receiveQueue.Writer.TryWrite(new ReceivedAudioFrame(payload.ToArray(), lostFramesBefore));
    }

    private void OnConnectionStateChanged(RTCPeerConnectionState state)
    {
        if (Volatile.Read(ref _closing) == 1)
        {
            return;
        }

        // disconnected допускает восстановление ICE; failed/closed — терминальная потеря media-пути.
        if (state is RTCPeerConnectionState.failed or RTCPeerConnectionState.closed)
        {
            FailSession(SignalingErrors.MediaFlowLost());
        }
    }

    private void FailSession(Error error)
    {
        lock (_sync)
        {
            var current = State;
            if (current is RealtimeTransportState.Failed or RealtimeTransportState.Closed)
            {
                return;
            }

            Volatile.Write(ref _state, (int)RealtimeTransportState.Failed);
            _lastError = error;
        }

        _receiveQueue.Writer.TryComplete();
        _sendQueue.Writer.TryComplete();
        _lifetimeCts.Cancel();
        // Прерываем signaling-сокет и отменяем зависшие control-отправки/чтения, иначе
        // ожидающие _sendLock задачи и pump-ы остаются заблокированными после отказа.
        _signalingConnection.Abort();
        RaiseStateChanged(new RealtimeTransportStateChangedEventArgs(RealtimeTransportState.Failed, error));
    }

    private async Task CloseCoreAsync(CancellationToken cancellationToken)
    {
        bool notifyClosed;
        lock (_sync)
        {
            Interlocked.Exchange(ref _closing, 1);
            notifyClosed = State != RealtimeTransportState.Closed;
            Volatile.Write(ref _state, (int)RealtimeTransportState.Closed);
        }

        _lifetimeCts.Cancel();
        try
        {
            await SendByeWithinGraceAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ObserveFailure(exception);
        }

        // Сначала даём pump-ам завершиться по общей отмене; если I/O залип, прерываем
        // signaling сокет и дожидаемся фактического завершения pump до Dispose ресурсов.
        var pumpsCompleted = await WaitForPumpsAsync().ConfigureAwait(false);
        if (!pumpsCompleted)
        {
            _signalingConnection.Abort();
            pumpsCompleted = await WaitForPumpsAsync().ConfigureAwait(false);
        }

        if (pumpsCompleted)
        {
            await GetOrStartCleanupAsync().ConfigureAwait(false);
            if (notifyClosed)
            {
                RaiseStateChanged(new RealtimeTransportStateChangedEventArgs(RealtimeTransportState.Closed));
            }

            return;
        }

        // Pump не завершился даже после Abort: ресурсы, которые он использует, нельзя
        // освобождать молча. Эскалируем таймаут и откладываем очистку до фактического
        // завершения pump, не блокируя CloseAsync бесконечно.
        ObserveFailure(new TimeoutException(
            "Realtime transport pumps did not stop after Abort; cleanup deferred until pumps finish."));
        _ = RunDeferredCleanupAsync(notifyClosed);
    }

    private Task GetOrStartCleanupAsync()
    {
        lock (_sync)
        {
            return _cleanupTask ??= CleanupResourcesAsync();
        }
    }

    private async Task RunDeferredCleanupAsync(bool notifyClosed)
    {
        try
        {
            await Task.WhenAll(GetPumpTasks()).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ObserveFailure(exception);
        }
        finally
        {
            await GetOrStartCleanupAsync().ConfigureAwait(false);
            if (notifyClosed)
            {
                RaiseStateChanged(new RealtimeTransportStateChangedEventArgs(RealtimeTransportState.Closed));
            }
        }
    }

    private List<Task> GetPumpTasks()
    {
        var pumps = new List<Task>(5)
        {
            _sendPumpTask,
            _controlPumpTask,
            _heartbeatPumpTask
        };
        if (Volatile.Read(ref _pendingPingTask) is { } pendingPing)
        {
            pumps.Add(pendingPing);
        }

        lock (_sync)
        {
            if (_pendingPongTask is { } pendingPong)
            {
                pumps.Add(pendingPong);
            }
        }

        return pumps;
    }

    private async Task<bool> WaitForPumpsAsync()
    {
        var pumps = GetPumpTasks();
        try
        {
            await Task.WhenAll(pumps).WaitAsync(PumpShutdownTimeout).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ObserveFailure(exception);
            return pumps.All(static pump => pump.IsCompleted);
        }
    }

    private async Task CleanupResourcesAsync()
    {
        try
        {
            _peerConnection.OnRtpPacketReceived -= OnRtpPacketReceived;
            _peerConnection.onconnectionstatechange -= OnConnectionStateChanged;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ObserveFailure(exception);
        }

        try
        {
            await _signalingConnection.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ObserveFailure(exception);
        }

        _receiveQueue.Writer.TryComplete();
        _sendQueue.Writer.TryComplete();

        try
        {
            _peerConnection.Close("monitoring session closed");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ObserveFailure(exception);
        }

        try
        {
            _peerConnection.Dispose();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ObserveFailure(exception);
        }

        try
        {
            _lifetimeCts.Dispose();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ObserveFailure(exception);
        }
    }

    private async Task SendByeWithinGraceAsync(CancellationToken cancellationToken)
    {
        if (_signalingConnection.IsClosed)
        {
            return;
        }

        using var graceCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        graceCts.CancelAfter(GracefulCloseTimeout);
        try
        {
            await _signalingConnection.SendByeAsync(graceCts.Token).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Токен ограничивает только ожидание graceful shutdown; локальное закрытие продолжается.
        }
    }

    private void RaiseStateChanged(RealtimeTransportStateChangedEventArgs args)
    {
        var handler = StateChanged;
        if (handler is null)
        {
            return;
        }

        foreach (var subscriber in handler.GetInvocationList())
        {
            try
            {
                ((EventHandler<RealtimeTransportStateChangedEventArgs>)subscriber)(this, args);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                ObserveFailure(exception);
            }
        }
    }

    private void ObserveFailure(Exception exception)
    {
        var observer = _failureObserver;
        if (observer is not null)
        {
            try
            {
                observer(exception);
            }
            catch (Exception observedException) when (observedException is not OutOfMemoryException)
            {
                // Наблюдатель диагностики не должен ломать транспорт/очистку.
            }

            return;
        }

        // Безопасное наблюдение без PII/секретов: только тип исключения.
        Trace.TraceWarning("RealtimeTransport failure: " + exception.GetType().Name);
    }
}
