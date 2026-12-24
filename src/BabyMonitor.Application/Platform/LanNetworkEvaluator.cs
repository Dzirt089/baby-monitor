namespace BabyMonitor.Application.Platform;

/// <summary>Результат проверки наличия локальной сети (Wi-Fi/Ethernet) среди всех сетей устройства.</summary>
public enum LocalNetworkStatus
{
    /// <summary>Найдена сеть с транспортом Wi-Fi или Ethernet.</summary>
    Available,

    /// <summary>Сетей устройства нет.</summary>
    NoNetworks,

    /// <summary>Сети есть, но их возможности прочитать не удалось.</summary>
    CapabilitiesUnavailable,

    /// <summary>Сети есть, но ни одна не является Wi-Fi/Ethernet (например, только мобильная).</summary>
    LanUnavailable
}

/// <summary>Описание транспорта одной сети устройства без Android-типов.</summary>
/// <param name="HasCapabilities">Удалось ли прочитать NetworkCapabilities.</param>
/// <param name="HasWifi">Есть ли транспорт Wi-Fi.</param>
/// <param name="HasEthernet">Есть ли транспорт Ethernet.</param>
public readonly record struct NetworkTransportInfo(bool HasCapabilities, bool HasWifi, bool HasEthernet);

/// <summary>
/// Чистая логика выбора LAN-сети среди всех сетей ConnectivityManager: активная мобильная сеть
/// не должна скрывать подключённый Wi-Fi/Ethernet без интернета.
/// </summary>
public static class LanNetworkEvaluator
{
    /// <summary>Оценивает набор сетей устройства.</summary>
    /// <param name="networks">Сети и их транспорты; <see langword="null"/> трактуется как пустой набор.</param>
    /// <returns>Статус доступности локальной сети.</returns>
    public static LocalNetworkStatus Evaluate(IEnumerable<NetworkTransportInfo>? networks)
    {
        if (networks is null)
        {
            return LocalNetworkStatus.NoNetworks;
        }

        var anyNetwork = false;
        var anyCapabilities = false;
        foreach (var network in networks)
        {
            anyNetwork = true;
            if (!network.HasCapabilities)
            {
                continue;
            }

            anyCapabilities = true;
            if (network.HasWifi || network.HasEthernet)
            {
                return LocalNetworkStatus.Available;
            }
        }

        if (!anyNetwork)
        {
            return LocalNetworkStatus.NoNetworks;
        }

        return anyCapabilities ? LocalNetworkStatus.LanUnavailable : LocalNetworkStatus.CapabilitiesUnavailable;
    }
}
