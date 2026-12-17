namespace BabyMonitor.Application.Pairing;

/// <summary>
/// Ограничивает частоту повторных декодирований QR-кадра (throttle): первая попытка всегда
/// проходит, следующие — только если от последней прошёл не менее <see cref="MinInterval"/>.
/// Значения времени передаются в миллисекундах (например, из <c>Environment.TickCount64</c>).
/// </summary>
/// <remarks>
/// Вынесен из Android-адаптера <c>QrCameraScanner</c> в чистый слой Application, чтобы
/// решение о декодировании было покрыто unit-тестами без камеры. Состояние читается и
/// обновляется через <see cref="Interlocked"/> и безопасно используется с потока обработки
/// кадров камеры.
/// </remarks>
public sealed class DecodeThrottle
{
    private readonly TimeSpan _minInterval;
    private long _lastAcquireAtMilliseconds;

    /// <summary>Создаёт throttle с заданным минимальным интервалом между разрешёнными попытками.</summary>
    /// <param name="minInterval">Минимальный интервал между попытками; должен быть положительным.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="minInterval"/> не положительный.</exception>
    public DecodeThrottle(TimeSpan minInterval)
    {
        if (minInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(minInterval), minInterval, "Интервал должен быть положительным.");
        }

        _minInterval = minInterval;
    }

    /// <summary>Минимальный интервал между разрешёнными попытками.</summary>
    public TimeSpan MinInterval => _minInterval;

    /// <summary>
    /// Пытается получить разрешение на декодирование в момент <paramref name="nowMilliseconds"/>.
    /// Первый вызов всегда возвращает <see langword="true"/>; далее — <see langword="true"/> только
    /// если <c>now - last &gt;= <see cref="MinInterval"/></c>. Успешный вызов обновляет последний
    /// разрешённый момент времени.
    /// </summary>
    /// <param name="nowMilliseconds">Текущее время в миллисекундах (монотонное).</param>
    /// <returns><see langword="true"/>, если декодирование разрешено, иначе <see langword="false"/>.</returns>
    public bool TryAcquire(long nowMilliseconds)
    {
        var last = Interlocked.Read(ref _lastAcquireAtMilliseconds);
        if (last != 0 && nowMilliseconds - last < _minInterval.TotalMilliseconds)
        {
            return false;
        }

        Interlocked.Exchange(ref _lastAcquireAtMilliseconds, nowMilliseconds);
        return true;
    }

    /// <summary>Сбрасывает состояние: следующая попытка снова пройдёт как первая.</summary>
    public void Reset()
    {
        Interlocked.Exchange(ref _lastAcquireAtMilliseconds, 0);
    }
}
