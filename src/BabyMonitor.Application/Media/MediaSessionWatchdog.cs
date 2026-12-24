using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Watchdog одной media-попытки: периодически проверяет по <see cref="TimeProvider"/> control
/// heartbeat, приход первого аудиокадра и остановку media flow, сообщая о срабатывании через
/// <c>onFailure</c>/<c>onAlarm</c>. Вынесен из <see cref="MonitoringMediaCoordinator"/> (F13).
/// </summary>
/// <remarks>
/// <para>
/// Проверка heartbeat независима от media flow: отсутствие первого heartbeat — отдельная типизированная
/// причина, media stall — своя. Первый кадр на первичной попытке ждётся <see cref="SessionHealthMonitor.MediaTimeout"/>,
/// на reconnect-попытке — <see cref="ReconnectFirstFrameTimeout"/> (D2).
/// </para>
/// <para>
/// Обе callback-функции вызываются не более одного раза за попытку: семантика <c>TrySetResult</c>
/// вызывающего сохраняется, выставляя исход сеанса ровно один раз, а <c>onAlarm</c> — только вместе
/// с одноразовым <c>onFailure</c> от media loss. Периодическая оценка локальной тревоги Parent
/// остаётся за координатором (отдельный таймер <c>alarmTimer</c> в <c>RunAsync</c>), watchdog её не дублирует.
/// </para>
/// </remarks>
public sealed class MediaSessionWatchdog : IDisposable
{
    private readonly object _sync = new();
    private readonly DeviceRole _role;
    private readonly SessionHealthMonitor _healthMonitor;
    private readonly TimeProvider _timeProvider;
    private readonly DateTimeOffset _connectedAt;
    private readonly bool _isReconnect;
    private readonly Action<Error> _onFailure;
    private readonly Action _onAlarm;
    private readonly Func<bool>? _isMediaStallSuppressed;

    private bool[]? _mediaFlowing;
    private bool[]? _heartbeatSeen;
    private DateTimeOffset _startedAt;
    private ITimer? _timer;
    private bool _stopped;
    private bool _disposed;
    private int _failed;

    /// <summary>Создаёт watchdog для одной попытки.</summary>
    /// <param name="role">Роль локального устройства: Child или Parent.</param>
    /// <param name="healthMonitor">Монитор здоровья сеанса; отдаёт пороги и состояние control/media.</param>
    /// <param name="timeProvider">Инжектированное время (fake в тестах).</param>
    /// <param name="connectedAt">Момент PublishConnected попытки — от него отсчитывается первый кадр.</param>
    /// <param name="isReconnect">Попытка является reconnect-попыткой (первый кадр ждётся дольше, D2).</param>
    /// <param name="onFailure">Получает типизированную ошибку срабатывания; вызывается не более одного раза за попытку.</param>
    /// <param name="onAlarm">Вызывается один раз вместе с media-loss отказом в <paramref name="onFailure"/>.</param>
    /// <param name="isMediaStallSuppressed">
    /// Необязательная проверка: true — отсутствие медиапакетов ожидаемо (например, гейт передачи
    /// Child закрыт по решению ИИ плача) и не должно считаться потерей media flow; реальную
    /// потерю обнаруживают heartbeat-таймаут и ParentLossAlarm.
    /// </param>
    /// <exception cref="ArgumentException">Роль Unknown/неизвестна.</exception>
    /// <exception cref="ArgumentNullException">Любой обязательный аргумент равен null.</exception>
    public MediaSessionWatchdog(
        DeviceRole role,
        SessionHealthMonitor healthMonitor,
        TimeProvider timeProvider,
        DateTimeOffset connectedAt,
        bool isReconnect,
        Action<Error> onFailure,
        Action onAlarm,
        Func<bool>? isMediaStallSuppressed = null)
    {
        if (role is not (DeviceRole.Child or DeviceRole.Parent))
        {
            throw new ArgumentException("Watchdog сессии требует роль Child или Parent.", nameof(role));
        }

        ArgumentNullException.ThrowIfNull(healthMonitor);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(onFailure);
        ArgumentNullException.ThrowIfNull(onAlarm);

        _role = role;
        _healthMonitor = healthMonitor;
        _timeProvider = timeProvider;
        _connectedAt = connectedAt;
        _isReconnect = isReconnect;
        _onFailure = onFailure;
        _onAlarm = onAlarm;
        _isMediaStallSuppressed = isMediaStallSuppressed;
    }

    /// <summary>Порог ожидания первого аудиокадра на reconnect-попытке (D2): 8 с.</summary>
    public static TimeSpan ReconnectFirstFrameTimeout { get; } = TimeSpan.FromSeconds(8);

    /// <summary>Период опроса watchdog: 500 мс.</summary>
    public static TimeSpan WatchdogPeriod { get; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Период опроса watchdog (совместимое имя из плана).</summary>
    public static TimeSpan MediaWatchdogPeriod => WatchdogPeriod;

    /// <summary>
    /// Запускает таймер watchdog. Повторный вызов и вызов после <see cref="Stop"/>/<see cref="Dispose"/>
    /// ничего не делает; момент старта для «нет первого heartbeat» — текущее время.
    /// </summary>
    /// <param name="mediaFlowing">Флаг (разделяемый с media loop): пришёл хотя бы один аудиокадр.</param>
    /// <param name="heartbeatSeen">Флаг (разделяемый с transport callback): пришёл хотя бы один heartbeat.</param>
    /// <param name="attemptGeneration">Поколение попытки; сохраняется для консистентности интерфейса плана.</param>
    public void Start(bool[] mediaFlowing, bool[] heartbeatSeen, long attemptGeneration)
    {
        ArgumentNullException.ThrowIfNull(mediaFlowing);
        ArgumentNullException.ThrowIfNull(heartbeatSeen);

        lock (_sync)
        {
            if (_disposed || _stopped || _mediaFlowing is not null)
            {
                return;
            }

            _mediaFlowing = mediaFlowing;
            _heartbeatSeen = heartbeatSeen;
            _startedAt = _timeProvider.GetUtcNow();
            _timer = _timeProvider.CreateTimer(
                _ => OnTick(),
                null,
                WatchdogPeriod,
                WatchdogPeriod);
        }
    }

    /// <summary>
    /// Останавливает таймер без подавления уже начатого тика: как в координаторе при завершении
    /// попытки (<see cref="Dispose"/> используемой по <c>using</c> обычно срабатывает после исхода).
    /// </summary>
    public void Stop()
    {
        ITimer? timer;
        lock (_sync)
        {
            _stopped = true;
            timer = _timer;
            _timer = null;
        }

        timer?.Dispose();
    }

    /// <summary>Останавливает таймер и подавляет все дальнейшие тики. Идемпотентно.</summary>
    public void Dispose()
    {
        ITimer? timer;
        lock (_sync)
        {
            _disposed = true;
            _stopped = true;
            timer = _timer;
            _timer = null;
        }

        timer?.Dispose();
    }

    private void OnTick()
    {
        bool[]? mediaFlowing;
        bool[]? heartbeatSeen;
        DateTimeOffset startedAt;
        lock (_sync)
        {
            if (_disposed || _stopped)
            {
                return;
            }

            mediaFlowing = _mediaFlowing;
            heartbeatSeen = _heartbeatSeen;
            startedAt = _startedAt;
        }

        if (mediaFlowing is null || heartbeatSeen is null)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow();
        var health = _healthMonitor.Evaluate(_role);

        // Control heartbeat проверяется независимо от media flow (FR-001/FR-002 007): сначала
        // «ни одного heartbeat с начала попытки», затем «heartbeat был, но control-канал потерян».
        // Typed heartbeat_missed отделён от media stall: это разные причины деградации.
        if (!Volatile.Read(ref heartbeatSeen[0]))
        {
            if (now - startedAt >= _healthMonitor.HeartbeatTimeout)
            {
                Fail(CreateHeartbeatMissedError(), activateAlarm: false);
            }
        }
        else if (health.Control is SessionChannelState.Lost)
        {
            Fail(CreateHeartbeatMissedError(), activateAlarm: false);
        }

        var mediaStallSuppressed = _isMediaStallSuppressed?.Invoke() ?? false;
        if (!Volatile.Read(ref mediaFlowing[0]))
        {
            // Первый аудиокадр ещё не пришёл: если media path не подтвердился за порог, это
            // «signaling поднят, звука нет» — Degraded/Reconnecting (FR-018/FR-021). Проверка
            // отдельная от SessionHealthMonitor, потому что при полном отсутствии кадров media
            // оценивается как Inactive, а не Stalled. Порог отсчитывается от PublishConnected
            // попытки; на reconnect-попытке он увеличен (D2), чтобы медленный старт Child или
            // пересоздание playback не срывали попытку за 2 с. Если отсутствие кадров ожидаемо
            // (гейт передачи Child закрыт по плачу), отказ не поднимается.
            var mediaTimeout = _isReconnect ? ReconnectFirstFrameTimeout : _healthMonitor.MediaTimeout;
            if (now - _connectedAt >= mediaTimeout && !mediaStallSuppressed)
            {
                Fail(
                    new Error(
                        RealtimeTransportErrorCodes.MediaFlowLost,
                        "Media path не подтвердился: первый аудиокадр не пришёл."),
                    activateAlarm: true);
            }

            return;
        }

        if (health.Media is AudioFlowState.Stalled && !mediaStallSuppressed)
        {
            Fail(
                new Error(
                    RealtimeTransportErrorCodes.MediaFlowLost,
                    "Media flow остановился: аудиокадры не поступают."),
                activateAlarm: true);
        }
    }

    private void Fail(Error error, bool activateAlarm)
    {
        if (Interlocked.Exchange(ref _failed, 1) != 0)
        {
            return;
        }

        _onFailure(error);
        if (activateAlarm)
        {
            _onAlarm();
        }
    }

    private static Error CreateHeartbeatMissedError() => new(
        RealtimeTransportErrorCodes.HeartbeatMissed,
        "Control heartbeat не поступает: связь с peer потеряна.");
}
