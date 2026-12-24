using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// RED-тест применения обновлённых Settings Child-ом в ветке паузы/тишины (когда захват
/// микрофона недоступен, а media-цикл шлёт кадры тишины): настройки должны применяться на
/// каждой итерации цикла, а не только в ветке активного захвата/декодирования.
/// </summary>
public sealed class ChildSettingsPauseBranchTests
{
    [Fact]
    public async Task Child_в_ветке_паузы_без_capture_применяет_обновлённые_Settings()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        // Микрофон занят звонком: recoverable-отказ, media-цикл уходит в ветку тишины/паузы.
        harness.Capture.StartError = new Error(
            AudioErrorCodes.CaptureUnavailable,
            "Микрофон занят другим приложением.");
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = false });
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);
        await harness.Listener.WaitForAcceptAsync(1);
        // Ветка паузы публикует Degraded сразу после первого кадра тишины, поэтому ждём
        // фактический признак ветки, а не промежуточный Connected (гонка ожидания состояния).
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.SendAudioCalls >= 1,
            "media-цикл в ветке тишины/паузы отправляет кадры тишины");

        var updated = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.VeryHigh,
            autoCalibrate: false,
            cryAiEnabled: true);
        transport.RaiseSettingsReceived(updated);
        // Ветка паузы спит на Task.Delay(20 мс, TimeProvider): двигаем фейковое время,
        // чтобы цикл выполнил следующую итерацию и применил новые настройки.
        await FixHarnessHelpers.AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(100));

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => Equals(coordinator.Snapshot!.ChildAppliedSettings, updated),
            "Child применяет Settings в ветке паузы/тишины без активного capture");
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettingsAcks().Contains(updated),
            "Child подтверждает Settings в ветке паузы/тишины без активного capture");
        Assert.Contains(updated, transport.GetSentSettingsAcks());
    }
}
