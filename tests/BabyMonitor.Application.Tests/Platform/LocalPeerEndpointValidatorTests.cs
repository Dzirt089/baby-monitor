using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Platform;

namespace BabyMonitor.Application.Tests.Platform;

/// <summary>
/// P04: endpoint из недоверенного NSD-ответа допускается только локальный (private/link-local/
/// loopback, IPv4/IPv6) и только на ожидаемый порт signaling.
/// </summary>
public sealed class LocalPeerEndpointValidatorTests
{
    private const int Port = PeerDiscoveryConstants.ProvisionalTransportPort;

    [Theory]
    [InlineData("192.168.1.10")]
    [InlineData("10.0.0.5")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.254")]
    [InlineData("169.254.1.2")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    [InlineData("fe80::1%wlan0")]
    [InlineData("fc00::1")]
    [InlineData("fd12:3456:789a::1")]
    [InlineData("::ffff:192.168.1.10")]
    public void Локальный_адрес_и_ожидаемый_порт_допускаются(string host)
    {
        Assert.True(LocalPeerEndpointValidator.IsAllowedEndpoint(host, Port));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("192.0.2.10")]
    [InlineData("11.0.0.1")]
    [InlineData("172.32.0.1")]
    [InlineData("100.64.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("255.255.255.255")]
    [InlineData("2001:4860:4860::8888")]
    [InlineData("ff02::1")]
    [InlineData("2001:db8::1")]
    [InlineData("example.local")]
    [InlineData("192.168.1.10.example.com")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-ip")]
    [InlineData("192.168.1.10;evil")]
    public void Публичный_не_IP_и_мусорный_адрес_отбрасываются(string host)
    {
        Assert.False(LocalPeerEndpointValidator.IsAllowedEndpoint(host, Port));
    }

    [Fact]
    public void Null_адрес_отбрасывается()
    {
        Assert.False(LocalPeerEndpointValidator.IsAllowedEndpoint(null, Port));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(80)]
    [InlineData(47801)]
    [InlineData(50000)]
    [InlineData(65535)]
    [InlineData(-1)]
    [InlineData(65536)]
    public void Чужой_порт_signaling_отбрасывается_даже_для_локального_адреса(int port)
    {
        Assert.False(LocalPeerEndpointValidator.IsAllowedEndpoint("192.168.1.10", port));
    }

    [Fact]
    public void Ожидаемый_порт_совпадает_с_публикуемым_advertiser_портом()
    {
        Assert.Equal(PeerDiscoveryConstants.ProvisionalTransportPort, 47800);
        Assert.True(LocalPeerEndpointValidator.IsAllowedEndpoint("192.168.1.10", 47800));
    }
}
