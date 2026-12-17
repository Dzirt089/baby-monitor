using BabyMonitor.Application.Pairing;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Выбор доверенного peer для media-сеанса по локальной роли (F41 Task 22): ровно одно
/// сопряжённое устройство роли — успех; несколько — явная ошибка
/// <see cref="MediaSessionErrorCodes.MultipleTrustedPeers"/> вместо молчаливого выбора «самого
/// свежего»; порядок списка и <see cref="PairedDevice.PairedAt"/> на выбор не влияют.
/// </summary>
public static class TrustedPeerSelector
{
    /// <summary>Выбирает единственное доверенное устройство для заданной локальной роли.</summary>
    /// <param name="devices">Список доверенных устройств из trusted store.</param>
    /// <param name="localRole">Роль локального устройства (Child или Parent).</param>
    /// <returns>
    /// <c>Success</c> с единственным подходящим устройством; <c>Failure</c> с кодом
    /// <see cref="MediaSessionErrorCodes.NoTrustedPeer"/> (нет подходящих) или
    /// <see cref="MediaSessionErrorCodes.MultipleTrustedPeers"/> (больше одного).
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="devices"/> равен null.</exception>
    /// <exception cref="ArgumentException"><paramref name="localRole"/> не Child и не Parent.</exception>
    /// <remarks>
    /// Failure возможен только с кодами <see cref="MediaSessionErrorCodes.NoTrustedPeer"/>
    /// и <see cref="MediaSessionErrorCodes.MultipleTrustedPeers"/> — потребитель может
    /// обрабатывать их явно без default-ветки.
    /// </remarks>
    public static Result<PairedDevice> Select(IReadOnlyList<PairedDevice> devices, DeviceRole localRole)
    {
        ArgumentNullException.ThrowIfNull(devices);
        if (localRole is not (DeviceRole.Child or DeviceRole.Parent))
        {
            throw new ArgumentException(
                "Роль локального устройства должна быть Child или Parent.",
                nameof(localRole));
        }

        PairedDevice? match = null;
        for (var index = 0; index < devices.Count; index++)
        {
            var device = devices[index];
            if (device.LocalRole != localRole)
            {
                continue;
            }

            if (match is not null)
            {
                return Result<PairedDevice>.Failure(new Error(
                    MediaSessionErrorCodes.MultipleTrustedPeers,
                    "Для роли найдено несколько доверенных устройств."));
            }

            match = device;
        }

        if (match is null)
        {
            return Result<PairedDevice>.Failure(new Error(
                MediaSessionErrorCodes.NoTrustedPeer,
                "Для роли нет доверенного устройства."));
        }

        return Result<PairedDevice>.Success(match);
    }
}
