using System.Buffers.Binary;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// RED-тесты нового шумового подавителя <see cref="ChildAudioProcessor"/>:
/// стационарный тихий шум значительно ослабляется, громкий сигнал проходит без ослабления,
/// при выключенной автокалибровке подавления нет, переход от громкого кадра к тихому плавный,
/// а пресеты чувствительности работают вместе с подавителем без переполнения short.
/// </summary>
public sealed class ChildNoiseSuppressorTests
{
    private const int SampleRate = 48_000;
    private static readonly int FrameBytes = AudioFormat.Default.Frame20MsBytes;
    private const int FrameSamples = 960;

    [Fact]
    public void Шумовой_подавитель_ослабляет_стационарный_тихий_шум_значительно()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: true);
        const double amplitude = 300d;
        const double frequency = 1000d;
        long sample = 0;

        // Прогрев: 2 секунды стационарного тихого шума — оценка фона и сглаживание устанавливаются.
        for (var frameIndex = 0; frameIndex < 100; frameIndex++)
        {
            var frame = CreateSineFrame(amplitude, frequency, sample);
            sample += FrameSamples;
            processor.ProcessFrame(frame);
        }

        double inputEnergy = 0;
        double outputEnergy = 0;
        for (var frameIndex = 0; frameIndex < 20; frameIndex++)
        {
            var frame = CreateSineFrame(amplitude, frequency, sample);
            sample += FrameSamples;
            var original = frame.ToArray();
            processor.ProcessFrame(frame);
            inputEnergy += SumSquares(original);
            outputEnergy += SumSquares(frame);
        }

        var ratio = Math.Sqrt(outputEnergy / inputEnergy);
        Assert.True(
            ratio < 0.12,
            $"Стационарный тихий шум должен ослабляться (RMS выхода < 12% входа), факт: {ratio:P1}.");
    }

    [Fact]
    public void Шумовой_подавитель_пропускает_громкий_сигнал_без_ослабления()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: true);
        long sample = 0;
        for (var frameIndex = 0; frameIndex < 60; frameIndex++)
        {
            var frame = CreateSineFrame(300d, 1000d, sample);
            sample += FrameSamples;
            processor.ProcessFrame(frame);
        }

        // Громкий синус ~0.5 полной шкалы (16000/32768 ≈ 0.49): выше порога подавителя.
        for (var frameIndex = 0; frameIndex < 10; frameIndex++)
        {
            var frame = CreateSineFrame(16000d, 1000d, sample);
            sample += FrameSamples;
            processor.ProcessFrame(frame);
        }

        for (var frameIndex = 0; frameIndex < 3; frameIndex++)
        {
            var frame = CreateSineFrame(16000d, 1000d, sample);
            sample += FrameSamples;
            var original = frame.ToArray();
            processor.ProcessFrame(frame);
            AssertFramesClose(original, frame, expectedGain: 1d, tolerance: 2d);
        }
    }

    [Fact]
    public void При_выключенной_автокалибровке_подавления_нет_выход_равен_входу_умноженному_на_пресет()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.VeryHigh, autoCalibrate: false);
        long sample = 0;
        for (var frameIndex = 0; frameIndex < 30; frameIndex++)
        {
            var frame = CreateSineFrame(300d, 1000d, sample);
            sample += FrameSamples;
            var original = frame.ToArray();
            processor.ProcessFrame(frame);
            AssertFramesClose(original, frame, expectedGain: 2d, tolerance: 1d);
        }
    }

    [Fact]
    public void Переход_от_громкого_кадра_к_тихому_плавный_без_скачка_за_один_кадр()
    {
        var processor = CreateProcessor(AudioSensitivityPreset.Normal, autoCalibrate: true);
        long sample = 0;
        for (var frameIndex = 0; frameIndex < 100; frameIndex++)
        {
            var frame = CreateSineFrame(300d, 1000d, sample);
            sample += FrameSamples;
            processor.ProcessFrame(frame);
        }

        // Громкий кадр (плач) — подавитель открыт.
        var loud = CreateSineFrame(16000d, 1000d, sample);
        sample += FrameSamples;
        processor.ProcessFrame(loud);

        // Первый тихий кадр после громкого: ослабление не должно скакнуть к MinGain за один кадр.
        var firstQuiet = CreateSineFrame(300d, 1000d, sample);
        sample += FrameSamples;
        var firstQuietOriginal = firstQuiet.ToArray();
        processor.ProcessFrame(firstQuiet);
        var firstGain = Rms(firstQuiet) / Rms(firstQuietOriginal);
        Assert.True(
            firstGain > 0.35,
            $"Ослабление после громкого кадра должно нарастать плавно, факт gain={firstGain:F3}.");

        // За последующие кадры ослабление доходит до сильного подавления.
        double lastGain = 1d;
        for (var frameIndex = 0; frameIndex < 60; frameIndex++)
        {
            var quiet = CreateSineFrame(300d, 1000d, sample);
            sample += FrameSamples;
            var quietOriginal = quiet.ToArray();
            processor.ProcessFrame(quiet);
            lastGain = Rms(quiet) / Rms(quietOriginal);
        }

        Assert.True(
            lastGain < 0.12,
            $"Ослабление должно нарасти до MinGain, факт gain={lastGain:F3}.");
    }

    [Theory]
    [InlineData(AudioSensitivityPreset.VeryLow, 0.5d)]
    [InlineData(AudioSensitivityPreset.Low, 0.7071067811865476d)]
    [InlineData(AudioSensitivityPreset.Normal, 1.0d)]
    [InlineData(AudioSensitivityPreset.High, 1.4142135623730951d)]
    [InlineData(AudioSensitivityPreset.VeryHigh, 2.0d)]
    public void Пресеты_усиления_работают_с_подавителем_и_не_переполняют_short(
        AudioSensitivityPreset preset,
        double gain)
    {
        var processor = CreateProcessor(preset, autoCalibrate: true);
        long sample = 0;

        // Громкий синус (пик 20000): подавитель активен (AutoCalibrate=true), но громкий сигнал
        // выше порога проходит с усилением пресета и клиппингом к диапазону short.
        for (var frameIndex = 0; frameIndex < 15; frameIndex++)
        {
            var frame = CreateSineFrame(20000d, 1000d, sample);
            sample += FrameSamples;
            processor.ProcessFrame(frame);
        }

        var probe = CreateSineFrame(20000d, 1000d, sample);
        var original = probe.ToArray();
        processor.ProcessFrame(probe);

        var sampleCount = probe.Length / sizeof(short);
        for (var index = 0; index < sampleCount; index++)
        {
            var input = ReadSample(original, index);
            var expected = Math.Clamp(
                Math.Round(input * gain, MidpointRounding.AwayFromZero),
                short.MinValue,
                short.MaxValue);
            var actual = ReadSample(probe, index);
            Assert.InRange((double)actual, expected - 2d, expected + 2d);
        }
    }

    private static ChildAudioProcessor CreateProcessor(AudioSensitivityPreset preset, bool autoCalibrate)
    {
        var processor = new ChildAudioProcessor();
        processor.UpdateSettings(new AudioDetectionSettingsSnapshot(preset, autoCalibrate, true));
        return processor;
    }

    private static byte[] CreateSineFrame(double amplitude, double frequencyHz, long startSampleIndex)
    {
        var frame = new byte[FrameBytes];
        for (var index = 0; index < FrameSamples; index++)
        {
            var time = (startSampleIndex + index) / (double)SampleRate;
            var value = (short)Math.Round(amplitude * Math.Sin(2d * Math.PI * frequencyHz * time));
            BinaryPrimitives.WriteInt16LittleEndian(frame.AsSpan(index * sizeof(short), sizeof(short)), value);
        }

        return frame;
    }

    private static double SumSquares(byte[] frame)
    {
        var sum = 0d;
        var sampleCount = frame.Length / sizeof(short);
        for (var index = 0; index < sampleCount; index++)
        {
            var sample = ReadSample(frame, index);
            sum += (double)sample * sample;
        }

        return sum;
    }

    private static double Rms(byte[] frame) =>
        Math.Sqrt(SumSquares(frame) / (frame.Length / sizeof(short)));

    private static short ReadSample(byte[] frame, int index) =>
        BinaryPrimitives.ReadInt16LittleEndian(frame.AsSpan(index * sizeof(short), sizeof(short)));

    private static void AssertFramesClose(byte[] original, byte[] actual, double expectedGain, double tolerance)
    {
        var sampleCount = original.Length / sizeof(short);
        for (var index = 0; index < sampleCount; index++)
        {
            var input = ReadSample(original, index);
            var expected = Math.Clamp(
                Math.Round(input * expectedGain, MidpointRounding.AwayFromZero),
                short.MinValue,
                short.MaxValue);
            var value = ReadSample(actual, index);
            Assert.InRange((double)value, expected - tolerance, expected + tolerance);
        }
    }
}
