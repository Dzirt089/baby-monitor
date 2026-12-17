using BabyMonitor.Application.Pairing;

namespace BabyMonitor.Application.Tests.Pairing;

/// <summary>DecodeThrottle: первая попытка всегда проходит, далее — по минимальному интервалу.</summary>
public sealed class DecodeThrottleTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(100);

    [Fact]
    public void Первый_кадр_декодируется()
    {
        var throttle = new DecodeThrottle(Interval);

        Assert.True(throttle.TryAcquire(0));
    }

    [Fact]
    public void Повтор_раньше_интервала_пропускается()
    {
        var throttle = new DecodeThrottle(Interval);
        Assert.True(throttle.TryAcquire(1_000));

        Assert.False(throttle.TryAcquire(1_050));
        Assert.False(throttle.TryAcquire(1_099));
    }

    [Fact]
    public void После_интервала_декодируется()
    {
        var throttle = new DecodeThrottle(Interval);
        Assert.True(throttle.TryAcquire(1_000));

        Assert.True(throttle.TryAcquire(1_100));
    }

    [Fact]
    public void Reset_разрешает_первый_кадр()
    {
        var throttle = new DecodeThrottle(Interval);
        Assert.True(throttle.TryAcquire(1_000));
        Assert.False(throttle.TryAcquire(1_050));

        throttle.Reset();

        Assert.True(throttle.TryAcquire(1_060));
    }
}
