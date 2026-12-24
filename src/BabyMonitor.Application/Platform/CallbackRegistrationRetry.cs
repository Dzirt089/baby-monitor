namespace BabyMonitor.Application.Platform;

/// <summary>
/// Расписание повторной регистрации network callback после ошибки: exponential backoff с
/// ограничением сверху. Отличает неудачную регистрацию от отсутствия LAN и даёт монитору
/// перерегистрироваться, а не ждать вечно с залипшей ошибкой.
/// </summary>
public sealed class CallbackRegistrationRetry
{
    private readonly object _sync = new();
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _initialDelay;
    private readonly TimeSpan _maxDelay;
    private int _failures;
    private DateTimeOffset? _nextAttemptAt;
    private bool _registered;

    /// <summary>Создаёт политику повторов регистрации.</summary>
    /// <param name="timeProvider">Источник времени; по умолчанию <see cref="TimeProvider.System"/>.</param>
    /// <param name="initialDelay">Начальная задержка перед повтором; по умолчанию 1 секунда.</param>
    /// <param name="maxDelay">Максимальная задержка; по умолчанию 30 секунд.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="initialDelay"/> не положителен или <paramref name="maxDelay"/> меньше него.
    /// </exception>
    public CallbackRegistrationRetry(
        TimeProvider? timeProvider = null,
        TimeSpan? initialDelay = null,
        TimeSpan? maxDelay = null)
    {
        var initial = initialDelay ?? TimeSpan.FromSeconds(1);
        var max = maxDelay ?? TimeSpan.FromSeconds(30);
        if (initial <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(initialDelay), initial, "Начальная задержка должна быть положительной.");
        }

        if (max < initial)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDelay), max, "Максимальная задержка не должна быть меньше начальной.");
        }

        _timeProvider = timeProvider ?? TimeProvider.System;
        _initialDelay = initial;
        _maxDelay = max;
    }

    /// <summary>Callback-и успешно зарегистрированы.</summary>
    public bool IsRegistered
    {
        get
        {
            lock (_sync)
            {
                return _registered;
            }
        }
    }

    /// <summary>Время следующей разрешённой попытки; <see langword="null"/> до первой ошибки.</summary>
    public DateTimeOffset? NextAttemptAt
    {
        get
        {
            lock (_sync)
            {
                return _nextAttemptAt;
            }
        }
    }

    /// <summary>Разрешает ли текущее время новую попытку регистрации.</summary>
    /// <returns><see langword="true"/>, если регистрация не выполнена и backoff истёк.</returns>
    public bool CanAttempt()
    {
        lock (_sync)
        {
            if (_registered)
            {
                return false;
            }

            return _nextAttemptAt is null || _timeProvider.GetUtcNow() >= _nextAttemptAt.Value;
        }
    }

    /// <summary>Фиксирует ошибку регистрации и вычисляет задержку до следующей попытки.</summary>
    /// <returns>Длительность backoff до следующей попытки.</returns>
    public TimeSpan RecordFailure()
    {
        lock (_sync)
        {
            if (_registered)
            {
                return TimeSpan.Zero;
            }

            if (_failures < 31)
            {
                _failures++;
            }

            var delayTicks = _initialDelay.Ticks;
            for (var attempt = 1; attempt < _failures && delayTicks < _maxDelay.Ticks; attempt++)
            {
                delayTicks = delayTicks > _maxDelay.Ticks / 2
                    ? _maxDelay.Ticks
                    : delayTicks * 2;
            }

            var delay = TimeSpan.FromTicks(Math.Min(delayTicks, _maxDelay.Ticks));
            _nextAttemptAt = _timeProvider.GetUtcNow() + delay;
            return delay;
        }
    }

    /// <summary>Фиксирует успешную регистрацию: повторы прекращаются, backoff сбрасывается.</summary>
    public void RecordSuccess()
    {
        lock (_sync)
        {
            _registered = true;
            _failures = 0;
            _nextAttemptAt = null;
        }
    }
}
