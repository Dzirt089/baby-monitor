using Android.Content;

namespace BabyMonitor.App.Composition;

/// <summary>
/// Локальный флаг первого запуска обучения. Хранится только в приватных SharedPreferences
/// приложения и не содержит персональных данных.
/// </summary>
public static class TutorialSettingsStore
{
    internal const string PreferencesName = "babymonitor_ui";
    internal const string SeenKey = "tutorial_seen";

    /// <summary>
    /// Возвращает true один раз при первом запуске: помечает обучение показанным и сообщает,
    /// что экран обучения нужно открыть автоматически.
    /// </summary>
    public static bool TryConsumeFirstRun(Context context)
    {
        var preferences = context.GetSharedPreferences(PreferencesName, FileCreationMode.Private);
        if (preferences is null || preferences.GetBoolean(SeenKey, false))
        {
            return false;
        }

        var editor = preferences.Edit();
        if (editor is null)
        {
            return false;
        }

        editor.PutBoolean(SeenKey, true);
        editor.Apply();
        return true;
    }
}
