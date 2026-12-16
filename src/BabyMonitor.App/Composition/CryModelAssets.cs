using System.Security.Cryptography;
using Android.Content.Res;
using BabyMonitor.Infrastructure.Audio;

namespace BabyMonitor.App.Composition;

/// <summary>
/// Загрузка оффлайн-модели классификатора плача (D14) из вшитых APK asset-ов: байты модели и
/// карта меток читаются один раз из локального <see cref="AssetManager"/> в память, проверяются
/// по SHA-256 и больше не запрашиваются. Сетевых загрузок, аккаунта и облака нет — классификатор
/// работает в авиарежиме и без Wi‑Fi. Аудио не пишется на диск и не логируется.
/// </summary>
internal static class CryModelAssets
{
    /// <summary>Имя asset-файла INT8-модели YAMNet в APK.</summary>
    public const string ModelAssetName = "cry_yamnet_int8.onnx";

    /// <summary>Имя asset-файла карты меток AudioSet (521 строка в порядке выходов модели).</summary>
    public const string LabelsAssetName = "cry_labels.txt";

    /// <summary>Ожидаемый SHA-256 asset-файла модели (hex, нижний регистр).</summary>
    public const string ModelSha256 = "dfd1982cc29ca31248493185f070b096aa3e913e2f1b2fd3bbd99758b7c399d0";

    /// <summary>Ожидаемый SHA-256 asset-файла меток (hex, нижний регистр).</summary>
    public const string LabelsSha256 = "8e1267a120c1932b7273c0d0e0c5529edbb9a35512b437b1c8982baa59047051";

    /// <summary>Имя входного тензора модели (сырой waveform float32).</summary>
    public const string InputName = "waveform";

    /// <summary>Имя выходного тензора с вероятностями 521 класса AudioSet.</summary>
    public const string OutputName = "output_0";

    /// <summary>Метка класса плача в карте меток AudioSet.</summary>
    public const string CryLabel = "Baby cry, infant cry";

    /// <summary>Число классов AudioSet в выходе YAMNet.</summary>
    public const int ExpectedClassCount = 521;

    /// <summary>
    /// Читает модель и метки из APK asset-ов, проверяет SHA-256 и строит контракт модели с
    /// индексом класса плача из карты меток (индекс не захардкожен).
    /// </summary>
    /// <param name="assets">AssetManager приложения (локальные вшитые файлы).</param>
    /// <returns>Байты модели и контракт для <see cref="OnnxCryClassifier"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="assets"/> равен null.</exception>
    /// <exception cref="InvalidOperationException">Asset отсутствует, повреждён или не совпадает с контрактом.</exception>
    public static (byte[] ModelBytes, OnnxCryModelContract Contract) Load(AssetManager assets)
    {
        ArgumentNullException.ThrowIfNull(assets);

        var modelBytes = ReadAndVerify(assets, ModelAssetName, ModelSha256);
        var labelsBytes = ReadAndVerify(assets, LabelsAssetName, LabelsSha256);
        var labels = ParseLabels(labelsBytes);
        var cryClassIndex = Array.FindIndex(
            labels,
            label => string.Equals(label, CryLabel, StringComparison.Ordinal));
        if (cryClassIndex < 0)
        {
            throw new InvalidOperationException($"В карте меток модели нет класса '{CryLabel}'.");
        }

        var contract = new OnnxCryModelContract(InputName, OutputName, cryClassIndex);
        return (modelBytes, contract);
    }

    private static byte[] ReadAndVerify(AssetManager assets, string assetName, string expectedSha256)
    {
        byte[] bytes;
        using (var stream = assets.Open(assetName))
        using (var buffer = new MemoryStream())
        {
            stream.CopyTo(buffer);
            bytes = buffer.ToArray();
        }

        var actualHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!string.Equals(actualHash, expectedSha256, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Asset '{assetName}' не совпадает с ожидаемым SHA-256.");
        }

        return bytes;
    }

    private static string[] ParseLabels(byte[] labelsBytes)
    {
        var text = System.Text.Encoding.UTF8.GetString(labelsBytes);
        var labels = text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToArray();
        if (labels.Length != ExpectedClassCount)
        {
            throw new InvalidOperationException(
                $"Карта меток должна содержать {ExpectedClassCount} классов, найдено {labels.Length}.");
        }

        return labels;
    }
}
