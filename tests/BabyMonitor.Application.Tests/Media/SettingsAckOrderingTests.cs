using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M16: Child отправляет SettingsAck только после фактического применения Settings
/// (ApplyChildRuntimeSettingsIfChanged/публикации applied-снимка), а не из transport-обработчика.
/// </summary>
public sealed class SettingsAckOrderingTests
{
    [Fact]
    public async Task Child_SettingsAck_отправляется_после_применения_Settings()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = false });
        await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.VeryHigh,
            autoCalibrate: false,
            cryAiEnabled: false);
        var appliedAtAck = new TaskCompletionSource<AudioDetectionSettingsSnapshot?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        transport.SendSettingsAckHandler = (_, _) =>
        {
            appliedAtAck.TrySetResult(coordinator.Snapshot?.ChildAppliedSettings);
            return Task.CompletedTask;
        };

        transport.RaiseSettingsReceived(settings);
        var observedApplied = await appliedAtAck.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(settings, observedApplied);
        Assert.Equal(settings, coordinator.Snapshot!.ChildAppliedSettings);
    }
}
