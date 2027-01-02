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
    /// Возвращает true, если обучение ещё не было завершено/пропущено. Флаг <c>tutorial_seen</c>
    /// не ставится здесь: он записывается только после фактического показа через
    /// <see cref="MarkSeen"/>, чтобы убийство процесса на старте не теряло обучение.
    /// </summary>
    public static bool TryConsumeFirstRun(Context context)
    {
        var preferences = context.GetSharedPreferences(PreferencesName, FileCreationMode.Private);
        return preferences is not null && !preferences.GetBoolean(SeenKey, false);
    }

    /// <summary>
    /// Возвращает true, если обучение уже было завершено/пропущено. В отличие от
    /// <see cref="TryConsumeFirstRun"/> только читает флаг и никогда его не меняет.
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

    /// <summary>Помечает обучение пройденным/пропущенным после его фактического показа.</summary>
    /// <param name="context">Android context приложения.</param>
    public static void MarkSeen(Context context)
    {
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
