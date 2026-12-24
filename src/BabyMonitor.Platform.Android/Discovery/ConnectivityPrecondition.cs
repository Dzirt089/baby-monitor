using Android.Content;
using Android.Net;
using Android.Util;
using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Abstractions.Localization;
using BabyMonitor.Application.Platform;
using BabyMonitor.Application.Results;
using BabyMonitor.Platform.Android.Resources;

namespace BabyMonitor.Platform.Android.Discovery;

/// <summary>
/// Проверка наличия локальной сети (Wi-Fi/Ethernet) до запуска NSD. Позволяет вернуть
/// типизированную ошибку discovery.wifi_unavailable вместо неинформативного NSD failure.
/// Перебирает все сети устройства: активная мобильная сеть не должна скрывать Wi-Fi LAN без
/// интернета (P05).
/// </summary>
internal static class ConnectivityPrecondition
{
    private const string LogTag = "BabyMonitor.Nsd";

    public static Error? CheckLocalNetworkAvailable(Context context)
    {
        var connectivity = context.ApplicationContext?.GetSystemService(Context.ConnectivityService) as ConnectivityManager;
        if (connectivity is null)
        {
            return new Error(
                DiscoveryErrorCodes.WifiUnavailable,
                AndroidStringResources.GetRequired(context, PlatformStringKeys.ConnectivityNoActiveNetwork));
        }

        var networks = new List<NetworkTransportInfo>();
#pragma warning disable CA1422 // GetAllNetworks устарел на API 31, но нужен для перебора LAN при активной мобильной сети на API 24–36.
        var allNetworks = connectivity.GetAllNetworks();
#pragma warning restore CA1422
        if (allNetworks is not null)
        {
            foreach (var network in allNetworks)
            {
                if (network is null)
                {
                    continue;
                }

                NetworkCapabilities? capabilities;
                try
                {
                    capabilities = connectivity.GetNetworkCapabilities(network);
                }
                catch (Exception exception)
                {
                    // Сеть могла исчезнуть между перечислением и чтением возможностей.
                    Log.Warn(LogTag, "Network capabilities read failed: " + exception.GetType().Name);
                    capabilities = null;
                }

                networks.Add(new NetworkTransportInfo(
                    capabilities is not null,
                    capabilities?.HasTransport(TransportType.Wifi) == true,
                    capabilities?.HasTransport(TransportType.Ethernet) == true));
            }
        }

        return LanNetworkEvaluator.Evaluate(networks) switch
        {
            LocalNetworkStatus.Available => null,
            LocalNetworkStatus.NoNetworks => new Error(
                DiscoveryErrorCodes.WifiUnavailable,
                AndroidStringResources.GetRequired(context, PlatformStringKeys.ConnectivityNoActiveNetwork)),
            LocalNetworkStatus.CapabilitiesUnavailable => new Error(
                DiscoveryErrorCodes.WifiUnavailable,
                AndroidStringResources.GetRequired(context, PlatformStringKeys.ConnectivityCapabilitiesFailed)),
            _ => new Error(
                DiscoveryErrorCodes.WifiUnavailable,
                AndroidStringResources.GetRequired(context, PlatformStringKeys.ConnectivityLanUnavailable))
        };
    }
}
