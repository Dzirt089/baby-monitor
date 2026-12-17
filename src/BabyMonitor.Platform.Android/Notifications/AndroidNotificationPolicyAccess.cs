using System.Runtime.Versioning;
using Android.App;
using Android.Content;
using Android.Provider;
using Android.Util;

namespace BabyMonitor.Platform.Android.Notifications;

/// <summary>
/// Доступ к политике уведомлений (Do Not Disturb) для канала тревоги Parent.
/// Только при выданном пользователем доступе канал может обходить DND (SetBypassDnd).
/// Вспомогательное действие: отказ доступа не роняет foreground service — alarm деградирует
/// до high-importance уведомления (fallback создаётся в create-канале).
/// </summary>
public sealed class AndroidNotificationPolicyAccess
{
    private const string LogTag = "BabyMonitor.Dnd";
    private const int NotificationPolicyMinApiLevel = 23;

    private readonly Context _context;
    private readonly NotificationManager? _manager;

    /// <summary>Создаёт адаптер доступа к политике уведомлений.</summary>
    /// <param name="context">Android context приложения.</param>
    public AndroidNotificationPolicyAccess(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _manager = (NotificationManager?)context.GetSystemService(Context.NotificationService);
    }

    /// <summary>
    /// True, если системный NotificationManager подтверждает выдачу доступа к политике
    /// уведомлений (NotificationPolicyAccessSettings). На API ниже 23 доступа нет — канал
    /// не сможет обойти DND и полагается на high-importance.
    /// </summary>
    public bool IsGranted()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(NotificationPolicyMinApiLevel))
        {
            return false;
        }

        return IsNotificationPolicyAccessGranted();
    }

    /// <summary>
    /// Открывает системные настройки доступа к политике уведомлений (DND).
    /// На части прошивок этот экран отсутствует — пробуем fallback настройки уведомлений.
    /// </summary>
    public void OpenSettings()
    {
        if (TryStartSettings(BuildSettingsIntent()))
        {
            return;
        }

        if (TryStartSettings(new Intent(Settings.ActionNotificationListenerSettings)))
        {
            return;
        }

        Log.Warn(LogTag, "Notification policy access settings unavailable.");
    }

    /// <summary>Открывает Activity настроек без внешних приложений (service-safe).</summary>
    private bool TryStartSettings(Intent intent)
    {
        intent.AddFlags(ActivityFlags.NewTask);
        try
        {
            _context.StartActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException exception)
        {
            Log.Warn(LogTag, "DND settings screen unavailable: " + exception.GetType().Name);
            return false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Log.Warn(LogTag, "DND settings screen failed: " + exception.GetType().Name);
            return false;
        }
    }

    private static Intent BuildSettingsIntent() =>
        new(Settings.ActionNotificationPolicyAccessSettings);

    [SupportedOSPlatform("android23.0")]
    private bool IsNotificationPolicyAccessGranted() =>
        _manager?.IsNotificationPolicyAccessGranted == true;
}