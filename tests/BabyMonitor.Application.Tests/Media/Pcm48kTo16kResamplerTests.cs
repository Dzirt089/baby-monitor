using BabyMonitor.Application.Media;

namespace BabyMonitor.Application.Tests.Media;

/// <summary>
/// Тесты ресемплера 48 кГц → 16 кГц: длина окна, сохранение тона в полосе пропускания,
/// подавление высокочастотного тона (антиалиасинг) и ограничение диапазона [-1, 1].
/// </summary>
public sealed class Pcm48kTo16kResamplerTests
{
    private const int InputRate = 48_000;
    private const int OutputRate = 16_000;
    private const int InputSamples = Pcm48kTo16kResampler.WindowSamples48k;
    private const int OutputSamples = Pcm48kTo16kResampler.WindowSamples16k;

    [Fact]
    public void Константы_окна_соответствуют_0_975_секунды()
    {
        Assert.Equal(46_800, Pcm48kTo16kResampler.WindowSamples48k);
        Assert.Equal(15_600, Pcm48kTo16kResampler.WindowSamples16k);
        Assert.Equal(InputSamples / 3, OutputSamples);
    }

    [Fact]
    public void ResampleWindow_возвращает_ровно_15_600_сэмплов()
    {
        var input = new short[InputSamples];
        var output = Pcm48kTo16kResampler.ResampleWindow(input);

        Assert.Equal(OutputSamples, output.Length);
    }

    [Fact]
    public void ResampleWindow_неверная_длина_входа_бросает_исключение()
    {
        Assert.Throws<ArgumentException>(() => Pcm48kTo16kResampler.ResampleWindow(new short[InputSamples - 1]));
        Assert.Throws<ArgumentException>(() => Pcm48kTo16kResampler.ResampleWindow(new short[InputSamples + 1]));
    }

    [Fact]
    public void Тон_1_кГц_сохраняет_частоту_и_амплитуду()
    {
        const double frequencyHz = 1_000d;
        const double amplitude = 16_000d;
        var input = CreateSine(frequencyHz, amplitude, InputSamples, InputRate);

        var output = Pcm48kTo16kResampler.ResampleWindow(input);

        Assert.Equal(OutputSamples, output.Length);
        var expectedAmplitude = amplitude / 32768d;
        var measuredAmplitude = MeasureRmsAmplitude(output, skip: 200);
        Assert.InRange(measuredAmplitude, expectedAmplitude * 0.97, expectedAmplitude * 1.03);

        // Частота: переходы через ноль в середине окна дают ~2*f*duration.
        const int skip = 200;
        var usableSeconds = (output.Length - (2 * skip)) / (double)OutputRate;
        var expectedCrossings = 2d * frequencyHz * usableSeconds;
        var zeroCrossings = CountZeroCrossings(output, skip);
        Assert.InRange(zeroCrossings, expectedCrossings - 20d, expectedCrossings + 20d);
    }

    [Fact]
    public void Тон_20_кГц_подавляется_не_менее_чем_на_40_дБ()
    {
        const double frequencyHz = 20_000d;
        const double amplitude = 16_000d;
        var input = CreateSine(frequencyHz, amplitude, InputSamples, InputRate);
        var inputRms = MeasureRmsAmplitude(input, skip: 0);
        var output = Pcm48kTo16kResampler.ResampleWindow(input);
        var outputRms = MeasureRmsAmplitude(output, skip: 200);

        var attenuationDb = 20d * Math.Log10(Math.Max(inputRms, 1e-12) / Math.Max(outputRms, 1e-12));
        Assert.True(
            attenuationDb >= 40d,
            $"Ожидалось подавление ≥ 40 дБ, фактически {attenuationDb:F1} дБ (вход RMS {inputRms:F4}, выход RMS {outputRms:F6}).");
    }

    [Fact]
    public void Тишина_даёт_нули_и_не_выходит_за_диапазон()
    {
        var output = Pcm48kTo16kResampler.ResampleWindow(new short[InputSamples]);

        Assert.All(output, sample => Assert.Equal(0f, sample));
        Assert.All(output, sample => Assert.InRange(sample, -1f, 1f));
    }

    [Theory]
    [InlineData(short.MaxValue)]
    [InlineData(short.MinValue)]
    public void Полномасштабный_вход_не_выходит_за_диапазон_минус_один_плюс_один(short value)
    {
        var input = new short[InputSamples];
        Array.Fill(input, value);

        var output = Pcm48kTo16kResampler.ResampleWindow(input);

        Assert.All(output, sample => Assert.InRange(sample, -1f, 1f));
        Assert.All(output, sample => Assert.True(float.IsFinite(sample)));
    }

    private static short[] CreateSine(double frequencyHz, double amplitude, int samples, int sampleRate)
    {
        var result = new short[samples];
        var omega = 2d * Math.PI * frequencyHz / sampleRate;
        for (var index = 0; index < samples; index++)
        {
            result[index] = (short)Math.Round(amplitude * Math.Sin(omega * index));
        }

        return result;
    }

    private static double MeasureRmsAmplitude(ReadOnlySpan<float> samples, int skip)
    {
        var usable = samples.Length - 2 * skip;
        var sum = 0d;
        for (var index = skip; index < skip + usable; index++)
        {
            sum += samples[index] * samples[index];
        }

        // Для синуса амплитуда = RMS * sqrt(2); на входе считаем по short-представлению.
        return Math.Sqrt(sum / usable) * Math.Sqrt(2d);
    }

    private static double MeasureRmsAmplitude(ReadOnlySpan<short> samples, int skip)
    {
        var usable = samples.Length - 2 * skip;
        var sum = 0d;
        for (var index = skip; index < skip + usable; index++)
        {
            sum += samples[index] * samples[index];
        }

        return Math.Sqrt(sum / usable) / 32768d * Math.Sqrt(2d);
    }

    private static int CountZeroCrossings(ReadOnlySpan<float> samples, int skip)
    {
        var crossings = 0;
        for (var index = skip + 1; index < samples.Length - skip; index++)
        {
            if ((samples[index - 1] < 0f && samples[index] >= 0f)
                || (samples[index - 1] >= 0f && samples[index] < 0f))
            {
                crossings++;
            }
        }

        return crossings;
    }
}
