using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M02: доставка Stopping/Failed/Stopped не должна удерживать _terminalPublicationGate и
/// блокировать StopAsync/DisposeAsync, если подписчик не возвращает управление.
/// </summary>
public sealed class TerminalPublicationGateTests
{
    [Fact]
    public async Task Stop_при_блокирующемся_подписчике_Stopped_завершается_bounded()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        await using var coordinator = harness.Create(DeviceRole.Child);
        using var releaseStopped = new ManualResetEventSlim(false);
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State == MediaSessionState.Stopped)
            {
                releaseStopped.Wait(TimeSpan.FromSeconds(30));
            }
        };
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);

        var stopTask = coordinator.StopAsync(CancellationToken.None);
        try
        {
            await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
                harness.Time,
                () => stopTask.IsCompleted,
                "StopAsync завис при блокирующемся подписчике Stopped (гейт/подписчик).");
            var stop = await stopTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        }
        finally
        {
            releaseStopped.Set();
        }
    }

    [Fact]
    public async Task Stop_при_блокирующемся_подписчике_Stopping_завершается_bounded()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        await using var coordinator = harness.Create(DeviceRole.Child);
        using var releaseStopping = new ManualResetEventSlim(false);
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State == MediaSessionState.Stopping)
            {
                releaseStopping.Wait(TimeSpan.FromSeconds(30));
            }
        };
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);

        var stopTask = coordinator.StopAsync(CancellationToken.None);
        try
        {
            await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
                harness.Time,
                () => stopTask.IsCompleted,
                "StopAsync завис при блокирующемся подписчике Stopping.");
            var stop = await stopTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        }
        finally
        {
            releaseStopping.Set();
        }
    }
}
