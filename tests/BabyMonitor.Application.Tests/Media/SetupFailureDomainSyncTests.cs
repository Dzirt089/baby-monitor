using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M03: SetupFailure после PublishConnecting, но до PublishConnected, не оставляет доменную
/// сессию в Connecting: снимок и доменное состояние синхронизируются в Reconnecting.
/// </summary>
public sealed class SetupFailureDomainSyncTests
{
    [Fact]
    public async Task Parent_SetupFailure_после_PublishConnecting_синхронизирует_доменную_сессию_в_Reconnecting()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        var connectCalls = 0;
        harness.Transport.ConnectHandler = _ =>
        {
            if (Interlocked.Increment(ref connectCalls) == 1)
            {
                return Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
            }

            return Task.FromResult(Result<IRealtimeTransportSession>.Failure(
                new Error(RealtimeTransportErrorCodes.UnsupportedVersion, "Peer отклонён.")));
        };
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            policy: FixHarness.CreatePolicy(maxAttempts: 5),
            reconnectAttemptTimeout: TimeSpan.FromSeconds(1));
        var events = new ConcurrentQueue<MediaSessionState>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot.State);
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, transport);

        // Установленная сессия теряет transport; следующий reconnect-attempt находит peer,
        // проходит PublishParentConnecting, но connect отклонён до PublishConnected → SetupFailure.
        harness.Discovery.AutoPeer = FixHarnessHelpers.CreatePeer();
        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await FixHarnessHelpers.WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        var startedAt = TimeProvider.System.GetTimestamp();
        while (TimeProvider.System.GetElapsedTime(startedAt) < TimeSpan.FromSeconds(10))
        {
            var states = events.ToArray();
            var firstReconnecting = Array.IndexOf(states, MediaSessionState.Reconnecting);
            var connectingAfter = firstReconnecting < 0
                ? -1
                : Array.IndexOf(states, MediaSessionState.Connecting, firstReconnecting + 1);
            var reconnectingAfter = connectingAfter < 0
                ? -1
                : Array.IndexOf(states, MediaSessionState.Reconnecting, connectingAfter + 1);
            if (reconnectingAfter >= 0)
            {
                break;
            }

            harness.Time.Advance(TimeSpan.FromMilliseconds(250));
            await FixHarnessHelpers.PumpAsync();
        }

        var ordered = events.ToArray();
        var firstRecon = Array.IndexOf(ordered, MediaSessionState.Reconnecting);
        var connectingIdx = firstRecon < 0 ? -1 : Array.IndexOf(ordered, MediaSessionState.Connecting, firstRecon + 1);
        var reconnectingIdx = connectingIdx < 0 ? -1 : Array.IndexOf(ordered, MediaSessionState.Reconnecting, connectingIdx + 1);
        Assert.True(
            reconnectingIdx > connectingIdx && connectingIdx > firstRecon,
            "Ожидалась последовательность Reconnecting→Connecting→Reconnecting после SetupFailure: "
            + string.Join(",", ordered));

        Assert.Equal(MediaSessionState.Reconnecting, coordinator.Snapshot!.State);
        var session = GetPrivateField<MonitoringSession>(coordinator, "_session");
        Assert.Equal(MonitoringState.Reconnecting, session.State);

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    private static T GetPrivateField<T>(MonitoringMediaCoordinator coordinator, string fieldName)
    {
        var field = typeof(MonitoringMediaCoordinator).GetField(
            fieldName,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено приватное поле: {fieldName}");
        return (T)field.GetValue(coordinator)!;
    }
}
