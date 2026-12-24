using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Фоновая устойчивость (v0.7.11): «гейт передачи по плачу закрыт» не равно «media flow потерян».
/// Пока Child-ИИ активен (CryState Active=true, Confirmed=false), отсутствие медиапакетов не
/// тревожит и не переводит сессию в Degraded/Reconnecting, даже если CryState перестал приходить:
/// живучесть Child проверяется heartbeat-каналом. Настоящая потеря control-канала по-прежнему
/// обнаруживается по heartbeat-таймауту.
/// </summary>
public sealed class ParentCryGateMediaTests
{
    [Fact]
    public async Task Parent_при_закрытом_гейте_не_считает_медиа_потерянным()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, transport, pushFirstFrame: true);
        transport.RaiseCryStateReceived(new CrySignal(true, false));

        // 5 секунд виртуального времени: аудиокадров нет, но Child-ИИ активен, плач не
        // подтверждён, а CryState обновляется каждые 0.5 с.
        for (var step = 0; step < 10; step++)
        {
            transport.RaiseHeartbeat();
            transport.RaiseCryStateReceived(new CrySignal(true, false));
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        var snapshot = coordinator.Snapshot!;
        Assert.False(snapshot.ParentAlarmActive);
        Assert.False(snapshot.AttentionActive);
        Assert.NotEqual(MediaSessionState.Degraded, snapshot.State);
        Assert.NotEqual(MediaSessionState.Reconnecting, snapshot.State);
        Assert.NotEqual(MediaSessionState.Failed, snapshot.State);
    }

    [Fact]
    public async Task Parent_при_пропаже_CryState_но_живом_heartbeat_не_рвётся_по_медиа_а_по_heartbeat_таймауту_рвётся()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            heartbeatTimeout: TimeSpan.FromSeconds(15),
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, transport, pushFirstFrame: true);
        transport.RaiseCryStateReceived(new CrySignal(true, false));

        // CryState перестал обновляться, но heartbeat идёт: закрытый гейт — ожидаемая пауза.
        // Больше 10 с отсутствия кадров и свежего CryState не должны ронять сессию по media.
        for (var step = 0; step < 24; step++)
        {
            transport.RaiseHeartbeat();
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await FixHarnessHelpers.PumpAsync();
        }

        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        Assert.DoesNotContain(
            events,
            snapshot => snapshot.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed);

        // Heartbeat прекратился: настоящая потеря control-канала обнаруживается по таймауту 15 с.
        transport.RaiseHeartbeat();
        var heartbeatStoppedAt = harness.Time.GetUtcNow();
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => coordinator.Snapshot!.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed,
            "Сессия не обнаружила потерю heartbeat после таймаута 15 с");

        var elapsed = harness.Time.GetUtcNow() - heartbeatStoppedAt;
        Assert.True(
            elapsed >= TimeSpan.FromSeconds(15),
            $"Потеря heartbeat обнаружена раньше порога 15 с: {elapsed}.");
        Assert.Contains(
            coordinator.Snapshot!.State,
            new[] { MediaSessionState.Degraded, MediaSessionState.Reconnecting, MediaSessionState.Failed });
    }
}
