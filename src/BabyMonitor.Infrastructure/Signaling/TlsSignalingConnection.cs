using System.Net.Sockets;
using System.Text;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Pairing;

namespace BabyMonitor.Infrastructure.Signaling;

/// <summary>
/// Установленное и аутентифицированное signaling-соединение поверх TLS (ADR-0007). Обе стороны уже
/// проверили identity peer: свойство <see cref="RemoteIdentity"/> содержит pinned публичную identity
/// из trusted store. SDP/ping/bye передаются только по TLS; соединение не логирует SDP и адреса.
/// </summary>
/// <remarks>
/// Чтение сообщений предполагает одного читателя (control/медиа-цикл адаптера); отправка
/// сериализуется внутренним семафором. Класс не является потокобезопасным для конкурентного
/// закрытия и отправки: закрытие идемпотентно.
/// </remarks>
public sealed class TlsSignalingConnection : IAsyncDisposable
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly TimeSpan DisposeFlushTimeout = TimeSpan.FromSeconds(1);

    private readonly TcpClient _tcpClient;
    private readonly Stream _stream;
    private readonly EphemeralTlsCertificate _localCertificate;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly SemaphoreSlim _receiveLock = new(1, 1);
    private int _closed;
    private int _resourcesReleased;

    internal TlsSignalingConnection(
        TcpClient tcpClient,
        Stream stream,
        EphemeralTlsCertificate localCertificate,
        DeviceIdentityPublicKey remoteIdentity)
    {
        ArgumentNullException.ThrowIfNull(tcpClient);
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(localCertificate);
        ArgumentNullException.ThrowIfNull(remoteIdentity);

        _tcpClient = tcpClient;
        _stream = stream;
        _localCertificate = localCertificate;
        RemoteIdentity = remoteIdentity;
    }

    /// <summary>Pinned публичная identity peer, проверенная по trusted store и assertion-у.</summary>
    public DeviceIdentityPublicKey RemoteIdentity { get; }

    /// <summary>Признак закрытого соединения.</summary>
    public bool IsClosed => Volatile.Read(ref _closed) == 1;

    /// <summary>Отправляет SDP offer.</summary>
    /// <param name="sessionDescription">SDP offer.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <exception cref="ArgumentException">SDP пуст.</exception>
    /// <exception cref="SignalingConnectionClosedException">Соединение закрыто.</exception>
    public async Task SendOfferAsync(string sessionDescription, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionDescription);
        await SendFrameAsync(SignalingFrameType.Offer, Encoding.UTF8.GetBytes(sessionDescription), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Отправляет SDP answer.</summary>
    /// <param name="sessionDescription">SDP answer.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <exception cref="ArgumentException">SDP пуст.</exception>
    /// <exception cref="SignalingConnectionClosedException">Соединение закрыто.</exception>
    public async Task SendAnswerAsync(string sessionDescription, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionDescription);
        await SendFrameAsync(SignalingFrameType.Answer, Encoding.UTF8.GetBytes(sessionDescription), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Отправляет control heartbeat ping.</summary>
    /// <param name="payload">Opaque control payload (не более 8 KiB); не содержит секретов.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <exception cref="ArgumentException">Payload превышает лимит control-сообщения.</exception>
    public Task SendPingAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        if (payload.Length > SignalingProtocol.MaxControlBytes)
        {
            throw new ArgumentException("Payload ping превышает лимит control-сообщения.", nameof(payload));
        }

        return SendFrameAsync(SignalingFrameType.Ping, payload, cancellationToken);
    }

    /// <summary>Отправляет pong с эхом payload ping.</summary>
    /// <param name="payload">Opaque control payload (не более 8 KiB).</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <exception cref="ArgumentException">Payload превышает лимит control-сообщения.</exception>
    public Task SendPongAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        if (payload.Length > SignalingProtocol.MaxControlBytes)
        {
            throw new ArgumentException("Payload pong превышает лимит control-сообщения.", nameof(payload));
        }

        return SendFrameAsync(SignalingFrameType.Pong, payload, cancellationToken);
    }

    /// <summary>Отправляет снимок настроек определения звука Parent → Child.</summary>
    /// <param name="settings">Снимок настроек.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> равен null.</exception>
    /// <exception cref="SignalingConnectionClosedException">Соединение закрыто.</exception>
    public Task SendSettingsAsync(AudioDetectionSettingsSnapshot settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return SendFrameAsync(
            SignalingFrameType.Settings,
            ControlPayloadCodec.EncodeAudioDetectionSettings(settings),
            cancellationToken);
    }

    /// <summary>Отправляет подтверждение полученных настроек определения звука.</summary>
    /// <param name="settings">Подтверждённый снимок настроек.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <exception cref="ArgumentNullException"><paramref name="settings"/> равен null.</exception>
    /// <exception cref="SignalingConnectionClosedException">Соединение закрыто.</exception>
    public Task SendSettingsAckAsync(AudioDetectionSettingsSnapshot settings, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return SendFrameAsync(
            SignalingFrameType.SettingsAck,
            ControlPayloadCodec.EncodeAudioDetectionSettings(settings),
            cancellationToken);
    }

    /// <summary>Отправляет состояние ИИ-детектора плача Child.</summary>
    /// <param name="signal">Состояние ИИ-детектора плача.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <exception cref="ArgumentNullException"><paramref name="signal"/> равен null.</exception>
    /// <exception cref="SignalingConnectionClosedException">Соединение закрыто.</exception>
    public Task SendCryStateAsync(CrySignal signal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return SendFrameAsync(
            SignalingFrameType.CryState,
            ControlPayloadCodec.EncodeCrySignal(signal),
            cancellationToken);
    }

    /// <summary>Отправляет подтверждение полученного состояния ИИ-детектора плача.</summary>
    /// <param name="signal">Подтверждённое состояние ИИ-детектора плача.</param>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <exception cref="ArgumentNullException"><paramref name="signal"/> равен null.</exception>
    /// <exception cref="SignalingConnectionClosedException">Соединение закрыто.</exception>
    public Task SendCryStateAckAsync(CrySignal signal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return SendFrameAsync(
            SignalingFrameType.CryStateAck,
            ControlPayloadCodec.EncodeCrySignal(signal),
            cancellationToken);
    }

    /// <summary>Отправляет bye — корректное завершение signaling-соединения.</summary>
    /// <param name="cancellationToken">Отмена операции.</param>
    public Task SendByeAsync(CancellationToken cancellationToken) =>
        SendFrameAsync(SignalingFrameType.Bye, ReadOnlyMemory<byte>.Empty, cancellationToken);

    internal Task SendErrorAsync(SignalingWireError wireError, CancellationToken cancellationToken) =>
        SendFrameAsync(SignalingFrameType.Error, SignalingProtocol.EncodeWireError(wireError), cancellationToken);

    /// <summary>
    /// Принимает одно сообщение. Завершение потока/закрытие соединения — typed
    /// <see cref="SignalingConnectionClosedException"/>; некорректный кадр — <see cref="SignalingProtocolException"/>.
    /// </summary>
    /// <param name="cancellationToken">Отмена операции.</param>
    /// <returns>Принятое сообщение.</returns>
    /// <exception cref="SignalingConnectionClosedException">Соединение закрыто peer-ом или локально.</exception>
    /// <exception cref="SignalingProtocolException">Нарушение формата/лимитов протокола.</exception>
    public async Task<SignalingMessage> ReceiveAsync(CancellationToken cancellationToken)
    {
        await _receiveLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfClosed();
            try
            {
                var frame = await SignalingFrameCodec.ReadAsync(_stream, cancellationToken).ConfigureAwait(false);
                return Decode(frame);
            }
            catch (SignalingProtocolException)
            {
                // Нарушение протокола оставляет payload непрочитанным в потоке: дальнейшие кадры
                // не имеют границ, поэтому соединение помечается сломанным и закрывается.
                Abort();
                throw;
            }
        }
        finally
        {
            _receiveLock.Release();
        }
    }

    /// <summary>
    /// Немедленно прерывает соединение без graceful flush: закрывает поток/сокет, чтобы
    /// отменить зависшие операции чтения/записи (используется при отказе сессии).
    /// </summary>
    internal void Abort()
    {
        Interlocked.Exchange(ref _closed, 1);
        ReleaseResources();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1)
        {
            ReleaseResources();
            return;
        }

        try
        {
            // Peer мог закрыть соединение раньше, а залипший flush не должен блокировать
            // освобождение сокета/сертификата: flush ограничен по времени и в finally.
            await _stream
                .FlushAsync(CancellationToken.None)
                .WaitAsync(DisposeFlushTimeout)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or TimeoutException or OperationCanceledException)
        {
            // Локальное освобождение ресурсов важнее graceful flush.
        }
        finally
        {
            ReleaseResources();
        }
    }

    private void ReleaseResources()
    {
        if (Interlocked.Exchange(ref _resourcesReleased, 1) == 1)
        {
            return;
        }

        try
        {
            _stream.Dispose();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Best-effort освобождение остальных ресурсов важнее ошибки одного Dispose.
        }

        try
        {
            _tcpClient.Dispose();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Best-effort освобождение остальных ресурсов важнее ошибки одного Dispose.
        }

        try
        {
            _localCertificate.Dispose();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Best-effort освобождение остальных ресурсов важнее ошибки одного Dispose.
        }
    }

    private async Task SendFrameAsync(
        SignalingFrameType frameType,
        ReadOnlyMemory<byte> payload,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfClosed();
            await SignalingFrameCodec.WriteAsync(_stream, frameType, payload, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private static SignalingMessage Decode(SignalingFrame frame)
    {
        return frame.FrameType switch
        {
            SignalingFrameType.Offer => SignalingMessage.CreateOffer(DecodeSessionDescription(frame.Payload)),
            SignalingFrameType.Answer => SignalingMessage.CreateAnswer(DecodeSessionDescription(frame.Payload)),
            SignalingFrameType.Ping => SignalingMessage.CreatePing(frame.Payload),
            SignalingFrameType.Pong => SignalingMessage.CreatePong(frame.Payload),
            SignalingFrameType.Bye => SignalingMessage.CreateBye(),
            SignalingFrameType.Error => SignalingMessage.CreateError(SignalingProtocol.DecodeWireError(frame.Payload)),
            SignalingFrameType.Settings => SignalingMessage.CreateSettings(DecodeSettingsPayload(frame.Payload)),
            SignalingFrameType.SettingsAck => SignalingMessage.CreateSettingsAck(DecodeSettingsPayload(frame.Payload)),
            SignalingFrameType.CryState => SignalingMessage.CreateCryState(DecodeCrySignalPayload(frame.Payload)),
            SignalingFrameType.CryStateAck => SignalingMessage.CreateCryStateAck(DecodeCrySignalPayload(frame.Payload)),
            _ => throw new SignalingProtocolException("Неожиданный тип signaling-кадра.")
        };
    }

    private static ReadOnlyMemory<byte> DecodeSettingsPayload(byte[] payload)
    {
        _ = ControlPayloadCodec.DecodeAudioDetectionSettings(payload);
        return payload;
    }

    private static ReadOnlyMemory<byte> DecodeCrySignalPayload(byte[] payload)
    {
        _ = ControlPayloadCodec.DecodeCrySignal(payload);
        return payload;
    }

    private static string DecodeSessionDescription(byte[] payload)
    {
        if (payload.Length == 0)
        {
            throw new SignalingProtocolException("Пустой SDP в signaling-сообщении.");
        }

        try
        {
            return Utf8.GetString(payload);
        }
        catch (DecoderFallbackException)
        {
            throw new SignalingProtocolException("SDP не является корректным UTF-8.");
        }
    }

    private void ThrowIfClosed()
    {
        if (IsClosed)
        {
            throw new SignalingConnectionClosedException("Signaling-соединение закрыто.");
        }
    }
}
