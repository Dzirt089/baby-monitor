using BabyMonitor.App.Presentation;
using BabyMonitor.Platform.Android.ForegroundServices;
using BabyMonitor.Platform.Android.Permissions;

namespace BabyMonitor.App.Composition;

/// <summary>
/// Создаёт per-Activity host foreground-сессии единообразно для экранов, которым нужно читать
/// активную сессию (например, UpdateActivity запрещает установку во время мониторинга).
/// </summary>
internal static class ForegroundSessionHostFactory
{
    /// <summary>Создаёт Android-адаптер foreground-сессии для Activity.</summary>
    /// <param name="activity">Activity (host разрешений и видимости).</param>
    public static AndroidForegroundSessionHost Create(PermissionActivity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        return new AndroidForegroundSessionHost(
            activity,
            new AndroidNotificationPermission(activity, activity),
            new AndroidMicrophonePermission(activity, activity),
            new AndroidLocalNetworkPermission(activity, activity),
            activity);
    }
}
