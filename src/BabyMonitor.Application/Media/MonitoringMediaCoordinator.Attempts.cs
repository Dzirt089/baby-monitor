using System.Threading.Channels;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Media;

public sealed partial class MonitoringMediaCoordinator
{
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
        // Раннее состояние настроек Child создаётся до PublishConnected/capture.StartAsync:
        // Settings, пришедший в окне старта, не теряется и подтверждается сразу.
        var childRuntimeSettings = new ChildRuntimeSettings();
        var childSettingsAckChannel = Channel.CreateBounded<AudioDetectionSettingsSnapshot>(
            new BoundedChannelOptions(ControlAckQueueCapacity)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest
            });
        using var childControlPumpCts = new CancellationTokenSource();
        EventHandler<AudioDetectionSettingsSnapshot>? childSettingsHandler = null;
        Task? childSettingsAckPumpTask = null;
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
            // Подписка на SettingsReceived до capture.StartAsync/PublishConnected: ранний Settings
            // не теряется и применяется media-циклом; SettingsAck ставится после применения и
            // публикации applied-снимка (M16).
            childSettingsHandler = (_, settings) => childRuntimeSettings.Update(settings);
            transport.SettingsReceived += childSettingsHandler;
            childSettingsAckPumpTask = PumpChildSettingsAcksAsync(
                transport,
                childSettingsAckChannel.Reader,
                childControlPumpCts.Token);
            UpdateTransportState(transport.State);
            var connectedAt = PublishConnected();

            var captureResult = await _capture.StartAsync(new AudioCaptureOptions(_codec.Format), setupToken);
            if (Volatile.Read(ref setupTimedOut[0]))
            {
                if (captureResult.IsSuccess)
                {
                    capture = captureResult.Value;
                    SetCaptureActive(true);
                }

                return AttemptOutcome.SetupFailure(CreateReconnectTimeoutError());
            }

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
                childRuntimeSettings,
                childSettingsAckChannel.Writer,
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

            if (transport is not null && childSettingsHandler is not null)
            {
                transport.SettingsReceived -= childSettingsHandler;
            }

            childSettingsAckChannel.Writer.TryComplete();
            CancelQuietly(childControlPumpCts);
            if (childSettingsAckPumpTask is not null)
            {
                try
                {
                    await childSettingsAckPumpTask;
                }
                catch (OperationCanceledException)
                {
                    // Штатное завершение pump-а подтверждений при остановке попытки.
                }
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
                        catch (Exception exception)
                        {
                            // Pending MoveNextAsync мог завершиться non-OCE (malformed discovery):
                            // исход попытки уже определён выше, cleanup не маскирует его.
                            NotifyCleanupFailure(exception);
                        }
                    }
                }
                finally
                {
                    try
                    {
                        await peers.DisposeAsync();
                    }
                    catch (Exception exception)
                    {
                        // Best effort: Dispose async-iterator не подменяет исходную typed ошибку;
                        // исключения cleanup не пробрасываем и другие ресурсы не пропускаем.
                        NotifyCleanupFailure(exception);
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

            var playbackResult = await _playback.StartAsync(new AudioPlaybackOptions(_codec.Format), setupToken);
            if (Volatile.Read(ref setupTimedOut[0]))
            {
                if (playbackResult.IsSuccess)
                {
                    playback = playbackResult.Value;
                    SetPlaybackActive(true);
                }

                return AttemptOutcome.SetupFailure(CreateReconnectTimeoutError());
            }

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
}
