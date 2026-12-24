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

            // Reconnect-попытка остаётся в доменном Reconnecting до PublishConnected: иначе
            // SetupFailure до Connected оставлял бы доменную сессию в Connecting при
            // опубликованном Reconnecting (M03).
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
            if (session.State is MonitoringState.Reconnecting)
            {
                session.BeginConnecting();
            }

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
                _childCryStateReceived = false;
                _lastChildCryStateAt = null;
                _childCryStatus = null;
                _childAppliedSettings = null;
                _childTransmitGateOpen = false;
                ResetChildTransmitPauseLocked();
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
        var gateAcquired = await TryWaitTerminalPublicationGateAsync(CancellationToken.None);
        MediaSessionSnapshot? snapshot;
        SnapshotDispatcher? handler;
        try
        {
            (snapshot, handler) = PrepareTransition(MediaSessionState.Failed, error, domainTransition);
        }
        finally
        {
            if (gateAcquired)
            {
                _terminalPublicationGate.Release();
            }
        }

        if (snapshot is not null && IsTransitionPublishable(snapshot))
        {
            await DeliverStopPhaseSnapshotAsync(snapshot, handler);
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
                _childCryStateReceived = false;
                _lastChildCryStateAt = null;
                _childCryStatus = null;
                _childAppliedSettings = null;
                _childTransmitGateOpen = false;
                ResetChildTransmitPauseLocked();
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

    private (MediaSessionSnapshot? Snapshot, SnapshotDispatcher? Handler) PrepareTransition(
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
                return (null, null);
            }

            if (_stopRequested && !IsStopPhaseState(state))
            {
                // Позднее обновление после начала ручной остановки игнорируется: сеанс уже Stopping.
                return (null, null);
            }

            if (_snapshot is { IsTerminal: true } && !IsStopPhaseState(state))
            {
                // После terminal non-terminal переход не должен воскрешать сеанс и слать события.
                return (null, null);
            }

            if (_session is null)
            {
                return (null, null);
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
                _childCryStateReceived = false;
                _lastChildCryStateAt = null;
                _childCryStatus = null;
                _childAppliedSettings = null;
                _childTransmitGateOpen = false;
                ResetChildTransmitPauseLocked();
                _controlStateVersion++;
                _lastAudioLevelPublishAtUnixMilliseconds = -1;
            }

            domainTransition?.Invoke(_session);
            snapshot = SetSnapshotLocked(state, error);
            handler = CaptureSnapshotDispatcher();
        }

        return (snapshot, handler);
    }

    private bool IsTransitionPublishable(MediaSessionSnapshot snapshot)
    {
        // Между выходом из lock и вызовом подписчика другой поток мог опубликовать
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
                return false;
            }

            return true;
        }
    }

    /// <summary>
    /// Ожидает семафор с таймаутом по <see cref="TimeProvider"/> и отменой вызывающего.
    /// Возвращает true, если семафор захвачен (включая гонку «Release против таймаута» —
    /// тогда владение остаётся за вызывающим); false только при таймауте без захвата.
    /// </summary>
    private async Task<bool> WaitGateTaskWithTimeoutAsync(
        SemaphoreSlim gate,
        Task waitTask,
        CancellationTokenSource waitCts,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var timeoutTask = Task.Delay(timeout, _timeProvider, waitCts.Token);
        var completed = await Task.WhenAny(waitTask, timeoutTask).ConfigureAwait(false);
        if (ReferenceEquals(completed, waitTask))
        {
            waitCts.Cancel();
            await waitTask.ConfigureAwait(false);
            return true;
        }

        waitCts.Cancel();
        try
        {
            await waitTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }

        // Release успел раньше отмены: семафор захвачен, нельзя терять владение.
        if (cancellationToken.IsCancellationRequested)
        {
            gate.Release();
            cancellationToken.ThrowIfCancellationRequested();
        }

        return true;
    }

    private async Task<bool> TryWaitTerminalPublicationGateAsync(CancellationToken cancellationToken)
    {
        using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var waitTask = _terminalPublicationGate.WaitAsync(waitCts.Token);
        return await WaitGateTaskWithTimeoutAsync(
            _terminalPublicationGate,
            waitTask,
            waitCts,
            StartupPublicationTimeout,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Ставит stop/terminal-снимок в последовательную очередь доставки (Stopping → Stopped/Failed)
    /// и возвращает task этой доставки. Следующий снимок ждёт завершения предыдущего, поэтому
    /// подписчики не вызываются параллельно и порядок не инвертируется; ошибки наблюдаются через
    /// <see cref="NotifyCleanupFailure"/>.
    /// </summary>
    private Task EnqueueStopPhaseDelivery(MediaSessionSnapshot snapshot, SnapshotDispatcher handler)
    {
        lock (_stopPhaseDeliverySync)
        {
            var previous = _stopPhaseDeliveryTail.IsCompleted
                ? Task.CompletedTask
                : _stopPhaseDeliveryTail;
            var delivery = Task.Run(async () =>
            {
                try
                {
                    await previous.ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    NotifyCleanupFailure(exception);
                }

                if (snapshot.State is MediaSessionState.Stopped or MediaSessionState.Failed)
                {
                    lock (_sync)
                    {
                        _stopPhaseTerminalDeliveryStarted = true;
                    }
                }

                try
                {
                    handler.Invoke(this, snapshot);
                }
                catch (Exception exception)
                {
                    NotifyCleanupFailure(exception);
                }
            });
            _stopPhaseDeliveryTail = delivery;
            return delivery;
        }
    }

    /// <summary>
    /// Доставляет stop/terminal-снимок через последовательную очередь, не удерживая
    /// <see cref="_terminalPublicationGate"/>. Ожидание ограничено
    /// <see cref="StopPhaseDeliveryTimeout"/>: заблокированный подписчик не вешает Stop/Dispose,
    /// а доставка продолжается в очереди после его возврата.
    /// </summary>
    private async Task DeliverStopPhaseSnapshotAsync(MediaSessionSnapshot snapshot, SnapshotDispatcher? handler)
    {
        if (handler is null)
        {
            return;
        }

        var deliveryTask = EnqueueStopPhaseDelivery(snapshot, handler);
        await WaitForStopPhaseDeliveryAsync(deliveryTask).ConfigureAwait(false);
    }

    private async Task WaitForStopPhaseDeliveryAsync(Task deliveryTask)
    {
        if (deliveryTask.IsCompleted)
        {
            await ObserveStopPhaseDeliveryAsync(deliveryTask).ConfigureAwait(false);
            return;
        }

        using var timeoutCts = new CancellationTokenSource();
        var timeoutTask = Task.Delay(StopPhaseDeliveryTimeout, _timeProvider, timeoutCts.Token);
        var completed = await Task.WhenAny(deliveryTask, timeoutTask).ConfigureAwait(false);
        timeoutCts.Cancel();
        if (ReferenceEquals(completed, deliveryTask))
        {
            await ObserveStopPhaseDeliveryAsync(deliveryTask).ConfigureAwait(false);
        }
    }

    private async Task ObserveStopPhaseDeliveryAsync(Task deliveryTask)
    {
        try
        {
            await deliveryTask.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            NotifyCleanupFailure(exception);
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
            _audioLevelPercent,
            _cryAiDiagnostics,
            _attentionActive,
            _peerConfirmedSettings,
            _childCryActive,
            _childCryConfirmed,
            _childCryStatus,
            _childAppliedSettings,
            _childTransmitGateOpen,
            _childCryStateReceived);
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
            // Гейт передачи Child закрыт по решению ИИ плача: отсутствие пакетов — ожидаемая
            // пауза, а не потеря media flow, health не помечается Stalled. Живучесть Child
            // контролирует heartbeat/ParentLossAlarm, а не свежесть CryState.
            media = AudioFlowState.Inactive;
        }

        return new SessionHealth(control, media, _captureActive, _playbackActive);
    }

    /// <summary>
    /// true — гейт передачи Child сейчас закрыт по ИИ плача (ИИ активен, плач не подтверждён):
    /// для Parent — по последнему состоянию CryState (без окна свежести, живучесть по heartbeat),
    /// для Child — с допуском <see cref="ChildGatePauseFreshTimeout"/>; в этом состоянии
    /// отсутствие медиапакетов ожидаемо.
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
        if (_role is DeviceRole.Child)
        {
            // M01/v0.7.11: для Child ожидаемая пауза определяется локальным состоянием гейта
            // передачи; допуск выровнен с heartbeat-таймаутом (ChildGatePauseFreshTimeout = 15 с),
            // чтобы фоновая заминка capture не рвала сессию, а реальная остановка захвата
            // приводила к срабатыванию watchdog после окна.
            return _childTransmitPaused
                && _lastChildTransmitPausedAt is { } lastPausedAt
                && _timeProvider.GetUtcNow() - lastPausedAt <= ChildGatePauseFreshTimeout;
        }

        if (_role is not DeviceRole.Parent)
        {
            return false;
        }

        // v0.7.11: для Parent закрытый гейт (Child-ИИ активен, плач не подтверждён) — состояние,
        // а не свежесть CryState: живучесть Child контролирует heartbeat/ParentLossAlarm, а
        // состояние сбрасывается при Reconnecting/Stop/Failed. Свежесть CryState остаётся
        // только для CombineAttention (ChildCryStateFreshTimeout = 3 с).
        return _childCryActive && !_childCryConfirmed;
    }

    /// <summary>Сбрасывает локальное состояние ожидаемой паузы передачи Child.</summary>
    private void ResetChildTransmitPauseLocked()
    {
        _childTransmitPaused = false;
        _lastChildTransmitPausedAt = null;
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

    /// <summary>
    /// M17: доменная сессия ещё в Idle (Stop/Dispose в окне Starting) — переводим в ролевое
    /// не-терминальное состояние, чтобы StopAsync/Finalize могли довести её до Stopping/Stopped.
    /// </summary>
    private void EnsureSessionRoleStateForStopLocked(MonitoringSession session)
    {
        if (session.State is not MonitoringState.Idle)
        {
            return;
        }

        if (_role is DeviceRole.Child)
        {
            session.BeginAdvertising();
        }
        else
        {
            session.BeginDiscovery();
        }
    }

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
    /// Локальные audio-отказы, которые можно пережить без разрыва сессии: устройство занято
    /// звонком/другим приложением и освободится позже. Сетевые и контрактные ошибки сюда не входят.
    /// </summary>
    private static bool IsRecoverableAudioFailure(Error error) =>
        error.Code is AudioErrorCodes.CaptureUnavailable
            or AudioErrorCodes.PlaybackUnavailable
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

}
