using System.Globalization;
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

    // Допускает форматирование вызова (пробелы, перенос строки) и не привязан к точной строке.
    private static readonly Regex EdgeToEdgeApplyPattern = new(
        @"EdgeToEdgeInsets\s*\.\s*Apply\s*\(\s*this\s*\)\s*;",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void Manifest_использует_тему_Theme_BabyMonitor()
    {
        var manifest = XDocument.Load(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/AndroidManifest.xml"));
        var applications = manifest.Root?
            .Elements()
            .Where(element => element.Name.LocalName == "application")
            .ToList() ?? [];
        Assert.True(
            applications.Count == 1,
            $"AndroidManifest.xml: ожидался ровно один <application>, найдено {applications.Count}.");
        var application = applications[0];
        var theme = (string?)application.Attribute(AndroidNamespace + "theme");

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
        // Явный список экранов: проверка не выводит имя Activity из имени layout-файла
        // (чтобы переименование файла не давало ложный провал/пропуск).
        var screens = new (string ActivityFile, string LayoutFile)[]
        {
            ("MainActivity.cs", "activity_main.xml"),
            ("MonitoringActivity.cs", "activity_monitoring.xml"),
            ("PairingActivity.cs", "activity_pairing.xml"),
            ("UpdateActivity.cs", "activity_update.xml"),
            ("DiagnosticsActivity.cs", "activity_diagnostics.xml"),
            ("TutorialActivity.cs", "activity_tutorial.xml"),
            ("AboutActivity.cs", "activity_about.xml"),
            ("SettingsActivity.cs", "activity_settings.xml"),
            ("BatterySetupActivity.cs", "activity_battery_setup.xml"),
        };

        var violations = new List<string>();
        foreach (var (activityFile, layoutFile) in screens)
        {
            var layoutPath = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/layout/" + layoutFile);
            if (!File.Exists(layoutPath))
            {
                violations.Add($"{layoutFile}: не найден layout экрана");
                continue;
            }

            var document = XDocument.Load(layoutPath);
            var root = document.Root;
            if (root is null || root.Name.LocalName != "ScrollView")
            {
                violations.Add($"{layoutFile}: корневой элемент должен быть ScrollView, фактически {root?.Name.LocalName ?? "<пусто>"}");
                continue;
            }

            var fitsSystemWindows = (string?)root.Attribute(AndroidNamespace + "fitsSystemWindows");
            if (string.Equals(fitsSystemWindows, "true", StringComparison.Ordinal))
            {
                violations.Add($"{layoutFile}: fitsSystemWindows=true дублирует общий edge-to-edge helper");
            }

            var activityPath = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/" + activityFile);
            if (!File.Exists(activityPath))
            {
                violations.Add($"{activityFile}: не найдена Activity");
                continue;
            }

            var source = File.ReadAllText(activityPath);
            if (!HasEdgeToEdgeApply(source))
            {
                violations.Add($"{activityFile}: нет вызова EdgeToEdgeInsets.Apply(this)");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Корни экранов должны обрабатывать WindowInsets через EdgeToEdgeInsets.Apply(this) без fitsSystemWindows: " +
            ArchitectureTestSupport.FormatList(violations));

        // Все layout-экраны должны быть перечислены в guards: новый экран без проверки не пройдёт.
        var layoutDirectory = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/layout");
        var knownLayouts = screens.Select(screen => screen.LayoutFile).ToHashSet(StringComparer.Ordinal);
        var unexpected = Directory.EnumerateFiles(layoutDirectory, "activity_*.xml")
            .Select(path => Path.GetFileName(path))
            .OfType<string>()
            .Where(name => !knownLayouts.Contains(name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();
        Assert.True(
            unexpected.Count == 0,
            "Проверка корней экранов должна покрывать все layout-экраны: " +
            ArchitectureTestSupport.FormatList(unexpected));
    }

    // Допускает форматирование вызова и не привязан к точной строке; см. EdgeToEdgeApplyPattern выше.
    private static bool HasEdgeToEdgeApply(string source) =>
        EdgeToEdgeApplyPattern.IsMatch(source);

    [Fact]
    public void Тема_задаёт_windowLightNavigationBar_для_API27()
    {
        foreach (var (relativePath, expected) in new[]
        {
            ("src/BabyMonitor.App/Resources/values-v27/themes.xml", "true"),
            ("src/BabyMonitor.App/Resources/values-night-v27/themes.xml", "false"),
        })
        {
            var path = ArchitectureTestSupport.GetPathFromRoot(relativePath);
            Assert.True(File.Exists(path), $"Файл темы не найден: {relativePath}.");
            var style = LoadStyle(path, "Theme.BabyMonitor");
            Assert.NotNull(style);
            var items = FindStyleItems(style!, "android:windowLightNavigationBar");
            Assert.True(
                items.Count == 1,
                $"{relativePath}: ожидался ровно один item android:windowLightNavigationBar, найдено {items.Count}.");
            Assert.Equal(expected, items[0].Value.Trim());
        }

        // API 24–26 не знают атрибута: в базовых values/values-night его быть не должно.
        foreach (var relativePath in new[]
        {
            "src/BabyMonitor.App/Resources/values/themes.xml",
            "src/BabyMonitor.App/Resources/values-night/themes.xml",
        })
        {
            var document = XDocument.Load(ArchitectureTestSupport.GetPathFromRoot(relativePath));
            var hasItem = document
                .Descendants()
                .Any(element => element.Name.LocalName == "item"
                    && string.Equals(
                        (string?)element.Attribute("name"),
                        "android:windowLightNavigationBar",
                        StringComparison.Ordinal));
            Assert.False(
                hasItem,
                $"{relativePath}: item android:windowLightNavigationBar допустим только в values-v27/values-night-v27.");
        }
    }

    [Fact]
    public void Базовая_тема_API24_26_задаёт_тёмный_navigationBarColor_без_windowLightNavigationBar()
    {
        var violations = new List<string>();
        foreach (var (themePath, colorsPath) in new[]
                 {
                     (
                         "src/BabyMonitor.App/Resources/values/themes.xml",
                         "src/BabyMonitor.App/Resources/values/colors.xml"),
                     (
                         "src/BabyMonitor.App/Resources/values-night/themes.xml",
                         "src/BabyMonitor.App/Resources/values-night/colors.xml"),
                 })
        {
            var fullThemePath = ArchitectureTestSupport.GetPathFromRoot(themePath);
            Assert.True(File.Exists(fullThemePath), $"Файл темы не найден: {themePath}.");

            var style = LoadStyle(fullThemePath, "Theme.BabyMonitor");
            if (style is null)
            {
                violations.Add($"{themePath}: не найден style Theme.BabyMonitor");
                continue;
            }

            var lightNavigationBarItems = FindStyleItems(style, "android:windowLightNavigationBar");
            if (lightNavigationBarItems.Count > 0)
            {
                violations.Add(
                    $"{themePath}: item android:windowLightNavigationBar допустим только в values-v27/values-night-v27 " +
                    $"(найдено {lightNavigationBarItems.Count})");
            }

            var navigationBarItems = FindStyleItems(style, "android:navigationBarColor");
            if (navigationBarItems.Count == 0)
            {
                violations.Add($"{themePath}: не задан android:navigationBarColor");
                continue;
            }

            if (navigationBarItems.Count > 1)
            {
                violations.Add(
                    $"{themePath}: item android:navigationBarColor дублируется ({navigationBarItems.Count})");
                continue;
            }

            var navigationBarColor = navigationBarItems[0].Value.Trim();
            if (string.IsNullOrWhiteSpace(navigationBarColor))
            {
                violations.Add($"{themePath}: пустой android:navigationBarColor");
                continue;
            }

            if (!TryResolveColorLuminance(navigationBarColor!, colorsPath, out var luminance))
            {
                violations.Add($"{themePath}: не удалось разрешить цвет navigationBarColor=\"{navigationBarColor}\"");
                continue;
            }

            if (luminance >= 0.5)
            {
                violations.Add(
                    $"{themePath}: navigationBarColor=\"{navigationBarColor}\" слишком светлый " +
                    $"(luminance={luminance.ToString("F2", CultureInfo.InvariantCulture)}); " +
                    "на API 24–26 нужен тёмный фон под светлые системные иконки");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Базовая тема для API 24–26 должна задавать тёмный navigationBarColor без windowLightNavigationBar: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    private static bool TryResolveColorLuminance(
        string value,
        string colorsRelativePath,
        out double luminance)
    {
        luminance = 0;
        string? hex;

        if (value.StartsWith("@color/", StringComparison.Ordinal))
        {
            var token = value["@color/".Length..].Trim();
            var colorsPath = ArchitectureTestSupport.GetPathFromRoot(colorsRelativePath);
            if (!File.Exists(colorsPath))
            {
                return false;
            }

            hex = XDocument.Load(colorsPath)
                .Descendants()
                .Where(element => element.Name.LocalName == "color"
                    && string.Equals((string?)element.Attribute("name"), token, StringComparison.Ordinal))
                .Select(element => element.Value.Trim())
                .LastOrDefault();
            if (string.IsNullOrWhiteSpace(hex))
            {
                return false;
            }
        }
        else if (value.StartsWith('#'))
        {
            hex = value;
        }
        else if (string.Equals(value, "@android:color/black", StringComparison.Ordinal))
        {
            return true;
        }
        else
        {
            return false;
        }

        var digits = hex!.TrimStart('#');
        if (digits.Length == 8)
        {
            digits = digits[2..];
        }
        else if (digits.Length == 4)
        {
            digits = digits[1..];
        }

        if (digits.Length == 3)
        {
            digits = string.Concat(digits[0], digits[0], digits[1], digits[1], digits[2], digits[2]);
        }

        if (digits.Length != 6
            || !int.TryParse(digits[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var red)
            || !int.TryParse(digits[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var green)
            || !int.TryParse(digits[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var blue))
        {
            return false;
        }

        static double Linearize(int channel)
        {
            var normalized = channel / 255.0;
            return normalized <= 0.04045
                ? normalized / 12.92
                : Math.Pow((normalized + 0.055) / 1.055, 2.4);
        }

        luminance = 0.2126 * Linearize(red) + 0.7152 * Linearize(green) + 0.0722 * Linearize(blue);
        return true;
    }

    [Fact]
    public void Keep_screen_on_остаётся_в_мониторинге_а_карточки_батареи_там_больше_нет()
    {
        var monitoring = LoadLayout("activity_monitoring.xml");
        foreach (var removedId in new[]
        {
            "@+id/monitoring_battery_card",
            "@+id/monitoring_battery_status",
            "@+id/monitoring_battery_settings",
        })
        {
            AssertNoElementById(monitoring, "activity_monitoring.xml", removedId);
        }

        var keepScreenOn = FindById(monitoring, "@+id/monitoring_keep_screen_on");
        Assert.NotNull(keepScreenOn);
        Assert.Equal("CheckBox", keepScreenOn!.Name.LocalName);
        Assert.Equal("48dp", (string?)keepScreenOn.Attribute(AndroidNamespace + "minHeight"));
        Assert.Equal("@string/monitoring_keep_screen_on", (string?)keepScreenOn.Attribute(AndroidNamespace + "text"));

        var strings = LoadStrings();
        foreach (var name in new[]
        {
            "monitoring_keep_screen_on",
            "update_progress_percent_format",
        })
        {
            Assert.True(strings.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value), $"strings.xml: нет строки {name}.");
        }

        var source = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/MonitoringActivity.cs"));
        Assert.Contains("protected override void OnResume()", source, StringComparison.Ordinal);
        Assert.Contains("WindowManagerFlags.KeepScreenOn", source, StringComparison.Ordinal);
        Assert.Contains("SharedPreferences", source, StringComparison.Ordinal);
        Assert.Contains("ApplyKeepScreenOn();", source, StringComparison.Ordinal);
        Assert.DoesNotContain("IsIgnoringBatteryOptimizations", source, StringComparison.Ordinal);
        Assert.DoesNotContain("RenderBatteryStatus();", source, StringComparison.Ordinal);
        Assert.DoesNotContain("OpenBatterySettings", source, StringComparison.Ordinal);
        Assert.DoesNotContain("monitoring_battery_", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Экран_настроек_показывает_статус_работы_в_фоне_и_открывает_системные_настройки()
    {
        var settings = LoadLayout("activity_settings.xml");
        var batteryStatus = FindById(settings, "@+id/settings_background_status");
        Assert.NotNull(batteryStatus);
        Assert.Equal("TextView", batteryStatus!.Name.LocalName);
        Assert.Equal("polite", (string?)batteryStatus.Attribute(AndroidNamespace + "accessibilityLiveRegion"));
        Assert.Equal("@color/on_primary_container", (string?)batteryStatus.Attribute(AndroidNamespace + "textColor"));
        var defaultStatusText = (string?)batteryStatus.Attribute(AndroidNamespace + "text");
        Assert.Contains(
            defaultStatusText,
            new[]
            {
                "@string/settings_battery_status_optimized",
                "@string/settings_battery_status_restricted",
                "@string/settings_battery_status_allowed",
                "@string/settings_battery_status_unknown",
            },
            StringComparer.Ordinal);

        var openButton = FindById(settings, "@+id/settings_background_open");
        Assert.NotNull(openButton);
        Assert.Equal("Button", openButton!.Name.LocalName);

        var strings = LoadStrings();
        foreach (var name in new[]
        {
            "settings_battery_status_allowed",
            "settings_battery_status_optimized",
            "settings_battery_status_restricted",
            "settings_battery_status_unknown",
            "settings_battery_status_check_settings",
        })
        {
            Assert.True(strings.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value), $"strings.xml: нет строки {name}.");
        }

        var sourcePath = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/SettingsActivity.cs");
        Assert.True(File.Exists(sourcePath), $"Не найдена Activity экрана настроек: {sourcePath}.");
        var source = File.ReadAllText(sourcePath);
        Assert.Contains("BatteryStatusText", source, StringComparison.Ordinal);
        Assert.Contains("protected override void OnResume()", source, StringComparison.Ordinal);
        Assert.Contains("RenderBatteryStatus();", source, StringComparison.Ordinal);

        var statusTextPath = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Presentation/BatteryStatusText.cs");
        Assert.True(File.Exists(statusTextPath), $"Не найден маппинг статусов батареи: {statusTextPath}.");
        var statusTextSource = File.ReadAllText(statusTextPath);
        Assert.Contains("IsIgnoringBatteryOptimizations", statusTextSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Карточка_DND_Parent_имеет_элементы_и_строки()
    {
        var monitoring = LoadLayout("activity_monitoring.xml");
        var dndCard = FindById(monitoring, "@+id/monitoring_dnd_card");
        Assert.NotNull(dndCard);
        Assert.Equal("gone", (string?)dndCard!.Attribute(AndroidNamespace + "visibility"));

        var dndStatus = FindById(monitoring, "@+id/monitoring_dnd_status");
        Assert.NotNull(dndStatus);
        Assert.Equal("polite", (string?)dndStatus!.Attribute(AndroidNamespace + "accessibilityLiveRegion"));
        Assert.Equal("@string/monitoring_dnd_status_not_granted", (string?)dndStatus.Attribute(AndroidNamespace + "text"));

        var dndButton = FindById(monitoring, "@+id/monitoring_dnd_settings");
        Assert.NotNull(dndButton);
        Assert.Equal("@string/monitoring_dnd_button", (string?)dndButton!.Attribute(AndroidNamespace + "text"));
        Assert.Equal("@string/cd_monitoring_dnd_settings", (string?)dndButton.Attribute(AndroidNamespace + "contentDescription"));

        var strings = LoadStrings();
        foreach (var name in new[]
        {
            "monitoring_dnd_title",
            "monitoring_dnd_body",
            "monitoring_dnd_button",
            "monitoring_dnd_status_granted",
            "monitoring_dnd_status_not_granted",
            "cd_monitoring_dnd_settings",
        })
        {
            Assert.True(strings.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value), $"strings.xml: нет строки {name}.");
        }

        var activitySource = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/MonitoringActivity.cs"));
        Assert.Contains("AndroidNotificationPolicyAccess", activitySource, StringComparison.Ordinal);
        Assert.Contains("RenderDndStatus", activitySource, StringComparison.Ordinal);
        Assert.Contains("monitoring_dnd_card", activitySource, StringComparison.Ordinal);

        var serviceSource = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs"));
        Assert.Contains("SetBypassDnd", serviceSource, StringComparison.Ordinal);
        Assert.Contains("IsGranted", serviceSource, StringComparison.Ordinal);
        Assert.Contains("SetFullScreenIntent", serviceSource, StringComparison.Ordinal);

        var helperPath = "src/BabyMonitor.Platform.Android/Notifications/AndroidNotificationPolicyAccess.cs";
        Assert.True(File.Exists(ArchitectureTestSupport.GetPathFromRoot(helperPath)), "Не найден AndroidNotificationPolicyAccess.");
        var helperSource = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(helperPath));
        Assert.Contains("IsNotificationPolicyAccessGranted", helperSource, StringComparison.Ordinal);
        Assert.Contains("ActionNotificationPolicyAccessSettings", helperSource, StringComparison.Ordinal);
        Assert.EndsWith("\n", helperSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Карточка_full_screen_alarm_Parent_имеет_элементы_и_строки()
    {
        var monitoring = LoadLayout("activity_monitoring.xml");
        var fullScreenCard = FindById(monitoring, "@+id/monitoring_full_screen_card");
        Assert.NotNull(fullScreenCard);
        Assert.Equal("gone", (string?)fullScreenCard!.Attribute(AndroidNamespace + "visibility"));

        var fullScreenStatus = FindById(monitoring, "@+id/monitoring_full_screen_status");
        Assert.NotNull(fullScreenStatus);
        Assert.Equal("polite", (string?)fullScreenStatus!.Attribute(AndroidNamespace + "accessibilityLiveRegion"));
        Assert.Equal("@string/monitoring_full_screen_status_not_granted", (string?)fullScreenStatus.Attribute(AndroidNamespace + "text"));

        var fullScreenButton = FindById(monitoring, "@+id/monitoring_full_screen_settings");
        Assert.NotNull(fullScreenButton);
        Assert.Equal("@string/monitoring_full_screen_button", (string?)fullScreenButton!.Attribute(AndroidNamespace + "text"));
        Assert.Equal("@string/cd_monitoring_full_screen_settings", (string?)fullScreenButton.Attribute(AndroidNamespace + "contentDescription"));

        var strings = LoadStrings();
        foreach (var name in new[]
        {
            "monitoring_full_screen_title",
            "monitoring_full_screen_body",
            "monitoring_full_screen_button",
            "monitoring_full_screen_status_granted",
            "monitoring_full_screen_status_not_granted",
            "cd_monitoring_full_screen_settings",
        })
        {
            Assert.True(strings.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value), $"strings.xml: нет строки {name}.");
        }

        var activitySource = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/MonitoringActivity.cs"));
        Assert.Contains("RenderFullScreenStatus", activitySource, StringComparison.Ordinal);
        Assert.Contains("monitoring_full_screen_card", activitySource, StringComparison.Ordinal);
        Assert.Contains("OpenFullScreenSettings", activitySource, StringComparison.Ordinal);

        var serviceSource = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs"));
        Assert.Contains("CanUseFullScreenIntent", serviceSource, StringComparison.Ordinal);
        Assert.Contains("SetFullScreenIntent", serviceSource, StringComparison.Ordinal);

        var helperSource = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.Platform.Android/Notifications/AndroidNotificationPolicyAccess.cs"));
        Assert.Contains("CanUseFullScreenIntent", helperSource, StringComparison.Ordinal);
        Assert.Contains("ActionManageAppUseFullScreenIntent", helperSource, StringComparison.Ordinal);
        Assert.Contains("IsAndroidVersionAtLeast(34)", helperSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Экран_обновления_показывает_числовой_процент()
    {
        var layout = LoadLayout("activity_update.xml");
        var text = FindById(layout, "@+id/update_progress_text");
        Assert.NotNull(text);
        Assert.Equal("TextView", text!.Name.LocalName);
        Assert.Null(text.Attribute(AndroidNamespace + "accessibilityLiveRegion"));
        Assert.Equal("gone", (string?)text.Attribute(AndroidNamespace + "visibility"));

        var progress = FindById(layout, "@+id/update_progress");
        Assert.NotNull(progress);
        Assert.Null(progress!.Attribute(AndroidNamespace + "contentDescription"));
        Assert.Equal("no", (string?)progress.Attribute(AndroidNamespace + "importantForAccessibility"));

        var source = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/UpdateActivity.cs"));
        Assert.Contains("update_progress_text", source, StringComparison.Ordinal);
        Assert.Contains("update_progress_percent_format", source, StringComparison.Ordinal);
        Assert.DoesNotContain(".ContentDescription", source, StringComparison.Ordinal);
        Assert.Contains("AnnounceForAccessibility", source, StringComparison.Ordinal);
        Assert.Contains("ProgressAnnounceMilestones", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Тексты_диагностики_сопряжения_и_onboarding_понятны()
    {
        var strings = LoadStrings();

        Assert.Equal(
            "Метрики: отправлено {0} · получено {1} · переподключений {2} · время работы {3}",
            strings["diagnostics_telemetry_format"]);
        Assert.DoesNotContain("↑", strings["diagnostics_telemetry_format"], StringComparison.Ordinal);
        Assert.DoesNotContain("↓", strings["diagnostics_telemetry_format"], StringComparison.Ordinal);

        Assert.Equal(
            "Диагностика показывает состояние звука и связи без аудиоданных и личных данных.",
            strings["diagnostics_media_note"]);
        Assert.DoesNotContain("signaling", strings["diagnostics_media_note"], StringComparison.Ordinal);
        Assert.DoesNotContain("media", strings["diagnostics_media_note"], StringComparison.Ordinal);

        Assert.Equal(
            "Если камера не сработала, вставьте текст QR-кода в поле ниже.",
            strings["pairing_paste_hint"]);
        Assert.Equal("Вставьте текст QR-кода", strings["pairing_paste_field_hint"]);

        Assert.Contains("Без аккаунта и облака", strings["tutorial_step1_body"], StringComparison.Ordinal);
        Assert.Contains("не записывается", strings["tutorial_step1_body"], StringComparison.Ordinal);
    }

    [Fact]
    public void Дубликат_monitoring_status_initial_удалён_и_используется_monitoring_state_initial()
    {
        var strings = LoadStrings();
        Assert.False(strings.ContainsKey("monitoring_status_initial"));
        Assert.True(
            strings.TryGetValue("monitoring_state_initial", out var value) && !string.IsNullOrWhiteSpace(value),
            "strings.xml: нет строки monitoring_state_initial.");

        var status = FindById(LoadLayout("activity_monitoring.xml"), "@+id/monitoring_status");
        Assert.NotNull(status);
        Assert.Equal("@string/monitoring_state_initial", (string?)status!.Attribute(AndroidNamespace + "text"));

        Assert.False(strings.ContainsKey("cd_role_child"));
        Assert.False(strings.ContainsKey("cd_role_parent"));
    }

    [Fact]
    public void Поле_вставки_не_перекрывается_клавиатурой_на_pairing()
    {
        var source = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/PairingActivity.cs"));
        Assert.Contains("SoftInput.AdjustResize", source, StringComparison.Ordinal);
        var helper = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/EdgeToEdgeInsets.cs"));
        Assert.Contains("WindowInsets.Type.Ime()", helper, StringComparison.Ordinal);
        Assert.DoesNotContain("SystemWindowInsetBottom", helper, StringComparison.Ordinal);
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

    private static void AssertNoElementById(XDocument document, string fileName, string id)
    {
        var matches = document.Descendants()
            .Where(element => string.Equals(
                (string?)element.Attribute(AndroidNamespace + "id"),
                id,
                StringComparison.Ordinal))
            .ToList();
        Assert.True(
            matches.Count == 0,
            $"{fileName}: элемент с android:id=\"{id}\" должен быть удалён из экрана мониторинга " +
            $"(перенесён в activity_settings.xml), найдено {matches.Count}.");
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
    public void Live_regions_настроены_для_status_и_error_экранов()
    {
        var violations = new List<string>();

        foreach (var (fileName, id, expectedRegion) in new[]
        {
            ("activity_monitoring.xml", "@+id/monitoring_status", "polite"),
            ("activity_monitoring.xml", "@+id/monitoring_error", "polite"),
            ("activity_pairing.xml", "@+id/pairing_status", "polite"),
            ("activity_pairing.xml", "@+id/pairing_error", "assertive"),
            ("activity_update.xml", "@+id/update_status", "polite"),
            ("activity_update.xml", "@+id/update_error", "assertive"),
            ("activity_diagnostics.xml", "@+id/diagnostics_error", "polite"),
        })
        {
            var element = FindSingleElement(
                LoadLayout(fileName).Descendants().Where(candidate =>
                    string.Equals((string?)candidate.Attribute(AndroidNamespace + "id"), id, StringComparison.Ordinal)),
                $"{fileName}:{id}");
            if (element is null)
            {
                violations.Add($"{fileName}: не найден элемент {id}");
                continue;
            }

            var region = (string?)element.Attribute(AndroidNamespace + "accessibilityLiveRegion");
            if (!string.Equals(region, expectedRegion, StringComparison.Ordinal))
            {
                violations.Add($"{fileName}:{id} android:accessibilityLiveRegion=\"{region ?? "<не задано>"}\" — ожидался {expectedRegion}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Live-region статусов/ошибок не соответствуют требованиям доступности: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Поле_вставки_QR_использует_подсказку_и_маскирование()
    {
        var layout = LoadLayout("activity_pairing.xml");
        var paste = FindSingleElement(
            layout.Descendants().Where(element =>
                element.Name.LocalName == "EditText"
                && string.Equals((string?)element.Attribute(AndroidNamespace + "id"), "@+id/pairing_paste", StringComparison.Ordinal)),
            "activity_pairing.xml: EditText @+id/pairing_paste");
        Assert.NotNull(paste);
        Assert.Equal("@string/pairing_paste_field_hint", (string?)paste!.Attribute(AndroidNamespace + "hint"));
        Assert.Equal("textPassword", (string?)paste.Attribute(AndroidNamespace + "inputType"));
        Assert.Equal("@drawable/bg_input", (string?)paste.Attribute(AndroidNamespace + "background"));
        Assert.False(string.IsNullOrWhiteSpace((string?)paste.Attribute(AndroidNamespace + "padding")));

        var pasteHint = FindById(layout, "@+id/pairing_paste_hint");
        Assert.NotNull(pasteHint);
        Assert.Equal("@string/pairing_paste_hint", (string?)pasteHint!.Attribute(AndroidNamespace + "text"));
        Assert.True(LoadStrings().ContainsKey("pairing_paste_field_hint"));
        Assert.True(LoadStrings().ContainsKey("pairing_paste_hint"));
    }

    [Fact]
    public void Подсказка_камеры_имеет_читаемую_подложку()
    {
        var hint = FindSingleElement(
            LoadLayout("activity_pairing.xml").Descendants().Where(element =>
                element.Name.LocalName == "TextView"
                && string.Equals((string?)element.Attribute(AndroidNamespace + "id"), "@+id/pairing_camera_hint", StringComparison.Ordinal)),
            "activity_pairing.xml: TextView @+id/pairing_camera_hint");
        Assert.NotNull(hint);
        Assert.Equal("@drawable/bg_camera_hint_scrim", (string?)hint!.Attribute(AndroidNamespace + "background"));
        Assert.False(string.IsNullOrWhiteSpace((string?)hint.Attribute(AndroidNamespace + "padding")));

        var drawablePath = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/drawable/bg_camera_hint_scrim.xml");
        Assert.True(File.Exists(drawablePath), $"Не найден drawable подложки: {drawablePath}.");
        var drawable = XDocument.Load(drawablePath);
        Assert.Equal("shape", drawable.Root?.Name.LocalName);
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

            var ripple = FindSingleElement(
                XDocument.Load(path).Descendants().Where(element => element.Name.LocalName == "ripple"),
                $"{relativePath}: ripple");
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

    private static XDocument LoadLayout(string fileName)
    {
        var path = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/layout/" + fileName);
        Assert.True(File.Exists(path), $"Не найден layout: {fileName}.");
        return XDocument.Load(path);
    }

    private static XElement? FindSingleElement(IEnumerable<XElement> elements, string description)
    {
        var matches = elements.ToList();
        Assert.True(
            matches.Count <= 1,
            $"{description}: ожидался один элемент, найдено {matches.Count}; дубликат недопустим.");
        return matches.Count == 1 ? matches[0] : null;
    }

    private static IReadOnlyList<XElement> FindStyleItems(XElement style, string itemName) =>
        style.Elements()
            .Where(element => element.Name.LocalName == "item"
                && string.Equals(
                    (string?)element.Attribute("name"),
                    itemName,
                    StringComparison.Ordinal))
            .ToList();

    private static XElement? LoadStyle(string xmlPath, string styleName)
    {
        var matches = XDocument.Load(xmlPath)
            .Descendants()
            .Where(element => element.Name.LocalName == "style"
                && string.Equals((string?)element.Attribute("name"), styleName, StringComparison.Ordinal))
            .ToList();
        Assert.True(
            matches.Count <= 1,
            $"{xmlPath}: style '{styleName}' должен быть уникальным, найдено {matches.Count}.");
        return matches.Count == 1 ? matches[0] : null;
    }

    private static Dictionary<string, string> LoadStrings()
    {
        var entries = XDocument.Load(
                ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/values/strings.xml"))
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
            "strings.xml: дубликаты строк недопустимы: " +
            ArchitectureTestSupport.FormatList(duplicates));

        return entries.ToDictionary(item => item.Name!, item => item.Value, StringComparer.Ordinal);
    }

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
