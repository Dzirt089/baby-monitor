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

    // M-3: ссылка читается из аудио-цикла другого потока без блокировки (сравнение ReferenceEquals в
    // координаторе) — volatile даёт гарантию видимости замены настроек на лету.
    private volatile AudioLevelOptions _current;

    // Настройки читаются координатором/аудио-циклом другого потока без блокировки: volatile
    // гарантирует видимость переключений тумблеров и пресета на лету (как и _current).
    private volatile AudioSensitivityPreset _sensitivity;
    private volatile bool _autoCalibrate;
    private volatile bool _cryAiEnabled;

    /// <summary>Создаёт хранилище поверх SharedPreferences приложения.</summary>
    /// <param name="context">Android context (Application; Activity не удерживается).</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> равен null.</exception>
    public AudioDetectionSettingsStore(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _preferences = context.GetSharedPreferences(PreferencesName, FileCreationMode.Private);
        Sensitivity = ReadSensitivity();
        AutoCalibrate = ReadBoolean(AutoCalibrateKey, DefaultAutoCalibrate);
        CryAiEnabled = ReadBoolean(CryAiEnabledKey, DefaultCryAiEnabled);
        _current = AudioSensitivityPresets.CreateOptions(Sensitivity, AutoCalibrate);
    }

    /// <inheritdoc />
    public AudioLevelOptions Current => _current;

    /// <summary>Текущий пресет чувствительности Parent (по умолчанию <see cref="AudioSensitivityPreset.Normal"/>).</summary>
    public AudioSensitivityPreset Sensitivity
    {
        get => _sensitivity;
        private set => _sensitivity = value;
    }

    /// <summary>Текущий переключатель адаптации порога к фоновому шуму (по умолчанию включён).</summary>
    public bool AutoCalibrate
    {
        get => _autoCalibrate;
        private set => _autoCalibrate = value;
    }

    /// <summary>Текущий тумблер «Распознавать плач (ИИ)» (по умолчанию включён).</summary>
    public bool CryAiEnabled
    {
        get => _cryAiEnabled;
        private set => _cryAiEnabled = value;
    }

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
        var stored = (int)AudioSensitivityPreset.Normal;
        if (_preferences is not null)
        {
            try
            {
                stored = _preferences.GetInt(SensitivityKey, (int)AudioSensitivityPreset.Normal);
            }
            catch (Java.Lang.ClassCastException)
            {
                // M-4: ключ мог быть записан другим типом (ручная правка/старая версия) —
                // не роняем экран и фабрику, берём пресет по умолчанию.
                stored = (int)AudioSensitivityPreset.Normal;
            }
        }

        var preset = (AudioSensitivityPreset)stored;
        return Enum.IsDefined(preset) ? preset : AudioSensitivityPreset.Normal;
    }

    private bool ReadBoolean(string key, bool defaultValue)
    {
        if (_preferences is null)
        {
            return defaultValue;
        }

        try
        {
            return _preferences.GetBoolean(key, defaultValue);
        }
        catch (Java.Lang.ClassCastException)
        {
            // M-4: чужой тип значения — безопасный fallback на значение по умолчанию.
            return defaultValue;
        }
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
