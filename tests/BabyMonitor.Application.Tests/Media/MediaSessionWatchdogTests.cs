using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Тесты вынесенного watchdog сессии: контрольный heartbeat, первый аудиокадр (D1/D2) и media
/// stall. Время и таймеры ручные — <see cref="ManualTimeProvider"/>; тики идут каждые 500 мс
/// (<see cref="MediaSessionWatchdog.WatchdogPeriod"/>), пороги сравниваются через <c>&gt;=</c>,
/// поэтому срабатывание наступает на тике, когда elapsed достигает порога.
/// </summary>
public sealed class MediaSessionWatchdogTests
{
    private static readonly TimeSpan Tick = MediaSessionWatchdog.WatchdogPeriod;

    [Fact]
    public void Нет_первого_heartbeat_за_timeout_даёт_heartbeat_missed_один_раз()
    {
        var time = new ManualTimeProvider();
        // У heartbeat порог меньше media, чтобы media first-frame не «перехватил» исход раньше.
        var health = new SessionHealthMonitor(
            time,
            heartbeatTimeout: TimeSpan.FromSeconds(3),
            mediaTimeout: TimeSpan.FromMinutes(1));
        var failures = new List<Error>();
        var alarms = 0;
        using var watchdog = new MediaSessionWatchdog(
            DeviceRole.Child,
            health,
            time,
            time.GetUtcNow(),
            isReconnect: false,
            onFailure: failures.Add,
            onAlarm: () => alarms++);
        watchdog.Start(new bool[1], new bool[1], attemptGeneration: 1);

        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Empty(failures);

        time.Advance(TimeSpan.FromSeconds(1));
        time.Advance(Tick);

        var error = Assert.Single(failures);
        Assert.Equal(RealtimeTransportErrorCodes.HeartbeatMissed, error.Code);
        Assert.Equal(0, alarms);
    }

    [Fact]
    public void Потеря_heartbeat_после_первого_даёт_heartbeat_missed()
    {
        var time = new ManualTimeProvider();
        var health = new SessionHealthMonitor(
            time,
            heartbeatTimeout: TimeSpan.FromSeconds(5),
            mediaTimeout: TimeSpan.FromMinutes(1));
        var failures = new List<Error>();
        var alarms = 0;
        using var watchdog = new MediaSessionWatchdog(
            DeviceRole.Child,
            health,
            time,
            time.GetUtcNow(),
            isReconnect: false,
            onFailure: failures.Add,
            onAlarm: () => alarms++);
        var heartbeatSeen = new bool[1];
        Volatile.Write(ref heartbeatSeen[0], true);
        health.MarkHeartbeat();
        watchdog.Start(new bool[1], heartbeatSeen, attemptGeneration: 1);

        // с 0 по 2.5 с (elapsed <= 5/2=2.5) control Connected — watchdog молчит.
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Empty(failures);
        time.Advance(Tick);
        Assert.Empty(failures);

        // elapsed > 5 с — control Lost; тик после этого даёт heartbeat_missed.
        time.Advance(TimeSpan.FromSeconds(3));
        time.Advance(Tick);

        var error = Assert.Single(failures);
        Assert.Equal(RealtimeTransportErrorCodes.HeartbeatMissed, error.Code);
        Assert.Equal(0, alarms);
    }

    [Fact]
    public void Первый_кадр_на_первичной_попытке_не_пришёл_за_MediaTimeout_даёт_media_flow_lost_и_тревогу()
    {
        var time = new ManualTimeProvider();
        var health = new SessionHealthMonitor(time, heartbeatTimeout: TimeSpan.FromMinutes(1));
        var failures = new List<Error>();
        var alarms = 0;
        using var watchdog = new MediaSessionWatchdog(
            DeviceRole.Child,
            health,
            time,
            time.GetUtcNow(),
            isReconnect: false,
            onFailure: failures.Add,
            onAlarm: () => alarms++);
        watchdog.Start(new bool[1], new bool[1], attemptGeneration: 1);

        // elapged 1.5 с < MediaTimeout(2 с) — молчит.
        time.Advance(TimeSpan.FromSeconds(1));
        time.Advance(Tick);
        Assert.Empty(failures);

        // тик на 2 с: elapsed = 2 с >= 2 с — первый кадр не пришёл.
        time.Advance(Tick);

        var error = Assert.Single(failures);
        Assert.Equal(RealtimeTransportErrorCodes.MediaFlowLost, error.Code);
        Assert.Equal(1, alarms);
    }

    [Fact]
    public void Первый_кадр_на_reconnect_ждётся_ReconnectFirstFrameTimeout_а_не_MediaTimeout()
    {
        var time = new ManualTimeProvider();
        var health = new SessionHealthMonitor(
            time,
            heartbeatTimeout: TimeSpan.FromMinutes(1));
        var failures = new List<Error>();
        var alarms = 0;
        using var watchdog = new MediaSessionWatchdog(
            DeviceRole.Child,
            health,
            time,
            time.GetUtcNow(),
            isReconnect: true,
            onFailure: failures.Add,
            onAlarm: () => alarms++);
        watchdog.Start(new bool[1], new bool[1], attemptGeneration: 1);

        // 7 с > MediaTimeout(2 с), но < ReconnectFirstFrameTimeout(8 с) — микрофонный канал молчит.
        time.Advance(TimeSpan.FromSeconds(7));
        Assert.Empty(failures);

        time.Advance(TimeSpan.FromSeconds(1));
        time.Advance(Tick);

        var error = Assert.Single(failures);
        Assert.Equal(RealtimeTransportErrorCodes.MediaFlowLost, error.Code);
        Assert.Equal(1, alarms);
        Assert.True(MediaSessionWatchdog.ReconnectFirstFrameTimeout > TimeSpan.FromSeconds(7));
    }

    [Fact]
    public void Media_stall_после_появления_кадров_даёт_media_flow_lost_и_тревогу()
    {
        var time = new ManualTimeProvider();
        var health = new SessionHealthMonitor(time, heartbeatTimeout: TimeSpan.FromMinutes(1));
        var failures = new List<Error>();
        var alarms = 0;
        using var watchdog = new MediaSessionWatchdog(
            DeviceRole.Parent,
            health,
            time,
            time.GetUtcNow(),
            isReconnect: false,
            onFailure: failures.Add,
            onAlarm: () => alarms++);
        var mediaFlowing = new bool[1];
        Volatile.Write(ref mediaFlowing[0], true);
        health.MarkMediaFrame();
        watchdog.Start(mediaFlowing, new bool[1], attemptGeneration: 1);

        // 2 с: elapsed <= MediaTimeout(2 с) — ещё Flowing, молчит.
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Empty(failures);

        // 2.5 с: Stalled — media_flow_lost + одноразовая тревога.
        time.Advance(Tick);
        time.Advance(Tick);

        var error = Assert.Single(failures);
        Assert.Equal(RealtimeTransportErrorCodes.MediaFlowLost, error.Code);
        Assert.Equal(1, alarms);
    }

    [Fact]
    public void Повторные_tick_и_повторный_Start_не_вызывают_onFailure_дважды()
    {
        var time = new ManualTimeProvider();
        var health = new SessionHealthMonitor(time, heartbeatTimeout: TimeSpan.FromMinutes(1));
        var failures = new List<Error>();
        var alarms = 0;
        using var watchdog = new MediaSessionWatchdog(
            DeviceRole.Child,
            health,
            time,
            time.GetUtcNow(),
            isReconnect: false,
            onFailure: failures.Add,
            onAlarm: () => alarms++);
        watchdog.Start(new bool[1], new bool[1], attemptGeneration: 1);
        watchdog.Start(new bool[1], new bool[1], attemptGeneration: 1);

        // Первый тик на 3 с выставляет исход; последующие тики исход не меняют.
        time.Advance(TimeSpan.FromSeconds(3));
        time.Advance(TimeSpan.FromSeconds(5));

        var error = Assert.Single(failures);
        Assert.Equal(RealtimeTransportErrorCodes.MediaFlowLost, error.Code);
        Assert.Equal(1, alarms);
    }

    [Fact]
    public void Dispose_останавливает_таймер()
    {
        var time = new ManualTimeProvider();
        var health = new SessionHealthMonitor(time, mediaTimeout: TimeSpan.FromSeconds(1));
        var failures = new List<Error>();
        var watchdog = new MediaSessionWatchdog(
            DeviceRole.Child,
            health,
            time,
            time.GetUtcNow(),
            isReconnect: false,
            onFailure: failures.Add,
            onAlarm: () => { });
        watchdog.Start(new bool[1], new bool[1], attemptGeneration: 1);

        watchdog.Dispose();
        time.Advance(TimeSpan.FromSeconds(30));

        Assert.Empty(failures);
        Assert.Equal(0, time.PendingTimerCount);
    }
}
