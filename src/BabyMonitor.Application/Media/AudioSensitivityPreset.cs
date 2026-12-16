namespace BabyMonitor.Application.Media;

/// <summary>
/// Чувствительность DSP-детектора громкости Parent (D13): чем выше значение, тем тише звук
/// считается громким. Пользователь выбирает пресет в настройках Parent.
/// </summary>
public enum AudioSensitivityPreset
{
    /// <summary>Очень низкая: громким считается только очень громкий звук (порог входа −24 dBFS).</summary>
    VeryLow = 0,

    /// <summary>Низкая: порог входа −27 dBFS.</summary>
    Low = 1,

    /// <summary>Средняя (по умолчанию): порог входа −30 dBFS.</summary>
    Normal = 2,

    /// <summary>Высокая: порог входа −33 dBFS.</summary>
    High = 3,

    /// <summary>Очень высокая: порог входа −36 dBFS.</summary>
    VeryHigh = 4,
}

/// <summary>
/// Пресеты чувствительности детектора громкости Parent (D13): пороги входа −24/−27/−30/−33/−36
/// dBFS, порог выхода всегда на 8 дБ ниже, атака и удержание — значения по умолчанию
/// <see cref="AudioLevelOptions"/>.
/// </summary>
public static class AudioSensitivityPresets
{
    /// <summary>Гистерезис между порогом входа и выхода, дБ.</summary>
    private const double QuietThresholdOffsetDb = 8d;

    /// <summary>Создаёт настройки детектора для пресета чувствительности.</summary>
    /// <param name="preset">Пресет чувствительности.</param>
    /// <param name="autoCalibrate">Включена ли адаптация порога к фоновому шуму.</param>
    /// <returns>Неизменяемые настройки детектора.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Пресет неизвестен.</exception>
    public static AudioLevelOptions CreateOptions(AudioSensitivityPreset preset, bool autoCalibrate)
    {
        var loudThresholdDb = GetLoudThresholdDb(preset);
        return new AudioLevelOptions(
            loudThresholdDb: loudThresholdDb,
            quietThresholdDb: loudThresholdDb - QuietThresholdOffsetDb,
            autoCalibrate: autoCalibrate);
    }

    /// <summary>Возвращает порог входа пресета, dBFS.</summary>
    /// <param name="preset">Пресет чувствительности.</param>
    /// <returns>Порог входа в dBFS.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Пресет неизвестен.</exception>
    public static double GetLoudThresholdDb(AudioSensitivityPreset preset) => preset switch
    {
        AudioSensitivityPreset.VeryLow => -24d,
        AudioSensitivityPreset.Low => -27d,
        AudioSensitivityPreset.Normal => -30d,
        AudioSensitivityPreset.High => -33d,
        AudioSensitivityPreset.VeryHigh => -36d,
        _ => throw new ArgumentOutOfRangeException(
            nameof(preset),
            preset,
            "Неизвестный пресет чувствительности детектора громкости."),
    };
}
