using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Connectivity;
using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Media;

public sealed partial class MonitoringMediaCoordinator
{
    private async Task FinalizeRunAsync(Error? unexpected)
    {
        // Публикация терминального снимка сериализуется с публикацией Stopping (StopAsync):
        // порядок Starting→Stopping→Stopped и отсутствие событий после terminal (T048 MEDIUM-A).
        // Гейт ждём bounded по TimeProvider и освобождаем до вызова подписчика.
        var gateAcquired = await TryWaitTerminalPublicationGateAsync(CancellationToken.None);
        MediaSessionSnapshot? terminalSnapshot;
        SnapshotDispatcher? handler;
        try
        {
            (terminalSnapshot, handler) = FinalizeRunCore(unexpected);
        }
        finally
        {
            if (gateAcquired)
            {
                _terminalPublicationGate.Release();
            }
        }

        if (terminalSnapshot is not null && IsTransitionPublishable(terminalSnapshot))
        {
            await DeliverStopPhaseSnapshotAsync(terminalSnapshot, handler);
        }
    }

    private (MediaSessionSnapshot? TerminalSnapshot, SnapshotDispatcher? Handler) FinalizeRunCore(Error? unexpected)
    {
        // Терминальный Stopped не должен показывать тревогу; для Parent+Failed флаг форсируется
        // при построении снимка. Reset вне _sync: AlarmChanged-обработчик сам берёт _sync.
        _parentLossAlarm.Reset();
        CancellationTokenSource? runCts;
        MediaSessionSnapshot? terminalSnapshot = null;
        SnapshotDispatcher? handler = null;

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

            if (_session is { } session && !session.IsTerminal)
            {
                if (_stopRequested)
                {
                    EnsureSessionRoleStateForStopLocked(session);
                    if (session.State is MonitoringState.Stopping)
                    {
                        session.MarkStopped();
                    }
                    else if (session.State is not MonitoringState.Idle)
                    {
                        session.BeginStopping();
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

            handler = CaptureSnapshotDispatcher();
        }

        // Разблокируем StartAsync, если запуск так и не дошёл до готовности.
        var startFailure = terminalSnapshot is { State: MediaSessionState.Failed } failed
            ? Result<MediaSessionSnapshot>.Failure(failed.Error!)
            : Result<MediaSessionSnapshot>.Failure(new Error(
                MediaSessionErrorCodes.InvalidState,
                "Запуск media-сеанса завершился до готовности."));
        _startTcs?.TrySetResult(startFailure);

        runCts?.Dispose();

        return (terminalSnapshot, handler);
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

    private async Task CancelRunAndWaitAsync(CancellationTokenSource? runCts, Task? runTask)
    {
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

    private bool ReleaseStartWaiter(
        TaskCompletionSource<Result<MediaSessionSnapshot>> startTcs,
        bool stopWhenLast,
        out CancellationTokenSource? runCts,
        out Task? runTask)
    {
        lock (_sync)
        {
            runCts = null;
            runTask = null;
            if (!ReferenceEquals(_startTcs, startTcs) || _startWaiterCount <= 0)
            {
                return false;
            }

            _startWaiterCount--;
            if (!stopWhenLast || _startWaiterCount != 0 || _runTask is not { IsCompleted: false })
            {
                return false;
            }

            _stopRequested = true;
            runCts = _runCts;
            runTask = _runTask;
            return true;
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

    private async Task CancelAndObserveAsync(CancellationTokenSource cts, Task pending)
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
        catch (Exception exception)
        {
            // M09: non-OCE отменяемой задачи (ошибка адаптера при отмене) наблюдается, но не
            // подменяет уже определённый исход попытки.
            NotifyCleanupFailure(exception);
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
                    || _role is not DeviceRole.Parent
                    || _stopRequested
                    || _session is null
                    || _snapshot is not { } current
                    || current.IsTerminal)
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

    private void ActivateMediaAlarm(long attemptGeneration)
    {
        if (_role is not DeviceRole.Parent)
        {
            return;
        }

        // Флаг тревоги фиксируется под _sync до гейта: даже если гейт занят terminal/Stopping
        // или live-публикацией, тревога не теряется и попадёт в Snapshot/следующий снимок.
        if (!TryMarkMediaAlarmActive(attemptGeneration))
        {
            return;
        }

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
                    || Volatile.Read(ref _attemptGeneration) != attemptGeneration
                    || _session is null
                    || _snapshot is not { } current
                    || current.IsTerminal)
                {
                    return;
                }

                // Media watchdog текущей попытки: тревога Parent поднимается по media loss независимо
                // от heartbeat (FR-002 007) и публикуется без смены State; state Degraded/Reconnecting
                // увидит флаг в следующих снимках.
                var updated = CreateSnapshotLocked(current.State, current.Error);
                if (updated.ParentAlarmActive == current.ParentAlarmActive)
                {
                    return;
                }

                _snapshot = updated;
                snapshot = updated;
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

    private bool TryMarkMediaAlarmActive(long attemptGeneration)
    {
        lock (_sync)
        {
            if (_disposed
                || _stopRequested
                || Volatile.Read(ref _attemptGeneration) != attemptGeneration
                || _session is null
                || _snapshot is not { } current
                || current.IsTerminal)
            {
                return false;
            }

            _mediaAlarmActive = true;
            return true;
        }
    }
}
