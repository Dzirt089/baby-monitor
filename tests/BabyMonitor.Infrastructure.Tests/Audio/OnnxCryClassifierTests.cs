using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Infrastructure.Audio;

namespace BabyMonitor.Infrastructure.Tests.Audio;

/// <summary>
/// Тесты ONNX-классификатора плача на реальном вшитом asset из App/Assets: загрузка модели из
/// байтов, контракт входа/выхода, вероятность тишины и типизированные ошибки входа.
/// </summary>
public sealed class OnnxCryClassifierTests
{
    private const string ModelAssetPath = "src/BabyMonitor.App/Assets/cry_yamnet_int8.onnx";
    private const string LabelsAssetPath = "src/BabyMonitor.App/Assets/cry_labels.txt";
    private const string CryLabel = "Baby cry, infant cry";
    private const int ExpectedClasses = 521;
    private const int WindowSamples = 15_600;

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "BabyMonitor.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Корень репозитория с BabyMonitor.slnx не найден.");
    }

    private static byte[] LoadModelBytes() =>
        File.ReadAllBytes(Path.Combine(FindRepositoryRoot(), ModelAssetPath));

    private static string[] LoadLabels() =>
        File.ReadAllLines(Path.Combine(FindRepositoryRoot(), LabelsAssetPath));

    private static OnnxCryModelContract LoadContract()
    {
        var labels = LoadLabels();
        var cryIndex = Array.FindIndex(labels, label => string.Equals(label, CryLabel, StringComparison.Ordinal));
        Assert.True(cryIndex >= 0, $"В cry_labels.txt нет метки '{CryLabel}'.");
        return new OnnxCryModelContract("waveform", "output_0", cryIndex, WindowSamples);
    }

    [Fact]
    public void Контракт_модели_совпадает_с_реальным_asset_и_labels()
    {
        var labels = LoadLabels();
        Assert.Equal(ExpectedClasses, labels.Length);
        Assert.Equal(20, Array.FindIndex(labels, label => string.Equals(label, CryLabel, StringComparison.Ordinal)));

        var contract = LoadContract();
        using var classifier = new OnnxCryClassifier(LoadModelBytes(), contract);

        Assert.True(classifier.IsAvailable);
        Assert.Equal(20, contract.CryClassIndex);
        Assert.Equal(WindowSamples, contract.WindowSamples);
    }

    [Fact]
    public void Тишина_даёт_вероятность_плача_меньше_0_5()
    {
        var contract = LoadContract();
        using var classifier = new OnnxCryClassifier(LoadModelBytes(), contract);
        var silence = new float[WindowSamples];

        var result = classifier.ClassifyCry(silence);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.InRange(result.Value, 0f, 1f);
        Assert.True(result.Value < 0.5f, $"Ожидалось < 0.5 для тишины, фактически {result.Value}.");
    }

    [Fact]
    public void Тишина_возвращает_почти_ноль_для_класса_плача()
    {
        var contract = LoadContract();
        using var classifier = new OnnxCryClassifier(LoadModelBytes(), contract);

        var result = classifier.ClassifyCry(new float[WindowSamples]);

        Assert.True(result.IsSuccess);
        Assert.InRange(result.Value, 0f, 0.05f);
    }

    [Fact]
    public void Неверная_длина_окна_даёт_типизированную_ошибку_без_исключения()
    {
        var contract = LoadContract();
        using var classifier = new OnnxCryClassifier(LoadModelBytes(), contract);

        var result = classifier.ClassifyCry(new float[WindowSamples - 1]);

        Assert.False(result.IsSuccess);
        Assert.Equal(CryClassifierErrorCodes.InvalidInput, result.Error!.Code);
    }

    [Fact]
    public void После_Dispose_классификатор_недоступен_и_возвращает_ошибку()
    {
        var contract = LoadContract();
        var classifier = new OnnxCryClassifier(LoadModelBytes(), contract);

        classifier.Dispose();

        Assert.False(classifier.IsAvailable);
        var result = classifier.ClassifyCry(new float[WindowSamples]);
        Assert.False(result.IsSuccess);
        Assert.Equal(CryClassifierErrorCodes.ModelUnavailable, result.Error!.Code);
    }

    [Fact]
    public void Конструктор_валидирует_байты_и_контракт()
    {
        var contract = LoadContract();

        Assert.Throws<ArgumentNullException>(() => new OnnxCryClassifier(null!, contract));
        Assert.Throws<ArgumentException>(() => new OnnxCryClassifier(Array.Empty<byte>(), contract));
        Assert.Throws<ArgumentNullException>(() => new OnnxCryClassifier(LoadModelBytes(), null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnnxCryClassifier(
            LoadModelBytes(),
            new OnnxCryModelContract("waveform", "output_0", CryClassIndex: -1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OnnxCryClassifier(
            LoadModelBytes(),
            new OnnxCryModelContract("waveform", "output_0", CryClassIndex: 0, WindowSamples: 0)));
    }

    [Fact]
    public void Битые_байты_модели_бросают_исключение_загрузки()
    {
        var contract = LoadContract();
        var garbage = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };

        var exception = Assert.Throws<Microsoft.ML.OnnxRuntime.OnnxRuntimeException>(
            () => new OnnxCryClassifier(garbage, contract));

        Assert.Contains("[ErrorCode:InvalidProtobuf]", exception.Message, StringComparison.Ordinal);
        Assert.Contains("protobuf parsing failed", exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}
