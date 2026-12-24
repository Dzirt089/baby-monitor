using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Инварианты <see cref="MediaSessionSnapshot"/> для новых Parent-only полей доставки настроек и
/// состояния ИИ плача Child: значения по умолчанию, сохранение значений и запрет для роли Child.
/// </summary>
public sealed class MediaSessionSnapshotTests
{
    [Fact]
    public void Parent_снимок_по_умолчанию_оставляет_новые_поля_выключенными()
    {
        var snapshot = new MediaSessionSnapshot(DeviceRole.Parent, MediaSessionState.MediaFlowing);

        Assert.False(snapshot.AttentionActive);
        Assert.Null(snapshot.PeerConfirmedSettings);
        Assert.False(snapshot.ChildCryActive);
        Assert.False(snapshot.ChildCryConfirmed);
        Assert.False(snapshot.ChildCryStateReceived);
    }

    [Fact]
    public void Child_снимок_по_умолчанию_допускает_новые_поля_в_значениях_по_умолчанию()
    {
        var snapshot = new MediaSessionSnapshot(DeviceRole.Child, MediaSessionState.MediaFlowing);

        Assert.False(snapshot.AttentionActive);
        Assert.Null(snapshot.PeerConfirmedSettings);
        Assert.False(snapshot.ChildCryActive);
        Assert.False(snapshot.ChildCryConfirmed);
    }

    [Fact]
    public void Parent_снимок_сохраняет_AttentionActive_настройки_Child_и_состояние_плача_Child()
    {
        var settings = new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.VeryHigh, false, true);

        var snapshot = new MediaSessionSnapshot(
            DeviceRole.Parent,
            MediaSessionState.MediaFlowing,
            attentionActive: true,
            peerConfirmedSettings: settings,
            childCryActive: true,
            childCryConfirmed: true,
            childCryStateReceived: true);

        Assert.True(snapshot.AttentionActive);
        Assert.Same(settings, snapshot.PeerConfirmedSettings);
        Assert.True(snapshot.ChildCryActive);
        Assert.True(snapshot.ChildCryConfirmed);
        Assert.True(snapshot.ChildCryStateReceived);
    }

    [Fact]
    public void Child_снимок_запрещает_ChildCryStateReceived_true()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new MediaSessionSnapshot(
                DeviceRole.Child,
                MediaSessionState.MediaFlowing,
                childCryStateReceived: true));

        Assert.Equal("childCryStateReceived", exception.ParamName);
    }

    [Fact]
    public void Child_снимок_запрещает_AttentionActive_true()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new MediaSessionSnapshot(
                DeviceRole.Child,
                MediaSessionState.MediaFlowing,
                attentionActive: true));

        Assert.Equal("attentionActive", exception.ParamName);
    }

    [Fact]
    public void Child_снимок_запрещает_PeerConfirmedSettings()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new MediaSessionSnapshot(
                DeviceRole.Child,
                MediaSessionState.MediaFlowing,
                peerConfirmedSettings: AudioDetectionSettingsSnapshot.Default));

        Assert.Equal("peerConfirmedSettings", exception.ParamName);
    }

    [Fact]
    public void Child_снимок_запрещает_ChildCryActive_true()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new MediaSessionSnapshot(
                DeviceRole.Child,
                MediaSessionState.MediaFlowing,
                childCryActive: true));

        Assert.Equal("childCryActive", exception.ParamName);
    }

    [Fact]
    public void Child_снимок_запрещает_ChildCryConfirmed_true()
    {
        var exception = Assert.Throws<ArgumentException>(
            () => new MediaSessionSnapshot(
                DeviceRole.Child,
                MediaSessionState.MediaFlowing,
                childCryConfirmed: true));

        Assert.Equal("childCryConfirmed", exception.ParamName);
    }
}
