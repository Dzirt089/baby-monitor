using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M12: в ветке паузы/тишины Child (capture == null) обновляются гейт/статус/CryState, а
/// окно детектора наполняется тишиной вместо хранения pre-call аудио.
/// </summary>
public sealed class ChildPauseBranchCryTests
{
    [Fact]
    public async Task Child_ветка_паузы_обновляет_гейт_статус_CryState_и_окно_детектора()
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

        var readsBefore = capture.ReadCalls;
        for (var index = 0; index < 55; index++)
        {
            capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(2000));
        }

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => capture.ReadCalls >= readsBefore + 55,
            "громкие кадры обработаны");
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => classifier.CallCount >= 1,
            "Классификатор Child получил окно PCM",
            async remaining =>
            {
                transport.RaiseHeartbeat();
                var readsBeforeRound = capture.ReadCalls;
                for (var index = 0; index < 5; index++)
                {
                    capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(2000));
                }

                await FixHarnessHelpers.WaitUntilOrAssertAsync(
                    () => capture.ReadCalls >= readsBeforeRound + 5,
                    "громкие кадры обработаны",
                    timeout: remaining);
            });

        Assert.NotEmpty(classifier.CallMaxAbs);
        Assert.True(classifier.CallMaxAbs[^1] > 0.01f, "Классификатор получил громкое pre-call окно");

        // Переводим capture в recoverable-отказ: media-цикл уходит в ветку паузы/тишины, а
        // повторный capture.StartAsync продолжает получать recoverable-неуспех (микрофон занят).
        harness.Capture.StartError = new Error(
            AudioErrorCodes.CaptureUnavailable,
            "Микрофон занят звонком.");
        capture.ReadException = new IOException("Микрофон занят звонком.");
        capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(2000));
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => coordinator.Snapshot!.State == MediaSessionState.Degraded,
            "media-цикл перешёл в ветку паузы/тишины");

        // В ветке паузы окно детектора должно наполняться тишиной, а не держать pre-call аудио.
        await FixHarnessHelpers.AdvancePauseMediaUntilOrAssertAsync(
            harness,
            transport,
            () => classifier.CallMaxAbs.Count >= 2 && classifier.CallMaxAbs[^1] < 0.01f,
            "Окно детектора в ветке паузы должно наполниться тишиной",
            step: TimeSpan.FromMilliseconds(50));

        Assert.NotEmpty(classifier.CallMaxAbs);
        Assert.True(
            classifier.CallMaxAbs[^1] < 0.01f,
            "Окно детектора в ветке паузы должно наполниться тишиной, последний maxAbs="
            + classifier.CallMaxAbs[^1].ToString(System.Globalization.CultureInfo.InvariantCulture));

        // Отключаем ИИ-плач: ветка паузы обязана обновить статус/гейт и отправить CryState.
        transport.RaiseSettingsReceived(new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.Normal,
            autoCalibrate: false,
            cryAiEnabled: false));
        await FixHarnessHelpers.AdvancePauseMediaUntilOrAssertAsync(
            harness,
            transport,
            () => coordinator.Snapshot!.ChildCryStatus == CryAiDiagnosticsState.Off
                && coordinator.Snapshot.ChildTransmitGateOpen,
            "Ветка паузы не применила отключение ИИ-плача",
            step: TimeSpan.FromMilliseconds(50));

        Assert.Equal(CryAiDiagnosticsState.Off, coordinator.Snapshot!.ChildCryStatus);
        Assert.True(coordinator.Snapshot.ChildTransmitGateOpen);

        // CryState уходит через асинхронный pump: дожидаемся отправки вместо немедленной проверки.
        await FixHarnessHelpers.WaitWithHeartbeatAsync(
            transport,
            () => transport.GetSentCryStates().Any(signal => !signal.Active),
            "Ветка паузы не отправила CryState с active=false");
        Assert.Contains(transport.GetSentCryStates(), signal => !signal.Active);
    }
}
