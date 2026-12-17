using Android.Content;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Media;

namespace BabyMonitor.App.Composition;

/// <summary>
/// Хранилище настроек детектора громкости и ИИ-детектора плача Parent (D13/D14): читает и
/// сохраняет <c>audio_sensitivity</c>, <c>audio_auto_calibrate</c> и <c>cry_ai_enabled</c> в
/// <c>babymonitor_ui</c> и кэширует неизменяемые <see cref="AudioLevelOptions"/> с заменой ссылки
/// при фактическом изменении, чтобы координатор применял настройки на лету без перезапуска сеанса.
/// </summary>
internal sealed class AudioDetectionSettingsStore : IAudioDetectionSettings, ICryDetectionSettings
{
    /// <summary>Имя общих SharedPreferences приложения (то же, что у экранов UI).</summary>
    public const string PreferencesName = "babymonitor_ui";

    /// <summary>Ключ пресета чувствительности (int, значение <see cref="AudioSensitivityPreset"/>).</summary>
    public const string SensitivityKey = "audio_sensitivity";

    /// <summary>Ключ переключателя «Подстраиваться под фоновый шум».</summary>
    public const string AutoCalibrateKey = "audio_auto_calibrate";

    /// <summary>Ключ тумблера «Распознавать плач (ИИ)».</summary>
    public const string CryAiEnabledKey = "cry_ai_enabled";

    private const bool DefaultAutoCalibrate = true;
    private const bool DefaultCryAiEnabled = true;

    private readonly ISharedPreferences? _preferences;
    private AudioLevelOptions _current;

    /// <summary>Создаёт хранилище поверх SharedPreferences приложения.</summary>
    /// <param name="context">Android context (Application; Activity не удерживается).</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> равен null.</exception>
    public AudioDetectionSettingsStore(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _preferences = context.GetSharedPreferences(PreferencesName, FileCreationMode.Private);
        Sensitivity = ReadSensitivity();
        AutoCalibrate = _preferences?.GetBoolean(AutoCalibrateKey, DefaultAutoCalibrate) ?? DefaultAutoCalibrate;
        CryAiEnabled = _preferences?.GetBoolean(CryAiEnabledKey, DefaultCryAiEnabled) ?? DefaultCryAiEnabled;
        _current = AudioSensitivityPresets.CreateOptions(Sensitivity, AutoCalibrate);
    }

    /// <inheritdoc />
    public AudioLevelOptions Current => _current;

    /// <summary>Текущий пресет чувствительности Parent (по умолчанию <see cref="AudioSensitivityPreset.Normal"/>).</summary>
    public AudioSensitivityPreset Sensitivity { get; private set; }

    /// <summary>Текущий переключатель адаптации порога к фоновому шуму (по умолчанию включён).</summary>
    public bool AutoCalibrate { get; private set; }

    /// <summary>Текущий тумблер «Распознавать плач (ИИ)» (по умолчанию включён).</summary>
    public bool CryAiEnabled { get; private set; }

    /// <summary>Устанавливает пресет чувствительности и сохраняет его в SharedPreferences.</summary>
    /// <param name="preset">Новый пресет.</param>
    /// <exception cref="ArgumentOutOfRangeException">Пресет вне шкалы.</exception>
    public void SetSensitivity(AudioSensitivityPreset preset)
    {
        // Валидируем значение до записи: неизвестный пресет не должен попасть в настройки детектора.
        _ = AudioSensitivityPresets.GetLoudThresholdDb(preset);
        if (preset == Sensitivity)
        {
            return;
        }

        Sensitivity = preset;
        WriteInt(SensitivityKey, (int)preset);
        _current = AudioSensitivityPresets.CreateOptions(Sensitivity, AutoCalibrate);
    }

    /// <summary>Устанавливает переключатель «Подстраиваться под фоновый шум».</summary>
    /// <param name="enabled">true — включить авто-калибровку.</param>
    public void SetAutoCalibrate(bool enabled)
    {
        if (enabled == AutoCalibrate)
        {
            return;
        }

        AutoCalibrate = enabled;
        WriteBoolean(AutoCalibrateKey, enabled);
        _current = AudioSensitivityPresets.CreateOptions(Sensitivity, AutoCalibrate);
    }

    /// <summary>Устанавливает тумблер «Распознавать плач (ИИ)».</summary>
    /// <param name="enabled">true — использовать нейроклассификатор плача.</param>
    public void SetCryAiEnabled(bool enabled)
    {
        if (enabled == CryAiEnabled)
        {
            return;
        }

        CryAiEnabled = enabled;
        WriteBoolean(CryAiEnabledKey, enabled);
    }

    private AudioSensitivityPreset ReadSensitivity()
    {
        var stored = _preferences?.GetInt(SensitivityKey, (int)AudioSensitivityPreset.Normal)
            ?? (int)AudioSensitivityPreset.Normal;
        var preset = (AudioSensitivityPreset)stored;
        return Enum.IsDefined(preset) ? preset : AudioSensitivityPreset.Normal;
    }

    private void WriteInt(string key, int value)
    {
        var editor = _preferences?.Edit();
        if (editor is null)
        {
            return;
        }

        editor.PutInt(key, value);
        editor.Apply();
    }

    private void WriteBoolean(string key, bool value)
    {
        var editor = _preferences?.Edit();
        if (editor is null)
        {
            return;
        }

        editor.PutBoolean(key, value);
        editor.Apply();
    }
}
