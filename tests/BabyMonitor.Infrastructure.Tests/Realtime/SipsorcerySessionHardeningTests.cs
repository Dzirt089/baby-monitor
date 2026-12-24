using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Infrastructure.Realtime;
using BabyMonitor.Infrastructure.Signaling;
using BabyMonitor.Infrastructure.Tests.Signaling;
using SIPSorcery.Net;

namespace BabyMonitor.Infrastructure.Tests.Realtime;

/// <summary>
/// Тесты устойчивости SipsorceryRealtimeTransportSession: отказ сессии закрывает signaling и
/// отменяет зависшие control-отправки, heartbeat-таймаут не зависит от _sendLock, ошибки
/// подписчиков изолированы, ошибка записи heartbeat ping не фатальна до heartbeat-таймаута,
/// Close доводит очистку при сбое Dispose, Bye маппится в SessionClosed, а pump завершается до
/// освобождения ресурсов.
/// </summary>
public sealed class SipsorcerySessionHardeningTests
{
    [Fact]
    public async Task M13_Bye_от_peer_даёт_SessionClosed_а_не_MediaFlowLost()
    {
        using var keys = new FakePairingKeyStore();
        var stream = new ScriptedStream();
        var connection = CreateConnection(stream, keys);
        var options = NoHeartbeatOptions();
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;
        var failed = new TaskCompletionSource<Error?>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.StateChanged += (_, args) =>
        {
            if (args.State is RealtimeTransportState.Failed)
            {
                failed.TrySetResult(args.Error);
            }
        };

        stream.EnqueueRead(Frame(SignalingFrameType.Bye, ReadOnlySpan<byte>.Empty));
        var error = await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(error);
        Assert.Equal(RealtimeTransportErrorCodes.SessionClosed, error!.Code);
        Assert.Equal(RealtimeTransportState.Failed, session.State);
        Assert.Equal(RealtimeTransportErrorCodes.SessionClosed, session.LastError!.Code);
        Assert.True(connection.IsClosed, "FailSession обязан закрыть signaling-соединение.");
    }

    [Fact]
    public async Task I04_исключение_подписчика_control_события_не_ломает_сессию_и_не_глушит_остальных()
    {
        using var keys = new FakePairingKeyStore();
        var stream = new ScriptedStream();
        var connection = CreateConnection(stream, keys);
        var options = NoHeartbeatOptions();
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;

        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.High,
            autoCalibrate: false,
            cryAiEnabled: true);
        var settingsReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.SettingsReceived += (_, _) => throw new InvalidOperationException("subscriber failed");
        session.SettingsReceived += (_, _) => settingsReceived.TrySetResult();

        stream.EnqueueRead(Frame(
            SignalingFrameType.Settings,
            ControlPayloadCodec.EncodeAudioDetectionSettings(settings)));
        await settingsReceived.Task.WaitAsync(TimeSpan.FromSeconds(3));

        var heartbeatReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.HeartbeatReceived += (_, _) => throw new InvalidOperationException("heartbeat subscriber failed");
        session.HeartbeatReceived += (_, _) => heartbeatReceived.TrySetResult();

        stream.EnqueueRead(Frame(SignalingFrameType.Pong, ReadOnlySpan<byte>.Empty));
        await heartbeatReceived.Task.WaitAsync(TimeSpan.FromSeconds(3));

        await Task.Delay(TimeSpan.FromMilliseconds(100));

        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.Null(session.LastError);
    }

    [Fact]
    public async Task I05_сбой_Dispose_signaling_не_оставляет_Close_task_faulted_и_доводит_очистку()
    {
        using var keys = new FakePairingKeyStore();
        var stream = new ScriptedStream();
        stream.OnFlush = _ => stream.FlushCalls <= 1
            ? ValueTask.CompletedTask
            : ValueTask.FromException(new InvalidOperationException("dispose flush failed"));
        var connection = CreateConnection(stream, keys);
        var options = NoHeartbeatOptions();
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.StateChanged += (_, args) =>
        {
            if (args.State is RealtimeTransportState.Closed)
            {
                closed.TrySetResult();
            }
        };

        await session.CloseAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(RealtimeTransportState.Closed, session.State);
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await session.CloseAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task I01_heartbeat_таймаут_срабатывает_при_залипшем_TLS_write_и_отменяет_control_отправки()
    {
        using var keys = new FakePairingKeyStore();
        var pingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream
        {
            OnWrite = async context =>
            {
                if (context.Buffer.Length > 0 && context.Buffer.Span[0] == (byte)SignalingFrameType.Ping)
                {
                    pingStarted.TrySetResult();
                    // Залипший TLS-write: не реагирует на токен операции, прерывается только Abort/Dispose.
                    await Task.Delay(Timeout.Infinite, context.DisposedToken).ConfigureAwait(false);
                }
            }
        };
        var connection = CreateConnection(stream, keys);
        var options = new SipsorceryTransportOptions(
            mediaConnectTimeout: TimeSpan.FromSeconds(5),
            rtpBindAddress: IPAddress.Loopback,
            signalingOptions: new SignalingOptions(TimeSpan.FromSeconds(5)),
            heartbeatInterval: TimeSpan.FromMilliseconds(50),
            heartbeatTimeout: TimeSpan.FromMilliseconds(300));
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;
        var failed = new TaskCompletionSource<Error?>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.StateChanged += (_, args) =>
        {
            if (args.State is RealtimeTransportState.Failed)
            {
                failed.TrySetResult(args.Error);
            }
        };

        await pingStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var pendingSend = session.SendSettingsAsync(
            new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Normal, autoCalibrate: false, cryAiEnabled: true),
            CancellationToken.None);

        var error = await failed.Task.WaitAsync(TimeSpan.FromSeconds(3));

        Assert.NotNull(error);
        Assert.Equal(RealtimeTransportErrorCodes.HeartbeatMissed, error!.Code);
        Assert.Equal(RealtimeTransportState.Failed, session.State);
        Assert.True(connection.IsClosed, "FailSession обязан прервать signaling, чтобы разблокировать TLS-write.");
        await Assert.ThrowsAsync<RealtimeTransportClosedException>(
            async () => await pendingSend.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task I11_Close_ждадает_завершения_pump_после_Abort_и_не_оставляет_активных_записей()
    {
        using var keys = new FakePairingKeyStore();
        var pingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream
        {
            OnWrite = async context =>
            {
                if (context.Buffer.Length > 0 && context.Buffer.Span[0] == (byte)SignalingFrameType.Ping)
                {
                    pingStarted.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, context.DisposedToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // Запоздалое завершение после Dispose: pump не должен трогать уже освобождённые объекты.
                        await Task.Delay(TimeSpan.FromMilliseconds(200)).ConfigureAwait(false);
                        throw;
                    }
                }
            }
        };
        var connection = CreateConnection(stream, keys);
        var options = new SipsorceryTransportOptions(
            mediaConnectTimeout: TimeSpan.FromSeconds(5),
            rtpBindAddress: IPAddress.Loopback,
            signalingOptions: new SignalingOptions(TimeSpan.FromSeconds(5)),
            heartbeatInterval: TimeSpan.FromMilliseconds(50),
            heartbeatTimeout: TimeSpan.FromSeconds(30));
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;

        await pingStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await session.CloseAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(RealtimeTransportState.Closed, session.State);
        Assert.Equal(0, stream.ActiveWrites);
    }

    [Fact]
    public async Task I11_при_pump_дольше_PumpShutdownTimeout_очистка_откладывается_до_фактического_завершения()
    {
        using var keys = new FakePairingKeyStore();
        var pingStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream
        {
            OnWrite = async context =>
            {
                if (context.Buffer.Length > 0 && context.Buffer.Span[0] == (byte)SignalingFrameType.Ping)
                {
                    pingStarted.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, context.DisposedToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // Завершение дольше PumpShutdownTimeout (2 с): ресурсы нельзя Dispose раньше.
                        await Task.Delay(TimeSpan.FromMilliseconds(2500)).ConfigureAwait(false);
                        throw;
                    }
                }
            }
        };
        var connection = CreateConnection(stream, keys);
        var options = new SipsorceryTransportOptions(
            mediaConnectTimeout: TimeSpan.FromSeconds(5),
            rtpBindAddress: IPAddress.Loopback,
            signalingOptions: new SignalingOptions(TimeSpan.FromSeconds(5)),
            heartbeatInterval: TimeSpan.FromMilliseconds(50),
            heartbeatTimeout: TimeSpan.FromSeconds(30));
        var peerConnection = SipsorceryMediaHandshake.CreatePeerConnection(options);
        var observed = new List<Exception>();
        var observedLock = new object();
        Action<Exception> observer = exception =>
        {
            lock (observedLock)
            {
                observed.Add(exception);
            }
        };
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            peerConnection,
            options,
            observer);
        await using var _ = session;
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.StateChanged += (_, args) =>
        {
            if (args.State is RealtimeTransportState.Closed)
            {
                closed.TrySetResult();
            }
        };

        await pingStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await session.CloseAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(stream.ActiveWrites > 0, "Pump ещё жив после CloseAsync в deferred-сценарии.");
        Assert.False(closed.Task.IsCompleted, "Очистка и Closed не должны завершаться до фактического окончания pump.");
        Assert.NotEqual(RTCPeerConnectionState.closed, peerConnection.connectionState);
        lock (observedLock)
        {
            Assert.Contains(observed, exception => exception is TimeoutException);
        }

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, stream.ActiveWrites);
    }

    [Fact]
    public async Task Ошибка_записи_heartbeat_ping_не_рвёт_сессию_до_heartbeat_таймаута()
    {
        using var keys = new FakePairingKeyStore();
        var pingAttempts = 0;
        var firstPingAttempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var twoPingsAttempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream
        {
            OnWrite = context =>
            {
                if (context.Buffer.Length > 0 && context.Buffer.Span[0] == (byte)SignalingFrameType.Ping)
                {
                    var attempt = Interlocked.Increment(ref pingAttempts);
                    if (attempt == 1)
                    {
                        firstPingAttempted.TrySetResult();
                    }

                    if (attempt >= 2)
                    {
                        twoPingsAttempted.TrySetResult();
                    }

                    return ValueTask.FromException(new InvalidOperationException("Сбой записи heartbeat ping."));
                }

                return ValueTask.CompletedTask;
            }
        };
        var connection = CreateConnection(stream, keys);
        var options = new SipsorceryTransportOptions(
            mediaConnectTimeout: TimeSpan.FromSeconds(5),
            rtpBindAddress: IPAddress.Loopback,
            signalingOptions: new SignalingOptions(TimeSpan.FromSeconds(5)),
            heartbeatInterval: TimeSpan.FromMilliseconds(50),
            heartbeatTimeout: TimeSpan.FromSeconds(2));
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;
        var failed = new TaskCompletionSource<Error?>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.StateChanged += (_, args) =>
        {
            if (args.State is RealtimeTransportState.Failed)
            {
                failed.TrySetResult(args.Error);
            }
        };

        await firstPingAttempted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var next = await Task.WhenAny(
            twoPingsAttempted.Task,
            failed.Task,
            Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.False(
            ReferenceEquals(next, failed.Task),
            "Ошибка записи ping немедленно вызвала FailSession вместо ожидания heartbeat-таймаута.");
        Assert.True(
            ReferenceEquals(next, twoPingsAttempted.Task),
            "Heartbeat-pump не продолжил попытки ping после ошибки записи.");

        // Ошибка записи ping не должна немедленно вызывать FailSession/закрывать signaling:
        // heartbeat-pump продолжает работу, а исход определяет порог heartbeatTimeout.
        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.False(connection.IsClosed, "Ошибка записи ping не должна аварийно закрывать signaling.");
        Assert.False(failed.Task.IsCompleted, "FailSession не должен срабатывать на ошибке записи ping.");

        var error = await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.NotNull(error);
        Assert.Equal(RealtimeTransportErrorCodes.HeartbeatMissed, error!.Code);
        Assert.Equal(RealtimeTransportState.Failed, session.State);
        Assert.Equal(RealtimeTransportErrorCodes.HeartbeatMissed, session.LastError!.Code);
        Assert.True(connection.IsClosed, "По heartbeat-таймауту FailSession штатно прерывает signaling.");
    }

    [Fact]
    public async Task Отмена_отправки_Settings_не_переводит_сессию_в_Failed()
    {
        using var keys = new FakePairingKeyStore();
        var writeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream
        {
            OnWrite = async context =>
            {
                if (context.Buffer.Length > 0 && context.Buffer.Span[0] == (byte)SignalingFrameType.Settings)
                {
                    writeStarted.TrySetResult();
                    // Отмена токена операции: запись может завершиться IOException, как реальный
                    // SslStream после отмены, а не OperationCanceledException.
                    try
                    {
                        await Task.Delay(Timeout.Infinite, context.CancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        throw new IOException("Запись прервана отменой.");
                    }
                }
            }
        };
        var connection = CreateConnection(stream, keys);
        var options = NoHeartbeatOptions();
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;

        using var sendCts = new CancellationTokenSource();
        var sendTask = session.SendSettingsAsync(
            new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Normal, autoCalibrate: false, cryAiEnabled: true),
            sendCts.Token);
        await writeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await sendCts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () => await sendTask.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.False(connection.IsClosed, "Отмена Settings-write не должна вызывать FailSession/Abort.");
    }

    private static SipsorceryTransportOptions NoHeartbeatOptions() => new(
        mediaConnectTimeout: TimeSpan.FromSeconds(5),
        rtpBindAddress: IPAddress.Loopback,
        signalingOptions: new SignalingOptions(TimeSpan.FromSeconds(5)),
        heartbeatInterval: TimeSpan.FromHours(1),
        heartbeatTimeout: TimeSpan.FromHours(2));

    private static TlsSignalingConnection CreateConnection(ScriptedStream stream, FakePairingKeyStore keys) =>
        new(
            new TcpClient(),
            stream,
            EphemeralTlsCertificate.Create(TimeProvider.System),
            keys.Identity);

    private static byte[] Frame(SignalingFrameType frameType, ReadOnlySpan<byte> payload)
    {
        var frame = new byte[SignalingProtocol.FrameHeaderBytes + payload.Length];
        frame[0] = (byte)frameType;
        BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(1), (uint)payload.Length);
        payload.CopyTo(frame.AsSpan(SignalingProtocol.FrameHeaderBytes));
        return frame;
    }
}
