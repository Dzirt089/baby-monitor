using BabyMonitor.Application.Media;

namespace BabyMonitor.Infrastructure.Signaling;

/// <summary>
/// Бинарный кодек control-payload протокола v2: снимок настроек определения звука
/// (3 байта: версия, пресет 0..4, флаги autoCalibrate/cryAiEnabled) и CrySignal
/// (2 байта: версия, флаги active/confirmed). Строгая валидация: неверная длина/версия,
/// неизвестный пресет и установленные reserve-биты трактуются как malformed и дают
/// <see cref="SignalingProtocolException"/>. Payload не содержит секретов и PII.
/// </summary>
internal static class ControlPayloadCodec
{
    private const byte PayloadVersion = 1;
    private const int SettingsLength = 3;
    private const int CrySignalLength = 2;
    private const byte AutoCalibrateBit = 0x01;
    private const byte CryAiEnabledBit = 0x02;
    private const byte CryActiveBit = 0x01;
    private const byte CryConfirmedBit = 0x02;
    private const byte ReservedBitsMask = 0xFC;

    /// <summary>Кодирует снимок настроек в канонические 3 байта.</summary>
    /// <param name="settings">Снимок настроек определения звука.</param>
    /// <returns>Payload кадра Settings/SettingsAck.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> равен null.</exception>
    internal static byte[] EncodeAudioDetectionSettings(AudioDetectionSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var flags = (byte)0;
        if (settings.AutoCalibrate)
        {
            flags |= AutoCalibrateBit;
        }

        if (settings.CryAiEnabled)
        {
            flags |= CryAiEnabledBit;
        }

        return
        [
            PayloadVersion,
            (byte)settings.Sensitivity,
            flags
        ];
    }

    /// <summary>Декодирует payload кадра Settings/SettingsAck со строгой проверкой формата.</summary>
    /// <param name="payload">Бинарный payload ровно из 3 байт.</param>
    /// <returns>Декодированный снимок настроек.</returns>
    /// <exception cref="SignalingProtocolException">Длина, версия, пресет или reserve-биты некорректны.</exception>
    internal static AudioDetectionSettingsSnapshot DecodeAudioDetectionSettings(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != SettingsLength)
        {
            throw new SignalingProtocolException("Некорректная длина payload настроек определения звука.");
        }

        if (payload[0] != PayloadVersion)
        {
            throw new SignalingProtocolException("Неподдерживаемая версия payload настроек определения звука.");
        }

        var presetValue = payload[1];
        if (presetValue > (byte)AudioSensitivityPreset.VeryHigh)
        {
            throw new SignalingProtocolException("Неизвестный пресет чувствительности в payload настроек.");
        }

        var flags = payload[2];
        if ((flags & ReservedBitsMask) != 0)
        {
            throw new SignalingProtocolException("Установлены зарезервированные биты payload настроек.");
        }

        var preset = (AudioSensitivityPreset)presetValue;
        return new AudioDetectionSettingsSnapshot(
            preset,
            (flags & AutoCalibrateBit) != 0,
            (flags & CryAiEnabledBit) != 0);
    }

    /// <summary>Кодирует состояние ИИ-детектора плача в канонические 2 байта.</summary>
    /// <param name="signal">Состояние ИИ-детектора плача.</param>
    /// <returns>Payload кадра CryState/CryStateAck.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="signal"/> равен null.</exception>
    internal static byte[] EncodeCrySignal(CrySignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var flags = (byte)0;
        if (signal.Active)
        {
            flags |= CryActiveBit;
        }

        if (signal.Confirmed)
        {
            flags |= CryConfirmedBit;
        }

        return [PayloadVersion, flags];
    }

    /// <summary>Декодирует payload кадра CryState/CryStateAck со строгой проверкой формата.</summary>
    /// <param name="payload">Бинарный payload ровно из 2 байт.</param>
    /// <returns>Декодированное состояние ИИ-детектора плача.</returns>
    /// <exception cref="SignalingProtocolException">Длина, версия или reserve-биты некорректны.</exception>
    internal static CrySignal DecodeCrySignal(ReadOnlySpan<byte> payload)
    {
        if (payload.Length != CrySignalLength)
        {
            throw new SignalingProtocolException("Некорректная длина payload состояния ИИ плача.");
        }

        if (payload[0] != PayloadVersion)
        {
            throw new SignalingProtocolException("Неподдерживаемая версия payload состояния ИИ плача.");
        }

        var flags = payload[1];
        if ((flags & ReservedBitsMask) != 0)
        {
            throw new SignalingProtocolException("Установлены зарезервированные биты payload состояния ИИ плача.");
        }

        return new CrySignal(
            (flags & CryActiveBit) != 0,
            (flags & CryConfirmedBit) != 0);
    }
}
