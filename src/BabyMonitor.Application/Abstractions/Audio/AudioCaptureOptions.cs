namespace BabyMonitor.Application.Abstractions.Audio;

/// <summary>Параметры запуска захвата микрофона (Child). Значения — измеряемые настройки, не скрытые.</summary>
public sealed record AudioCaptureOptions
{
    /// <summary>Создаёт параметры захвата.</summary>
    /// <param name="format">PCM-формат; null — <see cref="AudioFormat.Default"/>.</param>
    /// <param name="preferredBufferMilliseconds">Желаемая длительность буфера захвата.</param>
    /// <param name="profile">Профиль audio source; по умолчанию <see cref="AudioCaptureProfile.VoiceCommunication"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Буфер вне допустимого диапазона или невалидный профиль audio source.
    /// </exception>
    public AudioCaptureOptions(
        AudioFormat? format = null,
        int preferredBufferMilliseconds = 100,
        AudioCaptureProfile profile = AudioCaptureProfile.VoiceCommunication)
    {
        if (preferredBufferMilliseconds is < 20 or > 500)
        {
            throw new ArgumentOutOfRangeException(
                nameof(preferredBufferMilliseconds),
                preferredBufferMilliseconds,
                "Буфер захвата должен быть в диапазоне 20..500 мс.");
        }

        if (!Enum.IsDefined(profile))
        {
            throw new ArgumentOutOfRangeException(
                nameof(profile),
                profile,
                "Профиль audio source должен быть VoiceCommunication или Microphone.");
        }

        Format = format ?? AudioFormat.Default;
        PreferredBufferMilliseconds = preferredBufferMilliseconds;
        Profile = profile;
    }

    /// <summary>PCM-формат.</summary>
    public AudioFormat Format { get; }

    /// <summary>Желаемая длительность буфера захвата, мс.</summary>
    public int PreferredBufferMilliseconds { get; }

    /// <summary>Профиль audio source захвата.</summary>
    public AudioCaptureProfile Profile { get; }
}
