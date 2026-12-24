using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// M11: CombineAttention учитывает свежесть Child-сигнала (CryState): устаревший
/// ChildCryConfirmed не должен навсегда подтверждать/подавлять attention Parent.
/// </summary>
public sealed class ChildCryStateFreshnessTests
{
    [Fact]
    public async Task Parent_устаревший_Child_CryState_не_подтверждает_attention()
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
        var expectedReceived = 0;
        for (var round = 0; round < 8; round++)
        {
            for (var index = 0; index < 10; index++)
            {
                transport.PushEncodedFrame(new byte[] { 1 });
                expectedReceived++;
            }

            var target = expectedReceived;
            await FixHarnessHelpers.WaitUntilOrAssertAsync(
                () => (coordinator.Snapshot!.Telemetry?.ReceivedFrames ?? 0) >= target,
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

        transport.RaiseCryStateReceived(new CrySignal(Active: true, Confirmed: true));
        transport.PushEncodedFrame(new byte[] { 1 });
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => coordinator.Snapshot!.AttentionActive,
            "свежий Child-сигнал подтверждает attention");

        // Child-сигнал перестал приходить; media/heartbeat продолжают идти > ChildCryStateFreshTimeout.
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => !coordinator.Snapshot!.AttentionActive,
            "устаревший Child CryState не должен подтверждать attention",
            async remaining =>
            {
                transport.RaiseHeartbeat();
                var writesBefore = playback.WriteCalls;
                transport.PushEncodedFrame(new byte[] { 1 });
                await FixHarnessHelpers.WaitUntilOrAssertAsync(
                    () => playback.WriteCalls > writesBefore,
                    "кадр Parent обработан",
                    timeout: remaining);
            },
            step: TimeSpan.FromMilliseconds(500));

        var stop = await coordinator.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(MediaSessionState.Stopped, stop.Value.State);
    }
}
