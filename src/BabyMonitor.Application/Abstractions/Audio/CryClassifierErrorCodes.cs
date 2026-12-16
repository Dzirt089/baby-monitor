namespace BabyMonitor.Application.Abstractions.Audio;

/// <summary>
/// Стабильные коды ошибок нейроклассификатора плача (без аудиоданных, путей и PII).
/// </summary>
public static class CryClassifierErrorCodes
{
    /// <summary>Модель не загружена, классификатор освобождён или недоступен.</summary>
    public const string ModelUnavailable = "cry.model_unavailable";

    /// <summary>Вход не соответствует контракту модели (длина окна/нечисловые сэмплы).</summary>
    public const string InvalidInput = "cry.invalid_input";

    /// <summary>Ошибка ONNX-инференса; вызывающий код деградирует к DSP-fallback.</summary>
    public const string InferenceFailed = "cry.inference_failed";
}
