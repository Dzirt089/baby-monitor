using System.Buffers.Binary;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Контракт чистого <see cref="ChildAudioProcessor"/>: усиление PCM по пресету чувствительности,
/// клиппинг к диапазону short, адаптивный шумовой подавитель с мягким коленом (soft-knee,
/// MinGain 0.03, плавные attack/release), смена настроек на лету и отказ на некорректный вход.
/// </summary>
public sealed class ChildAudioProcessorTests
{
    private static readonly int FrameBytes = AudioFormat.Default.Frame20MsBytes;

    [Fact]
    public void ProcessFrame_Normal_без_автокалибровки_оставляет_кадр_без_изменений()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: false);
        var original = CreateMixedFrame();
        var frame = original.ToArray();

        processor.ProcessFrame(frame);

        Assert.Equal(original, frame);
    }

    [Theory]
    [InlineData(AudioSensitivityPreset.VeryLow, 0.5d)]
    [InlineData(AudioSensitivityPreset.Low, 0.7071067811865476d)]
    [InlineData(AudioSensitivityPreset.Normal, 1.0d)]
    [InlineData(AudioSensitivityPreset.High, 1.4142135623730951d)]
    [InlineData(AudioSensitivityPreset.VeryHigh, 2.0d)]
    public void ProcessFrame_усиливает_кадр_по_пресету_чувствительности(
        AudioSensitivityPreset preset,
        double expectedGain)
    {
        var processor = CreateProcessor(preset, autoCalibrate: false);
        var frame = CreateConstantFrame(1000);

        processor.ProcessFrame(frame);

        AssertAllSamplesInRange(frame, 1000d * expectedGain, tolerance: 2d);
    }

    [Theory]
    [InlineData((short)20000, short.MaxValue)]
    [InlineData((short)-20000, short.MinValue)]
    [InlineData((short)17000, short.MaxValue)]
    [InlineData((short)-17000, short.MinValue)]
    public void ProcessFrame_VeryHigh_клиппирует_к_границам_short(short amplitude, short expected)
    {
        var processor = CreateProcessor(AudioSensitivityPreset.VeryHigh, autoCalibrate: false);
        var frame = CreateConstantFrame(amplitude);

        processor.ProcessFrame(frame);

        AssertAllSamplesEqual(frame, expected);
    }

    [Fact]
    public void ProcessFrame_изменяет_переданный_буфер_на_месте()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.VeryHigh, autoCalibrate: false);
        var frame = CreateConstantFrame(1000);

        processor.ProcessFrame(frame.AsSpan());

        Assert.Equal((short)2000, ReadSample(frame, 0));
    }

    [Fact]
    public void ProcessFrame_в_диапазоне_без_клиппинга_усиливает_точное_значение()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.VeryHigh, autoCalibrate: false);
        var frame = CreateConstantFrame(16000);

        processor.ProcessFrame(frame);

        AssertAllSamplesEqual(frame, 32000);
    }

    [Fact]
    public void UpdateSettings_null_бросает_ArgumentNullException()
    {
        var processor = new ChildAudioProcessor();

        Assert.Throws<ArgumentNullException>(() => processor.UpdateSettings(null!));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(960)]
    [InlineData(1918)]
    [InlineData(1921)]
    [InlineData(1922)]
    public void ProcessFrame_неверная_длина_бросает_ArgumentException(int length)
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: false);
        var frame = new byte[length];

        Assert.Throws<ArgumentException>(() => processor.ProcessFrame(frame));
    }

    [Fact]
    public void ProcessFrame_пустой_буфер_бросает_ArgumentException()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: false);
        var empty = Array.Empty<byte>();

        Assert.Throws<ArgumentException>(() => processor.ProcessFrame(empty));
    }

    [Fact]
    public void Шумовой_подавитель_ослабляет_тихий_кадр_после_установки_фона()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: true);
        CalibrateBackground(processor, amplitude: 100, frames: 80);
        var probe = CreateConstantFrame(100);

        processor.ProcessFrame(probe);

        // Подавитель сводит стационарный тихий сигнал к MinGain 0.03: выход ≈ 3 при входе 100.
        AssertAllSamplesInRange(probe, 3d, tolerance: 1d);
    }

    [Fact]
    public void Адаптивный_гейт_пропускает_кадр_громче_фона_плюс_6_дБ()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: true);
        CalibrateBackground(processor, amplitude: 100, frames: 80);

        // Атака подавителя плавная, но уже первый громкий кадр не должен глушиться глубоко.
        var firstLoud = CreateConstantFrame(2000);
        processor.ProcessFrame(firstLoud);
        AssertAllSamplesInRange(firstLoud, 1224d, tolerance: 60d);

        for (var index = 0; index < 19; index++)
        {
            processor.ProcessFrame(CreateConstantFrame(2000));
        }

        var probe = CreateConstantFrame(2000);
        processor.ProcessFrame(probe);

        AssertAllSamplesInRange(probe, 2000d, tolerance: 20d);
    }

    [Fact]
    public void Серия_громких_кадров_не_поднимает_оценку_фона_и_не_ослабляется_гейтом()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: true);
        CalibrateBackground(processor, amplitude: 100, frames: 80);

        // 3277 ≈ −20 dBFS: громкие кадры не должны поднимать оценку фона и глушиться.
        // Плавная атака подавителя: огибающая растёт, но ни один кадр не глушится ниже 60%.
        var previousLevel = 0;
        for (var index = 0; index < 20; index++)
        {
            var loudFrame = CreateConstantFrame(3277);
            processor.ProcessFrame(loudFrame);
            var level = ReadSample(loudFrame, 0);
            Assert.True(level >= previousLevel, "Огибающая подавителя не должна падать на серии громких кадров.");
            Assert.InRange(level, 1966, 3277 + 30);
            previousLevel = level;
        }

        // 260 ≈ −42 dBFS: выше исходного фона + 6 дБ и должен пройти без ослабления.
        var probe = CreateConstantFrame(260);
        processor.ProcessFrame(probe);

        AssertAllSamplesInRange(probe, 260d, tolerance: 30d);
    }

    [Fact]
    public void Оценка_фона_ограничена_сверху_минус_20_dBFS_и_полномасштабный_кадр_не_глушится()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: true);

        for (var index = 0; index < 2; index++)
        {
            var frame = CreateConstantFrame(short.MaxValue);
            processor.ProcessFrame(frame);

            // Инициализация первым кадром даёт 0 dBFS, clamp к −20 dBFS — порог гейта −14 dBFS;
            // полномасштабный звук выше порога и проходит без ослабления.
            AssertAllSamplesEqual(frame, short.MaxValue);
        }
    }

    [Fact]
    public void При_выключенном_AutoCalibrate_тихий_кадр_не_ослабляется_а_пресет_усиливает()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.VeryHigh, autoCalibrate: false);
        var frame = CreateConstantFrame(100);

        processor.ProcessFrame(frame);

        AssertAllSamplesInRange(frame, 200d, tolerance: 1d);
    }

    [Fact]
    public void UpdateSettings_на_лету_переключает_гейт_и_усиление()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: true);
        CalibrateBackground(processor, amplitude: 100, frames: 80);

        var gated = CreateConstantFrame(100);
        processor.ProcessFrame(gated);
        AssertAllSamplesInRange(gated, 3d, tolerance: 1d);

        processor.UpdateSettings(new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Normal, false, true));
        var ungated = CreateConstantFrame(100);
        processor.ProcessFrame(ungated);
        AssertAllSamplesInRange(ungated, 100d, tolerance: 1d);

        processor.UpdateSettings(new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.VeryHigh, false, true));
        var amplified = CreateConstantFrame(100);
        processor.ProcessFrame(amplified);
        AssertAllSamplesInRange(amplified, 200d, tolerance: 1d);
    }

    [Fact]
    public void UpdateSettings_на_лету_включает_адаптивный_гейт()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: false);
        var before = CreateConstantFrame(100);
        processor.ProcessFrame(before);
        AssertAllSamplesInRange(before, 100d, tolerance: 1d);

        processor.UpdateSettings(new AudioDetectionSettingsSnapshot(AudioSensitivityPreset.Normal, true, true));
        // После включения оценка фона и сглаживание подавителя устанавливаются за несколько кадров.
        for (var index = 0; index < 80; index++)
        {
            var warmup = CreateConstantFrame(100);
            processor.ProcessFrame(warmup);
        }

        var probe = CreateConstantFrame(100);
        processor.ProcessFrame(probe);

        AssertAllSamplesInRange(probe, 3d, tolerance: 1d);
    }

    [Fact]
    public void Адаптивный_гейт_и_усиление_VeryHigh_применяются_вместе()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.VeryHigh, autoCalibrate: true);
        CalibrateBackground(processor, amplitude: 100, frames: 80);

        var quiet = CreateConstantFrame(100);
        processor.ProcessFrame(quiet);
        // 100 × VeryHigh(2.0) × MinGain(0.03) = 6.
        AssertAllSamplesInRange(quiet, 6d, tolerance: 1d);

        for (var index = 0; index < 20; index++)
        {
            processor.ProcessFrame(CreateConstantFrame(2000));
        }

        var loud = CreateConstantFrame(2000);
        processor.ProcessFrame(loud);
        AssertAllSamplesInRange(loud, 4000d, tolerance: 40d);
    }

    [Fact]
    public void Первый_громкий_кадр_не_глушит_последующий_плач_громче_минус_30_dBFS()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: true);
        processor.ProcessFrame(CreateConstantFrame(20000));

        // 2000 ≈ −24.3 dBFS: выше потолка гейта −30 dBFS, плач не должен ослабляться.
        var cry = CreateConstantFrame(2000);
        processor.ProcessFrame(cry);

        AssertAllSamplesInRange(cry, 2000d, tolerance: 1d);
    }

    [Fact]
    public void После_громкого_старта_оценка_фона_быстро_снижается_на_тихих_кадрах()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: true);
        processor.ProcessFrame(CreateConstantFrame(20000));
        CalibrateBackground(processor, amplitude: 100, frames: 80);

        var quiet = CreateConstantFrame(100);
        processor.ProcessFrame(quiet);
        AssertAllSamplesInRange(quiet, 3d, tolerance: 1d);

        for (var index = 0; index < 20; index++)
        {
            processor.ProcessFrame(CreateConstantFrame(2000));
        }

        var cry = CreateConstantFrame(2000);
        processor.ProcessFrame(cry);
        AssertAllSamplesInRange(cry, 2000d, tolerance: 20d);
    }

    private static ChildAudioProcessor CreateProcessor(AudioSensitivityPreset preset, bool autoCalibrate)
    {
        var processor = new ChildAudioProcessor();
        processor.UpdateSettings(new AudioDetectionSettingsSnapshot(preset, autoCalibrate, true));
        return processor;
    }

    private static void CalibrateBackground(ChildAudioProcessor processor, short amplitude, int frames = 10)
    {
        for (var index = 0; index < frames; index++)
        {
            var frame = CreateConstantFrame(amplitude);
            processor.ProcessFrame(frame);
        }
    }

    private static byte[] CreateConstantFrame(short amplitude)
    {
        var frame = new byte[FrameBytes];
        for (var offset = 0; offset < frame.Length; offset += sizeof(short))
        {
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(offset, sizeof(short)), amplitude);
        }

        return frame;
    }

    private static byte[] CreateMixedFrame()
    {
        short[] pattern = [1000, -1000, 2000, -2000, 0, short.MaxValue, short.MinValue];
        var frame = new byte[FrameBytes];
        var sampleCount = frame.Length / sizeof(short);
        for (var index = 0; index < sampleCount; index++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(
                frame.AsSpan(index * sizeof(short), sizeof(short)),
                pattern[index % pattern.Length]);
        }

        return frame;
    }

    private static short ReadSample(byte[] frame, int index) =>
        BinaryPrimitives.ReadInt16LittleEndian(frame.AsSpan(index * sizeof(short), sizeof(short)));

    private static void AssertAllSamplesInRange(byte[] frame, double expected, double tolerance)
    {
        var sampleCount = frame.Length / sizeof(short);
        for (var index = 0; index < sampleCount; index++)
        {
            var actual = ReadSample(frame, index);
            Assert.InRange((double)actual, expected - tolerance, expected + tolerance);
        }
    }

    private static void AssertAllSamplesEqual(byte[] frame, short expected)
    {
        var sampleCount = frame.Length / sizeof(short);
        for (var index = 0; index < sampleCount; index++)
        {
            Assert.Equal(expected, ReadSample(frame, index));
        }
    }
}
