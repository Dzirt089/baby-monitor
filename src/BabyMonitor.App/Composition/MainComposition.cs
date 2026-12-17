using BabyMonitor.Application.Monitoring;
using BabyMonitor.Platform.Android.ForegroundServices;
using BabyMonitor.Platform.Android.Permissions;

namespace BabyMonitor.App.Composition;

/// <summary>
/// Composition root главного экрана (per-Activity scope): создаёт Android-адаптер foreground-сессии
/// и Application-модель активной сессии по образцу <see cref="MonitoringComposition"/>; Activity не
/// собирает зависимости сама.
/// </summary>
internal static class MainComposition
{
    public static (AndroidForegroundSessionHost Host, MainScreenModel Model) Create(
        Presentation.PermissionActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        var host = new AndroidForegroundSessionHost(
            activity,
            new AndroidNotificationPermission(activity, activity),
            new AndroidMicrophonePermission(activity, activity),
            new AndroidLocalNetworkPermission(activity, activity),
            activity);
        return (host, new MainScreenModel(host));
    }
}
