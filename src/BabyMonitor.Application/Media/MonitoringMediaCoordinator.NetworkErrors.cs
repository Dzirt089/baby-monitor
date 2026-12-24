using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Media;

public sealed partial class MonitoringMediaCoordinator
{
    private static bool IsLossError(Error error) =>
        error.Code is RealtimeTransportErrorCodes.PeerUnavailable
            or RealtimeTransportErrorCodes.SignalingTimeout
            or RealtimeTransportErrorCodes.HeartbeatMissed
            or RealtimeTransportErrorCodes.MediaFlowLost
            or RealtimeTransportErrorCodes.MediaPathAbsent
            or RealtimeTransportErrorCodes.NetworkUnavailable
            or RealtimeTransportErrorCodes.TlsFailure
            or RealtimeTransportErrorCodes.SessionClosed
            or DiscoveryErrorCodes.WifiUnavailable
            or DiscoveryErrorCodes.ResolveFailed
            or DiscoveryErrorCodes.ServiceNotFound;

    /// <summary>
    /// Peer-level отказ Accept, после которого listener-сессия остаётся пригодной для повтора:
    /// недоверенный peer, TLS/malformed handshake, таймаут ожидания (T007a).
    /// </summary>
    private static bool IsTransientPeerRejection(Error error) =>
        error.Code is RealtimeTransportErrorCodes.UnauthorizedPeer
            or RealtimeTransportErrorCodes.TlsFailure
            or RealtimeTransportErrorCodes.SignalingTimeout;

    /// <summary>
    /// Peer-level отказ connect для discovered candidate: rogue/silent mDNS peer не должен
    /// терминально срывать старт; пробуем следующий candidate (T007a).
    /// </summary>
    private static bool IsTransientConnectRejection(Error error) =>
        error.Code is RealtimeTransportErrorCodes.PeerUnavailable
            or RealtimeTransportErrorCodes.TlsFailure
            or RealtimeTransportErrorCodes.UnauthorizedPeer
            or RealtimeTransportErrorCodes.SignalingTimeout
            or RealtimeTransportErrorCodes.MediaPathAbsent
            or RealtimeTransportErrorCodes.MediaFlowLost;

    /// <summary>
    /// Ошибки setup, означающие потерю локальной сети (а не отказ peer-а/policy): такие попытки
    /// не расходуют MaxAttempts, а ждут восстановления connectivity (T053).
    /// </summary>
    private static bool IsNetworkLossError(Error error) =>
        error.Code is RealtimeTransportErrorCodes.NetworkUnavailable
            or DiscoveryErrorCodes.WifiUnavailable;

    private static Error CreateNetworkWaitTimeoutError() => new(
        RealtimeTransportErrorCodes.NetworkUnavailable,
        "Сеть недоступна дольше допустимого: не удалось дождаться восстановления подключения.");

    private async Task<bool> IsLanNetworkAvailableAsync(CancellationToken cancellationToken)
    {
        var snapshot = await _connectivity.GetSnapshotAsync(cancellationToken);
        return snapshot.IsSuccess && snapshot.Value.HasLanNetwork;
    }

    private async Task<bool> WaitForLanNetworkAsync(
        CancellationToken runToken,
        bool publishReconnecting,
        bool waitUntilNetwork = false)
    {
        if (publishReconnecting)
        {
            // UI должен видеть «переподключаемся», а не зависший MediaFlowing; для первичного
            // запуска молчим, чтобы не публиковать промежуточные состояния до Advertising.
            PublishDegraded(DisconnectReason.NetworkChanged);
            PublishReconnecting();
        }

        // waitUntilNetwork (D1, F12): установленная сессия ждёт сеть бесконечно (поллинг
        // NetworkWaitPollPeriod), не уходя в terminal Failed по NetworkWaitTimeout.
        var deadline = _timeProvider.GetUtcNow() + NetworkWaitTimeout;
        while (waitUntilNetwork || _timeProvider.GetUtcNow() < deadline)
        {
            await Task.Delay(NetworkWaitPollPeriod, _timeProvider, runToken);
            if (await IsLanNetworkAvailableAsync(runToken))
            {
                return true;
            }
        }

        return false;
    }

    private async Task FailUnrecoveredNetwork(int retryIndex)
    {
        var error = CreateNetworkWaitTimeoutError();
        if (retryIndex == 0)
        {
            await FailStartup(error);
            return;
        }

        PublishDegraded(DisconnectReason.NetworkChanged);
        PublishReconnecting();
        await FailReconnect(error);
    }
}
