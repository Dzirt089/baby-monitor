using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Media;
using BabyMonitor.Domain.Devices;
using BabyMonitor.Domain.Sessions;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// RED-тесты Child-цикла: детектор плача получает сырой PCM до усиления/шумоподавителя,
/// при включённом ИИ и без подтверждённого плача кадры не кодируются и не отправляются,
/// подтверждённый плач открывает передачу, после истечения hold передача снова закрывается,
/// а при выключенном ИИ/недоступном классификаторе отправка идёт как раньше.
/// </summary>
public sealed class ChildCryGateCoordinatorTests
{
    private const int FrameSamples48k = 960;
    private const int WindowSamples48k = Pcm48kTo16kResampler.WindowSamples48k;
    private const int FramesForWindow = (WindowSamples48k + FrameSamples48k - 1) / FrameSamples48k;

    [Fact]
    public async Task Child_детектор_плача_получает_сырой_PCM_до_усиления_и_шумоподавления()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.1f);
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.VeryHigh,
            autoCalibrate: false,
            cryAiEnabled: true);
        transport.RaiseSettingsReceived(settings);
        await PushHeartbeatUntilAsync(
            transport,
            () => transport.GetSentSettingsAcks().Contains(settings),
            "Child подтвердил получение Settings");

        const int frames = FramesForWindow + 6;
        var readsBefore = capture.ReadCalls;
        for (var index = 0; index < frames; index++)
        {
            capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
        }

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => capture.ReadCalls >= readsBefore + frames,
            "кадры захвата обработаны");
        await FixHarnessHelpers.AdvanceTimeAsync(harness.Time, TimeSpan.FromMilliseconds(400));

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => classifier.CallCount >= 1,
            "классификатор Child получил окно PCM");
        var maxAbs = classifier.CallMaxAbs[0];

        // Исходный кадр 1000/32768 ≈ 0.0305; после усиления VeryHigh (×2) было бы ≈ 0.061.
        Assert.InRange(maxAbs, 0.02f, 0.045f);
    }

    [Fact]
    public async Task Child_при_включённом_ИИ_без_подтверждённого_плача_не_кодирует_и_не_отправляет_кадры()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.1f);
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
        // Набор первого окна PCM: до подтверждения окно не готово, ИИ ещё не «активен» и кадры
        // идут без гейта. Это не должно маскировать проверку: гейт закрывается, как только ИИ активен.
        var readsBefore = capture.ReadCalls;
        for (var index = 0; index < 55; index++)
        {
            capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
        }

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => capture.ReadCalls >= readsBefore + 55,
            "окно PCM набрано");
        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.Normal,
            autoCalibrate: false,
            cryAiEnabled: true);
        transport.RaiseSettingsReceived(settings);
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.GetSentSettingsAcks().Contains(settings),
            "Child подтвердил получение Settings");
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => transport.GetSentCryStates().Any(signal => signal.Active && !signal.Confirmed),
            "Child сообщил active=true confirmed=false",
            async remaining =>
            {
                transport.RaiseHeartbeat();
                var frameReadsBefore = capture.ReadCalls;
                capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
                await FixHarnessHelpers.WaitUntilOrAssertAsync(
                    () => capture.ReadCalls >= frameReadsBefore + 1,
                    "кадр захвата обработан",
                    timeout: remaining);
            });
        var sentAfterWarmup = transport.SendAudioCalls;

        const int frames = 20;
        var readsBeforeProbe = capture.ReadCalls;
        for (var index = 0; index < frames; index++)
        {
            capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
        }

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => capture.ReadCalls >= readsBeforeProbe + frames,
            "кадры захвата обработаны");
        await FixHarnessHelpers.PumpAsync();

        Assert.Equal(sentAfterWarmup, transport.SendAudioCalls);
        Assert.Equal(sentAfterWarmup, harness.Codec.GetEncodedPcmLengths().Count);
        Assert.Equal(sentAfterWarmup, transport.GetSentFrames().Count);
    }

    [Fact]
    public async Task Child_при_подтверждённом_плаче_отправляет_кадры_и_перестаёт_после_истечения_hold()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.9f);
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.Normal,
            autoCalibrate: false,
            cryAiEnabled: true);
        transport.RaiseSettingsReceived(settings);
        await PushHeartbeatUntilAsync(
            transport,
            () => transport.GetSentSettingsAcks().Contains(settings),
            "Child подтвердил получение Settings");

        // Набираем окно и дожидаемся подтверждения плача (политика Normal: вход 0.55).
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => transport.GetSentCryStates().Any(signal => signal.Active && signal.Confirmed),
            "Child отправил CryState active=true confirmed=true",
            async remaining =>
            {
                transport.RaiseHeartbeat();
                var readsBeforeRound = capture.ReadCalls;
                for (var index = 0; index < 10; index++)
                {
                    capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(2000));
                }

                await FixHarnessHelpers.WaitUntilOrAssertAsync(
                    () => capture.ReadCalls >= readsBeforeRound + 10,
                    "кадры захвата обработаны",
                    timeout: remaining);
            });
        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => transport.SendAudioCalls > 0,
            "При подтверждённом плаче кадры кодируются и отправляются");
        var confirmedIndex = IndexOfLastConfirmedCryState(transport);

        // Плач стих: политика снимает подтверждение, но hold ещё удерживает передачу открытой.
        classifier.SetProbability(0.0f);
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => IndexOfLastNonConfirmedAfter(transport, confirmedIndex) >= 0,
            "Child отправил CryState confirmed=false после снятия подтверждения",
            async remaining =>
            {
                transport.RaiseHeartbeat();
                var readsBeforeRound = capture.ReadCalls;
                for (var index = 0; index < 5; index++)
                {
                    capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(2000));
                }

                await FixHarnessHelpers.WaitUntilOrAssertAsync(
                    () => capture.ReadCalls >= readsBeforeRound + 5,
                    "кадры захвата обработаны",
                    timeout: remaining);
            });

        // Проходит hold (10 с): передача закрывается, несмотря на продолжающиеся кадры.
        await FixHarnessHelpers.AdvanceUntilOrAssertAsync(
            harness.Time,
            () => coordinator.Snapshot!.ChildTransmitGateOpen == false,
            "Гейт передачи не закрылся после истечения hold",
            async remaining =>
            {
                transport.RaiseHeartbeat();
                var frameReadsBefore = capture.ReadCalls;
                capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(2000));
                await FixHarnessHelpers.WaitUntilOrAssertAsync(
                    () => capture.ReadCalls >= frameReadsBefore + 1,
                    "кадр захвата обработан",
                    timeout: remaining);
            },
            step: TimeSpan.FromMilliseconds(500));
        await FixHarnessHelpers.PumpAsync();
        var sentAfterHold = transport.SendAudioCalls;
        var readsBefore = capture.ReadCalls;
        for (var index = 0; index < 20; index++)
        {
            capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(2000));
        }

        await FixHarnessHelpers.WaitUntilOrAssertAsync(
            () => capture.ReadCalls >= readsBefore + 20,
            "кадры после hold обработаны");
        await FixHarnessHelpers.PumpAsync();

        Assert.Equal(sentAfterHold, transport.SendAudioCalls);
        Assert.NotEqual(MediaSessionState.Reconnecting, coordinator.Snapshot!.State);
        Assert.NotEqual(MediaSessionState.Failed, coordinator.Snapshot.State);
    }

    [Fact]
    public async Task Child_при_недоступном_классификаторе_отправляет_кадры_как_раньше()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier { IsAvailable = false };
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
        var (_, capture) = await FixHarnessHelpers.StartChildSessionAsync(harness, coordinator);
        var settings = new AudioDetectionSettingsSnapshot(
            AudioSensitivityPreset.Normal,
            autoCalibrate: false,
            cryAiEnabled: true);
        transport.RaiseSettingsReceived(settings);
        await PushHeartbeatUntilAsync(
            transport,
            () => transport.GetSentSettingsAcks().Contains(settings),
            "Child подтвердил получение Settings");
        var sentBefore = transport.SendAudioCalls;

        for (var index = 0; index < 5; index++)
        {
            capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
        }

        await PushHeartbeatUntilAsync(
            transport,
            () => transport.SendAudioCalls >= sentBefore + 5,
            "При недоступном классификаторе кадры отправляются без гейта");
    }

    [Fact]
    public async Task Child_при_выключенном_ИИ_отправляет_кадры_как_раньше()
    {
        var harness = new FixHarness();
        var transport = new FakeRealtimeTransportSession();
        harness.Listener.TransportFactory = () => transport;
        var classifier = new FakeCryClassifier();
        classifier.SetProbability(0.0f);
        await using var coordinator = harness.Create(
            DeviceRole.Child,
            cryClassifier: classifier,
            crySettings: new FakeCryDetectionSettings { CryAiEnabled = true });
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
        var sentBefore = transport.SendAudioCalls;

        for (var index = 0; index < 5; index++)
        {
            capture.PushPcm(FixHarnessHelpers.CreatePcmFrame(1000));
        }

        await PushHeartbeatUntilAsync(
            transport,
            () => transport.SendAudioCalls >= sentBefore + 5,
            "При выключенном ИИ кадры отправляются без гейта");
    }

    /// <summary>
    /// Ждёт условие, поддерживая heartbeat живым: иначе watchdog сработает по heartbeat_missed
    /// раньше, чем свойство теста успеет проявиться.
    /// </summary>
    private static Task PushHeartbeatUntilAsync(
        FakeRealtimeTransportSession transport,
        Func<bool> condition,
        string message) =>
        FixHarnessHelpers.WaitWithHeartbeatAsync(transport, condition, message);

    private static int IndexOfLastConfirmedCryState(FakeRealtimeTransportSession transport)
    {
        var states = transport.GetSentCryStates();
        for (var index = states.Count - 1; index >= 0; index--)
        {
            if (states[index].Active && states[index].Confirmed)
            {
                return index;
            }
        }

        return -1;
    }

    private static int IndexOfLastNonConfirmedAfter(FakeRealtimeTransportSession transport, int fromIndex)
    {
        var states = transport.GetSentCryStates();
        for (var index = states.Count - 1; index > fromIndex; index--)
        {
            if (!states[index].Confirmed)
            {
                return index;
            }
        }

        return -1;
    }
}
