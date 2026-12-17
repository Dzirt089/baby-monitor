using BabyMonitor.Infrastructure.Realtime;

namespace BabyMonitor.Infrastructure.Tests.Realtime;

/// <summary>
/// Тесты <see cref="RtpSequenceTracker"/>: определение числа потерянных RTP-кадров перед текущим
/// по разрыву 16-битной нумерации последовательности; дубликаты, старые и огромные скачки не
/// дают ложной потери и сбрасывают базу.
/// </summary>
public sealed class RtpSequenceTrackerTests
{
    [Fact]
    public void Первый_кадр_0_последовательные_0_разрыв_1_и_5_даёт_1_и_4_дубликат_0_скачок_назад_0()
    {
        var tracker = new RtpSequenceTracker();

        Assert.Equal(0, tracker.Observe(100));
        Assert.Equal(0, tracker.Observe(101));

        Assert.Equal(1, tracker.Observe(103));
        Assert.Equal(4, tracker.Observe(108));

        Assert.Equal(0, tracker.Observe(108));
        Assert.Equal(0, tracker.Observe(105));
    }

    [Fact]
    public void Огромный_скачок_даёт_0_и_сбрасывает_базу_следующий_кадр_снова_0()
    {
        var tracker = new RtpSequenceTracker();

        Assert.Equal(0, tracker.Observe(100));
        Assert.Equal(0, tracker.Observe(500));
        Assert.Equal(0, tracker.Observe(501));
        Assert.Equal(1, tracker.Observe(503));
    }

    [Fact]
    public void Переполнение_16_битной_нумерации_считает_потерю_корректно()
    {
        var tracker = new RtpSequenceTracker();

        Assert.Equal(0, tracker.Observe(65534));
        Assert.Equal(0, tracker.Observe(65535));
        Assert.Equal(1, tracker.Observe(1));
        Assert.Equal(0, tracker.Observe(2));
    }
}
