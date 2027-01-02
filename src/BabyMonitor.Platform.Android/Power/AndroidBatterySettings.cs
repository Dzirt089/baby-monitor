using System.Runtime.Versioning;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using Android.Util;

namespace BabyMonitor.Platform.Android.Power;

/// <summary>
/// Платформенный адаптер настроек батареи: проверка ограничений фоновой работы и переходы
/// в системные и OEM-экраны разрешений без новых разрешений манифеста и без resolveActivity.
/// Явные component-intent запускаются по try/catch (рекомендация Android); при отсутствии
/// OEM-экрана используется fallback на сведения о приложении. Состояние OEM-переключателей
/// «Автозагрузка»/«Косвенный запуск» публичного API не имеет — адаптер только открывает
/// соответствующие экраны.
/// </summary>
public static class AndroidBatterySettings
{
    private const string LogTag = "BabyMonitor.Battery";
    private const int BackgroundRestrictionMinApiLevel = 28;
    private const string PackageUriScheme = "package:";

    /// <summary>
    /// Известные OEM-экраны автозагрузки: пакет, activity и признак того, что экран относится
    /// к «косвенному запуску» Huawei/Honor. Официальной гарантии компонентов нет — на каждом
    /// устройстве запуск проверяется try/catch с переходом к следующему кандидату.
    /// </summary>
    private static readonly OemComponent[] OemAutostartComponents =
    [
        new(
            "com.huawei.systemmanager",
            "com.huawei.systemmanager.startupmgr.ui.StartupNormalAppListActivity",
            SupportsSecondaryLaunch: true),
        new(
            "com.huawei.systemmanager",
            "com.huawei.systemmanager.appcontrol.activity.StartupAppControlActivity",
            SupportsSecondaryLaunch: true),
        new(
            "com.huawei.systemmanager",
            "com.huawei.systemmanager.optimize.process.ProtectActivity",
            SupportsSecondaryLaunch: false),
        new(
            "com.hihonor.systemmanager",
            "com.hihonor.systemmanager.startupmgr.ui.StartupNormalAppListActivity",
            SupportsSecondaryLaunch: true),
        new(
            "com.miui.securitycenter",
            "com.miui.permcenter.autostart.AutoStartManagementActivity",
            SupportsSecondaryLaunch: false),
        new(
            "com.samsung.android.lool",
            "com.samsung.android.sm.battery.ui.BatteryActivity",
            SupportsSecondaryLaunch: false),
        new(
            "com.samsung.android.lool",
            "com.samsung.android.sm.ui.battery.BatteryActivity",
            SupportsSecondaryLaunch: false),
        new(
            "com.samsung.android.lool",
            "com.samsung.android.sm.battery.ui.usage.CheckableAppListActivity",
            SupportsSecondaryLaunch: false),
        new(
            "com.coloros.safecenter",
            "com.coloros.safecenter.permission.startup.StartupAppListActivity",
            SupportsSecondaryLaunch: false),
        new(
            "com.coloros.safecenter",
            "com.coloros.safecenter.startupapp.StartupAppListActivity",
            SupportsSecondaryLaunch: false),
        new(
            "com.oppo.safe",
            "com.oppo.safe.permission.startup.StartupAppListActivity",
            SupportsSecondaryLaunch: false),
        new(
            "com.oneplus.security",
            "com.oneplus.security.chainlaunch.view.ChainLaunchAppListActivity",
            SupportsSecondaryLaunch: false),
        new(
            "com.oplus.safecenter",
            "com.oplus.safecenter.startupapp.view.StartupAppListActivity",
            SupportsSecondaryLaunch: false),
        new(
            "com.iqoo.secure",
            "com.iqoo.secure.ui.phoneoptimize.AddWhiteListActivity",
            SupportsSecondaryLaunch: false),
        new(
            "com.iqoo.secure",
            "com.iqoo.secure.ui.phoneoptimize.BgStartUpManager",
            SupportsSecondaryLaunch: false),
        new(
            "com.vivo.permissionmanager",
            "com.vivo.permissionmanager.activity.BgStartUpManagerActivity",
            SupportsSecondaryLaunch: false),
    ];

    /// <summary>
    /// True, если система не оптимизирует батарею приложения (пользователь разрешил работу в фоне).
    /// Пустой или отсутствующий <see cref="Context.PackageName"/> — состояние не определить, false.
    /// </summary>
    /// <param name="context">Android context приложения.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> равен null.</exception>
    public static bool IsIgnoringBatteryOptimizations(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var packageName = context.PackageName;
        if (string.IsNullOrWhiteSpace(packageName))
        {
            return false;
        }

        var powerManager = context.GetSystemService(Context.PowerService) as PowerManager;
        return powerManager?.IsIgnoringBatteryOptimizations(packageName) == true;
    }

    /// <summary>
    /// True, если система ограничивает фоновую работу приложения (ActivityManager, API 28+).
    /// На API ниже 28 ограничения нет — false.
    /// </summary>
    /// <param name="context">Android context приложения.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> равен null.</exception>
    public static bool IsBackgroundRestricted(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!OperatingSystem.IsAndroidVersionAtLeast(BackgroundRestrictionMinApiLevel))
        {
            return false;
        }

#pragma warning disable CA1416 // Guard OperatingSystem.IsAndroidVersionAtLeast(28) выполнен выше; анализатор не сворачивает константу.
        return IsBackgroundRestrictedApi28(context);
#pragma warning restore CA1416
    }

    /// <summary>
    /// Открывает системный экран отключения оптимизации батареи, а при его отсутствии —
    /// сведения о приложении.
    /// </summary>
    /// <param name="activity">Текущая Activity для запуска системного экрана.</param>
    /// <returns>True, если удалось открыть один из системных экранов.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="activity"/> равен null.</exception>
    public static bool TryOpenBatteryOptimizationSettings(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        if (TryStartActivity(activity, new Intent(Settings.ActionIgnoreBatteryOptimizationSettings)))
        {
            return true;
        }

        return TryOpenApplicationDetails(activity);
    }

    /// <summary>
    /// Открывает системные сведения о приложении (карточку приложения).
    /// Используется как fallback и как самостоятельный переход.
    /// </summary>
    /// <param name="activity">Текущая Activity для запуска системного экрана.</param>
    /// <returns>True, если удалось открыть экран сведений о приложении.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="activity"/> равен null.</exception>
    public static bool TryOpenApplicationDetails(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        var packageName = activity.PackageName;
        var intent = string.IsNullOrWhiteSpace(packageName)
            ? new Intent(Settings.ActionApplicationDetailsSettings)
            : new Intent(
                Settings.ActionApplicationDetailsSettings,
                global::Android.Net.Uri.Parse(PackageUriScheme + packageName));
        return TryStartActivity(activity, intent);
    }

    /// <summary>
    /// Перебирает известные OEM-экраны автозагрузки и открывает первый доступный.
    /// Если ни один компонент не запустился, открывает сведения о приложении.
    /// </summary>
    /// <param name="activity">Текущая Activity для запуска OEM-экрана.</param>
    /// <returns>True, если удалось открыть OEM-экран или fallback.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="activity"/> равен null.</exception>
    public static bool TryOpenAutostartSettings(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        foreach (var component in OemAutostartComponents)
        {
            if (TryStartComponent(activity, component))
            {
                return true;
            }
        }

        return TryOpenApplicationDetails(activity);
    }

    /// <summary>
    /// Открывает OEM-экран «косвенного запуска» Huawei/Honor с fallback на сведения о приложении.
    /// </summary>
    /// <param name="activity">Текущая Activity для запуска OEM-экрана.</param>
    /// <returns>True, если удалось открыть OEM-экран или fallback.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="activity"/> равен null.</exception>
    public static bool TryOpenSecondaryLaunchSettings(Activity activity)
    {
        ArgumentNullException.ThrowIfNull(activity);
        foreach (var component in OemAutostartComponents)
        {
            if (!component.SupportsSecondaryLaunch)
            {
                continue;
            }

            if (TryStartComponent(activity, component))
            {
                return true;
            }
        }

        return TryOpenApplicationDetails(activity);
    }

    [SupportedOSPlatform("android28.0")]
    private static bool IsBackgroundRestrictedApi28(Context context)
    {
        var activityManager = context.GetSystemService(Context.ActivityService) as ActivityManager;
        return activityManager?.IsBackgroundRestricted == true;
    }

    private static bool TryStartComponent(Activity activity, OemComponent component)
    {
        var intent = new Intent();
        intent.SetComponent(new ComponentName(component.PackageName, component.ClassName));
        return TryStartActivity(activity, intent);
    }

    /// <summary>
    /// Запускает системный экран в текущей задаче; ожидаемые ошибки отсутствующего/запрещённого
    /// компонента перехватываются на границе адаптера и логируются на уровне Debug только типом
    /// исключения. Прочие ошибки не маскируются.
    /// </summary>
    private static bool TryStartActivity(Activity activity, Intent intent)
    {
        try
        {
            activity.StartActivity(intent);
            return true;
        }
        catch (ActivityNotFoundException exception)
        {
            Log.Debug(LogTag, "Settings screen unavailable: " + exception.GetType().Name);
            return false;
        }
        catch (Java.Lang.SecurityException exception)
        {
            Log.Debug(LogTag, "Settings screen access denied: " + exception.GetType().Name);
            return false;
        }
    }

    private readonly record struct OemComponent(string PackageName, string ClassName, bool SupportsSecondaryLaunch);
}
