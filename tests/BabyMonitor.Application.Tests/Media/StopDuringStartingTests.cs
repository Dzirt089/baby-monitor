using System.Reflection;
using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M17: Stop во время Starting (доменная сессия ещё Idle) доводит её до терминального
/// состояния Stopping/Stopped, а не оставляет Idle с IsTerminal=false.
/// </summary>
public sealed class StopDuringStartingTests
{
    [Fact]
    public async Task Stop_во_время_Starting_доводит_Idle_сессию_до_терминальной()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        await using var coordinator = harness.Create(DeviceRole.Child);
        using var startingEntered = new ManualResetEventSlim(false);
        using var releaseStarting = new ManualResetEventSlim(false);
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State == MediaSessionState.Starting)
            {
                startingEntered.Set();
                releaseStarting.Wait(TimeSpan.FromSeconds(10));
            }
        };

        var startTask = Task.Run(() => coordinator.StartAsync(CancellationToken.None));
        Assert.True(startingEntered.Wait(TimeSpan.FromSeconds(5)), "Starting-подписчик не вызван");
        var stopTask = coordinator.StopAsync(CancellationToken.None);
        releaseStarting.Set();
        var stop = await stopTask.WaitAsync(TimeSpan.FromSeconds(10));
        await startTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

        var session = GetPrivateField<MonitoringSession>(coordinator, "_session");
        Assert.True(session.IsTerminal, $"Доменная сессия после Stop в Starting осталась {session.State} (IsTerminal=false)");
    }

    [Fact]
    public async Task Parent_Stop_во_время_Starting_доводит_Idle_сессию_до_терминальной()
    {
        var harness = new FixHarness();
        await using var coordinator = harness.Create(DeviceRole.Parent);
        using var startingEntered = new ManualResetEventSlim(false);
        using var releaseStarting = new ManualResetEventSlim(false);
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State == MediaSessionState.Starting)
            {
                startingEntered.Set();
                releaseStarting.Wait(TimeSpan.FromSeconds(10));
            }
        };

        var startTask = Task.Run(() => coordinator.StartAsync(CancellationToken.None));
        Assert.True(startingEntered.Wait(TimeSpan.FromSeconds(5)), "Starting-подписчик Parent не вызван");
        var stopTask = coordinator.StopAsync(CancellationToken.None);
        releaseStarting.Set();
        var stop = await stopTask.WaitAsync(TimeSpan.FromSeconds(10));
        await startTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

        var session = GetPrivateField<MonitoringSession>(coordinator, "_session");
        Assert.True(session.IsTerminal, $"Доменная сессия Parent после Stop в Starting осталась {session.State} (IsTerminal=false)");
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
