using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Окно «О программе»: внутренняя Activity с ActionBar up, ScrollView + bg_card, строки about_*,
/// перенесённая кнопка обновлений, шаринг ссылки на последний релиз через систему и fallback на
/// буфер обмена; главный экран больше не содержит updates_button и открывает AboutActivity.
/// </summary>
public sealed class AboutScreenGuardTests
{
    private const string AndroidNamespaceUri = "http://schemas.android.com/apk/res/android";
    private static readonly XNamespace AndroidNamespace = AndroidNamespaceUri;

    private static readonly string[] AllowedButtonStyles =
    [
        "@style/Widget.BabyMonitor.Button.Primary",
        "@style/Widget.BabyMonitor.Button.Secondary",
        "@style/Widget.BabyMonitor.Button.Text",
    ];

    // Контракт строк для GREEN: имена фиксируются тестом, пользовательский текст — в strings.xml.
    private static readonly string[] RequiredAboutStrings =
    [
        "about_button",
        "about_label",
        "about_version_format",
        "about_description",
        "about_updates_button",
        "about_share_button",
        "about_share_text_format",
        "about_share_subject",
        "about_share_chooser",
        "about_link_copied",
        "about_link_text",
    ];

    private static readonly string[] RequiredAboutFormatStrings =
    [
        "about_version_format",
        "about_share_text_format",
    ];

    [Fact]
    public void AboutActivity_объявлена_внутренней_с_лейблом_about_label()
    {
        var source = ReadAppSource("AboutActivity.cs");

        var attribute = Regex.Match(
            source,
            """
            \[Activity\((?=[^\]]*\bLabel\s*=\s*"@string/about_label")(?=[^\]]*\bExported\s*=\s*false\b)[^\]]*\)\]
            """,
            RegexOptions.Singleline | RegexOptions.CultureInvariant);
        Assert.True(
            attribute.Success,
            "AboutActivity.cs: ожидался атрибут [Activity(Label = \"@string/about_label\", Exported = false)].");
    }

    [Fact]
    public void AboutActivity_применяет_edge_to_edge_и_поддерживает_ActionBar_up()
    {
        var source = ReadAppSource("AboutActivity.cs");

        Assert.Contains("SetContentView(Resource.Layout.activity_about)", source, StringComparison.Ordinal);
        Assert.Contains("EdgeToEdgeInsets.Apply(this)", source, StringComparison.Ordinal);
        Assert.Contains("SetDisplayHomeAsUpEnabled(true)", source, StringComparison.Ordinal);
        Assert.Contains("OnOptionsItemSelected", source, StringComparison.Ordinal);
        Assert.Contains("Android.Resource.Id.Home", source, StringComparison.Ordinal);
        Assert.Contains("Finish()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AboutActivity_открывает_обновления_из_кнопки_about_updates_button()
    {
        var source = ReadAppSource("AboutActivity.cs");

        Assert.Contains("Resource.Id.about_updates_button", source, StringComparison.Ordinal);
        Assert.Contains("typeof(UpdateActivity)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AboutActivity_делится_ссылкой_через_Intent_ActionSend_и_CreateChooser()
    {
        var source = ReadAppSource("AboutActivity.cs");

        Assert.Contains("AppUpdateLinks.LatestReleasePageUrl", source, StringComparison.Ordinal);
        Assert.Contains("Resource.Id.about_share_button", source, StringComparison.Ordinal);
        Assert.Contains("Intent.ActionSend", source, StringComparison.Ordinal);
        Assert.Contains("Intent.CreateChooser", source, StringComparison.Ordinal);
        Assert.Contains("Intent.ExtraText", source, StringComparison.Ordinal);
        Assert.Contains("Intent.ExtraSubject", source, StringComparison.Ordinal);
        Assert.Contains("text/plain", source, StringComparison.Ordinal);
        Assert.Contains("Resource.String.about_share_text_format", source, StringComparison.Ordinal);
        Assert.Contains("Resource.String.about_share_subject", source, StringComparison.Ordinal);
        Assert.Contains("Resource.String.about_share_chooser", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AboutActivity_показывает_версию_и_ссылку_на_релиз()
    {
        var source = ReadAppSource("AboutActivity.cs");

        Assert.Contains("Resource.Id.about_version", source, StringComparison.Ordinal);
        Assert.Contains("Resource.String.about_version_format", source, StringComparison.Ordinal);
        Assert.Contains("Resource.Id.about_release_link", source, StringComparison.Ordinal);
        Assert.Contains("PackageManager", source, StringComparison.Ordinal);
        Assert.Contains("VersionName", source, StringComparison.Ordinal);
        Assert.Contains("string.Format", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AboutActivity_при_отсутствии_приложения_для_шаринга_копирует_ссылку_в_буфер()
    {
        var source = ReadAppSource("AboutActivity.cs");

        Assert.Matches(
            @"(?:catch\s*\(\s*(?:Android\.Content\.)?ActivityNotFoundException\b|when\s*\([^)]*ActivityNotFoundException\b)",
            source);
        Assert.Contains("ClipboardManager", source, StringComparison.Ordinal);
        Assert.Contains("ClipboardService", source, StringComparison.Ordinal);
        Assert.Contains("ClipData.NewPlainText", source, StringComparison.Ordinal);
        Assert.Contains("Resource.String.about_link_copied", source, StringComparison.Ordinal);
        Assert.Contains("Toast", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AboutActivity_не_содержит_русских_литералов_в_коде()
    {
        var source = ReadAppSource("AboutActivity.cs");

        var violations = CSharpSourceScanner.FindCyrillicUserFacingLiterals(source, "AboutActivity.cs");
        Assert.True(
            violations.Count == 0,
            "AboutActivity.cs: пользовательские строки должны быть в strings.xml: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Экран_About_использует_ScrollView_bg_card_и_общие_стили_без_фиксированных_цветов()
    {
        var document = LoadLayout("activity_about.xml");

        Assert.Equal("ScrollView", document.Root?.Name.LocalName);
        Assert.NotEqual("true", (string?)document.Root!.Attribute(AndroidNamespace + "fitsSystemWindows"));

        var hasCard = document.Descendants().Any(element =>
            string.Equals(
                (string?)element.Attribute(AndroidNamespace + "background"),
                "@drawable/bg_card",
                StringComparison.Ordinal));
        Assert.True(hasCard, "activity_about.xml должен содержать @drawable/bg_card.");

        var fixedColors = new List<string>();
        foreach (var element in document.Descendants())
        {
            foreach (var attribute in element.Attributes())
            {
                var value = attribute.Value.Trim();
                if (value.StartsWith('#'))
                {
                    var id = (string?)element.Attribute(AndroidNamespace + "id") ?? "<без id>";
                    fixedColors.Add($"{element.Name.LocalName}({id})/@{attribute.Name.LocalName}={value}");
                }
            }
        }

        Assert.True(
            fixedColors.Count == 0,
            "activity_about.xml: фиксированные цвета запрещены, используйте @color-токены: " +
            ArchitectureTestSupport.FormatList(fixedColors));

        var badStyles = new List<string>();
        foreach (var button in document.Descendants().Where(element => element.Name.LocalName == "Button"))
        {
            var id = (string?)button.Attribute(AndroidNamespace + "id") ?? "<без id>";
            var style = (string?)button.Attribute("style");
            if (style is null || !AllowedButtonStyles.Contains(style, StringComparer.Ordinal))
            {
                badStyles.Add($"{id} style=\"{style ?? "<не задано>"}\"");
            }
        }

        Assert.True(
            badStyles.Count == 0,
            "activity_about.xml: все Button должны иметь стиль Widget.BabyMonitor.Button.*: " +
            ArchitectureTestSupport.FormatList(badStyles));
    }

    [Fact]
    public void Экран_About_содержит_кнопки_обновлений_шаринга_версию_и_ссылку()
    {
        var document = LoadLayout("activity_about.xml");
        var raw = document.ToString();

        var updates = FindById(document, "@+id/about_updates_button");
        Assert.True(updates is not null, "activity_about.xml: не найдена кнопка about_updates_button.");
        Assert.Equal("Button", updates!.Name.LocalName);
        Assert.Equal(
            "@style/Widget.BabyMonitor.Button.Secondary",
            (string?)updates.Attribute("style"));
        Assert.Equal(
            "@string/about_updates_button",
            (string?)updates.Attribute(AndroidNamespace + "text"));

        var share = FindById(document, "@+id/about_share_button");
        Assert.True(share is not null, "activity_about.xml: не найдена кнопка about_share_button.");
        Assert.Equal("Button", share!.Name.LocalName);
        Assert.Equal(
            "@style/Widget.BabyMonitor.Button.Primary",
            (string?)share.Attribute("style"));
        Assert.Equal(
            "@string/about_share_button",
            (string?)share.Attribute(AndroidNamespace + "text"));

        var version = FindById(document, "@+id/about_version");
        Assert.True(version is not null, "activity_about.xml: не найден TextView about_version.");
        Assert.Equal("TextView", version!.Name.LocalName);

        var link = FindById(document, "@+id/about_release_link");
        Assert.True(link is not null, "activity_about.xml: не найден TextView about_release_link.");
        Assert.Equal("TextView", link!.Name.LocalName);

        Assert.Contains("@string/about_description", raw, StringComparison.Ordinal);
        Assert.Contains("@string/about_link_text", raw, StringComparison.Ordinal);

        Assert.True(
            FindById(document, "@+id/about_back") is null,
            "activity_about.xml: нижней кнопки «Назад» быть не должно — выход через ActionBar up.");
        Assert.DoesNotContain("@string/about_back", raw, StringComparison.Ordinal);
    }

    [Fact]
    public void Строки_about_объявлены_и_форматы_содержат_плейсхолдер()
    {
        var strings = LoadStrings();

        foreach (var name in RequiredAboutStrings)
        {
            Assert.True(
                strings.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value),
                $"strings.xml: нет строки {name}.");
        }

        foreach (var name in RequiredAboutFormatStrings)
        {
            Assert.Contains("{0}", strings[name], StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Главный_экран_заменяет_updates_button_на_about_button()
    {
        var document = LoadLayout("activity_main.xml");
        Assert.True(
            FindById(document, "@+id/updates_button") is null,
            "activity_main.xml: кнопка updates_button должна быть перенесена в окно «О программе».");

        var about = FindById(document, "@+id/about_button");
        Assert.True(about is not null, "activity_main.xml: не найдена кнопка about_button.");
        Assert.Equal("Button", about!.Name.LocalName);
        Assert.Equal("@style/Widget.BabyMonitor.Button.Text", (string?)about.Attribute("style"));
        Assert.Equal("@string/about_button", (string?)about.Attribute(AndroidNamespace + "text"));

        var source = ReadAppSource("MainActivity.cs");
        Assert.Contains("Resource.Id.about_button", source, StringComparison.Ordinal);
        Assert.Contains("typeof(AboutActivity)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Resource.Id.updates_button", source, StringComparison.Ordinal);
        Assert.DoesNotContain("OpenUpdates();", source, StringComparison.Ordinal);
    }

    private static XElement? FindById(XDocument document, string id)
    {
        var matches = document.Descendants()
            .Where(element => string.Equals(
                (string?)element.Attribute(AndroidNamespace + "id"),
                id,
                StringComparison.Ordinal))
            .ToList();
        Assert.True(
            matches.Count <= 1,
            $"XML: id {id} должен быть уникальным, найдено {matches.Count} элементов.");
        return matches.Count == 1 ? matches[0] : null;
    }

    private static string ReadAppSource(string fileName)
    {
        var path = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/" + fileName);
        Assert.True(File.Exists(path), $"Не найден файл: {path}.");
        return File.ReadAllText(path);
    }

    private static XDocument LoadLayout(string fileName)
    {
        var path = ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Resources/layout/" + fileName);
        Assert.True(File.Exists(path), $"Не найден layout: {path}.");
        return XDocument.Load(path);
    }

    private static Dictionary<string, string> LoadStrings() =>
        XDocument.Load(ArchitectureTestSupport.GetPathFromRoot(
                "src/BabyMonitor.App/Resources/values/strings.xml"))
            .Descendants()
            .Where(element => element.Name.LocalName == "string")
            .Select(element => (Name: (string?)element.Attribute("name"), Value: element.Value))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .ToDictionary(item => item.Name!, item => item.Value, StringComparer.Ordinal);
}
