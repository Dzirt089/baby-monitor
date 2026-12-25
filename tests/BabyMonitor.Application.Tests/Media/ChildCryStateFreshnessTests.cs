using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Свежесть Child-сигнала (CryState) не управляет attention Parent: внимание определяется
/// фактической громкостью декодированного PCM, устаревший CryState не снимает attention.
/// </summary>
public sealed class ChildCryStateFreshnessTests
{
    [Fact]
    public async Task Parent_устаревший_Child_CryState_не_снимает_attention_по_громкому_PCM()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Transport.ConnectHandler = _ =>
            Task.FromResult(Result<IRealtimeTransportSession>.Success(transport));
        harness.Codec.DecodedPayloadFill = [0x7F];
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.0f);
        await using var coordinator = harness.Create(
            DeviceRole.Parent,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        await FixHarnessHelpers.StartParentConnectedAsync(harness, coordinator, transport, pushFirstFrame: false);
        var playback = harness.Playback.LastSession!;

        // Прогреваем ИИ-детектор Parent: окно 0.975 с набирается ~50 кадрами по 20 мс.
        var expectedWrites = playback.WriteCalls;
        for (var round = 0; round < 8; round++)
        {
            for (var index = 0; index < 10; index++)
            {
                transport.PushEncodedFrame(new byte[] { 1 });
            }

            expectedWrites += 10;
            await FixHarnessHelpers.WaitUntilOrAssertAsync(
                () => playback.WriteCalls >= expectedWrites,
                "кадры Parent обработаны");
            await FixHarnessHelpers.AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(300));
            transport.RaiseHeartbeat();
            if (coordinator.Snapshot!.CryAiDiagnostics?.State == CryAiDiagnosticsState.Active)
            {
                break;
            }
        }

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => coordinator.Snapshot!.CryAiDiagnostics?.State == CryAiDiagnosticsState.Active,
            "ИИ-детектор Parent активен");

        var writesBeforeCryState = playback.WriteCalls;
        transport.RaiseCryStateReceived(new CrySignal(Active: true, Confirmed: true));
        transport.PushEncodedFrame(new byte[] { 1 });
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => playback.WriteCalls > writesBeforeCryState
                && coordinator.Snapshot!.AttentionActive
                && playback.GetAttentionChanges().Count > 0
                && playback.GetAttentionChanges()[^1],
            "громкий PCM включает attention");

        // Child-сигнал перестал приходить; media/heartbeat продолжают идти > 3 с.
        await FixHarnessHelpers.AdvanceWithLiveParentMediaAsync(
            harness,
            coordinator,
            transport,
            playback,
            TimeSpan.FromSeconds(4));

        transport.RaiseHeartbeat();
        var writesBefore = playback.WriteCalls;
        for (var index = 0; index < 10; index++)
        {
            transport.PushEncodedFrame(new byte[] { 1 });
        }

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => playback.WriteCalls >= writesBefore + 10,
            "новые громкие кадры обработаны");
        await FixHarnessHelpers.AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(300));
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => coordinator.Snapshot!.AttentionActive
                && playback.GetAttentionChanges().Count > 0
                && playback.GetAttentionChanges()[^1],
            "устаревший Child CryState не снимает attention по громкому PCM");

        Assert.True(coordinator.Snapshot!.AttentionActive);
        var attentionChanges = playback.GetAttentionChanges();
        var firstTrueIndex = attentionChanges.ToList().IndexOf(true);
        Assert.True(firstTrueIndex >= 0, "attention по громкому PCM должен включиться");
        Assert.DoesNotContain(
            attentionChanges.Skip(firstTrueIndex + 1),
            change => !change);
        Assert.True(attentionChanges[^1]);

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }
}
