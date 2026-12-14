using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Application.Diagnostics;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Diagnostics;

/// <summary>
/// Текстовый отчёт диагностики для кнопки «Скопировать диагностику»:
/// роль, версия, состояние, счётчик устройств, ошибка, health и телеметрия в человекочитаемом виде.
/// </summary>
public sealed class DiagnosticsReportBuilderTests
{
    private static readonly TimeSpan Uptime = TimeSpan.FromSeconds(3661);

    private static ForegroundSessionSnapshot RunningForeground(
        DeviceRole role = DeviceRole.Child,
        MediaSessionSnapshot? media = null) =>
        new(role, MonitoringForegroundState.Running, error: null, media);

    private static MediaSessionSnapshot HealthyMedia(
        DeviceRole role = DeviceRole.Child,
        string? peerFingerprintShort = "abcdef12",
        MediaSessionTelemetry? telemetry = null,
        Error? error = null,
        SessionHealth? health = null) =>
        new(
            role,
            error is null ? MediaSessionState.MediaFlowing : MediaSessionState.Failed,
            error,
            peerFingerprintShort,
            health ?? new SessionHealth(SessionChannelState.Connected, AudioFlowState.Flowing, true, false),
            sessionId: "sess-1",
            telemetry);

    [Fact]
    public void Build_Содержит_Роль_Состояние_Версию_И_Счётчик_Устройств()
    {
        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(DeviceRole.Child),
            trustedDeviceCount: 2,
            appVersion: "0.3.0");

        Assert.Contains("Радионяня — диагностика", report);
        Assert.Contains("Версия: 0.3.0", report);
        Assert.Contains("Роль: Child", report);
        Assert.Contains("Foreground: Running", report);
        Assert.Contains("Доверенных устройств: 2", report);
    }

    [Fact]
    public void Build_Без_Foreground_Не_Падает_И_Содержит_Нет_И_н_д()
    {
        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            foreground: null,
            trustedDeviceCount: 0,
            appVersion: "0.3.0");

        Assert.Contains("Роль: Parent", report);
        Assert.Contains("Foreground: нет", report);
        Assert.Contains("Media: нет", report);
        Assert.Contains("Ошибка: нет", report);
        Assert.Contains("Health: н/д", report);
        Assert.Contains("Телеметрия: н/д", report);
        Assert.Contains("Доверенных устройств: 0", report);
    }

    [Fact]
    public void Build_Содержит_Код_И_Сообщение_Ошибки()
    {
        var error = new Error("media.ice_failed", "Не удалось установить соединение.");
        var media = HealthyMedia(error: error, peerFingerprintShort: null);

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(DeviceRole.Child, media),
            trustedDeviceCount: 1,
            appVersion: "0.3.0");

        Assert.Contains("Ошибка: media.ice_failed: Не удалось установить соединение.", report);
    }

    [Fact]
    public void Build_Содержит_Телеметрию_Счётчики_И_Uptime()
    {
        var telemetry = new MediaSessionTelemetry(
            sentFrames: 10,
            receivedFrames: 20,
            reconnectAttempts: 3,
            uptime: Uptime);
        var media = HealthyMedia(telemetry: telemetry);

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(DeviceRole.Child, media),
            trustedDeviceCount: 0,
            appVersion: "0.3.0");

        Assert.Contains("Телеметрия:", report);
        Assert.Contains("sent=10", report);
        Assert.Contains("received=20", report);
        Assert.Contains("reconnect=3", report);
        Assert.Contains("uptime=01:01:01", report);
    }

    [Fact]
    public void Build_Не_Содержит_Короткий_Fingerprint_Peer()
    {
        var media = HealthyMedia(peerFingerprintShort: "abcdef12");

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(DeviceRole.Child, media),
            trustedDeviceCount: 1,
            appVersion: "0.3.0");

        Assert.DoesNotContain("abcdef12", report);
    }

    [Fact]
    public void Build_Отрицательное_Число_Доверенных_Устройств_Бросает_ArgumentOutOfRange()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => DiagnosticsReportBuilder.Build(
                DeviceRole.Child,
                RunningForeground(),
                trustedDeviceCount: -1,
                appVersion: "0.3.0"));
    }

    [Fact]
    public void Build_Пустая_Версия_Приложения_Бросает_ArgumentException()
    {
        Assert.Throws<ArgumentException>(
            () => DiagnosticsReportBuilder.Build(
                DeviceRole.Child,
                RunningForeground(),
                trustedDeviceCount: 0,
                appVersion: "  "));
    }
}
