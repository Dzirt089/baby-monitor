using System.Buffers.Binary;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Ресемплер окна 48 кГц → 16 кГц для нейроклассификатора плача (D14): линейно-фазовый FIR
/// фильтр нижних частот с окном Блэкмана и децимацией 3:1. Окно входа — ровно
/// <see cref="WindowSamples48k"/> сэмплов PCM16 mono 48 кГц (0.975 с), выход —
/// <see cref="WindowSamples16k"/> сэмплов float32 в диапазоне −1…1.
/// </summary>
/// <remarks>
/// <para>
/// Коэффициенты: <c>N = 65</c> отводов, частота среза <c>fc = 7 000 Гц</c>, окно Блэкмана
/// (<c>w[k] = 0.42 − 0.5·cos(2πk/(N−1)) + 0.08·cos(4πk/(N−1))</c>), нормировка на единичный
/// коэффициент передачи на постоянном токе (<c>Σh = 1</c>). Это даёт полосу пропускания
/// ~0–5 кГц с неравномерностью менее 0.1 дБ и подавление ≥ 70 дБ в полосе задерживания
/// (выше ~9 кГц), поэтому тон 20 кГц перед децимацией подавляется более чем на 40 дБ и не
/// сворачивается (алиасинг) в речевую полосу 0–8 кГц.
/// </para>
/// <para>
/// Выходной сэмпл <c>n</c> соответствует входному отсчёту <c>3n</c>:
/// <c>y[n] = Σ h[k] · x[3n + k − (N−1)/2]</c>, вне окна <c>x = 0</c>. На краях окна (первые и
/// последние ~10 выходных сэмплов, менее 1 мс из 975 мс) действует переходной процесс фильтра.
/// Выход ограничивается диапазоном [−1, 1] на случай перерегулирования фильтра.
/// </para>
/// </remarks>
public static class Pcm48kTo16kResampler
{
    /// <summary>Число сэмплов входного окна 48 кГц (0.975 с).</summary>
    public const int WindowSamples48k = 46_800;

    /// <summary>Число сэмплов выходного окна 16 кГц (0.975 с).</summary>
    public const int WindowSamples16k = 15_600;

    private const int DecimationFactor = 3;

    /// <summary>Число отводов FIR-фильтра (нечётное — целая центр-задержка).</summary>
    private const int FirTaps = 65;

    /// <summary>Частота среза FIR-фильтра, Гц (на входной частоте 48 кГц).</summary>
    private const double CutoffHz = 7_000d;

    private const double InputSampleRate = 48_000d;
    private const double FullScale = 32_768d;
    private const int CenterTap = (FirTaps - 1) / 2;

    private static readonly double[] Coefficients = CreateLowPassCoefficients();

    /// <summary>
    /// Ресэмплирует окно 48 кГц в окно 16 кГц с антиалиасинговым FIR-фильтром и децимацией 3:1.
    /// </summary>
    /// <param name="pcm48k">Ровно <see cref="WindowSamples48k"/> сэмплов PCM16 mono little-endian 48 кГц.</param>
    /// <returns>Массив из <see cref="WindowSamples16k"/> сэмплов float32 в диапазоне −1…1.</returns>
    /// <exception cref="ArgumentException">Длина входа не равна <see cref="WindowSamples48k"/>.</exception>
    public static float[] ResampleWindow(ReadOnlySpan<short> pcm48k)
    {
        if (pcm48k.Length != WindowSamples48k)
        {
            throw new ArgumentException(
                $"Ожидалось ровно {WindowSamples48k} сэмплов 48 кГц, получено {pcm48k.Length}.",
                nameof(pcm48k));
        }

        var output = new float[WindowSamples16k];
        var taps = Coefficients;
        for (var outputIndex = 0; outputIndex < WindowSamples16k; outputIndex++)
        {
            var center = outputIndex * DecimationFactor;
            var sum = 0d;
            // k — индекс отвода; входной отсчёт с центром в center: x[center + k - CenterTap].
            var firstInput = center - CenterTap;
            var kStart = firstInput < 0 ? -firstInput : 0;
            var kEnd = Math.Min(FirTaps, WindowSamples48k - firstInput);
            for (var k = kStart; k < kEnd; k++)
            {
                sum += taps[k] * pcm48k[firstInput + k];
            }

            var sample = (float)(sum / FullScale);
            if (sample > 1f)
            {
                sample = 1f;
            }
            else if (sample < -1f)
            {
                sample = -1f;
            }

            output[outputIndex] = sample;
        }

        return output;
    }

    /// <summary>
    /// Ресэмплирует PCM16 little-endian байты 48 кГц (ровно окно) в окно float32 16 кГц.
    /// </summary>
    /// <param name="pcm48kBytes">Ровно <see cref="WindowSamples48k"/> × 2 байта PCM16 mono little-endian.</param>
    /// <returns>Массив из <see cref="WindowSamples16k"/> сэмплов float32 в диапазоне −1…1.</returns>
    /// <exception cref="ArgumentException">Длина байтов не совпадает с окном.</exception>
    public static float[] ResampleWindow(ReadOnlySpan<byte> pcm48kBytes)
    {
        if (pcm48kBytes.Length != WindowSamples48k * sizeof(short))
        {
            throw new ArgumentException(
                $"Ожидалось ровно {WindowSamples48k * sizeof(short)} байт PCM16 48 кГц, получено {pcm48kBytes.Length}.",
                nameof(pcm48kBytes));
        }

        var samples = new short[WindowSamples48k];
        for (var index = 0; index < WindowSamples48k; index++)
        {
            samples[index] = BinaryPrimitives.ReadInt16LittleEndian(pcm48kBytes[(index * sizeof(short))..]);
        }

        return ResampleWindow(samples.AsSpan());
    }

    private static double[] CreateLowPassCoefficients()
    {
        var coefficients = new double[FirTaps];
        var normalizedCutoff = 2d * CutoffHz / InputSampleRate;
        var center = (FirTaps - 1) / 2;
        var sum = 0d;
        for (var index = 0; index < FirTaps; index++)
        {
            var offset = index - center;
            var sinc = offset == 0
                ? normalizedCutoff
                : Math.Sin(Math.PI * normalizedCutoff * offset) / (Math.PI * offset);
            var window = 0.42d
                - (0.5d * Math.Cos(2d * Math.PI * index / (FirTaps - 1)))
                + (0.08d * Math.Cos(4d * Math.PI * index / (FirTaps - 1)));
            coefficients[index] = sinc * window;
            sum += coefficients[index];
        }

        for (var index = 0; index < FirTaps; index++)
        {
            coefficients[index] /= sum;
        }

        return coefficients;
    }
}
