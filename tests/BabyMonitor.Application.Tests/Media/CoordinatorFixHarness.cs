using System.Buffers.Binary;
using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Connectivity;
using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Общий харнесс новых RED-тестов исправления доставки настроек, гейта передачи по плачу и
/// индикации Child: ручное время, hand-written fakes и детерминированные ожидания без sleep.
/// </summary>
internal sealed class FixHarness
{
    public static readonly TimeSpan DefaultWaitTimeout = TimeSpan.FromSeconds(10);

    public ManualTimeProvider Time { get; } = new();

    public FakePeerDiscovery Discovery { get; } = new();

    public FakePeerAdvertiser Advertiser { get; } = new();

    public FakeRealtimeTransport Transport { get; } = new();

    public FakeRealtimeTransportListener Listener { get; } = new();

    public FakeAudioCapture Capture { get; } = new();

    public FakeAudioPlayback Playback { get; } = new();

    public FakeAudioCodec Codec { get; } = new();

    public FakeConnectivityMonitor Connectivity { get; } = new();

    public MonitoringMediaCoordinator Create(
        DeviceRole role,
        ReconnectPolicy? policy = null,
        string? peerFingerprintSha256 = null,
        TimeSpan? heartbeatTimeout = null,
        TimeSpan? parentAlarmThreshold = null,
        TimeSpan? reconnectAttemptTimeout = null,
        Action<Exception>? cleanupFailureObserver = null,
        IAudioDetectionSettings? detectionSettings = null,
        ICryClassifier? cryClassifier = null,
        ICryDetectionSettings? crySettings = null)
    {
        var coordinator = new MonitoringMediaCoordinator(
            role,
            Discovery,
            Advertiser,
            Transport,
            Listener,
            Capture,
            Playback,
            Codec,
            Connectivity,
            policy ?? CreatePolicy(),
            Time,
            peerFingerprintSha256,
            heartbeatTimeout,
            parentAlarmThreshold,
            reconnectAttemptTimeout,
            cleanupFailureObserver,
            detectionSettings,
            cryClassifier,
            crySettings);
        coordinator.SnapshotChanged += (_, _) => TestSignalHub.Notify();
        return coordinator;
    }

    public static ReconnectPolicy CreatePolicy(int maxAttempts = 3) => new(
        maxAttempts: maxAttempts,
        initialDelay: TimeSpan.FromMilliseconds(10),
        maxDelay: TimeSpan.FromMilliseconds(50),
        jitterRatio: 0);
}

/// <summary>
/// Сигнальный хаб тестовых ожиданий: фейки/координатор уведомляют его при изменении состояния,
/// а WaitUntilOrAssertAsync ждёт сигнал вместо busy-spin.
/// </summary>
internal static class TestSignalHub
{
    private static readonly object Sync = new();
    private static TaskCompletionSource Signal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public static void Notify()
    {
        TaskCompletionSource previous;
        lock (Sync)
        {
            previous = Signal;
            Signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        previous.TrySetResult();
    }

    public static Task WaitAsync()
    {
        lock (Sync)
        {
            return Signal.Task;
        }
    }
}

internal static class FixHarnessHelpers
{
    public static DiscoveredPeer CreatePeer() => new(
        "child-discovery-id",
        new TransportEndpoint("192.168.1.10", PeerDiscoveryConstants.ProvisionalTransportPort),
        DeviceRole.Child,
        PeerDiscoveryConstants.CurrentProtocolVersion);

    public static byte[] CreatePcmFrame(short amplitude)
    {
        var frame = new byte[AudioFormat.Default.Frame20MsBytes];
        for (var offset = 0; offset < frame.Length; offset += sizeof(short))
        {
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(offset, sizeof(short)), amplitude);
        }

        return frame;
    }

    public static bool FrameHasAmplitude(byte[] pcm, short expected, int tolerance = 1)
    {
        if (pcm.Length < sizeof(short))
        {
            return false;
        }

        for (var offset = 0; offset + sizeof(short) <= pcm.Length; offset += sizeof(short))
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(offset, sizeof(short)));
            if (Math.Abs(sample - expected) > tolerance)
            {
                return false;
            }
        }

        return true;
    }

    public static async Task<MediaSessionSnapshot> WaitForStateAsync(
        MonitoringMediaCoordinator coordinator,
        MediaSessionState state)
    {
        var signal = new TaskCompletionSource<MediaSessionSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(object? sender, MediaSessionSnapshot snapshot)
        {
            if (snapshot.State == state)
            {
                signal.TrySetResult(snapshot);
            }
        }

        coordinator.SnapshotChanged += Handler;
        try
        {
            if (coordinator.Snapshot is { } current && current.State == state)
            {
                return current;
            }

            return await signal.Task.WaitAsync(FixHarness.DefaultWaitTimeout);
        }
        finally
        {
            coordinator.SnapshotChanged -= Handler;
        }
    }

    /// <summary>Ожидание условия с падением именно на assertion (а не по таймауту xUnit).</summary>
    public static async Task WaitUntilOrAssertAsync(
        Func<bool> condition,
        string message,
        TimeSpan? timeout = null)
    {
        var startedAt = TimeProvider.System.GetTimestamp();
        var limit = timeout ?? FixHarness.DefaultWaitTimeout;
        while (!condition())
        {
            var elapsed = TimeProvider.System.GetElapsedTime(startedAt);
            if (elapsed > limit)
            {
                Assert.Fail(message);
            }

            var waitTask = TestSignalHub.WaitAsync();
            if (condition())
            {
                return;
            }

            using var timeoutCts = new CancellationTokenSource();
            var timeoutTask = Task.Delay(limit - elapsed, TimeProvider.System, timeoutCts.Token);
            var completed = await Task.WhenAny(waitTask, timeoutTask);
            timeoutCts.Cancel();
            if (ReferenceEquals(completed, timeoutTask) && !condition())
            {
                Assert.Fail(message);
            }
        }
    }

    /// <summary>Продвигает fake-время до выполнения условия (сигнальные ожидания без sleep).</summary>
    public static async Task AdvanceUntilOrAssertAsync(
        ManualTimeProvider time,
        Func<bool> condition,
        string message,
        TimeSpan? timeout = null) =>
        await AdvanceUntilOrAssertCoreAsync(
            time,
            condition,
            message,
            beforeAdvance: null,
            step: TimeSpan.FromMilliseconds(250),
            timeout);

    /// <summary>
    /// То же ожидание с действием перед каждым шагом времени (например, heartbeat/кадр):
    /// условие проверяется до реального таймаута, а не по фиксированному числу шагов.
    /// </summary>
    public static async Task AdvanceUntilOrAssertAsync(
        ManualTimeProvider time,
        Func<bool> condition,
        string message,
        Action beforeAdvance,
        TimeSpan? step = null,
        TimeSpan? timeout = null) =>
        await AdvanceUntilOrAssertCoreAsync(
            time,
            condition,
            message,
            beforeAdvance,
            step ?? TimeSpan.FromMilliseconds(250),
            timeout);

    /// <summary>
    /// Ожидание с асинхронным шагом перед продвижением fake-времени: позволяет дождаться
    /// обработки поданных кадров/тиков, чтобы fake-время не убежало от media-цикла под нагрузкой.
    /// </summary>
    public static async Task AdvanceUntilOrAssertAsync(
        ManualTimeProvider time,
        Func<bool> condition,
        string message,
        Func<TimeSpan, Task> beforeAdvanceAsync,
        TimeSpan? step = null,
        TimeSpan? timeout = null)
    {
        var startedAt = TimeProvider.System.GetTimestamp();
        var limit = timeout ?? FixHarness.DefaultWaitTimeout;
        var advance = step ?? TimeSpan.FromMilliseconds(250);
        while (!condition())
        {
            var elapsed = TimeProvider.System.GetElapsedTime(startedAt);
            if (elapsed > limit)
            {
                Assert.Fail(message);
            }

            await beforeAdvanceAsync(limit - elapsed);
            time.Advance(advance);
            await PumpAsync();
        }
    }

    /// <summary>
    /// Продвигает fake-время ветки паузы Child, синхронизируя каждый шаг с отправкой кадра
    /// тишины: иначе watchdog может сработать раньше, чем продолжение PeriodicTimer обработает
    /// тик под нагрузкой.
    /// </summary>
    public static async Task AdvancePauseMediaUntilOrAssertAsync(
        FixHarness harness,
        FakeRealtimeTransportSession transport,
        Func<bool> condition,
        string message,
        TimeSpan? step = null,
        TimeSpan? timeout = null)
    {
        var startedAt = TimeProvider.System.GetTimestamp();
        var limit = timeout ?? FixHarness.DefaultWaitTimeout;
        var advance = step ?? TimeSpan.FromMilliseconds(50);
        while (!condition())
        {
            var elapsed = TimeProvider.System.GetElapsedTime(startedAt);
            if (elapsed > limit)
            {
                Assert.Fail(message);
            }

            transport.RaiseHeartbeat();
            var sentBefore = transport.SendAudioCalls;
            harness.Time.Advance(advance);
            await PumpAsync();
            await WaitUntilOrAssertAsync(
                () => transport.SendAudioCalls > sentBefore,
                message + " (ветка паузы не отправила кадр тишины)",
                TimeSpan.FromSeconds(5));
        }
    }

    private static async Task AdvanceUntilOrAssertCoreAsync(
        ManualTimeProvider time,
        Func<bool> condition,
        string message,
        Action? beforeAdvance,
        TimeSpan step,
        TimeSpan? timeout)
    {
        var startedAt = TimeProvider.System.GetTimestamp();
        var limit = timeout ?? FixHarness.DefaultWaitTimeout;
        while (!condition())
        {
            if (TimeProvider.System.GetElapsedTime(startedAt) > limit)
            {
                Assert.Fail(message);
            }

            beforeAdvance?.Invoke();
            time.Advance(step);
            await PumpAsync();
        }
    }

    /// <summary>Даёт продолжениям управляемых таймеров/задач выполниться без реальных задержек.</summary>
    public static async Task PumpAsync()
    {
        for (var iteration = 0; iteration < 16; iteration++)
        {
            await Task.Yield();
        }
    }

    /// <summary>Продвигает fake-время небольшими шагами, давая продолжениям таймеров выполниться.</summary>
    public static async Task AdvanceTimeAsync(ManualTimeProvider time, TimeSpan total)
    {
        var remaining = total;
        while (remaining > TimeSpan.Zero)
        {
            var step = remaining < TimeSpan.FromMilliseconds(50) ? remaining : TimeSpan.FromMilliseconds(50);
            time.Advance(step);
            remaining -= step;
            await PumpAsync();
        }
    }

    /// <summary>
    /// Продвигает fake-время Parent, сохраняя heartbeat и поток аудиокадров живыми: иначе
    /// watchdog сработает по heartbeat/media раньше, чем проявится проверяемое поведение Settings.
    /// </summary>
    public static async Task AdvanceWithLiveParentMediaAsync(
        FixHarness harness,
        MonitoringMediaCoordinator coordinator,
        FakeRealtimeTransportSession transport,
        FakeAudioPlaybackSession playback,
        TimeSpan duration)
    {
        var remaining = duration;
        var step = TimeSpan.FromMilliseconds(250);
        while (remaining > TimeSpan.Zero)
        {
            var advance = remaining < step ? remaining : step;
            await PushParentMediaStepAsync(transport, coordinator, playback, null);
            harness.Time.Advance(advance);
            remaining -= advance;
            await PumpAsync();
        }
    }

    /// <summary>
    /// Продвигает fake-время Parent до выполнения условия, поддерживая heartbeat/кадры и не
    /// зависая на ожидании кадра, если сессия уже деградировала (для точной RED-диагностики).
    /// </summary>
    public static async Task AdvanceWithLiveParentMediaUntilOrAssertAsync(
        FixHarness harness,
        MonitoringMediaCoordinator coordinator,
        FakeRealtimeTransportSession transport,
        FakeAudioPlaybackSession playback,
        Func<bool> condition,
        string message)
    {
        await AdvanceUntilOrAssertAsync(
            harness.Time,
            condition,
            message,
            async remaining => await PushParentMediaStepAsync(transport, coordinator, playback, remaining),
            step: TimeSpan.FromMilliseconds(250));
    }

    private static async Task PushParentMediaStepAsync(
        FakeRealtimeTransportSession transport,
        MonitoringMediaCoordinator coordinator,
        FakeAudioPlaybackSession playback,
        TimeSpan? remaining)
    {
        transport.RaiseHeartbeat();
        var writesBefore = playback.WriteCalls;
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitUntilOrAssertAsync(
            () => playback.WriteCalls > writesBefore
                || coordinator.Snapshot!.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed,
            "кадр Parent обработан",
            timeout: remaining);
    }

    /// <summary>Ждёт условие, поддерживая heartbeat живым (без реальных таймеров).</summary>
    public static async Task WaitWithHeartbeatAsync(
        FakeRealtimeTransportSession transport,
        Func<bool> condition,
        string message,
        TimeSpan? timeout = null)
    {
        var startedAt = TimeProvider.System.GetTimestamp();
        var limit = timeout ?? FixHarness.DefaultWaitTimeout;
        while (!condition())
        {
            var elapsed = TimeProvider.System.GetElapsedTime(startedAt);
            if (elapsed > limit)
            {
                Assert.Fail(message);
            }

            transport.RaiseHeartbeat();
            var waitTask = TestSignalHub.WaitAsync();
            if (condition())
            {
                return;
            }

            using var timeoutCts = new CancellationTokenSource();
            var timeoutTask = Task.Delay(limit - elapsed, TimeProvider.System, timeoutCts.Token);
            var completed = await Task.WhenAny(waitTask, timeoutTask);
            timeoutCts.Cancel();
            if (ReferenceEquals(completed, timeoutTask) && !condition())
            {
                Assert.Fail(message);
            }
        }
    }

    public static async Task<(FakeRealtimeTransportSession Transport, FakeAudioCaptureSession Capture)> StartFlowingChildAsync(
        FixHarness harness,
        MonitoringMediaCoordinator coordinator)
    {
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);

        var transport = await harness.Listener.WaitForAcceptAsync(1);
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilOrAssertAsync(() => harness.Capture.LastSession is not null, "capture стартовал");

        var capture = harness.Capture.LastSession!;
        var frame = new byte[AudioFormat.Default.Frame20MsBytes];
        capture.PushPcm(frame, frame);
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);
        return (transport, capture);
    }

    /// <summary>
    /// Запускает Child и дожидается только Connected/capture, не требуя отправки кадров: нужно
    /// для тестов закрытого гейта, когда кадры законно не отправляются.
    /// </summary>
    public static async Task<(FakeRealtimeTransportSession Transport, FakeAudioCaptureSession Capture)> StartChildSessionAsync(
        FixHarness harness,
        MonitoringMediaCoordinator coordinator)
    {
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);

        var transport = await harness.Listener.WaitForAcceptAsync(1);
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilOrAssertAsync(() => harness.Capture.LastSession is not null, "capture стартовал");
        return (transport, harness.Capture.LastSession!);
    }

    public static async Task<(FakeRealtimeTransportSession Transport, FakeAudioPlaybackSession Playback)> StartParentConnectedAsync(
        FixHarness harness,
        MonitoringMediaCoordinator coordinator,
        FakeRealtimeTransportSession transport,
        bool pushFirstFrame = true)
    {
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilOrAssertAsync(() => harness.Playback.LastSession is not null, "playback стартовал");
        if (pushFirstFrame)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
            await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);
        }

        return (transport, harness.Playback.LastSession!);
    }
}
