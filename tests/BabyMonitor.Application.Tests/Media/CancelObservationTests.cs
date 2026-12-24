using System.Reflection;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M09: non-OCE исключение отменяемой pending-задачи наблюдается через NotifyCleanupFailure и
/// не подменяет исход попытки (SessionLost(adapter_failure)).
/// </summary>
public sealed class CancelObservationTests
{
    [Fact]
    public async Task Child_non_OCE_отменяемой_задачи_наблюдается_и_не_подменяет_исход()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var observed = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cleanupFailureObserver: observed.Enqueue);
        harness.Capture.OnStarted = () =>
            harness.Capture.LastSession!.ReadHandler = WaitForCancellationAndThrowAsync;
        var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => capture.ReadCalls >= 1,
            "media-цикл вошёл в чтение capture");

        transport.Fail(new Error(RealtimeTransportErrorCodes.SessionClosed, "Peer закрыл сессию."));
        await FixHarnessHelpers.WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        Assert.Contains(observed, exception => exception is InvalidOperationException);
        var session = GetPrivateField<MonitoringSession>(coordinator, "_session");
        Assert.Equal(DisconnectReason.PeerClosed, session.CurrentDisconnectReason);
    }

    private static async ValueTask<int> WaitForCancellationAndThrowAsync(
        Memory<byte> destination,
        CancellationToken cancellationToken)
    {
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (cancellationToken.Register(
            static state => ((TaskCompletionSource)state!).TrySetResult(),
            released))
        {
            await released.Task;
        }

        throw new InvalidOperationException("Адаптер бросил non-OCE при отмене.");
    }

    private static T GetPrivateField<T>(MonitoringMediaCoordinator coordinator, string fieldName)
    {
        var field = typeof(MonitoringMediaCoordinator).GetField(
            fieldName,
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено приватное поле: {fieldName}");
        return (T)field.GetValue(coordinator)!;
    }
}
