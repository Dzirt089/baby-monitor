using Android.Content;

namespace BabyMonitor.App.Composition;

/// <summary>
/// Режим оформления приложения: системный, светлая или тёмная тема. Значения сохраняются
/// латиницей (system/light/dark) в приватных SharedPreferences и не содержат персональных данных.
/// </summary>
public enum ThemeMode
{
    /// <summary>Как в системе (значение по умолчанию).</summary>
    System,

    /// <summary>Светлая тема.</summary>
    Light,

    /// <summary>Тёмная тема.</summary>
    Dark,
}

/// <summary>
/// Хранилище выбранного режима темы в приватных SharedPreferences приложения; чтение
/// неизвестного значения всегда даёт <see cref="ThemeMode.System"/>, чтобы экран не падал
/// на битом флаге.
/// </summary>
public static class ThemeSettingsStore
{
    internal const string PreferencesName = "babymonitor_ui";
    internal const string ThemeKey = "theme_mode";

    private const string SystemValue = "system";
    private const string LightValue = "light";
    private const string DarkValue = "dark";

    /// <summary>
    /// Читает сохранённый режим темы. Пустое/неизвестное значение или ошибка чтения
    /// дают <see cref="ThemeMode.System"/> (системный режим).
    /// </summary>
    /// <param name="context">Android context приложения.</param>
    public static ThemeMode GetMode(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string? stored;
        try
        {
            var _preferences = context.GetSharedPreferences(PreferencesName, FileCreationMode.Private);
            stored = _preferences?.GetString(ThemeKey, SystemValue);
        }
        catch (Java.Lang.ClassCastException)
        {
            // Ключ мог быть записан другим типом (ручная правка/старая версия) — безопасный дефолт.
            return ThemeMode.System;
        }

        return stored switch
        {
            LightValue => ThemeMode.Light,
            DarkValue => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
    }

    /// <summary>Сохраняет выбранный режим темы в SharedPreferences.</summary>
    /// <param name="context">Android context приложения.</param>
    /// <param name="mode">Новый режим темы.</param>
    public static void SetMode(Context context, ThemeMode mode)
    {
        ArgumentNullException.ThrowIfNull(context);

        var _preferences = context.GetSharedPreferences(PreferencesName, FileCreationMode.Private);
        var editor = _preferences?.Edit();
        if (editor is null)
        {
            return;
        }

        var value = mode switch
        {
            ThemeMode.Light => LightValue,
            ThemeMode.Dark => DarkValue,
            _ => SystemValue,
        };

        editor.PutString(ThemeKey, value);
        editor.Apply();
    }
}
