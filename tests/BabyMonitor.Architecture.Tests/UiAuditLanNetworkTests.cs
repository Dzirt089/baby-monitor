using BabyMonitor.App.Composition;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Проверка LAN-части U17: Wi-Fi без интернета при активной мобильной сети должна считаться
/// доступной LAN (через все сети, а не только ActiveNetwork), ошибка чтения отделяется от
/// отсутствия LAN.
/// </summary>
public sealed class UiAuditLanNetworkTests
{
    [Fact]
    public void B2_LanEvaluator_WiFi_без_интернета_при_активной_cellular_доступен()
    {
        var networks = new[]
        {
            new AppLanNetworkDescriptor(HasWifi: false, HasEthernet: false, HasCellular: true),
            new AppLanNetworkDescriptor(HasWifi: true, HasEthernet: false, HasCellular: false),
        };

        Assert.Equal(AppLanAvailability.Available, AppLanNetworkEvaluator.Evaluate(networks));
    }

    [Fact]
    public void B2_LanEvaluator_только_cellular_без_LAN_недоступен()
    {
        var networks = new[]
        {
            new AppLanNetworkDescriptor(HasWifi: false, HasEthernet: false, HasCellular: true),
        };

        Assert.Equal(AppLanAvailability.Unavailable, AppLanNetworkEvaluator.Evaluate(networks));
        Assert.Equal(
            AppLanAvailability.Unavailable,
            AppLanNetworkEvaluator.Evaluate([]));
    }

    [Fact]
    public void B2_LanEvaluator_ошибка_чтения_отделена_от_отсутствия_LAN()
    {
        Assert.Equal(AppLanAvailability.ReadFailed, AppLanNetworkEvaluator.Evaluate(null));
    }

    [Fact]
    public void B2_MonitoringPreflight_использует_все_сети_и_отдельный_статус_ошибки()
    {
        var source = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Composition/MonitoringPreflight.cs"));
        Assert.Contains("GetAllNetworks()", source, StringComparison.Ordinal);
        Assert.Contains("GetNetworkCapabilities", source, StringComparison.Ordinal);
        Assert.Contains("AppLanNetworkEvaluator.Evaluate", source, StringComparison.Ordinal);
        Assert.Contains("LanReadFailed", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ActiveNetwork", source, StringComparison.Ordinal);
        Assert.DoesNotContain("HasLanNetwork", source, StringComparison.Ordinal);

        var activity = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/MonitoringActivity.cs"));
        Assert.Contains("StartPreflightStatus.LanReadFailed", activity, StringComparison.Ordinal);
        Assert.Contains("monitoring_start_lan_check_failed", activity, StringComparison.Ordinal);
        var strings = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Resources/values/strings.xml"));
        Assert.Contains("monitoring_start_lan_check_failed", strings, StringComparison.Ordinal);
        Assert.Contains("monitoring_start_retry", strings, StringComparison.Ordinal);
    }
}
