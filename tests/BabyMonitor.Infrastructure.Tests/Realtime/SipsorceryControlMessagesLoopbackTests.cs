using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Infrastructure.Realtime;
using BabyMonitor.Infrastructure.Signaling;

namespace BabyMonitor.Infrastructure.Tests.Realtime;

/// <summary>
/// Loopback contract/integration тесты control-сообщений протокола v2 в SIPSorcery-сессии:
/// Settings/SettingsAck и CryState/CryStateAck, отправленные одной стороной, доходят до событий
/// <see cref="IRealtimeTransportSession"/> другой стороны; обрыв канала при отправке переводит
/// сессию в Failed с realtime.media_flow_lost (по аналогии с heartbeat).
/// </summary>
public sealed class SipsorceryControlMessagesLoopbackTests
{
    [Fact]
    public async Task Loopback_настройки_и_CryState_доходят_до_событий_и_подтверждаются_в_обе_стороны()
    {
        // Heartbeat разнесён с окном теста, чтобы события control-сообщений были единственным
        // асинхронным источником изменений состояния.
        using var peers = new MediaTestPeers(
            heartbeatInterval: TimeSpan.FromSeconds(60),
            heartbeatTimeout: TimeSpan.FromSeconds(120));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var loopback = await MediaTestPeers.ConnectAsync(peers, timeout.Token);
        Assert.True(loopback.ParentResult.IsSuccess, "Parent: " + loopback.ParentResult.Error?.Code);
        Assert.True(loopback.ChildResult.IsSuccess, "Child: " + loopback.ChildResult.Error?.Code);
        var parentSession = loopback.ParentResult.Value;
        var childSession = loopback.ChildResult.Value;

        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.High,
            autoCalibrate: false,
            cryAiEnabled: true);
        var crySignal = new CrySignal(Active: true, Confirmed: false);

        var childSettingsReceived = new TaskCompletionSource<AudioDetectionSettingsSnapshot>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var parentSettingsAckReceived = new TaskCompletionSource<AudioDetectionSettingsSnapshot>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var parentCryStateReceived = new TaskCompletionSource<CrySignal>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var childCryStateAckReceived = new TaskCompletionSource<CrySignal>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        childSession.SettingsReceived += (_, value) => childSettingsReceived.TrySetResult(value);
        parentSession.SettingsAckReceived += (_, value) => parentSettingsAckReceived.TrySetResult(value);
        parentSession.CryStateReceived += (_, value) => parentCryStateReceived.TrySetResult(value);
        childSession.CryStateAckReceived += (_, value) => childCryStateAckReceived.TrySetResult(value);

        await parentSession.SendSettingsAsync(settings, timeout.Token);
        Assert.Equal(settings, await childSettingsReceived.Task.WaitAsync(timeout.Token));

        await childSession.SendSettingsAckAsync(settings, timeout.Token);
        Assert.Equal(settings, await parentSettingsAckReceived.Task.WaitAsync(timeout.Token));

        await childSession.SendCryStateAsync(crySignal, timeout.Token);
        Assert.Equal(crySignal, await parentCryStateReceived.Task.WaitAsync(timeout.Token));

        await parentSession.SendCryStateAckAsync(crySignal, timeout.Token);
        Assert.Equal(crySignal, await childCryStateAckReceived.Task.WaitAsync(timeout.Token));
    }

    [Fact]
    public async Task Ошибка_канала_при_отправке_настроек_переводит_сессию_в_Failed_с_media_flow_lost()
    {
        using var peers = new MediaTestPeers(
            heartbeatInterval: TimeSpan.FromSeconds(60),
            heartbeatTimeout: TimeSpan.FromSeconds(120));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var signalingOptions = peers.Options.Signaling;

        // Ручная сборка пары (как в SipsorceryHeartbeatTests): Child — реальная media-сессия,
        // Parent — сырое signaling-соединение без control-pump.
        var server = new TlsSignalingServer(peers.CreateChildIdentity(), signalingOptions);
        var serverStart = await server.StartAsync(0, timeout.Token);
        Assert.True(serverStart.IsSuccess);
        var serverSession = serverStart.Value;
        await using var _ = serverSession;

        var parentTask = Task.Run(async () =>
        {
            var client = new TlsSignalingClient(
                new TransportEndpoint("127.0.0.1", serverSession.BoundPort),
                peers.CreateParentIdentity(),
                signalingOptions);
            var signalingResult = await client.ConnectAsync(timeout.Token);
            Assert.True(signalingResult.IsSuccess, "Parent signaling: " + signalingResult.Error?.Code);
            var connection = signalingResult.Value;
            var mediaResult = await SipsorceryMediaHandshake.CreateOfferAsync(
                connection,
                peers.Options,
                timeout.Token);
            Assert.True(mediaResult.IsSuccess, "Parent media: " + mediaResult.Error?.Code);
            return (Connection: connection, PeerConnection: mediaResult.Value);
        });

        var childSignalingResult = await serverSession.AcceptAsync(timeout.Token);
        Assert.True(childSignalingResult.IsSuccess, "Child signaling: " + childSignalingResult.Error?.Code);
        var childConnection = childSignalingResult.Value;
        var childMediaResult = await SipsorceryMediaHandshake.CreateAnswerAsync(
            childConnection,
            peers.Options,
            timeout.Token);
        Assert.True(childMediaResult.IsSuccess, "Child media: " + childMediaResult.Error?.Code);
        var parent = await parentTask;

        var session = new SipsorceryRealtimeTransportSession(
            childConnection,
            childMediaResult.Value,
            peers.Options);
        await using var _sessionScope = session;
        var failed = new TaskCompletionSource<Error?>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.StateChanged += (_, args) =>
        {
            if (args.State is RealtimeTransportState.Failed)
            {
                failed.TrySetResult(args.Error);
            }
        };

        // Канал рвётся из-под сессии: попытка отправки настроек (и/или control-pump) обязана
        // перевести сессию в Failed с media_flow_lost, а не оставить её в Connected.
        await childConnection.DisposeAsync();
        try
        {
            await session.SendSettingsAsync(
                new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Normal, true, true),
                timeout.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Исключение отправки на закрытом канале допустимо: контракт фиксирует состояние Failed.
        }

        var failedError = await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotNull(failedError);
        Assert.Equal(RealtimeTransportErrorCodes.MediaFlowLost, failedError!.Code);
        Assert.Equal(RealtimeTransportState.Failed, session.State);
        Assert.Equal(RealtimeTransportErrorCodes.MediaFlowLost, session.LastError!.Code);

        await parent.Connection.DisposeAsync();
        parent.PeerConnection.Dispose();
    }
}
