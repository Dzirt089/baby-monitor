using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// RED-тесты Parent: «гейт передачи по плачу закрыт» не равно «media flow потерян». Пока
/// Child-ИИ активен, CryConfirmed=false и CryState свежий, отсутствие медиапакетов не тревожит
/// и не переводит сессию в Degraded/Reconnecting; при пропаже CryState работает обычная логика
/// потери медиа.
/// </summary>
public sealed class ParentCryGateMediaTests
{
    [Fact]
    public async Task Parent_при_свежем_CryState_и_закрытом_гейте_не_считает_медиа_потерянным()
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
    public async Task Parent_при_пропаже_CryState_срабатывает_обычная_логика_потери_медиа()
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

        // Сначала CryState свежий — сессия не деградирует.
        for (var step = 0; step < 4; step++)
        {
            transport.RaiseHeartbeat();
            transport.RaiseCryStateReceived(new CrySignal(true, false));
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        Assert.NotEqual(MediaSessionState.Reconnecting, coordinator.Snapshot!.State);

        // CryState пропал (heartbeat продолжает приходить): отсутствие медиапакетов обязано
        // перевести сессию в Degraded/Reconnecting по обычной логике потери media flow.
        var degradedOrReconnecting = false;
        for (var step = 0; step < 24 && !degradedOrReconnecting; step++)
        {
            transport.RaiseHeartbeat();
            harness.Time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5);
            degradedOrReconnecting = coordinator.Snapshot!.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting;
        }

        Assert.True(
            degradedOrReconnecting,
            $"Ожидалась деградация по потере медиа при устаревшем CryState, состояние: {coordinator.Snapshot!.State}");
    }
}
