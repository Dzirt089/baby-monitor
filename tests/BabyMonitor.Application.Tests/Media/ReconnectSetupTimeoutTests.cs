using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M07: таймаут reconnect-попытки распространяется на StartAsync capture/playback: зависший
/// старт аудиоадаптера не должен навсегда блокировать попытку после истечения setup timeout.
/// </summary>
public sealed class ReconnectSetupTimeoutTests
{
    [Fact]
    public async Task Parent_reconnect_зависший_playback_StartAsync_ограничен_setup_timeout()
    {
        var harness = new FixHarness();
        var firstTransport = new FakeRealtimeTransportSession();
        var connectCalls = 0;
        harness.Transport.ConnectHandler = _ =>
        {
            var session = Interlocked.Increment(ref connectCalls) == 1
                ? firstTransport
                : new FakeRealtimeTransportSession();
            return Task.FromResult(Result<IRealtimeTransportSession>.Success(session));
        };
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            policy: FixHarness.CreatePolicy(maxAttempts: 5),
            reconnectAttemptTimeout: TimeSpan.FromSeconds(1));
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, firstTransport);
        harness.Discovery.AutoPeer = FixHarnessHelpers.CreatePeer();
        harness.Playback.StartHandler = async (_, cancellationToken) =>
        {
            await NeverCompletesAsync(cancellationToken);
            return Result<IAudioPlaybackSession>.Failure(new Error("test.unreachable", "unreachable"));
        };

        firstTransport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await FixHarnessHelpers.WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => harness.Discovery.StartCalls >= 3,
            "Зависший playback.StartAsync не ограничен setup timeout reconnect-попытки");
        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot!.State);
        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Child_reconnect_зависший_capture_StartAsync_ограничен_setup_timeout()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            policy: FixHarness.CreatePolicy(maxAttempts: 5),
            reconnectAttemptTimeout: TimeSpan.FromSeconds(1));
        await FixHarnessHelpers.StartFlowingChildAsync(harness, coordinator);
        var acceptCallsBefore = harness.Listener.AcceptCalls;
        harness.Capture.StartHandler = async (_, cancellationToken) =>
        {
            await NeverCompletesAsync(cancellationToken);
            return Result<IAudioCaptureSession>.Failure(new Error("test.unreachable", "unreachable"));
        };

        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await FixHarnessHelpers.WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => harness.Listener.AcceptCalls >= acceptCallsBefore + 2,
            "Зависший capture.StartAsync не ограничен setup timeout reconnect-попытки");
        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot!.State);
        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    private static async Task NeverCompletesAsync(CancellationToken cancellationToken)
    {
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (cancellationToken.Register(
            static state => ((TaskCompletionSource)state!).TrySetResult(),
            released))
        {
            await released.Task;
        }
    }
}
