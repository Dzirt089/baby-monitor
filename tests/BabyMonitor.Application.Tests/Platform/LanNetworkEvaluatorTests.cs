using BabyMonitor.Application.Platform;

namespace BabyMonitor.Application.Tests.Platform;

/// <summary>P05: выбор LAN-сети среди всех сетей устройства, а не только активной.</summary>
public sealed class LanNetworkEvaluatorTests
{
    [Fact]
    public void Мобильная_сеть_плюс_WiFi_LAN_без_интернета_дают_доступную_локальную_сеть()
    {
        var networks = new[]
        {
            new NetworkTransportInfo(HasCapabilities: true, HasWifi: false, HasEthernet: false),
            new NetworkTransportInfo(HasCapabilities: true, HasWifi: true, HasEthernet: false)
        };

        Assert.Equal(LocalNetworkStatus.Available, LanNetworkEvaluator.Evaluate(networks));
    }

    [Fact]
    public void Только_мобильная_сеть_даёт_LanUnavailable()
    {
        var networks = new[]
        {
            new NetworkTransportInfo(HasCapabilities: true, HasWifi: false, HasEthernet: false)
        };

        Assert.Equal(LocalNetworkStatus.LanUnavailable, LanNetworkEvaluator.Evaluate(networks));
    }

    [Fact]
    public void Ethernet_считается_локальной_сетью()
    {
        var networks = new[]
        {
            new NetworkTransportInfo(HasCapabilities: true, HasWifi: false, HasEthernet: true)
        };

        Assert.Equal(LocalNetworkStatus.Available, LanNetworkEvaluator.Evaluate(networks));
    }

    [Fact]
    public void Пустой_список_сетей_даёт_NoNetworks()
    {
        Assert.Equal(LocalNetworkStatus.NoNetworks, LanNetworkEvaluator.Evaluate([]));
    }

    [Fact]
    public void Сети_без_возможностей_дают_CapabilitiesUnavailable()
    {
        var networks = new[]
        {
            new NetworkTransportInfo(HasCapabilities: false, HasWifi: false, HasEthernet: false),
            new NetworkTransportInfo(HasCapabilities: false, HasWifi: false, HasEthernet: false)
        };

        Assert.Equal(LocalNetworkStatus.CapabilitiesUnavailable, LanNetworkEvaluator.Evaluate(networks));
    }

    [Fact]
    public void Null_список_трактуется_как_отсутствие_сетей()
    {
        Assert.Equal(LocalNetworkStatus.NoNetworks, LanNetworkEvaluator.Evaluate(null));
    }
}
