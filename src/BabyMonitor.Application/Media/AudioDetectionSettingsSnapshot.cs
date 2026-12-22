namespace BabyMonitor.Application.Media;

/// <summary>
/// Снимок настроек определения звука Parent → Child: пресет чувствительности, автокалибровка
/// фона и тумблер «Распознавать плач (ИИ)». Immutable-запись передаётся по сигнальному каналу
/// v2 и сравнивается по значениям, чтобы не слать повторные одинаковые настройки.
/// </summary>
public sealed record AudioDetectionSettingsSnapshot
{
    /// <summary>Создаёт снимок настроек с проверкой пресета.</summary>
    /// <param name="sensitivity">Пресет чувствительности детектора звука.</param>
    /// <param name="autoCalibrate">Подстраивать ли порог под фоновый шум.</param>
    /// <param name="cryAiEnabled">Включён ли нейроклассификатор плача.</param>
    /// <exception cref="ArgumentOutOfRangeException">Пресет не определён в <see cref="AudioSensitivityPreset"/>.</exception>
    public AudioDetectionSettingsSnapshot(
        AudioSensitivityPreset sensitivity,
        bool autoCalibrate,
        bool cryAiEnabled)
    {
        if (!Enum.IsDefined(sensitivity))
        {
            throw new ArgumentOutOfRangeException(
                nameof(sensitivity),
                sensitivity,
                "Неизвестный пресет чувствительности детектора громкости.");
        }

        Sensitivity = sensitivity;
        AutoCalibrate = autoCalibrate;
        CryAiEnabled = cryAiEnabled;
    }

    /// <summary>
    /// Альтернативная сигнатура с именами параметров как у свойств записи: позволяет вызывать
    /// конструктор с именованными аргументами <c>AutoCalibrate</c>/<c>CryAiEnabled</c>.
    /// </summary>
    /// <param name="Sensitivity">Пресет чувствительности детектора звука.</param>
    /// <param name="AutoCalibrate">Подстраивать ли порог под фоновый шум.</param>
    /// <param name="CryAiEnabled">Включён ли нейроклассификатор плача.</param>
    /// <param name="_">Технический маркер перегрузки; значение не используется.</param>
    /// <exception cref="ArgumentOutOfRangeException">Пресет не определён в <see cref="AudioSensitivityPreset"/>.</exception>
    public AudioDetectionSettingsSnapshot(
        AudioSensitivityPreset Sensitivity,
        bool AutoCalibrate,
        bool CryAiEnabled,
        bool _ = false)
        : this(Sensitivity, AutoCalibrate, CryAiEnabled)
    {
    }

    /// <summary>Настройки по умолчанию: средняя чувствительность, автокалибровка и ИИ плача включены.</summary>
    public static AudioDetectionSettingsSnapshot Default { get; } =
        new(AudioSensitivityPreset.Normal, autoCalibrate: true, cryAiEnabled: true);

    /// <summary>Пресет чувствительности детектора звука.</summary>
    public AudioSensitivityPreset Sensitivity { get; }

    /// <summary>Подстраивать ли порог под фоновый шум.</summary>
    public bool AutoCalibrate { get; }

    /// <summary>Включён ли нейроклассификатор плача.</summary>
    public bool CryAiEnabled { get; }
}

/// <summary>
/// Состояние ИИ-детектора плача Child: активен ли ИИ-гейт и подтверждён ли плач политикой.
/// Передаётся по сигнальному каналу v2 и сравнивается по значениям.
/// </summary>
/// <param name="Active">ИИ-гейт активен (окно набрано, классификатор доступен, ИИ включён).</param>
/// <param name="Confirmed">Плач подтверждён политикой порогов.</param>
public sealed record CrySignal(bool Active, bool Confirmed);
