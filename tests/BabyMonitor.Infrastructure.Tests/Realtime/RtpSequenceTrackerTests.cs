using BabyMonitor.Infrastructure.Realtime;

namespace BabyMonitor.Infrastructure.Tests.Realtime;

/// <summary>
/// Тесты <see cref="RtpSequenceTracker"/>: определение числа потерянных RTP-кадров перед текущим
/// по разрыву 16-битной нумерации последовательности; дубликаты и старые/переупорядоченные пакеты
/// не дают ложной потери и не сдвигают базу; слишком большой скачок вперёд даёт 0 и сбрасывает
/// базу на текущий номер, чтобы следующие кадры считались от новой базы.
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
    public void Скачок_вперёд_100_40000_сбрасывает_базу_и_следующие_кадры_считаются_от_неё()
    {
        var tracker = new RtpSequenceTracker();

        Assert.Equal(0, tracker.Observe(100));
        Assert.Equal(0, tracker.Observe(40000));
        Assert.Equal(0, tracker.Observe(40001));
        Assert.Equal(1, tracker.Observe(40003));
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

    [Fact]
    public void Reorder_100_99_101_не_даёт_ложной_потери()
    {
        var tracker = new RtpSequenceTracker();

        Assert.Equal(0, tracker.Observe(100));
        Assert.Equal(0, tracker.Observe(99));
        Assert.Equal(0, tracker.Observe(101));
        Assert.Equal(0, tracker.Observe(102));
    }

    [Fact]
    public void Reorder_100_99_103_считает_два_потерянных_кадра_а_не_три()
    {
        var tracker = new RtpSequenceTracker();

        Assert.Equal(0, tracker.Observe(100));
        Assert.Equal(0, tracker.Observe(99));
        Assert.Equal(2, tracker.Observe(103));
    }

    [Fact]
    public void Reorder_через_переполнение_65534_65535_0_65535_1_не_даёт_ложной_потери()
    {
        var tracker = new RtpSequenceTracker();

        Assert.Equal(0, tracker.Observe(65534));
        Assert.Equal(0, tracker.Observe(65535));
        Assert.Equal(0, tracker.Observe(0));
        Assert.Equal(0, tracker.Observe(65535));
        Assert.Equal(0, tracker.Observe(1));
        Assert.Equal(0, tracker.Observe(2));
    }

    [Fact]
    public void Reorder_через_переполнение_потом_реальная_потеря_считается_от_максимума()
    {
        var tracker = new RtpSequenceTracker();

        Assert.Equal(0, tracker.Observe(65534));
        Assert.Equal(0, tracker.Observe(65535));
        Assert.Equal(0, tracker.Observe(0));
        Assert.Equal(0, tracker.Observe(65535));
        Assert.Equal(2, tracker.Observe(3));
    }
}
