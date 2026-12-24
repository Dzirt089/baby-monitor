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
    private void PublishLiveRefresh()
    {
        if (!_terminalPublicationGate.Wait(0))
        {
            return;
        }

        MediaSessionSnapshot? snapshot = null;
        SnapshotDispatcher? handler = null;
        try
        {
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
                handler = CaptureSnapshotDispatcher();
            }
        }
        finally
        {
            _terminalPublicationGate.Release();
        }

        if (snapshot is not null && IsCurrentLiveSnapshot(snapshot))
        {
            handler?.Invoke(this, snapshot);
        }
    }

    private MediaSessionWatchdog StartMediaWatchdog(
        TaskCompletionSource<Error> failure,
        bool[] mediaFlowing,
        bool[] heartbeatSeen,
        long attemptGeneration,
        DateTimeOffset connectedAt,
        bool isReconnect)
    {
        var watchdog = new MediaSessionWatchdog(
            _role,
            _healthMonitor,
            _timeProvider,
            connectedAt,
            isReconnect,
            onFailure: error => failure.TrySetResult(error),
            onAlarm: () => ActivateMediaAlarm(attemptGeneration),
            isMediaStallSuppressed: IsChildCryGatePaused);
        watchdog.Start(mediaFlowing, heartbeatSeen, attemptGeneration);
        return watchdog;
    }

    private void PublishAdvertising(bool initial)
    {
        if (!initial)
        {
            return;
        }

        // Гейт берём неблокирующе: переход в Advertising не теряется, если гейт занят
        // кратковременной live-публикацией; от Stopping/terminal защищает проверка под _sync.
        var gateAcquired = _terminalPublicationGate.Wait(0);

        MediaSessionSnapshot? snapshot = null;
        SnapshotDispatcher? handler = null;
        try
        {
            lock (_sync)
            {
                if (_disposed
                    || _stopRequested
                    || _snapshot is { IsTerminal: true })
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
                handler = CaptureSnapshotDispatcher();
            }
        }
        finally
        {
            if (gateAcquired)
            {
                _terminalPublicationGate.Release();
            }
        }

        if (snapshot is null)
        {
            return;
        }

        lock (_sync)
        {
            var isStopPhase = IsStopPhaseState(snapshot.State);
            if (_disposed
                || _snapshot is not { } current
                || !ReferenceEquals(current, snapshot)
                || (_stopRequested && !isStopPhase)
                || (current.IsTerminal && !isStopPhase))
            {
                return;
            }
        }

        handler?.Invoke(this, snapshot);
    }

    private void PublishDiscovering(bool initial)
    {
        if (!initial)
        {
            return;
        }

        // Гейт берём неблокирующе: переход в Discovering не теряется, если гейт занят
        // кратковременной live-публикацией; от Stopping/terminal защищает проверка под _sync.
        var gateAcquired = _terminalPublicationGate.Wait(0);

        MediaSessionSnapshot? snapshot = null;
        SnapshotDispatcher? handler = null;
        try
        {
            lock (_sync)
            {
                if (_disposed
                    || _stopRequested
                    || _snapshot is { IsTerminal: true })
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
                handler = CaptureSnapshotDispatcher();
            }
        }
        finally
        {
            if (gateAcquired)
            {
                _terminalPublicationGate.Release();
            }
        }

        if (snapshot is null)
        {
            return;
        }

        lock (_sync)
        {
            var isStopPhase = IsStopPhaseState(snapshot.State);
            if (_disposed
                || _snapshot is not { } current
                || !ReferenceEquals(current, snapshot)
                || (_stopRequested && !isStopPhase)
                || (current.IsTerminal && !isStopPhase))
            {
                return;
            }
        }

        handler?.Invoke(this, snapshot);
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
        // Гейт берём неблокирующе, но переход в Reconnecting и сброс live-полей выполняем
        // независимо от того, занят ли он: иначе при конкурентной terminal/live-публикации
        // теряются и состояние переподключения, и сброшенный уровень/диагностика. Порядок с
        // Stopping/terminal защищает проверка остановки и терминального снимка под _sync:
        // StopAsync выставляет _stopRequested до захвата гейта, а terminal-снимок заменяет _snapshot.
        var gateAcquired = _terminalPublicationGate.Wait(0);

        MediaSessionSnapshot? snapshot = null;
        SnapshotDispatcher? handler = null;
        try
        {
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

                if (_session.State is MonitoringState.Degraded)
                {
                    _session.BeginReconnecting();
                }

                // В переподключении воспроизводимого звука нет: устаревший уровень не должен
                // оставаться в снимке, иначе UI показывает ненулевой «Уровень звука» при обрыве связи.
                _audioLevelPercent = 0;
                _cryAiDiagnostics = null;
                _attentionActive = false;
                _peerConfirmedSettings = null;
                _childCryActive = false;
                _childCryConfirmed = false;
                _lastChildCryStateAt = null;
                _childCryStatus = null;
                _childAppliedSettings = null;
                _childTransmitGateOpen = false;
                _controlStateVersion++;
                _lastAudioLevelPublishAtUnixMilliseconds = -1;

                // Снимок публикуем принудительно: даже если State/Error уже Reconnecting,
                // сброшенные live-поля обязаны дойти до подписчиков событием.
                snapshot = CreateSnapshotLocked(MediaSessionState.Reconnecting, null);
                _snapshot = snapshot;
                handler = CaptureSnapshotDispatcher();
            }
        }
        finally
        {
            if (gateAcquired)
            {
                _terminalPublicationGate.Release();
            }
        }

        if (snapshot is not null && IsCurrentLiveSnapshot(snapshot))
        {
            handler?.Invoke(this, snapshot);
        }
    }

    private async Task PublishFailedAsync(Error error, Action<MonitoringSession> domainTransition)
    {
        await _terminalPublicationGate.WaitAsync();
        try
        {
            PublishTransition(MediaSessionState.Failed, error, domainTransition);
        }
        finally
        {
            _terminalPublicationGate.Release();
        }
    }

    private async Task FailStartup(Error error)
    {
        await PublishFailedAsync(error, session =>
        {
            if (!session.IsTerminal)
            {
                session.MarkFailed(DisconnectReason.ConnectFailed);
            }
        });

        _startTcs?.TrySetResult(Result<MediaSessionSnapshot>.Failure(error));
    }

    private async Task FailTerminal(Error error)
    {
        await PublishFailedAsync(error, session =>
        {
            if (!session.IsTerminal)
            {
                session.MarkFailed(DisconnectReason.MediaFlowLost);
            }
        });

        _startTcs?.TrySetResult(Result<MediaSessionSnapshot>.Failure(error));
    }

    private async Task FailReconnect(Error error)
    {
        await PublishFailedAsync(error, session =>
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
        SnapshotDispatcher? handler = null;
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

            if (_snapshot is { IsTerminal: true } && !IsStopPhaseState(state))
            {
                // После terminal non-terminal переход не должен воскрешать сеанс и слать события.
                return;
            }

            if (_session is null)
            {
                return;
            }

            if (state is MediaSessionState.Failed)
            {
                // Failed-снимок и Snapshot должны совпадать: live-поля сбрасываем под тем же
                // lock, что и терминальный переход, чтобы поздний кадр их не вернул.
                _audioLevelPercent = 0;
                _cryAiDiagnostics = null;
                _attentionActive = false;
                _peerConfirmedSettings = null;
                _childCryActive = false;
                _childCryConfirmed = false;
                _lastChildCryStateAt = null;
                _childCryStatus = null;
                _childAppliedSettings = null;
                _childTransmitGateOpen = false;
                _controlStateVersion++;
                _lastAudioLevelPublishAtUnixMilliseconds = -1;
            }

            domainTransition?.Invoke(_session);
            snapshot = SetSnapshotLocked(state, error);
            handler = CaptureSnapshotDispatcher();
        }

        if (snapshot is null)
        {
            return;
        }

        // Между выходом из первого lock и вызовом подписчика другой поток мог опубликовать
        // Stopping/terminal или заменить снимок: устаревшее non-terminal событие не должно
        // прийти после них. Легитимные Stopping/Stopped/Failed доставляются как stop-phase.
        lock (_sync)
        {
            var isStopPhase = IsStopPhaseState(snapshot.State);
            if (_disposed
                || _snapshot is not { } current
                || !ReferenceEquals(current, snapshot)
                || (_stopRequested && !isStopPhase)
                || (current.IsTerminal && !isStopPhase))
            {
                return;
            }
        }

        handler?.Invoke(this, snapshot);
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
            _audioLevelPercent,
            _cryAiDiagnostics,
            _attentionActive,
            _peerConfirmedSettings,
            _childCryActive,
            _childCryConfirmed,
            _childCryStatus,
            _childAppliedSettings,
            _childTransmitGateOpen);
    }

    /// <summary>
    /// Записывает уровень звука Parent под тем же lock, что и терминальный снимок: поздний кадр
    /// не должен перезаписать 0 после остановки, освобождения или терминального снимка.
    /// Публикация снимка throttled (~10 Гц), чтобы UI-индикатор обновлялся без ожидания
    /// секундного live-refresh и без события на каждый 20-мс кадр.
    /// </summary>
    private void UpdateAudioLevelPercent(int level, CancellationToken token)
    {
        if (!_terminalPublicationGate.Wait(0))
        {
            return;
        }

        MediaSessionSnapshot? snapshot = null;
        SnapshotDispatcher? handler = null;
        var nowUnixMilliseconds = _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        try
        {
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
                var controlStateChanged = _publishedControlStateVersion != _controlStateVersion;
                if (!controlStateChanged
                    && _lastAudioLevelPublishAtUnixMilliseconds >= 0
                    && nowUnixMilliseconds - _lastAudioLevelPublishAtUnixMilliseconds
                        < AudioLevelPublishIntervalMilliseconds)
                {
                    return;
                }

                _lastAudioLevelPublishAtUnixMilliseconds = nowUnixMilliseconds;
                _publishedControlStateVersion = _controlStateVersion;
                snapshot = CreateSnapshotLocked(_snapshot.State, _snapshot.Error);
                _snapshot = snapshot;
                handler = CaptureSnapshotDispatcher();
            }
        }
        finally
        {
            _terminalPublicationGate.Release();
        }

        if (snapshot is not null && IsCurrentLiveSnapshot(snapshot))
        {
            handler?.Invoke(this, snapshot);
        }
    }

    /// <summary>
    /// Записывает диагностику ИИ плача Parent под тем же lock, что и терминальный снимок:
    /// поздний опрос не должен оживить данные после остановки, переподключения или освобождения.
    /// Снимок пересоздаётся только при фактической смене состояния/вероятности, чтобы не плодить
    /// события на каждый 20-мс кадр; при <paramref name="cryDetector"/> = null публикуется
    /// состояние по настройкам (Off/Unavailable).
    /// </summary>
    private void UpdateCryAiDiagnostics(CryDetector? cryDetector, CancellationToken token)
    {
        if (_role is not DeviceRole.Parent)
        {
            return;
        }

        var state = DetermineCryAiState(cryDetector);
        float? probability = state is CryAiDiagnosticsState.Active
            ? cryDetector!.LastProbability
            : null;
        var confirmed = state is CryAiDiagnosticsState.Active && cryDetector!.IsCryConfirmed;

        if (!_terminalPublicationGate.Wait(0))
        {
            return;
        }

        MediaSessionSnapshot? snapshot = null;
        SnapshotDispatcher? handler = null;
        try
        {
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

                if (_cryAiDiagnostics is { } current
                    && current.State == state
                    && current.CryConfirmed == confirmed
                    && Nullable.Equals(current.LastProbability, probability))
                {
                    return;
                }

                _cryAiDiagnostics = new CryAiDiagnostics(state, probability, confirmed);
                snapshot = CreateSnapshotLocked(_snapshot.State, _snapshot.Error);
                _snapshot = snapshot;
                handler = CaptureSnapshotDispatcher();
            }
        }
        finally
        {
            _terminalPublicationGate.Release();
        }

        if (snapshot is not null && IsCurrentLiveSnapshot(snapshot))
        {
            handler?.Invoke(this, snapshot);
        }
    }

    /// <summary>
    /// Состояние гейта ИИ плача по настройке и текущему детектору: выключенный тумблер даёт
    /// Off (DSP без гейта), отсутствующий/упавший классификатор — Unavailable (DSP-fallback),
    /// неполное окно до первого успешного инференса — WarmingUp, иначе Active.
    /// </summary>
    private CryAiDiagnosticsState DetermineCryAiState(CryDetector? cryDetector)
    {
        if (!(_crySettings?.CryAiEnabled ?? true))
        {
            return CryAiDiagnosticsState.Off;
        }

        if (cryDetector is null || !cryDetector.IsAvailable)
        {
            return CryAiDiagnosticsState.Unavailable;
        }

        return cryDetector.IsReady
            ? CryAiDiagnosticsState.Active
            : CryAiDiagnosticsState.WarmingUp;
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

    private MediaSessionTelemetry BuildTelemetryLocked() =>
        _telemetry.Build(_timeProvider, _telemetry.LastMediaFrameAt);

    private void RecordSentFrame() => _telemetry.RecordSent();

    private void RecordReceivedFrame() => _telemetry.RecordReceived();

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

        var media = heartbeat.Media;
        if (media is AudioFlowState.Stalled && IsChildCryGatePausedLocked())
        {
            // Гейт передачи Child закрыт по решению ИИ плача и CryState свежий: отсутствие
            // пакетов — ожидаемая пауза, а не потеря media flow, health не помечается Stalled.
            media = AudioFlowState.Inactive;
        }

        return new SessionHealth(control, media, _captureActive, _playbackActive);
    }

    /// <summary>
    /// true — гейт передачи Child сейчас закрыт по ИИ плача (ИИ активен, плач не подтверждён)
    /// и последний CryState свежий; в этом состоянии отсутствие медиапакетов ожидаемо.
    /// </summary>
    private bool IsChildCryGatePaused()
    {
        lock (_sync)
        {
            return IsChildCryGatePausedLocked();
        }
    }

    private bool IsChildCryGatePausedLocked()
    {
        if (_role is not DeviceRole.Parent
            || !_childCryActive
            || _childCryConfirmed
            || _lastChildCryStateAt is not { } lastCryStateAt)
        {
            return false;
        }

        return _timeProvider.GetUtcNow() - lastCryStateAt <= ChildCryStateFreshTimeout;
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

    private async Task FailUnrecoveredNetwork(int retryIndex)
    {
        var error = CreateNetworkWaitTimeoutError();
        if (retryIndex == 0)
        {
            await FailStartup(error);
            return;
        }

        PublishDegraded(DisconnectReason.NetworkChanged);
        PublishReconnecting();
        await FailReconnect(error);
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
