using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Тесты вынесенного <see cref="MediaSessionTelemetryState"/>: инкременты счётчиков, uptime через
/// <see cref="TimeProvider"/>, отсутствие отрицательных значений и обнуление по <c>Reset</c>.
/// </summary>
public sealed class MediaSessionTelemetryStateTests
{
    [Fact]
    public void Record_инкрементирует_счётчики_и_Build_возвращает_их_снимком()
    {
        var time = new ManualTimeProvider();
        var state = new MediaSessionTelemetryState(time);
        state.Reset(time.GetUtcNow());

        state.RecordSent();
        state.RecordSent();
        state.RecordReceived();
        state.RecordReconnectAttempt();
        state.RecordDropped();
        state.RecordDropped();
        state.RecordDropped();
        state.RecordRecovered();

        var telemetry = state.Build(time, state.LastMediaFrameAt);

        Assert.Equal(2, telemetry.SentFrames);
        Assert.Equal(1, telemetry.ReceivedFrames);
        Assert.Equal(1, telemetry.ReconnectAttempts);
        Assert.Equal(3, telemetry.DroppedFrames);
        Assert.Equal(1, telemetry.RecoveredFrames);
        Assert.NotNull(telemetry.LastMediaFrameAt);
    }

    [Fact]
    public void Build_считает_uptime_через_TimeProvider()
    {
        var time = new ManualTimeProvider();
        var state = new MediaSessionTelemetryState(time);
        state.Reset(time.GetUtcNow());

        time.Advance(TimeSpan.FromSeconds(30));
        time.Advance(TimeSpan.FromSeconds(15));

        var telemetry = state.Build(time, lastMediaFrameAt: null);

        Assert.Equal(TimeSpan.FromSeconds(45), telemetry.Uptime);
        Assert.Null(telemetry.LastMediaFrameAt);
    }

    [Fact]
    public void Uptime_не_бывает_отрицательным_при_откате_времени()
    {
        var time = new ManualTimeProvider();
        var state = new MediaSessionTelemetryState(time);
        state.Reset(time.GetUtcNow());

        time.Advance(TimeSpan.FromSeconds(-10));

        var telemetry = state.Build(time, lastMediaFrameAt: null);

        Assert.Equal(TimeSpan.Zero, telemetry.Uptime);
    }

    [Fact]
    public void Повторный_Reset_обнуляет_все_счётчики_и_время_последнего_кадра()
    {
        var time = new ManualTimeProvider();
        var state = new MediaSessionTelemetryState(time);
        state.Reset(time.GetUtcNow());
        state.RecordSent();
        state.RecordReceived();
        state.RecordReconnectAttempt();
        state.RecordDropped();
        state.RecordRecovered();

        time.Advance(TimeSpan.FromSeconds(5));
        state.Reset(time.GetUtcNow());

        var telemetry = state.Build(time, lastMediaFrameAt: null);

        Assert.Equal(0, telemetry.SentFrames);
        Assert.Equal(0, telemetry.ReceivedFrames);
        Assert.Equal(0, telemetry.ReconnectAttempts);
        Assert.Equal(0, telemetry.DroppedFrames);
        Assert.Equal(0, telemetry.RecoveredFrames);
        Assert.Null(state.LastMediaFrameAt);
        Assert.Equal(TimeSpan.Zero, telemetry.Uptime);

        time.Advance(TimeSpan.FromSeconds(7));
        Assert.Equal(TimeSpan.FromSeconds(7), state.Build(time, lastMediaFrameAt: null).Uptime);
    }

    [Fact]
    public void Счётчики_не_отрицательны_при_параллельных_инкрементах()
    {
        var time = new ManualTimeProvider();
        var state = new MediaSessionTelemetryState(time);
        state.Reset(time.GetUtcNow());

        Parallel.For(0, 500, _ =>
        {
            state.RecordSent();
            state.RecordReceived();
            state.RecordDropped();
            state.RecordRecovered();
            state.RecordReconnectAttempt();
        });

        var telemetry = state.Build(time, state.LastMediaFrameAt);

        Assert.Equal(500, telemetry.SentFrames);
        Assert.Equal(500, telemetry.ReceivedFrames);
        Assert.Equal(500, telemetry.ReconnectAttempts);
        Assert.Equal(500, telemetry.DroppedFrames);
        Assert.Equal(500, telemetry.RecoveredFrames);
        Assert.True(telemetry.SentFrames >= 0 && telemetry.ReceivedFrames >= 0);
    }

    [Fact]
    public void Record_до_Reset_не_бросает_и_ведёт_счётчики_от_нуля()
    {
        var time = new ManualTimeProvider();
        var state = new MediaSessionTelemetryState(time);

        state.RecordSent();

        var telemetry = state.Build(time, lastMediaFrameAt: null);
        Assert.Equal(1, telemetry.SentFrames);
        Assert.Equal(TimeSpan.Zero, telemetry.Uptime);
    }
}
