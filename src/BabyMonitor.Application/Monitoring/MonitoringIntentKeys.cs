namespace BabyMonitor.Application.Monitoring;

/// <summary>
/// Единые ключи intent-extra для экрана мониторинга. Одна константа для
/// <c>MonitoringActivity.ExtraRole</c> и contentIntent постоянного уведомления сервиса, чтобы
/// Platform.Android (без ссылки на App) открывал активную сессию с нужной ролью (F19).
/// </summary>
public static class MonitoringIntentKeys
{
    /// <summary>Intent extra с ролью (Child/Parent).</summary>
    public const string Role = "babymonitor.role";

    /// <summary>Action открытия экрана активной monitoring-сессии из уведомления.</summary>
    public const string OpenMonitoringAction = "babymonitor.action.OPEN_MONITORING";
}
