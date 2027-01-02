using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// «Тихая ночь» (Calm Night): палитра, крупная типографика Manrope и обучение, скрывающее
/// постоянную стену текста с главного экрана.
/// </summary>
public sealed class CalmNightDesignTests
{
    private static readonly XNamespace AndroidNamespace = "http://schemas.android.com/apk/res/android";

    [Fact]
    public void Палитра_CalmNight_использует_тёплый_светлый_и_сине_графитовый_ночной_фон()
    {
        var light = LoadColors("src/BabyMonitor.App/Resources/values/colors.xml");
        var night = LoadColors("src/BabyMonitor.App/Resources/values-night/colors.xml");

        Assert.Equal("#FAF7F2", light["surface"]);
        Assert.Equal("#1F2328", light["on_surface"]);
        Assert.Equal("#2F7D68", light["primary"]);
        Assert.Equal("#0F1418", night["surface"]);
        Assert.Equal("#7CC9B3", night["primary"]);
        Assert.NotEqual(light["child_container"], light["parent_container"]);
        Assert.NotEqual(light["on_child_container"], light["on_parent_container"]);
    }

    [Fact]
    public void Шрифт_Manrope_подключён_для_API26_и_выше()
    {
        var fontPath = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/font/manrope.ttf");
        var stylesV26Path = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/values-v26/styles.xml");
        Assert.True(File.Exists(fontPath), "Не найден шрифт Manrope в Resources/font/manrope.ttf.");
        Assert.True(File.Exists(stylesV26Path), "Не найден values-v26/styles.xml для подключения Manrope.");

        var stylesV26 = File.ReadAllText(stylesV26Path);
        Assert.Contains("@font/manrope", stylesV26, StringComparison.Ordinal);
        Assert.Contains("TextAppearance.BabyMonitor.Headline", stylesV26, StringComparison.Ordinal);
    }

    [Fact]
    public void Главный_экран_имеет_знак_вопроса_и_кнопку_Обучение_без_стены_текста()
    {
        var document = XDocument.Load(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Resources/layout/activity_main.xml"));

        var help = FindById(document, "@+id/main_help_button");
        Assert.NotNull(help);
        Assert.Equal("Button", help!.Name.LocalName);
        Assert.Contains(help.Attribute("style")?.Value, new[]
        {
            "@style/Widget.BabyMonitor.Button.Primary",
            "@style/Widget.BabyMonitor.Button.Secondary",
            "@style/Widget.BabyMonitor.Button.Text",
        }, StringComparer.Ordinal);
        Assert.Equal("@string/main_help_button", (string?)help.Attribute(AndroidNamespace + "text"));
        Assert.Equal("@string/cd_main_help", (string?)help.Attribute(AndroidNamespace + "contentDescription"));

        var tutorial = FindById(document, "@+id/main_tutorial_button");
        Assert.NotNull(tutorial);
        Assert.Equal("Button", tutorial!.Name.LocalName);
        Assert.Equal("@string/main_tutorial_button", (string?)tutorial.Attribute(AndroidNamespace + "text"));

        var settings = FindById(document, "@+id/main_settings_button");
        Assert.NotNull(settings);
        Assert.Equal("Button", settings!.Name.LocalName);
        Assert.Contains(settings.Attribute("style")?.Value, new[]
        {
            "@style/Widget.BabyMonitor.Button.Primary",
            "@style/Widget.BabyMonitor.Button.Secondary",
            "@style/Widget.BabyMonitor.Button.Text",
        }, StringComparer.Ordinal);
        Assert.Equal("@string/settings_title", (string?)settings.Attribute(AndroidNamespace + "text"));

        foreach (var forbiddenId in new[]
        {
            "@+id/onboarding_card",
            "@+id/role_note",
            "@+id/role_child_hint",
            "@+id/role_parent_hint",
            "@+id/media_note",
        })
        {
            Assert.Null(FindById(document, forbiddenId));
        }
    }

    [Fact]
    public void Обучение_открывается_при_первом_запуске_и_по_кнопкам()
    {
        var mainSource = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/MainActivity.cs"));
        Assert.Contains("Resource.Id.main_help_button", mainSource, StringComparison.Ordinal);
        Assert.Contains("Resource.Id.main_tutorial_button", mainSource, StringComparison.Ordinal);
        Assert.Contains("typeof(TutorialActivity)", mainSource, StringComparison.Ordinal);
        Assert.Contains("TutorialSettingsStore.TryConsumeFirstRun(this)", mainSource, StringComparison.Ordinal);
        Assert.DoesNotContain("Task.Run", mainSource, StringComparison.Ordinal);

        var storePath = ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Composition/TutorialSettingsStore.cs");
        Assert.True(File.Exists(storePath), "Не найден TutorialSettingsStore.cs.");
        var storeSource = File.ReadAllText(storePath);
        Assert.Contains("babymonitor_ui", storeSource, StringComparison.Ordinal);
        Assert.Contains("tutorial_seen", storeSource, StringComparison.Ordinal);
        Assert.Contains("TryConsumeFirstRun", storeSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Настройки_открываются_с_главного_для_всех_ролей()
    {
        var mainSource = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/MainActivity.cs"));
        Assert.Contains("Resource.Id.main_settings_button", mainSource, StringComparison.Ordinal);
        Assert.Contains("typeof(SettingsActivity)", mainSource, StringComparison.Ordinal);
        Assert.Contains("OpenSettings", mainSource, StringComparison.Ordinal);

        var clickLine = mainSource
            .Split('\n')
            .FirstOrDefault(line => line.Contains("Resource.Id.main_settings_button", StringComparison.Ordinal));
        Assert.NotNull(clickLine);
        Assert.DoesNotContain("DeviceRole", clickLine!, StringComparison.Ordinal);

        var openSettings = ExtractMember(mainSource, "private void OpenSettings()");
        Assert.Contains("typeof(SettingsActivity)", openSettings, StringComparison.Ordinal);
        Assert.Contains("StartActivity", openSettings, StringComparison.Ordinal);
        Assert.DoesNotContain("DeviceRole", openSettings, StringComparison.Ordinal);

        Assert.Contains("Resource.Id.main_help_button", mainSource, StringComparison.Ordinal);
        Assert.Contains("Resource.Id.main_tutorial_button", mainSource, StringComparison.Ordinal);
        Assert.Contains("TutorialSettingsStore.TryConsumeFirstRun(this)", mainSource, StringComparison.Ordinal);
        Assert.DoesNotContain("Task.Run", mainSource, StringComparison.Ordinal);
    }

    private static string ExtractMember(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"MainActivity.cs: не найден член {signature}.");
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

    [Fact]
    public void Экран_обучения_имеет_шаги_выход_и_общие_стили()
    {
        var activitySource = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/TutorialActivity.cs"));
        Assert.Contains("Exported = false", activitySource, StringComparison.Ordinal);
        Assert.Contains("EdgeToEdgeInsets.Apply(this)", activitySource, StringComparison.Ordinal);
        Assert.Contains("SetDisplayHomeAsUpEnabled(true)", activitySource, StringComparison.Ordinal);
        Assert.Contains("OnOptionsItemSelected", activitySource, StringComparison.Ordinal);
        Assert.Contains("Android.Resource.Id.Home", activitySource, StringComparison.Ordinal);

        var layout = XDocument.Load(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Resources/layout/activity_tutorial.xml"));
        Assert.Equal("ScrollView", layout.Root?.Name.LocalName);
        Assert.NotEqual("true", (string?)layout.Root!.Attribute(AndroidNamespace + "fitsSystemWindows"));

        foreach (var id in new[]
        {
            "@+id/tutorial_step_badge",
            "@+id/tutorial_step_indicator",
            "@+id/tutorial_title",
            "@+id/tutorial_body",
            "@+id/tutorial_back",
            "@+id/tutorial_next",
        })
        {
            Assert.NotNull(FindById(layout, id));
        }

        foreach (var button in layout.Descendants().Where(element => element.Name.LocalName == "Button"))
        {
            var style = (string?)button.Attribute("style");
            Assert.True(
                style is "@style/Widget.BabyMonitor.Button.Primary"
                    or "@style/Widget.BabyMonitor.Button.Secondary"
                    or "@style/Widget.BabyMonitor.Button.Text",
                $"activity_tutorial.xml: недопустимый стиль кнопки {style ?? "<не задан>"}.");
        }
    }

    private static XElement? FindById(XDocument document, string id) =>
        document.Descendants().SingleOrDefault(element =>
            string.Equals((string?)element.Attribute(AndroidNamespace + "id"), id, StringComparison.Ordinal));

    private static Dictionary<string, string> LoadColors(string relativePath) =>
        XDocument.Load(ArchitectureTestSupport.GetPathFromRoot(relativePath))
            .Descendants()
            .Where(element => element.Name.LocalName == "color")
            .Select(element => (Name: (string?)element.Attribute("name"), Value: element.Value.Trim()))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .ToDictionary(item => item.Name!, item => item.Value, StringComparer.OrdinalIgnoreCase);
}
