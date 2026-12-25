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

    [Fact]
    public async Task I12_ошибка_записи_CryStateAck_не_переводит_сессию_в_Failed_и_следующий_control_кадр_отправляется()
    {
        using var keys = new FakePairingKeyStore();
        var ackAttempts = 0;
        var stream = new ScriptedStream
        {
            OnWrite = context =>
            {
                if (context.Buffer.Length > 0 && context.Buffer.Span[0] == (byte)SignalingFrameType.CryStateAck)
                {
                    if (Interlocked.Increment(ref ackAttempts) == 1)
                    {
                        return ValueTask.FromException(new IOException("Сбой записи CryStateAck."));
                    }
                }

                return ValueTask.CompletedTask;
            }
        };
        var connection = CreateConnection(stream, keys);
        var options = NoHeartbeatOptions();
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;
        var signal = new CrySignal(Active: true, Confirmed: true);

        var failedSend = session.SendCryStateAckAsync(signal, CancellationToken.None);
        await Assert.ThrowsAsync<IOException>(
            async () => await failedSend.WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.Null(session.LastError);
        Assert.False(connection.IsClosed, "Транзиентная ошибка записи CryStateAck не должна закрывать signaling.");

        await session.SendCryStateAckAsync(signal, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, Volatile.Read(ref ackAttempts));
        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.Null(session.LastError);
        Assert.False(connection.IsClosed);
    }

    [Fact]
    public async Task I13_pong_от_peer_обрабатывается_пока_запись_CryStateAck_зависла()
    {
        using var keys = new FakePairingKeyStore();
        var ackWriteStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream
        {
            OnWrite = async context =>
            {
                if (context.Buffer.Length > 0 && context.Buffer.Span[0] == (byte)SignalingFrameType.CryStateAck)
                {
                    ackWriteStarted.TrySetResult();
                    await Task.Delay(Timeout.Infinite, context.DisposedToken).ConfigureAwait(false);
                }
            }
        };
        var connection = CreateConnection(stream, keys);
        var options = NoHeartbeatOptions(controlWriteTimeout: TimeSpan.FromSeconds(30));
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;
        var heartbeatReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.HeartbeatReceived += (_, _) => heartbeatReceived.TrySetResult();

        var pendingAck = session.SendCryStateAckAsync(
            new CrySignal(Active: true, Confirmed: true),
            CancellationToken.None);
        await ackWriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        stream.EnqueueRead(Frame(SignalingFrameType.Ping, ReadOnlySpan<byte>.Empty));
        stream.EnqueueRead(Frame(SignalingFrameType.Pong, ReadOnlySpan<byte>.Empty));

        await heartbeatReceived.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.True(stream.ActiveWrites > 0, "Запись CryStateAck должна оставаться активной, пока pong обрабатывается.");

        await session.CloseAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<RealtimeTransportClosedException>(
            async () => await pendingAck.WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.Equal(RealtimeTransportState.Closed, session.State);
        Assert.Equal(0, stream.ActiveWrites);
    }

    [Fact]
    public async Task I14_ошибка_записи_pong_не_рвёт_сессию_до_heartbeat_таймаута()
    {
        using var keys = new FakePairingKeyStore();
        var pongAttempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream
        {
            OnWrite = context =>
            {
                if (context.Buffer.Length > 0 && context.Buffer.Span[0] == (byte)SignalingFrameType.Pong)
                {
                    pongAttempted.TrySetResult();
                    return ValueTask.FromException(new IOException("Сбой записи pong."));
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

        stream.EnqueueRead(Frame(SignalingFrameType.Ping, ReadOnlySpan<byte>.Empty));
        await pongAttempted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.Null(session.LastError);
        Assert.False(connection.IsClosed, "Фоновая ошибка записи pong не должна аварийно закрывать signaling.");
        Assert.False(failed.Task.IsCompleted, "Ошибка записи pong не должна немедленно вызывать FailSession.");

        var error = await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotNull(error);
        Assert.Equal(RealtimeTransportErrorCodes.HeartbeatMissed, error!.Code);
        Assert.Equal(RealtimeTransportState.Failed, session.State);
        Assert.Equal(RealtimeTransportErrorCodes.HeartbeatMissed, session.LastError!.Code);
        Assert.True(connection.IsClosed, "По heartbeat-таймауту FailSession штатно прерывает signaling.");
    }

    [Fact]
    public async Task I15_таймаут_control_write_освобождает_sendLock_и_следующая_запись_проходит()
    {
        using var keys = new FakePairingKeyStore();
        var settingsAttempts = 0;
        var firstSettingsWriteStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream
        {
            OnWrite = async context =>
            {
                if (context.Buffer.Length > 0 && context.Buffer.Span[0] == (byte)SignalingFrameType.Settings)
                {
                    if (Interlocked.Increment(ref settingsAttempts) == 1)
                    {
                        firstSettingsWriteStarted.TrySetResult();
                        try
                        {
                            await Task.Delay(Timeout.Infinite, context.CancellationToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            throw new IOException("Запись Settings прервана таймаутом.");
                        }
                    }
                }
            }
        };
        var connection = CreateConnection(stream, keys);
        var options = NoHeartbeatOptions(controlWriteTimeout: TimeSpan.FromMilliseconds(150));
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;
        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.Normal,
            autoCalibrate: false,
            cryAiEnabled: true);

        var timedOut = session.SendSettingsAsync(settings, CancellationToken.None);
        await firstSettingsWriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var completed = await Task.WhenAny(timedOut, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(timedOut, completed);
        await Assert.ThrowsAsync<TimeoutException>(async () => await timedOut);

        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.Null(session.LastError);
        Assert.False(connection.IsClosed, "Таймаут control-write не должен вызывать FailSession/Abort.");
        Assert.Equal(0, stream.ActiveWrites);

        await session.SendSettingsAsync(settings, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, Volatile.Read(ref settingsAttempts));
        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.Null(session.LastError);
    }

    [Fact]
    public async Task I16_повторный_Ping_во_время_зависшей_записи_pong_отправляет_последний_payload_одной_задачей()
    {
        using var keys = new FakePairingKeyStore();
        var firstPongStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstPong = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondPongWritten = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pongSync = new object();
        var pongPayloads = new List<byte[]>();
        var pongWrites = 0;
        var activePongWrites = 0;
        var maxActivePongWrites = 0;
        var stream = new ScriptedStream
        {
            OnWrite = async context =>
            {
                if (context.Buffer.Length < SignalingProtocol.FrameHeaderBytes ||
                    context.Buffer.Span[0] != (byte)SignalingFrameType.Pong)
                {
                    return;
                }

                var attempt = Interlocked.Increment(ref pongWrites);
                var active = Interlocked.Increment(ref activePongWrites);
                lock (pongSync)
                {
                    if (active > maxActivePongWrites)
                    {
                        maxActivePongWrites = active;
                    }

                    pongPayloads.Add(context.Buffer[SignalingProtocol.FrameHeaderBytes..].ToArray());
                }

                try
                {
                    if (attempt == 1)
                    {
                        firstPongStarted.TrySetResult();
                        await releaseFirstPong.Task.ConfigureAwait(false);
                    }
                    else
                    {
                        secondPongWritten.TrySetResult();
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref activePongWrites);
                }
            }
        };
        var connection = CreateConnection(stream, keys);
        var options = NoHeartbeatOptions(controlWriteTimeout: TimeSpan.FromSeconds(30));
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;

        stream.EnqueueRead(Frame(SignalingFrameType.Ping, new byte[] { 1 }));
        await firstPongStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        stream.EnqueueRead(Frame(SignalingFrameType.Ping, new byte[] { 2 }));
        stream.EnqueueRead(Frame(SignalingFrameType.Ping, new byte[] { 3 }));
        await Task.Delay(TimeSpan.FromMilliseconds(100));

        Assert.Equal(1, Volatile.Read(ref pongWrites));
        Assert.Equal(1, Volatile.Read(ref activePongWrites));
        Assert.Equal(RealtimeTransportState.Connected, session.State);

        releaseFirstPong.TrySetResult();
        await secondPongWritten.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(TimeSpan.FromMilliseconds(100));

        byte[][] payloads;
        int maxActive;
        lock (pongSync)
        {
            payloads = pongPayloads.ToArray();
            maxActive = maxActivePongWrites;
        }

        Assert.Equal(2, Volatile.Read(ref pongWrites));
        Assert.Equal(1, maxActive);
        Assert.Equal(2, payloads.Length);
        Assert.Equal<byte>(new byte[] { 1 }, payloads[0]);
        Assert.Equal<byte>(new byte[] { 3 }, payloads[1]);
        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.Null(session.LastError);
    }

    [Fact]
    public async Task I17_Close_дожидается_зависшей_pong_записи_и_завершает_её()
    {
        using var keys = new FakePairingKeyStore();
        var pongStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pongCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream
        {
            OnWrite = async context =>
            {
                if (context.Buffer.Length > 0 && context.Buffer.Span[0] == (byte)SignalingFrameType.Pong)
                {
                    pongStarted.TrySetResult();
                    try
                    {
                        await Task.Delay(Timeout.Infinite, context.DisposedToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        pongCancelled.TrySetResult();
                        // Запись завершается не мгновенно после Abort: Close обязан дождаться pong-задачи.
                        await Task.Delay(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
                        throw;
                    }
                }
            }
        };
        var connection = CreateConnection(stream, keys);
        var options = NoHeartbeatOptions(controlWriteTimeout: TimeSpan.FromSeconds(30));
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;

        stream.EnqueueRead(Frame(SignalingFrameType.Ping, ReadOnlySpan<byte>.Empty));
        await pongStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(stream.ActiveWrites > 0, "Запись pong должна быть активной перед CloseAsync.");

        await session.CloseAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(RealtimeTransportState.Closed, session.State);
        Assert.True(pongCancelled.Task.IsCompleted, "Abort/Dispose должен прервать зависшую запись pong.");
        Assert.Equal(0, stream.ActiveWrites);
    }

    [Fact]
    public async Task I18_синхронное_исключение_send_при_живом_соединении_наблюдается_без_Failed()
    {
        using var keys = new FakePairingKeyStore();
        var stream = new ScriptedStream();
        var connection = CreateConnection(stream, keys);
        var options = NoHeartbeatOptions();
        var observed = new List<Exception>();
        var observedLock = new object();
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options,
            exception =>
            {
                lock (observedLock)
                {
                    observed.Add(exception);
                }
            });
        await using var _ = session;

        await Assert.ThrowsAsync<IOException>(
            () => session.SendControlFrameAsync(
                _ => throw new IOException("Синхронная ошибка записи control-кадра."),
                CancellationToken.None));

        lock (observedLock)
        {
            Assert.Contains(observed, exception => exception is IOException);
        }

        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.Null(session.LastError);
        Assert.False(connection.IsClosed, "Синхронная ошибка send не должна вызывать FailSession/Abort.");

        await session.SendCryStateAckAsync(
            new CrySignal(Active: true, Confirmed: true),
            CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(RealtimeTransportState.Connected, session.State);
    }

    [Fact]
    public async Task I19_синхронное_исключение_send_при_закрытом_соединении_даёт_Failed_и_RealtimeTransportClosedException()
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
        connection.Abort();

        var exception = await Assert.ThrowsAsync<RealtimeTransportClosedException>(
            () => session.SendControlFrameAsync(
                _ => throw new IOException("Синхронная ошибка записи control-кадра."),
                CancellationToken.None));

        Assert.IsType<IOException>(exception.InnerException);
        Assert.Equal(RealtimeTransportState.Failed, session.State);
        Assert.Equal(RealtimeTransportErrorCodes.MediaFlowLost, session.LastError!.Code);
        Assert.True(connection.IsClosed);
    }

    [Fact]
    public async Task I20_запись_успевшая_завершиться_успешно_после_таймера_не_даёт_TimeoutException()
    {
        using var keys = new FakePairingKeyStore();
        var timeProvider = new ManualTimerTimeProvider();
        var writeStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var settingsAttempts = 0;
        var stream = new ScriptedStream
        {
            OnWrite = async context =>
            {
                if (context.Buffer.Length > 0 &&
                    context.Buffer.Span[0] == (byte)SignalingFrameType.Settings &&
                    Interlocked.Increment(ref settingsAttempts) == 1)
                {
                    using var registration = context.CancellationToken.Register(
                        static state => ((TaskCompletionSource)state!).TrySetResult(),
                        cancellationObserved);
                    writeStarted.TrySetResult();
                    await releaseWrite.Task.ConfigureAwait(false);
                }
            }
        };
        var connection = CreateConnection(stream, keys);
        var controlWriteTimeout = TimeSpan.FromMilliseconds(100);
        var options = new SipsorceryTransportOptions(
            mediaConnectTimeout: TimeSpan.FromSeconds(5),
            rtpBindAddress: IPAddress.Loopback,
            signalingOptions: new SignalingOptions(TimeSpan.FromSeconds(5), timeProvider: timeProvider),
            heartbeatInterval: TimeSpan.FromHours(1),
            heartbeatTimeout: TimeSpan.FromHours(2),
            controlWriteTimeout: controlWriteTimeout);
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;

        var sendTask = session.SendSettingsAsync(
            new AudioDetectionSettingsSnapshot(
                AudioSensitivityPreset.Normal,
                autoCalibrate: false,
                cryAiEnabled: true),
            CancellationToken.None);
        await writeStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, timeProvider.FireTimers(controlWriteTimeout));
        await cancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));

        releaseWrite.TrySetResult();
        await sendTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, Volatile.Read(ref settingsAttempts));
        Assert.Equal(RealtimeTransportState.Connected, session.State);
        Assert.Null(session.LastError);
        Assert.False(connection.IsClosed);
    }

    [Fact]
    public async Task I21_ошибка_фоновых_ping_и_pong_наблюдается_один_раз()
    {
        using var keys = new FakePairingKeyStore();
        var timeProvider = new ManualTimerTimeProvider();
        var pingAttempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pongAttempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream
        {
            OnWrite = context =>
            {
                if (context.Buffer.Length == 0)
                {
                    return ValueTask.CompletedTask;
                }

                if (context.Buffer.Span[0] == (byte)SignalingFrameType.Ping)
                {
                    pingAttempted.TrySetResult();
                    return ValueTask.FromException(new IOException("Сбой записи ping."));
                }

                if (context.Buffer.Span[0] == (byte)SignalingFrameType.Pong)
                {
                    pongAttempted.TrySetResult();
                    return ValueTask.FromException(new IOException("Сбой записи pong."));
                }

                return ValueTask.CompletedTask;
            }
        };
        var connection = CreateConnection(stream, keys);
        var heartbeatInterval = TimeSpan.FromMilliseconds(50);
        var options = new SipsorceryTransportOptions(
            mediaConnectTimeout: TimeSpan.FromSeconds(5),
            rtpBindAddress: IPAddress.Loopback,
            signalingOptions: new SignalingOptions(TimeSpan.FromSeconds(5), timeProvider: timeProvider),
            heartbeatInterval: heartbeatInterval,
            heartbeatTimeout: TimeSpan.FromHours(1),
            controlWriteTimeout: TimeSpan.FromHours(1));
        var observed = new List<Exception>();
        var observedLock = new object();
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options,
            exception =>
            {
                lock (observedLock)
                {
                    observed.Add(exception);
                }
            });
        await using var _ = session;

        Assert.Equal(1, timeProvider.FireTimers(heartbeatInterval));
        await pingAttempted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        stream.EnqueueRead(Frame(SignalingFrameType.Ping, ReadOnlySpan<byte>.Empty));
        await pongAttempted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(TimeSpan.FromMilliseconds(100));
        await session.CloseAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));

        lock (observedLock)
        {
            Assert.Equal(2, observed.Count(exception => exception is IOException));
        }
    }

    [Fact]
    public async Task I22_успешная_control_запись_отменяет_таймер_ControlWriteTimeout()
    {
        using var keys = new FakePairingKeyStore();
        var timeProvider = new ManualTimerTimeProvider();
        var stream = new ScriptedStream();
        var connection = CreateConnection(stream, keys);
        var controlWriteTimeout = TimeSpan.FromMilliseconds(150);
        var options = new SipsorceryTransportOptions(
            mediaConnectTimeout: TimeSpan.FromSeconds(5),
            rtpBindAddress: IPAddress.Loopback,
            signalingOptions: new SignalingOptions(TimeSpan.FromSeconds(5), timeProvider: timeProvider),
            heartbeatInterval: TimeSpan.FromHours(1),
            heartbeatTimeout: TimeSpan.FromHours(2),
            controlWriteTimeout: controlWriteTimeout);
        var session = new SipsorceryRealtimeTransportSession(
            connection,
            SipsorceryMediaHandshake.CreatePeerConnection(options),
            options);
        await using var _ = session;

        await session.SendSettingsAsync(
            new AudioDetectionSettingsSnapshot(
                AudioSensitivityPreset.Normal,
                autoCalibrate: false,
                cryAiEnabled: true),
            CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(0, timeProvider.ActiveTimerCount(controlWriteTimeout));
    }

    private static SipsorceryTransportOptions NoHeartbeatOptions(TimeSpan? controlWriteTimeout = null) => new(
        mediaConnectTimeout: TimeSpan.FromSeconds(5),
        rtpBindAddress: IPAddress.Loopback,
        signalingOptions: new SignalingOptions(TimeSpan.FromSeconds(5)),
        heartbeatInterval: TimeSpan.FromHours(1),
        heartbeatTimeout: TimeSpan.FromHours(2),
        controlWriteTimeout: controlWriteTimeout);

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

    /// <summary>TimeProvider с ручным срабатыванием таймеров по заданному сроку.</summary>
    private sealed class ManualTimerTimeProvider : TimeProvider
    {
        private readonly object _sync = new();
        private readonly List<ManualTimer> _timers = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state, dueTime);
            lock (_sync)
            {
                _timers.Add(timer);
            }

            return timer;
        }

        public int FireTimers(TimeSpan dueTime)
        {
            ManualTimer[] timers;
            lock (_sync)
            {
                timers = _timers.FindAll(timer => timer.DueTime == dueTime).ToArray();
            }

            foreach (var timer in timers)
            {
                timer.Fire();
            }

            return timers.Length;
        }

        public int ActiveTimerCount(TimeSpan dueTime)
        {
            lock (_sync)
            {
                return _timers.Count(timer => timer.DueTime == dueTime && !timer.IsDisposed);
            }
        }

        private sealed class ManualTimer : ITimer
        {
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private int _fired;
            private int _disposed;

            public ManualTimer(TimerCallback callback, object? state, TimeSpan dueTime)
            {
                _callback = callback;
                _state = state;
                DueTime = dueTime;
            }

            public TimeSpan DueTime { get; }

            public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Fire()
            {
                if (Volatile.Read(ref _disposed) == 0 && Interlocked.Exchange(ref _fired, 1) == 0)
                {
                    _callback(_state);
                }
            }

            public void Dispose() => Interlocked.Exchange(ref _disposed, 1);

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
