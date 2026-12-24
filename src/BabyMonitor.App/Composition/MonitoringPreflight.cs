using Android.Content;
using Android.Net;
using BabyMonitor.Application.Abstractions.Security;
using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Platform.Android.Security;

namespace BabyMonitor.App.Composition;

/// <summary>Итог предстартовой проверки мониторинга до запроса разрешений и старта сервиса.</summary>
internal enum StartPreflightStatus
{
    /// <summary>Можно запускать мониторинг.</summary>
    Ready = 0,

    /// <summary>Для роли нет сопряжённого устройства.</summary>
    NoTrustedPeer = 1,

    /// <summary>Для роли найдено несколько сопряжённых устройств.</summary>
    MultipleTrustedPeers = 2,

    /// <summary>Нет ни одной локальной сети Wi-Fi/Ethernet.</summary>
    NoLan = 3,

    /// <summary>Не удалось прочитать trusted store.</summary>
    StoreFailed = 4,

    /// <summary>Не удалось прочитать список сетей/их возможности.</summary>
    LanReadFailed = 5
}

/// <summary>Результат предстартовой проверки.</summary>
/// <param name="Status">Статус проверки.</param>
internal sealed record StartPreflightResult(StartPreflightStatus Status);

/// <summary>
/// Проверяет наличие сопряжённого peer для роли и активной локальной сети до запроса runtime-
/// разрешений и запуска foreground-сервиса. Не использует аудио/сеть и не хранит PII.
/// </summary>
internal sealed class MonitoringPreflight
{
    private readonly Context _context;
    private readonly ITrustedDeviceStore _trustedStore;

    /// <summary>Создаёт проверку для Activity/приложения.</summary>
    /// <param name="context">Android context приложения.</param>
    public MonitoringPreflight(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var applicationContext = context.ApplicationContext ?? context;
        _context = applicationContext;
        _trustedStore = new AndroidTrustedDeviceStore(applicationContext);
    }

    /// <summary>Выполняет проверку trusted peer и LAN для роли.</summary>
    /// <param name="role">Роль устройства (Child или Parent).</param>
    /// <param name="cancellationToken">Отмена при уходе с экрана.</param>
    public async Task<StartPreflightResult> CheckAsync(DeviceRole role, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var devices = await _trustedStore.GetAllAsync(cancellationToken).ConfigureAwait(false);
        if (!devices.IsSuccess)
        {
            return new StartPreflightResult(StartPreflightStatus.StoreFailed);
        }

        var selection = TrustedPeerSelector.Select(devices.Value, role);
        if (!selection.IsSuccess)
        {
            return new StartPreflightResult(
                selection.Error!.Code == MediaSessionErrorCodes.MultipleTrustedPeers
                    ? StartPreflightStatus.MultipleTrustedPeers
                    : StartPreflightStatus.NoTrustedPeer);
        }

        return EvaluateLanNetwork() switch
        {
            AppLanAvailability.Available => new StartPreflightResult(StartPreflightStatus.Ready),
            AppLanAvailability.Unavailable => new StartPreflightResult(StartPreflightStatus.NoLan),
            _ => new StartPreflightResult(StartPreflightStatus.LanReadFailed)
        };
    }

    private AppLanAvailability EvaluateLanNetwork()
    {
        try
        {
            var connectivityManager = (ConnectivityManager?)_context.GetSystemService(Context.ConnectivityService);
            if (connectivityManager is null)
            {
                return AppLanAvailability.ReadFailed;
            }

#pragma warning disable CA1422 // GetAllNetworks нужен для проверки всех сетей (Wi-Fi без интернета при активном cellular, U17); на API 31+ метод устарел, но доступен.
            var networks = connectivityManager.GetAllNetworks();
#pragma warning restore CA1422
            if (networks is null)
            {
                return AppLanAvailability.ReadFailed;
            }

            var descriptors = new List<AppLanNetworkDescriptor>(networks.Length);
            var readFailed = false;
            foreach (var network in networks)
            {
                if (network is null)
                {
                    readFailed = true;
                    continue;
                }

                NetworkCapabilities? capabilities;
                try
                {
                    capabilities = connectivityManager.GetNetworkCapabilities(network);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    Android.Util.Log.Warn(
                        "BabyMonitor.Monitoring",
                        "LAN capabilities read failed: " + exception.GetType().Name);
                    return AppLanAvailability.ReadFailed;
                }

                if (capabilities is null)
                {
                    readFailed = true;
                    continue;
                }

                descriptors.Add(new AppLanNetworkDescriptor(
                    capabilities.HasTransport(TransportType.Wifi),
                    capabilities.HasTransport(TransportType.Ethernet),
                    capabilities.HasTransport(TransportType.Cellular)));
            }

            var availability = AppLanNetworkEvaluator.Evaluate(descriptors);
            if (availability is AppLanAvailability.Unavailable && readFailed)
            {
                // Нечитаемые возможности сети — не то же самое, что отсутствие LAN: иначе
                // пользователь видит ложное «Подключите Wi-Fi» вместо ошибки проверки.
                return AppLanAvailability.ReadFailed;
            }

            return availability;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Android.Util.Log.Warn(
                "BabyMonitor.Monitoring",
                "LAN preflight check failed: " + exception.GetType().Name);
            return AppLanAvailability.ReadFailed;
        }
    }
}
