using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты оффлайн-модели плача (D14): asset вшит в APK, SHA-256 совпадает с константой
/// в CryModelAssets, карта меток содержит класс плача, а загрузка модели не использует сеть.
/// </summary>
public sealed class CryModelAssetTests
{
    private const string ModelAssetRelativePath = "src/BabyMonitor.App/Assets/cry_yamnet_int8.onnx";
    private const string LabelsAssetRelativePath = "src/BabyMonitor.App/Assets/cry_labels.txt";
    private const string CryModelAssetsSourcePath = "src/BabyMonitor.App/Composition/CryModelAssets.cs";
    private const string MediaSessionFactorySourcePath = "src/BabyMonitor.App/Composition/MediaSessionFactory.cs";
    private const string OnnxClassifierSourcePath = "src/BabyMonitor.Infrastructure/Audio/OnnxCryClassifier.cs";
    private const string CryLabel = "Baby cry, infant cry";
    private const int ExpectedClassCount = 521;
    private const int ExpectedCryClassIndex = 20;

    private static readonly string[] NetworkTokens =
    [
        "HttpClient",
        "HttpRequest",
        "WebClient",
        "WebRequest",
        "Socket",
        "Dns.",
        "http://",
        "https://",
    ];

    [Fact]
    public void Модель_лежит_в_Assets_и_имеет_ожидаемый_размер()
    {
        var modelPath = ArchitectureTestSupport.GetPathFromRoot(ModelAssetRelativePath);
        Assert.True(File.Exists(modelPath), $"Нет asset модели: {modelPath}.");

        var modelBytes = File.ReadAllBytes(modelPath);
        Assert.True(modelBytes.Length > 1_000_000, $"Модель подозрительно мала: {modelBytes.Length} байт.");
        Assert.Equal(0x08, modelBytes[0]);
    }

    [Fact]
    public void SHA256_модели_совпадает_с_константой_CryModelAssets()
    {
        var modelPath = ArchitectureTestSupport.GetPathFromRoot(ModelAssetRelativePath);
        var actualHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(modelPath)));
        var source = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(CryModelAssetsSourcePath));
        var expectedHash = ExtractConst(source, "ModelSha256");

        Assert.True(
            string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase),
            $"SHA-256 cry_yamnet_int8.onnx ({actualHash}) не совпадает с CryModelAssets.ModelSha256 ({expectedHash}).");
    }

    [Fact]
    public void SHA256_меток_совпадает_с_константой_CryModelAssets()
    {
        var labelsPath = ArchitectureTestSupport.GetPathFromRoot(LabelsAssetRelativePath);
        var actualHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(labelsPath)));
        var source = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(CryModelAssetsSourcePath));
        var expectedHash = ExtractConst(source, "LabelsSha256");

        Assert.True(
            string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase),
            $"SHA-256 cry_labels.txt ({actualHash}) не совпадает с CryModelAssets.LabelsSha256 ({expectedHash}).");
    }

    [Fact]
    public void Метки_содержат_класс_плача_по_индексу_20()
    {
        var labelsPath = ArchitectureTestSupport.GetPathFromRoot(LabelsAssetRelativePath);
        Assert.True(File.Exists(labelsPath), $"Нет файла меток: {labelsPath}.");

        var labels = File.ReadAllLines(labelsPath, Encoding.UTF8);
        Assert.Equal(ExpectedClassCount, labels.Length);
        Assert.Equal(CryLabel, labels[ExpectedCryClassIndex]);
        Assert.Contains(CryLabel, labels);
    }

    [Theory]
    [InlineData(CryModelAssetsSourcePath)]
    [InlineData(MediaSessionFactorySourcePath)]
    [InlineData(OnnxClassifierSourcePath)]
    public void Загрузка_модели_не_использует_сеть(string relativePath)
    {
        var sourcePath = ArchitectureTestSupport.GetPathFromRoot(relativePath);
        Assert.True(File.Exists(sourcePath), $"Нет исходника: {sourcePath}.");

        var violations = new List<string>();
        var lines = File.ReadAllLines(sourcePath);
        for (var index = 0; index < lines.Length; index++)
        {
            var code = StripLineComment(lines[index]);
            foreach (var token in NetworkTokens)
            {
                if (code.Contains(token, StringComparison.Ordinal))
                {
                    violations.Add($"строка {index + 1}: '{token}'");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"{relativePath}: загрузка оффлайн-модели не должна использовать сетевые вызовы: {string.Join("; ", violations)}.");
    }

    [Fact]
    public void CryModelAssets_читает_локальные_asset_имя_модели_и_меток()
    {
        var source = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(CryModelAssetsSourcePath));

        Assert.Contains("AssetManager", source, StringComparison.Ordinal);
        Assert.Contains("cry_yamnet_int8.onnx", source, StringComparison.Ordinal);
        Assert.Contains("cry_labels.txt", source, StringComparison.Ordinal);
        Assert.Contains(CryLabel, source, StringComparison.Ordinal);
    }

    private static string ExtractConst(string source, string constantName)
    {
        var match = Regex.Match(
            source,
            $@"{Regex.Escape(constantName)}\s*=\s*""([0-9a-fA-F]{{64}})""",
            RegexOptions.CultureInvariant);
        Assert.True(match.Success, $"В CryModelAssets.cs не найдена константа {constantName} с 64-hex SHA-256.");
        return match.Groups[1].Value;
    }

    private static string StripLineComment(string line)
    {
        var commentIndex = line.IndexOf("//", StringComparison.Ordinal);
        return commentIndex < 0 ? line : line[..commentIndex];
    }
}
