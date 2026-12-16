using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Тесты чистой политики backoff переоткрытия аудиоустройства: экспоненциальный рост от 500 мс
/// до cap 5 с, сброс после успешного старта и валидация параметров.
/// </summary>
public sealed class AudioRecoveryBackoffTests
{
    [Fact]
    public void NextDelay_растёт_500_1000_2000_4000_5000_и_дальше_5000()
    {
        var backoff = new AudioRecoveryBackoff();

        var delays = new[]
        {
            backoff.NextDelay(),
            backoff.NextDelay(),
            backoff.NextDelay(),
            backoff.NextDelay(),
            backoff.NextDelay(),
            backoff.NextDelay()
        };

        Assert.Equal(
            new[]
            {
                TimeSpan.FromMilliseconds(500),
                TimeSpan.FromMilliseconds(1000),
                TimeSpan.FromMilliseconds(2000),
                TimeSpan.FromMilliseconds(4000),
                TimeSpan.FromMilliseconds(5000),
                TimeSpan.FromMilliseconds(5000)
            },
            delays);
    }

    [Fact]
    public void Reset_возвращает_500()
    {
        var backoff = new AudioRecoveryBackoff();
        backoff.NextDelay();
        backoff.NextDelay();
        backoff.NextDelay();

        backoff.Reset();

        Assert.Equal(TimeSpan.FromMilliseconds(500), backoff.CurrentDelay);
        Assert.Equal(TimeSpan.FromMilliseconds(500), backoff.NextDelay());
    }

    [Fact]
    public void CurrentDelay_не_меняется_до_вызова_NextDelay()
    {
        var backoff = new AudioRecoveryBackoff();

        Assert.Equal(TimeSpan.FromMilliseconds(500), backoff.CurrentDelay);
        Assert.Equal(TimeSpan.FromMilliseconds(500), backoff.NextDelay());
        Assert.Equal(TimeSpan.FromMilliseconds(1000), backoff.CurrentDelay);
    }

    [Fact]
    public void Конструктор_проверяет_параметры()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioRecoveryBackoff(initial: TimeSpan.Zero));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioRecoveryBackoff(initial: TimeSpan.FromMilliseconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioRecoveryBackoff(
            initial: TimeSpan.FromSeconds(1),
            max: TimeSpan.FromMilliseconds(500)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioRecoveryBackoff(factor: 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioRecoveryBackoff(factor: 5.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioRecoveryBackoff(factor: double.NaN));
    }
}
