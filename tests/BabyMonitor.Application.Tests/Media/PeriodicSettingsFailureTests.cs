using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Фоновая устойчивость (v0.7.11): устойчивый отказ периодической отправки Settings Parent
/// (исключение адаптера) не завершает попытку. Сессия остаётся MediaFlowing при живом
/// heartbeat/media, отправка продолжает повторяться, а после восстановления адаптера Settings
/// доставляются.
/// </summary>
public sealed class PeriodicSettingsFailureTests
{
    [Fact]
    public async Task Parent_устойчивый_отказ_периодического_SendSettings_не_рвёт_сессию_и_повторяется_до_восстановления()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, transport);
        var playback = harness.Playback.LastSession!;
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettings().Count >= 1,
            "исходный Settings отправлен");
        var initialSettings = transport.GetSentSettings()[0];
        transport.SendSettingsHandler = (_, _) =>
            Task.FromException(new InvalidOperationException("Сбой отправки Settings."));

        // Устойчивый сбой периодической отправки Settings не должен переводить сессию в
        // Degraded/Reconnecting/Failed: heartbeat и входящие кадры продолжаются.
        await FixHarnessHelpers.AdvanceWithLiveParentMediaAsync(
            harness,
            coordinator,
            transport,
            playback,
            TimeSpan.FromSeconds(4));

        Assert.DoesNotContain(
            events,
            snapshot => snapshot.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed);
        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        Assert.True(transport.SendSettingsCalls >= 3, "Периодическая отправка Settings продолжает повторяться");

        // Адаптер выздоровел: следующая попытка доставляет Settings.
        transport.SendSettingsHandler = null;
        var deliveredBefore = transport.GetSentSettings().Count;
        await FixHarnessHelpers.AdvanceWithLiveParentMediaUntilOrAssertAsync(
            harness,
            coordinator,
            transport,
            playback,
            () => transport.GetSentSettings().Count > deliveredBefore,
            "Settings доставлены после восстановления адаптера");

        Assert.Equal(initialSettings, transport.GetSentSettings()[^1]);
        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }
}
