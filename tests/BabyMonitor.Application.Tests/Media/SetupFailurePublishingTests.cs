using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M03: SetupFailure (например, отказ playback/capture при старте) после PublishConnected в
/// установленной сессии обязан публиковать Degraded и Reconnecting до backoff/повтора и
/// синхронизировать доменное состояние сеанса.
/// </summary>
public sealed class SetupFailurePublishingTests
{
    [Fact]
    public async Task Parent_SetupFailure_после_PublishConnected_в_установленной_сессии_публикует_Degraded_и_Reconnecting()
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
        await using var coordinator = harness.Create(DeviceRole.Parent);
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, firstTransport);
        harness.Discovery.AutoPeer = FixHarnessHelpers.CreatePeer();

        // Следующая (reconnect) попытка подключится и упадёт на старте playback не-recoverable
        // ошибкой (BufferUnavailable), то есть SetupFailure уже после PublishConnected.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            harness.Playback.StartErrorSequence.Enqueue(new Error(
                AudioErrorCodes.BufferUnavailable,
                "Аудиобуфер недоступен."));
        }

        firstTransport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await FixHarnessHelpers.WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        // Ждём ровно первую reconnect-попытку, которая дойдёт до PublishConnected и упадёт на
        // playback; дальше виртуальное время не двигаем, чтобы не запустить следующую попытку.
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => HasDegradedAndReconnectingAfterLastConnected(events.ToArray()),
            "Reconnect-попытка не дошла до SetupFailure после PublishConnected");
        await FixHarnessHelpers.PumpAsync();

        var observed = events.ToArray();
        var lastConnectedIndex = Array.FindLastIndex(
            observed,
            snapshot => snapshot.State == MediaSessionState.Connected);
        Assert.True(lastConnectedIndex >= 0, "Reconnect-попытка обязана опубликовать Connected.");
        var afterConnected = observed[(lastConnectedIndex + 1)..];
        var degradedIndex = Array.FindIndex(
            afterConnected,
            snapshot => snapshot.State == MediaSessionState.Degraded);
        Assert.True(
            degradedIndex >= 0,
            "После SetupFailure установленной сессии ожидалось событие Degraded, факт: "
            + string.Join(",", afterConnected.Select(snapshot => snapshot.State)));
        var reconnectingIndex = Array.FindIndex(
            afterConnected,
            degradedIndex + 1,
            snapshot => snapshot.State == MediaSessionState.Reconnecting);
        Assert.True(
            reconnectingIndex > degradedIndex,
            "После Degraded ожидалось событие Reconnecting, факт: "
            + string.Join(",", afterConnected.Select(snapshot => snapshot.State)));

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    private static bool HasDegradedAndReconnectingAfterLastConnected(MediaSessionSnapshot[] observed)
    {
        var lastConnectedIndex = Array.FindLastIndex(
            observed,
            snapshot => snapshot.State == MediaSessionState.Connected);
        if (lastConnectedIndex < 0)
        {
            return false;
        }

        var degradedIndex = Array.FindIndex(
            observed,
            lastConnectedIndex + 1,
            snapshot => snapshot.State == MediaSessionState.Degraded);
        return degradedIndex >= 0
            && Array.FindIndex(
                observed,
                degradedIndex + 1,
                snapshot => snapshot.State == MediaSessionState.Reconnecting) >= 0;
    }
}
