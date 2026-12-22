using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BabyMonitor.Application.Abstractions.Localization;
using BabyMonitor.Application.Abstractions.Monitoring;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты Task 16 (F35): все ключи <see cref="ForegroundStringKeys"/> имеют объявленные
/// <c>&lt;string&gt;</c>-ресурсы в <c>src/BabyMonitor.App/Resources/values/strings.xml</c>, а в
/// <c>MonitoringForegroundService</c> и <c>AndroidForegroundSessionHost</c> не осталось русских
/// строковых литералов (все пользовательские строки ушли в ресурсы). Каждый будущий ключ должен
/// быть покрыт: список констант берётся рефлексией из самого класса.
/// </summary>
public sealed class AndroidStringResourceTests
{
    private static readonly Regex CyrillicStringLiteral = new(
        @"""[^""]*[А-Яа-яЁё][^""]*""",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void Каждый_ключ_ForegroundStringKeys_объявлен_в_strings_xml()
    {
        var strings = LoadStringNames();

        var missing = ForegroundStringKeysNames
            .All()
            .Where(name => !strings.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        Assert.True(
            missing.Count == 0,
            $"В strings.xml отсутствуют строки сервиса/хоста: {ArchitectureTestSupport.FormatList(missing)}.");
    }

    [Fact]
    public void Каждый_ключ_PlatformStringKeys_объявлен_в_strings_xml()
    {
        var strings = LoadStringNames();

        var missing = PlatformStringKeysNames
            .All()
            .Where(name => !strings.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        Assert.True(
            missing.Count == 0,
            $"В strings.xml отсутствуют строки Platform.Android: {ArchitectureTestSupport.FormatList(missing)}.");
    }

    [Fact]
    public void MonitoringForegroundService_не_содержит_русских_строковых_литералов()
    {
        var violations = FindCyrillicStringLiterals(
            "src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs");

        Assert.True(
            violations.Count == 0,
            "MonitoringForegroundService не должен содержать русские строковые литералы (переносить в ресурсы через ForegroundStringKeys): " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void AndroidForegroundSessionHost_не_содержит_русских_строковых_литералов()
    {
        var violations = FindCyrillicStringLiterals(
            "src/BabyMonitor.Platform.Android/ForegroundServices/AndroidForegroundSessionHost.cs");

        Assert.True(
            violations.Count == 0,
            "AndroidForegroundSessionHost не должен содержать русские строковые литералы (переносить в ресурсы через ForegroundStringKeys): " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void App_и_Platform_Android_не_содержат_русских_пользовательских_строковых_литералов()
    {
        var root = ArchitectureTestSupport.FindRepositoryRoot();
        var violations = new List<string>();

        foreach (var area in new[] { "src/BabyMonitor.App", "src/BabyMonitor.Platform.Android" })
        {
            var directory = ArchitectureTestSupport.GetPathFromRoot(area);
            foreach (var filePath in ArchitectureTestSupport.FindCSharpFiles(directory))
            {
                var source = File.ReadAllText(filePath);
                var relativePath = Path.GetRelativePath(root, filePath).Replace('\\', '/');
                violations.AddRange(CSharpSourceScanner.FindCyrillicUserFacingLiterals(source, relativePath));
            }
        }

        Assert.True(
            violations.Count == 0,
            "Русские пользовательские строковые литералы должны быть в strings.xml (допускаются только " +
            "технические сообщения логов и исключений): " + ArchitectureTestSupport.FormatList(violations));
    }

    private static HashSet<string> LoadStringNames()
    {
        var path = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/values/strings.xml");
        return XDocument.Load(path)
            .Descendants()
            .Where(element => element.Name.LocalName == "string")
            .Select(element => (string?)element.Attribute("name"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static List<string> FindCyrillicStringLiterals(string relativePath)
    {
        var lines = File.ReadAllLines(ArchitectureTestSupport.GetPathFromRoot(relativePath));
        var violations = new List<string>();

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("//", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (Match match in CyrillicStringLiteral.Matches(line))
            {
                violations.Add($"{Path.GetFileName(relativePath)}:{index + 1}: {match.Value}");
            }
        }

        return violations;
    }
}

/// <summary>
/// Доступ к списку имён ресурсов <see cref="ForegroundStringKeys"/> через рефлексию, чтобы список
/// в guard-тесте не разошёлся с самим классом (каждый новый ключ автоматически покрывается).
/// </summary>
internal static class ForegroundStringKeysNames
{
    public static IReadOnlyList<string> All() => typeof(ForegroundStringKeys)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral && field.FieldType == typeof(string))
        .Select(field => (string)field.GetRawConstantValue()!)
        .OrderBy(name => name, StringComparer.Ordinal)
        .ToList();
}

/// <summary>
/// Доступ к списку имён ресурсов <see cref="PlatformStringKeys"/> через рефлексию, чтобы список
/// в guard-тесте не разошёлся с самим классом (каждый новый ключ автоматически покрывается).
/// </summary>
internal static class PlatformStringKeysNames
{
    public static IReadOnlyList<string> All() => typeof(PlatformStringKeys)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral && field.FieldType == typeof(string))
        .Select(field => (string)field.GetRawConstantValue()!)
        .OrderBy(name => name, StringComparer.Ordinal)
        .ToList();
}
