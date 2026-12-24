using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M01: при включённом ИИ и закрытом гейте передачи Child отсутствие отправленных кадров —
/// ожидаемая пауза, а не потеря media flow. Watchdog не должен уводить попытку в reconnect,
/// пока кадры захвата продолжают обрабатываться; при остановке захвата watchdog срабатывает.
/// </summary>
public sealed class MediaGatePauseWatchdogTests
{
    [Fact]
    public async Task Child_при_закрытом_гейте_ИИ_и_живом_capture_не_уходит_в_reconnect()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.1f);
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
        transport.RaiseSettingsReceived(new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.Normal,
            autoCalibrate: false,
            cryAiEnabled: true));
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettingsAcks().Count >= 1,
            "Child подтвердил Settings");

        await FillCryWindowAndWaitGateClosedAsync(harness, transport, capture);

        // Гейт закрыт: кадры не отправляются. Продолжаем подавать PCM и двигать время больше
        // MediaTimeout (2 с): ожидаемая пауза не должна приводить к Degraded/Reconnecting.
        for (var step = 0; step < 14; step++)
        {
            transport.RaiseHeartbeat();
            var readsBefore = capture.ReadCalls;
            for (var index = 0; index < 5; index++)
            {
                capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
            }

            await FixHarnessHelpers.WaitUntilOrAssertAsync(
                () => capture.ReadCalls >= readsBefore + 5,
                "кадры закрытого гейта обработаны");
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await FixHarnessHelpers.PumpAsync();
        }

        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        Assert.Equal(1, harness.Listener.StartCalls);
    }

    [Fact]
    public async Task Child_при_закрытом_гейте_ИИ_и_остановке_capture_watchdog_срабатывает()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.1f);
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
        transport.RaiseSettingsReceived(new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.Normal,
            autoCalibrate: false,
            cryAiEnabled: true));
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettingsAcks().Count >= 1,
            "Child подтвердил Settings");

        await FillCryWindowAndWaitGateClosedAsync(harness, transport, capture);

        // Захват больше не даёт кадры: пауза перестаёт быть ожидаемой, watchdog обязан сработать.
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => coordinator.Snapshot!.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed,
            "Watchdog не сработал при остановке capture на закрытом гейте",
            () => transport.RaiseHeartbeat(),
            step: TimeSpan.FromMilliseconds(500));

        Assert.Contains(
            coordinator.Snapshot!.State,
            new[] { MediaSessionState.Degraded, MediaSessionState.Reconnecting, MediaSessionState.Failed });
    }

    private static async Task FillCryWindowAndWaitGateClosedAsync(
        FixHarness harness,
        FakeRealtimeTransportSession transport,
        FakeAudioCaptureSession capture)
    {
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => transport.GetSentCryStates().Any(signal => signal.Active && !signal.Confirmed),
            "Child не перешёл в активный ИИ-гейт (CryState active=true confirmed=false).",
            async remaining =>
            {
                transport.RaiseHeartbeat();
                var readsBeforeRound = capture.ReadCalls;
                for (var index = 0; index < 10; index++)
                {
                    capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
                }

                await FixHarnessHelpers.WaitUntilOrAssertAsync(
                    () => capture.ReadCalls >= readsBeforeRound + 10,
                    "кадры заполнения окна обработаны",
                    timeout: remaining);
            });
    }
}
