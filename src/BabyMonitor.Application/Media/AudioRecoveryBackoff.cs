namespace BabyMonitor.Application.Media;

/// <summary>
/// Политика экспоненциального backoff для переоткрытия локального аудиоустройства (микрофона
/// или воспроизведения), когда оно временно недоступно из-за телефонного звонка или другого
/// приложения. Задержка растёт от <see cref="DefaultInitialDelay"/> до <see cref="DefaultMaxDelay"/>
/// с коэффициентом <see cref="DefaultFactor"/> и сбрасывается после успешного старта устройства.
/// </summary>
/// <remarks>
/// Чистый класс без Android-типов и времени: координатор сам берёт момент следующей попытки из
/// <see cref="TimeProvider"/>, а <see cref="NextDelay"/> только выдаёт длительность задержки.
/// Не потокобезопасен: принадлежит одному media-циклу конкретной попытки.
/// </remarks>
public sealed class AudioRecoveryBackoff
{
    /// <summary>Задержка перед первой повторной попыткой (500 мс).</summary>
    public static readonly TimeSpan DefaultInitialDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>Верхняя граница задержки между попытками (5 с).</summary>
    public static readonly TimeSpan DefaultMaxDelay = TimeSpan.FromSeconds(5);

    /// <summary>Коэффициент роста задержки по умолчанию.</summary>
    public const double DefaultFactor = 2.0;

    private const double MinFactor = 1.0;
    private const double MaxFactor = 4.0;

    private readonly TimeSpan _initial;
    private readonly TimeSpan _max;
    private readonly double _factor;

    private TimeSpan _current;

    /// <summary>Создаёт политику backoff переоткрытия аудиоустройства.</summary>
    /// <param name="initial">Начальная задержка; null — <see cref="DefaultInitialDelay"/> (500 мс). Должна быть больше нуля.</param>
    /// <param name="max">Верхняя граница задержки; null — <see cref="DefaultMaxDelay"/> (5 с). Должна быть не меньше initial.</param>
    /// <param name="factor">Коэффициент роста задержки; по умолчанию 2.0. Допустимый диапазон 1..4.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// initial не положителен, max меньше initial или factor вне диапазона 1..4.
    /// </exception>
    public AudioRecoveryBackoff(TimeSpan? initial = null, TimeSpan? max = null, double factor = DefaultFactor)
    {
        var initialDelay = initial ?? DefaultInitialDelay;
        var maxDelay = max ?? DefaultMaxDelay;

        if (initialDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(initial),
                initialDelay,
                "Начальная задержка backoff должна быть больше нуля.");
        }

        if (maxDelay < initialDelay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(max),
                maxDelay,
                "Верхняя граница backoff не может быть меньше начальной задержки.");
        }

        if (double.IsNaN(factor) || factor < MinFactor || factor > MaxFactor)
        {
            throw new ArgumentOutOfRangeException(
                nameof(factor),
                factor,
                "Коэффициент роста backoff должен быть в диапазоне от 1 до 4.");
        }

        _initial = initialDelay;
        _max = maxDelay;
        _factor = factor;
        _current = initialDelay;
    }

    /// <summary>Текущая задержка, которую вернёт следующий вызов <see cref="NextDelay"/>.</summary>
    public TimeSpan CurrentDelay => _current;

    /// <summary>
    /// Возвращает текущую задержку и увеличивает её до следующей попытки, ограничивая сверху
    /// значением max.
    /// </summary>
    /// <returns>Задержка, которую нужно выдержать перед этой попыткой.</returns>
    public TimeSpan NextDelay()
    {
        var delay = _current;
        var nextTicks = _current.Ticks * _factor;
        _current = nextTicks >= _max.Ticks
            ? _max
            : TimeSpan.FromTicks((long)Math.Ceiling(nextTicks));
        return delay;
    }

    /// <summary>Сбрасывает задержку к начальному значению (успешный старт аудиоустройства).</summary>
    public void Reset() => _current = _initial;
}
