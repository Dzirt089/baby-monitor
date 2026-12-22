using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты индикации состояния Parent: бейдж «Тихо / Громкий звук / Плач» на экране
/// мониторинга, его строки, цвета Calm Night в светлой и тёмной палитре, drawable-пилюля и
/// привязка в <c>MonitoringActivity</c>.
/// </summary>
public sealed class ParentStateBadgeGuardTests
{
    private const string AndroidNamespaceUri = "http://schemas.android.com/apk/res/android";
    private static readonly XNamespace AndroidNamespace = AndroidNamespaceUri;

    private static readonly string[] BadgeStates = ["calm", "loud", "cry"];

    private static readonly Regex HexColor = new(
        @"^#(?:[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex BadgeFieldPattern = new(
        @"(?<field>[A-Za-z_][A-Za-z0-9_]*)\s*=\s*FindViewById<TextView>\(\s*Resource\.Id\.monitoring_state_badge\s*\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void Бейдж_состояния_Parent_объявлен_в_activity_monitoring()
    {
        var document = XDocument.Load(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Resources/layout/activity_monitoring.xml"));
        var badge = FindById(document, "@+id/monitoring_state_badge");

        Assert.NotNull(badge);
        Assert.Equal("TextView", badge!.Name.LocalName);
        Assert.Equal("polite", (string?)badge.Attribute(AndroidNamespace + "accessibilityLiveRegion"));
        Assert.Equal(
            "@string/cd_monitoring_state_badge",
            (string?)badge.Attribute(AndroidNamespace + "contentDescription"));
        Assert.Equal(
            "@drawable/bg_state_pill",
            (string?)badge.Attribute(AndroidNamespace + "background"));
    }

    [Fact]
    public void Строки_состояний_и_описания_бейджа_объявлены_в_strings_xml()
    {
        var strings = LoadStrings();

        Assert.Equal("Тихо", RequiredString(strings, "monitoring_state_calm"));
        Assert.Equal("Громкий звук", RequiredString(strings, "monitoring_state_loud"));
        Assert.Equal("Плач", RequiredString(strings, "monitoring_state_cry"));
        var badgeDescription = RequiredString(strings, "cd_monitoring_state_badge");
        Assert.True(
            badgeDescription.Length > 0,
            "strings.xml: строка cd_monitoring_state_badge должна быть непустой.");
    }

    [Fact]
    public void Цвета_бейджа_объявлены_в_светлой_и_тёмной_палитре()
    {
        foreach (var relativePath in new[]
        {
            "src/BabyMonitor.App/Resources/values/colors.xml",
            "src/BabyMonitor.App/Resources/values-night/colors.xml",
        })
        {
            var colors = LoadColors(relativePath);
            var missing = new List<string>();
            var invalid = new List<string>();

            foreach (var state in BadgeStates)
            {
                var bgName = $"monitoring_state_{state}_bg";
                var textName = $"monitoring_state_{state}_text";

                foreach (var name in new[] { bgName, textName })
                {
                    if (!colors.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
                    {
                        missing.Add(name);
                    }
                    else if (!HexColor.IsMatch(value.Trim()))
                    {
                        invalid.Add($"{name}=\"{value}\"");
                    }
                }

                if (colors.TryGetValue(bgName, out var bg)
                    && colors.TryGetValue(textName, out var text)
                    && string.Equals(bg.Trim(), text.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    invalid.Add($"{bgName} и {textName} совпадают ({bg})");
                }
            }

            Assert.True(
                missing.Count == 0,
                $"{relativePath}: отсутствуют цвета бейджа {ArchitectureTestSupport.FormatList(missing)}.");
            Assert.True(
                invalid.Count == 0,
                $"{relativePath}: некорректные цвета бейджа {ArchitectureTestSupport.FormatList(invalid)}.");
        }
    }

    [Fact]
    public void Drawable_бейджа_bg_state_pill_существует_в_Resources_drawable()
    {
        var path = ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Resources/drawable/bg_state_pill.xml");
        Assert.True(File.Exists(path), "Не найден Resources/drawable/bg_state_pill.xml.");

        var document = XDocument.Load(path);
        Assert.NotNull(document.Root);
        Assert.True(
            document.Root!.Name.LocalName is "shape" or "selector" or "ripple" or "layer-list",
            $"bg_state_pill.xml: неожиданный корневой элемент \"{document.Root.Name.LocalName}\".");
        Assert.True(
            document.Descendants().Any(element => element.Name.LocalName == "corners"),
            "bg_state_pill.xml: у пилюли должны быть скруглённые углы (<corners>).");
    }

    [Fact]
    public void MonitoringActivity_обновляет_бейдж_по_роли_и_состоянию_сессии()
    {
        var source = File.ReadAllText(
            ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/MonitoringActivity.cs"));

        foreach (var token in new[]
        {
            "Resource.Id.monitoring_state_badge",
            "Resource.String.monitoring_state_calm",
            "Resource.String.monitoring_state_loud",
            "Resource.String.monitoring_state_cry",
            "Resource.String.cd_monitoring_state_badge",
            "Resource.Color.monitoring_state_calm_bg",
            "Resource.Color.monitoring_state_calm_text",
            "Resource.Color.monitoring_state_loud_bg",
            "Resource.Color.monitoring_state_loud_text",
            "Resource.Color.monitoring_state_cry_bg",
            "Resource.Color.monitoring_state_cry_text",
            "CryAiDiagnostics",
            "CryConfirmed",
            "AttentionActive",
            "DeviceRole.Parent",
            "ViewStates.Visible",
            "ViewStates.Gone",
        })
        {
            Assert.True(
                source.Contains(token, StringComparison.Ordinal),
                $"MonitoringActivity.cs: нет обращения к {token}.");
        }

        var fieldMatch = BadgeFieldPattern.Match(source);
        Assert.True(
            fieldMatch.Success,
            "MonitoringActivity.cs: не найден TextView для Resource.Id.monitoring_state_badge.");
        var field = fieldMatch.Groups["field"].Value;
        var visibilityPattern = new Regex(
            $@"{Regex.Escape(field)}\s*(?:\?\.|!?\.)\s*(?:Visibility\s*=|SetVisibility\s*\()",
            RegexOptions.CultureInvariant);
        Assert.True(
            visibilityPattern.IsMatch(source),
            $"MonitoringActivity.cs: видимость бейджа ({field}) не управляется в коде — " +
            "для не-Parent и при неактивной сессии бейдж должен скрываться.");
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

    private static Dictionary<string, string> LoadColors(string relativePath)
    {
        var path = ArchitectureTestSupport.GetPathFromRoot(relativePath);
        Assert.True(File.Exists(path), $"Файл палитры не найден: {path}.");
        return XDocument.Load(path)
            .Descendants()
            .Where(element => element.Name.LocalName == "color")
            .Select(element => (Name: (string?)element.Attribute("name"), Value: element.Value.Trim()))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .ToDictionary(item => item.Name!, item => item.Value, StringComparer.OrdinalIgnoreCase);
    }
}
