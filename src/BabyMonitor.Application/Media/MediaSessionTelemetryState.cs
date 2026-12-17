namespace BabyMonitor.Application.Media;

/// <summary>
/// Потокобезопасное изменяемое состояние телеметрии media-сеанса (F13): счётчики кадров,
/// переподключений, пропущенных и восстановленных FEC кадров и время последнего кадра.
/// Вынесено из <see cref="MonitoringMediaCoordinator"/>; <see cref="Build"/> собирает immutable
/// <see cref="MediaSessionTelemetry"/>. Не содержит аудиоданных, секретов и PII.
/// </summary>
/// <remarks>
/// <para>
/// Все изменения счётчиков выполняются через <see cref="Interlocked"/>: <c>Record*</c> могут
/// вызываться из media-цикла и watchdog-потока одновременно с публикацией снимка.
/// </para>
/// <para>
/// <see cref="Reset"/> обнуляет счётчики и фиксирует момент старта сеанса. До первого
/// <see cref="Reset"/> время старта считается равным текущему времени <see cref="TimeProvider"/>,
/// поэтому uptime не отрицателен и после <c>Record*</c> до старта.
/// </para>
/// </remarks>
public sealed class MediaSessionTelemetryState
{
    private readonly TimeProvider _timeProvider;

    private long _sentFrames;
    private long _receivedFrames;
    private int _reconnectAttempts;
    private long _droppedFrames;
    private long _recoveredFrames;
    private long _lastMediaFrameAtUnixMilliseconds = -1;
    private long _startedAtUnixMilliseconds;

    /// <summary>Создаёт состояние телеметрии media-сеанса.</summary>
    /// <param name="timeProvider">Инжектированное время (fake в тестах).</param>
    /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> равен null.</exception>
    public MediaSessionTelemetryState(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        _startedAtUnixMilliseconds = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
    }

    /// <summary>Время последнего успешного media-кадра; null, если кадров ещё не было.</summary>
    public DateTimeOffset? LastMediaFrameAt
    {
        get
        {
            var milliseconds = Interlocked.Read(ref _lastMediaFrameAtUnixMilliseconds);
            return milliseconds >= 0 ? DateTimeOffset.FromUnixTimeMilliseconds(milliseconds) : null;
        }
    }

    /// <summary>
    /// Обнуляет все счётчики, момент последнего кадра и фиксирует момент старта сеанса.
    /// </summary>
    /// <param name="now">Момент старта media-сеанса.</param>
    public void Reset(DateTimeOffset now)
    {
        Interlocked.Exchange(ref _sentFrames, 0);
        Interlocked.Exchange(ref _receivedFrames, 0);
        Interlocked.Exchange(ref _droppedFrames, 0);
        Interlocked.Exchange(ref _recoveredFrames, 0);
        Interlocked.Exchange(ref _reconnectAttempts, 0);
        Interlocked.Exchange(ref _lastMediaFrameAtUnixMilliseconds, -1);
        Interlocked.Exchange(ref _startedAtUnixMilliseconds, now.ToUnixTimeMilliseconds());
    }

    /// <summary>Учитывает успешно отправленный аудиокадр (Child).</summary>
    public void RecordSent()
    {
        Interlocked.Increment(ref _sentFrames);
        RecordMediaFrameTimestamp();
    }

    /// <summary>Учитывает принятый аудиокадр (Parent).</summary>
    public void RecordReceived()
    {
        Interlocked.Increment(ref _receivedFrames);
        RecordMediaFrameTimestamp();
    }

    /// <summary>Учитывает попытку автоматического переподключения.</summary>
    public void RecordReconnectAttempt() => Interlocked.Increment(ref _reconnectAttempts);

    /// <summary>Учитывает пропущенный битый или не восстановленный FEC аудиокадр (Parent).</summary>
    public void RecordDropped() => Interlocked.Increment(ref _droppedFrames);

    /// <summary>Учитывает кадр, восстановленный из in-band FEC предыдущего кадра (Parent).</summary>
    public void RecordRecovered() => Interlocked.Increment(ref _recoveredFrames);

    /// <summary>
    /// Собирает immutable снимок телеметрии: счётчики, uptime от последнего <see cref="Reset"/>
    /// и время последнего media-кадра. Uptime никогда не отрицателен.
    /// </summary>
    /// <param name="timeProvider">Инжектированное время для расчёта uptime.</param>
    /// <param name="lastMediaFrameAt">Время последнего успешного media-кадра либо null.</param>
    /// <returns>Снимок телеметрии; все счётчики неотрицательны.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="timeProvider"/> равен null.</exception>
    public MediaSessionTelemetry Build(TimeProvider timeProvider, DateTimeOffset? lastMediaFrameAt)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        var startedAt = DateTimeOffset.FromUnixTimeMilliseconds(
            Interlocked.Read(ref _startedAtUnixMilliseconds));
        var uptime = timeProvider.GetUtcNow() - startedAt;
        return new MediaSessionTelemetry(
            Interlocked.Read(ref _sentFrames),
            Interlocked.Read(ref _receivedFrames),
            Volatile.Read(ref _reconnectAttempts),
            uptime < TimeSpan.Zero ? TimeSpan.Zero : uptime,
            lastMediaFrameAt,
            Interlocked.Read(ref _droppedFrames),
            Interlocked.Read(ref _recoveredFrames));
    }

    private void RecordMediaFrameTimestamp() =>
        Interlocked.Exchange(
            ref _lastMediaFrameAtUnixMilliseconds,
            _timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
}
