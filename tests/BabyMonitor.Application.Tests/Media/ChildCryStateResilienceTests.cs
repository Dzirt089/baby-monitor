using System.Collections.Concurrent;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Устойчивость отправки CryState Child: ошибка или зависание SendCryStateAsync не рвёт
/// сессию и не блокирует аудио-цикл, следующий CryState доставляется, а остановка во время
/// зависшей отправки не подвешивает очистку попытки.
/// </summary>
public sealed class ChildCryStateResilienceTests
{
    [Fact]
    public async Task Child_ошибка_отправки_CryState_не_рвёт_сессию_и_следующий_CryState_доставляется()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.0f);
        var observedFailures = new ConcurrentQueue<Exception>();
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cleanupFailureObserver: observedFailures.Enqueue,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.Normal,
            autoCalibrate: false,
            cryAiEnabled: false);
        transport.RaiseSettingsReceived(settings);
        await PushHeartbeatUntilAsync(
            transport,
            () => transport.GetSentSettingsAcks().Contains(settings),
            "Child подтвердил получение Settings");

        // Первая отправка CryState падает ошибкой адаптера; дальше fake возвращается к штатной доставке.
        transport.SendCryStateException = new IOException("cry state write failed");
        var readsBefore = capture.ReadCalls;
        capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => (transport.SendCryStateCalls >= 1
                    && observedFailures.Any(exception => exception is IOException))
                || coordinator.Snapshot!.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed,
            "Child обработал ошибку отправки CryState");
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => (capture.ReadCalls >= readsBefore + 1
                    && coordinator.Snapshot!.State == MediaSessionState.MediaFlowing)
                || coordinator.Snapshot!.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed,
            "аудио-цикл продолжил работу после ошибки CryState");
        await FixHarnessHelpers.PumpAsync();

        Assert.Contains(
            coordinator.Snapshot!.State,
            new[] { MediaSessionState.Connected, MediaSessionState.MediaFlowing });
        Assert.DoesNotContain(
            events,
            snapshot => snapshot.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed);
        Assert.Contains(observedFailures, exception => exception is IOException);

        // Повтор CryState по throttle (1 с) доставляется после снятия ошибки.
        transport.SendCryStateException = null;
        var expectedSignal = new CrySignal(Active: false, Confirmed: false);
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => transport.GetSentCryStates().Contains(expectedSignal)
                || coordinator.Snapshot!.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed,
            "следующий CryState доставлен после ошибки",
            async remaining =>
            {
                transport.RaiseHeartbeat();
                var frameReadsBefore = capture.ReadCalls;
                capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
                await FixHarnessHelpers.WaitUntilOrAssertAsync(
                    () => capture.ReadCalls >= frameReadsBefore + 1
                        || coordinator.Snapshot!.State is MediaSessionState.Degraded
                            or MediaSessionState.Reconnecting
                            or MediaSessionState.Failed,
                    "кадр захвата обработан",
                    timeout: remaining);
            },
            step: TimeSpan.FromMilliseconds(250));

        Assert.Equal(expectedSignal, transport.GetSentCryStates()[^1]);
        Assert.True(transport.SendCryStateCalls >= 2);
        Assert.Contains(
            coordinator.Snapshot!.State,
            new[] { MediaSessionState.Connected, MediaSessionState.MediaFlowing });
        Assert.DoesNotContain(
            events,
            snapshot => snapshot.State is MediaSessionState.Degraded
                or MediaSessionState.Reconnecting
                or MediaSessionState.Failed);

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }

    [Fact]
    public async Task Child_зависшая_отправка_CryState_не_блокирует_аудио_цикл_и_не_рвёт_сессию()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.0f);
        var observedFailures = new ConcurrentQueue<Exception>();
        var coordinator = harness.Create(
            DeviceRole.Child,
            cleanupFailureObserver: observedFailures.Enqueue,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var events = new ConcurrentQueue<MediaSessionSnapshot>();
        coordinator.SnapshotChanged += (_, snapshot) => events.Enqueue(snapshot);
        var pendingCryState = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
            var settings = new AudioDetectionSettingsSnapshot(
                AudioSensitivityPreset.Normal,
                autoCalibrate: false,
                cryAiEnabled: false);
            transport.RaiseSettingsReceived(settings);
            await PushHeartbeatUntilAsync(
                transport,
                () => transport.GetSentSettingsAcks().Contains(settings),
                "Child подтвердил получение Settings");

            // Первая отправка CryState не завершается и не реагирует на отмену (зависший адаптер).
            transport.SendCryStateHandler = (_, _) => pendingCryState.Task;
            var readsBefore = capture.ReadCalls;
            var sentBefore = transport.SendAudioCalls;
            const int frames = 6;
            for (var index = 0; index < frames; index++)
            {
                capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
            }

            await FixHarnessHelpers.WaitUntilOrAssertAsync(
                () => transport.SendCryStateCalls >= 1,
                "pump начал отправку CryState");
            await FixHarnessHelpers.WaitUntilOrAssertAsync(
                () => capture.ReadCalls >= readsBefore + frames
                    && transport.SendAudioCalls >= sentBefore + frames,
                "аудио-цикл продолжил обрабатывать и отправлять кадры при зависшей отправке CryState");
            Assert.Contains(
                coordinator.Snapshot!.State,
                new[] { MediaSessionState.Connected, MediaSessionState.MediaFlowing });
            Assert.DoesNotContain(
                events,
                snapshot => snapshot.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed);

            // Зависшая отправка завершается ошибкой адаптера; сессия остаётся живой.
            transport.SendCryStateHandler = null;
            pendingCryState.TrySetException(new TimeoutException("control write timeout"));
            await FixHarnessHelpers.WaitUntilOrAssertAsync(
                () => observedFailures.Any(exception => exception is TimeoutException)
                    || coordinator.Snapshot!.State is MediaSessionState.Degraded
                        or MediaSessionState.Reconnecting
                        or MediaSessionState.Failed,
                "pump наблюдал ошибку зависшей отправки CryState");
            Assert.Contains(observedFailures, exception => exception is TimeoutException);
            Assert.Contains(
                coordinator.Snapshot!.State,
                new[] { MediaSessionState.Connected, MediaSessionState.MediaFlowing });
            Assert.DoesNotContain(
                events,
                snapshot => snapshot.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed);

            // Следующий CryState (повтор по throttle через 1 с) доставляется после освобождения pump-а.
            var expectedSignal = new CrySignal(Active: false, Confirmed: false);
            await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
                harness.Time,
                () => transport.GetSentCryStates().Contains(expectedSignal)
                    || coordinator.Snapshot!.State is MediaSessionState.Degraded
                        or MediaSessionState.Reconnecting
                        or MediaSessionState.Failed,
                "следующий CryState доставлен после завершения зависшей отправки",
                async remaining =>
                {
                    transport.RaiseHeartbeat();
                    var frameReadsBefore = capture.ReadCalls;
                    capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
                    await FixHarnessHelpers.WaitUntilOrAssertAsync(
                        () => capture.ReadCalls >= frameReadsBefore + 1
                            || coordinator.Snapshot!.State is MediaSessionState.Degraded
                                or MediaSessionState.Reconnecting
                                or MediaSessionState.Failed,
                        "кадр захвата обработан",
                        timeout: remaining);
                },
                step: TimeSpan.FromMilliseconds(250));
            Assert.Equal(expectedSignal, transport.GetSentCryStates()[^1]);
            Assert.True(transport.SendCryStateCalls >= 2);
            Assert.Contains(
                coordinator.Snapshot!.State,
                new[] { MediaSessionState.Connected, MediaSessionState.MediaFlowing });
            Assert.DoesNotContain(
                events,
                snapshot => snapshot.State is MediaSessionState.Degraded
                    or MediaSessionState.Reconnecting
                    or MediaSessionState.Failed);

            var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        }
        finally
        {
            transport.SendCryStateHandler = null;
            pendingCryState.TrySetResult();
            await coordinator.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task Child_остановка_во_время_зависшей_отправки_CryState_не_подвешивает_очистку()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.0f);
        var coordinator = harness.Create(
            DeviceRole.Child,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var pendingCryState = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
            transport.SendCryStateHandler = (_, _) => pendingCryState.Task;
            capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
            await PushHeartbeatUntilAsync(
                transport,
                () => transport.SendCryStateCalls >= 1,
                "pump начал зависшую отправку CryState");

            // Остановка при незавершающейся отправке CryState должна завершить очистку за
            // ограниченное время, не дожидаясь зависшего адаптера.
            var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(stop.IsSuccess);
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
        }
        finally
        {
            transport.SendCryStateHandler = null;
            pendingCryState.TrySetResult();
            await coordinator.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task Child_поздняя_ошибка_брошенной_отправки_CryState_наблюдается_без_двойного_сообщения()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.0f);
        var observedFailures = new ConcurrentQueue<Exception>();
        var coordinator = harness.Create(
            DeviceRole.Child,
            cleanupFailureObserver: observedFailures.Enqueue,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var pendingCryState = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
            transport.SendCryStateHandler = (_, _) => pendingCryState.Task;
            capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
            await PushHeartbeatUntilAsync(
                transport,
                () => transport.SendCryStateCalls >= 1,
                "pump начал зависшую отправку CryState");

            // Отмена токена снимает ожидание pump-а, но исходная задача SendCryStateAsync
            // продолжает жить: её поздняя ошибка должна наблюдаться, а не теряться.
            var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(stop.IsSuccess);
            Assert.Equal(MediaSessionState.Stopped, stop.Value.State);

            pendingCryState.TrySetException(new IOException("cry state write failed after stop"));
            await FixHarnessHelpers.WaitUntilOrAssertAsync(
                () => observedFailures.Any(exception => exception is IOException),
                "поздняя ошибка отменённой отправки CryState должна наблюдаться");
            await FixHarnessHelpers.PumpAsync();

            // Только реальная ошибка: без подмены исхода и без дублирующего сообщения.
            var lateFailures = observedFailures.Where(exception => exception is IOException).ToList();
            Assert.Single(lateFailures);
            Assert.DoesNotContain(observedFailures, exception => exception is OperationCanceledException);
        }
        finally
        {
            transport.SendCryStateHandler = null;
            pendingCryState.TrySetResult();
            await coordinator.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static Task PushHeartbeatUntilAsync(
        FakeRealtimeTransportSession transport,
        Func<bool> condition,
        string message) =>
        FixHarnessHelpers.WaitWithHeartbeatAsync(transport, condition, message);
}
