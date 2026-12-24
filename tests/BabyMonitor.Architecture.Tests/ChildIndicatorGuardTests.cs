using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты индикации Child на экране мониторинга: статус ИИ плача, принятые настройки и
/// состояние гейта передачи выводятся строкой только для роли Child при активной сессии,
/// строки объявлены в strings.xml, TalkBack не читает сырые enum-имена, а цвета берутся из
/// существующих токенов темы.
/// </summary>
public sealed class ChildIndicatorGuardTests
{
    private const string AndroidNamespaceUri = "http://schemas.android.com/apk/res/android";
    private static readonly XNamespace AndroidNamespace = AndroidNamespaceUri;

    private static readonly Regex IndicatorFieldPattern = new(
        @"(?<field>[A-Za-z_][A-Za-z0-9_]*)\s*=\s*FindViewById<TextView>\(\s*Resource\.Id\.monitoring_child_indicator\s*\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void Строки_индикации_Child_объявлены_в_strings_xml()
    {
        var strings = LoadStrings();

        Assert.Equal("ИИ плача: {0}", RequiredString(strings, "monitoring_child_cry_ai_format"));
        Assert.Equal("активен", RequiredString(strings, "monitoring_child_cry_ai_active"));
        Assert.Equal("окно не набрано", RequiredString(strings, "monitoring_child_cry_ai_warming_up"));
        Assert.Equal("недоступен", RequiredString(strings, "monitoring_child_cry_ai_unavailable"));
        Assert.Equal("выключен", RequiredString(strings, "monitoring_child_cry_ai_off"));

        var settingsFormat = RequiredString(strings, "monitoring_child_settings_format");
        Assert.Contains("{0}", settingsFormat, StringComparison.Ordinal);
        Assert.Contains("{1}", settingsFormat, StringComparison.Ordinal);
        Assert.Contains("{2}", settingsFormat, StringComparison.Ordinal);
        Assert.Equal("вкл", RequiredString(strings, "monitoring_child_settings_on"));
        Assert.Equal("выкл", RequiredString(strings, "monitoring_child_settings_off"));

        Assert.Equal("Передача: {0}", RequiredString(strings, "monitoring_child_transmit_format"));
        Assert.Equal("открыта", RequiredString(strings, "monitoring_child_transmit_open"));
        Assert.Equal("по плачу", RequiredString(strings, "monitoring_child_transmit_closed"));

        var indicatorFormat = RequiredString(strings, "monitoring_child_indicator_format");
        Assert.Contains("{0}", indicatorFormat, StringComparison.Ordinal);
        Assert.Contains("{1}", indicatorFormat, StringComparison.Ordinal);
        Assert.Contains("{2}", indicatorFormat, StringComparison.Ordinal);

        var description = RequiredString(strings, "cd_monitoring_child_indicator");
        Assert.Contains("{0}", description, StringComparison.Ordinal);

        foreach (var name in new[]
                 {
                     "monitoring_child_cry_ai_active",
                     "monitoring_child_cry_ai_warming_up",
                     "monitoring_child_cry_ai_unavailable",
                     "monitoring_child_cry_ai_off",
                     "monitoring_child_cry_ai_unknown",
                     "monitoring_child_settings_unknown",
                 })
        {
            var value = RequiredString(strings, name);
            foreach (var rawEnumName in new[] { "Active", "WarmingUp", "Unavailable", "Off", "VeryLow", "VeryHigh" })
            {
                Assert.DoesNotContain(rawEnumName, value, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Layout_activity_monitoring_содержит_скрытую_индикацию_Child()
    {
        var document = XDocument.Load(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Resources/layout/activity_monitoring.xml"));
        var indicator = FindById(document, "@+id/monitoring_child_indicator");

        Assert.NotNull(indicator);
        Assert.Equal("TextView", indicator!.Name.LocalName);
        Assert.Equal("gone", (string?)indicator.Attribute(AndroidNamespace + "visibility"));
        Assert.Equal("polite", (string?)indicator.Attribute(AndroidNamespace + "accessibilityLiveRegion"));
        Assert.Equal(
            "@style/TextAppearance.BabyMonitor.Body",
            (string?)indicator.Attribute(AndroidNamespace + "textAppearance"));
        Assert.Null(indicator.Attribute(AndroidNamespace + "textColor"));
        Assert.Null(indicator.Attribute(AndroidNamespace + "background"));
    }

    [Fact]
    public void MonitoringActivity_обновляет_индикацию_Child_по_снимку()
    {
        var source = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/MonitoringActivity.cs"));

        foreach (var token in new[]
                 {
                     "Resource.Id.monitoring_child_indicator",
                     "RenderChildIndicator",
                     "ChildCryStatus",
                     "ChildAppliedSettings",
                     "ChildTransmitGateOpen",
                     "CryAiDiagnosticsState.Active",
                     "CryAiDiagnosticsState.WarmingUp",
                     "CryAiDiagnosticsState.Unavailable",
                     "CryAiDiagnosticsState.Off",
                     "MapSensitivityLabel",
                     "Resource.String.monitoring_child_cry_ai_format",
                     "Resource.String.monitoring_child_cry_ai_active",
                     "Resource.String.monitoring_child_cry_ai_warming_up",
                     "Resource.String.monitoring_child_cry_ai_unavailable",
                     "Resource.String.monitoring_child_cry_ai_off",
                     "Resource.String.monitoring_child_settings_format",
                     "Resource.String.monitoring_child_settings_on",
                     "Resource.String.monitoring_child_settings_off",
                     "Resource.String.monitoring_child_transmit_format",
                     "Resource.String.monitoring_child_transmit_open",
                     "Resource.String.monitoring_child_transmit_closed",
                     "Resource.String.monitoring_child_indicator_format",
                     "Resource.String.cd_monitoring_child_indicator",
                     "DeviceRole.Child",
                     "ViewStates.Visible",
                     "ViewStates.Gone",
                     "string.Format",
                 })
        {
            Assert.True(
                source.Contains(token, StringComparison.Ordinal),
                $"MonitoringActivity.cs: нет обращения к {token}.");
        }

        var fieldMatch = IndicatorFieldPattern.Match(source);
        Assert.True(
            fieldMatch.Success,
            "MonitoringActivity.cs: не найден TextView для Resource.Id.monitoring_child_indicator.");
        var field = fieldMatch.Groups["field"].Value;
        var visibilityPattern = new Regex(
            $@"{Regex.Escape(field)}\s*(?:\?\.|!?\.)\s*(?:Visibility\s*=|SetVisibility\s*\()",
            RegexOptions.CultureInvariant);
        Assert.True(
            visibilityPattern.IsMatch(source),
            $"MonitoringActivity.cs: видимость индикации ({field}) не управляется в коде — " +
            "для Parent и при неактивной сессии строка должна скрываться.");
        var descriptionPattern = new Regex(
            $@"{Regex.Escape(field)}\s*(?:\?\.|!?\.)\s*ContentDescription\s*=",
            RegexOptions.CultureInvariant);
        Assert.True(
            descriptionPattern.IsMatch(source),
            $"MonitoringActivity.cs: contentDescription индикации ({field}) не обновляется для TalkBack.");

        var renderChild = ExtractMember(source, "private void RenderChildIndicator(");
        Assert.Contains("ChildCryStatus", renderChild, StringComparison.Ordinal);
        Assert.Contains("ChildAppliedSettings", renderChild, StringComparison.Ordinal);
        Assert.Contains("ChildTransmitGateOpen", renderChild, StringComparison.Ordinal);
        Assert.Contains("DeviceRole.Child", renderChild, StringComparison.Ordinal);
        Assert.Contains("media.IsRunning", renderChild, StringComparison.Ordinal);
        Assert.DoesNotContain("ToString()", renderChild, StringComparison.Ordinal);

        var render = ExtractMember(source, "private void Render()");
        Assert.Contains("RenderChildIndicator(media)", render, StringComparison.Ordinal);
    }

    private static string ExtractMember(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"MonitoringActivity.cs: не найден член {signature}.");
        var remaining = source[(start + signature.Length)..];
        var markers = new[] { "\n    private ", "\n    public ", "\n    protected ", "\n    internal " };
        var endIndex = -1;
        foreach (var marker in markers)
        {
            var index = remaining.IndexOf(marker, StringComparison.Ordinal);
            if (index >= 0 && (endIndex < 0 || index < endIndex))
            {
                endIndex = index;
            }
        }

        return endIndex < 0 ? remaining : remaining[..endIndex];
    }

    private static XElement? FindById(XDocument document, string id) =>
        document.Descendants().SingleOrDefault(element =>
            string.Equals((string?)element.Attribute(AndroidNamespace + "id"), id, StringComparison.Ordinal));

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
