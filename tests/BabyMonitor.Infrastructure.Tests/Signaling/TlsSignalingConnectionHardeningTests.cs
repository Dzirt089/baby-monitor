using System.Buffers.Binary;
using System.Net.Sockets;
using BabyMonitor.Infrastructure.Signaling;

namespace BabyMonitor.Infrastructure.Tests.Signaling;

/// <summary>
/// Тесты устойчивости TlsSignalingConnection: освобождение ресурсов при сбое/зависании flush
/// и закрытие соединения при нарушении протокола кадров.
/// </summary>
public sealed class TlsSignalingConnectionHardeningTests
{
    [Fact]
    public async Task DisposeAsync_при_исключении_flush_всё_равно_освобождает_stream()
    {
        using var keys = new FakePairingKeyStore();
        var stream = new ScriptedStream
        {
            OnFlush = _ => new ValueTask(Task.FromException(new InvalidOperationException("flush failed")))
        };
        var connection = CreateConnection(stream, keys);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await connection.DisposeAsync());

        Assert.Equal("flush failed", exception.Message);
        Assert.True(stream.IsDisposed, "Поток обязан освобождаться даже при исключении flush.");
        Assert.Equal(1, stream.DisposeCount);
    }

    [Fact]
    public async Task DisposeAsync_зависший_flush_ограничен_таймаутом_и_освобождает_stream()
    {
        using var keys = new FakePairingKeyStore();
        var neverCompletes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream
        {
            OnFlush = _ => new ValueTask(neverCompletes.Task)
        };
        var connection = CreateConnection(stream, keys);

        await connection.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));

        Assert.True(stream.IsDisposed, "Зависший flush не должен оставлять поток неосвобождённым.");
        Assert.Equal(1, stream.DisposeCount);
    }

    [Fact]
    public async Task FrameCodec_пишет_кадр_одним_буфером_и_одним_WriteAsync()
    {
        var payload = new byte[] { 1, 2, 3, 4 };
        var stream = new ScriptedStream();

        await SignalingFrameCodec.WriteAsync(stream, SignalingFrameType.Settings, payload, CancellationToken.None);

        Assert.Equal(1, stream.WriteCalls);
        var written = Assert.Single(stream.Writes);
        var expected = new byte[SignalingProtocol.FrameHeaderBytes + payload.Length];
        expected[0] = (byte)SignalingFrameType.Settings;
        BinaryPrimitives.WriteUInt32BigEndian(expected.AsSpan(1), (uint)payload.Length);
        payload.CopyTo(expected.AsSpan(SignalingProtocol.FrameHeaderBytes));
        Assert.Equal(expected, written);
    }

    [Fact]
    public async Task Ошибка_протокола_при_чтении_закрывает_соединение_и_не_оставляет_поток_открытым()
    {
        using var keys = new FakePairingKeyStore();
        var stream = new ScriptedStream();
        var header = new byte[SignalingProtocol.FrameHeaderBytes];
        header[0] = (byte)SignalingFrameType.Hello;
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(1), (uint)(SignalingProtocol.MaxControlBytes + 1));
        stream.EnqueueRead(header);
        var connection = CreateConnection(stream, keys);

        await Assert.ThrowsAsync<SignalingProtocolException>(
            async () => await connection.ReceiveAsync(CancellationToken.None));

        Assert.True(connection.IsClosed, "Нарушение протокола должно помечать соединение закрытым.");
        Assert.True(stream.IsDisposed, "Сломанное протоколом соединение не должно оставлять поток открытым.");
        await Assert.ThrowsAsync<SignalingConnectionClosedException>(
            async () => await connection.ReceiveAsync(CancellationToken.None));

        await connection.DisposeAsync();
    }

    private static TlsSignalingConnection CreateConnection(ScriptedStream stream, FakePairingKeyStore keys) =>
        new(
            new TcpClient(),
            stream,
            EphemeralTlsCertificate.Create(TimeProvider.System),
            keys.Identity);
}
