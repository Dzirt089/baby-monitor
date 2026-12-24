using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Фоновая устойчивость (v0.7.11): таймаут отправки Settings Parent (зависший адаптер дольше
/// ControlSendTimeout = 2 с) не завершает попытку. Сессия остаётся MediaFlowing при живом
/// heartbeat/media, а после восстановления адаптера Settings доставляются.
/// </summary>
public sealed class BackgroundResilienceTests
{
    [Fact]
    public async Task Parent_таймаут_отправки_Settings_не_рвёт_сессию_и_доставка_восстанавливается()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var observedFailures = new ConcurrentQueue<Exception>();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cleanupFailureObserver: exception => observedFailures.Enqueue(exception));
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, transport);
        var playback = harness.Playback.LastSession!;
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettings().Count >= 1,
            "исходный Settings отправлен");
        var initialSettings = transport.GetSentSettings()[0];

        // Зависший адаптер: Task не завершается и не реагирует на отмену токена.
        transport.SendSettingsHandler = (_, _) => new TaskCompletionSource().Task;
        var hangStartedAt = harness.Time.GetUtcNow();

        await FixHarnessHelpers.AdvanceWithLiveParentMediaAsync(
            harness,
            coordinator,
            transport,
            playback,
            TimeSpan.FromMilliseconds(3500));

        Assert.True(
            harness.Time.GetUtcNow() - hangStartedAt > TimeSpan.FromSeconds(2),
            "Fake-время должно пройти дальше ControlSendTimeout = 2 с.");
        Assert.DoesNotContain(
            events,
            snapshot => snapshot.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed);
        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        Assert.NotEmpty(observedFailures);

        // Периодический цикл продолжает попытки и после таймаута (следующий тик через 1 с).
        await FixHarnessHelpers.AdvanceWithLiveParentMediaUntilOrAssertAsync(
            harness,
            coordinator,
            transport,
            playback,
            () => transport.SendSettingsCalls >= 3,
            "Периодический цикл повторил отправку Settings после таймаута");
        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);

        // Адаптер восстановился: после завершения зависшей попытки по таймауту Settings уходят.
        var deliveredBefore = transport.GetSentSettings().Count;
        transport.SendSettingsHandler = null;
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
