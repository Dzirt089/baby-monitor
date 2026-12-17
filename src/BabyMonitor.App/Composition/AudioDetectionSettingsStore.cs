using Android.Content;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Media;

namespace BabyMonitor.App.Composition;

/// <summary>
/// РҐСЂР°РЅРёР»РёС‰Рµ РЅР°СЃС‚СЂРѕРµРє РґРµС‚РµРєС‚РѕСЂР° РіСЂРѕРјРєРѕСЃС‚Рё Рё РР-РґРµС‚РµРєС‚РѕСЂР° РїР»Р°С‡Р° Parent (D13/D14): С‡РёС‚Р°РµС‚ Рё
/// СЃРѕС…СЂР°РЅСЏРµС‚ <c>audio_sensitivity</c>, <c>audio_auto_calibrate</c> Рё <c>cry_ai_enabled</c> РІ
/// <c>babymonitor_ui</c> Рё РєСЌС€РёСЂСѓРµС‚ РЅРµРёР·РјРµРЅСЏРµРјС‹Рµ <see cref="AudioLevelOptions"/> СЃ Р·Р°РјРµРЅРѕР№ СЃСЃС‹Р»РєРё
/// РїСЂРё С„Р°РєС‚РёС‡РµСЃРєРѕРј РёР·РјРµРЅРµРЅРёРё, С‡С‚РѕР±С‹ РєРѕРѕСЂРґРёРЅР°С‚РѕСЂ РїСЂРёРјРµРЅСЏР» РЅР°СЃС‚СЂРѕР№РєРё РЅР° Р»РµС‚Сѓ Р±РµР· РїРµСЂРµР·Р°РїСѓСЃРєР° СЃРµР°РЅСЃР°.
/// </summary>
internal sealed class AudioDetectionSettingsStore : IAudioDetectionSettings, ICryDetectionSettings
{
    /// <summary>РРјСЏ РѕР±С‰РёС… SharedPreferences РїСЂРёР»РѕР¶РµРЅРёСЏ (С‚Рѕ Р¶Рµ, С‡С‚Рѕ Сѓ СЌРєСЂР°РЅРѕРІ UI).</summary>
    public const string PreferencesName = "babymonitor_ui";

    /// <summary>РљР»СЋС‡ РїСЂРµСЃРµС‚Р° С‡СѓРІСЃС‚РІРёС‚РµР»СЊРЅРѕСЃС‚Рё (int, Р·РЅР°С‡РµРЅРёРµ <see cref="AudioSensitivityPreset"/>).</summary>
    public const string SensitivityKey = "audio_sensitivity";

    /// <summary>РљР»СЋС‡ РїРµСЂРµРєР»СЋС‡Р°С‚РµР»СЏ В«РџРѕРґСЃС‚СЂР°РёРІР°С‚СЊСЃСЏ РїРѕРґ С„РѕРЅРѕРІС‹Р№ С€СѓРјВ».</summary>
    public const string AutoCalibrateKey = "audio_auto_calibrate";

    /// <summary>РљР»СЋС‡ С‚СѓРјР±Р»РµСЂР° В«Р Р°СЃРїРѕР·РЅР°РІР°С‚СЊ РїР»Р°С‡ (РР)В».</summary>
    public const string CryAiEnabledKey = "cry_ai_enabled";

    private const bool DefaultAutoCalibrate = true;
    private const bool DefaultCryAiEnabled = true;

    private readonly ISharedPreferences? _preferences;

    // M-3: СЃСЃС‹Р»РєР° С‡РёС‚Р°РµС‚СЃСЏ РёР· Р°СѓРґРёРѕ-С†РёРєР»Р° РґСЂСѓРіРѕРіРѕ РїРѕС‚РѕРєР° Р±РµР· Р±Р»РѕРєРёСЂРѕРІРєРё (СЃСЂР°РІРЅРµРЅРёРµ ReferenceEquals РІ
    // РєРѕРѕСЂРґРёРЅР°С‚РѕСЂРµ) вЂ” volatile РґР°С‘С‚ РіР°СЂР°РЅС‚РёСЋ РІРёРґРёРјРѕСЃС‚Рё Р·Р°РјРµРЅС‹ РЅР°СЃС‚СЂРѕРµРє РЅР° Р»РµС‚Сѓ.
    private volatile AudioLevelOptions _current;

    /// <summary>РЎРѕР·РґР°С‘С‚ С…СЂР°РЅРёР»РёС‰Рµ РїРѕРІРµСЂС… SharedPreferences РїСЂРёР»РѕР¶РµРЅРёСЏ.</summary>
    /// <param name="context">Android context (Application; Activity РЅРµ СѓРґРµСЂР¶РёРІР°РµС‚СЃСЏ).</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> СЂР°РІРµРЅ null.</exception>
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

    /// <summary>РўРµРєСѓС‰РёР№ РїСЂРµСЃРµС‚ С‡СѓРІСЃС‚РІРёС‚РµР»СЊРЅРѕСЃС‚Рё Parent (РїРѕ СѓРјРѕР»С‡Р°РЅРёСЋ <see cref="AudioSensitivityPreset.Normal"/>).</summary>
    public AudioSensitivityPreset Sensitivity { get; private set; }

    /// <summary>РўРµРєСѓС‰РёР№ РїРµСЂРµРєР»СЋС‡Р°С‚РµР»СЊ Р°РґР°РїС‚Р°С†РёРё РїРѕСЂРѕРіР° Рє С„РѕРЅРѕРІРѕРјСѓ С€СѓРјСѓ (РїРѕ СѓРјРѕР»С‡Р°РЅРёСЋ РІРєР»СЋС‡С‘РЅ).</summary>
    public bool AutoCalibrate { get; private set; }

    /// <summary>РўРµРєСѓС‰РёР№ С‚СѓРјР±Р»РµСЂ В«Р Р°СЃРїРѕР·РЅР°РІР°С‚СЊ РїР»Р°С‡ (РР)В» (РїРѕ СѓРјРѕР»С‡Р°РЅРёСЋ РІРєР»СЋС‡С‘РЅ).</summary>
    public bool CryAiEnabled { get; private set; }

    /// <summary>РЈСЃС‚Р°РЅР°РІР»РёРІР°РµС‚ РїСЂРµСЃРµС‚ С‡СѓРІСЃС‚РІРёС‚РµР»СЊРЅРѕСЃС‚Рё Рё СЃРѕС…СЂР°РЅСЏРµС‚ РµРіРѕ РІ SharedPreferences.</summary>
    /// <param name="preset">РќРѕРІС‹Р№ РїСЂРµСЃРµС‚.</param>
    /// <exception cref="ArgumentOutOfRangeException">РџСЂРµСЃРµС‚ РІРЅРµ С€РєР°Р»С‹.</exception>
    public void SetSensitivity(AudioSensitivityPreset preset)
    {
        // Р’Р°Р»РёРґРёСЂСѓРµРј Р·РЅР°С‡РµРЅРёРµ РґРѕ Р·Р°РїРёСЃРё: РЅРµРёР·РІРµСЃС‚РЅС‹Р№ РїСЂРµСЃРµС‚ РЅРµ РґРѕР»Р¶РµРЅ РїРѕРїР°СЃС‚СЊ РІ РЅР°СЃС‚СЂРѕР№РєРё РґРµС‚РµРєС‚РѕСЂР°.
        _ = AudioSensitivityPresets.GetLoudThresholdDb(preset);
        if (preset == Sensitivity)
        {
            return;
        }

        Sensitivity = preset;
        WriteInt(SensitivityKey, (int)preset);
        _current = AudioSensitivityPresets.CreateOptions(Sensitivity, AutoCalibrate);
    }

    /// <summary>РЈСЃС‚Р°РЅР°РІР»РёРІР°РµС‚ РїРµСЂРµРєР»СЋС‡Р°С‚РµР»СЊ В«РџРѕРґСЃС‚СЂР°РёРІР°С‚СЊСЃСЏ РїРѕРґ С„РѕРЅРѕРІС‹Р№ С€СѓРјВ».</summary>
    /// <param name="enabled">true вЂ” РІРєР»СЋС‡РёС‚СЊ Р°РІС‚Рѕ-РєР°Р»РёР±СЂРѕРІРєСѓ.</param>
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

    /// <summary>РЈСЃС‚Р°РЅР°РІР»РёРІР°РµС‚ С‚СѓРјР±Р»РµСЂ В«Р Р°СЃРїРѕР·РЅР°РІР°С‚СЊ РїР»Р°С‡ (РР)В».</summary>
    /// <param name="enabled">true вЂ” РёСЃРїРѕР»СЊР·РѕРІР°С‚СЊ РЅРµР№СЂРѕРєР»Р°СЃСЃРёС„РёРєР°С‚РѕСЂ РїР»Р°С‡Р°.</param>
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
                // M-4: РєР»СЋС‡ РјРѕРі Р±С‹С‚СЊ Р·Р°РїРёСЃР°РЅ РґСЂСѓРіРёРј С‚РёРїРѕРј (СЂСѓС‡РЅР°СЏ РїСЂР°РІРєР°/СЃС‚Р°СЂР°СЏ РІРµСЂСЃРёСЏ) вЂ”
                // РЅРµ СЂРѕРЅСЏРµРј СЌРєСЂР°РЅ Рё С„Р°Р±СЂРёРєСѓ, Р±РµСЂС‘Рј РїСЂРµСЃРµС‚ РїРѕ СѓРјРѕР»С‡Р°РЅРёСЋ.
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
            // M-4: С‡СѓР¶РѕР№ С‚РёРї Р·РЅР°С‡РµРЅРёСЏ вЂ” Р±РµР·РѕРїР°СЃРЅС‹Р№ fallback РЅР° Р·РЅР°С‡РµРЅРёРµ РїРѕ СѓРјРѕР»С‡Р°РЅРёСЋ.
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
