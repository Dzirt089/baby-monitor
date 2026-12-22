using BabyMonitor.Application.Updates;

namespace BabyMonitor.Infrastructure.Updates;

/// <summary>
/// Общие лимиты и политика безопасности канала автообновления (009, ADR-0012): максимальный размер
/// APK, таймаут потоковой загрузки и allowlist финальных HTTPS-хостов после redirect-цепочки.
/// Лимиты полей манифеста живут в <see cref="AppUpdateManifestValidator"/>.
/// </summary>
public static class UpdateLimits
{
    /// <summary>Максимальный допустимый размер APK-обновления (200 MiB).</summary>
    public const long MaxApkSizeBytes = AppUpdateManifestValidator.MaxApkSizeBytes;

    /// <summary>
    /// Максимальная длительность потоковой загрузки APK: HttpClient.Timeout не действует на чтение
    /// уже полученного потока, поэтому нужен собственный bounded timeout.
    /// </summary>
    internal static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Точный allowlist хостов, допустимых для финального ответа после redirect (без suffix-эвристик):
    /// GitHub Releases и его asset-CDN. Схема обязана быть HTTPS.
    /// </summary>
    private static readonly string[] AllowedFinalHosts =
    [
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com"
    ];

    /// <summary>
    /// Проверяет финальный URI ответа после redirect-цепочки: только HTTPS и точный allowlist
    /// GitHub-хостов. Защита от downgrade/подмены redirect на cleartext или чужой хост.
    /// </summary>
    internal static bool IsAllowedFinalUri(Uri? finalUri) =>
        finalUri is not null
        && string.Equals(finalUri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
        && AllowedFinalHosts.Contains(finalUri.Host, StringComparer.OrdinalIgnoreCase);

    /// <summary>Идемпотентная отмена по таймеру, безопасная для уже освобождённого CTS.</summary>
    internal static void CancelOnTimeout(CancellationTokenSource timeoutCts)
    {
        try
        {
            timeoutCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Операция уже завершена и CTS освобождён: таймер опоздал, отмена не нужна.
        }
    }
}
