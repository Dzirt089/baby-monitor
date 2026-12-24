using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Results;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace BabyMonitor.Infrastructure.Audio;

/// <summary>
/// Контракт оффлайн-модели классификатора плача (D14): имена входного и выходного тензоров,
/// индекс класса плача в карте меток (не захардкожен — берётся из <c>cry_labels.txt</c>) и
/// длина входного окна 16 кГц (0.975 с = 15 600 сэмплов float32).
/// </summary>
/// <param name="InputName">Имя входного тензора модели (для YAMNet ONNX — <c>waveform</c>).</param>
/// <param name="OutputName">Имя выходного тензора с вероятностями классов (для YAMNet — <c>output_0</c>).</param>
/// <param name="CryClassIndex">Индекс класса «Baby cry, infant cry» в выходном тензоре.</param>
/// <param name="WindowSamples">Длина входного окна в сэмплах 16 кГц (по умолчанию 15 600).</param>
public sealed record OnnxCryModelContract(
    string InputName,
    string OutputName,
    int CryClassIndex,
    int WindowSamples = 15_600);

/// <summary>
/// Локальный ONNX-классификатор плача (D14): загружает модель из байтов (asset уже в памяти —
/// сеть не используется), выполняет инференс на окне 15 600 сэмплов 16 кГц float32 и возвращает
/// максимальную по кадрам вероятность класса плача 0…1. Модель и сессия освобождаются в
/// <see cref="Dispose"/>; аудиоданные и пути не логируются.
/// </summary>
public sealed class OnnxCryClassifier : ICryClassifier
{
    private readonly object _sync = new();
    private readonly InferenceSession _session;
    private readonly OnnxCryModelContract _contract;
    private readonly int _classCount;
    private bool _disposed;

    /// <summary>
    /// Создаёт классификатор из байтов ONNX-модели и контракта.
    /// </summary>
    /// <param name="modelBytes">Байты ONNX-модели (без сетевых загрузок).</param>
    /// <param name="contract">Контракт входов/выходов модели; имена должны совпадать с моделью.</param>
    /// <exception cref="ArgumentNullException"><paramref name="modelBytes"/> или <paramref name="contract"/> равны null.</exception>
    /// <exception cref="ArgumentException">Модель пуста или имена контракта пусты.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Индекс класса или размер окна вне допустимого диапазона.</exception>
    /// <exception cref="InvalidOperationException">Контракт не совпадает с реальной моделью.</exception>
    public OnnxCryClassifier(byte[] modelBytes, OnnxCryModelContract contract)
    {
        ArgumentNullException.ThrowIfNull(modelBytes);
        ArgumentNullException.ThrowIfNull(contract);
        if (modelBytes.Length == 0)
        {
            throw new ArgumentException("Модель ONNX пуста.", nameof(modelBytes));
        }

        if (string.IsNullOrWhiteSpace(contract.InputName))
        {
            throw new ArgumentException("Имя входа модели не задано.", nameof(contract));
        }

        if (string.IsNullOrWhiteSpace(contract.OutputName))
        {
            throw new ArgumentException("Имя выхода модели не задано.", nameof(contract));
        }

        if (contract.CryClassIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(contract), contract.CryClassIndex, "Индекс класса плача не может быть отрицательным.");
        }

        if (contract.WindowSamples <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(contract), contract.WindowSamples, "Размер окна должен быть больше нуля.");
        }

        _contract = contract;
        var options = new SessionOptions
        {
            // Один поток на инференс: детектор работает раз в 200 мс и не должен конкурировать
            // за ядра с аудио-циклом 20 мс и экономить батарею в ночном режиме.
            IntraOpNumThreads = 1,
            InterOpNumThreads = 1,
        };
        try
        {
            _session = new InferenceSession(modelBytes, options);
        }
        catch
        {
            options.Dispose();
            throw;
        }

        try
        {
            _classCount = ValidateModel(_session, contract);
        }
        catch
        {
            _session.Dispose();
            options.Dispose();
            throw;
        }

        options.Dispose();
    }

    /// <inheritdoc />
    public bool IsAvailable
    {
        get
        {
            lock (_sync)
            {
                return !_disposed;
            }
        }
    }

    /// <inheritdoc />
    public Result<float> ClassifyCry(ReadOnlySpan<float> samples16k)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(_contract.WindowSamples);

        if (samples16k.Length != _contract.WindowSamples)
        {
            return Failure(CryClassifierErrorCodes.InvalidInput, "Окно классификатора плача имеет неверную длину.");
        }

        for (var index = 0; index < samples16k.Length; index++)
        {
            if (!float.IsFinite(samples16k[index]))
            {
                return Failure(CryClassifierErrorCodes.InvalidInput, "В окне классификатора плача обнаружены нечисловые сэмплы.");
            }
        }

        lock (_sync)
        {
            if (_disposed)
            {
                return Failure(CryClassifierErrorCodes.ModelUnavailable, "Классификатор плача недоступен.");
            }

            try
            {
                var data = new float[samples16k.Length];
                samples16k.CopyTo(data);
                var input = new DenseTensor<float>(data, new[] { samples16k.Length });
                var inputs = new[] { NamedOnnxValue.CreateFromTensor(_contract.InputName, input) };
                using var results = _session.Run(inputs, new[] { _contract.OutputName });
                var output = results.FirstOrDefault(result => string.Equals(result.Name, _contract.OutputName, StringComparison.Ordinal));
                if (output is null)
                {
                    return Failure(CryClassifierErrorCodes.InferenceFailed, "Модель не вернула выход классификатора плача.");
                }

                var scores = output.AsEnumerable<float>().ToArray();
                if (scores.Length == 0 || _classCount <= 0 || scores.Length % _classCount != 0)
                {
                    return Failure(CryClassifierErrorCodes.InferenceFailed, "Модель вернула выход неожиданной формы.");
                }

                var frameCount = scores.Length / _classCount;
                var probability = 0f;
                for (var frame = 0; frame < frameCount; frame++)
                {
                    var score = scores[(frame * _classCount) + _contract.CryClassIndex];
                    if (score > probability)
                    {
                        probability = score;
                    }
                }

                if (!float.IsFinite(probability))
                {
                    return Failure(CryClassifierErrorCodes.InferenceFailed, "Модель вернула нечисловую вероятность.");
                }

                return Result<float>.Success(Math.Clamp(probability, 0f, 1f));
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Ошибка native-инференса не должна ронять аудио-сессию и не логирует аудио:
                // возвращаем безопасный typed-код, координатор переходит на DSP fallback.
                return Failure(CryClassifierErrorCodes.InferenceFailed, "Ошибка инференса классификатора плача.");
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _session.Dispose();
        }
    }

    private static int ValidateModel(InferenceSession session, OnnxCryModelContract contract)
    {
        if (!session.InputMetadata.TryGetValue(contract.InputName, out var inputMetadata))
        {
            throw new InvalidOperationException($"В модели нет входа '{contract.InputName}'.");
        }

        if (!session.OutputMetadata.TryGetValue(contract.OutputName, out var outputMetadata))
        {
            throw new InvalidOperationException($"В модели нет выхода '{contract.OutputName}'.");
        }

        if (!inputMetadata.IsTensor || !outputMetadata.IsTensor)
        {
            throw new InvalidOperationException("Вход и выход модели должны быть тензорами.");
        }

        ValidateInputDimensions(contract, inputMetadata.Dimensions);

        var outputDimensions = outputMetadata.Dimensions;
        if (outputDimensions.Length != 2 || outputDimensions[1] <= 0)
        {
            throw new InvalidOperationException("Выход модели должен иметь форму [кадры, классы].");
        }

        var classCount = outputDimensions[1];
        if (contract.CryClassIndex >= classCount)
        {
            throw new InvalidOperationException(
                $"Индекс класса плача {contract.CryClassIndex} вне числа классов модели ({classCount}).");
        }

        return classCount;
    }

    /// <summary>
    /// Сверяет форму входа модели с контрактом: допускается [сэмплы] или [1, сэмплы];
    /// динамическая размерность (-1/неположительная) совместима с <see cref="OnnxCryModelContract.WindowSamples"/>,
    /// фиксированная обязана совпадать. Выделено для поведенческой проверки без ONNX-ассета.
    /// </summary>
    internal static void ValidateInputDimensions(
        OnnxCryModelContract contract,
        IReadOnlyList<int> inputDimensions)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(inputDimensions);

        if (inputDimensions.Count is 0 or > 2)
        {
            throw new InvalidOperationException("Вход модели должен иметь форму [сэмплы] или [1, сэмплы].");
        }

        if (inputDimensions.Count == 2
            && inputDimensions[0] > 0
            && inputDimensions[0] != 1)
        {
            throw new InvalidOperationException("Первый размер входа модели должен быть равен 1.");
        }

        var inputWindowSamples = inputDimensions[^1];
        if (inputWindowSamples > 0 && inputWindowSamples != contract.WindowSamples)
        {
            throw new InvalidOperationException(
                $"Размер входа модели ({inputWindowSamples}) не совпадает с окном классификатора ({contract.WindowSamples}).");
        }
    }

    private static Result<float> Failure(string code, string message) =>
        Result<float>.Failure(new Error(code, message));
}
