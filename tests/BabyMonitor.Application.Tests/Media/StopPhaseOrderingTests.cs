using System.Collections.Concurrent;
using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Блокеры 1–3 верификатора: stop/terminal-доставка сериализована единой очередью,
/// sequencing-гейт не освобождается при заблокированном подписчике, следующий снимок
/// доставляется только после возврата предыдущего, без инверсии Stopping/Stopped.
/// </summary>
public sealed class StopPhaseOrderingTests
{
    [Fact]
    public async Task Stop_с_блокирующимся_Stopping_подписчиком_держит_порядок_и_не_вызывает_Stopped_параллельно()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        await using var coordinator = harness.Create(DeviceRole.Child);
        var states = new ConcurrentQueue<MediaSessionState>();
        using var stoppingEntered = new ManualResetEventSlim(false);
        using var releaseStopping = new ManualResetEventSlim(false);
        var active = 0;
        var maxActive = 0;
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            var current = Interlocked.Increment(ref active);
            UpdateMax(ref maxActive, current);
            try
            {
                states.Enqueue(snapshot.State);
                if (snapshot.State == MediaSessionState.Stopping)
                {
                    stoppingEntered.Set();
                    releaseStopping.Wait(TimeSpan.FromSeconds(10));
                }
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        };
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);

        var stopTask = coordinator.StopAsync(CancellationToken.None);
        try
        {
            Assert.True(stoppingEntered.Wait(TimeSpan.FromSeconds(5)), "Stopping-подписчик не вызван");
            await AdvanceUntilCompletedAsync(harness.Time, stopTask, "StopAsync при блокирующемся Stopping");

            Assert.DoesNotContain(
                MediaSessionState.Stopped,
                states.ToArray());
            Assert.Equal(1, Volatile.Read(ref maxActive));

            releaseStopping.Set();
            await FixHarnessHelpers.WaitUntilOrAssertAsync(
                () => states.Contains(MediaSessionState.Stopped),
                "Stopped доставлен после возврата из Stopping");
            var stop = await stopTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

            var ordered = states.ToArray();
            var startingIndex = Array.IndexOf(ordered, MediaSessionState.Starting);
            var stoppingIndex = Array.IndexOf(ordered, MediaSessionState.Stopping);
            var stoppedIndex = Array.IndexOf(ordered, MediaSessionState.Stopped);
            Assert.True(startingIndex >= 0 && stoppingIndex > startingIndex && stoppedIndex > stoppingIndex,
                "Нарушен порядок Starting→Stopping→Stopped: " + string.Join(",", ordered));
            Assert.Equal(1, Volatile.Read(ref maxActive));
        }
        finally
        {
            releaseStopping.Set();
        }
    }

    [Fact]
    public async Task Повторный_Stop_после_блокирующего_подписчика_доставляет_Stopped_и_не_вешает_очередь()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        await using var coordinator = harness.Create(DeviceRole.Child);
        using var releaseStopping = new ManualResetEventSlim(false);
        var blockStoppingOnce = 1;
        var states = new ConcurrentQueue<MediaSessionState>();
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            states.Enqueue(snapshot.State);
            if (snapshot.State == MediaSessionState.Stopping
                && Interlocked.Exchange(ref blockStoppingOnce, 0) == 1)
            {
                releaseStopping.Wait(TimeSpan.FromSeconds(10));
            }
        };

        var firstStart = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(firstStart.IsSuccess);
        var firstStopTask = coordinator.StopAsync(CancellationToken.None);
        await AdvanceUntilCompletedAsync(harness.Time, firstStopTask, "первый StopAsync");
        releaseStopping.Set();
        var firstStop = await firstStopTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, firstStop.Value.State);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => states.Count(state => state == MediaSessionState.Stopped) >= 1,
            "первый Stopped доставлен");

        var secondStart = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(secondStart.IsSuccess);
        var secondStop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, secondStop.Value.State);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => states.Count(state => state == MediaSessionState.Stopped) >= 2,
            "повторный Stopped доставлен после блокирующего подписчика");
    }

    [Fact]
    public async Task Stop_гонка_Release_с_таймаутом_terminal_gate_не_теряет_семафор()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        await using var coordinator = harness.Create(DeviceRole.Child);
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);

        var gate = GetPrivateField<SemaphoreSlim>(coordinator, "_terminalPublicationGate");
        Assert.True(gate.Wait(0));
        var released = 0;
        harness.Time.AfterTimerCallback = due =>
        {
            if (due == TimeSpan.FromSeconds(5)
                && Interlocked.Exchange(ref released, 1) == 0)
            {
                gate.Release();
            }
        };

        try
        {
            var stopTask = coordinator.StopAsync(CancellationToken.None);
            await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
                harness.Time,
                () => stopTask.IsCompleted,
                "StopAsync после гонки Release/таймаута terminal-гейта");
            var stop = await stopTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
            Assert.True(
                gate.Wait(0),
                "terminalPublicationGate остался захваченным после гонки Release/таймаута");
            gate.Release();
        }
        finally
        {
            harness.Time.AfterTimerCallback = null;
            if (Interlocked.Exchange(ref released, 1) == 0)
            {
                gate.Release();
            }
        }
    }

    private static T GetPrivateField<T>(MonitoringMediaCoordinator coordinator, string fieldName)
    {
        var field = typeof(MonitoringMediaCoordinator).GetField(
            fieldName,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено приватное поле: {fieldName}");
        return (T)field.GetValue(coordinator)!;
    }

    private static void UpdateMax(ref int target, int value)
    {
        while (true)
        {
            var current = Volatile.Read(ref target);
            if (value <= current)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref target, value, current) == current)
            {
                return;
            }
        }
    }

    private static async Task AdvanceUntilCompletedAsync(
        ManualTimeProvider time,
        Task task,
        string description)
    {
        var startedAt = TimeProvider.System.GetTimestamp();
        while (!task.IsCompleted)
        {
            if (TimeProvider.System.GetElapsedTime(startedAt) > TimeSpan.FromSeconds(10))
            {
                Assert.Fail("Не дождались завершения: " + description);
            }

            time.Advance(TimeSpan.FromMilliseconds(250));
            await FixHarnessHelpers.PumpAsync();
        }

        await task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
