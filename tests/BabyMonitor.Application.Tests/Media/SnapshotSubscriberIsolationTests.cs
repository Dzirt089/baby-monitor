using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M05: исключение одного подписчика SnapshotChanged изолируется (NotifyCleanupFailure),
/// остальные подписчики продолжают получать снимки, а run/Stop/Dispose не ломаются.
/// </summary>
public sealed class SnapshotSubscriberIsolationTests
{
    [Fact]
    public async Task Бросивший_подписчик_не_ломает_запуск_доставку_и_Stop()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var observed = new ConcurrentQueue<Exception>();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cleanupFailureObserver: observed.Enqueue);
        var states = new ConcurrentQueue<MediaSessionState>();
        coordinator.SnapshotChanged += (_, _) => throw new InvalidOperationException("Сломанный подписчик.");
        coordinator.SnapshotChanged += (_, snapshot) => states.Enqueue(snapshot.State);

        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);
        harness.Discovery.LastSession!.AddPeer(FixHarnessHelpers.CreatePeer());
        await FixHarnessHelpers.WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => harness.Playback.LastSession is not null,
            "playback стартовал");
        transport.RaiseHeartbeat();
        transport.PushEncodedFrame(new byte[] { 1 });
        await FixHarnessHelpers.WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.Contains(MediaSessionState.MediaFlowing, states);
        Assert.Contains(MediaSessionState.Stopped, states);
        Assert.NotEmpty(observed);
        await coordinator.DisposeAsync();
    }
}
