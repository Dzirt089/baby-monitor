using BabyMonitor.Application.Results;

namespace BabyMonitor.Application.Abstractions.Audio;

/// <summary>
/// Порт on-device классификатора плача (D14): получает окно 16 кГц mono float32 в диапазоне
/// −1…1 (0.975 с, <see cref="Media.Pcm48kTo16kResampler.WindowSamples16k"/> сэмплов) и возвращает
/// вероятность класса «плач» 0…1. Реализация работает только локально, без сети и записи звука;
/// ошибка инференса — типизированный <see cref="Result{T}"/>, а не исключение наружу.
/// </summary>
public interface ICryClassifier : IDisposable
{
    /// <summary>true — модель загружена и классификатор готов к вызову.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Оценивает вероятность плача по окну 16 кГц mono float32.
    /// </summary>
    /// <param name="samples16k">Окно ровно 15 600 сэмплов 16 кГц в диапазоне −1…1.</param>
    /// <returns>Вероятность 0…1 либо типизированная ошибка без аудиоданных/PII.</returns>
    Result<float> ClassifyCry(ReadOnlySpan<float> samples16k);
}
