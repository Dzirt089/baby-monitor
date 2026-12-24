using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// RED-тесты Child-видимых полей снимка (индикация на Child): статус ИИ плача, принятые
/// настройки и состояние гейта передачи. Поля допустимы только для роли Child.
/// </summary>
public sealed class ChildSnapshotFieldsTests
{
    [Fact]
    public void Child_снимок_по_умолчанию_не_содержит_статуса_и_настроек_а_гейт_закрыт()
    {
        var snapshot = new MediaSessionSnapshot(DeviceRole.Child, MediaSessionState.MediaFlowing);

        Assert.Null(snapshot.ChildCryStatus);
        Assert.Null(snapshot.ChildAppliedSettings);
        Assert.False(snapshot.ChildTransmitGateOpen);
    }

    [Fact]
    public void Child_снимок_сохраняет_ChildCryStatus_ChildAppliedSettings_ChildTransmitGateOpen()
    {
        var settings = new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.VeryHigh, false, true);

        var snapshot = new MediaSessionSnapshot(
            DeviceRole.Child,
            MediaSessionState.MediaFlowing,
            childCryStatus: CryAiDiagnosticsState.Active,
            childAppliedSettings: settings,
            childTransmitGateOpen: true);

        Assert.Equal(CryAiDiagnosticsState.Active, snapshot.ChildCryStatus);
        Assert.Same(settings, snapshot.ChildAppliedSettings);
        Assert.True(snapshot.ChildTransmitGateOpen);
    }

    [Theory]
    [InlineData(CryAiDiagnosticsState.Active)]
    [InlineData(CryAiDiagnosticsState.WarmingUp)]
    [InlineData(CryAiDiagnosticsState.Unavailable)]
    [InlineData(CryAiDiagnosticsState.Off)]
    public void Child_снимок_принимает_все_статусы_ChildCryStatus(CryAiDiagnosticsState status)
    {
        var snapshot = new MediaSessionSnapshot(
            DeviceRole.Child,
            MediaSessionState.Advertising,
            childCryStatus: status);

        Assert.Equal(status, snapshot.ChildCryStatus);
    }

    [Fact]
    public void Parent_снимок_запрещает_ChildCryStatus()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new MediaSessionSnapshot(
                DeviceRole.Parent,
                MediaSessionState.MediaFlowing,
                childCryStatus: CryAiDiagnosticsState.Active));

        Assert.Equal("childCryStatus", exception.ParamName);
    }

    [Fact]
    public void Parent_снимок_запрещает_ChildAppliedSettings()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new MediaSessionSnapshot(
                DeviceRole.Parent,
                MediaSessionState.MediaFlowing,
                childAppliedSettings: AudioDetectionSettingsSnapshot.Default));

        Assert.Equal("childAppliedSettings", exception.ParamName);
    }

    [Fact]
    public void Parent_снимок_запрещает_ChildTransmitGateOpen_true()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new MediaSessionSnapshot(
                DeviceRole.Parent,
                MediaSessionState.MediaFlowing,
                childTransmitGateOpen: true));

        Assert.Equal("childTransmitGateOpen", exception.ParamName);
    }

    [Fact]
    public async Task Child_координатор_публикует_принятые_настройки_статус_ИИ_и_закрытый_гейт()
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
        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.VeryHigh,
            autoCalibrate: false,
            cryAiEnabled: true);

        transport.RaiseSettingsReceived(settings);
        // Настройки применяются в начале следующей итерации media-цикла: подаём кадр,
        // чтобы цикл активного захвата разблокировался и применил снимок.
        capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(100));
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => Equals(coordinator.Snapshot!.ChildAppliedSettings, settings),
            "ChildAppliedSettings содержит принятый снимок настроек");

        var snapshot = coordinator.Snapshot!;
        Assert.Equal(CryAiDiagnosticsState.WarmingUp, snapshot.ChildCryStatus);
        Assert.False(snapshot.ChildTransmitGateOpen);
    }
}
