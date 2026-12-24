using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Results;
using BabyMonitor.Infrastructure.Signaling;

namespace BabyMonitor.Infrastructure.Tests.Signaling;

/// <summary>
/// Тесты устойчивости signaling-listener к rogue-подключениям: параллельные handshake-и с
/// лимитами не позволяют одному залипшему TCP-подключению заблокировать доверенного peer.
/// </summary>
public sealed class TlsSignalingServerHardeningTests
{
    [Fact]
    public async Task I07_залипший_rogue_handshake_не_блокирует_приём_легитимного_peer()
    {
        using var peers = new SignalingTestPeers();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var options = new SignalingOptions(
            handshakeTimeout: TimeSpan.FromSeconds(5),
            failedHandshakeCooldown: TimeSpan.FromMilliseconds(100));
        var serverSession = await SignalingLoopbackHarness.StartServerAsync(
            peers.CreateChildIdentity(),
            options,
            timeout.Token);
        await using var _ = serverSession;
        using var rogue = new TcpClient();
        await rogue.ConnectAsync(IPAddress.Loopback, serverSession.BoundPort, timeout.Token);

        var acceptTask = serverSession.AcceptAsync(timeout.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(200));

        var client = new TlsSignalingClient(
            new TransportEndpoint("127.0.0.1", serverSession.BoundPort),
            peers.CreateParentIdentity(),
            new SignalingOptions(TimeSpan.FromSeconds(5)));
        var clientTask = client.ConnectAsync(timeout.Token);
        var acceptResult = await acceptTask.WaitAsync(TimeSpan.FromSeconds(2));
        var clientResult = await clientTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(acceptResult.IsSuccess, "Легитимный peer должен приниматься при залипшем rogue: " + acceptResult.Error?.Code);
        Assert.True(clientResult.IsSuccess, "Клиент должен подключиться при залипшем rogue: " + clientResult.Error?.Code);
        await clientResult.Value.DisposeAsync();
        await acceptResult.Value.DisposeAsync();
    }

    [Fact]
    public void I07_bind_и_лимиты_ожидающих_handshake_конфигурируются_и_валидируются()
    {
        var options = new SignalingOptions(
            bindAddress: IPAddress.Loopback,
            maxPendingHandshakes: 3,
            maxPendingPerSource: 1);

        Assert.Equal(IPAddress.Loopback, options.BindAddress);
        Assert.Equal(3, options.MaxPendingHandshakes);
        Assert.Equal(1, options.MaxPendingPerSource);
        Assert.Throws<ArgumentOutOfRangeException>(() => new SignalingOptions(maxPendingHandshakes: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SignalingOptions(maxPendingHandshakes: 2, maxPendingPerSource: 3));
    }

    [Fact]
    public async Task I07_отменённый_handshake_с_поздним_успехом_освобождает_TlsSignalingConnection_целиком()
    {
        using var keys = new FakePairingKeyStore();
        var stream = new ScriptedStream();
        var connection = new TlsSignalingConnection(
            new TcpClient(),
            stream,
            EphemeralTlsCertificate.Create(TimeProvider.System),
            keys.Identity);
        var handshake = new TaskCompletionSource<Result<TlsSignalingConnection>>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var cleanup = TlsSignalingServerSession.ObserveCanceledHandshakeAsync(handshake.Task);
        handshake.TrySetResult(Result<TlsSignalingConnection>.Success(connection));
        await cleanup.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(connection.IsClosed);
        Assert.True(stream.IsDisposed, "Поздний успешный handshake обязан освобождать stream/сертификат, а не только TcpClient.");
    }

    [Fact]
    public async Task I07_отменённый_accept_с_поздним_клиентом_освобождает_TcpClient()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var connector = new TcpClient();
        var accept = listener.AcceptTcpClientAsync();
        await connector.ConnectAsync(IPAddress.Loopback, port);
        using var accepted = await accept;
        var safeHandle = accepted.Client.SafeHandle;
        Assert.False(safeHandle.IsClosed);
        var lateAccept = new TaskCompletionSource<TcpClient>(TaskCreationOptions.RunContinuationsAsynchronously);

        var cleanup = TlsSignalingServerSession.ObserveAndDisposeAcceptedClientAsync(lateAccept.Task);
        lateAccept.TrySetResult(accepted);
        await cleanup.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(safeHandle.IsClosed, "Поздний успешный accept обязан закрывать TcpClient.");
    }

    [Fact]
    public async Task I07_лимит_pending_на_источник_закрывает_лишнее_подключение()
    {
        using var peers = new SignalingTestPeers();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var acceptCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var options = new SignalingOptions(
            handshakeTimeout: TimeSpan.FromSeconds(5),
            failedHandshakeCooldown: TimeSpan.FromMilliseconds(100),
            maxPendingHandshakes: 2,
            maxPendingPerSource: 1);
        var serverSession = await SignalingLoopbackHarness.StartServerAsync(
            peers.CreateChildIdentity(),
            options,
            timeout.Token);
        await using var _ = serverSession;
        using var rogue1 = new TcpClient();
        await rogue1.ConnectAsync(IPAddress.Loopback, serverSession.BoundPort, timeout.Token);
        var acceptTask = serverSession.AcceptAsync(acceptCts.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(200));

        using var rogue2 = new TcpClient();
        await rogue2.ConnectAsync(IPAddress.Loopback, serverSession.BoundPort, timeout.Token);
        var buffer = new byte[1];
        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        readCts.CancelAfter(TimeSpan.FromSeconds(2));
        var read = await rogue2.GetStream().ReadAsync(buffer, readCts.Token);

        Assert.Equal(0, read);

        await acceptCts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await acceptTask.WaitAsync(TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task I07_лимит_общего_числа_pending_не_принимает_новые_пока_занят()
    {
        using var peers = new SignalingTestPeers();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var options = new SignalingOptions(
            handshakeTimeout: TimeSpan.FromSeconds(4),
            failedHandshakeCooldown: TimeSpan.FromMilliseconds(100),
            maxPendingHandshakes: 1,
            maxPendingPerSource: 1);
        var serverSession = await SignalingLoopbackHarness.StartServerAsync(
            peers.CreateChildIdentity(),
            options,
            timeout.Token);
        await using var _ = serverSession;
        using var rogue = new TcpClient();
        await rogue.ConnectAsync(IPAddress.Loopback, serverSession.BoundPort, timeout.Token);
        var firstAccept = serverSession.AcceptAsync(timeout.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(200));

        var client = new TlsSignalingClient(
            new TransportEndpoint("127.0.0.1", serverSession.BoundPort),
            peers.CreateParentIdentity(),
            new SignalingOptions(TimeSpan.FromSeconds(5)));
        var clientTask = client.ConnectAsync(timeout.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(400));

        Assert.False(clientTask.IsCompleted, "При maxPendingHandshakes=1 второй peer не должен обрабатываться, пока слот занят.");

        rogue.Close();
        var firstResult = await firstAccept.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(firstResult.IsSuccess);
        var secondAccept = await serverSession.AcceptAsync(timeout.Token).WaitAsync(TimeSpan.FromSeconds(5));
        var clientResult = await clientTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(secondAccept.IsSuccess, "Повторный Accept должен принять ожидающего peer: " + secondAccept.Error?.Code);
        Assert.True(clientResult.IsSuccess, "Клиент должен подключиться после освобождения слота: " + clientResult.Error?.Code);
        await clientResult.Value.DisposeAsync();
        await secondAccept.Value.DisposeAsync();
    }

    [Fact]
    public async Task I07_после_rogue_ошибки_соблюдается_cooldown()
    {
        using var peers = new SignalingTestPeers();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var options = new SignalingOptions(
            handshakeTimeout: TimeSpan.FromSeconds(5),
            failedHandshakeCooldown: TimeSpan.FromMilliseconds(200));
        var serverSession = await SignalingLoopbackHarness.StartServerAsync(
            peers.CreateChildIdentity(),
            options,
            timeout.Token);
        await using var _ = serverSession;
        var stopwatch = Stopwatch.StartNew();

        var acceptTask = serverSession.AcceptAsync(timeout.Token);
        using (var rogue = new TcpClient())
        {
            await rogue.ConnectAsync(IPAddress.Loopback, serverSession.BoundPort, timeout.Token);
            rogue.Close();
        }

        var result = await acceptTask.WaitAsync(TimeSpan.FromSeconds(5));
        stopwatch.Stop();

        Assert.False(result.IsSuccess);
        Assert.True(stopwatch.Elapsed >= TimeSpan.FromMilliseconds(150), "Cooldown после rogue не соблюдён: " + stopwatch.ElapsedMilliseconds + " мс.");
    }

    [Fact]
    public async Task I07_bind_на_loopback_реально_слушает_только_loopback()
    {
        using var peers = new SignalingTestPeers();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var options = new SignalingOptions(
            handshakeTimeout: TimeSpan.FromSeconds(5),
            bindAddress: IPAddress.Loopback);
        var serverSession = await SignalingLoopbackHarness.StartServerAsync(
            peers.CreateChildIdentity(),
            options,
            timeout.Token);
        await using var _ = serverSession;

        using (var loopback = new TcpClient())
        {
            await loopback.ConnectAsync(IPAddress.Loopback, serverSession.BoundPort, timeout.Token);
            Assert.True(loopback.Connected);
        }

        var nonLoopback = NetworkInterface.GetAllNetworkInterfaces()
            .Where(networkInterface => networkInterface.OperationalStatus == OperationalStatus.Up)
            .SelectMany(networkInterface => networkInterface.GetIPProperties().UnicastAddresses)
            .Select(address => address.Address)
            .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address));
        if (nonLoopback is not null)
        {
            var connectedToNonLoopback = false;
            try
            {
                using var other = new TcpClient();
                using var connectCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(700));
                await other.ConnectAsync(nonLoopback, serverSession.BoundPort, connectCts.Token);
                connectedToNonLoopback = other.Connected;
            }
            catch (Exception exception) when (exception is SocketException or OperationCanceledException)
            {
                // Ожидаемо: listener не слушает LAN-адрес (отказ или таймаут маршрута).
            }

            Assert.False(
                connectedToNonLoopback,
                $"BindAddress=Loopback не должен принимать подключения на LAN-адресе {nonLoopback}.");
        }
    }
}
