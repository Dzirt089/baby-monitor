using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Reflection;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Connectivity;
using BabyMonitor.Application.Abstractions.Discovery;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Monitoring;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Тесты presentation-agnostic координатора media-сеанса: роли Child/Parent, media pipeline,
/// reconnect по ReconnectPolicy через fake TimeProvider, network callbacks, typed errors,
/// SnapshotChanged и Dispose. Все адаптеры — hand-written fakes, реального времени и sleep нет.
/// </summary>
public sealed class MonitoringMediaCoordinatorTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    private sealed class Harness
    {
        public ManualTimeProvider Time { get; } = new();

        public FakePeerDiscovery Discovery { get; } = new();

        public FakePeerAdvertiser Advertiser { get; } = new();

        public FakeRealtimeTransport Transport { get; } = new();

        public FakeRealtimeTransportListener Listener { get; } = new();

        public FakeAudioCapture Capture { get; } = new();

        public FakeAudioPlayback Playback { get; } = new();

        public FakeAudioCodec Codec { get; } = new();

        public FakeConnectivityMonitor Connectivity { get; } = new();

        public MonitoringMediaCoordinator Create(
            DeviceRole role,
            ReconnectPolicy? policy = null,
            string? peerFingerprintSha256 = null,
            TimeSpan? heartbeatTimeout = null,
            TimeSpan? parentAlarmThreshold = null,
            TimeSpan? reconnectAttemptTimeout = null,
            Action<Exception>? cleanupFailureObserver = null,
            IAudioDetectionSettings? detectionSettings = null,
            ICryClassifier? cryClassifier = null,
            ICryDetectionSettings? crySettings = null) =>
            new(
                role,
                Discovery,
                Advertiser,
                Transport,
                Listener,
                Capture,
                Playback,
                Codec,
                Connectivity,
                policy ?? CreatePolicy(),
                Time,
                peerFingerprintSha256,
                heartbeatTimeout,
                parentAlarmThreshold,
                reconnectAttemptTimeout,
                cleanupFailureObserver,
                detectionSettings,
                cryClassifier,
                crySettings);

        public static ReconnectPolicy CreatePolicy(int maxAttempts = 3) => new(
            maxAttempts: maxAttempts,
            initialDelay: TimeSpan.FromMilliseconds(10),
            maxDelay: TimeSpan.FromMilliseconds(50),
            jitterRatio: 0);
    }

    [Fact]
    public async Task Child_запускает_listener_и_публикует_advertisement()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);

        var result = await coordinator.StartAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(MediaSessionState.Advertising, result.Value.State);
        Assert.Equal(DeviceRole.Child, result.Value.Role);
        Assert.True(result.Value.IsRunning);
        Assert.Single(harness.Listener.RequestedPorts);
        Assert.Equal(PeerDiscoveryConstants.ProvisionalTransportPort, harness.Listener.RequestedPorts[0]);
        Assert.Equal(1, harness.Advertiser.StartCalls);
        Assert.NotNull(harness.Advertiser.LastAdvertisement);
        Assert.Equal(DeviceRole.Child, harness.Advertiser.LastAdvertisement!.Role);
        Assert.Equal(PeerDiscoveryConstants.CurrentProtocolVersion, harness.Advertiser.LastAdvertisement.ProtocolVersion);
        Assert.Equal(0, harness.Playback.StartCalls);
    }

    [Fact]
    public async Task Child_кодирует_PCM_кадрами_20мс_и_отправляет_в_transport()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);

        var (transport, _) = await StartFlowingChildAsync(harness, coordinator);

        Assert.Equal(new[] { AudioFormat.Default.Frame20MsBytes, AudioFormat.Default.Frame20MsBytes }, harness.Codec.GetEncodedPcmLengths());
        var sent = transport.GetSentFrames();
        Assert.Equal(2, sent.Count);
        Assert.All(sent, frame => Assert.Equal(harness.Codec.EncodedPayload, frame));

        var snapshot = coordinator.Snapshot!;
        Assert.Equal(MediaSessionState.MediaFlowing, snapshot.State);
        Assert.True(snapshot.Health!.CaptureActive);
        Assert.False(snapshot.Health.PlaybackActive);
        Assert.False(snapshot.Health.IsUserHearingAudio);
        Assert.Equal(0, harness.Playback.StartCalls);
    }

    [Fact]
    public async Task Child_Stop_останавливает_media_цикл_и_освобождает_ресурсы()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (transport, capture) = await StartFlowingChildAsync(harness, coordinator);
        var listenerSession = Assert.Single(harness.Listener.Sessions);
        var advertiserSession = harness.Advertiser.LastSession!;

        var stop = await coordinator.StopAsync(CancellationToken.None);

        Assert.True(stop.IsSuccess);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.False(stop.Value.IsRunning);
        Assert.True(stop.Value.IsTerminal);
        Assert.Equal(1, capture.StopCalls);
        Assert.Equal(1, capture.DisposeCalls);
        Assert.Equal(1, transport.CloseCalls);
        Assert.Equal(1, transport.DisposeCalls);
        Assert.Equal(1, listenerSession.DisposeCalls);
        Assert.Equal(1, advertiserSession.StopCalls);
        Assert.Equal(1, advertiserSession.DisposeCalls);

        var secondStop = await coordinator.StopAsync(CancellationToken.None);
        Assert.True(secondStop.IsSuccess);
        Assert.Equal(MediaSessionState.Stopped, secondStop.Value.State);
    }

    [Fact]
    public async Task Child_capture_permission_denied_даёт_Failed_с_типизированным_кодом()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        harness.Capture.StartError = new Error(
            AudioErrorCodes.CapturePermissionDenied,
            "Нет разрешения на микрофон.");
        await using var coordinator = harness.Create(DeviceRole.Child);

        await coordinator.StartAsync(CancellationToken.None);
        var failed = await WaitForStateAsync(coordinator, MediaSessionState.Failed);

        Assert.Equal(AudioErrorCodes.CapturePermissionDenied, failed.Error!.Code);
        Assert.Equal(MediaSessionState.Failed, coordinator.Snapshot!.State);
        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.True(stop.IsSuccess);
        Assert.Equal(MediaSessionState.Failed, stop.Value.State);
    }

    [Fact]
    public async Task Child_несовпадение_BoundPort_даёт_Failed_без_ложного_advertisement()
    {
        var harness = new Harness();
        harness.Listener.BoundPort = 12345;
        await using var coordinator = harness.Create(DeviceRole.Child);

        var result = await coordinator.StartAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(MediaSessionErrorCodes.InvalidState, result.Error!.Code);
        Assert.Equal(0, harness.Advertiser.StartCalls);
        Assert.Equal(MediaSessionState.Failed, coordinator.Snapshot!.State);
    }

    [Fact]
    public async Task Child_потеря_transport_переходит_Degraded_Reconnecting_и_повторяет_попытку()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        var states = new ConcurrentQueue<MediaSessionState>();
        await using var coordinator = harness.Create(DeviceRole.Child);
        coordinator.SnapshotChanged += (_, snapshot) => states.Enqueue(snapshot.State);
        var (transport, _) = await StartFlowingChildAsync(harness, coordinator);

        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        Assert.Contains(MediaSessionState.Degraded, states);
        Assert.Contains(MediaSessionState.Reconnecting, states);

        await AdvanceUntilAsync(harness.Time, () => harness.Listener.StartCalls >= 2, "повторная попытка подключения");
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        Assert.Equal(2, harness.Listener.StartCalls);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Child_установленная_сессия_ретраит_бесконечно_до_Stop()
    {
        // D1 (F11): устаревший тест «Child_исчерпание_попыток_переподключения_даёт_Failed_по_policy»
        // закреплял отменённое спекой поведение. Установленная сессия не уходит в terminal Failed
        // по MaxAttempts: она публикует Reconnecting/Degraded и ретраит до явного Stop.
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child, Harness.CreatePolicy(maxAttempts: 2));
        var (transport, _) = await StartFlowingChildAsync(harness, coordinator);
        const int failures = 10;

        transport.Fail(new Error(RealtimeTransportErrorCodes.PeerUnavailable, "Peer недоступен."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        for (var index = 0; index < failures; index++)
        {
            harness.Listener.EnqueueStartFailure(
                new Error(RealtimeTransportErrorCodes.PeerUnavailable, "Повтор не удался #" + index));
        }

        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Listener.StartCalls >= failures + 1,
            "десять последовательных отказов старта транспорта");
        await harness.Listener.WaitForStartAsync(failures + 1);

        Assert.Contains(
            coordinator.Snapshot!.State,
            new[] { MediaSessionState.Reconnecting, MediaSessionState.Degraded });
        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot.State);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Ручной_Stop_во_время_переподключения_отменяет_loop()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (transport, _) = await StartFlowingChildAsync(harness, coordinator);

        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

        var startCallsAfterStop = harness.Listener.StartCalls;
        harness.Time.Advance(TimeSpan.FromSeconds(60));
        await Task.Delay(20);
        Assert.Equal(startCallsAfterStop, harness.Listener.StartCalls);
        Assert.Equal(MediaSessionState.Stopped, coordinator.Snapshot!.State);
    }

    [Fact]
    public async Task Parent_запускает_discovery_и_подключается_к_найденному_child()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);

        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);
        Assert.Equal(MediaSessionState.Discovering, start.Value.State);
        Assert.Equal(1, harness.Discovery.StartCalls);

        var peer = CreatePeer();
        harness.Discovery.LastSession!.AddPeer(peer);

        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        Assert.Equal(1, harness.Transport.ConnectCalls);
        Assert.Equal(peer.Endpoint, harness.Transport.Endpoints[0]);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");

        transport.PushEncodedFrame(new byte[] { 1, 2, 3 });
        var flowing = await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        var written = harness.Playback.LastSession!.GetWrittenPcm();
        Assert.Single(written);
        Assert.Equal(AudioFormat.Default.Frame20MsBytes, written[0].Length);
        Assert.Equal(new[] { 3 }, harness.Codec.GetDecodedFrameLengths());
        Assert.Equal(0, harness.Capture.StartCalls);
        Assert.True(flowing.Health!.PlaybackActive);
        Assert.False(flowing.Health.CaptureActive);

        var playbackSession = harness.Playback.LastSession!;
        var discoverySession = Assert.Single(harness.Discovery.Sessions);
        var stop = await coordinator.StopAsync(CancellationToken.None);

        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.Equal(1, playbackSession.StopCalls);
        Assert.Equal(1, playbackSession.DisposeCalls);
        Assert.Equal(1, transport.CloseCalls);
        Assert.Equal(1, transport.DisposeCalls);
        Assert.Equal(1, discoverySession.StopCalls);
        Assert.Equal(1, discoverySession.DisposeCalls);
    }

    [Fact]
    public async Task Parent_peer_unavailable_даёт_Failed_с_typed_ошибкой()
    {
        var harness = new Harness();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Failure(
            new Error(RealtimeTransportErrorCodes.PeerUnavailable, "Endpoint детского устройства недоступен.")));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);

        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        // Один rogue candidate: после transient-отказа ждём следующий ограниченное время, затем
        // terminal SetupFailure с последней typed ошибкой (T007a).
        var failed = await WaitForStateAsyncWithTimeAsync(harness.Time, coordinator, MediaSessionState.Failed);

        Assert.Equal(RealtimeTransportErrorCodes.PeerUnavailable, failed.Error!.Code);
        Assert.Equal(1, harness.Transport.ConnectCalls);
    }

    [Fact]
    public async Task Parent_unauthorized_peer_даёт_Failed_с_typed_ошибкой()
    {
        var harness = new Harness();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Failure(
            new Error(RealtimeTransportErrorCodes.UnauthorizedPeer, "Peer не найден в trusted store.")));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);

        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        var failed = await WaitForStateAsyncWithTimeAsync(harness.Time, coordinator, MediaSessionState.Failed);

        Assert.Equal(RealtimeTransportErrorCodes.UnauthorizedPeer, failed.Error!.Code);
    }

    [Fact]
    public async Task Parent_playback_unavailable_восстанавливается_без_reconnect()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        harness.Playback.StartErrorSequence.Enqueue(
            new Error(AudioErrorCodes.PlaybackUnavailable, "Идёт телефонный звонок."));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);

        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Playback.StartCalls >= 2,
            "повторный старт playback после звонка");

        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        Assert.Equal(1, harness.Discovery.StartCalls);
        Assert.Null(coordinator.Snapshot!.Error);
        Assert.Equal(0, harness.Capture.StartCalls);
    }

    [Fact]
    public async Task Parent_смена_сети_перезапускает_discovery()
    {
        var harness = new Harness();
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        Assert.Equal(1, harness.Discovery.StartCalls);

        harness.Connectivity.RaiseNetworkChanged();

        await harness.Discovery.WaitForStartAsync(2);
        Assert.Equal(2, harness.Discovery.StartCalls);
        Assert.Equal(MediaSessionState.Discovering, coordinator.Snapshot!.State);
        Assert.Equal(1, harness.Discovery.Sessions[0].StopCalls);
    }

    [Fact]
    public async Task Parent_смена_сети_во_время_media_flow_деградирует_сеанс()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");
        transport.PushEncodedFrame(new byte[] { 7 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        harness.Connectivity.RaiseNetworkChanged();
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        await AdvanceUntilAsync(harness.Time, () => harness.Discovery.StartCalls >= 2, "discovery перезапущен");
        Assert.Equal(2, harness.Discovery.StartCalls);
        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Child_ошибка_чтения_микрофона_восстанавливается_без_reconnect()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (transport, capture) = await StartFlowingChildAsync(harness, coordinator);

        // Контракт Android-адаптера: во время звонка AudioRecord отдаёт IOException.
        capture.ReadException = new IOException("Микрофон занят телефонным звонком.");
        capture.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);

        await WaitForStateAsync(coordinator, MediaSessionState.Degraded);
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Capture.Sessions.Count >= 2,
            "пересоздание capture после звонка");

        var recovered = harness.Capture.LastSession!;
        recovered.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot!.State);
        Assert.Null(coordinator.Snapshot.Error);
        Assert.True(transport.SendAudioCalls > 0);
    }

    [Fact]
    public async Task Child_capture_unavailable_при_старте_восстанавливается_и_шлёт_тишину()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        harness.Capture.StartErrorSequence.Enqueue(
            new Error(AudioErrorCodes.CaptureUnavailable, "Микрофон занят телефонным звонком."));
        await using var coordinator = harness.Create(DeviceRole.Child);

        await coordinator.StartAsync(CancellationToken.None);
        var transport = await harness.Listener.WaitForAcceptAsync(1);
        // Connected и Degraded публикуются почти одновременно: ждём устойчивое состояние
        // восстановления, а не промежуточный Connected.
        await WaitForStateAsync(coordinator, MediaSessionState.Degraded);

        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Capture.Sessions.Count >= 1,
            "пересоздание capture после звонка");
        await AdvanceUntilAsync(
            harness.Time,
            () => transport.SendAudioCalls > 0,
            "кадры тишины отправлены в transport");

        var recovered = harness.Capture.LastSession!;
        recovered.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot!.State);
        Assert.Null(coordinator.Snapshot.Error);
    }

    [Fact]
    public async Task Parent_ошибка_записи_восстанавливается_без_reconnect()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        // Контракт Android-адаптера: потеря focus/ошибка AudioTrack приходит как IOException.
        harness.Playback.LastSession!.WriteException = new IOException("AudioTrack занят звонком.");
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitForStateAsync(coordinator, MediaSessionState.Degraded);

        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Playback.Sessions.Count >= 2,
            "playback пересоздан после звонка");
        transport.PushEncodedFrame(new byte[] { 3 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        Assert.Equal(1, harness.Discovery.StartCalls);
        Assert.Null(coordinator.Snapshot!.Error);
        Assert.Equal(0, harness.Capture.StartCalls);
    }

    [Fact]
    public async Task Child_во_время_звонка_пересоздаёт_capture_не_чаще_backoff()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);
        var startCallsBefore = harness.Capture.StartCalls;

        // Звонок держит микрофон: текущая сессия падает, а каждая попытка переоткрытия
        // возвращает CaptureUnavailable (recoverable), пока звонок не закончится.
        for (var index = 0; index < 6; index++)
        {
            harness.Capture.StartErrorSequence.Enqueue(
                new Error(AudioErrorCodes.CaptureUnavailable, "Микрофон занят звонком."));
        }

        capture.ReadException = new IOException("Микрофон занят звонком.");
        capture.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);

        await WaitForStateAsync(coordinator, MediaSessionState.Degraded);
        await AdvanceTimeAsync(harness.Time, TimeSpan.FromSeconds(3));

        // C фиксированным 500 мс было бы 7+ попыток; backoff (500/1000/2000/4000/5000)
        // ограничивает переоткрытия в 3-секундном окне.
        var extraCalls = harness.Capture.StartCalls - startCallsBefore;
        Assert.True(
            harness.Capture.StartCalls <= 4,
            $"Ожидалось не более 4 StartCalls за 3 с, фактически {harness.Capture.StartCalls}.");
        Assert.True(extraCalls > 0, "Переоткрытие capture должно было выполняться.");

        coordinator.SnapshotChanged += (_, _) => { };
    }

    [Fact]
    public async Task Child_после_успешного_переоткрытия_capture_следующий_отказ_ретраится_через_500_мс()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);

        // Первый recoverable-отказ: backoff стартует с 500 мс, retry успешен → Reset.
        capture.ReadException = new IOException("Микрофон занят звонком.");
        capture.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);

        await WaitForStateAsync(coordinator, MediaSessionState.Degraded);
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Capture.LastSession is { } recovered && recovered != capture,
            "capture пересоздан после первого отказа");
        Assert.True(harness.Capture.StartCalls >= 2);

        // Второе падение: так как backoff сброшен после успеха, повторный retry приходит
        // вновь через 500 мс, а не через выросшее до 1000 мс+ значение.
        var recovered = harness.Capture.LastSession!;
        recovered.ReadException = new IOException("Ещё один звонок.");
        var startCallsAfter = harness.Capture.StartCalls;
        var failureAt = harness.Time.GetUtcNow();
        recovered.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);

        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Capture.StartCalls >= startCallsAfter + 1,
            "повторный retry после восстановления");

        var elapsed = harness.Time.GetUtcNow() - failureAt;
        Assert.True(
            elapsed >= TimeSpan.FromMilliseconds(500) && elapsed < TimeSpan.FromSeconds(1),
            $"После успешного переоткрытия retry ожидался через ~500 мс, фактически {elapsed}.");
    }

    [Fact]
    public async Task Parent_во_время_звонка_пересоздаёт_playback_не_чаще_backoff()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");

        // Устанавливаем media flow до звонка, чтобы транс порт считался живым.
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);
        var startCallsBefore = harness.Playback.StartCalls;

        for (var index = 0; index < 6; index++)
        {
            harness.Playback.StartErrorSequence.Enqueue(
                new Error(AudioErrorCodes.PlaybackUnavailable, "Идёт телефонный звонок."));
        }

        harness.Playback.LastSession!.WriteException = new IOException("AudioTrack занят звонком.");
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitForStateAsync(coordinator, MediaSessionState.Degraded);

        // Три секунды fake-времени при непрерывном потоке кадров и heartbeat (иначе watchdog
        // сочтёт media path/control потерянным и уведёт сессию в Reconnecting).
        for (var index = 0; index < 150; index++)
        {
            transport.RaiseHeartbeat();
            transport.PushEncodedFrame(new byte[] { 3 });
            harness.Time.Advance(TimeSpan.FromMilliseconds(20));
            await Task.Delay(5);
        }

        var extraCalls = harness.Playback.StartCalls - startCallsBefore;
        Assert.True(
            harness.Playback.StartCalls <= 4,
            $"Ожидалось не более 4 StartCalls за 3 с, фактически {harness.Playback.StartCalls}.");
        Assert.True(extraCalls > 0, "Переоткрытие playback должно было выполняться.");
    }

    [Fact]
    public async Task Child_окончание_потока_захвата_переводит_сеанс_в_Degraded()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);

        capture.CompleteStream();
        await WaitForStateAsync(coordinator, MediaSessionState.Degraded);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Child_после_долгого_backoff_без_кадра_срабатывает_first_frame_watchdog()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        var policy = new ReconnectPolicy(
            maxAttempts: 3,
            initialDelay: TimeSpan.FromMilliseconds(2500),
            maxDelay: TimeSpan.FromSeconds(3),
            jitterRatio: 0);
        await using var coordinator = harness.Create(DeviceRole.Child, policy);
        var (transport, _) = await StartFlowingChildAsync(harness, coordinator);

        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        // Backoff (2.5 с) больше первичного media timeout (2 с). Новый reconnect-attempt не получает
        // ни одного кадра: first-frame watchdog (не health-stall старого кадра) обязан перевести
        // сеанс в reconnect. По D2 на reconnect-попытке первый кадр ждётся 8 с, поэтому ждём 9 с
        // (меньше heartbeat-порога 10 с, чтобы сработал именно first-frame watchdog).
        await AdvanceUntilAsync(harness.Time, () => harness.Listener.StartCalls >= 2, "повторная попытка");
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Time.PendingTimerCount > 0, "first-frame watchdog");

        harness.Time.Advance(TimeSpan.FromSeconds(9));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);
        Assert.Equal(MediaSessionState.Reconnecting, coordinator.Snapshot!.State);
        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task SnapshotChanged_публикует_последовательность_и_не_поднимается_после_Dispose()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        var states = new ConcurrentQueue<MediaSessionState>();
        var coordinator = harness.Create(DeviceRole.Child);
        coordinator.SnapshotChanged += (_, snapshot) => states.Enqueue(snapshot.State);

        await StartFlowingChildAsync(harness, coordinator);
        await coordinator.StopAsync(CancellationToken.None);
        var eventsBeforeDispose = states.Count;
        await coordinator.DisposeAsync();

        Assert.Equal(MediaSessionState.Starting, states.First());
        Assert.Equal(MediaSessionState.Stopped, states.Last());
        Assert.Contains(MediaSessionState.Advertising, states);
        Assert.Contains(MediaSessionState.Connected, states);
        Assert.Contains(MediaSessionState.MediaFlowing, states);
        Assert.Contains(MediaSessionState.Stopping, states);
        Assert.Equal(eventsBeforeDispose, states.Count);
    }

    [Fact]
    public async Task Starting_публикуется_до_остальных_состояний_даже_при_медленном_подписчике()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var states = new ConcurrentQueue<MediaSessionState>();
        using var advertisingPublished = new ManualResetEventSlim(false);
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State is MediaSessionState.Starting)
            {
                // Старая реализация стартовала RunAsync до публикации Starting: даём ему шанс
                // опубликовать Advertising и зафиксировать инверсию порядка (T047).
                advertisingPublished.Wait(TimeSpan.FromMilliseconds(200));
            }
            else if (snapshot.State is MediaSessionState.Advertising)
            {
                advertisingPublished.Set();
            }

            states.Enqueue(snapshot.State);
        };

        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);
        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

        Assert.True(states.TryPeek(out var first));
        Assert.Equal(MediaSessionState.Starting, first);
    }

    [Fact]
    public async Task Stop_во_время_публикации_Starting_не_зависает_из_за_гейта()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        using var handlerEntered = new ManualResetEventSlim(false);
        using var releaseHandler = new ManualResetEventSlim(false);
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State is MediaSessionState.Starting)
            {
                handlerEntered.Set();
                releaseHandler.Wait(TimeSpan.FromSeconds(5));
            }
        };

        var startTask = Task.Run(() => coordinator.StartAsync(CancellationToken.None));
        Assert.True(handlerEntered.Wait(TimeSpan.FromSeconds(5)));
        var stopTask = coordinator.StopAsync(CancellationToken.None);
        releaseHandler.Set();

        var stop = await stopTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(stop.IsSuccess);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

        var start = await startTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(start.IsSuccess);
    }

    [Fact]
    public async Task DisposeAsync_идемпотентен_и_после_него_Start_Stop_дают_invalid_state()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        var coordinator = harness.Create(DeviceRole.Child);
        await coordinator.StartAsync(CancellationToken.None);
        var listenerSession = Assert.Single(harness.Listener.Sessions);

        await coordinator.DisposeAsync();
        await coordinator.DisposeAsync();

        Assert.Equal(MediaSessionState.Stopped, coordinator.Snapshot!.State);
        Assert.Equal(1, listenerSession.DisposeCalls);

        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.False(start.IsSuccess);
        Assert.Equal(MediaSessionErrorCodes.InvalidState, start.Error!.Code);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.False(stop.IsSuccess);
        Assert.Equal(MediaSessionErrorCodes.InvalidState, stop.Error!.Code);
    }

    [Fact]
    public async Task Stop_до_запуска_даёт_invalid_state()
    {
        var harness = new Harness();
        await using var coordinator = harness.Create(DeviceRole.Child);

        var stop = await coordinator.StopAsync(CancellationToken.None);

        Assert.False(stop.IsSuccess);
        Assert.Equal(MediaSessionErrorCodes.InvalidState, stop.Error!.Code);
        Assert.Null(coordinator.Snapshot);
    }

    [Fact]
    public async Task Snapshot_хранит_только_короткий_fingerprint_peer()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        var fingerprint = new string('a', 64);
        await using var coordinator = harness.Create(DeviceRole.Child, peerFingerprintSha256: fingerprint);

        var start = await coordinator.StartAsync(CancellationToken.None);

        Assert.True(start.IsSuccess);
        Assert.Equal(fingerprint[..8], start.Value.PeerFingerprintShort);
        Assert.DoesNotContain(fingerprint, start.Value.ToString());
        Assert.NotNull(start.Value.SessionId);
    }

    [Fact]
    public void Конструктор_отклоняет_некорректный_fingerprint_peer()
    {
        var harness = new Harness();

        Assert.Throws<ArgumentException>(() => harness.Create(DeviceRole.Child, peerFingerprintSha256: "not-a-sha256"));
        Assert.Throws<ArgumentException>(() => harness.Create(DeviceRole.Unknown));
    }


    [Fact]
    public async Task Parent_без_первого_аудиокадра_уходит_в_reconnect_по_watchdog()
    {
        var harness = new Harness();
        var connectSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Transport.ConnectHandler = _ =>
        {
            connectSignal.TrySetResult();
            return Task.FromResult(Result<IRealtimeTransportSession>.Success(new FakeRealtimeTransportSession()));
        };
        await using var coordinator = harness.Create(DeviceRole.Parent);

        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);
        Assert.Equal(MediaSessionState.Discovering, start.Value.State);

        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await connectSignal.Task.WaitAsync(TestTimeout);

        // Ни одного аудиокадра не приходит: watchdog обязан заметить «media path не подтвердился»
        // по истечении mediaTimeout (2 с) и уйти в reconnect, а не висеть в Connected.
        var reconnect = await WaitForStateAsyncWithTimeAsync(
            harness.Time,
            coordinator,
            MediaSessionState.Reconnecting);

        Assert.Equal(DeviceRole.Parent, reconnect.Role);
        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.True(stop.IsSuccess);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Parent_на_reconnect_медленный_первый_кадр_не_срывает_попытку_за_2с()
    {
        var harness = new Harness();
        var transports = new List<FakeRealtimeTransportSession>();
        harness.Transport.ConnectHandler = _ =>
        {
            var session = new FakeRealtimeTransportSession();
            transports.Add(session);
            return Task.FromResult(Result<IRealtimeTransportSession>.Success(session));
        };
        harness.Discovery.AutoPeer = CreatePeer();
        await using var coordinator = harness.Create(DeviceRole.Parent);

        await coordinator.StartAsync(CancellationToken.None);
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");
        transports[0].PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        transports[0].Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Discovery.StartCalls >= 2 && transports.Count >= 2,
            "вторая попытка подключения");
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.Sessions.Count >= 2, "playback второго attempt");

        // D2: на reconnect-попытке первый кадр ждётся 8 с от PublishConnected. 3 с без кадра
        // не должны срывать попытку (первичный порог 2 с к reconnect не применяется).
        await AdvanceTimeAsync(harness.Time, TimeSpan.FromSeconds(3));

        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot!.State);
        Assert.Equal(2, harness.Discovery.StartCalls);
        Assert.Equal(2, harness.Transport.ConnectCalls);
        Assert.Equal(2, harness.Playback.StartCalls);

        var recovered = transports[1];
        recovered.RaiseHeartbeat();
        recovered.PushEncodedFrame(new byte[] { 2 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task MonitoringMediaSession_освобождает_codec_и_connectivity_при_dispose()
    {
        var harness = new Harness();
        var coordinator = harness.Create(DeviceRole.Child);
        var session = new MonitoringMediaSession(coordinator, harness.Codec, harness.Connectivity);

        await session.DisposeAsync();
        await session.DisposeAsync();

        Assert.Equal(1, harness.Codec.DisposeCalls);
        Assert.Equal(1, harness.Connectivity.DisposeCalls);
    }

    [Fact]
    public async Task Heartbeat_поднимает_control_health_и_не_ломает_MediaFlowing()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (transport, capture) = await StartFlowingChildAsync(harness, coordinator);

        // Transport Connected, но heartbeat ещё не измерялся: health сохраняет транспортную оценку.
        Assert.Equal(SessionChannelState.Connected, coordinator.Snapshot!.Health!.Control);

        transport.RaiseHeartbeat();
        Assert.Equal(SessionChannelState.Connected, coordinator.Snapshot!.Health!.Control);

        // Heartbeat стареет (без срабатывания watchdog): control деградирует, media остаётся Flowing.
        for (var index = 0; index < 12; index++)
        {
            capture.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        var aged = coordinator.Snapshot!;
        Assert.Equal(MediaSessionState.MediaFlowing, aged.State);
        Assert.Equal(SessionChannelState.Degraded, aged.Health!.Control);

        transport.RaiseHeartbeat();
        var refreshed = coordinator.Snapshot!;
        Assert.Equal(SessionChannelState.Connected, refreshed.Health!.Control);
        Assert.Equal(MediaSessionState.MediaFlowing, refreshed.State);
        Assert.False(refreshed.ParentAlarmActive);
    }

    [Fact]
    public async Task Отсутствие_heartbeat_переводит_сеанс_в_Degraded_Reconnecting()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        var states = new ConcurrentQueue<MediaSessionState>();
        await using var coordinator = harness.Create(DeviceRole.Child);
        coordinator.SnapshotChanged += (_, snapshot) => states.Enqueue(snapshot.State);
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);

        // Media flow искусственно поддерживается, а heartbeat отсутствует: watchdog обязан сработать
        // по heartbeat-порогу (10 с) отдельно от media stall, а не ждать остановки кадров.
        var deadline = DateTime.UtcNow + TestTimeout;
        while (coordinator.Snapshot?.State != MediaSessionState.Reconnecting)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Не дождались reconnect по realtime.heartbeat_missed.");
            }

            capture.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        Assert.Contains(MediaSessionState.Degraded, states);
        Assert.Contains(MediaSessionState.Reconnecting, states);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Heartbeat_missed_транспорта_установленной_сессии_ретраит_без_Failed()
    {
        // D1 (F11): устаревший тест «Heartbeat_missed_транспорта_даёт_Failed_с_typed_кодом»
        // закреплял отменённое спекой поведение. Потеря control heartbeat установленной сессией
        // ведёт к Reconnecting и бесконечным ретраям до явного Stop, а не к terminal Failed.
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child, Harness.CreatePolicy(maxAttempts: 1));
        var (transport, _) = await StartFlowingChildAsync(harness, coordinator);

        transport.Fail(new Error(RealtimeTransportErrorCodes.HeartbeatMissed, "Pong не пришёл."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        harness.Listener.EnqueueStartFailure(
            new Error(RealtimeTransportErrorCodes.HeartbeatMissed, "Повтор: pong не пришёл."));
        await AdvanceUntilAsync(harness.Time, () => harness.Listener.StartCalls >= 2, "повторная попытка");
        await harness.Listener.WaitForStartAsync(2);
        harness.Time.Advance(TimeSpan.FromMilliseconds(200));
        await Task.Delay(10);

        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot!.State);
        Assert.False(coordinator.Snapshot.ParentAlarmActive);

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task ParentLossAlarm_поднимается_при_потере_peer_и_снимается_при_восстановлении()
    {
        var harness = new Harness();
        var transports = new List<FakeRealtimeTransportSession>();
        harness.Transport.ConnectHandler = _ =>
        {
            var session = new FakeRealtimeTransportSession();
            transports.Add(session);
            return Task.FromResult(Result<IRealtimeTransportSession>.Success(session));
        };
        var alarmSnapshots = new ConcurrentQueue<(MediaSessionState State, bool Alarm)>();
        await using var coordinator = harness.Create(DeviceRole.Parent, Harness.CreatePolicy(maxAttempts: 3));
        coordinator.SnapshotChanged += (_, snapshot) => alarmSnapshots.Enqueue((snapshot.State, snapshot.ParentAlarmActive));

        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");
        var transport = transports[0];
        transport.RaiseHeartbeat();
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);
        Assert.False(coordinator.Snapshot!.ParentAlarmActive);

        // Heartbeat и media живы: 10 секунд виртуального времени тревога не поднимается.
        for (var index = 0; index < 20; index++)
        {
            transport.RaiseHeartbeat();
            transport.PushEncodedFrame(new byte[] { (byte)index });
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        Assert.False(coordinator.Snapshot.ParentAlarmActive);

        // Peer замолчал: media watchdog уводит сеанс в reconnect, а локальная тревога Parent
        // поднимается по собственному порогу (15 с) независимо от ответа Child.
        var deadline = DateTime.UtcNow + TestTimeout;
        while (coordinator.Snapshot?.ParentAlarmActive != true)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("ParentLossAlarm не поднялась при потере peer-а.");
            }

            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        Assert.Contains(alarmSnapshots, entry => entry.Alarm && entry.State is not MediaSessionState.Failed);

        // Восстановление: следующая reconnect-попытка находит peer, media flow возвращается,
        // тревога снимается без терминального состояния.
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Discovery.StartCalls >= 2 && harness.Discovery.LastSession is not null,
            "повторный discovery");
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.Sessions.Count >= 2, "playback второго attempt");
        var recovered = transports[^1];
        recovered.RaiseHeartbeat();
        recovered.PushEncodedFrame(new byte[] { 2 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        Assert.False(coordinator.Snapshot!.ParentAlarmActive);
        Assert.Contains(alarmSnapshots, entry => !entry.Alarm && entry.State is MediaSessionState.MediaFlowing);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.False(stop.Value.ParentAlarmActive);
    }

    [Fact]
    public async Task Parent_потеря_peer_после_обрыва_держит_тревогу_без_terminal_Failed()
    {
        // D1 (F11): устаревший тест «Terminal_Failed_Parent_поднимает_ParentAlarmActive»
        // закреплял отменённое спекой поведение (установленная сессия уходила в Failed после
        // исчерпания MaxAttempts). Теперь Parent остаётся в Reconnecting, а тревога активна,
        // пока peer недоступен; terminal Failed не наступает.
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        var connectCalls = 0;
        harness.Transport.ConnectHandler = _ =>
        {
            connectCalls++;
            return connectCalls == 1
                ? Task.FromResult(Result<IRealtimeTransportSession>.Success(transport))
                : Task.FromResult(Result<IRealtimeTransportSession>.Failure(
                    new Error(RealtimeTransportErrorCodes.PeerUnavailable, "Peer недоступен.")));
        };
        await using var coordinator = harness.Create(DeviceRole.Parent, Harness.CreatePolicy(maxAttempts: 1));
        await StartFlowingParentAsync(harness, coordinator, transport);

        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Discovery.StartCalls >= 2 && harness.Discovery.LastSession is not null,
            "повторный discovery");
        harness.Discovery.LastSession!.AddPeer(CreatePeer());

        var deadline = DateTime.UtcNow + TestTimeout;
        while (coordinator.Snapshot?.ParentAlarmActive != true)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Тревога Parent не поднялась при потере peer-а.");
            }

            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        Assert.True(coordinator.Snapshot!.ParentAlarmActive);
        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot.State);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Telemetry_считает_кадры_uptime_и_сбрасывается_при_новом_запуске()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        await StartFlowingChildAsync(harness, coordinator);

        var telemetry = coordinator.Snapshot!.Telemetry!;
        Assert.Equal(2, telemetry.SentFrames);
        Assert.Equal(0, telemetry.ReceivedFrames);
        Assert.Equal(0, telemetry.ReconnectAttempts);
        Assert.NotNull(telemetry.LastMediaFrameAt);

        harness.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(coordinator.Snapshot!.Telemetry!.Uptime >= TimeSpan.FromSeconds(1));

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

        var restart = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(restart.IsSuccess);
        Assert.Equal(0, restart.Value.Telemetry!.SentFrames);
        Assert.Equal(0, restart.Value.Telemetry.ReconnectAttempts);
        Assert.Null(restart.Value.Telemetry.LastMediaFrameAt);
    }

    [Fact]
    public async Task Parent_telemetry_считает_принятые_кадры()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);
        Assert.Equal(1, coordinator.Snapshot!.Telemetry!.ReceivedFrames);

        transport.PushEncodedFrame(new byte[] { 7 });
        await WaitUntilAsync(
            () => harness.Playback.LastSession!.GetWrittenPcm().Count >= 2,
            "второй кадр записан");

        var telemetry = coordinator.Snapshot!.Telemetry!;
        Assert.Equal(2, telemetry.ReceivedFrames);
        Assert.Equal(0, telemetry.SentFrames);
        Assert.NotNull(telemetry.LastMediaFrameAt);
    }

    [Fact]
    public async Task Telemetry_считает_попытки_переподключения()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (transport, _) = await StartFlowingChildAsync(harness, coordinator);
        Assert.Equal(0, coordinator.Snapshot!.Telemetry!.ReconnectAttempts);

        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);
        await AdvanceUntilAsync(harness.Time, () => harness.Listener.StartCalls >= 2, "вторая попытка");
        await WaitUntilAsync(
            () => coordinator.Snapshot?.Telemetry?.ReconnectAttempts == 1,
            "счётчик reconnect");

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(1, stop.Value.Telemetry!.ReconnectAttempts);
    }

    [Fact]
    public void MediaSessionTelemetry_отклоняет_отрицательные_значения()
    {
        Assert.Throws<ArgumentException>(() => new MediaSessionTelemetry(-1, 0, 0, TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => new MediaSessionTelemetry(0, -1, 0, TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => new MediaSessionTelemetry(0, 0, -1, TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => new MediaSessionTelemetry(0, 0, 0, TimeSpan.FromSeconds(-1)));
        Assert.Throws<ArgumentException>(() => new MediaSessionTelemetry(0, 0, 0, TimeSpan.Zero, droppedFrames: -1));
        Assert.Throws<ArgumentException>(() => new MediaSessionTelemetry(0, 0, 0, TimeSpan.Zero, recoveredFrames: -1));

        var telemetry = new MediaSessionTelemetry(3, 4, 5, TimeSpan.FromSeconds(6), DateTimeOffset.UnixEpoch);
        Assert.Equal(3, telemetry.SentFrames);
        Assert.Equal(4, telemetry.ReceivedFrames);
        Assert.Equal(5, telemetry.ReconnectAttempts);
        Assert.Equal(TimeSpan.FromSeconds(6), telemetry.Uptime);
        Assert.Equal(DateTimeOffset.UnixEpoch, telemetry.LastMediaFrameAt);
        Assert.Equal(0, telemetry.DroppedFrames);
        Assert.Equal(0, telemetry.RecoveredFrames);

        var full = new MediaSessionTelemetry(
            1, 2, 3, TimeSpan.FromSeconds(4), null, droppedFrames: 7, recoveredFrames: 9);
        Assert.Equal(7, full.DroppedFrames);
        Assert.Equal(9, full.RecoveredFrames);
    }

    [Fact]
    public async Task Parent_телеметрия_считает_dropped_и_recovered_кадры()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);
        Assert.Equal(0, coordinator.Snapshot!.Telemetry!.DroppedFrames);
        Assert.Equal(0, coordinator.Snapshot!.Telemetry!.RecoveredFrames);

        var decodesBefore = harness.Codec.GetDecodedFrameLengths().Count;

        // Битый кадр: кодек бросает ArgumentException → координатор пропускает кадр и считает dropped.
        harness.Codec.DecodeFailures.Enqueue(new ArgumentException("Opus-кадр повреждён."));
        transport.PushEncodedFrame(new byte[] { 0xFF, 0xFF, 0xFF });
        // Разрыв RTP-нумерации: FEC-декод предыдущего кадра успешен → recovered.
        transport.PushEncodedFrame(new byte[] { 1, 2, 3 }, lostFramesBefore: 1);

        await WaitUntilAsync(
            () => harness.Codec.GetDecodedFrameLengths().Count >= decodesBefore + 3,
            "битый кадр и FEC-кадр обработаны декодером");

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.Equal(1, stop.Value.Telemetry!.DroppedFrames);
        Assert.Equal(1, stop.Value.Telemetry!.RecoveredFrames);
    }

    [Fact]
    public void MediaSessionSnapshot_тревога_Parent_допустима_только_для_Parent()
    {
        Assert.Throws<ArgumentException>(() => new MediaSessionSnapshot(
            DeviceRole.Child,
            MediaSessionState.Connected,
            parentAlarmActive: true));

        var parent = new MediaSessionSnapshot(
            DeviceRole.Parent,
            MediaSessionState.MediaFlowing,
            parentAlarmActive: true);
        Assert.True(parent.ParentAlarmActive);
        Assert.Null(parent.Telemetry);
    }

    [Fact]
    public void MediaSessionSnapshot_AudioLevelPercent_по_умолчанию_ноль()
    {
        var snapshot = new MediaSessionSnapshot(DeviceRole.Child, MediaSessionState.Connected);

        Assert.Equal(0, snapshot.AudioLevelPercent);
    }

    [Fact]
    public void MediaSessionSnapshot_AudioLevelPercent_сохраняет_переданное_значение()
    {
        var snapshot = CreateSnapshotWithAudioLevel(DeviceRole.Parent, MediaSessionState.MediaFlowing, 75);

        Assert.Equal(75, snapshot.AudioLevelPercent);
    }

    [Fact]
    public void MediaSessionSnapshot_AudioLevelPercent_отрицательный_бросает_ArgumentOutOfRangeException()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => CreateSnapshotWithAudioLevel(DeviceRole.Parent, MediaSessionState.MediaFlowing, -1));

        Assert.Equal("audioLevelPercent", exception.ParamName);
    }

    [Fact]
    public void MediaSessionSnapshot_AudioLevelPercent_больше_100_бросает_ArgumentOutOfRangeException()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => CreateSnapshotWithAudioLevel(DeviceRole.Parent, MediaSessionState.MediaFlowing, 101));

        Assert.Equal("audioLevelPercent", exception.ParamName);
    }

    [Fact]
    public async Task Parent_громкие_кадры_поднимают_AudioLevelPercent_в_snapshot_а_тишина_снижает()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);
        var liveSnapshots = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => liveSnapshots.Enqueue(snapshot);

        // FakeAudioCodec заполняет декодированный PCM одним байтом: 0x7F7F = 32639 — громкий звук.
        harness.Codec.DecodedPayloadFill = [0x7F];
        for (var index = 0; index < 20; index++)
        {
            transport.RaiseHeartbeat();
            transport.PushEncodedFrame(new byte[] { 1 });
            harness.Time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5);
        }

        await WaitUntilAsync(
            () => coordinator.Snapshot is { } snapshot && snapshot.AudioLevelPercent > 0,
            "AudioLevelPercent поднялся на громких кадрах");
        var loudLevel = coordinator.Snapshot!.AudioLevelPercent;
        Assert.True(loudLevel > 0, $"Ожидался ненулевой AudioLevelPercent на громком звуке, факт: {loudLevel}.");
        Assert.Contains(liveSnapshots, snapshot => snapshot.AudioLevelPercent > 0);

        // Тишина: FakeAudioCodec заполняет PCM нулями; уровень обязан снизиться.
        harness.Codec.DecodedPayloadFill = [0x00];
        for (var index = 0; index < 60; index++)
        {
            transport.RaiseHeartbeat();
            transport.PushEncodedFrame(new byte[] { 2 });
            harness.Time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5);
        }

        await WaitUntilAsync(
            () => coordinator.Snapshot is { } snapshot && snapshot.AudioLevelPercent < loudLevel,
            "AudioLevelPercent снизился на тишине");
        var silentLevel = coordinator.Snapshot!.AudioLevelPercent;
        Assert.True(
            silentLevel < loudLevel,
            $"Ожидалось снижение AudioLevelPercent после тишины: громкий {loudLevel}, тихий {silentLevel}.");
    }

    [Fact]
    public async Task Child_локальный_уровень_растёт_на_громких_кадрах_и_сбрасывается_Stop()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);

        // D8 (F24): Child считает локальный уровень по захваченному PCM (только для индикатора,
        // без отправки). Кадр 0x7F7F = 32639 — громкий звук; FakeAudioCaptureSession копирует
        // кадры в pcmBuffer, и детектор Child должен поднять AudioLevelPercent.
        var loudFrame = new byte[AudioFormat.Default.Frame20MsBytes];
        Array.Fill(loudFrame, (byte)0x7F);
        for (var index = 0; index < 20; index++)
        {
            capture.PushPcm(loudFrame);
            harness.Time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5);
        }

        await WaitUntilAsync(
            () => coordinator.Snapshot is { } snapshot && snapshot.AudioLevelPercent > 0,
            "локальный AudioLevelPercent Child поднялся на громких кадрах");
        Assert.True(
            coordinator.Snapshot!.AudioLevelPercent > 0,
            $"Ожидался ненулевой AudioLevelPercent Child, факт: {coordinator.Snapshot.AudioLevelPercent}.");

        var stop = await coordinator.StopAsync(CancellationToken.None);

        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.Equal(0, stop.Value.AudioLevelPercent);
        Assert.Equal(0, coordinator.Snapshot!.AudioLevelPercent);
    }

    [Fact]
    public async Task Child_тишина_держит_локальный_уровень_в_нуле()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);

        var silentFrame = new byte[AudioFormat.Default.Frame20MsBytes];
        for (var index = 0; index < 10; index++)
        {
            capture.PushPcm(silentFrame);
            harness.Time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5);
        }

        await WaitUntilAsync(
            () => (coordinator.Snapshot!.Telemetry?.SentFrames ?? 0) >= 10,
            "Child отправил кадры тишины");
        Assert.Equal(0, coordinator.Snapshot!.AudioLevelPercent);
    }

    [Fact]
    public async Task Child_при_занятом_микрофоне_уровень_сбрасывается_на_тишине()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);

        var loudFrame = new byte[AudioFormat.Default.Frame20MsBytes];
        Array.Fill(loudFrame, (byte)0x7F);
        for (var index = 0; index < 5; index++)
        {
            capture.PushPcm(loudFrame);
            harness.Time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5);
        }

        await WaitUntilAsync(
            () => coordinator.Snapshot is { } snapshot && snapshot.AudioLevelPercent > 0,
            "локальный AudioLevelPercent Child поднялся перед звонком");

        // Звонок занимает микрофон: чтение падает, повторный старт capture недоступен, media loop
        // отправляет кадры тишины — локальный индикатор Child должен спадать на тишине.
        harness.Capture.StartError = new Error(AudioErrorCodes.CaptureUnavailable, "Микрофон занят звонком.");
        capture.ReadException = new IOException("Микрофон занят звонком.");
        capture.PushPcm(loudFrame);
        for (var index = 0; index < 150; index++)
        {
            harness.Time.Advance(TimeSpan.FromMilliseconds(25));
            await Task.Delay(2);
        }

        await WaitUntilAsync(
            () => coordinator.Snapshot is { } snapshot && snapshot.AudioLevelPercent == 0,
            "локальный уровень Child сброшен в ветке тишины при занятом микрофоне");
        Assert.Equal(0, coordinator.Snapshot!.AudioLevelPercent);
    }

    [Fact]
    public async Task Parent_Stop_сбрасывает_AudioLevelPercent_в_терминальном_снимке()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        var playbackDbg = await StartFlowingParentAsync(harness, coordinator, transport);

        harness.Codec.DecodedPayloadFill = [0x7F];
        for (var index = 0; index < 10; index++)
        {
            transport.RaiseHeartbeat();
            transport.PushEncodedFrame(new byte[] { 1 });
            harness.Time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5);
        }

        await WaitUntilAsync(
            () => coordinator.Snapshot is { } snapshot && snapshot.AudioLevelPercent > 0,
            "AudioLevelPercent поднялся перед Stop");
        var loudLevel = coordinator.Snapshot!.AudioLevelPercent;
        Assert.True(loudLevel > 0, $"Перед Stop ожидался ненулевой уровень, факт: {loudLevel}.");

        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        var stoppingEvent = events.Last(snapshot => snapshot.State == MediaSessionState.Stopping);

        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.Equal(0, stop.Value.AudioLevelPercent);
        Assert.Equal(0, stoppingEvent.AudioLevelPercent);
        Assert.Equal(0, coordinator.Snapshot!.AudioLevelPercent);
    }

    [Fact]
    public async Task Parent_при_переходе_в_Reconnecting_сбрасывает_AudioLevelPercent_в_ноль()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        _ = await StartFlowingParentAsync(harness, coordinator, transport);

        harness.Codec.DecodedPayloadFill = [0x7F];
        for (var index = 0; index < 10; index++)
        {
            transport.RaiseHeartbeat();
            transport.PushEncodedFrame(new byte[] { 1 });
            harness.Time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5);
        }

        await WaitUntilAsync(
            () => coordinator.Snapshot is { } snapshot && snapshot.AudioLevelPercent > 0,
            "AudioLevelPercent поднялся перед потерей связи");
        var loudLevel = coordinator.Snapshot!.AudioLevelPercent;
        Assert.True(loudLevel > 0, $"Перед потерей связи ожидался ненулевой уровень, факт: {loudLevel}.");

        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        var reconnecting = await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        Assert.Equal(0, reconnecting.AudioLevelPercent);
        Assert.Equal(0, coordinator.Snapshot!.AudioLevelPercent);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Parent_запоздалый_кадр_после_Stop_не_перезаписывает_сброшенный_AudioLevelPercent()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        var playbackDbg = await StartFlowingParentAsync(harness, coordinator, transport);

        harness.Codec.DecodedPayloadFill = [0x7F];
        transport.RaiseHeartbeat();
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitUntilAsync(
            () => coordinator.Snapshot is { } snapshot && snapshot.AudioLevelPercent > 0,
            "AudioLevelPercent поднялся до Stop");

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(0, coordinator.Snapshot!.AudioLevelPercent);
        var snapshotsAfterStop = 0;
        coordinator.SnapshotChanged += (_, _) => Interlocked.Increment(ref snapshotsAfterStop);

        // Кадр приходит уже после остановки: media-loop завершён, а UpdateAudioLevelPercent
        // отказывается писать уровень после Stop (guard: _disposed/_stopRequested/IsTerminal).
        transport.RaiseHeartbeat();
        transport.PushEncodedFrame(new byte[] { 2 });
        harness.Time.Advance(TimeSpan.FromMilliseconds(500));
        await Task.Delay(20);

        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.Equal(0, coordinator.Snapshot!.AudioLevelPercent);
        Assert.Equal(0, snapshotsAfterStop);
    }

    [Fact]
    public async Task Parent_DisposeAsync_сбрасывает_AudioLevelPercent_и_не_публикует_после_terminal()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var coordinator = harness.Create(DeviceRole.Parent);
        var playbackDbg = await StartFlowingParentAsync(harness, coordinator, transport);

        harness.Codec.DecodedPayloadFill = [0x7F];
        for (var index = 0; index < 10; index++)
        {
            transport.RaiseHeartbeat();
            transport.PushEncodedFrame(new byte[] { 1 });
            harness.Time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5);
        }

        await WaitUntilAsync(
            () => coordinator.Snapshot is { } snapshot && snapshot.AudioLevelPercent > 0,
            "AudioLevelPercent поднялся перед Dispose");

        await coordinator.DisposeAsync();

        Assert.Equal(MediaSessionState.Stopped, coordinator.Snapshot!.State);
        Assert.Equal(0, coordinator.Snapshot.AudioLevelPercent);

        transport.PushEncodedFrame(new byte[] { 2 });
        await Task.Delay(20);
        Assert.Equal(0, coordinator.Snapshot.AudioLevelPercent);
    }

    private static MediaSessionSnapshot CreateSnapshotWithAudioLevel(
        DeviceRole role,
        MediaSessionState state,
        int audioLevelPercent) =>
        new(role, state, audioLevelPercent: audioLevelPercent);

    [Fact]
    public async Task Heartbeat_порог_из_конструктора_используется()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child, heartbeatTimeout: TimeSpan.FromSeconds(3));
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);
        var startedAt = harness.Time.GetUtcNow();

        // Media flow поддерживается кадрами, heartbeat отсутствует: до настроенного порога 3 s живём.
        for (var index = 0; index < 4; index++)
        {
            capture.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);

        var deadline = DateTime.UtcNow + TestTimeout;
        while (coordinator.Snapshot?.State != MediaSessionState.Reconnecting)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Не дождались reconnect по настроенному heartbeatTimeout.");
            }

            capture.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);
            harness.Time.Advance(TimeSpan.FromMilliseconds(250));
            await Task.Delay(5);
        }

        var elapsed = harness.Time.GetUtcNow() - startedAt;
        Assert.InRange(elapsed, TimeSpan.FromSeconds(2.9), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Parent_alarm_threshold_из_конструктора_используется()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var alarmSnapshots = new ConcurrentQueue<(MediaSessionState State, bool Alarm)>();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            parentAlarmThreshold: TimeSpan.FromSeconds(1));
        coordinator.SnapshotChanged += (_, snapshot) => alarmSnapshots.Enqueue((snapshot.State, snapshot.ParentAlarmActive));
        await StartFlowingParentAsync(harness, coordinator, transport);
        var aliveAt = harness.Time.GetUtcNow();

        var deadline = DateTime.UtcNow + TestTimeout;
        while (coordinator.Snapshot?.ParentAlarmActive != true)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("ParentLossAlarm не поднялась по настроенному порогу 1 s.");
            }

            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        var elapsed = harness.Time.GetUtcNow() - aliveAt;
        Assert.InRange(elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(2));
        Assert.Contains(
            alarmSnapshots,
            entry => entry.Alarm && entry.State is MediaSessionState.MediaFlowing);
    }

    [Fact]
    public async Task Parent_media_тревога_поднимается_при_остановке_кадров_и_снимается_восстановлением()
    {
        var harness = new Harness();
        var transports = new List<FakeRealtimeTransportSession>();
        harness.Transport.ConnectHandler = _ =>
        {
            var session = new FakeRealtimeTransportSession();
            transports.Add(session);
            return Task.FromResult(Result<IRealtimeTransportSession>.Success(session));
        };
        var alarmSnapshots = new ConcurrentQueue<(MediaSessionState State, bool Alarm)>();
        await using var coordinator = harness.Create(DeviceRole.Parent);
        coordinator.SnapshotChanged += (_, snapshot) => alarmSnapshots.Enqueue((snapshot.State, snapshot.ParentAlarmActive));

        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");
        var transport = transports[0];
        transport.RaiseHeartbeat();
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);
        Assert.False(coordinator.Snapshot!.ParentAlarmActive);

        // Heartbeat продолжает идти (control жив), кадров нет: watchdog фиксирует media loss и
        // поднимает media-тревогу Parent независимо от control-канала (FR-002 007).
        var deadline = DateTime.UtcNow + TestTimeout;
        while (coordinator.Snapshot?.State is not (MediaSessionState.Degraded or MediaSessionState.Reconnecting))
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Не дождались media-тревоги Parent.");
            }

            transport.RaiseHeartbeat();
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        Assert.True(coordinator.Snapshot!.ParentAlarmActive);
        Assert.Contains(
            alarmSnapshots,
            entry => entry.Alarm
                && entry.State is (MediaSessionState.Degraded or MediaSessionState.Reconnecting));

        // Восстановление: reconnect находит peer, кадры снова идут — тревога снимается.
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Discovery.StartCalls >= 2 && harness.Discovery.LastSession is not null,
            "повторный discovery");
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.Sessions.Count >= 2, "playback второго attempt");
        var recovered = transports[^1];
        recovered.RaiseHeartbeat();
        recovered.PushEncodedFrame(new byte[] { 2 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        Assert.False(coordinator.Snapshot!.ParentAlarmActive);
        Assert.Contains(
            alarmSnapshots,
            entry => !entry.Alarm && entry.State is MediaSessionState.MediaFlowing);
    }

    [Fact]
    public async Task Parent_media_тревога_не_теряется_при_занятом_terminalPublicationGate()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);

        var gate = GetPrivateField<SemaphoreSlim>(coordinator, "_terminalPublicationGate");
        var attemptGeneration = GetPrivateField<long>(coordinator, "_attemptGeneration");

        Assert.True(gate.Wait(0), "Тестовый поток должен занять _terminalPublicationGate.");
        try
        {
            InvokePrivate(coordinator, "ActivateMediaAlarm", attemptGeneration);
        }
        finally
        {
            gate.Release();
        }

        Assert.True(
            coordinator.Snapshot!.ParentAlarmActive,
            "Media-тревога Parent не должна теряться при занятом _terminalPublicationGate: "
            + "_mediaAlarmActive обязан выставиться, а не теряться из-за раннего return до установки флага.");
    }

    [Fact]
    public async Task Первый_heartbeat_до_media_loop_не_теряется()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);
        var transport = await harness.Listener.WaitForAcceptAsync(1);

        await WaitForStateAsync(coordinator, MediaSessionState.Connected);

        // Pong приходит до старта capture/media loop: подписка уже активна в attempt (L7), а
        // последующий старт media loop не сбрасывает отметку heartbeat.
        transport.RaiseHeartbeat();

        await WaitUntilAsync(() => harness.Capture.LastSession is not null, "capture стартовал");
        var capture = harness.Capture.LastSession!;
        capture.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        Assert.Equal(SessionChannelState.Connected, coordinator.Snapshot!.Health!.Control);
    }

    [Fact]
    public async Task Live_telemetry_обновляется_без_смены_state_и_замирает_после_Stop()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);
        var liveSnapshots = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => liveSnapshots.Enqueue(snapshot);
        var sentBefore = coordinator.Snapshot!.Telemetry!.SentFrames;
        var uptimeBefore = coordinator.Snapshot!.Telemetry!.Uptime;

        // 2.5 s виртуального времени: кадры поддерживают media flow; telemetry должна расти без
        // смены State за счёт периодического live-refresh (device-test v0.4.0).
        for (var index = 0; index < 5; index++)
        {
            capture.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        var live = coordinator.Snapshot!;
        Assert.Equal(MediaSessionState.MediaFlowing, live.State);
        Assert.True(live.Telemetry!.SentFrames >= sentBefore + 5);
        Assert.True(live.Telemetry.Uptime >= uptimeBefore + TimeSpan.FromSeconds(2));
        Assert.Contains(liveSnapshots, snapshot => snapshot.Telemetry!.SentFrames > sentBefore);
        Assert.All(liveSnapshots, snapshot => Assert.Equal(MediaSessionState.MediaFlowing, snapshot.State));

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        var eventsAfterStop = liveSnapshots.Count;

        // После Stop таймер live-refresh остановлен: время идёт, но снимков больше нет.
        harness.Time.Advance(TimeSpan.FromSeconds(5));
        await Task.Delay(20);

        Assert.Equal(eventsAfterStop, liveSnapshots.Count);
    }

    [Fact]
    public async Task Live_подписчик_не_удерживает_terminalPublicationGate_и_StopAsync_не_зависает()
    {
        var harness = new Harness();
        await using var coordinator = harness.Create(DeviceRole.Parent);
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);
        Assert.Equal(MediaSessionState.Discovering, start.Value.State);

        using var liveHandlerEntered = new ManualResetEventSlim(false);
        using var releaseLiveHandler = new ManualResetEventSlim(false);
        var blocked = 0;
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State is MediaSessionState.Discovering
                && Interlocked.CompareExchange(ref blocked, 1, 0) == 0)
            {
                liveHandlerEntered.Set();
                releaseLiveHandler.Wait(TimeSpan.FromSeconds(10));
            }
        };

        var advanceTask = Task.Run(() => harness.Time.Advance(TimeSpan.FromSeconds(1)));
        Assert.True(
            liveHandlerEntered.Wait(TimeSpan.FromSeconds(5)),
            "Live-подписчик не был вызван таймером live-refresh.");

        var stopTask = coordinator.StopAsync(CancellationToken.None);
        try
        {
            var completed = await Task.WhenAny(stopTask, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.True(
                ReferenceEquals(completed, stopTask),
                "StopAsync не должен ждать SnapshotChanged-подписчика live-публикации: "
                + "_terminalPublicationGate обязан освобождаться до вызова подписчика.");
            var stop = await stopTask.WaitAsync(TestTimeout);
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        }
        finally
        {
            releaseLiveHandler.Set();
            await stopTask.WaitAsync(TestTimeout);
            await advanceTask.WaitAsync(TestTimeout);
        }
    }

    [Fact]
    public async Task Повторное_подключение_после_setup_timeout_ретраит_без_terminal_Failed()
    {
        // D1 (F11): устаревший тест «Повторное_подключение_ограничено_setup_timeout_и_уходит_в_Failed»
        // закреплял отменённое спекой поведение. Setup timeout по-прежнему ограничивает каждую
        // reconnect-попытку, но установленная сессия после него запускает следующий ретрай,
        // а не terminal Failed.
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            policy: Harness.CreatePolicy(maxAttempts: 1),
            reconnectAttemptTimeout: TimeSpan.FromSeconds(3));
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");
        transport.RaiseHeartbeat();
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Discovery.StartCalls >= 2 && harness.Discovery.LastSession is not null,
            "повторный discovery");

        // Повторная попытка висит в discovery без peer-а: setup timeout 3 s обязан завершить её и
        // запустить следующую попытку, не уводя установленную сессию в terminal Failed.
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Discovery.StartCalls >= 3,
            "следующая попытка после setup timeout 3 s");

        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot!.State);
        Assert.Contains(
            coordinator.Snapshot.State,
            new[] { MediaSessionState.Reconnecting, MediaSessionState.Connecting });

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Первичная_попытка_не_ограничена_reconnect_setup_timeout()
    {
        var harness = new Harness();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            reconnectAttemptTimeout: TimeSpan.FromSeconds(1));
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);
        Assert.Equal(MediaSessionState.Discovering, start.Value.State);

        // Первичный поиск Child не ограничен таймаутом переподключения: даже 5 s > 1 s не Failed.
        harness.Time.Advance(TimeSpan.FromSeconds(5));
        await Task.Delay(20);

        Assert.Equal(MediaSessionState.Discovering, coordinator.Snapshot!.State);
        Assert.Null(coordinator.Snapshot.Error);
    }

    [Fact]
    public async Task Parent_alarm_не_поднимается_при_восстановлении_playback()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        harness.Playback.StartErrorSequence.Enqueue(
            new Error(AudioErrorCodes.PlaybackUnavailable, "Идёт телефонный звонок."));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);

        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Playback.StartCalls >= 2,
            "playback восстановлен после звонка");
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        // Локальный audio-сбой — не потеря peer-а: loss-тревога Parent не поднимается.
        Assert.False(coordinator.Snapshot!.ParentAlarmActive);
        Assert.Null(coordinator.Snapshot.Error);
    }

    [Fact]
    public async Task Parent_alarm_поднимается_при_peer_unavailable_Failed()
    {
        var harness = new Harness();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Failure(
            new Error(RealtimeTransportErrorCodes.PeerUnavailable, "Endpoint детского устройства недоступен.")));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);

        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        var failed = await WaitForStateAsyncWithTimeAsync(harness.Time, coordinator, MediaSessionState.Failed);

        Assert.Equal(RealtimeTransportErrorCodes.PeerUnavailable, failed.Error!.Code);
        Assert.True(failed.ParentAlarmActive);
    }

    [Theory]
    [InlineData(RealtimeTransportErrorCodes.UnauthorizedPeer)]
    [InlineData(RealtimeTransportErrorCodes.UnsupportedVersion)]
    public async Task Parent_alarm_не_поднимается_при_отказе_доверия(string errorCode)
    {
        var harness = new Harness();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Failure(
            new Error(errorCode, "Peer отклонён до media-сессии.")));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);

        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        var failed = await WaitForStateAsyncWithTimeAsync(harness.Time, coordinator, MediaSessionState.Failed);

        // Отказ доверия/версии — не потеря связи: loss-тревога не должна вводить пользователя в заблуждение.
        Assert.Equal(errorCode, failed.Error!.Code);
        Assert.False(failed.ParentAlarmActive);
    }

    [Theory]
    [InlineData(RealtimeTransportErrorCodes.TlsFailure)]
    [InlineData(RealtimeTransportErrorCodes.NetworkUnavailable)]
    [InlineData(RealtimeTransportErrorCodes.SessionClosed)]
    public async Task Parent_alarm_поднимается_при_loss_кодах_соединения(string errorCode)
    {
        var harness = new Harness();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Failure(
            new Error(errorCode, "Соединение потеряно.")));
        harness.Discovery.AutoPeer = CreatePeer();
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);

        // network_unavailable — network-loss: попытки не расходуют MaxAttempts, но после лимита
        // network-recovery (5) сеанс всё равно уходит в terminal Failed с typed причиной (T053).
        var failed = await WaitForStateAsyncWithTimeAsync(harness.Time, coordinator, MediaSessionState.Failed);

        Assert.Equal(errorCode, failed.Error!.Code);
        Assert.True(failed.ParentAlarmActive);
        Assert.True(coordinator.Snapshot!.ParentAlarmActive);
    }

    [Fact]
    public async Task Parent_долгая_потеря_WiFi_ждёт_сеть_и_восстанавливается()
    {
        // D1/D2 (F11, F12): устаревший тест «Parent_alarm_сохраняется_при_terminal_Failed_после_долгой_потери_WiFi»
        // закреплял отменённое спекой поведение. Установленная Parent-сессия при длительной потере
        // Wi-Fi остаётся в Reconnecting (не terminal Failed), тревога активна, после возврата сети
        // MediaFlowing восстанавливается, а тревога снимается.
        var harness = new Harness();
        var transports = new List<FakeRealtimeTransportSession>();
        harness.Transport.ConnectHandler = _ =>
        {
            var session = new FakeRealtimeTransportSession();
            transports.Add(session);
            return Task.FromResult(Result<IRealtimeTransportSession>.Success(session));
        };
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            policy: Harness.CreatePolicy(maxAttempts: 1));
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");
        transports[0].RaiseHeartbeat();
        transports[0].PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        harness.Connectivity.GoOffline();
        transports[0].Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        // 5 минут без сети (шагами, чтобы loop успевал переоценивать сеть): ожидание сети
        // бесконечно, terminal Failed не наступает.
        for (var second = 0; second < 300; second++)
        {
            harness.Time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(5);
        }

        Assert.Equal(MediaSessionState.Reconnecting, coordinator.Snapshot!.State);

        var alarmDeadline = DateTime.UtcNow + TestTimeout;
        while (coordinator.Snapshot?.ParentAlarmActive != true)
        {
            if (DateTime.UtcNow > alarmDeadline)
            {
                throw new TimeoutException("Тревога Parent не поднялась после длительной потери Wi-Fi.");
            }

            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        Assert.Equal(MediaSessionState.Reconnecting, coordinator.Snapshot!.State);
        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot.State);

        // Сеть вернулась: новый attempt находит peer, MediaFlowing возвращается, тревога снимается.
        harness.Connectivity.GoOnline();
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Discovery.StartCalls >= 2 && harness.Discovery.LastSession is not null,
            "attempt после восстановления Wi-Fi");
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.Sessions.Count >= 2, "playback после reconnect");
        var recovered = transports[^1];
        recovered.RaiseHeartbeat();
        recovered.PushEncodedFrame(new byte[] { 2 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        Assert.False(coordinator.Snapshot!.ParentAlarmActive);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Stop_во_время_долгого_ожидания_сети_завершает_loop()
    {
        // D1 (F12): Stop из Reconnecting при офлайне завершает бесконечное ожидание сети без зависания.
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);

        harness.Connectivity.GoOffline();
        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        harness.Time.Advance(TimeSpan.FromMinutes(1));
        await Task.Delay(20);
        Assert.Equal(MediaSessionState.Reconnecting, coordinator.Snapshot!.State);

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.Equal(MediaSessionState.Stopped, coordinator.Snapshot!.State);
    }

    [Fact]
    public async Task Parent_сто_циклов_обрыва_сети_восстанавливают_MediaFlowing_без_Failed_и_утечки()
    {
        // F38 (high): на устройстве 100-cycle reconnect деградировал после 6 успешных циклов
        // (Child застрял в «Подключение…» >135 с) — подозрение на утечку listener/не сброшенный
        // backoff. Регрессионный стресс-тест: 100 последовательных обрывов media-потока обязаны
        // восстанавливать MediaFlowing, ни разу не уходить в Failed, растить счётчик ReceivedFrames
        // и не накапливать незакрытые fake-сессии (transport/playback обязаны закрываться).
        const int cycles = 100;
        var harness = new Harness();
        var transports = new List<FakeRealtimeTransportSession>();
        var sawFailed = 0;
        harness.Transport.ConnectHandler = _ =>
        {
            var session = new FakeRealtimeTransportSession();
            transports.Add(session);
            return Task.FromResult(Result<IRealtimeTransportSession>.Success(session));
        };
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            policy: Harness.CreatePolicy(maxAttempts: 2));
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State == MediaSessionState.Failed)
            {
                Interlocked.Increment(ref sawFailed);
            }
        };

        // Первый цикл: первичный старт до MediaFlowing.
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");
        transports[0].RaiseHeartbeat();
        transports[0].PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);
        var previousFrames = coordinator.Snapshot!.Telemetry!.ReceivedFrames;
        Assert.True(previousFrames >= 1, "первый цикл должен принять кадр");

        for (var cycle = 1; cycle < cycles; cycle++)
        {
            var discoveryCallsBefore = harness.Discovery.StartCalls;
            var playbackSessionsBefore = harness.Playback.Sessions.Count;

            // Обрыв media-потока: сессия уходит в Reconnecting, но не в Failed.
            transports[^1].Fail(new Error(
                RealtimeTransportErrorCodes.MediaFlowLost,
                "Media-поток потерян (цикл " + cycle + ")."));
            await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

            // Сброс backoff/задержка: ждём перезапуск discovery, затем новый peer.
            await AdvanceUntilAsync(
                harness.Time,
                () => harness.Discovery.StartCalls > discoveryCallsBefore
                    && harness.Discovery.LastSession is not null,
                "повторный discovery (цикл " + cycle + ")");
            harness.Discovery.LastSession!.AddPeer(CreatePeer());
            await WaitForStateAsync(coordinator, MediaSessionState.Connected);

            await WaitUntilAsync(
                () => harness.Playback.Sessions.Count > playbackSessionsBefore,
                "новый playback (цикл " + cycle + ")");

            var recovered = transports[^1];
            recovered.RaiseHeartbeat();
            recovered.PushEncodedFrame(new byte[] { (byte)cycle });
            await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

            Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
            var received = coordinator.Snapshot.Telemetry!.ReceivedFrames;
            Assert.True(
                received > previousFrames,
                "цикл " + cycle + ": ReceivedFrames должен расти (" + previousFrames + " -> " + received + ")");
            previousFrames = received;
        }

        Assert.Equal(0, Volatile.Read(ref sawFailed));

        // Каждый цикл обязан был переподключаться заново: первичный старт + 100 reconnects.
        Assert.True(
            transports.Count >= cycles,
            "ожидали не менее " + cycles + " transport-сессий (100 циклов reconnect), было " + transports.Count);
        Assert.True(
            harness.Discovery.Sessions.Count >= cycles,
            "ожидали перезапуск discovery в каждом цикле, было " + harness.Discovery.Sessions.Count);

        // Ограничиваем время последнего цикла бэкдогом: весь прогон должен укладываться в лимит
        // реального времени (виртуальное время здесь детерминировано; реальный лимит защищает от зависаний).
        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

        // Утечка fake-сессий: все созданные transport-сессии и playback-сессии обязаны быть
        // закрыты/высвобождены (итерации не накапливают живые ресурсы).
        Assert.NotEmpty(transports);
        Assert.All(transports, session =>
        {
            Assert.True(session.CloseCalls >= 1, "transport-сессия не закрыта");
            Assert.True(session.DisposeCalls >= 1, "transport-сессия не высвобождена");
        });
        Assert.True(harness.Playback.Sessions.Count >= cycles, "на каждый цикл — свой playback");
        Assert.All(harness.Playback.Sessions, session => Assert.True(session.DisposeCalls >= 1));
    }

    [Fact]
    public async Task Child_повторяет_accept_после_peer_level_отказа()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        harness.Listener.EnqueueAcceptFailure(new Error(RealtimeTransportErrorCodes.TlsFailure, "Rogue peer."));
        await using var coordinator = harness.Create(DeviceRole.Child);

        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);

        // Пауза перед повтором Accept идёт через TimeProvider: двигаем виртуальное время.
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Listener.AcceptCalls >= 2 && harness.Listener.LastAcceptedTransport is not null,
            "повторный Accept");
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);

        Assert.Equal(2, harness.Listener.AcceptCalls);
        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Child_пять_peer_level_отказов_дают_FailStartup_с_последней_ошибкой()
    {
        var harness = new Harness();
        for (var index = 0; index < 5; index++)
        {
            harness.Listener.EnqueueAcceptFailure(new Error(
                RealtimeTransportErrorCodes.TlsFailure,
                "Rogue peer #" + index));
        }

        await using var coordinator = harness.Create(DeviceRole.Child);
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);

        var failed = await WaitForStateAsyncWithTimeAsync(harness.Time, coordinator, MediaSessionState.Failed);

        Assert.Equal(RealtimeTransportErrorCodes.TlsFailure, failed.Error!.Code);
        Assert.Equal(5, harness.Listener.AcceptCalls);
    }

    [Fact]
    public async Task Child_Stop_во_время_повтора_accept_не_зависает()
    {
        var harness = new Harness();
        for (var index = 0; index < 5; index++)
        {
            harness.Listener.EnqueueAcceptFailure(new Error(
                RealtimeTransportErrorCodes.TlsFailure,
                "Rogue peer #" + index));
        }

        await using var coordinator = harness.Create(DeviceRole.Child);
        await coordinator.StartAsync(CancellationToken.None);
        await AdvanceUntilAsync(harness.Time, () => harness.Listener.AcceptCalls >= 1, "первый Accept");

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Parent_перебирает_rogue_candidate_и_подключается_к_следующему()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        var rogue = CreatePeer("rogue-child", "192.168.1.50");
        var good = CreatePeer("good-child", "192.168.1.51");
        var connectCalls = 0;
        harness.Transport.ConnectHandler = _ =>
        {
            connectCalls++;
            return connectCalls == 1
                ? Task.FromResult(Result<IRealtimeTransportSession>.Failure(
                    new Error(RealtimeTransportErrorCodes.PeerUnavailable, "Rogue candidate.")))
                : Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        };
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(rogue);
        harness.Discovery.LastSession.AddPeer(good);

        await WaitForStateAsync(coordinator, MediaSessionState.Connected);

        Assert.Equal(2, harness.Transport.ConnectCalls);
        Assert.Equal(2, harness.Transport.Endpoints.Count);
        Assert.Equal(rogue.Endpoint.Host, harness.Transport.Endpoints[0].Host);
        Assert.Equal(good.Endpoint.Host, harness.Transport.Endpoints[1].Host);
        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Parent_ограничивает_перебор_candidates_и_падает_с_последней_ошибкой()
    {
        var harness = new Harness();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Failure(
            new Error(RealtimeTransportErrorCodes.PeerUnavailable, "Rogue candidate.")));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        for (var index = 0; index < 7; index++)
        {
            harness.Discovery.LastSession!.AddPeer(CreatePeer("rogue-" + index, "192.168.1." + (50 + index)));
        }

        var failed = await WaitForStateAsync(coordinator, MediaSessionState.Failed);

        Assert.Equal(RealtimeTransportErrorCodes.PeerUnavailable, failed.Error!.Code);
        Assert.Equal(5, harness.Transport.ConnectCalls);
    }

    [Fact]
    public async Task Parent_не_перебирает_candidates_при_non_retryable_ошибке()
    {
        var harness = new Harness();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Failure(
            new Error(RealtimeTransportErrorCodes.UnsupportedVersion, "Downlevel peer.")));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer("rogue-1", "192.168.1.50"));
        harness.Discovery.LastSession.AddPeer(CreatePeer("good", "192.168.1.51"));

        var failed = await WaitForStateAsync(coordinator, MediaSessionState.Failed);

        Assert.Equal(RealtimeTransportErrorCodes.UnsupportedVersion, failed.Error!.Code);
        Assert.Equal(1, harness.Transport.ConnectCalls);
    }

    [Fact]
    public async Task Конкурентный_Stop_не_публикует_Stopping_раньше_Starting()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var states = new ConcurrentQueue<MediaSessionState>();
        using var startingEntered = new ManualResetEventSlim(false);
        using var releaseStarting = new ManualResetEventSlim(false);
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State is MediaSessionState.Starting)
            {
                startingEntered.Set();
                releaseStarting.Wait(TimeSpan.FromSeconds(5));
            }

            states.Enqueue(snapshot.State);
        };

        var startTask = Task.Run(() => coordinator.StartAsync(CancellationToken.None));
        Assert.True(startingEntered.Wait(TimeSpan.FromSeconds(5)));

        // Stop вызывается в окне, где Starting ещё не опубликован (handler заблокирован): обязан
        // дождаться публикации Starting, а не публиковать Stopping раньше (T048).
        var stopTask = coordinator.StopAsync(CancellationToken.None);
        await Task.Delay(50);
        Assert.DoesNotContain(MediaSessionState.Stopping, states);

        releaseStarting.Set();
        var stop = await stopTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

        var start = await startTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(start.IsSuccess);

        Assert.True(states.TryPeek(out var first));
        Assert.Equal(MediaSessionState.Starting, first);
        Assert.Contains(MediaSessionState.Stopping, states);
    }

    [Fact]
    public async Task Stop_публикует_строгий_порядок_Starting_Stopping_Stopped_без_событий_после_terminal()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var states = new ConcurrentQueue<MediaSessionState>();
        coordinator.SnapshotChanged += (_, snapshot) => states.Enqueue(snapshot.State);

        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);
        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

        var ordered = states.ToArray();
        Assert.Equal(MediaSessionState.Starting, ordered[0]);
        var stoppingIndex = Array.IndexOf(ordered, MediaSessionState.Stopping);
        var stoppedIndex = Array.IndexOf(ordered, MediaSessionState.Stopped);
        Assert.True(
            stoppingIndex > 0 && stoppedIndex > stoppingIndex,
            "Ожидался строгий порядок Starting < Stopping < Stopped, факт: " + string.Join(",", ordered));
        Assert.Equal(MediaSessionState.Stopped, ordered[^1]);

        var countAfterTerminal = states.Count;
        harness.Time.Advance(TimeSpan.FromSeconds(5));
        await Task.Delay(20);
        Assert.Equal(countAfterTerminal, states.Count);
    }

    [Fact]
    public async Task Стресс_конкурентного_Stop_после_Starting_сохраняет_порядок_и_не_публикует_после_terminal()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var states = new ConcurrentQueue<MediaSessionState>();

        for (var iteration = 0; iteration < 100; iteration++)
        {
            var startIndex = states.Count;
            using var startingEntered = new ManualResetEventSlim(false);
            using var releaseStarting = new ManualResetEventSlim(false);
            EventHandler<MediaSessionSnapshot> handler = (_, snapshot) =>
            {
                if (snapshot.State is MediaSessionState.Starting)
                {
                    startingEntered.Set();
                    releaseStarting.Wait(TimeSpan.FromSeconds(5));
                }

                states.Enqueue(snapshot.State);
            };
            coordinator.SnapshotChanged += handler;
            try
            {
                var startTask = Task.Run(() => coordinator.StartAsync(CancellationToken.None));
                Assert.True(
                    startingEntered.Wait(TimeSpan.FromSeconds(5)),
                    "iteration " + iteration + ": Starting handler не вызван");
                var stopTask = coordinator.StopAsync(CancellationToken.None);
                releaseStarting.Set();
                await Task.WhenAll(startTask, stopTask).WaitAsync(TimeSpan.FromSeconds(10));

                var slice = states.Skip(startIndex).ToArray();
                Assert.True(
                    slice.Length >= 3,
                    "iteration " + iteration + ": мало событий: " + string.Join(",", slice));
                Assert.Equal(MediaSessionState.Starting, slice[0]);
                var stopping = Array.IndexOf(slice, MediaSessionState.Stopping);
                var stopped = Array.IndexOf(slice, MediaSessionState.Stopped);
                Assert.True(
                    stopping > 0 && stopped > stopping,
                    "iteration " + iteration + " порядок: " + string.Join(",", slice));
                Assert.Equal(MediaSessionState.Stopped, slice[^1]);
            }
            finally
            {
                coordinator.SnapshotChanged -= handler;
            }
        }
    }

    [Fact]
    public async Task Stop_при_блокирующемся_Starting_подписчике_завершается_bounded()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        using var startingEntered = new ManualResetEventSlim(false);
        using var releaseStarting = new ManualResetEventSlim(false);
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State is MediaSessionState.Starting)
            {
                startingEntered.Set();
                releaseStarting.Wait(TimeSpan.FromSeconds(30));
            }
        };

        var startTask = Task.Run(() => coordinator.StartAsync(CancellationToken.None));
        Assert.True(startingEntered.Wait(TimeSpan.FromSeconds(5)));
        var stopTask = coordinator.StopAsync(CancellationToken.None);

        try
        {
            // Подписчик не отпущен: Stop обязан сам принудительно открыть gate по
            // TimeProvider-таймауту и завершиться bounded (MEDIUM-B PR #26).
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (!stopTask.IsCompleted)
            {
                if (DateTime.UtcNow > deadline)
                {
                    throw new TimeoutException("Stop завис при блокирующемся Starting-подписчике.");
                }

                harness.Time.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(5);
            }

            var stop = await stopTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        }
        finally
        {
            releaseStarting.Set();
        }

        var start = await startTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(start.IsSuccess);
    }

    [Fact]
    public async Task Parent_walk_non_OCE_ошибка_enumeration_даёт_adapter_failure_и_освобождает_discovery()
    {
        var harness = new Harness();
        harness.Transport.ConnectHandler = _ => Task.FromResult(Result<IRealtimeTransportSession>.Failure(
            new Error(RealtimeTransportErrorCodes.PeerUnavailable, "Rogue candidate.")));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        var discoverySession = harness.Discovery.LastSession!;
        discoverySession.EnumerationException = new InvalidOperationException("Malformed discovery stream.");
        discoverySession.AddPeer(CreatePeer("rogue-child", "192.168.1.50"));

        var failed = await WaitForStateAsync(coordinator, MediaSessionState.Failed);

        // Non-OCE из MoveNextAsync не должен превращаться в NotSupportedException/маскировать
        // исходную typed-ошибку; cleanup обязан освободить discovery (T051).
        Assert.Equal(MediaSessionErrorCodes.AdapterFailure, failed.Error!.Code);
        Assert.Equal(1, discoverySession.DisposeCalls);
    }

    [Fact]
    public async Task Child_не_стартует_listener_и_advertise_пока_WiFi_offline()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        harness.Connectivity.GoOffline();
        await using var coordinator = harness.Create(DeviceRole.Child);

        var startTask = coordinator.StartAsync(CancellationToken.None);
        for (var index = 0; index < 4; index++)
        {
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        Assert.False(startTask.IsCompleted);
        Assert.Equal(0, harness.Listener.StartCalls);
        Assert.Equal(0, harness.Advertiser.StartCalls);
        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot!.State);

        harness.Connectivity.GoOnline();
        await AdvanceUntilAsync(harness.Time, () => startTask.IsCompleted, "старт после восстановления сети");
        var start = await startTask.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(start.IsSuccess);
        Assert.Equal(MediaSessionState.Advertising, start.Value.State);
        Assert.Equal(1, harness.Listener.StartCalls);
        Assert.Equal(1, harness.Advertiser.StartCalls);
    }

    [Fact]
    public async Task Offline_дольше_лимита_даёт_terminal_network_unavailable()
    {
        var harness = new Harness();
        harness.Connectivity.GoOffline();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var startTask = coordinator.StartAsync(CancellationToken.None);

        // Ожидание сети упирается в NetworkWaitTimeout; гоняем виртуальное время, пока run не
        // зарегистрирует poll-таймер (иначе единичный скачок мог бы пройти до старта ожидания).
        var deadline = DateTime.UtcNow + TestTimeout;
        while (!startTask.IsCompleted)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Не дождались terminal network_unavailable после офлайна.");
            }

            harness.Time.Advance(TimeSpan.FromMinutes(1));
            await Task.Delay(5);
        }

        var start = await startTask.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.False(start.IsSuccess);
        Assert.Equal(RealtimeTransportErrorCodes.NetworkUnavailable, start.Error!.Code);
        Assert.Equal(MediaSessionState.Failed, coordinator.Snapshot!.State);
        Assert.Equal(RealtimeTransportErrorCodes.NetworkUnavailable, coordinator.Snapshot.Error!.Code);
    }

    [Fact]
    public async Task Stop_во_время_ожидания_сети_не_зависает()
    {
        var harness = new Harness();
        harness.Connectivity.GoOffline();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var startTask = coordinator.StartAsync(CancellationToken.None);
        harness.Time.Advance(TimeSpan.FromMilliseconds(500));
        await Task.Delay(5);

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

        var start = await startTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(start.IsSuccess);
    }

    [Fact]
    public async Task Child_network_loss_setup_отказ_не_расходует_MaxAttempts()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        harness.Connectivity.EnqueueSnapshot(Result<NetworkSnapshot>.Success(new NetworkSnapshot(true)));
        harness.Connectivity.EnqueueSnapshot(Result<NetworkSnapshot>.Success(new NetworkSnapshot(false)));
        harness.Connectivity.EnqueueSnapshot(Result<NetworkSnapshot>.Success(new NetworkSnapshot(true)));
        harness.Advertiser.EnqueueStartFailure(new Error(
            DiscoveryErrorCodes.WifiUnavailable,
            "Wi-Fi пропал во время advertise."));
        await using var coordinator = harness.Create(DeviceRole.Child, Harness.CreatePolicy(maxAttempts: 1));

        var startTask = coordinator.StartAsync(CancellationToken.None);
        await AdvanceUntilAsync(harness.Time, () => startTask.IsCompleted, "повтор после network-loss setup отказа");
        var start = await startTask.WaitAsync(TimeSpan.FromSeconds(10));

        // Отказ wifi_unavailable не съел MaxAttempts=1: после ожидания сети следующий attempt успешен.
        Assert.True(start.IsSuccess);
        Assert.Equal(MediaSessionState.Advertising, start.Value.State);
        Assert.Equal(2, harness.Listener.StartCalls);
        Assert.Equal(2, harness.Advertiser.StartCalls);
        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot!.State);
    }

    [Fact]
    public async Task Parent_переживает_кратковременную_потерю_WiFi_и_восстанавливает_MediaFlowing()
    {
        var harness = new Harness();
        var transports = new List<FakeRealtimeTransportSession>();
        harness.Transport.ConnectHandler = _ =>
        {
            var session = new FakeRealtimeTransportSession();
            transports.Add(session);
            return Task.FromResult(Result<IRealtimeTransportSession>.Success(session));
        };
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");
        transports[0].RaiseHeartbeat();
        transports[0].PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);
        Assert.False(coordinator.Snapshot!.ParentAlarmActive);

        // Wi-Fi off: monitor offline, NetworkChanged отменяет media-attempt.
        harness.Connectivity.GoOffline();
        harness.Connectivity.RaiseNetworkChanged();
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        // Пока сети нет, attempt-ы не запускаются: MaxAttempts/backoff не расходуются.
        var discoveryCallsBefore = harness.Discovery.StartCalls;
        for (var index = 0; index < 6; index++)
        {
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        Assert.Equal(MediaSessionState.Reconnecting, coordinator.Snapshot!.State);
        Assert.Equal(discoveryCallsBefore, harness.Discovery.StartCalls);

        // Wi-Fi вернулся (10 s flap << 60 s): следующий attempt находит peer, MediaFlowing возвращается.
        harness.Connectivity.GoOnline();
        harness.Connectivity.RaiseNetworkChanged();
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Discovery.StartCalls > discoveryCallsBefore,
            "attempt после восстановления Wi-Fi");
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.Sessions.Count >= 2, "playback после reconnect");
        var recovered = transports[^1];
        recovered.RaiseHeartbeat();
        recovered.PushEncodedFrame(new byte[] { 2 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);

        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        Assert.False(coordinator.Snapshot.ParentAlarmActive);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Parent_громкий_звук_включает_attention_а_тихий_снимает()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");

        var playback = harness.Playback.LastSession!;
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        await WaitUntilAsync(
            () => playback.GetAttentionChanges().Count > 0,
            "attention включён на громком звуке");
        Assert.True(playback.GetAttentionChanges()[^1]);

        // Тишина должна снять attention только после hold-периода, не сразу.
        harness.Codec.DecodedPayloadFill = [0x00];
        for (var index = 0; index < AudioLevelOptions.DefaultHoldFrames; index++)
        {
            transport.PushEncodedFrame(new byte[] { 2 });
        }

        await WaitUntilAsync(
            () => playback.GetAttentionChanges().Count > 1
                && !playback.GetAttentionChanges()[^1],
            "attention снят после hold-периода");
        Assert.False(playback.GetAttentionChanges()[^1]);
    }

    [Fact]
    public async Task Parent_ИИ_подтверждает_плач_и_дукает_плеер()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var classifier = new FakeCryClassifier();
        var crySettings = new FakeCryDetectionSettings();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: classifier,
            crySettings: crySettings);
        await StartFlowingParentAsync(harness, coordinator, transport);
        var playback = harness.Playback.LastSession!;

        // 0x55 = громкий PCM (DSP attention активен); окно ИИ набирается из 49 кадров 20 мс.
        for (var index = 0; index < 50; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(600));
        await WaitUntilAsync(() => playback.GetAttentionChanges().Count > 0, "attention включён ИИ");

        // Свежий кадр с другим содержимым между таймерами: окно обновилось, ИИ повторно
        // запускается по таймеру.
        harness.Codec.DecodedPayloadFill = [0x54];
        transport.PushEncodedFrame(new byte[] { 1 });
        await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(600));
        Assert.True(playback.GetAttentionChanges()[^1]);
        Assert.True(classifier.CallCount >= 2);
        Assert.All(classifier.SampleLengths, length => Assert.Equal(Pcm48kTo16kResampler.WindowSamples16k, length));
    }

    [Fact]
    public async Task Parent_громкий_PCM_включает_attention_даже_если_ИИ_не_подтвердил_плач()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.05f);
        var crySettings = new FakeCryDetectionSettings();
        harness.Codec.DecodedPayloadFill = [0x55];
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: classifier,
            crySettings: crySettings);
        await StartFlowingParentAsync(harness, coordinator, transport);
        var playback = harness.Playback.LastSession!;

        for (var index = 0; index < 50; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        // Даём ИИ набрать окно и подтвердить, что это не плач; громкий PCM всё равно duck-ит.
        for (var round = 0; round < 3; round++)
        {
            await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(300));
            // Другое громкое содержимое кадра: окно меняется, инференс запускается повторно.
            harness.Codec.DecodedPayloadFill = [round % 2 == 0 ? (byte)0x54 : (byte)0x56];
            transport.PushEncodedFrame(new byte[] { 1 });
            await Task.Delay(10);
        }

        await WaitUntilAsync(
            () => classifier.CallCount >= 2
                && coordinator.Snapshot!.CryAiDiagnostics is
                {
                    State: CryAiDiagnosticsState.Active,
                    CryConfirmed: false,
                }
                && playback.GetAttentionChanges().Count > 0
                && playback.GetAttentionChanges()[^1]
                && coordinator.Snapshot.AttentionActive,
            "громкий PCM включает attention даже если ИИ не подтвердил плач");
        Assert.True(coordinator.Snapshot!.AttentionActive);
        Assert.True(playback.GetAttentionChanges()[^1]);
    }

    [Fact]
    public async Task Parent_при_недоступном_ИИ_работает_DSP_fallback()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var classifier = new FakeCryClassifier { AlwaysFail = true };
        var crySettings = new FakeCryDetectionSettings();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: classifier,
            crySettings: crySettings);
        await StartFlowingParentAsync(harness, coordinator, transport);
        var playback = harness.Playback.LastSession!;

        for (var index = 0; index < 50; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(600));
        await WaitUntilAsync(() => classifier.CallCount >= 1, "ИИ попытался выполнить инференс");
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitUntilAsync(
            () => playback.GetAttentionChanges().Count > 0 && playback.GetAttentionChanges()[^1],
            "DSP fallback включает attention при недоступном ИИ");
        Assert.True(playback.GetAttentionChanges()[^1]);
    }

    [Fact]
    public async Task Parent_во_время_прогрева_ИИ_работает_DSP_fallback()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var classifier = new FakeCryClassifier { AlwaysFail = true };
        var crySettings = new FakeCryDetectionSettings();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: classifier,
            crySettings: crySettings);
        await StartFlowingParentAsync(harness, coordinator, transport);
        var playback = harness.Playback.LastSession!;

        // Окно ИИ (46 800 сэмплов) ещё не набрано: 20 кадров = 19 200 сэмплов.
        await WaitUntilAsync(
            () => (coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0) >= 1,
            "первый кадр обработан");
        for (var index = 0; index < 20; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        await WaitUntilAsync(
            () => playback.GetAttentionChanges().Count > 0 && playback.GetAttentionChanges()[^1],
            "DSP fallback включает attention во время прогрева ИИ");
        await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(400));
        Assert.Equal(0, classifier.CallCount);
    }

    [Fact]
    public async Task Parent_диагностика_ИИ_плача_публикует_состояние_гейта_и_вероятность()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.92f);
        var crySettings = new FakeCryDetectionSettings();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: classifier,
            crySettings: crySettings);
        var delivered = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => delivered.Enqueue(snapshot);
        await StartFlowingParentAsync(harness, coordinator, transport);

        // Первый кадр обработан → окно ИИ ещё не набрано: состояние WarmingUp, вероятности нет.
        await WaitUntilAsync(
            () => coordinator.Snapshot!.CryAiDiagnostics is not null,
            "диагностика ИИ плача опубликована");
        Assert.Equal(CryAiDiagnosticsState.WarmingUp, coordinator.Snapshot!.CryAiDiagnostics!.State);
        Assert.Null(coordinator.Snapshot.CryAiDiagnostics.LastProbability);
        Assert.Contains(
            delivered,
            snapshot => snapshot.CryAiDiagnostics is { State: CryAiDiagnosticsState.WarmingUp });

        // Набираем окно: 49 кадров дают 47 040 сэмплов при 46 800 нужных, плюс таймер анализа.
        for (var index = 0; index < 50; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(600));
        await WaitUntilAsync(() => classifier.CallCount >= 1, "ИИ выполнил первый инференс");
        await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(200));
        // Другое громкое содержимое кадра: окно меняется, инференс запускается повторно.
        harness.Codec.DecodedPayloadFill = [0x54];
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitUntilAsync(
            () => coordinator.Snapshot!.CryAiDiagnostics is { State: CryAiDiagnosticsState.Active } current
                && current.LastProbability is not null,
            "диагностика ИИ плача: активен с вероятностью");
        var active = coordinator.Snapshot!.CryAiDiagnostics!;
        Assert.Equal(CryAiDiagnosticsState.Active, active.State);
        Assert.InRange(active.LastProbability!.Value, 0.9f, 1f);
        Assert.Contains(
            delivered,
            snapshot => snapshot.CryAiDiagnostics is { State: CryAiDiagnosticsState.Active, LastProbability: not null } diag
                && diag.LastProbability!.Value > 0.9f);

        // Два подтверждения подряд (policy confirmations=2) → плач подтверждён.
        await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(600));
        harness.Codec.DecodedPayloadFill = [0x56];
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitUntilAsync(
            () => coordinator.Snapshot!.CryAiDiagnostics is { CryConfirmed: true },
            "диагностика ИИ плача: плач подтверждён");
        Assert.Contains(
            delivered,
            snapshot => snapshot.CryAiDiagnostics is { CryConfirmed: true });
    }

    [Fact]
    public async Task Parent_диагностика_ИИ_плача_показывает_неподтверждение_и_DSP_fallback()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.05f);
        var crySettings = new FakeCryDetectionSettings();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: classifier,
            crySettings: crySettings);
        var delivered = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => delivered.Enqueue(snapshot);
        await StartFlowingParentAsync(harness, coordinator, transport);

        for (var index = 0; index < 50; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(600));
        await WaitUntilAsync(() => classifier.CallCount >= 1, "ИИ выполнил первый инференс");
        await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(200));
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitUntilAsync(
            () => coordinator.Snapshot!.CryAiDiagnostics is { State: CryAiDiagnosticsState.Active } d
                && d.LastProbability is not null,
            "ИИ плача активен с вероятностью");
        var active = coordinator.Snapshot!.CryAiDiagnostics!;
        Assert.InRange(active.LastProbability!.Value, 0f, 0.1f);
        Assert.False(active.CryConfirmed);
        Assert.Contains(
            delivered,
            snapshot => snapshot.CryAiDiagnostics is { State: CryAiDiagnosticsState.Active, CryConfirmed: false, LastProbability: not null } diag
                && diag.LastProbability!.Value <= 0.1f);

        // Сломанный классификатор → состояние Unavailable (DSP-fallback), без подтверждения.
        var failing = new Harness();
        var failingTransport = new FakeRealtimeTransportSession();
        failing.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(failingTransport));
        var failingClassifier = new FakeCryClassifier { AlwaysFail = true };
        await using var failingCoordinator = failing.Create(
            DeviceRole.Parent,
            cryClassifier: failingClassifier,
            crySettings: new FakeCryDetectionSettings());
        var failingDelivered = new ConcurrentQueue<MediaSessionSnapshot>();
        failingCoordinator.SnapshotChanged += (_, snapshot) => failingDelivered.Enqueue(snapshot);
        await StartFlowingParentAsync(failing, failingCoordinator, failingTransport);
        for (var index = 0; index < 50; index++)
        {
            failingTransport.PushEncodedFrame(new byte[] { 1 });
        }

        await AdvanceTimeAsync(failing.Time, TimeSpan.FromMilliseconds(600));
        await WaitUntilAsync(() => failingClassifier.CallCount >= 1, "ИИ попытался выполнить инференс");
        await AdvanceTimeAsync(failing.Time, TimeSpan.FromMilliseconds(200));
        failingTransport.PushEncodedFrame(new byte[] { 1 });
        await WaitUntilAsync(
            () => failingCoordinator.Snapshot!.CryAiDiagnostics is { State: CryAiDiagnosticsState.Unavailable },
            "диагностика ИИ плача показывает DSP-fallback");
        var unavailable = failingCoordinator.Snapshot!.CryAiDiagnostics!;
        Assert.False(unavailable.CryConfirmed);
        Assert.Null(unavailable.LastProbability);
        Assert.Contains(
            failingDelivered,
            snapshot => snapshot.CryAiDiagnostics is { State: CryAiDiagnosticsState.Unavailable, CryConfirmed: false, LastProbability: null });

        // Выключенный тумблер ИИ → Off (attention решает только DSP-порог).
        var offHarness = new Harness();
        var offTransport = new FakeRealtimeTransportSession();
        offHarness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(offTransport));
        var offSettings = new FakeCryDetectionSettings { CryAiEnabled = false };
        await using var offCoordinator = offHarness.Create(
            DeviceRole.Parent,
            cryClassifier: new FakeCryClassifier(),
            crySettings: offSettings);
        var offDelivered = new ConcurrentQueue<MediaSessionSnapshot>();
        offCoordinator.SnapshotChanged += (_, snapshot) => offDelivered.Enqueue(snapshot);
        await StartFlowingParentAsync(offHarness, offCoordinator, offTransport);
        await WaitUntilAsync(
            () => offCoordinator.Snapshot!.CryAiDiagnostics is { State: CryAiDiagnosticsState.Off },
            "диагностика ИИ плача показывает выключенный тумблер");
        Assert.False(offCoordinator.Snapshot!.CryAiDiagnostics!.CryConfirmed);
        Assert.Contains(
            offDelivered,
            snapshot => snapshot.CryAiDiagnostics is { State: CryAiDiagnosticsState.Off });
    }

    [Fact]
    public async Task Parent_диагностика_ИИ_плача_не_публикуется_для_Child()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        await StartFlowingChildAsync(harness, coordinator);

        Assert.Null(coordinator.Snapshot!.CryAiDiagnostics);
    }

    [Fact]
    public async Task Parent_пресет_чувствительности_применяется_на_лету()
    {
        var harness = new Harness();
        var settings = new FakeAudioDetectionSettings
        {
            Current = AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.Normal, autoCalibrate: false),
        };
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent, detectionSettings: settings);

        // 0x03 → сэмпл 771 (−32.6 dBFS): выше порога VeryHigh −36, но ниже Normal −30.
        harness.Codec.DecodedPayloadFill = [0x03];
        await StartFlowingParentAsync(harness, coordinator, transport);
        var playback = harness.Playback.LastSession!;
        var receivedBefore = coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0;
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        await WaitUntilAsync(
            () => (coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0)
                >= receivedBefore + AudioLevelOptions.DefaultAttackFrames,
            "кадры обработаны при пресете Normal");
        Assert.Empty(playback.GetAttentionChanges());

        settings.Current = AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.VeryHigh, autoCalibrate: false);
        for (var index = 0; index < AudioLevelOptions.DefaultAttackFrames + 1; index++)
        {
            transport.PushEncodedFrame(new byte[] { 2 });
        }

        await WaitUntilAsync(
            () => playback.GetAttentionChanges().Count > 0,
            "attention включён после смены пресета на VeryHigh");
        Assert.True(playback.GetAttentionChanges()[^1]);
    }

    [Fact]
    public async Task Parent_после_connect_отправляет_Settings_по_умолчанию()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);

        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(
            () => transport.GetSentSettings().Count > 0,
            "Parent отправил Settings после установки сессии");

        var sent = Assert.Single(transport.GetSentSettings());
        Assert.Equal(AudioDetectionSettingsSnapshot.Default, sent);
        Assert.Equal(AudioSensitivityPreset.Normal, sent.Sensitivity);
        Assert.True(sent.AutoCalibrate);
        Assert.True(sent.CryAiEnabled);
    }

    [Fact]
    public async Task Parent_отправляет_Settings_из_текущих_настроек_хранилища()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var detectionSettings = new FakeAudioDetectionSettings
        {
            Current = AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.High, autoCalibrate: true),
        };
        var crySettings = new FakeCryDetectionSettings { CryAiEnabled = false };
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            detectionSettings: detectionSettings,
            crySettings: crySettings);

        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(
            () => transport.GetSentSettings().Count > 0,
            "Parent отправил Settings из хранилища настроек");

        Assert.Equal(
            new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.High, true, false),
            Assert.Single(transport.GetSentSettings()));
    }

    [Fact]
    public async Task Parent_повторно_отправляет_Settings_при_изменении_любого_из_трёх_полей()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var detectionSettings = new FakeAudioDetectionSettings
        {
            Current = AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.Normal, autoCalibrate: false),
        };
        var crySettings = new FakeCryDetectionSettings { CryAiEnabled = true };
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            detectionSettings: detectionSettings,
            crySettings: crySettings);
        await StartFlowingParentAsync(harness, coordinator, transport);
        await WaitUntilAsync(() => transport.GetSentSettings().Count >= 1, "исходный Settings отправлен");
        transport.RaiseSettingsAckReceived(transport.GetSentSettings()[^1]);

        // Прокрутка фейкового времени должна поддерживать heartbeat и медиа-поток, иначе
        // watchdog переведёт сессию в Reconnecting до срабатывания таймера Settings.
        async Task AdvanceKeepingAliveAsync(Func<bool> condition, string description)
        {
            var deadline = DateTime.UtcNow + TestTimeout;
            while (!condition())
            {
                if (DateTime.UtcNow > deadline)
                {
                    throw new TimeoutException("Не дождались: " + description);
                }

                transport.RaiseHeartbeat();
                transport.PushEncodedFrame(new byte[] { 2 });
                harness.Time.Advance(TimeSpan.FromMilliseconds(50));
                await Task.Delay(5);
            }
        }

        detectionSettings.Current = AudioSensitivityPresets.CreateOptions(
            AudioSensitivityPreset.Low,
            autoCalibrate: false);
        await AdvanceKeepingAliveAsync(
            () => transport.GetSentSettings().Count >= 2,
            "Settings после смены пресета");
        transport.RaiseSettingsAckReceived(transport.GetSentSettings()[^1]);

        detectionSettings.Current = AudioSensitivityPresets.CreateOptions(
            AudioSensitivityPreset.Low,
            autoCalibrate: true);
        await AdvanceKeepingAliveAsync(
            () => transport.GetSentSettings().Count >= 3,
            "Settings после смены AutoCalibrate");
        transport.RaiseSettingsAckReceived(transport.GetSentSettings()[^1]);

        crySettings.CryAiEnabled = false;
        await AdvanceKeepingAliveAsync(
            () => transport.GetSentSettings().Count >= 4,
            "Settings после смены CryAiEnabled");

        Assert.Equal(
            new[]
            {
                new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Normal, false, true),
                new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Low, false, true),
                new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Low, true, true),
                new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Low, true, false),
            },
            transport.GetSentSettings());
    }

    [Fact]
    public async Task Parent_не_повторяет_Settings_если_настройки_не_менялись()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var detectionSettings = new FakeAudioDetectionSettings
        {
            Current = AudioSensitivityPresets.CreateOptions(AudioSensitivityPreset.Normal, autoCalibrate: false),
        };
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            detectionSettings: detectionSettings,
            crySettings: new FakeCryDetectionSettings());
        await StartFlowingParentAsync(harness, coordinator, transport);
        await WaitUntilAsync(() => transport.GetSentSettings().Count >= 1, "исходный Settings отправлен");
        var sentOnConnect = transport.GetSentSettings().Count;
        var receivedBefore = coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0;

        for (var index = 0; index < 5; index++)
        {
            transport.PushEncodedFrame(new byte[] { 2 });
        }

        await WaitUntilAsync(
            () => (coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0) >= receivedBefore + 5,
            "кадры обработаны без изменения настроек");
        Assert.Equal(sentOnConnect, transport.GetSentSettings().Count);
        Assert.Single(transport.GetSentSettings());
    }

    [Fact]
    public async Task Parent_повторяет_Settings_пока_нет_SettingsAck_и_перестаёт_после_подтверждения()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);
        await WaitUntilAsync(() => transport.GetSentSettings().Count >= 1, "исходный Settings отправлен");
        var sentOnConnect = transport.GetSentSettings().Count;

        harness.Time.Advance(TimeSpan.FromSeconds(2));
        var receivedBefore = coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0;
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => (coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0) >= receivedBefore + 1,
            "кадр обработан после интервала повтора");
        await WaitUntilAsync(
            () => transport.GetSentSettings().Count > sentOnConnect,
            "Settings повторно отправлен без подтверждения");

        var sentSnapshot = transport.GetSentSettings()[^1];
        transport.RaiseSettingsAckReceived(sentSnapshot);
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => Equals(coordinator.Snapshot!.PeerConfirmedSettings, sentSnapshot),
            "подтверждение Settings применено");
        var countAfterAck = transport.GetSentSettings().Count;

        harness.Time.Advance(TimeSpan.FromSeconds(2));
        var receivedBeforeSecond = coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0;
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => (coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0) >= receivedBeforeSecond + 1,
            "кадр обработан после подтверждения");
        Assert.Equal(countAfterAck, transport.GetSentSettings().Count);
    }

    [Fact]
    public async Task Parent_SettingsAckReceived_обновляет_PeerConfirmedSettings_и_Stop_сбрасывает_его()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await StartFlowingParentAsync(harness, coordinator, transport);
        await WaitUntilAsync(() => transport.GetSentSettings().Count >= 1, "Settings отправлен");

        var confirmed = new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.High, false, true);
        transport.RaiseSettingsAckReceived(confirmed);
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => Equals(coordinator.Snapshot!.PeerConfirmedSettings, confirmed),
            "SettingsAckReceived обновил PeerConfirmedSettings");
        await WaitUntilAsync(
            () => events.Any(snapshot => Equals(snapshot.PeerConfirmedSettings, confirmed)),
            "событие SnapshotChanged содержит PeerConfirmedSettings");

        var stop = await coordinator.StopAsync(CancellationToken.None);

        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.Null(stop.Value.PeerConfirmedSettings);
        Assert.Null(events.Last(snapshot => snapshot.State == MediaSessionState.Stopping).PeerConfirmedSettings);
        Assert.Null(events.Last(snapshot => snapshot.State == MediaSessionState.Stopped).PeerConfirmedSettings);
        Assert.Null(coordinator.Snapshot!.PeerConfirmedSettings);
    }

    [Fact]
    public async Task Parent_состояние_Child_сбрасывается_при_Reconnecting()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await StartFlowingParentAsync(harness, coordinator, transport);
        await WaitUntilAsync(() => transport.GetSentSettings().Count >= 1, "Settings отправлен");

        transport.RaiseSettingsAckReceived(new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.VeryHigh, true, true));
        transport.RaiseCryStateReceived(new CrySignal(true, true));
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => coordinator.Snapshot is
            {
                PeerConfirmedSettings: not null,
                ChildCryActive: true,
                ChildCryConfirmed: true,
            },
            "состояние Child опубликовано перед Reconnecting");

        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        var reconnecting = await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);
        var reconnectingEvent = events.Last(snapshot => snapshot.State == MediaSessionState.Reconnecting);

        Assert.Null(reconnecting.PeerConfirmedSettings);
        Assert.False(reconnecting.ChildCryActive);
        Assert.False(reconnecting.ChildCryConfirmed);
        Assert.False(reconnecting.AttentionActive);
        Assert.Null(reconnectingEvent.PeerConfirmedSettings);
        Assert.False(reconnectingEvent.ChildCryActive);
        Assert.False(reconnectingEvent.ChildCryConfirmed);
        Assert.Null(coordinator.Snapshot!.PeerConfirmedSettings);
        Assert.False(coordinator.Snapshot.ChildCryActive);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Child_сам_не_отправляет_Settings()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        await using var coordinator = harness.Create(DeviceRole.Child);

        await StartFlowingChildAsync(harness, coordinator);

        Assert.Empty(transport.GetSentSettings());
    }

    [Fact]
    public async Task Child_применяет_полученные_Settings_к_PCM_до_кодирования_и_отправляет_SettingsAck()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = false });
        var (childTransport, capture) = await StartFlowingChildAsync(harness, coordinator);
        Assert.Same(transport, childTransport);

        var normal = new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Normal, false, false);
        transport.RaiseSettingsReceived(normal);
        for (var index = 0; index < 3; index++)
        {
            capture.PushPcm(CreatePcmFrame(1000));
        }

        await WaitUntilAsync(() => transport.GetSentSettingsAcks().Count >= 1, "Child отправил SettingsAck");
        await WaitUntilAsync(
            () => harness.Codec.GetEncodedPcm().Any(pcm => FrameHasAmplitude(pcm, 1000)),
            "PCM без усиления дошёл до кодирования");

        var veryHigh = new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.VeryHigh, false, false);
        transport.RaiseSettingsReceived(veryHigh);
        for (var index = 0; index < 3; index++)
        {
            capture.PushPcm(CreatePcmFrame(1000));
        }

        await WaitUntilAsync(() => transport.GetSentSettingsAcks().Count >= 2, "Child отправил второй SettingsAck");
        await WaitUntilAsync(
            () => harness.Codec.GetEncodedPcm().Any(pcm => FrameHasAmplitude(pcm, 2000)),
            "PCM усилен VeryHigh до кодирования");

        Assert.Equal(new[] { normal, veryHigh }, transport.GetSentSettingsAcks());
    }

    [Fact]
    public async Task Child_при_подтверждении_плача_отправляет_CryState_active_confirmed()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.9f);
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);

        transport.RaiseSettingsReceived(new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Normal, false, true));
        for (var index = 0; index < 50; index++)
        {
            // Непериодичное по кадрам изменение знака (по аннотации кадра) меняет содержимое окна.
            capture.PushPcm(CreatePcmFrame(index % 3 == 0 ? (short)-2000 : (short)2000));
        }

        await WaitUntilAsync(
            () => transport.GetSentSettingsAcks().Count >= 1,
            "Child подтвердил получение Settings");
        for (var round = 0;
             round < 10 && !transport.GetSentCryStates().Any(signal => signal.Active && signal.Confirmed);
             round++)
        {
            await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(300));
            for (var index = 0; index < 20; index++)
            {
                capture.PushPcm(CreatePcmFrame(index % 3 == 0 ? (short)-2000 : (short)2000));
            }

            await Task.Delay(15);
        }

        await WaitUntilAsync(
            () => transport.GetSentCryStates().Any(signal => signal.Active && signal.Confirmed),
            "Child отправил CryState с active=true и confirmed=true");
        Assert.Contains(transport.GetSentCryStates(), signal => signal.Active && signal.Confirmed);
        Assert.True(classifier.CallCount >= 2, $"Ожидалось не менее двух инференсов, факт: {classifier.CallCount}.");
    }

    [Fact]
    public async Task Child_при_Settings_с_CryAiEnabled_false_не_подтверждает_плач()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.95f);
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);
        var sentBefore = coordinator.Snapshot!.Telemetry?.SentFrames ?? 0;

        transport.RaiseSettingsReceived(new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Normal, false, false));
        for (var index = 0; index < 60; index++)
        {
            capture.PushPcm(CreatePcmFrame(2000));
        }

        await WaitUntilAsync(
            () => transport.GetSentSettingsAcks().Count >= 1,
            "Child подтвердил получение Settings");
        for (var round = 0; round < 5; round++)
        {
            await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(300));
            for (var index = 0; index < 10; index++)
            {
                capture.PushPcm(CreatePcmFrame(2000));
            }

            await Task.Delay(10);
        }

        await WaitUntilAsync(
            () => (coordinator.Snapshot!.Telemetry?.SentFrames ?? 0) >= sentBefore + 60,
            "кадры Child отправлены");
        await Task.Delay(50);
        Assert.Equal(0, classifier.CallCount);
        Assert.DoesNotContain(transport.GetSentCryStates(), signal => signal.Active || signal.Confirmed);
    }

    [Fact]
    public async Task Parent_при_CryStateReceived_отправляет_CryStateAck_и_сохраняет_состояние_плача_Child()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await StartFlowingParentAsync(harness, coordinator, transport);

        transport.RaiseCryStateReceived(new CrySignal(true, true));
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => transport.GetSentCryStateAcks().Any(signal => signal.Active && signal.Confirmed),
            "Parent отправил CryStateAck на active=true confirmed=true");
        await WaitUntilAsync(
            () => coordinator.Snapshot is { ChildCryActive: true, ChildCryConfirmed: true },
            "Parent сохранил ChildCryActive/ChildCryConfirmed");
        Assert.Contains(events, snapshot => snapshot.ChildCryActive && snapshot.ChildCryConfirmed);

        transport.RaiseCryStateReceived(new CrySignal(false, false));
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => transport.GetSentCryStateAcks().Any(signal => !signal.Active && !signal.Confirmed),
            "Parent отправил CryStateAck на active=false confirmed=false");
        await WaitUntilAsync(
            () => coordinator.Snapshot is { ChildCryActive: false, ChildCryConfirmed: false },
            "Parent сбросил ChildCryActive/ChildCryConfirmed");
        var latestAck = transport.GetSentCryStateAcks()[^1];
        Assert.False(latestAck.Active);
        Assert.False(latestAck.Confirmed);
    }

    [Fact]
    public async Task Parent_громкий_PCM_включает_attention_при_подтверждённом_плаче_Child_и_без_классификатора()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        harness.Codec.DecodedPayloadFill = [0x7F];
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        await StartFlowingParentAsync(harness, coordinator, transport);

        transport.RaiseCryStateReceived(new CrySignal(true, true));
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => coordinator.Snapshot is { ChildCryActive: true, ChildCryConfirmed: true },
            "Child подтвердил плач");
        var playback = harness.Playback.LastSession!;

        await PushAndAwaitParentFramesAsync(
            harness,
            coordinator,
            transport,
            AudioLevelOptions.DefaultAttackFrames + 1);
        await WaitUntilAsync(
            () => coordinator.Snapshot!.AttentionActive
                && playback.GetAttentionChanges().Count > 0
                && playback.GetAttentionChanges()[^1],
            "громкий PCM включает attention при подтверждённом плаче Child и без классификатора");

        Assert.True(coordinator.Snapshot!.AttentionActive);
        Assert.True(playback.GetAttentionChanges()[^1]);
    }

    [Fact]
    public async Task Parent_громкий_PCM_при_неподтверждённом_CryState_Child_включает_attention()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        harness.Codec.DecodedPayloadFill = [0x7F];
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        await StartFlowingParentAsync(harness, coordinator, transport);

        transport.RaiseCryStateReceived(new CrySignal(true, false));
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => coordinator.Snapshot is { ChildCryActive: true, ChildCryConfirmed: false },
            "Child активен, но плач не подтверждён");
        var playback = harness.Playback.LastSession!;

        await PushAndAwaitParentFramesAsync(
            harness,
            coordinator,
            transport,
            AudioLevelOptions.DefaultAttackFrames + 2);
        await WaitUntilAsync(
            () => coordinator.Snapshot!.AttentionActive
                && playback.GetAttentionChanges().Contains(true),
            "громкий PCM включает attention при неподтверждённом CryState Child");

        Assert.True(coordinator.Snapshot!.AttentionActive);
        Assert.Contains(true, playback.GetAttentionChanges());
        Assert.True(coordinator.Snapshot.ChildCryActive);
        Assert.False(coordinator.Snapshot.ChildCryConfirmed);
    }

    [Fact]
    public async Task Parent_при_недоступном_классификаторе_громкий_PCM_включает_attention()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        harness.Codec.DecodedPayloadFill = [0x7F];
        var classifier = new FakeCryClassifier { AlwaysFail = true };
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        await StartFlowingParentAsync(harness, coordinator, transport);

        transport.RaiseCryStateReceived(new CrySignal(true, true));
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => coordinator.Snapshot is { ChildCryActive: true, ChildCryConfirmed: true },
            "Child подтвердил плач");
        var receivedBefore = coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0;
        for (var index = 0; index < 50; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        await WaitUntilAsync(
            () => (coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0) >= receivedBefore + 50,
            "окно ИИ набрано 50 кадрами");
        await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(600));
        await WaitUntilAsync(() => classifier.CallCount >= 1, "классификатор Parent попытался выполнить инференс");

        await PushAndAwaitParentFramesAsync(
            harness,
            coordinator,
            transport,
            AudioLevelOptions.DefaultAttackFrames + 1);
        await WaitUntilAsync(
            () => coordinator.Snapshot!.CryAiDiagnostics is { State: CryAiDiagnosticsState.Unavailable },
            "классификатор Parent недоступен");
        await WaitUntilAsync(
            () => coordinator.Snapshot!.AttentionActive,
            "громкий PCM включает attention при недоступном классификаторе Parent");

        Assert.Equal(CryAiDiagnosticsState.Unavailable, coordinator.Snapshot!.CryAiDiagnostics!.State);
        Assert.True(coordinator.Snapshot.AttentionActive);
    }

    [Fact]
    public async Task Parent_при_выключенном_CryAiEnabled_громкий_PCM_включает_attention()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        harness.Codec.DecodedPayloadFill = [0x7F];
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = false });
        await StartFlowingParentAsync(harness, coordinator, transport);

        transport.RaiseCryStateReceived(new CrySignal(true, false));
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => coordinator.Snapshot is { ChildCryActive: true, ChildCryConfirmed: false },
            "состояние Child сохранено");
        var playback = harness.Playback.LastSession!;

        await PushAndAwaitParentFramesAsync(
            harness,
            coordinator,
            transport,
            AudioLevelOptions.DefaultAttackFrames + 1);
        await WaitUntilAsync(
            () => coordinator.Snapshot!.AttentionActive
                && playback.GetAttentionChanges().Count > 0
                && playback.GetAttentionChanges()[^1],
            "громкий PCM включает attention при выключенном ИИ");

        Assert.Equal(CryAiDiagnosticsState.Off, coordinator.Snapshot!.CryAiDiagnostics!.State);
        Assert.True(coordinator.Snapshot.AttentionActive);
    }

    [Fact]
    public async Task Parent_тихий_PCM_при_подтверждённом_плаче_ИИ_и_Child_не_включает_attention()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.95f);
        harness.Codec.DecodedPayloadFill = [0x00];
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        await StartFlowingParentAsync(harness, coordinator, transport);

        transport.RaiseCryStateReceived(new CrySignal(true, true));
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitUntilAsync(
            () => coordinator.Snapshot is { ChildCryActive: true, ChildCryConfirmed: true },
            "Child подтвердил плач");

        // Наполняем окно ИИ и даём классификатору подтвердить плач при тихом PCM.
        for (var index = 0; index < 50; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        for (var round = 0; round < 3; round++)
        {
            await AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(300));
            // Другое тихое содержимое кадра: окно меняется, инференс запускается повторно.
            harness.Codec.DecodedPayloadFill = [round % 2 == 0 ? (byte)0x01 : (byte)0x00];
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        await WaitUntilAsync(
            () => classifier.CallCount >= 2
                && coordinator.Snapshot!.CryAiDiagnostics is
                {
                    State: CryAiDiagnosticsState.Active,
                    CryConfirmed: true,
                },
            "плач подтверждён ИИ");

        // 20 тихих кадров при подтверждённом плаче ИИ и Child не включают attention.
        var playback = harness.Playback.LastSession!;
        var writesBefore = playback.WriteCalls;
        for (var index = 0; index < 20; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        await WaitUntilAsync(
            () => playback.WriteCalls >= writesBefore + 20,
            "тихие кадры обработаны");
        Assert.False(coordinator.Snapshot!.AttentionActive);
        Assert.DoesNotContain(true, playback.GetAttentionChanges());
    }

    [Fact]
    public async Task Parent_playback_восстанавливается_при_непрерывном_потоке_кадров()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        harness.Playback.StartErrorSequence.Enqueue(
            new Error(AudioErrorCodes.PlaybackUnavailable, "Идёт телефонный звонок."));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.StartCalls == 1, "первый старт playback");

        // Кадры приходят каждые 20 мс непрерывно: срок retry всё равно должен наступить.
        for (var index = 0; index < 40; index++)
        {
            transport.RaiseHeartbeat();
            transport.PushEncodedFrame(new byte[] { 1 });
            harness.Time.Advance(TimeSpan.FromMilliseconds(20));
            await Task.Delay(5);
        }

        await WaitUntilAsync(
            () => harness.Playback.StartCalls >= 2,
            "playback пересоздан при потоке кадров");
        transport.PushEncodedFrame(new byte[] { 2 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);
        Assert.NotEmpty(harness.Playback.LastSession!.GetWrittenPcm());
        Assert.Equal(1, harness.Discovery.StartCalls);
    }

    [Fact]
    public async Task Parent_терминальная_ошибка_ретрая_playback_не_маскируется_SessionLost()
    {
        var harness = new Harness();
        var observedCleanupFailures = new ConcurrentQueue<Exception>();
        var transport = new DisposeThrowingRealtimeTransportSession(
            new InvalidOperationException("Receive enumerator dispose failed."));
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        harness.Playback.StartErrorSequence.Enqueue(
            new Error(AudioErrorCodes.PlaybackUnavailable, "Идёт звонок."));
        harness.Playback.StartErrorSequence.Enqueue(
            new Error(AudioErrorCodes.BufferUnavailable, "Буфер вывода недоступен."));
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cleanupFailureObserver: observedCleanupFailures.Enqueue);
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.StartCalls == 1, "первый старт playback");

        // F04: исключение DisposeAsync перечисления не должно подменять терминальную ошибку
        // ретрая playback на SessionLost/SetupFailure от отменённого mediaCts.
        var failed = await WaitForStateAsyncWithTimeAsync(harness.Time, coordinator, MediaSessionState.Failed);

        Assert.Equal(AudioErrorCodes.BufferUnavailable, failed.Error!.Code);
        Assert.Equal(MediaSessionState.Failed, coordinator.Snapshot!.State);
        Assert.Contains(observedCleanupFailures, exception => exception is InvalidOperationException);
    }

    [Fact]
    public async Task Child_не_recoverable_ошибка_ретрая_capture_даёт_terminal_Failed()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);

        harness.Capture.StartErrorSequence.Enqueue(
            new Error(AudioErrorCodes.CapturePermissionDenied, "Нет разрешения на микрофон."));
        capture.ReadException = new IOException("Микрофон занят звонком.");
        capture.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);

        await WaitForStateAsync(coordinator, MediaSessionState.Degraded);
        var failed = await WaitForStateAsyncWithTimeAsync(harness.Time, coordinator, MediaSessionState.Failed);

        Assert.Equal(AudioErrorCodes.CapturePermissionDenied, failed.Error!.Code);
        Assert.Equal(MediaSessionState.Failed, coordinator.Snapshot!.State);
    }

    [Fact]
    public async Task Child_не_recoverable_ошибка_ReadAsync_даёт_terminal_Failed()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        await using var coordinator = harness.Create(DeviceRole.Child);
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);

        capture.ReadException = new ArgumentException("Нарушен контракт захвата.");
        capture.PushPcm(new byte[AudioFormat.Default.Frame20MsBytes]);

        var failed = await WaitForStateAsync(coordinator, MediaSessionState.Failed);

        Assert.Equal(AudioErrorCodes.InvalidState, failed.Error!.Code);
        Assert.Equal(MediaSessionState.Failed, coordinator.Snapshot!.State);
    }

    [Fact]
    public async Task Parent_не_recoverable_ошибка_WriteAsync_даёт_terminal_Failed()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);

        harness.Playback.LastSession!.WriteException = new ObjectDisposedException("AudioTrack");
        transport.PushEncodedFrame(new byte[] { 1 });

        var failed = await WaitForStateAsync(coordinator, MediaSessionState.Failed);

        Assert.Equal(AudioErrorCodes.InvalidState, failed.Error!.Code);
        Assert.Equal(MediaSessionState.Failed, coordinator.Snapshot!.State);
    }

    [Fact]
    public async Task Parent_уровень_публикуется_чаще_чем_раз_в_секунду()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);

        harness.Codec.DecodedPayloadFill = [0x7F];
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);

        // 600 мс виртуального времени < 1 с live-refresh: события уровня должны прийти от throttled-публикации.
        for (var index = 0; index < 4; index++)
        {
            transport.RaiseHeartbeat();
            transport.PushEncodedFrame(new byte[] { 1 });
            harness.Time.Advance(TimeSpan.FromMilliseconds(150));
            await Task.Delay(10);
        }

        await WaitUntilAsync(
            () => events.Count(snapshot => snapshot.AudioLevelPercent > 0) >= 2,
            "throttled-снимки уровня до 1 секунды");
    }
    [Fact]
    public async Task Coordinator_сообщает_наблюдателю_об_ошибке_очистки_и_останавливается()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        var observed = new ConcurrentQueue<Exception>();
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cleanupFailureObserver: observed.Enqueue);
        var (_, capture) = await StartFlowingChildAsync(harness, coordinator);
        capture.StopException = new InvalidOperationException("Stop failed.");

        var stop = await coordinator.StopAsync(CancellationToken.None);

        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.Contains(observed, exception => exception is InvalidOperationException);
    }

    [Fact]
    public async Task Parent_битый_Opus_кадр_пропускается_без_SessionLost_и_следующий_играет()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);
        var playback = harness.Playback.LastSession!;
        var writtenBefore = playback.GetWrittenPcm().Count;

        // Первый кадр повреждён: кодек бросает ArgumentException, координатор обязан его пропустить.
        harness.Codec.DecodeFailures.Enqueue(new ArgumentException("Opus-кадр повреждён."));
        transport.PushEncodedFrame(new byte[] { 0xFF, 0xFF, 0xFF });
        harness.Codec.DecodeFailures.Enqueue(new ArgumentException("Opus-кадр повреждён."));
        transport.PushEncodedFrame(new byte[] { 0xFF, 0xFF, 0xFF });
        await WaitUntilAsync(
            () => harness.Codec.GetDecodedFrameLengths().Count >= 3,
            "оба битых кадра отправлены в decode");

        transport.PushEncodedFrame(new byte[] { 1, 2, 3 });
        await WaitUntilAsync(
            () => playback.GetWrittenPcm().Count > writtenBefore,
            "следующий валидный кадр записан в playback");

        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        Assert.Equal(0, transport.CloseCalls);
        var written = playback.GetWrittenPcm();
        Assert.NotEmpty(written);
        Assert.All(written, pcm => Assert.Equal(AudioFormat.Default.Frame20MsBytes, pcm.Length));
    }

    [Fact]
    public async Task Parent_потеря_RTP_кадра_вызывает_FEC_декод()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);
        var callsBefore = harness.Codec.GetDecodeFecFlags().Count;

        transport.PushEncodedFrame(new byte[] { 1, 2, 3 }, lostFramesBefore: 1);
        await WaitUntilAsync(
            () => harness.Codec.GetDecodeFecFlags().Count >= callsBefore + 2,
            "FEC-декод и обычный декод текущего кадра");

        var flags = harness.Codec.GetDecodeFecFlags().Skip(callsBefore).Take(2).ToArray();
        Assert.Equal(new[] { true, false }, flags);
        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
    }

    [Fact]
    public async Task Parent_после_восстановления_сети_попытка_остаётся_reconnect_с_setup_timeout()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            policy: Harness.CreatePolicy(maxAttempts: 1),
            reconnectAttemptTimeout: TimeSpan.FromSeconds(1));
        await StartFlowingParentAsync(harness, coordinator, transport);

        harness.Connectivity.GoOffline();
        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        var discoveryCallsBefore = harness.Discovery.StartCalls;
        for (var index = 0; index < 4; index++)
        {
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(5);
        }

        Assert.Equal(discoveryCallsBefore, harness.Discovery.StartCalls);

        harness.Connectivity.GoOnline();
        await AdvanceUntilAsync(
            harness.Time,
            () => harness.Discovery.StartCalls > discoveryCallsBefore,
            "reconnect-попытка после восстановления сети");
        var callsAfterRestore = harness.Discovery.StartCalls;

        // Peer не добавлен: попытка висит в discovery. Установленная сессия обязана оставаться
        // reconnect-попыткой с reconnectAttemptTimeout, а не первичным запуском без таймаута.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
        while (harness.Discovery.StartCalls <= callsAfterRestore && DateTime.UtcNow < deadline)
        {
            harness.Time.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(10);
        }

        Assert.True(
            harness.Discovery.StartCalls > callsAfterRestore,
            "После WaitForLanNetworkAsync попытка установленной сессии должна оставаться reconnect "
            + "(isReconnect=true) с reconnectAttemptTimeout; фактически StartCalls=" + harness.Discovery.StartCalls + ".");
        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot!.State);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task FailTerminal_сбрасывает_AudioLevelPercent_и_CryAiDiagnostics_в_Failed_снимке_и_последнем_событии()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: new FakeCryClassifier(),
            crySettings: new FakeCryDetectionSettings());
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        harness.Codec.DecodedPayloadFill = [0x7F];
        await StartFlowingParentAsync(harness, coordinator, transport);

        for (var index = 0; index < 10; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
            harness.Time.Advance(TimeSpan.FromMilliseconds(200));
            await Task.Delay(5);
        }

        await WaitUntilAsync(
            () => coordinator.Snapshot is { AudioLevelPercent: > 0, CryAiDiagnostics: not null },
            "ненулевой уровень звука и диагностика ИИ плача перед FailTerminal");

        harness.Playback.LastSession!.WriteException = new ObjectDisposedException("AudioTrack");
        transport.PushEncodedFrame(new byte[] { 1 });

        var failed = await WaitForStateAsync(coordinator, MediaSessionState.Failed);
        var stop = await coordinator.StopAsync(CancellationToken.None);
        var lastEvent = events.Last();

        Assert.Equal(MediaSessionState.Failed, failed.State);
        Assert.Equal(0, failed.AudioLevelPercent);
        Assert.Null(failed.CryAiDiagnostics);
        Assert.Equal(0, lastEvent.AudioLevelPercent);
        Assert.Null(lastEvent.CryAiDiagnostics);
        Assert.Equal(MediaSessionState.Failed, stop.Value.State);
        Assert.Equal(0, coordinator.Snapshot!.AudioLevelPercent);
        Assert.Null(coordinator.Snapshot.CryAiDiagnostics);
    }

    [Fact]
    public async Task Parent_Reconnecting_событие_SnapshotChanged_сбрасывает_CryAiDiagnostics()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: new FakeCryClassifier(),
            crySettings: new FakeCryDetectionSettings());
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await StartFlowingParentAsync(harness, coordinator, transport);
        await WaitUntilAsync(
            () => coordinator.Snapshot!.CryAiDiagnostics is not null,
            "диагностика ИИ плача опубликована перед Reconnecting");

        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        var reconnecting = await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);
        var reconnectingEvent = events.Last(snapshot => snapshot.State == MediaSessionState.Reconnecting);

        Assert.Null(reconnecting.CryAiDiagnostics);
        Assert.Null(reconnectingEvent.CryAiDiagnostics);
        Assert.Null(coordinator.Snapshot!.CryAiDiagnostics);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Parent_Stop_событие_SnapshotChanged_сбрасывает_CryAiDiagnostics()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: new FakeCryClassifier(),
            crySettings: new FakeCryDetectionSettings());
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await StartFlowingParentAsync(harness, coordinator, transport);
        await WaitUntilAsync(
            () => coordinator.Snapshot!.CryAiDiagnostics is not null,
            "диагностика ИИ плача опубликована перед Stop");

        var stop = await coordinator.StopAsync(CancellationToken.None);
        var stoppingEvent = events.Last(snapshot => snapshot.State == MediaSessionState.Stopping);
        var stoppedEvent = events.Last(snapshot => snapshot.State == MediaSessionState.Stopped);

        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        Assert.Null(stop.Value.CryAiDiagnostics);
        Assert.Null(stoppingEvent.CryAiDiagnostics);
        Assert.Null(stoppedEvent.CryAiDiagnostics);
        Assert.Null(coordinator.Snapshot!.CryAiDiagnostics);
    }

    [Fact]
    public async Task Parent_FailTerminal_событие_SnapshotChanged_сбрасывает_CryAiDiagnostics()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: new FakeCryClassifier(),
            crySettings: new FakeCryDetectionSettings());
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await StartFlowingParentAsync(harness, coordinator, transport);
        await WaitUntilAsync(
            () => coordinator.Snapshot!.CryAiDiagnostics is not null,
            "диагностика ИИ плача опубликована перед FailTerminal");

        harness.Playback.LastSession!.WriteException = new ObjectDisposedException("AudioTrack");
        transport.PushEncodedFrame(new byte[] { 1 });

        var failed = await WaitForStateAsync(coordinator, MediaSessionState.Failed);
        var lastEvent = events.Last();

        Assert.Equal(MediaSessionState.Failed, failed.State);
        Assert.Null(failed.CryAiDiagnostics);
        Assert.Null(lastEvent.CryAiDiagnostics);
        Assert.Null(coordinator.Snapshot!.CryAiDiagnostics);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Failed, stop.Value.State);
    }

    [Fact]
    public async Task Отмена_одного_ожидающего_StartAsync_не_отменяет_общий_запуск_для_другого()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        harness.Connectivity.GoOffline();
        await using var coordinator = harness.Create(DeviceRole.Child);

        using var cancelledCts = new CancellationTokenSource();
        var cancelledStart = coordinator.StartAsync(cancelledCts.Token);
        var sharedStart = coordinator.StartAsync(CancellationToken.None);
        await Task.Delay(20);

        cancelledCts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => cancelledStart.WaitAsync(TimeSpan.FromSeconds(10)));

        harness.Connectivity.GoOnline();
        await AdvanceUntilAsync(
            harness.Time,
            () => sharedStart.IsCompleted,
            "второй StartAsync завершился после отмены первого");
        var result = await sharedStart.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(
            result.IsSuccess,
            "Отмена ожидания первым StartAsync не должна отменять общий запуск для второго ожидающего.");
        Assert.Equal(MediaSessionState.Advertising, result.Value.State);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Отмена_единственного_ожидающего_StartAsync_останавливает_запуск()
    {
        var harness = new Harness();
        harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        harness.Connectivity.GoOffline();
        await using var coordinator = harness.Create(DeviceRole.Child);

        using var cts = new CancellationTokenSource();
        var startTask = coordinator.StartAsync(cts.Token);
        await Task.Delay(20);

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => startTask.WaitAsync(TimeSpan.FromSeconds(10)));

        await WaitUntilAsync(
            () => coordinator.Snapshot is { State: MediaSessionState.Stopped },
            "отмена единственного ожидающего StartAsync остановила запуск");

        harness.Connectivity.GoOnline();
        harness.Time.Advance(TimeSpan.FromSeconds(1));
        await Task.Delay(20);

        Assert.Equal(MediaSessionState.Stopped, coordinator.Snapshot!.State);
        Assert.Equal(0, harness.Listener.StartCalls);
    }

    [Fact]
    public async Task PublishReconnecting_при_уже_Reconnecting_публикует_снимок_сброса()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);

        transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
        await WaitForStateAsync(coordinator, MediaSessionState.Reconnecting);

        SetPrivateField(coordinator, "_audioLevelPercent", 73);
        SetPrivateField(
            coordinator,
            "_cryAiDiagnostics",
            new CryAiDiagnostics(CryAiDiagnosticsState.WarmingUp, null, cryConfirmed: false));

        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);

        InvokePrivate(coordinator, "PublishReconnecting");

        var published = events.TryDequeue(out var snapshot) ? snapshot : null;
        Assert.True(
            published is not null,
            "PublishReconnecting при уже Reconnecting обязан опубликовать снимок сброса, даже если State/Error не изменились.");
        var publishedSnapshot = published!;
        Assert.Equal(0, publishedSnapshot.AudioLevelPercent);
        Assert.Null(publishedSnapshot.CryAiDiagnostics);
        Assert.Equal(0, coordinator.Snapshot!.AudioLevelPercent);
        Assert.Null(coordinator.Snapshot.CryAiDiagnostics);

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task PublishReconnecting_при_занятом_terminalPublicationGate_не_теряет_переход_и_сброс_полей()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: new FakeCryClassifier(),
            crySettings: new FakeCryDetectionSettings());
        await StartFlowingParentAsync(harness, coordinator, transport);

        harness.Codec.DecodedPayloadFill = [0x7F];
        for (var index = 0; index < 10; index++)
        {
            transport.RaiseHeartbeat();
            transport.PushEncodedFrame(new byte[] { 1 });
            harness.Time.Advance(TimeSpan.FromMilliseconds(200));
            await Task.Delay(5);
        }

        await WaitUntilAsync(
            () => coordinator.Snapshot is { AudioLevelPercent: > 0, CryAiDiagnostics: not null },
            "ненулевой AudioLevelPercent и CryAiDiagnostics перед Reconnecting");

        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        var gate = GetPrivateField<SemaphoreSlim>(coordinator, "_terminalPublicationGate");
        Assert.True(gate.Wait(0), "Тестовый поток должен занять _terminalPublicationGate.");
        try
        {
            transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));

            // Degraded и Reconnecting публикуются подряд в RunSessionAsync: к моменту подписки
            // Degraded-событие может уже пройти, поэтому ждём его в очереди событий, а не
            // WaitForStateAsync(точное Degraded), который ждал бы следующего Degraded.
            await WaitUntilAsync(
                () => events.Any(snapshot => snapshot.State == MediaSessionState.Degraded),
                "событие Degraded до перехода в Reconnecting");
            await WaitUntilAsync(
                () => coordinator.Snapshot is
                {
                    State: MediaSessionState.Reconnecting,
                    AudioLevelPercent: 0,
                    CryAiDiagnostics: null
                }
                && events.Any(snapshot => snapshot.State == MediaSessionState.Reconnecting
                    && snapshot.AudioLevelPercent == 0
                    && snapshot.CryAiDiagnostics is null),
                "Reconnecting-снимок и событие со сброшенными live-полями при занятом gate");
        }
        finally
        {
            gate.Release();
        }

        await WaitUntilAsync(
            () => coordinator.Snapshot is
            {
                State: MediaSessionState.Reconnecting,
                AudioLevelPercent: 0,
                CryAiDiagnostics: null
            },
            "Reconnecting-снимок со сброшенными live-полями после освобождения gate");
        await WaitUntilAsync(
            () => events.Any(snapshot => snapshot.State == MediaSessionState.Reconnecting
                && snapshot.AudioLevelPercent == 0
                && snapshot.CryAiDiagnostics is null),
            "событие SnapshotChanged с Reconnecting и сброшенными live-полями");

        var stop = await coordinator.StopAsync(CancellationToken.None);
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task PublishAdvertising_блокирующийся_первый_подписчик_не_доставляет_устаревшее_событие_после_Stopping()
    {
        await AssertInitialPublicationНе_доставляет_устаревшее_событие_после_StoppingAsync(
            DeviceRole.Child,
            MediaSessionState.Advertising);
    }

    [Fact]
    public async Task PublishDiscovering_блокирующийся_первый_подписчик_не_доставляет_устаревшее_событие_после_Stopping()
    {
        await AssertInitialPublicationНе_доставляет_устаревшее_событие_после_StoppingAsync(
            DeviceRole.Parent,
            MediaSessionState.Discovering);
    }

    [Fact]
    public async Task PublishTransition_блокирующийся_первый_подписчик_не_доставляет_устаревшее_событие_после_Stopping()
    {
        var harness = new Harness();
        await using var coordinator = harness.Create(DeviceRole.Parent);
        using var firstEntered = new ManualResetEventSlim(false);
        using var releaseFirst = new ManualResetEventSlim(false);
        var blockOnce = 0;
        var secondStates = new ConcurrentQueue<MediaSessionState>();
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State == MediaSessionState.Connecting
                && Interlocked.CompareExchange(ref blockOnce, 1, 0) == 0)
            {
                firstEntered.Set();
                releaseFirst.Wait(TimeSpan.FromSeconds(10));
            }
        };
        coordinator.SnapshotChanged += (_, snapshot) => secondStates.Enqueue(snapshot.State);

        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);
        Assert.Equal(MediaSessionState.Discovering, start.Value.State);

        var publishTask = Task.Run(() => InvokePrivate(coordinator, "PublishParentConnecting"));
        try
        {
            Assert.True(
                firstEntered.Wait(TimeSpan.FromSeconds(5)),
                "Первый подписчик не заблокировался на PublishTransition(Connecting).");
            var stopTask = coordinator.StopAsync(CancellationToken.None);
            await WaitUntilAsync(
                () => secondStates.Any(state => state == MediaSessionState.Stopping),
                "второй подписчик получил Stopping, пока подписчик PublishTransition заблокирован");
            releaseFirst.Set();
            var stop = await stopTask.WaitAsync(TestTimeout);
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
            await publishTask.WaitAsync(TestTimeout);
        }
        finally
        {
            releaseFirst.Set();
        }

        AssertDoesNotDeliverStaleNonTerminalAfterStopping(
            secondStates.ToArray(),
            MediaSessionState.Connecting);
    }

    [Fact]
    public async Task PublishReconnecting_блокирующийся_первый_подписчик_не_доставляет_устаревшее_событие_после_Stopping()
    {
        var harness = new Harness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        await using var coordinator = harness.Create(DeviceRole.Parent);
        await StartFlowingParentAsync(harness, coordinator, transport);
        using var firstEntered = new ManualResetEventSlim(false);
        using var releaseFirst = new ManualResetEventSlim(false);
        var blockOnce = 0;
        var secondStates = new ConcurrentQueue<MediaSessionState>();
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State == MediaSessionState.Reconnecting
                && Interlocked.CompareExchange(ref blockOnce, 1, 0) == 0)
            {
                firstEntered.Set();
                releaseFirst.Wait(TimeSpan.FromSeconds(10));
            }
        };
        coordinator.SnapshotChanged += (_, snapshot) => secondStates.Enqueue(snapshot.State);

        try
        {
            transport.Fail(new Error(RealtimeTransportErrorCodes.MediaFlowLost, "Media-поток потерян."));
            Assert.True(
                firstEntered.Wait(TimeSpan.FromSeconds(5)),
                "Первый подписчик не заблокировался на PublishReconnecting.");
            var stopTask = coordinator.StopAsync(CancellationToken.None);
            await WaitUntilAsync(
                () => secondStates.Any(state => state == MediaSessionState.Stopping),
                "второй подписчик получил Stopping, пока подписчик Reconnecting заблокирован");
            releaseFirst.Set();
            var stop = await stopTask.WaitAsync(TestTimeout);
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        }
        finally
        {
            releaseFirst.Set();
        }

        AssertDoesNotDeliverStaleNonTerminalAfterStopping(
            secondStates.ToArray(),
            MediaSessionState.Reconnecting);
    }

    [Fact]
    public async Task PublishLiveRefresh_блокирующийся_первый_подписчик_не_доставляет_устаревшее_событие_после_Stopping()
    {
        var harness = new Harness();
        await using var coordinator = harness.Create(DeviceRole.Parent);
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);
        Assert.Equal(MediaSessionState.Discovering, start.Value.State);
        using var firstEntered = new ManualResetEventSlim(false);
        using var releaseFirst = new ManualResetEventSlim(false);
        var blockOnce = 0;
        var secondStates = new ConcurrentQueue<MediaSessionState>();
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State == MediaSessionState.Discovering
                && Interlocked.CompareExchange(ref blockOnce, 1, 0) == 0)
            {
                firstEntered.Set();
                releaseFirst.Wait(TimeSpan.FromSeconds(10));
            }
        };
        coordinator.SnapshotChanged += (_, snapshot) => secondStates.Enqueue(snapshot.State);

        var advanceTask = Task.Run(() => harness.Time.Advance(TimeSpan.FromSeconds(1)));
        try
        {
            Assert.True(
                firstEntered.Wait(TimeSpan.FromSeconds(5)),
                "Первый подписчик не заблокировался на PublishLiveRefresh.");
            var stopTask = coordinator.StopAsync(CancellationToken.None);
            await WaitUntilAsync(
                () => secondStates.Any(state => state == MediaSessionState.Stopping),
                "второй подписчик получил Stopping, пока live-подписчик заблокирован");
            releaseFirst.Set();
            var stop = await stopTask.WaitAsync(TestTimeout);
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
            await advanceTask.WaitAsync(TestTimeout);
        }
        finally
        {
            releaseFirst.Set();
        }

        AssertDoesNotDeliverStaleNonTerminalAfterStopping(
            secondStates.ToArray(),
            MediaSessionState.Discovering);
    }

    /// <summary>
    /// Transport-двойник для F04: перечисление ReceiveAudioAsync отдаёт кадры как fake, но
    /// DisposeAsync его enumerator-а бросает заданное исключение (как адаптер при отмене).
    /// </summary>
    private sealed class DisposeThrowingRealtimeTransportSession : IRealtimeTransportSession
    {
        private readonly FakeRealtimeTransportSession _inner = new();
        private readonly Exception _disposeException;

        public DisposeThrowingRealtimeTransportSession(Exception disposeException) =>
            _disposeException = disposeException;

        public RealtimeTransportState State => _inner.State;

        public Error? LastError => _inner.LastError;

        public event EventHandler<RealtimeTransportStateChangedEventArgs>? StateChanged
        {
            add => _inner.StateChanged += value;
            remove => _inner.StateChanged -= value;
        }

        public event EventHandler? HeartbeatReceived
        {
            add => _inner.HeartbeatReceived += value;
            remove => _inner.HeartbeatReceived -= value;
        }

        public event EventHandler<AudioDetectionSettingsSnapshot>? SettingsReceived
        {
            add => _inner.SettingsReceived += value;
            remove => _inner.SettingsReceived -= value;
        }

        public event EventHandler<AudioDetectionSettingsSnapshot>? SettingsAckReceived
        {
            add => _inner.SettingsAckReceived += value;
            remove => _inner.SettingsAckReceived -= value;
        }

        public event EventHandler<CrySignal>? CryStateReceived
        {
            add => _inner.CryStateReceived += value;
            remove => _inner.CryStateReceived -= value;
        }

        public event EventHandler<CrySignal>? CryStateAckReceived
        {
            add => _inner.CryStateAckReceived += value;
            remove => _inner.CryStateAckReceived -= value;
        }

        public void PushEncodedFrame(byte[] encoded) => _inner.PushEncodedFrame(encoded);

        public void RaiseHeartbeat() => _inner.RaiseHeartbeat();

        public ValueTask SendAudioAsync(ReadOnlyMemory<byte> encodedAudioFrame, CancellationToken cancellationToken) =>
            _inner.SendAudioAsync(encodedAudioFrame, cancellationToken);

        public Task SendSettingsAsync(
            AudioDetectionSettingsSnapshot settings,
            CancellationToken cancellationToken) =>
            _inner.SendSettingsAsync(settings, cancellationToken);

        public Task SendSettingsAckAsync(
            AudioDetectionSettingsSnapshot settings,
            CancellationToken cancellationToken) =>
            _inner.SendSettingsAckAsync(settings, cancellationToken);

        public Task SendCryStateAsync(CrySignal signal, CancellationToken cancellationToken) =>
            _inner.SendCryStateAsync(signal, cancellationToken);

        public Task SendCryStateAckAsync(CrySignal signal, CancellationToken cancellationToken) =>
            _inner.SendCryStateAckAsync(signal, cancellationToken);

        public IAsyncEnumerable<ReceivedAudioFrame> ReceiveAudioAsync(CancellationToken cancellationToken) =>
            new DisposeThrowingEnumerable(_inner.ReceiveAudioAsync(cancellationToken), _disposeException);

        public Task CloseAsync(CancellationToken cancellationToken) => _inner.CloseAsync(cancellationToken);

        public ValueTask DisposeAsync() => _inner.DisposeAsync();

        private sealed class DisposeThrowingEnumerable : IAsyncEnumerable<ReceivedAudioFrame>
        {
            private readonly IAsyncEnumerable<ReceivedAudioFrame> _inner;
            private readonly Exception _disposeException;

            public DisposeThrowingEnumerable(IAsyncEnumerable<ReceivedAudioFrame> inner, Exception disposeException)
            {
                _inner = inner;
                _disposeException = disposeException;
            }

            public IAsyncEnumerator<ReceivedAudioFrame> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
                new DisposeThrowingEnumerator(_inner.GetAsyncEnumerator(cancellationToken), _disposeException);
        }

        private sealed class DisposeThrowingEnumerator : IAsyncEnumerator<ReceivedAudioFrame>
        {
            private readonly IAsyncEnumerator<ReceivedAudioFrame> _inner;
            private readonly Exception _disposeException;

            public DisposeThrowingEnumerator(IAsyncEnumerator<ReceivedAudioFrame> inner, Exception disposeException)
            {
                _inner = inner;
                _disposeException = disposeException;
            }

            public ReceivedAudioFrame Current => _inner.Current;

            public ValueTask<bool> MoveNextAsync() => _inner.MoveNextAsync();

            public async ValueTask DisposeAsync()
            {
                await _inner.DisposeAsync();
                throw _disposeException;
            }
        }
    }

    private static async Task AssertInitialPublicationНе_доставляет_устаревшее_событие_после_StoppingAsync(
        DeviceRole role,
        MediaSessionState targetState)
    {
        var harness = new Harness();
        if (role is DeviceRole.Child)
        {
            harness.Listener.TransportFactory = () => new FakeRealtimeTransportSession();
        }

        await using var coordinator = harness.Create(role);
        using var firstEntered = new ManualResetEventSlim(false);
        using var releaseFirst = new ManualResetEventSlim(false);
        var blockOnce = 0;
        var secondStates = new ConcurrentQueue<MediaSessionState>();
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State == targetState
                && Interlocked.CompareExchange(ref blockOnce, 1, 0) == 0)
            {
                firstEntered.Set();
                releaseFirst.Wait(TimeSpan.FromSeconds(10));
            }
        };
        coordinator.SnapshotChanged += (_, snapshot) => secondStates.Enqueue(snapshot.State);

        var startTask = Task.Run(() => coordinator.StartAsync(CancellationToken.None));
        try
        {
            Assert.True(
                firstEntered.Wait(TimeSpan.FromSeconds(5)),
                $"Первый подписчик не заблокировался на событии {targetState}.");
            var stopTask = coordinator.StopAsync(CancellationToken.None);
            await WaitUntilAsync(
                () => secondStates.Any(state => state == MediaSessionState.Stopping),
                "второй подписчик получил Stopping, пока первый подписчик заблокирован");
            releaseFirst.Set();

            var stop = await stopTask.WaitAsync(TestTimeout);
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
            await startTask.WaitAsync(TestTimeout);
        }
        finally
        {
            releaseFirst.Set();
        }

        AssertDoesNotDeliverStaleNonTerminalAfterStopping(
            secondStates.ToArray(),
            targetState);
    }

    private static void AssertDoesNotDeliverStaleNonTerminalAfterStopping(
        IReadOnlyList<MediaSessionState> observedStates,
        MediaSessionState nonTerminalState)
    {
        var stoppingIndex = -1;
        for (var index = 0; index < observedStates.Count; index++)
        {
            if (observedStates[index] == MediaSessionState.Stopping)
            {
                stoppingIndex = index;
                break;
            }
        }

        Assert.True(
            stoppingIndex >= 0,
            "Второй подписчик обязан получить Stopping: " + string.Join(", ", observedStates));
        var staleIndex = -1;
        for (var index = 0; index < observedStates.Count; index++)
        {
            if (observedStates[index] == nonTerminalState)
            {
                staleIndex = index;
                break;
            }
        }

        Assert.True(
            staleIndex < 0 || staleIndex < stoppingIndex,
            $"Второй подписчик получил устаревшее non-terminal событие {nonTerminalState} после Stopping: "
            + string.Join(", ", observedStates));
    }

    private static void SetPrivateField<T>(MonitoringMediaCoordinator coordinator, string fieldName, T value)
    {
        var field = typeof(MonitoringMediaCoordinator).GetField(
            fieldName,
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено приватное поле координатора: {fieldName}.");
        field.SetValue(coordinator, value);
    }

    private static T GetPrivateField<T>(MonitoringMediaCoordinator coordinator, string fieldName)
    {
        var field = typeof(MonitoringMediaCoordinator).GetField(
            fieldName,
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найдено приватное поле координатора: {fieldName}.");
        return (T)field.GetValue(coordinator)!;
    }

    private static void InvokePrivate(
        MonitoringMediaCoordinator coordinator,
        string methodName,
        params object?[] arguments)
    {
        var method = typeof(MonitoringMediaCoordinator).GetMethod(
            methodName,
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"Не найден приватный метод координатора: {methodName}.");
        method.Invoke(coordinator, arguments.Length == 0 ? null : arguments);
    }

    private static DiscoveredPeer CreatePeer(string discoveryId, string host) => new(
        discoveryId,
        new TransportEndpoint(host, PeerDiscoveryConstants.ProvisionalTransportPort),
        DeviceRole.Child,
        PeerDiscoveryConstants.CurrentProtocolVersion);

    private static async Task<(FakeRealtimeTransportSession Transport, FakeAudioPlaybackSession Playback)> StartFlowingParentAsync(
        Harness harness,
        MonitoringMediaCoordinator coordinator,
        FakeRealtimeTransportSession transport)
    {
        await coordinator.StartAsync(CancellationToken.None);
        harness.Discovery.LastSession!.AddPeer(CreatePeer());
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Playback.LastSession is not null, "playback стартовал");
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);
        return (transport, harness.Playback.LastSession!);
    }

    private static async Task<MediaSessionSnapshot> WaitForStateAsyncWithTimeAsync(
        ManualTimeProvider time,
        MonitoringMediaCoordinator coordinator,
        MediaSessionState state)
    {
        var signal = new TaskCompletionSource<MediaSessionSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(object? sender, MediaSessionSnapshot snapshot)
        {
            if (snapshot.State == state)
            {
                signal.TrySetResult(snapshot);
            }
        }

        coordinator.SnapshotChanged += Handler;
        try
        {
            if (coordinator.Snapshot is { } current && current.State == state)
            {
                return current;
            }

            var waitTask = signal.Task;
            var deadline = DateTime.UtcNow + TestTimeout;
            while (!waitTask.IsCompleted && DateTime.UtcNow < deadline)
            {
                time.Advance(TimeSpan.FromMilliseconds(500));
                await Task.Delay(5);
            }

            return await waitTask.WaitAsync(TestTimeout);
        }
        finally
        {
            coordinator.SnapshotChanged -= Handler;
        }
    }

    private static DiscoveredPeer CreatePeer() => new(
        "child-discovery-id",
        new TransportEndpoint("192.168.1.10", PeerDiscoveryConstants.ProvisionalTransportPort),
        DeviceRole.Child,
        PeerDiscoveryConstants.CurrentProtocolVersion);

    private static byte[] CreatePcmFrame(short amplitude)
    {
        var frame = new byte[AudioFormat.Default.Frame20MsBytes];
        for (var offset = 0; offset < frame.Length; offset += sizeof(short))
        {
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(offset, sizeof(short)), amplitude);
        }

        return frame;
    }

    private static bool FrameHasAmplitude(byte[] pcm, short expected, int tolerance = 1)
    {
        if (pcm.Length < sizeof(short))
        {
            return false;
        }

        for (var offset = 0; offset + sizeof(short) <= pcm.Length; offset += sizeof(short))
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.AsSpan(offset, sizeof(short)));
            if (Math.Abs(sample - expected) > tolerance)
            {
                return false;
            }
        }

        return true;
    }

    private static async Task PushAndAwaitParentFramesAsync(
        Harness harness,
        MonitoringMediaCoordinator coordinator,
        FakeRealtimeTransportSession transport,
        int frames)
    {
        var receivedBefore = coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0;
        for (var index = 0; index < frames; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        // Live-refresh (1 с) и throttled-публикация снимка (100 мс) успевают опубликовать
        // обновлённые AttentionActive/CryAiDiagnostics; 1.1 с < 2 с порога media stall.
        harness.Time.Advance(TimeSpan.FromMilliseconds(1100));
        transport.PushEncodedFrame(new byte[] { 1 });
        await WaitUntilAsync(
            () => (coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0) >= receivedBefore + frames + 1,
            "Parent обработал принятые кадры");
    }

    private static async Task<(FakeRealtimeTransportSession Transport, FakeAudioCaptureSession Capture)> StartFlowingChildAsync(
        Harness harness,
        MonitoringMediaCoordinator coordinator)
    {
        var start = await coordinator.StartAsync(CancellationToken.None);
        Assert.True(start.IsSuccess);

        var transport = await harness.Listener.WaitForAcceptAsync(1);
        await WaitForStateAsync(coordinator, MediaSessionState.Connected);
        await WaitUntilAsync(() => harness.Capture.LastSession is not null, "capture стартовал");

        var capture = harness.Capture.LastSession!;
        var frame = new byte[AudioFormat.Default.Frame20MsBytes];
        capture.PushPcm(frame, frame);
        await WaitForStateAsync(coordinator, MediaSessionState.MediaFlowing);
        return (transport, capture);
    }

    private static async Task<MediaSessionSnapshot> WaitForStateAsync(
        MonitoringMediaCoordinator coordinator,
        MediaSessionState state)
    {
        var signal = new TaskCompletionSource<MediaSessionSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(object? sender, MediaSessionSnapshot snapshot)
        {
            if (snapshot.State == state)
            {
                signal.TrySetResult(snapshot);
            }
        }

        coordinator.SnapshotChanged += Handler;
        try
        {
            if (coordinator.Snapshot is { } current && current.State == state)
            {
                return current;
            }

            return await signal.Task.WaitAsync(TestTimeout);
        }
        finally
        {
            coordinator.SnapshotChanged -= Handler;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, string description)
    {
        var deadline = DateTime.UtcNow + TestTimeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Не дождались: " + description);
            }

            await Task.Delay(5);
        }
    }

    private static async Task AdvanceUntilAsync(ManualTimeProvider time, Func<bool> condition, string description)
    {
        var deadline = DateTime.UtcNow + TestTimeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Не дождались: " + description);
            }

            time.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Delay(5);
        }
    }

    /// <summary>Продвигает fake-время на заданную длительность небольшими шагами, чтобы media-цикл успевал обрабатывать кадры/ретраи.</summary>
    private static async Task AdvanceTimeAsync(ManualTimeProvider time, TimeSpan total)
    {
        var remaining = total;
        while (remaining > TimeSpan.Zero)
        {
            var step = remaining < TimeSpan.FromMilliseconds(50) ? remaining : TimeSpan.FromMilliseconds(50);
            time.Advance(step);
            remaining -= step;
            await Task.Delay(5);
        }
    }
}
