using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Phase 1.1 «Фундамент темы»: манифест использует Theme.BabyMonitor, светлая и тёмная темы
/// объявлены на платформенных родителях Material, палитра содержит токены ролей, базовые drawable
/// компонентов существуют, пользовательские кнопки не написаны ALL CAPS, корни экранов учитывают
/// системные отступы, а строки ошибок не содержат технических форматов вида «{0}: {1}».
/// </summary>
public sealed class ThemeResourcesTests
{
    private const string AndroidNamespaceUri = "http://schemas.android.com/apk/res/android";
    private static readonly XNamespace AndroidNamespace = AndroidNamespaceUri;

    private static readonly string[] ThemeTokens =
    [
        "primary",
        "on_primary",
        "primary_container",
        "surface",
        "surface_variant",
        "on_surface",
        "outline",
        "error",
        "monitoring_error_color",
    ];

    private static readonly string[] ComponentDrawables =
    [
        "bg_card.xml",
        "bg_button_primary.xml",
        "bg_button_secondary.xml",
        "bg_button_text.xml",
        "bg_input.xml",
        "bg_info_card.xml",
        "level_meter.xml",
    ];

    private static readonly string[] UserButtonStrings =
    [
        "update_check_button",
        "update_install_button",
    ];

    private static readonly Regex AllCapsValue = new(
        @"^[A-ZА-ЯЁ0-9\s\-]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex TechnicalFormat = new(
        @"\{\d+\}\s*:\s*\{\d+\}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void Manifest_использует_тему_Theme_BabyMonitor()
    {
        var manifest = XDocument.Load(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/AndroidManifest.xml"));
        var application = manifest.Root?.Elements().SingleOrDefault(element => element.Name.LocalName == "application");

        Assert.NotNull(application);
        var theme = (string?)application!.Attribute(AndroidNamespace + "theme");

        Assert.True(
            string.Equals(theme, "@style/Theme.BabyMonitor", StringComparison.Ordinal),
            $"У <application> ожидалось android:theme=\"@style/Theme.BabyMonitor\", фактически \"{theme ?? "<не задано>"}\".");
    }

    [Fact]
    public void Светлая_тема_объявлена_в_values_themes()
    {
        var path = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/values/themes.xml");
        Assert.True(File.Exists(path), $"Файл светлой темы не найден: {path}.");

        var style = LoadStyle(path, "Theme.BabyMonitor");
        Assert.NotNull(style);

        var parent = (string?)style!.Attribute("parent") ?? string.Empty;
        Assert.True(
            parent is "android:Theme.Material.Light" or "@android:style/Theme.Material.Light",
            $"Ожидался parent android:Theme.Material.Light (платформенный, с ActionBar), фактически \"{parent}\".");
        Assert.DoesNotContain("NoActionBar", parent, StringComparison.Ordinal);
    }

    [Fact]
    public void Тёмная_тема_объявлена_в_values_night_themes()
    {
        var path = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/values-night/themes.xml");
        Assert.True(File.Exists(path), $"Файл тёмной темы не найден: {path}.");

        var style = LoadStyle(path, "Theme.BabyMonitor");
        Assert.NotNull(style);

        var parent = (string?)style!.Attribute("parent") ?? string.Empty;
        Assert.True(
            parent is "android:Theme.Material" or "@android:style/Theme.Material",
            $"Ожидался parent android:Theme.Material (тёмный платформенный), фактически \"{parent}\".");
        Assert.DoesNotContain("Light", parent, StringComparison.Ordinal);
        Assert.DoesNotContain("NoActionBar", parent, StringComparison.Ordinal);
    }

    [Fact]
    public void Палитра_содержит_токены_в_светлой_и_тёмной_теме()
    {
        foreach (var relativePath in new[]
        {
            "src/BabyMonitor.App/Resources/values/colors.xml",
            "src/BabyMonitor.App/Resources/values-night/colors.xml",
        })
        {
            var path = ArchitectureTestSupport.GetPathFromRoot(relativePath);
            Assert.True(File.Exists(path), $"Файл палитры не найден: {path}.");

            var colors = XDocument.Load(path)
                .Descendants()
                .Where(element => element.Name.LocalName == "color")
                .Select(element => (string?)element.Attribute("name"))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!)
                .ToHashSet(StringComparer.Ordinal);

            var missing = ThemeTokens.Where(token => !colors.Contains(token)).ToList();
            Assert.True(
                missing.Count == 0,
                $"{relativePath}: отсутствуют токены {ArchitectureTestSupport.FormatList(missing)}; " +
                $"фактически {ArchitectureTestSupport.FormatList(colors)}.");
        }
    }

    [Fact]
    public void Базовые_drawable_компонентов_существуют()
    {
        var drawableDirectory = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/drawable");
        var missing = ComponentDrawables
            .Where(fileName => !File.Exists(Path.Combine(drawableDirectory, fileName)))
            .ToList();

        Assert.True(
            missing.Count == 0,
            $"В Resources/drawable отсутствуют drawable: {ArchitectureTestSupport.FormatList(missing)}.");
    }

    [Fact]
    public void Пользовательские_строки_не_написаны_капсом()
    {
        var strings = LoadStrings();

        foreach (var name in UserButtonStrings)
        {
            Assert.True(strings.TryGetValue(name, out var value), $"Строка '{name}' не найдена в strings.xml.");
            Assert.False(
                IsAllCaps(value),
                $"Кнопка '{name}' = \"{value}\" написана ALL CAPS; ожидался sentence case.");
        }

        var violations = strings
            .Where(pair => pair.Value.Length > 3
                && IsAllCaps(pair.Value)
                && !IsAllowedAbbreviation(pair.Value))
            .Select(pair => $"{pair.Key}=\"{pair.Value}\"")
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Пользовательские строки не должны быть написаны ALL CAPS: " + ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Корни_экранов_учитывают_системные_отступы()
    {
        var layoutDirectory = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/layout");
        var files = Directory.EnumerateFiles(layoutDirectory, "activity_*.xml").OrderBy(path => path, StringComparer.Ordinal).ToList();
        Assert.NotEmpty(files);

        var violations = new List<string>();
        foreach (var path in files)
        {
            var document = XDocument.Load(path);
            var root = document.Root;
            var fileName = Path.GetFileName(path);

            if (root is null || root.Name.LocalName != "ScrollView")
            {
                violations.Add($"{fileName}: корневой элемент должен быть ScrollView, фактически {root?.Name.LocalName ?? "<пусто>"}");
                continue;
            }

            var fitsSystemWindows = (string?)root.Attribute(AndroidNamespace + "fitsSystemWindows");
            if (!string.Equals(fitsSystemWindows, "true", StringComparison.Ordinal))
            {
                violations.Add($"{fileName}: у корневого ScrollView android:fitsSystemWindows=\"{fitsSystemWindows ?? "<не задано>"}\"");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Корни экранов должны учитывать системные отступы: " + ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Строки_ошибок_не_содержат_технический_код()
    {
        var strings = LoadStrings();

        var violations = strings
            .Where(pair => pair.Key.EndsWith("_error_format", StringComparison.Ordinal))
            .Where(pair => TechnicalFormat.IsMatch(pair.Value))
            .Select(pair => $"{pair.Key}=\"{pair.Value}\"")
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Строки ошибок не должны содержать технические форматы вида «{0}: {1}»: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Текст_на_информационных_карточках_использует_контрастный_токен()
    {
        var layoutDirectory = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/layout");
        var files = Directory.EnumerateFiles(layoutDirectory, "activity_*.xml")
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(files);

        const string expectedColor = "@color/on_primary_container";
        var violations = new List<string>();

        foreach (var path in files)
        {
            var fileName = Path.GetFileName(path);
            var document = XDocument.Load(path);

            foreach (var card in document.Descendants()
                         .Where(element => string.Equals(
                             (string?)element.Attribute(AndroidNamespace + "background"),
                             "@drawable/bg_info_card",
                             StringComparison.Ordinal)))
            {
                var textViews = card.Descendants()
                    .Where(element => element.Name.LocalName == "TextView")
                    .ToList();

                foreach (var textView in textViews)
                {
                    var textColor = (string?)textView.Attribute(AndroidNamespace + "textColor");
                    if (!string.Equals(textColor, expectedColor, StringComparison.Ordinal))
                    {
                        var id = (string?)textView.Attribute(AndroidNamespace + "id") ?? "<без id>";
                        violations.Add($"{fileName}:{id} android:textColor=\"{textColor ?? "<не задано>"}\"");
                    }
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"TextView внутри bg_info_card должен иметь android:textColor=\"{expectedColor}\": " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Ripple_кнопок_использует_полупрозрачные_токены()
    {
        var violations = new List<string>();
        var colorRegex = new Regex(@"^#([0-9A-Fa-f]{2})[0-9A-Fa-f]{6}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        foreach (var relativePath in new[]
        {
            "src/BabyMonitor.App/Resources/values/colors.xml",
            "src/BabyMonitor.App/Resources/values-night/colors.xml",
        })
        {
            var path = ArchitectureTestSupport.GetPathFromRoot(relativePath);
            Assert.True(File.Exists(path), $"Файл палитры не найден: {path}.");

            var colors = XDocument.Load(path)
                .Descendants()
                .Where(element => element.Name.LocalName == "color")
                .Select(element => (Name: (string?)element.Attribute("name"), Value: element.Value.Trim()))
                .Where(item => !string.IsNullOrWhiteSpace(item.Name))
                .GroupBy(item => item.Name!, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.Ordinal);

            foreach (var token in new[] { "ripple_on_primary", "ripple_primary" })
            {
                if (!colors.TryGetValue(token, out var value))
                {
                    violations.Add($"{relativePath}: нет цвета {token}");
                    continue;
                }

                var match = colorRegex.Match(value);
                if (!match.Success)
                {
                    violations.Add($"{relativePath}:{token}=\"{value}\" — ожидался 8-значный hex #AARRGGBB");
                    continue;
                }

                var alpha = match.Groups[1].Value;
                if (alpha is "FF" or "ff" or "00")
                {
                    violations.Add($"{relativePath}:{token}=\"{value}\" — альфа {alpha} не является полупрозрачной");
                }
            }
        }

        foreach (var (relativePath, expectedToken) in new[]
        {
            ("src/BabyMonitor.App/Resources/drawable/bg_button_primary.xml", "@color/ripple_on_primary"),
            ("src/BabyMonitor.App/Resources/drawable/bg_button_secondary.xml", "@color/ripple_primary"),
            ("src/BabyMonitor.App/Resources/drawable/bg_button_text.xml", "@color/ripple_primary"),
        })
        {
            var path = ArchitectureTestSupport.GetPathFromRoot(relativePath);
            Assert.True(File.Exists(path), $"Drawable не найден: {path}.");

            var ripple = XDocument.Load(path)
                .Descendants()
                .SingleOrDefault(element => element.Name.LocalName == "ripple");
            var color = ripple is null ? null : (string?)ripple.Attribute(AndroidNamespace + "color");
            if (!string.Equals(color, expectedToken, StringComparison.Ordinal))
            {
                violations.Add($"{relativePath}: ripple android:color=\"{color ?? "<не задано>"}\" — ожидался \"{expectedToken}\"");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Ripple кнопок должен использовать полупрозрачные токены рипл-эффекта: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    private static XElement? LoadStyle(string xmlPath, string styleName) =>
        XDocument.Load(xmlPath)
            .Descendants()
            .Where(element => element.Name.LocalName == "style")
            .SingleOrDefault(element => string.Equals((string?)element.Attribute("name"), styleName, StringComparison.Ordinal));

    private static Dictionary<string, string> LoadStrings() =>
        XDocument.Load(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/values/strings.xml"))
            .Descendants()
            .Where(element => element.Name.LocalName == "string")
            .Select(element => (Name: (string?)element.Attribute("name"), Value: element.Value))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .ToDictionary(item => item.Name!, item => item.Value, StringComparer.Ordinal);

    private static bool IsAllCaps(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0 || !trimmed.Any(char.IsLetter))
        {
            return false;
        }

        if (!AllCapsValue.IsMatch(trimmed))
        {
            return false;
        }

        return trimmed.Any(char.IsUpper);
    }

    private static bool IsAllowedAbbreviation(string value)
    {
        var words = value.Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries);
        return words.All(word =>
            AllCapsValue.IsMatch(word) && word.Length <= 2
            || string.Equals(word, "Wi", StringComparison.Ordinal)
            || string.Equals(word, "QR", StringComparison.Ordinal));
    }
}
