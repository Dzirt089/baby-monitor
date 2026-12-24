using System.Collections.Concurrent;
using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M01 и фоновая устойчивость (v0.7.11): при включённом ИИ и закрытом гейте передачи Child
/// отсутствие отправленных кадров — ожидаемая пауза, а не потеря media flow. Watchdog не должен
/// уводить попытку в reconnect, пока кадры захвата продолжают обрабатываться; фоновая заминка
/// capture ≤10 с на закрытом гейте тоже не рвёт сессию, а остановка захвата приводит к
/// срабатыванию watchdog после окна ChildGatePauseFreshTimeout = 15 с.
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
    public async Task Child_при_закрытом_гейте_ИИ_и_остановке_capture_watchdog_срабатывает_после_окна_15_с()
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
        var captureStoppedAt = await PinGatePauseAndStopCaptureAsync(harness, capture);

        // Захват больше не даёт кадры. Через 10 с фоновая заминка ещё не рвёт сессию:
        // новое окно ожидаемой паузы на закрытом гейте — 15 с.
        await AdvanceCaptureStallAsync(harness, transport, TimeSpan.FromSeconds(10));
        Assert.Equal(TimeSpan.FromSeconds(10), harness.Time.GetUtcNow() - captureStoppedAt);
        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);

        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => coordinator.Snapshot!.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed,
            "Watchdog не сработал после окна 15 с остановки capture на закрытом гейте",
            () => transport.RaiseHeartbeat(),
            step: TimeSpan.FromMilliseconds(500));

        var elapsed = harness.Time.GetUtcNow() - captureStoppedAt;
        Assert.True(
            elapsed >= TimeSpan.FromSeconds(15),
            $"Watchdog сработал раньше нового окна 15 с: {elapsed}.");
        Assert.Contains(
            coordinator.Snapshot!.State,
            new[] { MediaSessionState.Degraded, MediaSessionState.Reconnecting, MediaSessionState.Failed });
    }

    [Fact]
    public async Task Child_фоновая_заминка_capture_10_с_на_закрытом_гейте_не_рвёт_сессию()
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
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
        transport.RaiseSettingsReceived(new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.Normal,
            autoCalibrate: false,
            cryAiEnabled: true));
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettingsAcks().Count >= 1,
            "Child подтвердил Settings");

        await FillCryWindowAndWaitGateClosedAsync(harness, transport, capture);
        await PinGatePauseAndStopCaptureAsync(harness, capture);

        await AdvanceCaptureStallAsync(harness, transport, TimeSpan.FromSeconds(10));

        Assert.DoesNotContain(
            events,
            snapshot => snapshot.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed);
        Assert.Contains(
            coordinator.Snapshot!.State,
            new[] { MediaSessionState.MediaFlowing, MediaSessionState.Connected });
        Assert.Equal(1, harness.Listener.StartCalls);
    }

    private static async Task<DateTimeOffset> PinGatePauseAndStopCaptureAsync(
        FixHarness harness,
        FakeAudioCaptureSession capture)
    {
        // Последний кадр на закрытом гейте фиксирует момент начала ожидаемой паузы; дальше
        // capture не даёт кадров (фоновая заминка/остановка).
        var readsBefore = capture.ReadCalls;
        capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => capture.ReadCalls >= readsBefore + 1,
            "кадр закрытого гейта обработан");
        await FixHarnessHelpers.PumpAsync();
        return harness.Time.GetUtcNow();
    }

    private static async Task AdvanceCaptureStallAsync(
        FixHarness harness,
        FakeRealtimeTransportSession transport,
        TimeSpan duration)
    {
        var elapsed = TimeSpan.Zero;
        var step = TimeSpan.FromMilliseconds(500);
        while (elapsed < duration)
        {
            transport.RaiseHeartbeat();
            harness.Time.Advance(step);
            elapsed += step;
            await FixHarnessHelpers.PumpAsync();
        }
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
