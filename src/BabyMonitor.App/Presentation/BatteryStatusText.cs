using Android.Content;
using BabyMonitor.Platform.Android.Power;

namespace BabyMonitor.App.Presentation;

/// <summary>
/// Единый маппинг состояния оптимизации батареи в строковый ресурс для экрана настроек и
/// мастера первого запуска: пустой PackageName — «не удалось определить», затем проверка
/// игнорирования оптимизации и фонового ограничения (API 28+).
/// </summary>
internal static class BatteryStatusText
{
    /// <summary>
    /// Возвращает идентификатор строкового ресурса статуса батареи для текущего контекста.
    /// </summary>
    /// <param name="context">Android context приложения.</param>
    /// <returns>Идентификатор строки <c>settings_battery_status_*</c>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> равен null.</exception>
    public static int GetResId(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrEmpty(context.PackageName))
        {
            return Resource.String.settings_battery_status_unknown;
        }

        if (!AndroidBatterySettings.IsIgnoringBatteryOptimizations(context))
        {
            return Resource.String.settings_battery_status_optimized;
        }

        return AndroidBatterySettings.IsBackgroundRestricted(context)
            ? Resource.String.settings_battery_status_restricted
            : Resource.String.settings_battery_status_allowed;
    }
}
