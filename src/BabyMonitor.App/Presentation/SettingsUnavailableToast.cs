using Android.Content;
using Android.Widget;

namespace BabyMonitor.App.Presentation;

/// <summary>
/// Длительное уведомление «Настройки недоступны» для случаев, когда системный экран настроек
/// не удалось открыть на устройстве.
/// </summary>
internal static class SettingsUnavailableToast
{
    /// <summary>
    /// Показывает пользователю сообщение о недоступности системного экрана настроек.
    /// </summary>
    /// <param name="context">Android context текущего экрана.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> равен null.</exception>
    public static void Show(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Toast.MakeText(context, Resource.String.monitoring_settings_unavailable, ToastLength.Long)?.Show();
    }
}
