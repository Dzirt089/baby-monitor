using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// RED-тесты исправления доставки настроек Parent → Child: периодический повтор Settings по
/// таймеру TimeProvider без потока аудиокадров, ранний Settings у Child до старта media-цикла
/// и ошибка отправки SettingsAck, не завершающая сессию.
/// </summary>
public sealed class ParentSettingsDeliveryFixTests
{
    [Fact]
    public async Task Parent_повторяет_Settings_по_таймеру_без_аудиокадров_и_перестаёт_после_SettingsAck()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await FixHarnessHelpers.StartParentConnectedAsync(
            harness,
            coordinator,
            transport,
            pushFirstFrame: false);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettings().Count >= 1,
            "Parent отправил исходный Settings после подключения");
        var sentOnConnect = transport.GetSentSettings().Count;

        // Ни одного аудиокадра не подаём: повтор Settings обязан идти по таймеру TimeProvider.
        await FixHarnessHelpers.AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(1200));
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettings().Count > sentOnConnect,
            "Settings повторно отправлен по таймеру без аудиокадров");

        var repeated = transport.GetSentSettings()[^1];
        transport.RaiseSettingsAckReceived(repeated);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => Equals(coordinator.Snapshot!.PeerConfirmedSettings, repeated),
            "SettingsAck применён Parent-ом");
        var countAfterAck = transport.GetSentSettings().Count;

        // Держим heartbeat/media живыми и ждём ещё два интервала: после ack повторов быть не должно.
        for (var step = 0; step < 24; step++)
        {
            transport.RaiseHeartbeat();
            transport.PushEncodedFrame(new byte[] { 2 });
            harness.Time.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Delay(5);
        }

        Assert.Equal(countAfterAck, transport.GetSentSettings().Count);
    }

    [Fact]
    public async Task Child_ранний_Settings_до_старта_media_цикла_применяется_и_подтверждается()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var earlySettings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.VeryHigh,
            autoCalibrate: false,
            cryAiEnabled: true);
        // Событие Settings приходит после accept/PublishConnected, но до запуска media-цикла
        // Child (subscription в текущей реализации выполняется уже внутри цикла — событие теряется).
        harness.Capture.OnStarted = () => transport.RaiseSettingsReceived(earlySettings);
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = false });
        var (_, capture) = await FixHarnessHelpers.StartFlowingChildAsync(harness, coordinator);

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettingsAcks().Contains(earlySettings),
            "Ранний Settings, пришедший до старта media-цикла, должен быть принят и подтверждён");

        capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => harness.Codec.GetEncodedPcm().Any(pcm => FixHarnessHelpers.FrameHasAmplitude(pcm, 2000)),
            "Ранний Settings (VeryHigh) применён к PCM до кодирования");
    }

    [Fact]
    public async Task Child_ошибка_отправки_SettingsAck_не_завершает_сессию()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = false });
        var (_, capture) = await FixHarnessHelpers.StartFlowingChildAsync(harness, coordinator);
        transport.SettingsAckException = new InvalidOperationException("Сбой отправки SettingsAck.");
        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.High,
            autoCalibrate: false,
            cryAiEnabled: false);

        transport.RaiseSettingsReceived(settings);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.SendSettingsAckCalls >= 1,
            "Child попытался отправить SettingsAck");
        await Task.Delay(50);

        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        Assert.NotEqual(MediaSessionState.Reconnecting, coordinator.Snapshot.State);
        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot.State);

        var sentBefore = coordinator.Snapshot.Telemetry?.SentFrames ?? 0;
        for (var index = 0; index < 5; index++)
        {
            capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(500));
        }

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => (coordinator.Snapshot!.Telemetry?.SentFrames ?? 0) >= sentBefore + 5,
            "После ошибки SettingsAck сессия продолжает отправлять кадры");
        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot.State);
    }

    [Fact]
    public async Task Parent_остановка_во_время_цикла_Settings_завершается_без_ошибки()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await FixHarnessHelpers.StartParentConnectedAsync(
            harness,
            coordinator,
            transport,
            pushFirstFrame: true);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettings().Count >= 1,
            "исходный Settings отправлен");
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => coordinator.Snapshot!.State == MediaSessionState.MediaFlowing,
            "Parent вышел в MediaFlowing");

        // Останавливаем сессию, пока цикл повтора Settings ждёт таймер: токен попытки не
        // должен оказаться уже освобождённым (ObjectDisposedException) при возобновлении цикла.
        var stopTask = coordinator.StopAsync(CancellationToken.None);
        harness.Time.Advance(TimeSpan.FromSeconds(1));
        var stop = await stopTask.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(stop.IsSuccess);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }
}
