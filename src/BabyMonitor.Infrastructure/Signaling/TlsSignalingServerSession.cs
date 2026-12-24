using System.Net;
using System.Net.Sockets;
using BabyMonitor.Application.Results;

namespace BabyMonitor.Infrastructure.Signaling;

/// <summary>
/// Активное прослушивание signaling-порта (Child). Принимает одно доверенное подключение:
/// после успешного <see cref="AcceptAsync"/> повторный вызов возвращает invalid_state. Отказ peer-а
/// (недоверенная identity, malformed кадр, timeout) возвращается типизированной ошибкой и не
/// закрывает listener — Application/reconnect-политика решает, продолжать ли ожидание.
/// </summary>
/// <remarks>
/// Ожидание TCP-подключения ограничено только отменой вызывающего токена/Dispose: Child обязан
/// оставаться в ожидании Parent (Advertising) произвольно долго. <see cref="SignalingOptions.HandshakeTimeout"/>
/// применяется только к TLS handshake и identity assertion уже подключившегося peer-а.
/// </remarks>
public sealed class TlsSignalingServerSession : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly SignalingIdentity _identity;
    private readonly SignalingOptions _options;
    private readonly SemaphoreSlim _acceptLock = new(1, 1);
    private readonly CancellationTokenSource _lifetimeCts = new();
    private int _accepted;
    private int _disposed;

    internal TlsSignalingServerSession(
        TcpListener listener,
        int boundPort,
        SignalingIdentity identity,
        SignalingOptions options)
    {
        ArgumentNullException.ThrowIfNull(listener);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(options);

        _listener = listener;
        BoundPort = boundPort;
        _identity = identity;
        _options = options;
    }

    /// <summary>Фактический локальный порт signaling (публикуется через NSD).</summary>
    public int BoundPort { get; }

    /// <summary>
    /// Ожидает одно доверенное подключение и выполняет TLS + identity assertion. Ожидание TCP peer-а
    /// не ограничено <see cref="SignalingOptions.HandshakeTimeout"/> (только отмена/Dispose); таймаут
    /// применяется к TLS+hello после TCP-подключения. После успеха listener больше не принимает
    /// соединения.
    /// </summary>
    /// <param name="cancellationToken">Отмена ожидания.</param>
    /// <returns>Аутентифицированное signaling-соединение либо типизированная ошибка.</returns>
    public Task<Result<TlsSignalingConnection>> AcceptAsync(CancellationToken cancellationToken) =>
        AcceptCoreAsync(markAccepted: true, cancellationToken);

    /// <summary>
    /// Принимает соединение, но не «расходует» listener (внутренний путь media-адаптера: после
    /// отказа media-handshake listener остаётся пригодным для повтора). Успех фиксируется
    /// вызывающим через <see cref="MarkAccepted"/> только после полной media-сессии.
    /// </summary>
    internal Task<Result<TlsSignalingConnection>> AcceptUncommittedAsync(CancellationToken cancellationToken) =>
        AcceptCoreAsync(markAccepted: false, cancellationToken);

    /// <summary>Фиксирует единственное успешное принятое соединение (после media-handshake).</summary>
    internal void MarkAccepted() => Interlocked.Exchange(ref _accepted, 1);

    private async Task<Result<TlsSignalingConnection>> AcceptCoreAsync(
        bool markAccepted,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _acceptLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _disposed) == 1 || Volatile.Read(ref _accepted) == 1)
            {
                return Result<TlsSignalingConnection>.Failure(SignalingErrors.InvalidState());
            }

            // Dispose/Stop отменяет и ожидание TCP, и cooldown, и handshake: незавершённый Accept
            // не висит после остановки listener-а.
            using var lifetimeLinkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _lifetimeCts.Token);
            var linkedToken = lifetimeLinkedCts.Token;
            using var acceptCts = CancellationTokenSource.CreateLinkedTokenSource(linkedToken);
            var pending = new List<PendingHandshake>();
            Task<TcpClient>? acceptTask = null;
            try
            {
                Result<TlsSignalingConnection>? lastFailure = null;
                while (true)
                {
                    linkedToken.ThrowIfCancellationRequested();

                    // TCP accept не ждёт завершения handshake: залипший rogue-пир не блокирует
                    // приём следующего подключения (легитимного Parent).
                    if (acceptTask is null && pending.Count < _options.MaxPendingHandshakes)
                    {
                        acceptTask = _listener.AcceptTcpClientAsync(acceptCts.Token).AsTask();
                    }

                    var waitTasks = new List<Task>(pending.Count + 1);
                    foreach (var item in pending)
                    {
                        waitTasks.Add(item.Task);
                    }

                    if (acceptTask is not null)
                    {
                        waitTasks.Add(acceptTask);
                    }

                    if (waitTasks.Count == 0)
                    {
                        await Task.Delay(Timeout.Infinite, linkedToken).ConfigureAwait(false);
                        continue;
                    }

                    var completed = await Task.WhenAny(waitTasks).ConfigureAwait(false);
                    if (acceptTask is not null && ReferenceEquals(completed, acceptTask))
                    {
                        var acceptedClient = await acceptTask.ConfigureAwait(false);
                        acceptTask = null;
                        acceptedClient.NoDelay = true;
                        var source = ReadRemoteAddress(acceptedClient);
                        if (source is null
                            || pending.Count(item => item.Source.Equals(source)) >= _options.MaxPendingPerSource)
                        {
                            acceptedClient.Dispose();
                            continue;
                        }

                        var handshakeCts = CancellationTokenSource.CreateLinkedTokenSource(linkedToken);
                        handshakeCts.CancelAfter(_options.HandshakeTimeout);
                        var handshakeTask = RunHandshakeAsync(acceptedClient, handshakeCts, cancellationToken);
                        pending.Add(new PendingHandshake(source, acceptedClient, handshakeTask, handshakeCts));
                        continue;
                    }

                    var completedItems = pending.Where(item => item.Task.IsCompleted).ToArray();
                    foreach (var item in completedItems)
                    {
                        pending.Remove(item);
                        var handshakeResult = await item.Task.ConfigureAwait(false);
                        if (handshakeResult.IsSuccess)
                        {
                            // Владение сокетом перешло signaling-соединению: закрываем только
                            // остальные незавершённые handshake-и.
                            foreach (var other in pending)
                            {
                                other.CancelAndClose();
                            }

                            pending.Clear();
                            if (markAccepted)
                            {
                                MarkAccepted();
                            }

                            return handshakeResult;
                        }

                        item.CancelAndClose();
                        lastFailure = handshakeResult;
                    }

                    if (pending.Count == 0 && lastFailure is not null)
                    {
                        // Rate-limit LAN flood/rogue handshake: пауза перед возвратом ошибки и следующим
                        // Accept. Caller cancellation пробрасывается как OCE, Dispose паузу прерывает
                        // (типизированный отказ уже известен и возвращается сразу).
                        await WaitFailedHandshakeCooldownAsync(linkedToken, cancellationToken).ConfigureAwait(false);
                        return lastFailure;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Отмена вызывающего токена: контракт AcceptAsync — OperationCanceledException.
                throw;
            }
            catch (OperationCanceledException)
            {
                // Dispose/Stop отменил ожидание: typed invalid_state, не signaling_timeout.
                return Result<TlsSignalingConnection>.Failure(SignalingErrors.InvalidState());
            }
            catch (ObjectDisposedException)
            {
                return Result<TlsSignalingConnection>.Failure(SignalingErrors.InvalidState());
            }
            catch (SocketException) when (cancellationToken.IsCancellationRequested || Volatile.Read(ref _disposed) == 1)
            {
                // Остановка listener-а во время ожидания: для вызывающего это invalid_state,
                // а не недоступность peer-а.
                return Result<TlsSignalingConnection>.Failure(SignalingErrors.InvalidState());
            }
            catch (SocketException)
            {
                return Result<TlsSignalingConnection>.Failure(SignalingErrors.PeerUnavailable());
            }
            catch (IOException)
            {
                return Result<TlsSignalingConnection>.Failure(SignalingErrors.TlsFailure());
            }
            finally
            {
                acceptCts.Cancel();
                DisposeAcceptTask(acceptTask);
                foreach (var item in pending)
                {
                    item.CancelAndClose();
                }

                pending.Clear();
            }
        }
        finally
        {
            _acceptLock.Release();
        }
    }

    private async Task<Result<TlsSignalingConnection>> RunHandshakeAsync(
        TcpClient tcpClient,
        CancellationTokenSource handshakeCts,
        CancellationToken callerToken)
    {
        try
        {
            try
            {
                return await SignalingHandshake
                    .AcceptAsync(tcpClient, _identity, _options, handshakeCts.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!callerToken.IsCancellationRequested
                                                      && Volatile.Read(ref _disposed) == 0)
            {
                // Истёк HandshakeTimeout (TLS+hello не завершились) — typed signaling_timeout.
                return Result<TlsSignalingConnection>.Failure(SignalingErrors.SignalingTimeout());
            }
            catch (OperationCanceledException)
            {
                return Result<TlsSignalingConnection>.Failure(SignalingErrors.InvalidState());
            }
        }
        catch (ObjectDisposedException)
        {
            return Result<TlsSignalingConnection>.Failure(SignalingErrors.InvalidState());
        }
        catch (SocketException)
        {
            return Result<TlsSignalingConnection>.Failure(SignalingErrors.PeerUnavailable());
        }
        catch (IOException)
        {
            return Result<TlsSignalingConnection>.Failure(SignalingErrors.TlsFailure());
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Result<TlsSignalingConnection>.Failure(SignalingErrors.TlsFailure());
        }
        finally
        {
            handshakeCts.Dispose();
        }
    }

    private static IPAddress? ReadRemoteAddress(TcpClient tcpClient)
    {
        try
        {
            return tcpClient.Client.RemoteEndPoint is IPEndPoint endpoint ? endpoint.Address : null;
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
            return null;
        }
    }

    private static void DisposeAcceptTask(Task<TcpClient>? acceptTask)
    {
        if (acceptTask is not null)
        {
            _ = ObserveAndDisposeAcceptedClientAsync(acceptTask);
        }
    }

    /// <summary>
    /// Наблюдает отменённый accept: если сокет успел приняться после отмены, закрывает его;
    /// ошибки/отмена наблюдаются, чтобы не оставлять unobserved task exception.
    /// </summary>
    internal static async Task ObserveAndDisposeAcceptedClientAsync(Task<TcpClient> acceptTask)
    {
        ArgumentNullException.ThrowIfNull(acceptTask);
        try
        {
            var acceptedClient = await acceptTask.ConfigureAwait(false);
            acceptedClient.Dispose();
        }
        catch (OperationCanceledException)
        {
            // Accept отменён при успешном accept другого peer/Dispose.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Ошибка accept уже отражена в контракте/наблюдаема; ресурсов кроме сокета нет.
        }
    }

    /// <summary>
    /// Наблюдает отменённый handshake: при гонке с успешным accept handshake мог успеть
    /// вернуть <see cref="TlsSignalingConnection"/> — его нужно освободить целиком
    /// (stream/сертификат/TcpClient), а не только закрыть исходный TcpClient.
    /// </summary>
    internal static async Task ObserveCanceledHandshakeAsync(Task<Result<TlsSignalingConnection>> handshakeTask)
    {
        ArgumentNullException.ThrowIfNull(handshakeTask);
        try
        {
            var result = await handshakeTask.ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                return;
            }

            try
            {
                await result.Value.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Соединение уже не будет возвращено вызывающему: освобождение best-effort.
            }
        }
        catch (OperationCanceledException)
        {
            // Handshake отменён при успешном accept другого peer/Dispose.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Исключение отменённого handshake наблюдаемо; SignalingHandshake сам освобождает ресурсы.
        }
    }

    private sealed class PendingHandshake
    {
        private readonly TcpClient _tcpClient;
        private readonly CancellationTokenSource _handshakeCts;

        public PendingHandshake(
            IPAddress source,
            TcpClient tcpClient,
            Task<Result<TlsSignalingConnection>> task,
            CancellationTokenSource handshakeCts)
        {
            Source = source;
            _tcpClient = tcpClient;
            Task = task;
            _handshakeCts = handshakeCts;
        }

        public IPAddress Source { get; }

        public Task<Result<TlsSignalingConnection>> Task { get; }

        public void CancelAndClose()
        {
            try
            {
                _handshakeCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Handshake уже завершился и освободил CTS.
            }

            try
            {
                _tcpClient.Dispose();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Закрытие сокета rogue-подключения best-effort.
            }

            // Если гонка с отменой пропустила поздний успешный handshake, освобождаем
            // полученное TlsSignalingConnection целиком (stream/сертификат/TcpClient).
            _ = ObserveCanceledHandshakeAsync(Task);
        }
    }

    /// <summary>
    /// Пауза после неудачного TLS/handshake. Caller cancellation пробрасывает OCE (без задержки),
    /// Dispose отменяет паузу через lifetime-токен: известный typed-отказ возвращается сразу.
    /// </summary>
    private async Task WaitFailedHandshakeCooldownAsync(
        CancellationToken linkedToken,
        CancellationToken callerToken)
    {
        try
        {
            await Task.Delay(_options.FailedHandshakeCooldown, _options.TimeProvider, linkedToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!callerToken.IsCancellationRequested)
        {
            // Dispose/Stop прервал cooldown: возвращаем уже известный типизированный отказ без задержки.
        }
    }

    /// <summary>Останавливает прослушивание и освобождает порт; безопасно вызывать повторно.</summary>
    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return ValueTask.CompletedTask;
        }

        // Отмена lifetime будит ожидающий TCP accept / cooldown / handshake: Dispose не ждёт их.
        _lifetimeCts.Cancel();
        try
        {
            _listener.Stop();
        }
        catch (SocketException)
        {
            // Порт уже освобождён: повторная остановка listener-а не является ошибкой.
        }

        // Семафор сериализации Accept и lifetime-источник не освобождаются: SemaphoreSlim без
        // WaitHandle не требует Dispose, а Dispose CTS гонялся бы с уже ожидающим AcceptAsync
        // (сам CTS не содержит таймеров и не удерживает ресурсы).
        return ValueTask.CompletedTask;
    }
}
