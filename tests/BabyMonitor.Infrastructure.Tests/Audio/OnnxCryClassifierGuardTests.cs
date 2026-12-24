using System.Text.RegularExpressions;
using BabyMonitor.Infrastructure.Audio;

namespace BabyMonitor.Infrastructure.Tests.Audio;

/// <summary>
/// Guard-тесты OnnxCryClassifier: catch на границе инференса не должен глотать
/// OutOfMemoryException, а ValidateModel обязан сверять размерность входа с WindowSamples.
/// </summary>
public sealed class OnnxCryClassifierGuardTests
{
    [Fact]
    public void Catch_инференса_не_ловит_OutOfMemoryException_и_ValidateModel_сверяет_размер_входа()
    {
        var source = ReadSource("src/BabyMonitor.Infrastructure/Audio/OnnxCryClassifier.cs");

        var catchMatches = Regex.Matches(source, @"\bcatch\s*\(\s*Exception\b[^)]*\)(?<filter>\s*when\s*\([^)]*\))?");
        Assert.NotEmpty(catchMatches);
        foreach (Match match in catchMatches)
        {
            var header = match.Value;
            if (Regex.IsMatch(header, @"\bcatch\s*\(\s*Exception\s*\)"))
            {
                Assert.Fail("OnnxCryClassifier не должен ловить OutOfMemoryException: " + header);
            }

            Assert.True(
                Regex.IsMatch(header, @"\bis\s+not\s+OutOfMemoryException\b"),
                "catch (Exception) должен исключать OutOfMemoryException: " + header);
        }

        var validateMethod = ExtractMethodBody(source, "private static int ValidateModel(");
        var dimensionsMethod = ExtractMethodBody(source, "internal static void ValidateInputDimensions(");
        Assert.True(
            validateMethod.Contains("ValidateInputDimensions(contract, inputMetadata.Dimensions)", StringComparison.Ordinal)
            && dimensionsMethod.Contains("inputWindowSamples != contract.WindowSamples", StringComparison.Ordinal),
            "ValidateModel должен сверять inputMetadata.Dimensions с contract.WindowSamples через ValidateInputDimensions.");
    }

    [Fact]
    public void Валидация_размерности_входа_отклоняет_несовместимую_форму_без_ONNX_ассета()
    {
        var contract = new OnnxCryModelContract("waveform", "output_0", 20, 15_600);

        Assert.Throws<InvalidOperationException>(
            () => OnnxCryClassifier.ValidateInputDimensions(contract, new[] { 8_000 }));
        Assert.Throws<InvalidOperationException>(
            () => OnnxCryClassifier.ValidateInputDimensions(contract, new[] { 1, 8_000 }));
        Assert.Throws<InvalidOperationException>(
            () => OnnxCryClassifier.ValidateInputDimensions(contract, new[] { 2, 15_600 }));
        Assert.Throws<InvalidOperationException>(
            () => OnnxCryClassifier.ValidateInputDimensions(contract, new[] { 1, 2, 15_600 }));

        OnnxCryClassifier.ValidateInputDimensions(contract, new[] { -1 });
        OnnxCryClassifier.ValidateInputDimensions(contract, new[] { 15_600 });
        OnnxCryClassifier.ValidateInputDimensions(contract, new[] { 1, 15_600 });
    }

    private static string ReadSource(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "BabyMonitor.slnx")))
            {
                return File.ReadAllText(Path.Combine(directory.FullName, relativePath));
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Корень репозитория с BabyMonitor.slnx не найден.");
    }

    private static string ExtractMethodBody(string source, string signaturePrefix)
    {
        var index = source.IndexOf(signaturePrefix, StringComparison.Ordinal);
        Assert.True(index >= 0, "Не найден метод: " + signaturePrefix);
        var openBrace = source.IndexOf('{', index);
        Assert.True(openBrace >= 0);
        var depth = 0;
        for (var i = openBrace; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return source[openBrace..(i + 1)];
                }
            }
        }

        throw new InvalidOperationException("Не найден конец метода.");
    }
}
