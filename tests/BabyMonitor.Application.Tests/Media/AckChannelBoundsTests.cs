using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M15: ack-каналы control-сообщений bounded: флуд peer-а не накапливается без ограничения,
/// старые ack-и (идемпотентные) отбрасываются.
/// </summary>
public sealed class AckChannelBoundsTests
{
    [Fact]
    public async Task Parent_флуд_CryState_не_копится_в_unbounded_ack_канале()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        transport.SendCryStateAckHandler = (_, _) =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return Task.CompletedTask;
        };
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, transport);

        const int flood = 1500;
        for (var index = 0; index < flood; index++)
        {
            transport.RaiseCryStateReceived(new CrySignal(Active: true, Confirmed: (index & 1) == 0));
        }

        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)), "pump подтверждений не начал отправку");
        release.Set();
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.SendCryStateAckCalls >= 2,
            "pump подтверждений обработал очередь");
        await FixHarnessHelpers.PumpAsync();

        Assert.True(
            transport.SendCryStateAckCalls < 500,
            "Bounded ack-канал не ограничил очередь подтверждений: " + transport.SendCryStateAckCalls
            + " из " + flood);
        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }
}
