using BabyMonitor.Application.Media;
using BabyMonitor.Infrastructure.Signaling;

namespace BabyMonitor.Infrastructure.Tests.Signaling;

/// <summary>
/// Loopback-тесты TLS signaling протокола v2: новые control-сообщения Settings/SettingsAck и
/// CryState/CryStateAck доставляются по аутентифицированному каналу; payload доступен в
/// <see cref="SignalingMessage.ControlPayload"/> в каноническом бинарном формате.
/// </summary>
public sealed class TlsSignalingSettingsLoopbackTests
{
    [Fact]
    public async Task Loopback_обменивается_settings_settingsack_crystate_crystateack()
    {
        using var peers = new SignalingTestPeers();
        using var timeout = SignalingLoopbackHarness.CreateTimeout();
        await using var loopback = await SignalingLoopback.ConnectAsync(peers, cancellationToken: timeout.Token);
        Assert.True(loopback.ClientResult.IsSuccess, "Parent должен установить TLS signaling.");
        Assert.True(loopback.ServerResult.IsSuccess, "Child должен принять доверенного parent.");
        var parent = loopback.ClientResult.Value;
        var child = loopback.ServerResult.Value;

        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.High,
            autoCalibrate: false,
            cryAiEnabled: true);
        // [version=1][preset=High(3)][flags: bit1 cryAiEnabled]
        var expectedSettingsPayload = new byte[] { 1, (byte)AudioSensitivityPreset.High, 0x02 };

        await parent.SendSettingsAsync(settings, timeout.Token);
        var receivedSettings = await child.ReceiveAsync(timeout.Token);
        Assert.Equal(SignalingMessageKind.Settings, receivedSettings.Kind);
        Assert.Equal(expectedSettingsPayload, receivedSettings.ControlPayload.ToArray());

        await child.SendSettingsAckAsync(settings, timeout.Token);
        var receivedSettingsAck = await parent.ReceiveAsync(timeout.Token);
        Assert.Equal(SignalingMessageKind.SettingsAck, receivedSettingsAck.Kind);
        Assert.Equal(expectedSettingsPayload, receivedSettingsAck.ControlPayload.ToArray());

        var crySignal = new CrySignal(Active: true, Confirmed: false);
        // [version=1][flags: bit0 active]
        var expectedCryPayload = new byte[] { 1, 0x01 };

        await child.SendCryStateAsync(crySignal, timeout.Token);
        var receivedCryState = await parent.ReceiveAsync(timeout.Token);
        Assert.Equal(SignalingMessageKind.CryState, receivedCryState.Kind);
        Assert.Equal(expectedCryPayload, receivedCryState.ControlPayload.ToArray());

        await parent.SendCryStateAckAsync(crySignal, timeout.Token);
        var receivedCryStateAck = await child.ReceiveAsync(timeout.Token);
        Assert.Equal(SignalingMessageKind.CryStateAck, receivedCryStateAck.Kind);
        Assert.Equal(expectedCryPayload, receivedCryStateAck.ControlPayload.ToArray());
    }
}
