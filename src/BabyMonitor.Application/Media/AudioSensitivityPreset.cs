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

    /// <summary>
    /// Возвращает пороги подтверждения плача нейроклассификатором для пресета чувствительности
    /// (D14): чем выше чувствительность, тем ниже пороги вероятности.
    /// </summary>
    /// <param name="preset">Пресет чувствительности.</param>
    /// <returns>Пороги входа и выхода вероятности 0…1 для <see cref="CryAttentionPolicy"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Пресет неизвестен.</exception>
    public static (double Enter, double Exit) GetCryThresholds(AudioSensitivityPreset preset) => preset switch
    {
        AudioSensitivityPreset.VeryLow => (0.75d, 0.55d),
        AudioSensitivityPreset.Low => (0.65d, 0.45d),
        AudioSensitivityPreset.Normal => (0.55d, 0.35d),
        AudioSensitivityPreset.High => (0.45d, 0.25d),
        AudioSensitivityPreset.VeryHigh => (0.35d, 0.20d),
        _ => throw new ArgumentOutOfRangeException(
            nameof(preset),
            preset,
            "Неизвестный пресет чувствительности детектора громкости."),
    };

    /// <summary>
    /// Возвращает усиление PCM на Child для пресета чувствительности: шаг √2 относительно
    /// Normal (0.5, 1/√2, 1.0, √2, 2.0). Применяется к кадру до Opus-кодирования.
    /// </summary>
    /// <param name="preset">Пресет чувствительности.</param>
    /// <returns>Множитель усиления PCM-сэмплов.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Пресет неизвестен.</exception>
    public static double GetCaptureGain(AudioSensitivityPreset preset) => preset switch
    {
        AudioSensitivityPreset.VeryLow => 0.5d,
        AudioSensitivityPreset.Low => Math.Sqrt(0.5d),
        AudioSensitivityPreset.Normal => 1.0d,
        AudioSensitivityPreset.High => Math.Sqrt(2d),
        AudioSensitivityPreset.VeryHigh => 2.0d,
        _ => throw new ArgumentOutOfRangeException(
            nameof(preset),
            preset,
            "Неизвестный пресет чувствительности детектора громкости."),
    };

    /// <summary>
    /// Восстанавливает пресет чувствительности по порогу входа из <see cref="AudioLevelOptions.LoudThresholdDb"/>.
    /// Используется, когда доступны только опции DSP-детектора (источник <c>IAudioDetectionSettings</c>),
    /// а нейродетектору нужен пресет для <see cref="GetCryThresholds"/>.
    /// </summary>
    /// <param name="loudThresholdDb">Порог входа детектора в dBFS.</param>
    /// <returns>Ближайший пресет; при значении вне шкалы — <see cref="AudioSensitivityPreset.Normal"/>.</returns>
    public static AudioSensitivityPreset FromLoudThresholdDb(double loudThresholdDb)
    {
        if (!double.IsFinite(loudThresholdDb))
        {
            return AudioSensitivityPreset.Normal;
        }

        var best = AudioSensitivityPreset.Normal;
        var bestDistance = double.MaxValue;
        foreach (var preset in Enum.GetValues<AudioSensitivityPreset>())
        {
            var distance = Math.Abs(GetLoudThresholdDb(preset) - loudThresholdDb);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = preset;
            }
        }

        return best;
    }
}
