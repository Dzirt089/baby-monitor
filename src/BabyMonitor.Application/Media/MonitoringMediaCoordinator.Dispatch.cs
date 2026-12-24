namespace BabyMonitor.Application.Media;

public sealed partial class MonitoringMediaCoordinator
{
    /// <summary>
    /// Live-снимок доставляется, только если он всё ещё актуален: Stop/terminal или следующая
    /// публикация могли вытеснить его, пока гейт уже освобождён под вызов подписчика.
    /// </summary>
    private bool IsCurrentLiveSnapshot(MediaSessionSnapshot snapshot)
    {
        lock (_sync)
        {
            return !_disposed
                && !_stopRequested
                && ReferenceEquals(_snapshot, snapshot);
        }
    }

    /// <summary>
    /// Фиксирует текущий список подписчиков <see cref="SnapshotChanged"/> для сериализованной
    /// доставки снимка (Medium-2). Вызывается под <see cref="_sync"/> вместе с установкой снимка,
    /// чтобы состав подписчиков соответствовал моменту публикации.
    /// </summary>
    private SnapshotDispatcher? CaptureSnapshotDispatcher()
    {
        var subscribers = SnapshotChanged;
        return subscribers is null ? null : new SnapshotDispatcher(this, subscribers.GetInvocationList());
    }

    /// <summary>
    /// Проверяет актуальность снимка непосредственно перед вызовом очередного подписчика:
    /// non-terminal/live снимок отбрасывается, если начался Stop, снимок вытеснен новой
    /// публикацией или сеанс дошёл до terminal; stop/terminal-снимки доставляются, пока остаются
    /// текущими. Лок не удерживается во время вызова подписчика.
    /// </summary>
    private bool IsSnapshotPublishable(MediaSessionSnapshot snapshot)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return false;
            }

            if (IsStopPhaseState(snapshot.State))
            {
                if (_snapshot is not { } current)
                {
                    return false;
                }

                // Stopping доставляется перед Stopped, только пока терминальная доставка не
                // началась: последовательная очередь гарантирует отсутствие инверсии.
                return ReferenceEquals(current, snapshot)
                    || (snapshot.State is MediaSessionState.Stopping
                        && current.State is MediaSessionState.Stopped
                        && !_stopPhaseTerminalDeliveryStarted);
            }

            return !_stopRequested
                && _snapshot is { } live
                && !live.IsTerminal
                && ReferenceEquals(live, snapshot);
        }
    }

    /// <summary>
    /// Доставляет снимок подписчикам <see cref="SnapshotChanged"/> по одному, проверяя
    /// актуальность перед каждым: если первый подписчик заблокировался, а сеанс успел перейти
    /// в Stopping/terminal, оставшиеся подписчики не получат устаревшее non-terminal событие.
    /// Гейт и <see cref="_sync"/> на время вызова подписчика не удерживаются.
    /// </summary>
    private sealed class SnapshotDispatcher
    {
        private readonly MonitoringMediaCoordinator _owner;
        private readonly EventHandler<MediaSessionSnapshot>[] _subscribers;

        public SnapshotDispatcher(MonitoringMediaCoordinator owner, Delegate[] subscribers)
        {
            _owner = owner;
            _subscribers = new EventHandler<MediaSessionSnapshot>[subscribers.Length];
            for (var index = 0; index < subscribers.Length; index++)
            {
                _subscribers[index] = (EventHandler<MediaSessionSnapshot>)subscribers[index];
            }
        }

        public void Invoke(object? sender, MediaSessionSnapshot snapshot)
        {
            foreach (var subscriber in _subscribers)
            {
                if (!_owner.IsSnapshotPublishable(snapshot))
                {
                    return;
                }

                try
                {
                    subscriber(sender, snapshot);
                }
                catch (Exception exception)
                {
                    // M05: исключение одного подписчика не должно ломать доставку остальным,
                    // media/reconnect-цикл, StopAsync, DisposeAsync или run task.
                    _owner.NotifyCleanupFailure(exception);
                }
            }
        }
    }
}
