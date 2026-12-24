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
    private const int FullScreenIntentMinApiLevel = 34;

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
    /// <returns>True, если удалось открыть один из системных экранов.</returns>
    public bool OpenSettings()
    {
        if (TryStartSettings(BuildSettingsIntent()))
        {
            return true;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            if (TryStartSettings(BuildAppNotificationSettingsIntent()))
            {
                return true;
            }
        }

        if (TryStartSettings(BuildAppDetailsIntent()))
        {
            return true;
        }

        Log.Warn(LogTag, "Notification policy access settings unavailable.");
        return false;
    }

    /// <summary>
    /// True, если приложению разрешён полноэкранный intent тревоги. На API ниже 34 доступ
    /// не требуется (permission объявлен в манифесте) — true. На Android 14+ (API 34+)
    /// USE_FULL_SCREEN_INTENT — special access: по умолчанию не выдан, проверяем
    /// NotificationManager.CanUseFullScreenIntent без падения при отсутствии менеджера.
    /// </summary>
    public bool CanUseFullScreenIntent()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(FullScreenIntentMinApiLevel))
        {
            return true;
        }

        return _manager is not null && CanUseFullScreenIntentApi34();
    }

    /// <summary>
    /// Открывает системные настройки доступа к полноэкранным уведомлениям (API 34+).
    /// На части прошивок экран отсутствует — fallback на карточку приложения,
    /// при неудаче — Log.Warn, без исключения к вызывающему.
    /// </summary>
    /// <returns>True, если удалось открыть системный экран.</returns>
    public bool OpenFullScreenIntentSettings()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(FullScreenIntentMinApiLevel)
            && TryOpenFullScreenSettingsApi34())
        {
            return true;
        }

        return OpenFullScreenIntentSettingsFallback();
    }

#pragma warning disable CA1416 // Оба вызова строго под guard OperatingSystem.IsAndroidVersionAtLeast(34).
    private bool CanUseFullScreenIntentApi34() =>
        _manager?.CanUseFullScreenIntent() == true;

    private bool TryOpenFullScreenSettingsApi34() =>
        TryStartSettings(new Intent(Settings.ActionManageAppUseFullScreenIntent));
#pragma warning restore CA1416

    private bool OpenFullScreenIntentSettingsFallback()
    {
        if (TryStartSettings(BuildAppDetailsIntent()))
        {
            return true;
        }

        Log.Warn(LogTag, "Full-screen intent settings unavailable.");
        return false;
    }

    [SupportedOSPlatform("android26.0")]
    private Intent BuildAppNotificationSettingsIntent()
    {
        var intent = new Intent(Settings.ActionAppNotificationSettings);
        var packageName = _context.PackageName;
        if (!string.IsNullOrWhiteSpace(packageName))
        {
            intent.PutExtra(Settings.ExtraAppPackage, packageName);
        }

        return intent;
    }

    private Intent BuildAppDetailsIntent()
    {
        var packageName = _context.PackageName;
        if (string.IsNullOrWhiteSpace(packageName))
        {
            return new Intent(Settings.ActionApplicationDetailsSettings);
        }

        return new Intent(Settings.ActionApplicationDetailsSettings, global::Android.Net.Uri.Parse("package:" + packageName));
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
