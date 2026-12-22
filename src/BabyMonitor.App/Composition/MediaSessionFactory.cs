using Android.Content;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Security;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Infrastructure.Audio;
using BabyMonitor.Infrastructure.Realtime;
using BabyMonitor.Infrastructure.Signaling;
using BabyMonitor.Platform.Android.Audio;
using BabyMonitor.Platform.Android.Connectivity;
using BabyMonitor.Platform.Android.Discovery;
using BabyMonitor.Platform.Android.Permissions;
using BabyMonitor.Platform.Android.Resources;
using BabyMonitor.Platform.Android.Security;

namespace BabyMonitor.App.Composition;

/// <summary>
/// Composition root media-сеанса (005 phase 2): по trusted store находит доверенного peer для роли,
/// собирает signaling identity с pinning-ом ожидаемого fingerprint, SIPSorcery transport/listener,
/// Android audio adapters, Opus codec, discovery и connectivity — и возвращает
/// <see cref="MonitoringMediaSession"/>. Вызывается из foreground service через
/// <see cref="IMonitoringMediaSessionFactoryProvider"/>; Activity не собирает media-зависимости.
/// </summary>
internal sealed class MediaSessionFactory : IMonitoringMediaSessionFactory
{
    private const string MediaLogTag = "BabyMonitor.Media";

    private readonly Context _context;
    private readonly IPairingKeyStore _keyStore;
    private readonly AndroidTrustedDeviceStore _trustedStore;
    private readonly TimeProvider _timeProvider = TimeProvider.System;
    private readonly IAudioDetectionSettings? _detectionSettings;
    private readonly ICryDetectionSettings? _crySettings;

    /// <summary>Создаёт фабрику media-сеансов приложения.</summary>
    /// <param name="context">Android context (Application; Activity не удерживается).</param>
    /// <param name="detectionSettings">
    /// Необязательный источник настроек детектора громкости Parent (D13: пресет чувствительности
    /// и авто-калибровка); null — настройки по умолчанию.
    /// </param>
    /// <param name="crySettings">
    /// Необязательный источник тумблера «Распознавать плач (ИИ)» (D14); null — ИИ включён.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> равен null.</exception>
    public MediaSessionFactory(
        Context context,
        IAudioDetectionSettings? detectionSettings = null,
        ICryDetectionSettings? crySettings = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context.ApplicationContext ?? context;
        _keyStore = new AndroidKeystorePairingKeyStore(
            name => AndroidStringResources.GetRequired(_context, name));
        _trustedStore = new AndroidTrustedDeviceStore(_context);
        _detectionSettings = detectionSettings;
        _crySettings = crySettings;
    }

    /// <inheritdoc />
    public async Task<Result<MonitoringMediaSession>> CreateAsync(
        DeviceRole role,
        CancellationToken cancellationToken)
    {
        if (role is not (DeviceRole.Child or DeviceRole.Parent))
        {
            return Result<MonitoringMediaSession>.Failure(new Error(
                MediaSessionErrorCodes.InvalidState,
                _context.GetString(Resource.String.media_session_invalid_role)));
        }

        var devices = await _trustedStore.GetAllAsync(cancellationToken).ConfigureAwait(false);
        if (!devices.IsSuccess)
        {
            return Result<MonitoringMediaSession>.Failure(new Error(
                MediaSessionErrorCodes.TrustedStoreFailed,
                _context.GetString(Resource.String.media_session_trusted_store_failed)));
        }

        var peerSelection = TrustedPeerSelector.Select(devices.Value, role);
        if (!peerSelection.IsSuccess)
        {
            return Result<MonitoringMediaSession>.Failure(MapPeerSelectionError(peerSelection.Error!));
        }

        var peer = peerSelection.Value;

        var peerFingerprint = peer.PeerIdentity.FingerprintSha256;
        Action<Exception> cleanupFailureObserver = exception =>
            global::Android.Util.Log.Warn(
                MediaLogTag,
                "Media cleanup failed: " + exception.GetType().Name);

        ConcentusAudioCodec? codec = null;
        AndroidConnectivityMonitor? connectivity = null;
        ICryClassifier? cryClassifier = null;
        try
        {
            var localNetworkPermission = new ContextLocalNetworkPermission(_context);
            var discovery = new NsdPeerDiscovery(_context, localNetworkPermission);
            var advertiser = new NsdPeerAdvertiser(_context, localNetworkPermission);
            var signalingIdentity = new SignalingIdentity(_keyStore, _trustedStore, peerFingerprint);
            var transportOptions = new SipsorceryTransportOptions(
                signalingOptions: new SignalingOptions(timeProvider: _timeProvider));
            var transport = new SipsorceryRealtimeTransport(signalingIdentity, transportOptions);
            var listener = new SipsorceryRealtimeTransportListener(signalingIdentity, transportOptions);
            var capture = new AndroidAudioCapture(_context);
            var playback = new AndroidAudioPlayback(_context);
            codec = new ConcentusAudioCodec();
            connectivity = new AndroidConnectivityMonitor(_context);
            if (role is DeviceRole.Parent)
            {
                // D14: модель читается из вшитого asset-а один раз; при любой ошибке загрузки
                // классификатор null — координатор остаётся на DSP-only fallback.
                cryClassifier = CreateCryClassifier();
            }

            var coordinator = new MonitoringMediaCoordinator(
                role,
                discovery,
                advertiser,
                transport,
                listener,
                capture,
                playback,
                codec,
                connectivity,
                // F14: per-instance jitter seed, чтобы Parent и Child не получали одинаковый
                // backoff и не ретраили синхронно. Случайный seed на каждый media-сеанс.
                new ReconnectPolicy(jitterSeed: Random.Shared.Next()),
                _timeProvider,
                peerFingerprint,
                // Единый источник heartbeat-порога: coordinator health/watchdog должен использовать
                // то же значение, что и transport (иначе алерты/детект срабатывают раньше времени).
                heartbeatTimeout: transportOptions.HeartbeatTimeout,
                cleanupFailureObserver: cleanupFailureObserver,
                detectionSettings: _detectionSettings,
                cryClassifier: cryClassifier,
                crySettings: _crySettings);

            // Успешный путь: владение codec, connectivity и классификатором плача переходит к сессии;
            // ниже их не освобождаем.
            return Result<MonitoringMediaSession>.Success(
                new MonitoringMediaSession(coordinator, codec, connectivity, cleanupFailureObserver));
        }
        catch (Exception)
        {
            // Создание зависимостей упало на середине: освобождаем то, что успели создать до сбоя
            // и ещё не передано в успешный результат, чтобы Android-ресурсы (codec, network callbacks,
            // ONNX-сессия) не остались висеть. Ошибки очистки только логируем — исходное исключение важнее.
            if (cryClassifier is not null)
            {
                try
                {
                    cryClassifier.Dispose();
                }
                catch (Exception cleanupException)
                {
                    cleanupFailureObserver(cleanupException);
                }
            }

            if (codec is not null)
            {
                try
                {
                    codec.Dispose();
                }
                catch (Exception cleanupException)
                {
                    cleanupFailureObserver(cleanupException);
                }
            }

            if (connectivity is not null)
            {
                try
                {
                    await connectivity.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception cleanupException)
                {
                    cleanupFailureObserver(cleanupException);
                }
            }

            throw;
        }
    }

    private Error MapPeerSelectionError(Error error)
    {
        // Контракт TrustedPeerSelector: только NoTrustedPeer и MultipleTrustedPeers.
        // Неожиданный код не маскируем чужым сообщением «нет устройств» — сохраняем безопасный
        // текст ошибки селектора (без ресурсов/PII) и исходный код.
        if (error.Code == MediaSessionErrorCodes.MultipleTrustedPeers)
        {
            return new Error(
                error.Code,
                _context.GetString(Resource.String.media_session_multiple_trusted_peers));
        }

        if (error.Code == MediaSessionErrorCodes.NoTrustedPeer)
        {
            return new Error(
                error.Code,
                _context.GetString(Resource.String.media_session_no_trusted_peer));
        }

        return error;
    }

    private ICryClassifier? CreateCryClassifier()
    {
        try
        {
            var (modelBytes, contract) = CryModelAssets.Load(_context.Assets!);
            var classifier = new OnnxCryClassifier(modelBytes, contract);
            if (!classifier.IsAvailable)
            {
                classifier.Dispose();
                return null;
            }

            return classifier;
        }
        catch (Exception exception)
        {
            // D14: ошибка загрузки/валидации модели не роняет сеанс — DSP-only fallback; в лог
            // попадает только тип исключения (без аудио, путей и PII).
            global::Android.Util.Log.Warn(MediaLogTag, "Cry model unavailable: " + exception.GetType().Name);
            return null;
        }
    }
}
