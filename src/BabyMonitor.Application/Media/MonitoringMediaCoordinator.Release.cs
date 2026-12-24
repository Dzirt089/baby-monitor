using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Media;

public sealed partial class MonitoringMediaCoordinator
{
    private static DisconnectReason ReasonFromError(Error error) => error.Code switch
    {
        RealtimeTransportErrorCodes.NetworkUnavailable => DisconnectReason.NetworkChanged,
        RealtimeTransportErrorCodes.MediaFlowLost => DisconnectReason.MediaFlowLost,
        RealtimeTransportErrorCodes.HeartbeatMissed => DisconnectReason.HeartbeatTimeout,
        RealtimeTransportErrorCodes.MediaPathAbsent => DisconnectReason.MediaFlowLost,
        RealtimeTransportErrorCodes.SessionClosed => DisconnectReason.PeerClosed,
        RealtimeTransportErrorCodes.PeerUnavailable => DisconnectReason.ConnectFailed,
        RealtimeTransportErrorCodes.SignalingTimeout => DisconnectReason.ConnectFailed,
        RealtimeTransportErrorCodes.TlsFailure => DisconnectReason.ConnectFailed,
        RealtimeTransportErrorCodes.UnauthorizedPeer => DisconnectReason.ConnectFailed,
        RealtimeTransportErrorCodes.UnsupportedVersion => DisconnectReason.ConnectFailed,
        RealtimeTransportErrorCodes.InvalidState => DisconnectReason.TransportError,
        AudioErrorCodes.CapturePermissionDenied => DisconnectReason.MediaFlowLost,
        AudioErrorCodes.CaptureUnavailable => DisconnectReason.MediaFlowLost,
        AudioErrorCodes.PlaybackUnavailable => DisconnectReason.MediaFlowLost,
        AudioErrorCodes.AdapterFailed => DisconnectReason.MediaFlowLost,
        AudioErrorCodes.BufferUnavailable => DisconnectReason.MediaFlowLost,
        AudioErrorCodes.InvalidState => DisconnectReason.MediaFlowLost,
        DiscoveryErrorCodes.WifiUnavailable => DisconnectReason.NetworkChanged,
        DiscoveryErrorCodes.ServiceNotFound => DisconnectReason.ConnectFailed,
        DiscoveryErrorCodes.ResolveFailed => DisconnectReason.ConnectFailed,
        DiscoveryErrorCodes.PermissionDenied => DisconnectReason.ConnectFailed,
        DiscoveryErrorCodes.NsdUnavailable => DisconnectReason.ConnectFailed,
        DiscoveryErrorCodes.InvalidTxt => DisconnectReason.ConnectFailed,
        _ => DisconnectReason.TransportError
    };

    private async Task ReleaseCaptureAsync(IAudioCaptureSession? session)
    {
        if (session is null)
        {
            return;
        }

        await TryStopAsync(session.StopAsync);
        await ReleaseAsync(session);
    }

    private async Task ReleasePlaybackAsync(IAudioPlaybackSession? session)
    {
        if (session is null)
        {
            return;
        }

        await TryStopAsync(session.StopAsync);
        await ReleaseAsync(session);
    }

    private async Task ReleaseDiscoveryAsync(IPeerDiscoverySession? session)
    {
        if (session is null)
        {
            return;
        }

        await TryStopAsync(session.StopAsync);
        await ReleaseAsync(session);
    }

    private async Task ReleaseAdvertiserAsync(IPeerAdvertiserSession? session)
    {
        if (session is null)
        {
            return;
        }

        await TryStopAsync(session.StopAsync);
        await ReleaseAsync(session);
    }

    private async Task ReleaseTransportAsync(IRealtimeTransportSession? session)
    {
        if (session is null)
        {
            return;
        }

        try
        {
            await session.CloseAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            // Закрытие best-effort: ниже DisposeAsync обязан освободить ресурсы сессии.
            NotifyCleanupFailure(exception);
        }

        await ReleaseAsync(session);
    }

    private async Task ReleaseListenerAsync(IRealtimeTransportListenerSession? session) =>
        await ReleaseAsync(session);

    private async Task TryStopAsync(Func<CancellationToken, Task> stop)
    {
        try
        {
            await stop(CancellationToken.None);
        }
        catch (Exception exception)
        {
            // Stop — best-effort: DisposeAsync ниже обязан освободить ресурсы сеанса. Application
            // не логирует (нет ILogger); наблюдатель очистки получает исключение для безопасного
            // лога типа на стороне composition root.
            NotifyCleanupFailure(exception);
        }
    }

    private async Task ReleaseAsync(IAsyncDisposable? resource)
    {
        if (resource is null)
        {
            return;
        }

        try
        {
            await resource.DisposeAsync();
        }
        catch (Exception exception)
        {
            // Освобождение best-effort: сбой одного Dispose не должен блокировать освобождение
            // остальных ресурсов сеанса. Contract DisposeAsync адаптеров не предполагает исключений;
            // наблюдатель очистки получает исключение для безопасного лога типа.
            NotifyCleanupFailure(exception);
        }
    }

    private void NotifyCleanupFailure(Exception exception)
    {
        var observer = _cleanupFailureObserver;
        if (observer is null)
        {
            return;
        }

        try
        {
            observer(exception);
        }
        catch (Exception)
        {
            // Наблюдатель диагностики не должен ломать очистку ресурсов сеанса.
        }
    }

    private enum AttemptKind
    {
        Canceled,
        Stale,
        SetupFailure,
        TerminalFailure,
        SessionLost
    }

    private readonly record struct AttemptOutcome(
        AttemptKind Kind,
        Error? Error,
        DisconnectReason Reason,
        bool MediaFlowing)
    {
        public static AttemptOutcome Canceled => new(AttemptKind.Canceled, null, DisconnectReason.ManualStop, false);

        public static AttemptOutcome Stale => new(AttemptKind.Stale, null, DisconnectReason.NetworkChanged, false);

        public static AttemptOutcome SetupFailure(Error error) =>
            new(AttemptKind.SetupFailure, error, DisconnectReason.ConnectFailed, false);

        public static AttemptOutcome TerminalFailure(Error error) =>
            new(AttemptKind.TerminalFailure, error, DisconnectReason.MediaFlowLost, false);

        public static AttemptOutcome SessionLost(Error error, DisconnectReason reason, bool mediaFlowing) =>
            new(AttemptKind.SessionLost, error, reason, mediaFlowing);
    }
}
