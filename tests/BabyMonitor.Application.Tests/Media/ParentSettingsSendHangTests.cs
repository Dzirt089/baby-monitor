using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M04: зависшая начальная отправка Settings Parent не должна оставлять сеанс навсегда в
/// Connected без наблюдения failure: watchdog стартует до control-await, а отправка ограничена
/// таймаутом.
/// </summary>
public sealed class ParentSettingsSendHangTests
{
    [Fact]
    public async Task Parent_зависшая_начальная_отправка_Settings_не_зависает_в_Connected()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        using var sendStarted = new ManualResetEventSlim(false);
        transport.SendSettingsHandler = (_, _) =>
        {
            sendStarted.Set();
            // Отправка не завершается и не реагирует на токен (зависший адаптер).
            return new TaskCompletionSource().Task;
        };
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(FixHarnessHelpers.CreatePeer());
        await FixHarnessHelpers.WaitForStateAsync(coordinator, MediaSessionState.Connected);
        Assert.True(sendStarted.Wait(TimeSpan.FromSeconds(5)), "Начальная отправка Settings не началась");

        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => coordinator.Snapshot!.State is not (MediaSessionState.Connected or MediaSessionState.Connecting),
            "Зависшая отправка Settings оставила сеанс в Connected");

        var snapshot = coordinator.Snapshot;
        Assert.NotNull(snapshot);
        Assert.Contains(
            snapshot.State,
            new[] { MediaSessionState.Degraded, MediaSessionState.Reconnecting, MediaSessionState.Failed });

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }
}
