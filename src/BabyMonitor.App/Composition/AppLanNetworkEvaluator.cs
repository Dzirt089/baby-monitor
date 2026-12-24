namespace BabyMonitor.App.Composition;

/// <summary>Транспорты одной сети Android для чистой оценки наличия LAN.</summary>
/// <param name="HasWifi">Сеть использует Wi-Fi.</param>
/// <param name="HasEthernet">Сеть использует Ethernet.</param>
/// <param name="HasCellular">Сеть использует сотовую связь.</param>
internal readonly record struct AppLanNetworkDescriptor(bool HasWifi, bool HasEthernet, bool HasCellular);

/// <summary>Результат оценки LAN-сетей; ошибка чтения отделена от отсутствия LAN.</summary>
internal enum AppLanAvailability
{
    /// <summary>Есть хотя бы одна Wi-Fi/Ethernet-сеть (независимо от интернета и активной сети).</summary>
    Available = 0,

    /// <summary>Сети прочитаны, но среди них нет Wi-Fi/Ethernet.</summary>
    Unavailable = 1,

    /// <summary>Не удалось прочитать список сетей/возможностей.</summary>
    ReadFailed = 2
}

/// <summary>
/// Чистая App-логика оценки LAN по всем сетям ConnectivityManager (не только ActiveNetwork):
/// Wi-Fi без интернета при активной мобильной сети остаётся доступным LAN.
/// </summary>
internal static class AppLanNetworkEvaluator
{
    /// <summary>Оценивает список сетей: ошибка чтения отделена от отсутствия LAN.</summary>
    /// <param name="networks">Все сети устройства либо null при ошибке чтения.</param>
    public static AppLanAvailability Evaluate(IReadOnlyList<AppLanNetworkDescriptor>? networks)
    {
        if (networks is null)
        {
            return AppLanAvailability.ReadFailed;
        }

        foreach (var network in networks)
        {
            if (network.HasWifi || network.HasEthernet)
            {
                return AppLanAvailability.Available;
            }
        }

        return AppLanAvailability.Unavailable;
    }
}
