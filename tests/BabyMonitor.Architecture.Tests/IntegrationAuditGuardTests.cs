using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты интеграционных исправлений аудита 2026-12-24: ручные redirect-проверки в
/// production composition root, очистка кэша обновлений на старте, реальный признак CryState
/// для диагностики, fail-closed LAN-проверка и обратная связь при недоступных системных экранах.
/// </summary>
public sealed class IntegrationAuditGuardTests
{
    private static string ReadSource(string relativePath) =>
        File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(relativePath));

    [Fact]
    public void UpdateComposition_отключает_авторедиректы_и_чистит_устаревший_кэш_APK()
    {
        var source = ReadSource("src/BabyMonitor.App/Composition/UpdateComposition.cs");

        Assert.Contains("AllowAutoRedirect = false", source, StringComparison.Ordinal);
        Assert.Contains("SocketsHttpHandler", source, StringComparison.Ordinal);
        Assert.Contains("UpdateCacheMaintenance.CleanupStaleApks(", source, StringComparison.Ordinal);
    }

    [Fact]
    public void DiagnosticsActivity_передаёт_окружение_и_время_в_отчёт()
    {
        var source = ReadSource("src/BabyMonitor.App/DiagnosticsActivity.cs");

        Assert.Contains("new DiagnosticsEnvironment(", source, StringComparison.Ordinal);
        Assert.Contains("Build.Model", source, StringComparison.Ordinal);
        Assert.Contains("Build.VERSION.Release", source, StringComparison.Ordinal);
        Assert.Contains("Build.VERSION.SdkInt", source, StringComparison.Ordinal);
        Assert.Contains("TimeProvider.System.GetUtcNow()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ChildCryStateAvailability_читает_реальный_признак_без_reflection()
    {
        var source = ReadSource("src/BabyMonitor.App/Composition/ChildCryStateAvailability.cs");

        Assert.Contains("ChildCryStateReceived", source, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Reflection", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetProperty", source, StringComparison.Ordinal);
    }

    [Fact]
    public void MonitoringPreflight_нечитаемые_capabilities_дают_ReadFailed_а_не_NoLan()
    {
        var source = ReadSource("src/BabyMonitor.App/Composition/MonitoringPreflight.cs");

        Assert.Contains("readFailed = true", source, StringComparison.Ordinal);
        Assert.Contains("AppLanAvailability.Unavailable && readFailed", source, StringComparison.Ordinal);
        Assert.Contains("AppLanAvailability.ReadFailed", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Установка_обновления_перепроверяет_активный_мониторинг_после_загрузки()
    {
        var coordinator = ReadSource("src/BabyMonitor.Application/Updates/AppUpdateCoordinator.cs");
        var guardCall = coordinator.IndexOf("IsInstallBlockedAsync(", StringComparison.Ordinal);
        var installCall = coordinator.IndexOf("_installer.InstallAsync(", StringComparison.Ordinal);
        Assert.True(guardCall >= 0 && installCall > guardCall, "Guard мониторинга должен вызываться до InstallAsync.");
        Assert.Contains("AppUpdateErrorCodes.InstallBlocked", coordinator, StringComparison.Ordinal);

        var viewModel = ReadSource("src/BabyMonitor.App/Presentation/UpdateViewModel.cs");
        Assert.Contains("_isMonitoringActiveAsync", viewModel, StringComparison.Ordinal);
        Assert.Matches(
            new Regex(@"DownloadAndInstallAsync\(update\.Manifest, progress, cancellationToken, _isMonitoringActiveAsync\)", RegexOptions.CultureInvariant),
            viewModel);

        var activity = ReadSource("src/BabyMonitor.App/UpdateActivity.cs");
        Assert.Contains("CreateViewModel(IsMonitoringActiveAsync)", activity, StringComparison.Ordinal);
        Assert.Contains("IsMonitoringActiveAsync(CancellationToken", activity, StringComparison.Ordinal);
        Assert.Contains("_monitoringRefreshGeneration", activity, StringComparison.Ordinal);

        var service = ReadSource("src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs");
        Assert.Contains("GetInvocationList()", service, StringComparison.Ordinal);
    }

    [Fact]
    public void Недоступные_системные_экраны_DND_и_full_screen_дают_пользовательскую_ошибку()
    {
        var policy = ReadSource("src/BabyMonitor.Platform.Android/Notifications/AndroidNotificationPolicyAccess.cs");
        Assert.Contains("public bool OpenSettings()", policy, StringComparison.Ordinal);
        Assert.Contains("public bool OpenFullScreenIntentSettings()", policy, StringComparison.Ordinal);
        Assert.Matches(new Regex(@"return true;\s*\}", RegexOptions.CultureInvariant), policy);

        var monitoring = ReadSource("src/BabyMonitor.App/MonitoringActivity.cs");
        var dnd = ExtractMethod(monitoring, "private void OpenDndSettings()");
        Assert.Contains("OpenSettings()", dnd, StringComparison.Ordinal);
        Assert.Contains("ShowSettingsUnavailable()", dnd, StringComparison.Ordinal);

        var fullScreen = ExtractMethod(monitoring, "private void OpenFullScreenSettings()");
        Assert.Contains("OpenFullScreenIntentSettings()", fullScreen, StringComparison.Ordinal);
        Assert.Contains("ShowSettingsUnavailable()", fullScreen, StringComparison.Ordinal);
    }

    private static string ExtractMethod(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, "Не найден метод: " + signature);
        var depth = 0;
        var seen = false;
        for (var index = start; index < source.Length; index++)
        {
            if (source[index] == '{')
            {
                depth++;
                seen = true;
            }
            else if (source[index] == '}')
            {
                depth--;
                if (seen && depth == 0)
                {
                    return source[start..(index + 1)];
                }
            }
        }

        Assert.Fail("Не найден конец метода: " + signature);
        return string.Empty;
    }
}
