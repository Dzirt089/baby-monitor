using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M14: пустые проглатывающие catch в cleanup walk/Dispose передают исключение в
/// NotifyCleanupFailure, не подменяя исход попытки.
/// </summary>
public sealed class CleanupObservationTests
{
    [Fact]
    public async Task Parent_ошибка_pending_MoveNext_в_cleanup_наблюдается()
    {
        var harness = new FixHarness();
        var observed = new ConcurrentQueue<Exception>();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Failure(
            new Error(RealtimeTransportErrorCodes.PeerUnavailable, "Rogue candidate.")));
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cleanupFailureObserver: observed.Enqueue);
        await coordinator.StartAsync(CancellationToken.None);
        var discovery = harness.Discovery.LastSession!;
        discovery.EnumerationException = new InvalidOperationException("Malformed discovery stream.");
        discovery.AddPeer(FixHarnessHelpers.CreatePeer());

        var failed = await FixHarnessHelpers.WaitForStateAsync(coordinator, MediaSessionState.Failed);

        Assert.Equal(MediaSessionErrorCodes.AdapterFailure, failed.Error!.Code);
        Assert.Contains(observed, exception => exception is InvalidOperationException);
    }

    [Fact]
    public async Task Parent_ошибка_DisposeAsync_enumeration_наблюдается_и_не_подменяет_исход()
    {
        var harness = new FixHarness();
        var observed = new ConcurrentQueue<Exception>();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Failure(
            new Error(RealtimeTransportErrorCodes.UnsupportedVersion, "Peer отклонён.")));
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cleanupFailureObserver: observed.Enqueue);
        await coordinator.StartAsync(CancellationToken.None);
        var discovery = harness.Discovery.LastSession!;
        discovery.EnumeratorDisposeException = new IOException("Dispose enumeration failed.");
        discovery.AddPeer(FixHarnessHelpers.CreatePeer());

        var failed = await FixHarnessHelpers.WaitForStateAsync(coordinator, MediaSessionState.Failed);

        Assert.Equal(RealtimeTransportErrorCodes.UnsupportedVersion, failed.Error!.Code);
        Assert.Contains(observed, exception => exception is IOException);
    }
}
