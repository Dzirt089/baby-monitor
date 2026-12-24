namespace BabyMonitor.Application.Diagnostics;

/// <summary>
/// Безопасные для отчёта поддержки сведения об окружении устройства: модель, версия Android/API
/// и тип сборки. Не содержит идентификаторов устройства, IP, fingerprint и аудиоданных.
/// </summary>
public sealed class DiagnosticsEnvironment
{
    /// <summary>Создаёт сведения об окружении для отчёта диагностики.</summary>
    /// <param name="deviceModel">Модель устройства; пустая строка трактуется как отсутствие данных.</param>
    /// <param name="androidVersion">Версия Android; пустая строка трактуется как отсутствие данных.</param>
    /// <param name="apiLevel">API level Android; неположительное значение трактуется как отсутствие данных.</param>
    /// <param name="buildType">Тип сборки (например, release/debug); пустая строка трактуется как отсутствие данных.</param>
    public DiagnosticsEnvironment(
        string? deviceModel,
        string? androidVersion,
        int? apiLevel,
        string? buildType)
    {
        DeviceModel = Normalize(deviceModel);
        AndroidVersion = Normalize(androidVersion);
        ApiLevel = apiLevel is > 0 ? apiLevel : null;
        BuildType = Normalize(buildType);
    }

    /// <summary>Модель устройства либо <see langword="null"/>.</summary>
    public string? DeviceModel { get; }

    /// <summary>Версия Android либо <see langword="null"/>.</summary>
    public string? AndroidVersion { get; }

    /// <summary>API level Android либо <see langword="null"/>.</summary>
    public int? ApiLevel { get; }

    /// <summary>Тип сборки либо <see langword="null"/>.</summary>
    public string? BuildType { get; }

    private static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
