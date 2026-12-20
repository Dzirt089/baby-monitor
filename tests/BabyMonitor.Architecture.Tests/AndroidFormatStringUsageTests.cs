using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard от падения <c>android.content.res.Resources.getString(int, Object...)</c>: этот overload
/// форматирует строку Java-форматом (<c>%s</c>, <c>%d</c>, <c>%%</c>), а строковые ресурсы
/// приложения записаны в .NET-формате <c>{0}</c> и содержат одиночный «%» (например,
/// «Загрузка обновления: {0}%»). Поэтому в коде приложения запрещён вызов
/// <c>GetString(Resource.String.&lt;name&gt;, ...)</c> с аргументами: форматирование выполняется
/// только через <c>string.Format(CultureInfo..., GetString(Resource.String.&lt;name&gt;), args)</c>.
/// </summary>
public sealed class AndroidFormatStringUsageTests
{
    private static readonly Regex GetStringWithArguments = new(
        @"GetString\s*\(\s*Resource\.String\.\w+\s*,",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void GetString_с_аргументами_не_используется_для_строк_ресурсов()
    {
        var appDirectory = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App");
        var violations = new List<string>();

        foreach (var filePath in ArchitectureTestSupport.FindCSharpFiles(appDirectory))
        {
            var source = File.ReadAllText(filePath);
            foreach (Match match in GetStringWithArguments.Matches(source))
            {
                var line = 1 + source.AsSpan(0, match.Index).Count('\n');
                violations.Add($"{Path.GetFileName(filePath)}:{line}: {match.Value}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "GetString(Resource.String.*, args) форматирует Java-форматом и падает на .NET-строках " +
            "с {0}/% — используйте string.Format(..., GetString(id), args): " +
            ArchitectureTestSupport.FormatList(violations));
    }
}
