using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Гонка M16: Settings может прийти после ApplyChildRuntimeSettingsIfChanged() в начале
/// итерации, но до регистрации ожидания WaitForChangeAsync(). Child обязан применить его и
/// отправить SettingsAck без нового аудиокадра и без повторного Settings от Parent.
/// </summary>
public sealed class ChildSettingsRaceTests
{
    [Fact]
    public async Task Child_Settings_между_Apply_и_ожиданием_подтверждается_без_новых_кадров()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.VeryHigh,
            autoCalibrate: false,
            cryAiEnabled: false);
        var pendingRead = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var raised = 0;

        // ReadAsync вызывается после Apply в начале итерации и до регистрации ожидания
        // Settings: синхронно поднимаем SettingsReceived именно в этом окне.
        harness.Capture.OnStarted = () =>
        {
            var capture = harness.Capture.LastSession!;
            capture.ReadHandler = (_, cancellationToken) =>
            {
                if (Interlocked.Exchange(ref raised, 1) == 0)
                {
                    transport.RaiseSettingsReceived(settings);
                }

                cancellationToken.Register(
                    static (state, token) => ((TaskCompletionSource<int>)state!).TrySetCanceled(token),
                    pendingRead);
                return new ValueTask<int>(pendingRead.Task);
            };
        };

        await using var coordinator = harness.Create(
            DeviceRole.Child,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = false });
        var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettingsAcks().Contains(settings),
            "Child подтвердил Settings, пришедший между Apply и WaitForChangeAsync");
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => Equals(coordinator.Snapshot!.ChildAppliedSettings, settings),
            "Child применил Settings, пришедший между Apply и WaitForChangeAsync");
        await FixHarnessHelpers.PumpAsync();

        Assert.Single(transport.GetSentSettingsAcks());
        Assert.Equal(1, transport.SendSettingsAckCalls);
        Assert.Equal(0, transport.SendAudioCalls);
        Assert.Equal(1, capture.ReadCalls);
    }
}
