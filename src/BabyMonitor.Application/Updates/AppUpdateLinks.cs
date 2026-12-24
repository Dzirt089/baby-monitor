namespace BabyMonitor.Application.Updates;

/// <summary>
/// Внешние ссылки приложения, которые используются UI без привязки к конкретному экрану:
/// страница последнего релиза для окна «О программе» и шаринга.
/// </summary>
public static class AppUpdateLinks
{
    /// <summary>
    /// Абсолютный https-адрес страницы последнего релиза репозитория GitHub (без хвостового слэша).
    /// </summary>
    public const string LatestReleasePageUrl =
        "https://github.com/Dzirt089/baby-monitor/releases/latest";
}
