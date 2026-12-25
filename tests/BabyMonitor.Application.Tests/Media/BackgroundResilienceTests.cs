using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Фоновая устойчивость Parent (v0.7.11 и исправления 2026-12-25): таймаут отправки Settings
/// (зависший адаптер дольше ControlSendTimeout = 2 с) не завершает попытку; ошибка, зависание
/// и таймаут CryStateAck не рвут сессию и не поднимают тревогу (в том числе при закрытом гейте
/// ИИ), heartbeat/media продолжают идти, а после восстановления адаптера Settings и следующие
/// ack доставляются.
/// </summary>
public sealed class BackgroundResilienceTests
{
    [Fact]
    public async Task Parent_таймаут_отправки_Settings_не_рвёт_сессию_и_доставка_восстанавливается()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var observedFailures = new ConcurrentQueue<Exception>();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cleanupFailureObserver: exception => observedFailures.Enqueue(exception));
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, transport);
        var playback = harness.Playback.LastSession!;
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettings().Count >= 1,
            "исходный Settings отправлен");
        var initialSettings = transport.GetSentSettings()[0];

        // Зависший адаптер: Task не завершается и не реагирует на отмену токена.
        transport.SendSettingsHandler = (_, _) => new TaskCompletionSource().Task;
        var hangStartedAt = harness.Time.GetUtcNow();

        await FixHarnessHelpers.AdvanceWithLiveParentMediaAsync(
            harness,
            coordinator,
            transport,
            playback,
            TimeSpan.FromMilliseconds(3500));

        Assert.True(
            harness.Time.GetUtcNow() - hangStartedAt > TimeSpan.FromSeconds(2),
            "Fake-время должно пройти дальше ControlSendTimeout = 2 с.");
        Assert.DoesNotContain(
            events,
            snapshot => snapshot.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed);
        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        Assert.NotEmpty(observedFailures);

        // Периодический цикл продолжает попытки и после таймаута (следующий тик через 1 с).
        await FixHarnessHelpers.AdvanceWithLiveParentMediaUntilOrAssertAsync(
            harness,
            coordinator,
            transport,
            playback,
            () => transport.SendSettingsCalls >= 3,
            "Периодический цикл повторил отправку Settings после таймаута");
        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);

        // Адаптер восстановился: после завершения зависшей попытки по таймауту Settings уходят.
        var deliveredBefore = transport.GetSentSettings().Count;
        transport.SendSettingsHandler = null;
        await FixHarnessHelpers.AdvanceWithLiveParentMediaUntilOrAssertAsync(
            harness,
            coordinator,
            transport,
            playback,
            () => transport.GetSentSettings().Count > deliveredBefore,
            "Settings доставлены после восстановления адаптера");

        Assert.Equal(initialSettings, transport.GetSentSettings()[^1]);
        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Parent_ошибка_отправки_CryStateAck_не_рвёт_сессию_и_следующий_ack_доставляется()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var observedFailures = new ConcurrentQueue<Exception>();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cleanupFailureObserver: exception => observedFailures.Enqueue(exception));
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, transport);
        var signal = new CrySignal(Active: true, Confirmed: false);

        // Первый ack падает ошибкой записи; дальше fake возвращается к штатной доставке.
        transport.SendCryStateAckHandler = (_, _) =>
        {
            transport.SendCryStateAckHandler = null;
            return Task.FromException(new IOException("ack write failed"));
        };

        transport.RaiseCryStateReceived(signal);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.SendCryStateAckCalls >= 1
                && (observedFailures.Any(exception => exception is IOException)
                    || coordinator.Snapshot!.State is MediaSessionState.Degraded
                        or MediaSessionState.Reconnecting
                        or MediaSessionState.Failed),
            "pump обработал ошибку CryStateAck");

        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        Assert.DoesNotContain(
            events,
            snapshot => snapshot.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed);
        Assert.Contains(observedFailures, exception => exception is IOException);

        transport.RaiseCryStateReceived(signal);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.SendCryStateAckCalls >= 2
                && transport.GetSentCryStateAcks().Count >= 1
                || coordinator.Snapshot!.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed,
            "следующий CryStateAck доставлен после ошибки");

        Assert.True(transport.SendCryStateAckCalls >= 2);
        Assert.Equal(signal, transport.GetSentCryStateAcks()[^1]);
        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Parent_зависший_CryStateAck_не_останавливает_heartbeat_и_сессию_до_восстановления()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        var observedFailures = new ConcurrentQueue<Exception>();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cleanupFailureObserver: exception => observedFailures.Enqueue(exception));
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        var (_, playback) = await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, transport);
        var signal = new CrySignal(Active: true, Confirmed: false);
        var pendingAck = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        transport.SendCryStateAckHandler = (_, _) => pendingAck.Task;

        try
        {
            transport.RaiseCryStateReceived(signal);
            await FixHarnessHelpers.WaitUntilOrAssertAsync(
                () => transport.SendCryStateAckCalls >= 1,
                "pump начал отправку CryStateAck");

            await FixHarnessHelpers.AdvanceWithLiveParentMediaAsync(
                harness,
                coordinator,
                transport,
                playback,
                TimeSpan.FromSeconds(5));

            Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
            Assert.False(coordinator.Snapshot.ParentAlarmActive);
            Assert.DoesNotContain(
                events,
                snapshot => snapshot.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed);

            // Транспорт завершает зависшую запись по таймауту; ошибка ack не должна рвать сессию.
            transport.SendCryStateAckHandler = null;
            pendingAck.TrySetException(new TimeoutException("control write timeout"));
            transport.RaiseCryStateReceived(signal);

            await FixHarnessHelpers.WaitUntilOrAssertAsync(
                () => (transport.SendCryStateAckCalls >= 2
                        && transport.GetSentCryStateAcks().Count >= 1)
                    || coordinator.Snapshot!.State is MediaSessionState.Degraded
                        or MediaSessionState.Reconnecting
                        or MediaSessionState.Failed,
                "повторный CryStateAck доставлен после восстановления");

            Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
            Assert.False(coordinator.Snapshot.ParentAlarmActive);
            Assert.DoesNotContain(
                events,
                snapshot => snapshot.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed);
            Assert.Contains(observedFailures, exception => exception is TimeoutException);
            Assert.True(transport.SendCryStateAckCalls >= 2);
            Assert.Equal(signal, transport.GetSentCryStateAcks()[^1]);

            var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        }
        finally
        {
            // Зависший ack обязан завершиться до DisposeAsync, иначе teardown ждёт pump вечно.
            transport.SendCryStateAckHandler = null;
            pendingAck.TrySetResult();
        }
    }

    [Fact]
    public async Task Parent_при_закрытом_гейте_ИИ_ошибка_CryStateAck_не_поднимает_тревогу_и_не_рвёт_сессию()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        harness.Codec.DecodedPayloadFill = [0x00];
        var observedFailures = new ConcurrentQueue<Exception>();
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cleanupFailureObserver: exception => observedFailures.Enqueue(exception));
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, transport);
        var signal = new CrySignal(Active: true, Confirmed: false);
        transport.SendCryStateAckHandler = (_, _) =>
            Task.FromException(new IOException("ack write failed"));

        transport.RaiseCryStateReceived(signal);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.SendCryStateAckCalls >= 1
                || coordinator.Snapshot!.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed,
            "pump обработал CryStateAck");

        // 7 секунд fake-времени без медиакадров: heartbeat каждые 500 мс и повторный CryState.
        for (var step = 0; step < 14; step++)
        {
            transport.RaiseHeartbeat();
            transport.RaiseCryStateReceived(signal);
            harness.Time.Advance(TimeSpan.FromMilliseconds(500));
            await FixHarnessHelpers.PumpAsync();
        }

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.SendCryStateAckCalls >= 2
                || coordinator.Snapshot!.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed,
            "pump продолжил обработку CryStateAck при ошибках");

        Assert.Equal(MediaSessionState.MediaFlowing, coordinator.Snapshot!.State);
        Assert.False(coordinator.Snapshot.ParentAlarmActive);
        Assert.False(coordinator.Snapshot.AttentionActive);
        Assert.DoesNotContain(
            events,
            snapshot => snapshot.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed);
        Assert.True(transport.SendCryStateAckCalls >= 2);
        Assert.Contains(observedFailures, exception => exception is IOException);

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }
}
