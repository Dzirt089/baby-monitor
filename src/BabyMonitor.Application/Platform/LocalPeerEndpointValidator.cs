using System.Net;
using BabyMonitor.Application.Abstractions.Discovery;

namespace BabyMonitor.Application.Platform;

/// <summary>
/// Проверка endpoint, полученного из недоверенного NSD-ответа: разрешены только локальные
/// адреса (private/link-local/loopback для IPv4 и IPv6) и ожидаемый порт signaling. Правило
/// защищает от перенаправления TCP/TLS на публичный адрес через rogue mDNS-ответ.
/// </summary>
public static class LocalPeerEndpointValidator
{
    /// <summary>Проверяет, что адрес принадлежит локальной сети и порт равен ожидаемому signaling-порту.</summary>
    /// <param name="host">IP-адрес из NSD (IPv4/IPv6, допускается scope id после <c>%</c>).</param>
    /// <param name="port">Порт из NSD-ответа.</param>
    /// <returns><see langword="true"/>, если endpoint допустим для connect.</returns>
    public static bool IsAllowedEndpoint(string? host, int port) =>
        port == PeerDiscoveryConstants.ProvisionalTransportPort && IsLocalAddress(host);

    /// <summary>Проверяет, что строка является локальным IP-адресом (не-DNS-имя и не публичный адрес).</summary>
    /// <param name="host">Кандидат в IP-адрес из NSD.</param>
    /// <returns><see langword="true"/> для private/link-local/loopback IPv4/IPv6.</returns>
    public static bool IsLocalAddress(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var candidate = host.Trim();
        var scopeIndex = candidate.IndexOf('%', StringComparison.Ordinal);
        if (scopeIndex >= 0)
        {
            candidate = candidate[..scopeIndex];
        }

        if (!IPAddress.TryParse(candidate, out var address))
        {
            return false;
        }

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        var bytes = address.GetAddressBytes();
        return bytes.Length switch
        {
            4 => IsLocalIPv4(bytes),
            16 => IsLocalIPv6(address),
            _ => false
        };
    }

    private static bool IsLocalIPv4(byte[] bytes)
    {
        // 10.0.0.0/8
        if (bytes[0] == 10)
        {
            return true;
        }

        // 172.16.0.0/12
        if (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
        {
            return true;
        }

        // 192.168.0.0/16
        if (bytes[0] == 192 && bytes[1] == 168)
        {
            return true;
        }

        // 169.254.0.0/16 (link-local) и 127.0.0.0/8 (loopback)
        return (bytes[0] == 169 && bytes[1] == 254) || bytes[0] == 127;
    }

    private static bool IsLocalIPv6(IPAddress address)
    {
        if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || IPAddress.IsLoopback(address))
        {
            return true;
        }

        // Unique local addresses fc00::/7.
        var bytes = address.GetAddressBytes();
        return (bytes[0] & 0xFE) == 0xFC;
    }
}
