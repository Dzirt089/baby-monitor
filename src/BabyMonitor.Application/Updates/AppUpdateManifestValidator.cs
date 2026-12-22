using BabyMonitor.Application.Results;

namespace BabyMonitor.Application.Updates;

/// <summary>
/// Общий валидатор манифеста обновления (009, ADR-0012): диапазон versionCode, лимиты строк,
/// безопасное имя APK-ассета, SHA-256 и размер. Используется source-ом и downloader-ом до сети.
/// </summary>
public static class AppUpdateManifestValidator
{
    /// <summary>Поддерживаемая версия схемы манифеста.</summary>
    public const int SupportedSchemaVersion = 1;

    /// <summary>Минимальный допустимый versionCode.</summary>
    public const int MinVersionCode = 1;

    /// <summary>Максимальный допустимый versionCode (предел Android/Play).</summary>
    public const int MaxVersionCode = 2_100_000_000;

    /// <summary>Максимальная длина versionName.</summary>
    public const int MaxVersionNameLength = 64;

    /// <summary>Максимальная длина packageId.</summary>
    public const int MaxPackageIdLength = 255;

    /// <summary>Максимальная длина release notes.</summary>
    public const int MaxNotesLength = 4000;

    /// <summary>Максимальная длина имени APK-ассета (защита от патологических/слишком длинных путей).</summary>
    public const int MaxApkAssetNameLength = 200;

    /// <summary>Длина hex-представления SHA-256.</summary>
    public const int Sha256HexLength = 64;

    /// <summary>Максимальный допустимый размер APK-обновления (200 MiB).</summary>
    public const long MaxApkSizeBytes = 200L * 1024 * 1024;

    /// <summary>Проверяет versionCode в допустимом диапазоне Android/Play.</summary>
    /// <param name="versionCode">Код версии из манифеста.</param>
    /// <returns><see langword="true"/>, если значение в диапазоне 1..2 100 000 000.</returns>
    public static bool IsValidVersionCode(int versionCode) =>
        versionCode is >= MinVersionCode and <= MaxVersionCode;

    /// <summary>Проверяет SHA-256 в hex (допускается верхний регистр).</summary>
    /// <param name="value">Строка SHA-256.</param>
    /// <returns><see langword="true"/>, если строка состоит из 64 hex-символов.</returns>
    public static bool IsValidSha256(string? value)
    {
        if (value is null || value.Length != Sha256HexLength)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Проверяет имя APK-ассета: только имя файла .apk без пути/traversal и control-символов.</summary>
    /// <param name="value">Имя ассета из манифеста.</param>
    /// <returns><see langword="true"/>, если имя безопасно и допустимой длины.</returns>
    public static bool IsSafeApkAssetName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || value.Length > MaxApkAssetNameLength
            || value.Length <= ".apk".Length
            || value.Contains('/', StringComparison.Ordinal)
            || value.Contains('\\', StringComparison.Ordinal)
            || value.Contains("..", StringComparison.Ordinal)
            || !value.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Валидирует модель манифеста целиком. Возвращает типизированную ошибку invalid_manifest
    /// либо <see langword="null"/>, если манифест корректен.
    /// </summary>
    /// <param name="manifest">Манифест обновления.</param>
    /// <returns>Ошибка <see cref="AppUpdateErrorCodes.InvalidManifest"/> либо <see langword="null"/>.</returns>
    public static Error? Validate(AppUpdateManifest? manifest)
    {
        if (manifest is null
            || manifest.SchemaVersion != SupportedSchemaVersion
            || !IsValidVersionCode(manifest.VersionCode)
            || !IsValidText(manifest.PackageId, MaxPackageIdLength)
            || !IsValidText(manifest.VersionName, MaxVersionNameLength)
            || !IsValidNotes(manifest.Notes)
            || !IsValidSha256(manifest.Sha256)
            || manifest.SizeBytes <= 0
            || manifest.SizeBytes > MaxApkSizeBytes
            || !IsSafeApkAssetName(manifest.ApkAssetName))
        {
            return new Error(
                AppUpdateErrorCodes.InvalidManifest,
                "Манифест обновления некорректен.");
        }

        return null;
    }

    private static bool IsValidText(string? value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength;

    private static bool IsValidNotes(string? value) => value is null || value.Length <= MaxNotesLength;
}
