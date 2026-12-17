namespace BabyMonitor.Application.Abstractions.Audio;

/// <summary>
/// Профиль audio source захвата микрофона (Child). Измеряемая настройка (F09): на части Android-
/// устройств <see cref="VoiceCommunication"/> включает AEC/шумоподавление/AGC, а
/// <see cref="Microphone"/> даёт более «сырой» сигнал; выбор проверяется device-замерами.
/// </summary>
public enum AudioCaptureProfile
{
    /// <summary>Audio source VOICE_COMMUNICATION (обработка речи, AEC/NS/AGC).</summary>
    VoiceCommunication = 0,

    /// <summary>Audio source MICROPHONE (без обработки речи).</summary>
    Microphone = 1,
}
