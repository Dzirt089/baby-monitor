using Android.Content;

namespace BabyMonitor.App.Composition;

/// <summary>
/// Локальный флаг показа мастера настройки батареи при первом запуске. Хранится только в
/// приватных SharedPreferences приложения и не содержит персональных данных.
/// </summary>
public static class BatterySetupSettingsStore
{
    internal const string PreferencesName = "babymonitor_ui";
    internal const string SeenKey = "battery_setup_seen";

    /// <summary>
    /// Возвращает true, если мастер настройки батареи уже был показан и завершён/пропущен.
    /// Чтение не меняет флаг; ошибка типа значения даёт false, как будто мастер не пройден.
    /// </summary>
    /// <param name="context">Android context приложения.</param>
    public static bool IsSeen(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var preferences = context.GetSharedPreferences(PreferencesName, FileCreationMode.Private);
        if (preferences is null)
        {
            return false;
        }

        try
        {
            return preferences.GetBoolean(SeenKey, false);
        }
        catch (Java.Lang.ClassCastException)
        {
            // Ключ мог быть записан другим типом (ручная правка/старая версия) — считаем не пройденным.
            return false;
        }
    }

    /// <summary>Помечает мастер настройки батареи пройденным/пропущенным.</summary>
    /// <param name="context">Android context приложения.</param>
    public static void MarkSeen(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var preferences = context.GetSharedPreferences(PreferencesName, FileCreationMode.Private);
        var editor = preferences?.Edit();
        if (editor is null)
        {
            return;
        }

        editor.PutBoolean(SeenKey, true);
        editor.Apply();
    }
}
