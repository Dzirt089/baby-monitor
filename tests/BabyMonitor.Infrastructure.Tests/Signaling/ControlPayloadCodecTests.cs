using BabyMonitor.Application.Media;
using BabyMonitor.Infrastructure.Signaling;

namespace BabyMonitor.Infrastructure.Tests.Signaling;

/// <summary>
/// Contract-тесты бинарного control-payload протокола v2: снимок настроек определения звука
/// (3 байта: версия, пресет 0..4, флаги) и CrySignal (2 байта: версия, флаги). Строгая
/// валидация: неверная длина/версия, preset вне 0..4 и установленные reserve-биты трактуются
/// как malformed и дают <see cref="SignalingProtocolException"/>.
/// </summary>
public sealed class ControlPayloadCodecTests
{
    private const byte PayloadVersion = 1;
    private const byte SettingsAutoCalibrateBit = 0x01;
    private const byte SettingsCryAiEnabledBit = 0x02;
    private const byte CryActiveBit = 0x01;
    private const byte CryConfirmedBit = 0x02;

    [Fact]
    public void Settings_roundtrip_для_всех_пресетов_и_комбинаций_флагов()
    {
        foreach (var preset in Enum.GetValues<AudioSensitivityPreset>())
        {
            foreach (var autoCalibrate in new[] { false, true })
            {
                foreach (var cryAiEnabled in new[] { false, true })
                {
                    var snapshot = new AudioDetectionSettingsSnapshot(preset, autoCalibrate, cryAiEnabled);

                    var payload = ControlPayloadCodec.EncodeAudioDetectionSettings(snapshot);
                    var decoded = ControlPayloadCodec.DecodeAudioDetectionSettings(payload);

                    Assert.Equal(3, payload.Length);
                    Assert.Equal(snapshot, decoded);
                }
            }
        }
    }

    [Fact]
    public void Settings_binary_format_версия_пресет_и_биты_флагов()
    {
        var autoCalibrateOnly = ControlPayloadCodec.EncodeAudioDetectionSettings(
            new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.High, autoCalibrate: true, cryAiEnabled: false));
        Assert.Equal(
            new byte[] { PayloadVersion, (byte)AudioSensitivityPreset.High, SettingsAutoCalibrateBit },
            autoCalibrateOnly);

        var cryAiOnly = ControlPayloadCodec.EncodeAudioDetectionSettings(
            new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.VeryLow, autoCalibrate: false, cryAiEnabled: true));
        Assert.Equal(
            new byte[] { PayloadVersion, (byte)AudioSensitivityPreset.VeryLow, SettingsCryAiEnabledBit },
            cryAiOnly);

        var bothFlags = ControlPayloadCodec.EncodeAudioDetectionSettings(
            new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Normal, autoCalibrate: true, cryAiEnabled: true));
        Assert.Equal(
            new byte[]
            {
                PayloadVersion,
                (byte)AudioSensitivityPreset.Normal,
                (byte)(SettingsAutoCalibrateBit | SettingsCryAiEnabledBit)
            },
            bothFlags);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Settings_неверная_длина_отклоняется(int length)
    {
        Assert.Throws<SignalingProtocolException>(
            () => ControlPayloadCodec.DecodeAudioDetectionSettings(new byte[length]));
    }

    [Fact]
    public void Settings_лишний_байт_отклоняется()
    {
        var payload = new byte[] { PayloadVersion, (byte)AudioSensitivityPreset.Normal, 0, 0 };

        Assert.Throws<SignalingProtocolException>(
            () => ControlPayloadCodec.DecodeAudioDetectionSettings(payload));
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)2)]
    [InlineData((byte)255)]
    public void Settings_неверная_версия_отклоняется(byte version)
    {
        var payload = new byte[] { version, (byte)AudioSensitivityPreset.Normal, 0 };

        Assert.Throws<SignalingProtocolException>(
            () => ControlPayloadCodec.DecodeAudioDetectionSettings(payload));
    }

    [Theory]
    [InlineData((byte)5)]
    [InlineData((byte)6)]
    [InlineData((byte)255)]
    public void Settings_пресет_больше_4_отклоняется(byte preset)
    {
        var payload = new byte[] { PayloadVersion, preset, 0 };

        Assert.Throws<SignalingProtocolException>(
            () => ControlPayloadCodec.DecodeAudioDetectionSettings(payload));
    }

    [Theory]
    [InlineData((byte)0x04)]
    [InlineData((byte)0x08)]
    [InlineData((byte)0x80)]
    [InlineData((byte)0xFF)]
    public void Settings_установленные_reserve_биты_отклоняются(byte flags)
    {
        var payload = new byte[] { PayloadVersion, (byte)AudioSensitivityPreset.Normal, flags };

        Assert.Throws<SignalingProtocolException>(
            () => ControlPayloadCodec.DecodeAudioDetectionSettings(payload));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void CrySignal_roundtrip_сохраняет_флаги(bool active, bool confirmed)
    {
        var signal = new CrySignal(active, confirmed);

        var payload = ControlPayloadCodec.EncodeCrySignal(signal);
        var decoded = ControlPayloadCodec.DecodeCrySignal(payload);

        Assert.Equal(2, payload.Length);
        Assert.Equal(signal, decoded);
    }

    [Fact]
    public void CrySignal_binary_format_версия_и_биты_флагов()
    {
        Assert.Equal(
            new byte[] { PayloadVersion, CryActiveBit },
            ControlPayloadCodec.EncodeCrySignal(new CrySignal(Active: true, Confirmed: false)));
        Assert.Equal(
            new byte[] { PayloadVersion, CryConfirmedBit },
            ControlPayloadCodec.EncodeCrySignal(new CrySignal(Active: false, Confirmed: true)));
        Assert.Equal(
            new byte[] { PayloadVersion, (byte)(CryActiveBit | CryConfirmedBit) },
            ControlPayloadCodec.EncodeCrySignal(new CrySignal(Active: true, Confirmed: true)));
        Assert.Equal(
            new byte[] { PayloadVersion, 0 },
            ControlPayloadCodec.EncodeCrySignal(new CrySignal(Active: false, Confirmed: false)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void CrySignal_неверная_длина_отклоняется(int length)
    {
        Assert.Throws<SignalingProtocolException>(
            () => ControlPayloadCodec.DecodeCrySignal(new byte[length]));
    }

    [Fact]
    public void CrySignal_лишний_байт_отклоняется()
    {
        var payload = new byte[] { PayloadVersion, 0, 0 };

        Assert.Throws<SignalingProtocolException>(
            () => ControlPayloadCodec.DecodeCrySignal(payload));
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)2)]
    [InlineData((byte)255)]
    public void CrySignal_неверная_версия_отклоняется(byte version)
    {
        var payload = new byte[] { version, CryActiveBit };

        Assert.Throws<SignalingProtocolException>(
            () => ControlPayloadCodec.DecodeCrySignal(payload));
    }

    [Theory]
    [InlineData((byte)0x04)]
    [InlineData((byte)0x08)]
    [InlineData((byte)0x80)]
    [InlineData((byte)0xFF)]
    public void CrySignal_установленные_reserve_биты_отклоняются(byte flags)
    {
        var payload = new byte[] { PayloadVersion, flags };

        Assert.Throws<SignalingProtocolException>(
            () => ControlPayloadCodec.DecodeCrySignal(payload));
    }

    [Fact]
    public void Snapshot_Default_равен_Normal_AutoCalibrate_CryAiEnabled()
    {
        Assert.Equal(
            new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Normal, AutoCalibrate: true, CryAiEnabled: true),
            AudioDetectionSettingsSnapshot.Default);
    }

    [Fact]
    public void Snapshot_отклоняет_неопределённый_пресет()
    {
        Assert.ThrowsAny<ArgumentException>(
            () => new AudioDetectionSettingsSnapshot((AudioSensitivityPreset)5, AutoCalibrate: true, CryAiEnabled: true));
    }

    [Fact]
    public void CrySignal_значение_определяется_флагами()
    {
        Assert.Equal(new CrySignal(Active: true, Confirmed: false), new CrySignal(true, false));
        Assert.NotEqual(new CrySignal(Active: true, Confirmed: false), new CrySignal(false, true));
    }
}
