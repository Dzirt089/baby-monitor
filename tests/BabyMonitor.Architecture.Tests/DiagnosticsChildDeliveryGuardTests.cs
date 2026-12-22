using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты диагностики доставки настроек Parent → Child: подтверждение настроек Child
/// (<c>PeerConfirmedSettings</c>) и состояние ИИ плача Child (<c>ChildCryActive</c> /
/// <c>ChildCryConfirmed</c>) присутствуют в строковых ресурсах, отчёте и на экране диагностики.
/// </summary>
public sealed class DiagnosticsChildDeliveryGuardTests
{
    [Fact]
    public void Строки_диагностики_Child_объявлены_в_strings_xml()
    {
        var strings = LoadStrings();

        var peerSettings = RequiredString(strings, "diagnostics_peer_settings_format");
        Assert.Contains("{0}", peerSettings, StringComparison.Ordinal);
        Assert.Contains("{1}", peerSettings, StringComparison.Ordinal);
        Assert.Contains("{2}", peerSettings, StringComparison.Ordinal);

        var childCryAi = RequiredString(strings, "diagnostics_child_cry_ai_format");
        Assert.Contains("{0}", childCryAi, StringComparison.Ordinal);
        Assert.Contains("{1}", childCryAi, StringComparison.Ordinal);
    }

    [Fact]
    public void DiagnosticsReportBuilder_включает_настройки_и_ИИ_плача_Child()
    {
        var source = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.Application/Diagnostics/DiagnosticsReportBuilder.cs"));

        foreach (var token in new[]
        {
            "PeerConfirmedSettings",
            "ChildCryActive",
            "ChildCryConfirmed",
        })
        {
            Assert.True(
                source.Contains(token, StringComparison.Ordinal),
                $"DiagnosticsReportBuilder.cs: нет формирования строки отчёта по {token}.");
        }
    }

    [Fact]
    public void DiagnosticsActivity_показывает_подтверждение_настроек_и_ИИ_плача_Child()
    {
        var source = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/DiagnosticsActivity.cs"));

        foreach (var token in new[]
        {
            "Resource.String.diagnostics_peer_settings_format",
            "Resource.String.diagnostics_child_cry_ai_format",
            "PeerConfirmedSettings",
            "ChildCryActive",
            "ChildCryConfirmed",
        })
        {
            Assert.True(
                source.Contains(token, StringComparison.Ordinal),
                $"DiagnosticsActivity.cs: нет обращения к {token}.");
        }
    }

    private static Dictionary<string, string> LoadStrings()
    {
        var path = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/values/strings.xml");
        var entries = XDocument.Load(path)
            .Descendants()
            .Where(element => element.Name.LocalName == "string")
            .Select(element => (Name: (string?)element.Attribute("name"), Value: element.Value))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .ToList();

        var duplicates = entries
            .GroupBy(item => item.Name!, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        Assert.True(
            duplicates.Count == 0,
            "strings.xml: дубликаты строк недопустимы: " + ArchitectureTestSupport.FormatList(duplicates));

        return entries.ToDictionary(item => item.Name!, item => item.Value, StringComparer.Ordinal);
    }

    private static string RequiredString(Dictionary<string, string> strings, string name)
    {
        Assert.True(
            strings.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value),
            $"strings.xml: нет непустой строки {name}.");
        return value!.Trim();
    }
}
