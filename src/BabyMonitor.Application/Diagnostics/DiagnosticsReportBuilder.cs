using System.Globalization;
using System.Text;
using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Diagnostics;

/// <summary>
/// Собирает человекочитаемый текст диагностики для кнопки «Скопировать диагностику»:
/// роль, версия, состояние foreground/media, число доверенных устройств, ошибка, health и
/// телеметрия. Чистая функция без платформенных типов, поэтому проверяется юнит-тестом.
/// В отчёт намеренно не попадают fingerprint peer, IP, sessionId, аудиоданные и секреты:
/// такой текст уходит в переписку с поддержкой, и лишние данные там опаснее, чем полезны.
/// </summary>
public static class DiagnosticsReportBuilder
{
    private const string Header = "Радионяня — диагностика";
    private const string Missing = "н/д";
    private const string Absent = "нет";

    /// <summary>
    /// Строит многострочный отчёт диагностики.
    /// </summary>
    /// <param name="role">Роль устройства: Child или Parent.</param>
    /// <param name="foreground">Снимок foreground-сессии либо <see langword="null"/>, если сервис не запущен.</param>
    /// <param name="trustedDeviceCount">Число доверенных устройств; не отрицательное.</param>
    /// <param name="appVersion">Версия приложения; не пустая.</param>
    /// <param name="environment">Безопасные сведения об окружении устройства; <see langword="null"/> — «н/д».</param>
    /// <param name="generatedAt">Момент формирования отчёта; выводится в UTC, <see langword="null"/> — «н/д».</param>
    /// <returns>Текст отчёта, разделённый переводами строк.</returns>
    /// <exception cref="ArgumentException">Роль не Child и не Parent или версия пуста.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Число доверенных устройств отрицательно.</exception>
    public static string Build(
        DeviceRole role,
        ForegroundSessionSnapshot? foreground,
        int trustedDeviceCount,
        string appVersion,
        DiagnosticsEnvironment? environment = null,
        DateTimeOffset? generatedAt = null)
    {
        if (role is not (DeviceRole.Child or DeviceRole.Parent))
        {
            throw new ArgumentException("Роль должна быть Child или Parent.", nameof(role));
        }

        ArgumentOutOfRangeException.ThrowIfNegative(trustedDeviceCount);
        ArgumentException.ThrowIfNullOrWhiteSpace(appVersion);

        var media = foreground?.Media;
        var lines = new StringBuilder();
        lines.AppendLine(Header);
        lines.AppendLine("Версия: " + appVersion.Trim());
        lines.AppendLine("Модель устройства: " + FormatEnvironmentValue(environment?.DeviceModel));
        lines.AppendLine("Android: " + FormatAndroid(environment));
        lines.AppendLine("Тип сборки: " + FormatEnvironmentValue(environment?.BuildType));
        lines.AppendLine("Время отчёта: " + FormatReportTime(generatedAt));
        lines.AppendLine("Роль: " + FormatRole(role));
        lines.AppendLine("Foreground: " + (foreground is null ? Absent : foreground.State.ToString()));
        lines.AppendLine("Media: " + (media is null ? Absent : media.State.ToString()));
        lines.AppendLine("Доверенных устройств: " + trustedDeviceCount.ToString(CultureInfo.InvariantCulture));
        lines.AppendLine("Ошибка: " + FormatError(foreground?.Error ?? media?.Error));
        lines.AppendLine("Health: " + FormatHealth(media?.Health));
        AppendCryAi(lines, media?.CryAiDiagnostics);
        AppendChildDeliveryState(lines, role, media);
        lines.Append("Телеметрия: " + FormatTelemetry(media?.Telemetry));

        return lines.ToString();
    }

    /// <summary>
    /// Строки о подтверждённых настройках Child и состоянии ИИ плача Child добавляются только в
    /// отчёт Parent: для Child этих данных нет, а подтверждение настроек показывается лишь после
    /// фактического SettingsAck от Child.
    /// </summary>
    private static void AppendChildDeliveryState(
        StringBuilder lines,
        DeviceRole role,
        MediaSessionSnapshot? media)
    {
        if (role is not DeviceRole.Parent)
        {
            return;
        }

        if (media?.PeerConfirmedSettings is { } settings)
        {
            lines.AppendLine("Настройки Child подтверждены: " + FormatActive(true));
            lines.AppendLine("Пресет Child: " + settings.Sensitivity);
            lines.AppendLine("Автокалибровка Child: " + FormatActive(settings.AutoCalibrate));
            lines.AppendLine("ИИ плача Child включён: " + FormatActive(settings.CryAiEnabled));
        }

        if (media?.ChildCryStateReceived == true)
        {
            lines.AppendLine("Плач Child активен: " + FormatActive(media.ChildCryActive));
            lines.AppendLine("Плач Child подтверждён: " + FormatActive(media.ChildCryConfirmed));
        }
        else
        {
            // CryState от Child ещё не получен: «нет» здесь было бы ложным утверждением.
            lines.AppendLine("Плач Child активен: " + Missing);
            lines.AppendLine("Плач Child подтверждён: " + Missing);
        }
    }

    /// <summary>
    /// Строки диагностики ИИ плача добавляются только для Parent-снимка, где они заполнены:
    /// для Child и до первого полученного кадра отчёт остаётся прежним.
    /// </summary>
    private static void AppendCryAi(StringBuilder lines, CryAiDiagnostics? cryAi)
    {
        if (cryAi is null)
        {
            return;
        }

        lines.AppendLine("ИИ плача: " + FormatCryAiState(cryAi.State));
        lines.AppendLine("Вероятность плача: " + FormatCryAiProbability(cryAi.LastProbability));
        lines.AppendLine("Плач подтверждён: " + FormatActive(cryAi.CryConfirmed));
    }

    private static string FormatCryAiState(CryAiDiagnosticsState state) => state switch
    {
        CryAiDiagnosticsState.Off => "выключен",
        CryAiDiagnosticsState.WarmingUp => "окно не набрано",
        CryAiDiagnosticsState.Active => "активен",
        CryAiDiagnosticsState.Unavailable => "недоступен (DSP-fallback)",
        _ => Missing,
    };

    private static string FormatCryAiProbability(float? probability) => probability is { } value
        ? value.ToString("F2", CultureInfo.InvariantCulture)
        : Missing;

    /// <summary>
    /// Ошибка живёт либо в foreground-сессии, либо в media-сеансе; показываем первую найденную
    /// как «код: сообщение», чтобы поддержка поняла причину без переписки с пользователем.
    /// </summary>
    private static string FormatError(Error? error) => error is null
        ? Absent
        : UserErrorFormatter.ForDiagnostics(error.Code, error.Message, Missing);

    private static string FormatHealth(SessionHealth? health) => health is null
        ? Missing
        : string.Format(
            CultureInfo.InvariantCulture,
            "control={0}, media={1}, capture={2}, playback={3}",
            health.Control,
            health.Media,
            FormatActive(health.CaptureActive),
            FormatActive(health.PlaybackActive));

    /// <summary>
    /// Uptime считается в целых часах, как на экране диагностики: сеанс длится ночь,
    /// и получасовой сдвиг формата путал бы сравнение двух телефонов.
    /// </summary>
    private static string FormatTelemetry(MediaSessionTelemetry? telemetry)
    {
        if (telemetry is null)
        {
            return Missing;
        }

        var uptime = telemetry.Uptime < TimeSpan.Zero ? TimeSpan.Zero : telemetry.Uptime;
        var uptimeText = string.Format(
            CultureInfo.InvariantCulture,
            "{0:00}:{1:00}:{2:00}",
            (long)uptime.TotalHours,
            uptime.Minutes,
            uptime.Seconds);

        return string.Format(
            CultureInfo.InvariantCulture,
            "sent={0}, received={1}, reconnect={2}, uptime={3}",
            telemetry.SentFrames,
            telemetry.ReceivedFrames,
            telemetry.ReconnectAttempts,
            uptimeText);
    }

    private static string FormatEnvironmentValue(string? value) =>
        string.IsNullOrWhiteSpace(value) ? Missing : value.Trim();

    private static string FormatAndroid(DiagnosticsEnvironment? environment)
    {
        var rawVersion = environment?.AndroidVersion;
        var version = string.IsNullOrWhiteSpace(rawVersion) ? null : rawVersion.Trim();
        var api = environment?.ApiLevel is { } apiLevel && apiLevel > 0
            ? apiLevel.ToString(CultureInfo.InvariantCulture)
            : null;
        if (version is null && api is null)
        {
            return Missing;
        }

        if (api is null)
        {
            return version!;
        }

        return version is null ? "API " + api : version + " (API " + api + ")";
    }

    private static string FormatReportTime(DateTimeOffset? generatedAt) =>
        generatedAt is { } value
            ? value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)
            : Missing;

    private static string FormatActive(bool active) => active ? "да" : "нет";

    private static string FormatRole(DeviceRole role) => role is DeviceRole.Child ? "Ребёнок" : "Родитель";
}
