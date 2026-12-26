using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Тесты фонового детектора плача: накопление окна из 20-мс кадров, вызов классификатора на
/// 15 600 сэмплах, готовность после успешного инференса, подтверждение плача, смена пресета,
/// тумблер ИИ, кулдаун 5 с после ошибки и безопасное завершение фонового цикла.
/// </summary>
public sealed class CryDetectorTests
{
    private const int FrameSamples48k = 960;
    private const int FrameBytes = FrameSamples48k * sizeof(short);
    private const int WindowSamples48k = Pcm48kTo16kResampler.WindowSamples48k;
    private const int WindowSamples16k = Pcm48kTo16kResampler.WindowSamples16k;
    private const int FramesForWindow = (WindowSamples48k + FrameSamples48k - 1) / FrameSamples48k;

    private sealed class FakeCryClassifier : ICryClassifier
    {
        private readonly object _sync = new();
        private readonly Queue<Result<float>> _sequence = new();
        private readonly List<int> _sampleLengths = new();
        private float _fixedProbability = 0.9f;

        public bool IsAvailable { get; set; } = true;

        public int CallCount { get; private set; }

        public int DisposeCalls { get; private set; }

        public IReadOnlyList<int> SampleLengths
        {
            get
            {
                lock (_sync)
                {
                    return _sampleLengths.ToArray();
                }
            }
        }

        public void SetProbability(float probability) => _fixedProbability = probability;

        public void Enqueue(Result<float> result)
        {
            lock (_sync)
            {
                _sequence.Enqueue(result);
            }
        }

        public Result<float> ClassifyCry(ReadOnlySpan<float> samples16k)
        {
            lock (_sync)
            {
                CallCount++;
                _sampleLengths.Add(samples16k.Length);
                if (_sequence.Count > 0)
                {
                    return _sequence.Dequeue();
                }

                return Result<float>.Success(_fixedProbability);
            }
        }

        public void Dispose() => DisposeCalls++;
    }

    private sealed class FakeCrySettings : ICryDetectionSettings
    {
        public bool CryAiEnabled { get; set; } = true;
    }

    private static CryDetector CreateDetector(
        ICryClassifier classifier,
        FakeCrySettings settings,
        ManualTimeProvider time,
        Func<AudioSensitivityPreset>? presetProvider = null,
        TimeSpan? interval = null) =>
        new(
            classifier,
            settings,
            presetProvider ?? (() => AudioSensitivityPreset.Normal),
            time,
            interval);

    private static byte[] CreateLoudFrame()
    {
        var frame = new byte[FrameBytes];
        for (var sample = 0; sample < FrameSamples48k; sample++)
        {
            var value = (short)(sample % 2 == 0 ? 12000 : -12000);
            frame[sample * 2] = (byte)(value & 0xFF);
            frame[(sample * 2) + 1] = (byte)((value >> 8) & 0xFF);
        }

        return frame;
    }

    private static byte[] CreateSilenceFrame() => new byte[FrameBytes];

    private static void PushWindow(CryDetector detector)
    {
        var frame = CreateLoudFrame();
        for (var index = 0; index < FramesForWindow; index++)
        {
            detector.PushFrame(frame);
        }
    }

    [Fact]
    public async Task PushFrame_накапливает_окно_и_вызывает_классификатор_на_15600_сэмплах()
    {
        var classifier = new FakeCryClassifier();
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        await using var detector = CreateDetector(classifier, settings, time);
        var frame = CreateLoudFrame();

        // До накопления окна инференс не запускается.
        for (var index = 0; index < FramesForWindow - 2; index++)
        {
            detector.PushFrame(frame);
        }

        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.Equal(0, classifier.CallCount);

        detector.PushFrame(frame);
        detector.PushFrame(frame);
        await detector.AnalyzeOnceAsync(CancellationToken.None);

        Assert.Equal(1, classifier.CallCount);
        var lengths = Assert.Single(classifier.SampleLengths);
        Assert.Equal(WindowSamples16k, lengths);
        Assert.True(detector.IsAvailable);
        Assert.True(detector.IsReady);
        Assert.Equal(0.9f, detector.LastProbability, 3);
    }

    [Fact]
    public async Task До_первого_успешного_анализа_IsReady_false()
    {
        var classifier = new FakeCryClassifier();
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        await using var detector = CreateDetector(classifier, settings, time);
        PushWindow(detector);

        Assert.False(detector.IsReady);
        Assert.False(detector.IsCryConfirmed);
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.True(detector.IsReady);
    }

    [Fact]
    public async Task IsCryConfirmed_подтверждается_при_вероятности_0_9_дважды()
    {
        var classifier = new FakeCryClassifier();
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        await using var detector = CreateDetector(classifier, settings, time);
        PushWindow(detector);

        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.False(detector.IsCryConfirmed);

        // Второй инференс — по обновлённому по содержимому окну (детектор не пересчитывает застывшее окно).
        detector.PushFrame(CreateSilenceFrame());
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.True(detector.IsCryConfirmed);
    }

    [Fact]
    public async Task Смена_пресета_меняет_пороги_подтверждения()
    {
        var classifier = new FakeCryClassifier { };
        classifier.SetProbability(0.4f);
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        var preset = AudioSensitivityPreset.Normal;
        await using var detector = CreateDetector(classifier, settings, time, () => preset);
        PushWindow(detector);

        // Normal: enter 0.55 — вероятность 0.4 не подтверждает плач.
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        detector.PushFrame(CreateSilenceFrame());
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.False(detector.IsCryConfirmed);

        // VeryHigh: enter 0.35 — та же вероятность подтверждает плач.
        preset = AudioSensitivityPreset.VeryHigh;
        detector.PushFrame(CreateSilenceFrame());
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        detector.PushFrame(CreateSilenceFrame());
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.True(detector.IsCryConfirmed);

        // VeryLow: exit 0.55 — вероятность 0.4 ниже порога выхода, подтверждение снимается.
        preset = AudioSensitivityPreset.VeryLow;
        detector.PushFrame(CreateSilenceFrame());
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.False(detector.IsCryConfirmed);
    }

    [Fact]
    public async Task CryAiEnabled_false_не_вызывает_инференс_и_IsReady_false()
    {
        var classifier = new FakeCryClassifier();
        var settings = new FakeCrySettings { CryAiEnabled = false };
        var time = new ManualTimeProvider();
        await using var detector = CreateDetector(classifier, settings, time);
        PushWindow(detector);

        await detector.AnalyzeOnceAsync(CancellationToken.None);

        Assert.Equal(0, classifier.CallCount);
        Assert.False(detector.IsReady);
        Assert.False(detector.IsCryConfirmed);
    }

    [Fact]
    public async Task Ошибка_классификатора_снимает_доступность_и_повтор_через_5_секунд()
    {
        var classifier = new FakeCryClassifier();
        classifier.Enqueue(Result<float>.Failure(new Error("audio.cry.inference_failed", "Ошибка инференса.")));
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        await using var detector = CreateDetector(classifier, settings, time);
        PushWindow(detector);

        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.Equal(1, classifier.CallCount);
        Assert.False(detector.IsAvailable);

        // До истечения 5 с повтор не выполняется.
        time.Advance(TimeSpan.FromSeconds(4));
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.Equal(1, classifier.CallCount);

        // Через 5 с — повтор и восстановление доступности после успеха.
        time.Advance(TimeSpan.FromSeconds(1));
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.Equal(2, classifier.CallCount);
        Assert.True(detector.IsAvailable);
    }

    [Fact]
    public async Task Повторный_анализ_без_новых_кадров_не_вызывает_классификатор()
    {
        var classifier = new FakeCryClassifier();
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        await using var detector = CreateDetector(classifier, settings, time);
        PushWindow(detector);

        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.Equal(1, classifier.CallCount);

        // Цикл анализа по таймеру без новых кадров не должен повторять инференс (антинагрузка).
        for (var index = 0; index < 5; index++)
        {
            await detector.AnalyzeOnceAsync(CancellationToken.None);
        }

        Assert.Equal(1, classifier.CallCount);
    }

    [Fact]
    public async Task Повторный_анализ_с_неизменным_содержимым_окна_не_вызывает_классификатор()
    {
        var classifier = new FakeCryClassifier();
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        await using var detector = CreateDetector(classifier, settings, time);
        var silence = new byte[FrameBytes];
        for (var index = 0; index < FramesForWindow; index++)
        {
            detector.PushFrame(silence);
        }

        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.Equal(1, classifier.CallCount);

        // Steady-state Child: каждый кадр тишины двигает кольцевой буфер, но содержимое окна
        // то же самое. Инференс не должен запускаться на неизменённом по содержимому окне.
        detector.PushFrame(silence);
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        detector.PushFrame(silence);
        await detector.AnalyzeOnceAsync(CancellationToken.None);

        Assert.Equal(1, classifier.CallCount);
    }

    [Fact]
    public async Task После_повторного_включения_ИИ_окно_переоценивается_без_новых_кадров()
    {
        var classifier = new FakeCryClassifier();
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        await using var detector = CreateDetector(classifier, settings, time);
        PushWindow(detector);

        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.Equal(1, classifier.CallCount);

        // ИИ выключен: детектор сбрасывает подтверждение и запоминает, что окно больше не
        // является оценённым. Включение без новых кадров должно заново запустить инференс.
        settings.CryAiEnabled = false;
        await detector.AnalyzeOnceAsync(CancellationToken.None);

        settings.CryAiEnabled = true;
        await detector.AnalyzeOnceAsync(CancellationToken.None);

        Assert.Equal(2, classifier.CallCount);
    }

    [Fact]
    public async Task Новые_кадры_после_паузы_снова_запускают_инференс()
    {
        var classifier = new FakeCryClassifier();
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        await using var detector = CreateDetector(classifier, settings, time);
        PushWindow(detector);

        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.Equal(1, classifier.CallCount);

        // Повтор без новых кадров не вызывает классификатор.
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.Equal(1, classifier.CallCount);

        // Новый кадр с другим содержимым меняет окно — инференс запускается снова.
        detector.PushFrame(CreateSilenceFrame());
        await detector.AnalyzeOnceAsync(CancellationToken.None);

        Assert.Equal(2, classifier.CallCount);
    }

    [Fact]
    public async Task После_ошибки_инференса_повтор_по_таймауту_выполняется_без_новых_кадров()
    {
        var classifier = new FakeCryClassifier();
        classifier.Enqueue(Result<float>.Failure(new Error("audio.cry.inference_failed", "Ошибка инференса.")));
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        await using var detector = CreateDetector(classifier, settings, time);
        PushWindow(detector);

        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.Equal(1, classifier.CallCount);
        Assert.False(detector.IsAvailable);

        // До конца кулдауна повтор не выполняется.
        time.Advance(TimeSpan.FromSeconds(4));
        await detector.AnalyzeOnceAsync(CancellationToken.None);
        Assert.Equal(1, classifier.CallCount);

        // Сдвиг времени за лимит кулдауна — инференс без новых кадров снова запускается.
        time.Advance(TimeSpan.FromSeconds(2));
        await detector.AnalyzeOnceAsync(CancellationToken.None);

        Assert.Equal(2, classifier.CallCount);
    }

    [Fact]
    public async Task Исключение_классификатора_не_пробрасывается_наружу()
    {
        var classifier = new ThrowingCryClassifier();
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        await using var detector = CreateDetector(classifier, settings, time);
        PushWindow(detector);

        await detector.AnalyzeOnceAsync(CancellationToken.None);

        Assert.False(detector.IsAvailable);
        Assert.Equal(1, classifier.CallCount);
    }

    [Fact]
    public async Task Фоновый_цикл_анализирует_окно_по_таймеру_и_завершается_StopAsync()
    {
        var classifier = new FakeCryClassifier();
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        var detector = CreateDetector(classifier, settings, time, interval: TimeSpan.FromMilliseconds(200));
        PushWindow(detector);

        await detector.StartAsync(CancellationToken.None);
        Assert.Equal(0, classifier.CallCount);

        for (var attempt = 0; attempt < 50 && classifier.CallCount < 1; attempt++)
        {
            time.Advance(TimeSpan.FromMilliseconds(200));
            await Task.Delay(10);
        }

        Assert.True(classifier.CallCount >= 1, "фоновый инференс по таймеру");

        for (var attempt = 0; attempt < 50 && classifier.CallCount < 2; attempt++)
        {
            // Свежие кадры между таймерами: цикл анализирует обновлённое по содержимому окно,
            // а не застывшее.
            detector.PushFrame(CreateSilenceFrame());
            time.Advance(TimeSpan.FromMilliseconds(200));
            await Task.Delay(10);
        }

        Assert.True(classifier.CallCount >= 2, "второй фоновый инференс");

        await detector.StopAsync();
        var callsAfterStop = classifier.CallCount;
        time.Advance(TimeSpan.FromSeconds(2));
        await Task.Delay(20);
        Assert.Equal(callsAfterStop, classifier.CallCount);

        await detector.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_останавливает_фоновый_цикл_и_не_освобождает_классификатор()
    {
        var classifier = new FakeCryClassifier();
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();
        var detector = CreateDetector(classifier, settings, time);
        PushWindow(detector);
        await detector.StartAsync(CancellationToken.None);

        await detector.DisposeAsync();

        Assert.Equal(0, classifier.DisposeCalls);
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(0, classifier.CallCount);
    }

    [Fact]
    public async Task Конструктор_валидирует_аргументы()
    {
        var classifier = new FakeCryClassifier();
        var settings = new FakeCrySettings();
        var time = new ManualTimeProvider();

        Assert.Throws<ArgumentNullException>(() => new CryDetector(null!, settings, () => AudioSensitivityPreset.Normal, time));
        Assert.Throws<ArgumentNullException>(() => new CryDetector(classifier, null!, () => AudioSensitivityPreset.Normal, time));
        Assert.Throws<ArgumentNullException>(() => new CryDetector(classifier, settings, null!, time));
        Assert.Throws<ArgumentNullException>(() => new CryDetector(classifier, settings, () => AudioSensitivityPreset.Normal, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CryDetector(classifier, settings, () => AudioSensitivityPreset.Normal, time, TimeSpan.Zero));
    }

    private sealed class ThrowingCryClassifier : ICryClassifier
    {
        public bool IsAvailable => true;

        public int CallCount { get; private set; }

        public Result<float> ClassifyCry(ReadOnlySpan<float> samples16k)
        {
            CallCount++;
            throw new InvalidOperationException("Onnx failure.");
        }

        public void Dispose()
        {
        }
    }
}
