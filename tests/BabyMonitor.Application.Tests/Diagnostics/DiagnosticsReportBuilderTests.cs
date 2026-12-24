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
        Assert.Contains("Роль: Ребёнок", report);
        Assert.Contains("Foreground: Running", report);
        Assert.Contains("Доверенных устройств: 2", report);
    }

    [Fact]
    public void Build_Содержит_Поля_Окружения_И_Время_Отчёта()
    {
        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(),
            trustedDeviceCount: 0,
            appVersion: "0.3.0");

        Assert.Contains("Модель устройства:", report);
        Assert.Contains("Android:", report);
        Assert.Contains("Тип сборки:", report);
        Assert.Contains("Время отчёта:", report);
    }

    [Fact]
    public void Build_Без_Окружения_Пишет_н_д_В_Полях_Окружения_И_Времени()
    {
        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(),
            trustedDeviceCount: 0,
            appVersion: "0.3.0");

        Assert.Contains("Модель устройства: н/д", report);
        Assert.Contains("Android: н/д", report);
        Assert.Contains("Тип сборки: н/д", report);
        Assert.Contains("Время отчёта: н/д", report);
    }

    [Fact]
    public void Build_Отображает_Заданное_Окружение_И_Время_В_UTC()
    {
        var environment = new DiagnosticsEnvironment("Pixel 7", "14", 34, "release");
        var generatedAt = new DateTimeOffset(2026, 11, 7, 15, 30, 0, TimeSpan.FromHours(3));

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(),
            trustedDeviceCount: 0,
            appVersion: "0.3.0",
            environment,
            generatedAt);

        Assert.Contains("Модель устройства: Pixel 7", report);
        Assert.Contains("Android: 14 (API 34)", report);
        Assert.Contains("Тип сборки: release", report);
        Assert.Contains("Время отчёта: 2026-11-07 12:30:00 UTC", report);
    }

    [Fact]
    public void Build_Без_Foreground_Не_Падает_И_Содержит_Нет_И_н_д()
    {
        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            foreground: null,
            trustedDeviceCount: 0,
            appVersion: "0.3.0");

        Assert.Contains("Роль: Родитель", report);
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
    public void Build_Содержит_Health_Секцию_C_Control_Media_Capture_Playback()
    {
        var health = new SessionHealth(
            SessionChannelState.Connected,
            AudioFlowState.Flowing,
            captureActive: true,
            playbackActive: false);
        var media = HealthyMedia(health: health);

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(DeviceRole.Child, media),
            trustedDeviceCount: 1,
            appVersion: "0.3.0");

        Assert.Contains("Health: control=Connected, media=Flowing, capture=да, playback=нет", report);
    }

    [Fact]
    public void Build_Health_показывает_нет_для_неактивных_и_да_для_активных_capture_playback()
    {
        var parentHealth = new SessionHealth(
            SessionChannelState.Degraded,
            AudioFlowState.Stalled,
            captureActive: false,
            playbackActive: true);
        var media = new MediaSessionSnapshot(
            DeviceRole.Parent,
            MediaSessionState.Degraded,
            health: parentHealth,
            sessionId: "sess-health-parent");

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            RunningForeground(DeviceRole.Parent, media),
            trustedDeviceCount: 0,
            appVersion: "0.3.0");

        Assert.Contains("Health: control=Degraded, media=Stalled, capture=нет, playback=да", report);
    }

    [Fact]
    public void Build_Без_Health_В_Media_Пишет_н_д()
    {
        var media = new MediaSessionSnapshot(
            DeviceRole.Parent,
            MediaSessionState.Connecting,
            sessionId: "sess-no-health");

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            RunningForeground(DeviceRole.Parent, media),
            trustedDeviceCount: 0,
            appVersion: "0.3.0");

        Assert.Contains("Media: Connecting", report);
        Assert.Contains("Health: н/д", report);
    }

    [Fact]
    public void Build_Приоритет_ошибки_foreground_выше_media()
    {
        var foregroundError = new Error("foreground.microphone_denied", "Нет доступа к микрофону.");
        var mediaError = new Error("media.ice_failed", "Не удалось установить соединение.");
        var media = HealthyMedia(error: mediaError, peerFingerprintShort: null);
        var foreground = new ForegroundSessionSnapshot(
            DeviceRole.Child,
            MonitoringForegroundState.Failed,
            error: foregroundError,
            media: media);

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            foreground,
            trustedDeviceCount: 1,
            appVersion: "0.3.0");

        Assert.Contains("Ошибка: foreground.microphone_denied: Нет доступа к микрофону.", report);
        Assert.DoesNotContain("media.ice_failed", report);
        Assert.DoesNotContain("Не удалось установить соединение.", report);
    }

    [Fact]
    public void Build_Без_ошибки_foreground_показывает_ошибку_media()
    {
        var mediaError = new Error("media.ice_failed", "Не удалось установить соединение.");
        var media = HealthyMedia(error: mediaError, peerFingerprintShort: null);

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(DeviceRole.Child, media),
            trustedDeviceCount: 1,
            appVersion: "0.3.0");

        Assert.Contains("Ошибка: media.ice_failed: Не удалось установить соединение.", report);
    }

    [Fact]
    public void Build_Не_Содержит_SessionId()
    {
        var sessionId = "sess-privacy-0123456789abcdef";
        var media = new MediaSessionSnapshot(
            DeviceRole.Child,
            MediaSessionState.MediaFlowing,
            peerFingerprintShort: "abcdef12",
            health: new SessionHealth(SessionChannelState.Connected, AudioFlowState.Flowing, true, false),
            sessionId: sessionId);

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(DeviceRole.Child, media),
            trustedDeviceCount: 1,
            appVersion: "0.3.0");

        Assert.DoesNotContain(sessionId, report);
        Assert.DoesNotContain("sess-", report);
    }

    [Fact]
    public void Build_Не_Содержит_Токены_Секреты_Fingerprint_IP_И_Аудиомаркеры()
    {
        // Значения ниже — маркеры того, что не должно утечь в отчёт поддержки.
        const string pairingToken = "pairing-token-MARKER-7f3a9c";
        const string fullFingerprint =
            "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        const string ipAddress = "192.168.1.42";
        const string audioMarker = "PCM-AUDIO-MARKER-4471";

        var media = new MediaSessionSnapshot(
            DeviceRole.Parent,
            MediaSessionState.MediaFlowing,
            error: null,
            peerFingerprintShort: fullFingerprint[..8],
            health: new SessionHealth(SessionChannelState.Connected, AudioFlowState.Flowing, false, true),
            sessionId: "session-" + pairingToken,
            telemetry: new MediaSessionTelemetry(5, 10, 1, Uptime),
            parentAlarmActive: false,
            audioLevelPercent: 37);
        var foreground = new ForegroundSessionSnapshot(
            DeviceRole.Parent,
            MonitoringForegroundState.Running,
            media: media);

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            foreground,
            trustedDeviceCount: 0,
            appVersion: "0.3.0");

        Assert.DoesNotContain(pairingToken, report);
        Assert.DoesNotContain(fullFingerprint, report);
        Assert.DoesNotContain("01234567", report);
        Assert.DoesNotContain(ipAddress, report);
        Assert.DoesNotContain(audioMarker, report);
        Assert.DoesNotContain("audio_level", report);
        Assert.DoesNotContain("AudioLevel", report);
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

    private static ForegroundSessionSnapshot ParentWithCryAi(CryAiDiagnostics cryAi)
    {
        var media = new MediaSessionSnapshot(
            DeviceRole.Parent,
            MediaSessionState.MediaFlowing,
            peerFingerprintShort: "abcdef12",
            health: new SessionHealth(SessionChannelState.Connected, AudioFlowState.Flowing, false, true),
            sessionId: "sess-1",
            cryAiDiagnostics: cryAi);
        return new ForegroundSessionSnapshot(DeviceRole.Parent, MonitoringForegroundState.Running, media: media);
    }

    [Fact]
    public void Build_Добавляет_Диагностику_ИИ_Плача_Для_Parent()
    {
        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            ParentWithCryAi(new CryAiDiagnostics(CryAiDiagnosticsState.Active, 0.87f, cryConfirmed: true)),
            trustedDeviceCount: 1,
            appVersion: "0.7.1");

        Assert.Contains("ИИ плача: активен", report);
        Assert.Contains("Вероятность плача: 0.87", report);
        Assert.Contains("Плач подтверждён: да", report);
    }

    [Theory]
    [InlineData(CryAiDiagnosticsState.Off, "выключен")]
    [InlineData(CryAiDiagnosticsState.WarmingUp, "окно не набрано")]
    [InlineData(CryAiDiagnosticsState.Unavailable, "недоступен (DSP-fallback)")]
    public void Build_Описывает_Неактивные_Состояния_ИИ_Плача(CryAiDiagnosticsState state, string expected)
    {
        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            ParentWithCryAi(new CryAiDiagnostics(state, null, cryConfirmed: false)),
            trustedDeviceCount: 0,
            appVersion: "0.7.1");

        Assert.Contains("ИИ плача: " + expected, report);
        Assert.Contains("Вероятность плача: н/д", report);
        Assert.Contains("Плач подтверждён: нет", report);
    }

    [Fact]
    public void Build_Без_Данных_ИИ_Плача_Не_Добавляет_Строки_И_Плача()
    {
        var childReport = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(DeviceRole.Child, HealthyMedia(DeviceRole.Child)),
            trustedDeviceCount: 0,
            appVersion: "0.7.1");
        var parentWithoutCry = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            RunningForeground(DeviceRole.Parent, HealthyMedia(DeviceRole.Parent)),
            trustedDeviceCount: 0,
            appVersion: "0.7.1");

        Assert.DoesNotContain("ИИ плача", childReport);
        Assert.DoesNotContain("ИИ плача", parentWithoutCry);
    }

    [Fact]
    public void Build_Содержит_Подтверждённые_Настройки_Child()
    {
        var settings = new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.High, true, false);
        var media = new MediaSessionSnapshot(
            DeviceRole.Parent,
            MediaSessionState.MediaFlowing,
            peerFingerprintShort: "abcdef12",
            health: new SessionHealth(SessionChannelState.Connected, AudioFlowState.Flowing, false, true),
            sessionId: "sess-1",
            peerConfirmedSettings: settings);
        var foreground = new ForegroundSessionSnapshot(DeviceRole.Parent, MonitoringForegroundState.Running, media: media);

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            foreground,
            trustedDeviceCount: 1,
            appVersion: "0.7.7");

        Assert.Contains("Настройки Child подтверждены: да", report);
        Assert.Contains("Пресет Child: High", report);
        Assert.Contains("Автокалибровка Child: да", report);
        Assert.Contains("ИИ плача Child включён: нет", report);
    }

    [Fact]
    public void Build_Без_PeerConfirmedSettings_Не_Содержит_Строк_Подтверждения_Настроек_Child()
    {
        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            RunningForeground(DeviceRole.Parent, HealthyMedia(DeviceRole.Parent)),
            trustedDeviceCount: 0,
            appVersion: "0.7.7");

        Assert.DoesNotContain("Настройки Child подтверждены", report);
        Assert.DoesNotContain("Пресет Child", report);
        Assert.DoesNotContain("Автокалибровка Child", report);
        Assert.DoesNotContain("ИИ плача Child включён", report);
    }

    [Fact]
    public void Build_Содержит_Состояние_ИИ_Плача_Child_для_Parent()
    {
        var media = new MediaSessionSnapshot(
            DeviceRole.Parent,
            MediaSessionState.MediaFlowing,
            peerFingerprintShort: "abcdef12",
            health: new SessionHealth(SessionChannelState.Connected, AudioFlowState.Flowing, false, true),
            sessionId: "sess-1",
            childCryActive: true,
            childCryConfirmed: true,
            childCryStateReceived: true);

        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            RunningForeground(DeviceRole.Parent, media),
            trustedDeviceCount: 1,
            appVersion: "0.7.7");

        Assert.Contains("Плач Child активен: да", report);
        Assert.Contains("Плач Child подтверждён: да", report);
    }

    [Fact]
    public void Build_Для_Parent_до_первого_CryState_показывает_н_д_вместо_ложного_нет()
    {
        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            RunningForeground(DeviceRole.Parent, HealthyMedia(DeviceRole.Parent)),
            trustedDeviceCount: 0,
            appVersion: "0.7.7");

        Assert.Contains("Плач Child активен: н/д", report);
        Assert.Contains("Плач Child подтверждён: н/д", report);
        Assert.DoesNotContain("Плач Child активен: нет", report);
        Assert.DoesNotContain("Плач Child подтверждён: нет", report);
    }

    [Fact]
    public void Build_Для_Parent_после_CryState_показывает_неактивное_состояние_как_нет()
    {
        var media = new MediaSessionSnapshot(
            DeviceRole.Parent,
            MediaSessionState.MediaFlowing,
            childCryStateReceived: true);
        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Parent,
            RunningForeground(DeviceRole.Parent, media),
            trustedDeviceCount: 0,
            appVersion: "0.7.8");

        Assert.Contains("Плач Child активен: нет", report);
        Assert.Contains("Плач Child подтверждён: нет", report);
    }

    [Fact]
    public void Build_Для_Child_не_показывает_строки_состояния_плача_Child()
    {
        var report = DiagnosticsReportBuilder.Build(
            DeviceRole.Child,
            RunningForeground(DeviceRole.Child, HealthyMedia(DeviceRole.Child)),
            trustedDeviceCount: 0,
            appVersion: "0.7.7");

        Assert.DoesNotContain("Плач Child", report);
        Assert.DoesNotContain("Настройки Child", report);
    }
}
