using System.Threading.Channels;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Media;

public sealed partial class MonitoringMediaCoordinator
{
    private async Task<AttemptOutcome> RunChildMediaLoopAsync(
        IRealtimeTransportSession transport,
        IAudioCaptureSession? capture,
        ChildRuntimeSettings runtimeSettings,
        ChannelWriter<AudioDetectionSettingsSnapshot> settingsAckWriter,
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
        // D8 (F24): локальный индикатор Child — детектор уровня по захваченному PCM (только
        // LevelPercent для снимка, attention не используется; настройки обновляются из Settings).
        var childLevelDetector = new AudioLevelDetector();
        var childAudioProcessor = new ChildAudioProcessor();
        var initialState = runtimeSettings.Capture();
        var appliedChildSettings = initialState.Settings;
        var lastAcknowledgedSettingsVersion = 0L;
        var observedSettingsVersion = initialState.Version;
        childAudioProcessor.UpdateSettings(appliedChildSettings);
        childLevelDetector.UpdateOptions(
            AudioSensitivityPresets.CreateOptions(appliedChildSettings.Sensitivity, appliedChildSettings.AutoCalibrate));
        var childCryDetector = CreateChildCryDetector(runtimeSettings);
        var cryTransmitGate = new CryTransmitGate(_timeProvider, CryTransmitHoldDuration);
        var lastSentCrySignal = new CrySignal(Active: false, Confirmed: false);
        var lastCrySentAt = DateTimeOffset.MinValue;
        UpdateChildAppliedSettings(appliedChildSettings);
        var initialClassifierAvailable = childCryDetector is not null && childCryDetector.IsAvailable;
        var initialGateOpen = cryTransmitGate.Update(
            new CrySignal(Active: false, Confirmed: false),
            appliedChildSettings.CryAiEnabled,
            initialClassifierAvailable);
        UpdateChildTransmitControlState(
            DetermineChildCryState(childCryDetector, appliedChildSettings),
            initialGateOpen);
        if (initialState.Version > 0 && ReferenceEquals(appliedChildSettings, runtimeSettings.Current))
        {
            // Ранний Settings, пришедший до старта media-цикла: применяем и подтверждаем после
            // публикации applied-снимка (M16).
            lastAcknowledgedSettingsVersion = initialState.Version;
            settingsAckWriter.TryWrite(appliedChildSettings);
        }

        void ApplyChildRuntimeSettingsIfChanged()
        {
            var state = runtimeSettings.Capture();
            observedSettingsVersion = state.Version;
            if (!ReferenceEquals(appliedChildSettings, state.Settings))
            {
                appliedChildSettings = state.Settings;
                childAudioProcessor.UpdateSettings(state.Settings);
                childLevelDetector.UpdateOptions(
                    AudioSensitivityPresets.CreateOptions(state.Settings.Sensitivity, state.Settings.AutoCalibrate));
                UpdateChildAppliedSettings(state.Settings);
            }

            if (state.Version > lastAcknowledgedSettingsVersion
                && ReferenceEquals(appliedChildSettings, state.Settings))
            {
                // SettingsAck ставится только после фактического применения и публикации
                // applied-снимка; повторный снимок подтверждается без повторного применения (M16).
                lastAcknowledgedSettingsVersion = state.Version;
                settingsAckWriter.TryWrite(state.Settings);
            }
        }

        async ValueTask<Error?> TrySendChildCryStateAsync(CrySignal signal, CancellationToken token)
        {
            var now = _timeProvider.GetUtcNow();
            if (signal.Equals(lastSentCrySignal) && now - lastCrySentAt < ControlResendInterval)
            {
                return null;
            }

            try
            {
                await transport.SendCryStateAsync(signal, token).ConfigureAwait(false);
                lastSentCrySignal = signal;
                lastCrySentAt = now;
                return null;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (RealtimeTransportClosedException)
            {
                return transport.LastError ?? CreateMediaFlowLostError();
            }
            catch (Exception) when (token.IsCancellationRequested)
            {
                throw new OperationCanceledException(token);
            }
            catch (Exception exception)
            {
                return MapAdapterFailure(exception);
            }
        }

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

        Task? childSettingsChangeTask = null;
        PeriodicTimer? pauseTimer = null;
        Task<bool>? pauseTickTask = null;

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
            if (childCryDetector is not null)
            {
                await childCryDetector.StartAsync(mediaCts.Token).ConfigureAwait(false);
            }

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
                    // Настройки применяются в начале каждой итерации одинаково для активной
                    // ветки и ветки тишины/паузы (микрофон занят).
                    ApplyChildRuntimeSettingsIfChanged();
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

                        // M-7: TrySendSilenceFrameAsync обнулил pcmBuffer — локальный индикатор Child
                        // должен спадать на тишине, а не застывать на последнем уровне до Stop.
                        childLevelDetector.Process(pcmBuffer.AsSpan(0, pcmFrameBytes));
                        UpdateAudioLevelPercent(childLevelDetector.LevelPercent, mediaCts.Token);

                        // M12: в ветке паузы детектор плача получает тишину (окно не должно хранить
                        // pre-call аудио), а гейт/статус/CryState обновляются как в активной ветке.
                        childCryDetector?.PushFrame(pcmBuffer.AsSpan(0, pcmFrameBytes));
                        var pauseCryAiEnabled = appliedChildSettings.CryAiEnabled;
                        var pauseClassifierAvailable = childCryDetector is not null && childCryDetector.IsAvailable;
                        var pauseCryActive = childCryDetector is not null
                            && pauseCryAiEnabled
                            && pauseClassifierAvailable
                            && childCryDetector.IsReady;
                        var pauseSignal = new CrySignal(
                            pauseCryActive,
                            pauseCryActive && childCryDetector!.IsCryConfirmed);
                        var pauseGateOpen = cryTransmitGate.Update(
                            pauseSignal,
                            pauseCryAiEnabled,
                            pauseClassifierAvailable);
                        UpdateChildTransmitControlState(
                            DetermineChildCryState(childCryDetector, appliedChildSettings),
                            pauseGateOpen);
                        UpdateChildTransmitPauseState(false);
                        if (childCryDetector is not null)
                        {
                            var pauseCryError = await TrySendChildCryStateAsync(pauseSignal, mediaCts.Token);
                            if (pauseCryError is not null)
                            {
                                return AttemptOutcome.SessionLost(
                                    pauseCryError,
                                    ReasonFromError(pauseCryError),
                                    mediaFlowing);
                            }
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

                        // Один PeriodicTimer на попытку вместо linked CTS/Task.Delay на каждые
                        // 20 мс; Settings-сигнал будит ветку паузы немедленно.
                        pauseTimer ??= new PeriodicTimer(TimeSpan.FromMilliseconds(20), _timeProvider);
                        pauseTickTask ??= pauseTimer.WaitForNextTickAsync(mediaCts.Token).AsTask();
                        childSettingsChangeTask ??= runtimeSettings.WaitForChangeAsync(
                            observedSettingsVersion,
                            mediaCts.Token);
                        var pauseCompleted = await Task.WhenAny(pauseTickTask, childSettingsChangeTask);
                        if (ReferenceEquals(pauseCompleted, childSettingsChangeTask))
                        {
                            childSettingsChangeTask = null;
                            ApplyChildRuntimeSettingsIfChanged();
                        }
                        else
                        {
                            pauseTickTask = null;
                        }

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

                    while (true)
                    {
                        childSettingsChangeTask ??= runtimeSettings.WaitForChangeAsync(
                            observedSettingsVersion,
                            mediaCts.Token);
                        var completed = await Task.WhenAny(readTask, failure.Task, childSettingsChangeTask);
                        if (completed == failure.Task)
                        {
                            var error = await failure.Task;
                            await CancelAndObserveAsync(mediaCts, readTask);
                            return AttemptOutcome.SessionLost(error, ReasonFromError(error), mediaFlowing);
                        }

                        if (ReferenceEquals(completed, childSettingsChangeTask))
                        {
                            childSettingsChangeTask = null;
                            ApplyChildRuntimeSettingsIfChanged();
                            if (mediaCts.IsCancellationRequested)
                            {
                                throw new OperationCanceledException(mediaCts.Token);
                            }

                            if (readTask.IsCompleted)
                            {
                                break;
                            }

                            continue;
                        }

                        break;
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
                        ApplyChildRuntimeSettingsIfChanged();
                        {
                            var frameSpan = pcmBuffer.AsSpan(offset, pcmFrameBytes);

                            // Детектор плача получает сырой PCM до усиления и шумоподавления: иначе
                            // пресет VeryHigh/подавитель искажали бы признаки плача.
                            childCryDetector?.PushFrame(frameSpan);

                            childAudioProcessor.ProcessFrame(frameSpan);
                            childLevelDetector.Process(frameSpan);
                        }

                        UpdateAudioLevelPercent(childLevelDetector.LevelPercent, mediaCts.Token);

                        var cryAiEnabled = appliedChildSettings.CryAiEnabled;
                        var classifierAvailable = childCryDetector is not null && childCryDetector.IsAvailable;
                        var cryActive = childCryDetector is not null
                            && cryAiEnabled
                            && classifierAvailable
                            && childCryDetector.IsReady;
                        var signal = new CrySignal(
                            cryActive,
                            cryActive && childCryDetector!.IsCryConfirmed);
                        var gateOpen = cryTransmitGate.Update(signal, cryAiEnabled, classifierAvailable);
                        UpdateChildTransmitControlState(
                            DetermineChildCryState(childCryDetector, appliedChildSettings),
                            gateOpen);
                        UpdateChildTransmitPauseState(cryActive && !gateOpen);

                        if (childCryDetector is not null)
                        {
                            var cryError = await TrySendChildCryStateAsync(signal, mediaCts.Token);
                            if (cryError is not null)
                            {
                                return AttemptOutcome.SessionLost(
                                    cryError,
                                    ReasonFromError(cryError),
                                    mediaFlowing);
                            }
                        }

                        // Гейт управляет только передачей: пока ИИ плача не активен (окно не
                        // набрано, ИИ выключен или классификатор недоступен), кадры идут как раньше.
                        // Локальный индикатор и детектор работают всегда.
                        if (!cryActive || gateOpen)
                        {
                            int encodedBytes;
                            try
                            {
                                encodedBytes = _codec.Encode(
                                    pcmBuffer.AsSpan(offset, pcmFrameBytes),
                                    encodedBuffer);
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
            pauseTimer?.Dispose();
            foreach (var pendingRelease in pendingReleases)
            {
                await pendingRelease;
            }

            await ReleaseCaptureAsync(currentCapture);

            if (childCryDetector is not null)
            {
                try
                {
                    await childCryDetector.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    NotifyCleanupFailure(exception);
                }
            }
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
        var cryAckChannel = Channel.CreateBounded<CrySignal>(new BoundedChannelOptions(ControlAckQueueCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest
        });
        using var controlPumpCts = new CancellationTokenSource();
        Task? cryAckPumpTask = null;
        Task? settingsLoopTask = null;
        var settingsSendGate = new SemaphoreSlim(1, 1);
        // mediaCts освобождается в конце метода (после finally): settings-loop завершается до
        // dispose, иначе EnsureSettingsSentAsync мог бы обратиться к уже освобождённому токену
        // (ObjectDisposedException) и подменить исход попытки.
        using var mediaCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        EventHandler<RealtimeTransportStateChangedEventArgs> transportHandler = (_, args) =>
        {
            UpdateTransportState(args.State);
            if (args.State is RealtimeTransportState.Failed or RealtimeTransportState.Closed)
            {
                failure.TrySetResult(args.Error ?? transport.LastError ?? CreateMediaFlowLostError());
            }
        };
        EventHandler<AudioDetectionSettingsSnapshot> settingsAckHandler = (_, settings) =>
            UpdatePeerConfirmedSettings(settings);
        EventHandler<CrySignal> cryStateHandler = (_, signal) =>
        {
            UpdateChildCryState(signal);
            cryAckChannel.Writer.TryWrite(signal);
        };

        transport.StateChanged += transportHandler;
        transport.SettingsAckReceived += settingsAckHandler;
        transport.CryStateReceived += cryStateHandler;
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

            using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(mediaCts.Token);
            if (cryDetector is not null)
            {
                await cryDetector.StartAsync(mediaCts.Token).ConfigureAwait(false);
            }

            cryAckPumpTask = PumpParentControlAsync(
                transport,
                cryAckChannel.Reader,
                failure,
                controlPumpCts.Token);

            AudioDetectionSettingsSnapshot? lastSentSettings = null;
            var lastSentAt = DateTimeOffset.MinValue;
            Error? settingsSendError = null;

            async ValueTask<bool> EnsureSettingsSentAsync()
            {
                await settingsSendGate.WaitAsync(mediaCts.Token).ConfigureAwait(false);
                try
                {
                    GetCurrentSettingsFields(out var preset, out var autoCalibrate, out var cryAiEnabled);
                    var snapshot = new AudioDetectionSettingsSnapshot(preset, autoCalibrate, cryAiEnabled);
                    var now = _timeProvider.GetUtcNow();
                    if (lastSentSettings == snapshot
                        && (IsPeerSettingsConfirmed(snapshot) || now - lastSentAt < ControlResendInterval))
                    {
                        return true;
                    }

                    using var sendCts = CancellationTokenSource.CreateLinkedTokenSource(mediaCts.Token);
                    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(mediaCts.Token);
                    Task sendTask;
                    try
                    {
                        sendTask = transport.SendSettingsAsync(snapshot, sendCts.Token);
                    }
                    catch (OperationCanceledException) when (mediaCts.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (RealtimeTransportClosedException)
                    {
                        settingsSendError = transport.LastError ?? CreateMediaFlowLostError();
                        return false;
                    }
                    catch (Exception exception)
                    {
                        settingsSendError = MapAdapterFailure(exception);
                        return false;
                    }

                    var timeoutTask = Task.Delay(ControlSendTimeout, _timeProvider, timeoutCts.Token);
                    var completedSend = await Task.WhenAny(sendTask, timeoutTask).ConfigureAwait(false);
                    if (!ReferenceEquals(completedSend, sendTask))
                    {
                        if (mediaCts.IsCancellationRequested)
                        {
                            throw new OperationCanceledException(mediaCts.Token);
                        }

                        CancelQuietly(sendCts);
                        ObserveSettingsSendTask(sendTask);
                        settingsSendError = new Error(
                            RealtimeTransportErrorCodes.MediaFlowLost,
                            "Отправка Settings не завершилась за отведённое время.");
                        return false;
                    }

                    timeoutCts.Cancel();
                    try
                    {
                        await sendTask.ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (mediaCts.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (RealtimeTransportClosedException)
                    {
                        settingsSendError = transport.LastError ?? CreateMediaFlowLostError();
                        return false;
                    }
                    catch (Exception exception)
                    {
                        settingsSendError = MapAdapterFailure(exception);
                        return false;
                    }

                    lastSentSettings = snapshot;
                    lastSentAt = now;
                    return true;
                }
                finally
                {
                    settingsSendGate.Release();
                }
            }

            // M04: watchdog стартует до ожидания начальной отправки Settings, чтобы зависший
            // control-await не оставлял попытку без наблюдения failure (first-frame/heartbeat).
            var mediaFlowingFlag = new bool[1];
            using var watchdog = StartMediaWatchdog(
                failure,
                mediaFlowingFlag,
                heartbeatSeen,
                attemptGeneration,
                connectedAt,
                isReconnect);

            if (!await EnsureSettingsSentAsync())
            {
                return AttemptOutcome.SessionLost(
                    settingsSendError!,
                    ReasonFromError(settingsSendError!),
                    mediaFlowing);
            }

            // Периодический повтор Settings по таймеру TimeProvider независимо от прихода
            // аудиокадров: закрывает случай, когда поток кадров не идёт (или Settings потерян),
            // пока Child не подтвердит снимок через SettingsAck.
            settingsLoopTask = RunParentSettingsLoopAsync(EnsureSettingsSentAsync, failure, () => settingsSendError, controlPumpCts.Token);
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
                                _telemetry.RecordDropped();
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
                            // Settings отправляет отдельный timer-loop (RunParentSettingsLoopAsync)
                            // независимо от приходящих кадров: кадровый путь не ждёт отправку и не
                            // завершает сессию при её временной ошибке.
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
                            if (attention != attentionActive)
                            {
                                attentionActive = attention;
                                SetAttentionActive(attention);
                                playback?.SetAttention(attention);
                            }

                            if (_role is DeviceRole.Parent)
                            {
                                UpdateAudioLevelPercent(levelDetector.LevelPercent, mediaCts.Token);
                                UpdateCryAiDiagnostics(cryDetector, mediaCts.Token);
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
                            _telemetry.RecordRecovered();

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
            transport.SettingsAckReceived -= settingsAckHandler;
            transport.CryStateReceived -= cryStateHandler;
            foreach (var pendingRelease in pendingReleases)
            {
                await pendingRelease;
            }

            await ReleasePlaybackAsync(playback);
            cryAckChannel.Writer.TryComplete();
            CancelQuietly(controlPumpCts);
            CancelQuietly(mediaCts);
            if (settingsLoopTask is not null)
            {
                try
                {
                    await settingsLoopTask;
                }
                catch (OperationCanceledException)
                {
                    // Штатное завершение периодического повтора Settings при остановке попытки.
                }
            }

            if (cryAckPumpTask is not null)
            {
                try
                {
                    await cryAckPumpTask;
                }
                catch (OperationCanceledException)
                {
                    // Штатное завершение pump-а подтверждений при остановке попытки.
                }
            }

            settingsSendGate.Dispose();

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

}
