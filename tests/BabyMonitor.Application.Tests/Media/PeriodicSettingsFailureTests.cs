using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M08: устойчивый отказ периодической отправки Settings Parent не должен молча теряться:
/// ошибка наблюдается как типизированный отказ попытки (Degraded/Reconnecting), а не
/// бесконечный молчаливый ретрай.
/// </summary>
public sealed class PeriodicSettingsFailureTests
{
    [Fact]
    public async Task Parent_устойчивый_отказ_периодического_SendSettings_наблюдается()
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
        transport.SendSettingsHandler = (_, _) =>
            Task.FromException(new InvalidOperationException("Сбой отправки Settings."));

        // Продвигаем fake-время шагами и ждём событие отказа с реальным таймаутом: фиксированное
        // число шагов/PumpAsync не гарантирует выполнение продолжений таймеров под нагрузкой.
        // Шаг синхронизирован с обработкой кадра Parent, чтобы watchdog не сработал раньше
        // периодической отправки Settings из-за опережения fake-времени.
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => events.Any(snapshot => snapshot.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed),
            "Устойчивый отказ периодической отправки Settings наблюдается",
            async remaining =>
            {
                transport.RaiseHeartbeat();
                var writesBefore = playback.WriteCalls;
                transport.PushEncodedFrame(new byte[] { 1 });
                await FixHarnessHelpers.WaitUntilOrAssertAsync(
                    () => playback.WriteCalls > writesBefore
                        || coordinator.Snapshot!.State is MediaSessionState.Degraded
                            or MediaSessionState.Reconnecting
                            or MediaSessionState.Failed,
                    "кадр Parent обработан",
                    timeout: remaining);
            });

        Assert.Contains(
            events,
            snapshot => snapshot.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed);
        Assert.True(transport.SendSettingsCalls >= 2, "Периодическая отправка Settings была вызвана");

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }
}
