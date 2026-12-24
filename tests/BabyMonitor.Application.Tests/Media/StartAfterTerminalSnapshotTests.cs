using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M06: StartAsync в окне между публикацией Failed-снимка и завершением runTask не должен
/// возвращать старый успешный результат _startTcs — только invalid_state.
/// </summary>
public sealed class StartAfterTerminalSnapshotTests
{
    [Fact]
    public async Task Start_в_окне_после_Failed_снимка_до_завершения_runTask_даёт_invalid_state()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        using var failedEntered = new ManualResetEventSlim(false);
        using var releaseFailed = new ManualResetEventSlim(false);
        var readTrigger = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Capture.OnStarted = () =>
            harness.Capture.LastSession!.ReadHandler = async (_, cancellationToken) =>
            {
                await readTrigger.Task.WaitAsync(cancellationToken);
                throw new ArgumentException("Нарушен контракт захвата.");
            };
        await using var coordinator = harness.Create(DeviceRole.Child);
        coordinator.SnapshotChanged += (_, snapshot) =>
        {
            if (snapshot.State == MediaSessionState.Failed)
            {
                failedEntered.Set();
                releaseFailed.Wait(TimeSpan.FromSeconds(10));
            }
        };

        var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => capture.ReadCalls >= 1,
            "media-цикл вошёл в чтение capture");
        readTrigger.TrySetResult();

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => coordinator.Snapshot is { State: MediaSessionState.Failed },
            "Failed-снимок опубликован");
        Assert.True(failedEntered.Wait(TimeSpan.FromSeconds(5)), "Подписчик Failed не вызван");

        try
        {
            var secondStart = await coordinator.StartAsync(CancellationToken.None)
                .WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(secondStart.IsSuccess);
            Assert.Equal(MediaSessionErrorCodes.InvalidState, secondStart.Error!.Code);
        }
        finally
        {
            releaseFailed.Set();
        }
    }
}
