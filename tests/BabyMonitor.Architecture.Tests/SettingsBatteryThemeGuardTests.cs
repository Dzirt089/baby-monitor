using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты задачи «Настройки: настройка батареи, мастер первого запуска и выбор темы»
/// (2027-01-01): кнопка «Настройки» на главном экране для всех ролей, перенос карточки батареи
/// из мониторинга в отдельный экран, пункты фоновой работы/автозагрузки/косвенного запуска и
/// статусы, платформенный адаптер батареи без новых разрешений и resolveActivity, мастер
/// первого запуска с флагом battery_setup_seen, стор темы и ThemedActivity без AppCompat,
/// строки, лейауты и доступность. Тесты читают исходники/ресурсы как текст и не ссылаются на
/// новые типы, чтобы компилироваться до появления продакшн-кода (RED-этап TDD).
/// </summary>
public sealed class SettingsBatteryThemeGuardTests
{
    private const string AndroidNamespaceUri = "http://schemas.android.com/apk/res/android";
    private static readonly XNamespace AndroidNamespace = AndroidNamespaceUri;

    private static readonly string[] AllowedButtonStyles =
    [
        "@style/Widget.BabyMonitor.Button.Primary",
        "@style/Widget.BabyMonitor.Button.Secondary",
        "@style/Widget.BabyMonitor.Button.Text",
    ];

    private static readonly string[] RequiredSettingsStrings =
    [
        "settings_title",
        "settings_battery_title",
        "settings_battery_body",
        "settings_background_title",
        "settings_background_body",
        "settings_background_open",
        "settings_autostart_title",
        "settings_autostart_body",
        "settings_autostart_open",
        "settings_secondary_launch_title",
        "settings_secondary_launch_body",
        "settings_secondary_launch_open",
        "settings_battery_wizard_open",
        "settings_battery_status_allowed",
        "settings_battery_status_optimized",
        "settings_battery_status_restricted",
        "settings_battery_status_unknown",
        "settings_battery_status_check_settings",
        "settings_theme_title",
        "settings_theme_system",
        "settings_theme_light",
        "settings_theme_dark",
        "battery_wizard_step_format",
        "battery_wizard_step1_title",
        "battery_wizard_step1_body",
        "battery_wizard_step2_title",
        "battery_wizard_step2_body",
        "battery_wizard_step3_title",
        "battery_wizard_step3_body",
        "battery_wizard_open_battery",
        "battery_wizard_open_autostart",
        "battery_wizard_open_secondary_launch",
        "battery_wizard_next",
        "battery_wizard_done",
        "battery_wizard_skip",
        "cd_main_settings",
        "cd_settings_background_open",
        "cd_settings_autostart_open",
        "cd_settings_secondary_launch_open",
        "cd_settings_battery_wizard_open",
    ];

    private static readonly string[] RemovedDuplicateStrings =
    [
        "settings_autostart_status",
        "settings_secondary_launch_status",
        "settings_battery_wizard_title",
        "battery_wizard_status_check",
    ];

    private static readonly string[] RemovedMonitoringBatteryStrings =
    [
        "monitoring_battery_title",
        "monitoring_battery_body",
        "monitoring_battery_open",
        "monitoring_battery_status_ignoring",
        "monitoring_battery_status_restricted",
        "monitoring_battery_status_unknown",
        "cd_monitoring_battery_settings",
    ];

    private static readonly string[] OemBatteryComponents =
    [
        "com.huawei.systemmanager",
        "com.huawei.systemmanager.startupmgr.ui.StartupNormalAppListActivity",
        "com.huawei.systemmanager.appcontrol.activity.StartupAppControlActivity",
        "com.huawei.systemmanager.optimize.process.ProtectActivity",
        "com.hihonor.systemmanager",
        "com.hihonor.systemmanager.startupmgr.ui.StartupNormalAppListActivity",
        "com.miui.securitycenter",
        "com.miui.permcenter.autostart.AutoStartManagementActivity",
        "com.samsung.android.lool",
        "com.samsung.android.sm.battery.ui.BatteryActivity",
        "com.samsung.android.sm.ui.battery.BatteryActivity",
        "com.samsung.android.sm.battery.ui.usage.CheckableAppListActivity",
        "com.coloros.safecenter",
        "com.coloros.safecenter.permission.startup.StartupAppListActivity",
        "com.coloros.safecenter.startupapp.StartupAppListActivity",
        "com.oppo.safe",
        "com.oppo.safe.permission.startup.StartupAppListActivity",
        "com.oneplus.security",
        "com.oneplus.security.chainlaunch.view.ChainLaunchAppListActivity",
        "com.oplus.safecenter",
        "com.oplus.safecenter.startupapp.view.StartupAppListActivity",
        "com.iqoo.secure",
        "com.iqoo.secure.ui.phoneoptimize.AddWhiteListActivity",
        "com.iqoo.secure.ui.phoneoptimize.BgStartUpManager",
        "com.vivo.permissionmanager",
        "com.vivo.permissionmanager.activity.BgStartUpManagerActivity",
    ];

    [Fact]
    public void Главный_экран_имеет_кнопку_Настройки_и_открывает_SettingsActivity_без_гейта_роли()
    {
        var mainLayout = LoadLayout("activity_main.xml");
        var settingsButton = RequireById(mainLayout, "@+id/main_settings_button", "activity_main.xml");
        Assert.Equal("Button", settingsButton.Name.LocalName);
        Assert.Contains(
            (string?)settingsButton.Attribute("style"),
            AllowedButtonStyles,
            StringComparer.Ordinal);
        Assert.Equal("@string/settings_title", (string?)settingsButton.Attribute(AndroidNamespace + "text"));
        Assert.Equal("@string/cd_main_settings", (string?)settingsButton.Attribute(AndroidNamespace + "contentDescription"));

        var mainSource = ReadRequiredFile("src/BabyMonitor.App/MainActivity.cs");
        Assert.Contains("Resource.Id.main_settings_button", mainSource, StringComparison.Ordinal);
        Assert.Contains("typeof(SettingsActivity)", mainSource, StringComparison.Ordinal);
        Assert.Contains("OpenSettings", mainSource, StringComparison.Ordinal);

        var mainMasked = CSharpSourceScanner.Scan(mainSource).MaskedSource;
        var wiring = Regex.Match(
            mainMasked,
            @"main_settings_button[\s\S]{0,400}?(?:Click\s*\+=|SetOnClickListener)[\s\S]{0,200}?OpenSettings",
            RegexOptions.CultureInvariant);
        Assert.True(
            wiring.Success,
            "MainActivity.cs: кнопка main_settings_button должна открывать настройки через OpenSettings().");
        Assert.DoesNotContain("DeviceRole", wiring.Value, StringComparison.Ordinal);

        var openSettings = ExtractMethodBody(mainSource, "OpenSettings");
        Assert.NotNull(openSettings);
        Assert.Contains("typeof(SettingsActivity)", openSettings!, StringComparison.Ordinal);
        Assert.Contains("StartActivity", openSettings, StringComparison.Ordinal);
        Assert.DoesNotContain("DeviceRole", openSettings, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsActivity_имеет_ActionBar_EdgeToEdge_и_обновляет_статусы_через_AndroidBatterySettings()
    {
        var source = ReadRequiredFile("src/BabyMonitor.App/SettingsActivity.cs");

        var attribute = ExtractActivityAttribute(source, "SettingsActivity.cs");
        Assert.Contains("@string/settings_title", attribute, StringComparison.Ordinal);
        Assert.Matches(@"\bExported\s*=\s*false\b", attribute);
        Assert.Matches(@"\bclass\s+SettingsActivity\s*:\s*PermissionActivity\b", source);
        Assert.Matches(@"EdgeToEdgeInsets\s*\.\s*Apply\s*\(\s*this\s*\)\s*;", source);
        Assert.Contains("SetDisplayHomeAsUpEnabled(true)", source, StringComparison.Ordinal);
        Assert.Contains("OnOptionsItemSelected", source, StringComparison.Ordinal);
        Assert.Contains("Android.Resource.Id.Home", source, StringComparison.Ordinal);

        Assert.Contains("AndroidBatterySettings", source, StringComparison.Ordinal);
        foreach (var token in new[]
        {
            "BatteryStatusText",
            "settings_battery_status_check_settings",
            "settings_background_status",
            "settings_autostart_status",
            "settings_secondary_launch_status",
            "settings_background_open",
            "settings_autostart_open",
            "settings_secondary_launch_open",
            "settings_battery_wizard_open",
            "BatterySetupActivity",
        })
        {
            Assert.Contains(token, source, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("RenderFixedStatus", source, StringComparison.Ordinal);

        var onResume = ExtractMethodBody(source, "OnResume");
        Assert.NotNull(onResume);
        Assert.Matches(@"\bRender\w*\s*\(", onResume!);

        var radioGroup = ExtractFirstMatch(source, @"\bRadioGroup\b");
        Assert.NotNull(radioGroup);
        Assert.Equal("RadioGroup", radioGroup!);
        Assert.Contains("CheckedChange", source, StringComparison.Ordinal);
        Assert.Contains("theme_group", source, StringComparison.Ordinal);
        foreach (var token in new[] { "theme_system", "theme_light", "theme_dark" })
        {
            Assert.Contains(token, source, StringComparison.Ordinal);
        }

        Assert.Contains("ThemeSettingsStore", source, StringComparison.Ordinal);
        Assert.Matches(@"ThemeSettingsStore\s*\.\s*Get\w*\s*\(", source);
        Assert.Matches(@"ThemeSettingsStore\s*\.\s*(?:Set|Save|Write)\w*\s*\(", source);
        Assert.Contains("Recreate()", source, StringComparison.Ordinal);
        Assert.True(
            HasProgrammaticCheckedChangeGuard(source),
            "SettingsActivity.cs: выбор темы должен защищать RadioGroup от программного CheckedChange " +
            "(подписка после установки CheckedId/Check или флаг подавления), иначе OnCreate вызывает ложный Recreate().");
        Assert.True(
            HasInvalidCheckedIdGuard(source),
            "SettingsActivity.cs: обработчик CheckedChange должен игнорировать checkedId == -1 (нет выбранного RadioButton).");

        var cyrillic = CSharpSourceScanner.FindCyrillicUserFacingLiterals(source, "SettingsActivity.cs");
        Assert.True(
            cyrillic.Count == 0,
            "SettingsActivity.cs: русские строки должны быть в strings.xml: " +
            ArchitectureTestSupport.FormatList(cyrillic));
    }

    [Fact]
    public void SettingsActivity_предлагает_запуск_мастера_батареи()
    {
        var source = ReadRequiredFile("src/BabyMonitor.App/SettingsActivity.cs");
        Assert.Contains("settings_battery_wizard_open", source, StringComparison.Ordinal);
        Assert.Contains("typeof(BatterySetupActivity)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void BatteryStatusText_содержит_единый_маппинг_статусов_батареи()
    {
        var source = ReadRequiredFile("src/BabyMonitor.App/Presentation/BatteryStatusText.cs");
        foreach (var token in new[]
        {
            "BatteryStatusText",
            "PackageName",
            "string.IsNullOrEmpty",
            "IsIgnoringBatteryOptimizations",
            "IsBackgroundRestricted",
            "settings_battery_status_unknown",
            "settings_battery_status_optimized",
            "settings_battery_status_restricted",
            "settings_battery_status_allowed",
        })
        {
            Assert.Contains(token, source, StringComparison.Ordinal);
        }

        var batterySetup = ReadRequiredFile("src/BabyMonitor.App/BatterySetupActivity.cs");
        Assert.Contains("BatteryStatusText", batterySetup, StringComparison.Ordinal);
        Assert.DoesNotContain("MapBatteryStatusResource", batterySetup, StringComparison.Ordinal);
    }

    [Fact]
    public void Activity_settings_имеет_все_разделы_статусы_кнопки_и_радиокнопки_темы()
    {
        var layout = LoadLayout("activity_settings.xml");
        Assert.Equal("ScrollView", layout.Root?.Name.LocalName);
        Assert.NotEqual("true", (string?)layout.Root!.Attribute(AndroidNamespace + "fitsSystemWindows"));

        foreach (var textId in new[]
        {
            "settings_battery_title",
            "settings_battery_body",
            "settings_background_title",
            "settings_background_body",
            "settings_autostart_title",
            "settings_autostart_body",
            "settings_secondary_launch_title",
            "settings_secondary_launch_body",
        })
        {
            var element = RequireById(layout, "@+id/" + textId, "activity_settings.xml");
            Assert.Equal("TextView", element.Name.LocalName);
            Assert.Equal("@string/" + textId, (string?)element.Attribute(AndroidNamespace + "text"));
        }

        var backgroundStatus = RequireById(layout, "@+id/settings_background_status", "activity_settings.xml");
        Assert.Equal("TextView", backgroundStatus.Name.LocalName);
        Assert.Equal("polite", (string?)backgroundStatus.Attribute(AndroidNamespace + "accessibilityLiveRegion"));
        Assert.Contains(
            (string?)backgroundStatus.Attribute(AndroidNamespace + "text"),
            new[]
            {
                "@string/settings_battery_status_allowed",
                "@string/settings_battery_status_optimized",
                "@string/settings_battery_status_restricted",
                "@string/settings_battery_status_unknown",
            },
            StringComparer.Ordinal);
        if (HasAncestorWithBackground(backgroundStatus, "@drawable/bg_info_card"))
        {
            Assert.Equal(
                "@color/on_primary_container",
                (string?)backgroundStatus.Attribute(AndroidNamespace + "textColor"));
        }

        foreach (var statusId in new[]
        {
            "settings_autostart_status",
            "settings_secondary_launch_status",
        })
        {
            var status = RequireById(layout, "@+id/" + statusId, "activity_settings.xml");
            Assert.Equal("TextView", status.Name.LocalName);
            Assert.Equal("polite", (string?)status.Attribute(AndroidNamespace + "accessibilityLiveRegion"));
            Assert.Equal(
                "@string/settings_battery_status_check_settings",
                (string?)status.Attribute(AndroidNamespace + "text"));
        }

        foreach (var buttonId in new[]
        {
            "settings_background_open",
            "settings_autostart_open",
            "settings_secondary_launch_open",
            "settings_battery_wizard_open",
        })
        {
            var button = RequireById(layout, "@+id/" + buttonId, "activity_settings.xml");
            Assert.Equal("Button", button.Name.LocalName);
            Assert.Contains(
                (string?)button.Attribute("style"),
                AllowedButtonStyles,
                StringComparer.Ordinal);
            Assert.Equal("@string/" + buttonId, (string?)button.Attribute(AndroidNamespace + "text"));
            Assert.Equal(
                "@string/cd_" + buttonId,
                (string?)button.Attribute(AndroidNamespace + "contentDescription"));
        }

        Assert.True(
            layout.Descendants().Any(element =>
                string.Equals((string?)element.Attribute(AndroidNamespace + "text"), "@string/settings_theme_title", StringComparison.Ordinal)),
            "activity_settings.xml: раздел темы должен использовать строку @string/settings_theme_title.");

        var themeGroup = RequireById(layout, "@+id/theme_group", "activity_settings.xml");
        Assert.Equal("RadioGroup", themeGroup.Name.LocalName);
        foreach (var (radioId, textKey) in new[]
        {
            ("theme_system", "settings_theme_system"),
            ("theme_light", "settings_theme_light"),
            ("theme_dark", "settings_theme_dark"),
        })
        {
            var radio = RequireById(layout, "@+id/" + radioId, "activity_settings.xml");
            Assert.Equal("RadioButton", radio.Name.LocalName);
            Assert.True(
                themeGroup.Descendants().Contains(radio),
                $"activity_settings.xml: RadioButton @+id/{radioId} должен находиться внутри RadioGroup theme_group.");
            Assert.Equal("@string/" + textKey, (string?)radio.Attribute(AndroidNamespace + "text"));
            var minHeight = (string?)radio.Attribute(AndroidNamespace + "minHeight");
            Assert.True(
                IsAtLeast48dp(minHeight),
                $"activity_settings.xml: @+id/{radioId} android:minHeight=\"{minHeight ?? "<не задано>"}\" — " +
                "тач-цель RadioButton должна быть не меньше 48dp.");
        }

        var rawTextViolations = layout.Descendants()
            .Where(element => element.Attribute(AndroidNamespace + "text") is not null)
            .Select(element => (
                Element: element,
                Text: (string?)element.Attribute(AndroidNamespace + "text")))
            .Where(item => !string.IsNullOrWhiteSpace(item.Text) && !item.Text!.StartsWith("@string/", StringComparison.Ordinal))
            .Select(item =>
            {
                var id = (string?)item.Element.Attribute(AndroidNamespace + "id") ?? "<без id>";
                return $"{id}: android:text=\"{item.Text}\"";
            })
            .ToList();
        Assert.True(
            rawTextViolations.Count == 0,
            "activity_settings.xml: все видимые тексты должны ссылаться на @string/... из strings.xml: " +
            ArchitectureTestSupport.FormatList(rawTextViolations));

        var bottomBackViolations = layout.Descendants()
            .Where(element => element.Name.LocalName == "Button")
            .Where(button => string.Equals((string?)button.Attribute(AndroidNamespace + "id"), "@+id/settings_back", StringComparison.Ordinal)
                || string.Equals((string?)button.Attribute(AndroidNamespace + "text"), "@string/settings_back", StringComparison.Ordinal))
            .Select(button => (string?)button.Attribute(AndroidNamespace + "id") ?? "<без id>")
            .ToList();
        Assert.True(
            bottomBackViolations.Count == 0,
            "activity_settings.xml: нижняя кнопка «Назад» не нужна — используется ActionBar Up: " +
            ArchitectureTestSupport.FormatList(bottomBackViolations));
    }

    [Fact]
    public void Строки_настроек_и_мастера_объявлены_а_старые_ключи_батареи_удалены()
    {
        var strings = LoadStrings();
        var missing = RequiredSettingsStrings
            .Where(key => !strings.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();
        Assert.True(
            missing.Count == 0,
            "strings.xml: отсутствуют новые строки настроек/мастера/темы: " +
            ArchitectureTestSupport.FormatList(missing));

        var stale = RemovedMonitoringBatteryStrings
            .Where(strings.ContainsKey)
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();
        Assert.True(
            stale.Count == 0,
            "strings.xml: старые ключи карточки батареи мониторинга должны быть удалены/перенесены: " +
            ArchitectureTestSupport.FormatList(stale));

        var duplicates = RemovedDuplicateStrings
            .Where(strings.ContainsKey)
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();
        Assert.True(
            duplicates.Count == 0,
            "strings.xml: удалённые дубли/мёртвые строки должны отсутствовать: " +
            ArchitectureTestSupport.FormatList(duplicates));
    }

    [Fact]
    public void AndroidBatterySettings_содержит_точные_OEM_компоненты_без_resolveActivity_и_новых_разрешений()
    {
        const string relativePath = "src/BabyMonitor.Platform.Android/Power/AndroidBatterySettings.cs";
        var source = ReadRequiredFile(relativePath);
        var masked = CSharpSourceScanner.Scan(source).MaskedSource;

        foreach (var token in new[]
        {
            "IsIgnoringBatteryOptimizations",
            "IsBackgroundRestricted",
            "ActionIgnoreBatteryOptimizationSettings",
            "ActionApplicationDetailsSettings",
            "StartActivity",
            "ActivityNotFoundException",
            "SecurityException",
        })
        {
            Assert.Contains(token, source, StringComparison.Ordinal);
        }

        var missingComponents = OemBatteryComponents
            .Where(component => !source.Contains(component, StringComparison.Ordinal))
            .ToList();
        Assert.True(
            missingComponents.Count == 0,
            "AndroidBatterySettings.cs: отсутствуют точные OEM-компоненты из спеки §6: " +
            ArchitectureTestSupport.FormatList(missingComponents));

        var allowed = OemBatteryComponents.ToHashSet(StringComparer.Ordinal);
        var literals = CSharpSourceScanner.Scan(source).Literals;
        var unknownComponents = literals
            .Select(literal => literal.Content)
            .Where(content => content.StartsWith("com.", StringComparison.Ordinal))
            .Where(content => !allowed.Contains(content))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        Assert.True(
            unknownComponents.Count == 0,
            "AndroidBatterySettings.cs: в адаптере есть компоненты, которых нет в спеке §6 (выдуманные классы запрещены): " +
            ArchitectureTestSupport.FormatList(unknownComponents));

        foreach (var forbidden in new[]
        {
            "ResolveActivity",
            "REQUEST_IGNORE_BATTERY_OPTIMIZATIONS",
            "RECEIVE_BOOT_COMPLETED",
            "QUERY_ALL_PACKAGES",
        })
        {
            Assert.DoesNotContain(forbidden, masked, StringComparison.Ordinal);
        }

        var manifest = LoadXml("src/BabyMonitor.App/AndroidManifest.xml");
        var permissions = manifest.Descendants()
            .Where(element => element.Name.LocalName == "uses-permission")
            .Select(element => (string?)element.Attribute(AndroidNamespace + "name"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToList();
        foreach (var forbiddenPermission in new[]
        {
            "android.permission.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS",
            "android.permission.RECEIVE_BOOT_COMPLETED",
            "android.permission.QUERY_ALL_PACKAGES",
        })
        {
            Assert.DoesNotContain(forbiddenPermission, permissions, StringComparer.Ordinal);
        }
    }

    [Fact]
    public void Поток_мастера_батареи_хранит_флаг_и_запускается_один_раз_после_обучения()
    {
        var storeSource = ReadRequiredFile("src/BabyMonitor.App/Composition/BatterySetupSettingsStore.cs");
        foreach (var token in new[] { "babymonitor_ui", "battery_setup_seen", "IsSeen", "MarkSeen" })
        {
            Assert.Contains(token, storeSource, StringComparison.Ordinal);
        }

        var tutorialStore = ReadRequiredFile("src/BabyMonitor.App/Composition/TutorialSettingsStore.cs");
        Assert.Contains("IsSeen", tutorialStore, StringComparison.Ordinal);
        Assert.Contains("TryConsumeFirstRun", tutorialStore, StringComparison.Ordinal);
        Assert.Contains("MarkSeen", tutorialStore, StringComparison.Ordinal);

        var mainSource = ReadRequiredFile("src/BabyMonitor.App/MainActivity.cs");
        Assert.Contains("TutorialSettingsStore.IsSeen", mainSource, StringComparison.Ordinal);
        Assert.Contains("BatterySetupSettingsStore.IsSeen", mainSource, StringComparison.Ordinal);
        Assert.Contains("typeof(BatterySetupActivity)", mainSource, StringComparison.Ordinal);

        var onResume = ExtractMethodBody(mainSource, "OnResume");
        Assert.NotNull(onResume);
        var refreshIndex = onResume!.IndexOf("RefreshActiveSession", StringComparison.Ordinal);
        var pendingIndex = onResume.IndexOf("_pendingUpdate", StringComparison.Ordinal);
        var autoCheckIndex = onResume.IndexOf("StartAutoUpdateCheck", StringComparison.Ordinal);
        Assert.True(
            refreshIndex >= 0 && pendingIndex > refreshIndex && autoCheckIndex > refreshIndex,
            "MainActivity.OnResume: проверка мастера должна быть после RefreshActiveSession(), а показ _pendingUpdate и " +
            "StartAutoUpdateCheck — после проверки мастера.");
        var guardEnd = Math.Min(pendingIndex, autoCheckIndex);
        var betweenRefreshAndPending = onResume.Substring(refreshIndex, guardEnd - refreshIndex);
        Assert.True(
            Regex.IsMatch(betweenRefreshAndPending, @"BatterySetup|batterySetup"),
            "MainActivity.OnResume: между RefreshActiveSession() и показом _pendingUpdate/StartAutoUpdateCheck " +
            "должен проверяться одноразовый запуск мастера батареи (BatterySetupActivity).");
        Assert.Contains("return;", betweenRefreshAndPending, StringComparison.Ordinal);
    }

    [Fact]
    public void BatterySetupActivity_имеет_три_шага_Up_EdgeToEdge_и_MarkSeen_при_выходе()
    {
        var source = ReadRequiredFile("src/BabyMonitor.App/BatterySetupActivity.cs");

        var attribute = ExtractActivityAttribute(source, "BatterySetupActivity.cs");
        Assert.Contains("@string/battery_wizard_title", attribute, StringComparison.Ordinal);
        Assert.Matches(@"\bExported\s*=\s*false\b", attribute);
        Assert.Matches(@"EdgeToEdgeInsets\s*\.\s*Apply\s*\(\s*this\s*\)\s*;", source);
        Assert.Contains("SetDisplayHomeAsUpEnabled(true)", source, StringComparison.Ordinal);
        Assert.Contains("OnOptionsItemSelected", source, StringComparison.Ordinal);
        Assert.Contains("Android.Resource.Id.Home", source, StringComparison.Ordinal);
        Assert.Contains("OnSaveInstanceState", source, StringComparison.Ordinal);

        foreach (var stepToken in new[]
        {
            "battery_wizard_step1_title",
            "battery_wizard_step1_body",
            "battery_wizard_step2_title",
            "battery_wizard_step2_body",
            "battery_wizard_step3_title",
            "battery_wizard_step3_body",
            "battery_wizard_step_format",
            "battery_wizard_next",
            "battery_wizard_done",
            "battery_wizard_skip",
            "battery_wizard_open_battery",
            "battery_wizard_open_autostart",
            "battery_wizard_open_secondary_launch",
        })
        {
            Assert.Contains(stepToken, source, StringComparison.Ordinal);
        }

        Assert.Contains("BatterySetupSettingsStore.MarkSeen(this)", source, StringComparison.Ordinal);
        Assert.Contains("OnBackPressed", source, StringComparison.Ordinal);

        var optionsItemSelected = ExtractMethodBody(source, "OnOptionsItemSelected");
        Assert.NotNull(optionsItemSelected);
        Assert.True(
            Regex.IsMatch(optionsItemSelected!, @"\b(?:MarkSeen|Complete\w*|Finish\w*)\b", RegexOptions.CultureInvariant),
            "BatterySetupActivity.OnOptionsItemSelected: Up/Home должен отмечать мастер пройденным (MarkSeen).");

        var backPressed = ExtractBackPressedMember(source);
        Assert.NotNull(backPressed);
        Assert.True(
            Regex.IsMatch(backPressed!, @"\b(?:MarkSeen|Complete\w*|Finish\w*)\b", RegexOptions.CultureInvariant),
            "BatterySetupActivity.OnBackPressed: завершение мастера с последнего шага/пропуск должно вызывать MarkSeen.");

        var cyrillic = CSharpSourceScanner.FindCyrillicUserFacingLiterals(source, "BatterySetupActivity.cs");
        Assert.True(
            cyrillic.Count == 0,
            "BatterySetupActivity.cs: русские строки должны быть в strings.xml: " +
            ArchitectureTestSupport.FormatList(cyrillic));

        var layout = LoadLayout("activity_battery_setup.xml");
        Assert.Equal("ScrollView", layout.Root?.Name.LocalName);
        Assert.NotEqual("true", (string?)layout.Root!.Attribute(AndroidNamespace + "fitsSystemWindows"));

        var buttons = layout.Descendants().Where(element => element.Name.LocalName == "Button").ToList();
        Assert.NotEmpty(buttons);
        foreach (var button in buttons)
        {
            var id = (string?)button.Attribute(AndroidNamespace + "id") ?? "<без id>";
            var style = (string?)button.Attribute("style");
            Assert.True(
                style is not null && AllowedButtonStyles.Contains(style, StringComparer.Ordinal),
                $"activity_battery_setup.xml:{id} style=\"{style ?? "<не задано>"}\" — ожидался общий стиль кнопки.");
            var text = (string?)button.Attribute(AndroidNamespace + "text");
            var cd = (string?)button.Attribute(AndroidNamespace + "contentDescription");
            Assert.True(
                (!string.IsNullOrWhiteSpace(text) && text!.StartsWith("@string/", StringComparison.Ordinal))
                    || (!string.IsNullOrWhiteSpace(cd) && cd!.StartsWith("@string/", StringComparison.Ordinal)),
                $"activity_battery_setup.xml:{id}: кнопка должна иметь видимый текст или contentDescription из strings.xml.");
        }

        Assert.True(
            layout.Descendants().Any(element => string.Equals(
                (string?)element.Attribute(AndroidNamespace + "accessibilityLiveRegion"),
                "polite",
                StringComparison.Ordinal)),
            "activity_battery_setup.xml: шаг/статус мастера должен иметь android:accessibilityLiveRegion=\"polite\".");

        var rawTextViolations = layout.Descendants()
            .Where(element => element.Attribute(AndroidNamespace + "text") is not null)
            .Select(element => (
                Element: element,
                Text: (string?)element.Attribute(AndroidNamespace + "text")))
            .Where(item => !string.IsNullOrWhiteSpace(item.Text) && !item.Text!.StartsWith("@string/", StringComparison.Ordinal))
            .Select(item =>
            {
                var id = (string?)item.Element.Attribute(AndroidNamespace + "id") ?? "<без id>";
                return $"{id}: android:text=\"{item.Text}\"";
            })
            .ToList();
        Assert.True(
            rawTextViolations.Count == 0,
            "activity_battery_setup.xml: все видимые тексты должны ссылаться на @string/... из strings.xml: " +
            ArchitectureTestSupport.FormatList(rawTextViolations));
    }

    [Fact]
    public void ThemeSettingsStore_хранит_режим_темы_с_дефолтом_System()
    {
        var source = ReadRequiredFile("src/BabyMonitor.App/Composition/ThemeSettingsStore.cs");
        foreach (var token in new[]
        {
            "babymonitor_ui",
            "theme_mode",
            "ThemeMode",
            "System",
            "Light",
            "Dark",
            "ThemeMode.System",
            "\"system\"",
            "\"light\"",
            "\"dark\"",
        })
        {
            Assert.Contains(token, source, StringComparison.Ordinal);
        }

        Assert.Matches(@"GetString\s*\(\s*ThemeKey\s*,\s*SystemValue\s*\)", source);
        Assert.Matches(@"\bLightValue\s*=>\s*ThemeMode\s*\.\s*Light\b", source);
        Assert.Matches(@"\bDarkValue\s*=>\s*ThemeMode\s*\.\s*Dark\b", source);
        Assert.Matches(@"\b_\s*=>\s*ThemeMode\s*\.\s*System\b", source);
    }

    [Fact]
    public void ThemedActivity_подменяет_uiMode_в_AttachBaseContext_и_пересоздаёт_экран_при_смене_темы()
    {
        var source = ReadRequiredFile("src/BabyMonitor.App/Presentation/ThemedActivity.cs");
        foreach (var token in new[]
        {
            "AttachBaseContext",
            "Configuration",
            "EnsureThemeCurrent",
            "_themeRecreateRequested",
            "UiMode.NightMask",
            "CreateConfigurationContext",
            "_appliedThemeMode",
            "ThemeSettingsStore",
            "GetMode",
            "Recreate()",
            "IsFinishing",
        })
        {
            Assert.Contains(token, source, StringComparison.Ordinal);
        }

        var masked = CSharpSourceScanner.Scan(source).MaskedSource;
        Assert.DoesNotContain("Configuration.UiModeNightMask", masked, StringComparison.Ordinal);
        Assert.Matches(@"\.\s*UiMode\s*=", masked);
        Assert.Matches(@"\bNightNo\b|\bNightYes\b", source);

        var permissionActivity = ReadRequiredFile("src/BabyMonitor.App/Presentation/PermissionActivity.cs");
        Assert.Matches(@"\bclass\s+PermissionActivity\s*:\s*ThemedActivity\b", permissionActivity);

        var tutorialActivity = ReadRequiredFile("src/BabyMonitor.App/TutorialActivity.cs");
        Assert.Matches(@"\bclass\s+TutorialActivity\s*:\s*ThemedActivity\b", tutorialActivity);
    }

    [Fact]
    public void Смена_темы_пересоздаёт_экран_до_продолжения_OnResume()
    {
        var files = new[]
        {
            "src/BabyMonitor.App/Presentation/ThemedActivity.cs",
            "src/BabyMonitor.App/Presentation/PermissionActivity.cs",
            "src/BabyMonitor.App/MainActivity.cs",
            "src/BabyMonitor.App/MonitoringActivity.cs",
            "src/BabyMonitor.App/PairingActivity.cs",
            "src/BabyMonitor.App/UpdateActivity.cs",
            "src/BabyMonitor.App/SettingsActivity.cs",
            "src/BabyMonitor.App/BatterySetupActivity.cs",
        };

        foreach (var relativePath in files)
        {
            var source = ReadRequiredFile(relativePath);
            var onResume = ExtractMethodBody(source, "OnResume");
            Assert.True(onResume is not null, $"{relativePath}: не найден OnResume().");
            var themeIndex = onResume!.IndexOf("EnsureThemeCurrent", StringComparison.Ordinal);
            var baseIndex = onResume.IndexOf("base.OnResume", StringComparison.Ordinal);
            Assert.True(
                themeIndex >= 0 && baseIndex > themeIndex,
                $"{relativePath}: OnResume должен вызывать EnsureThemeCurrent() до base.OnResume(), " +
                "иначе при смене темы экран успевает выполнить логику до пересоздания.");
        }

        var permissionSource = ReadRequiredFile("src/BabyMonitor.App/Presentation/PermissionActivity.cs");
        var permissionOnResume = ExtractMethodBody(permissionSource, "OnResume");
        Assert.NotNull(permissionOnResume);
        var permissionThemeIndex = permissionOnResume!.IndexOf("EnsureThemeCurrent", StringComparison.Ordinal);
        var visibleIndex = permissionOnResume.IndexOf("IsVisible = true", StringComparison.Ordinal);
        Assert.True(
            permissionThemeIndex >= 0 && visibleIndex > permissionThemeIndex,
            "PermissionActivity.OnResume: EnsureThemeCurrent() должен идти до IsVisible = true, " +
            "чтобы старый экземпляр при смене темы не поднимал IsVisible.");

        var themedSource = ReadRequiredFile("src/BabyMonitor.App/Presentation/ThemedActivity.cs");
        Assert.Contains("_themeRecreateRequested", themedSource, StringComparison.Ordinal);
    }

    [Fact]
    public void Новые_и_изменённые_исходники_не_используют_AppCompat()
    {
        var files = new[]
        {
            "src/BabyMonitor.App/SettingsActivity.cs",
            "src/BabyMonitor.App/BatterySetupActivity.cs",
            "src/BabyMonitor.App/Presentation/ThemedActivity.cs",
            "src/BabyMonitor.App/Presentation/PermissionActivity.cs",
            "src/BabyMonitor.App/TutorialActivity.cs",
            "src/BabyMonitor.App/MainActivity.cs",
            "src/BabyMonitor.App/MonitoringActivity.cs",
            "src/BabyMonitor.App/Composition/ThemeSettingsStore.cs",
            "src/BabyMonitor.App/Composition/BatterySetupSettingsStore.cs",
            "src/BabyMonitor.App/Composition/TutorialSettingsStore.cs",
            "src/BabyMonitor.Platform.Android/Power/AndroidBatterySettings.cs",
        };

        var violations = new List<string>();
        foreach (var relativePath in files)
        {
            var fullPath = ArchitectureTestSupport.GetPathFromRoot(relativePath);
            if (!File.Exists(fullPath))
            {
                violations.Add($"{relativePath}: файл не найден");
                continue;
            }

            var source = File.ReadAllText(fullPath);
            var masked = CSharpSourceScanner.Scan(source).MaskedSource;
            foreach (var forbidden in new[] { "AppCompat", "AppCompatActivity", "AppCompatDelegate" })
            {
                if (masked.Contains(forbidden, StringComparison.Ordinal))
                {
                    violations.Add($"{relativePath}: содержит {forbidden}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Новые и изменённые исходники не должны использовать AppCompat (запрещено MOBILE.md): " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Ключи_сторов_не_расползаются_по_исходникам_и_тема_не_меняет_палитру()
    {
        var root = ArchitectureTestSupport.FindRepositoryRoot();
        var allowedOwners = new Dictionary<string, string>(ArchitectureTestSupport.PathComparer)
        {
            ["battery_setup_seen"] = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Composition/BatterySetupSettingsStore.cs"),
            ["theme_mode"] = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Composition/ThemeSettingsStore.cs"),
        };

        var violations = new List<string>();
        foreach (var (key, ownerPath) in allowedOwners)
        {
            if (!File.Exists(ownerPath))
            {
                violations.Add($"{Path.GetFileName(ownerPath)}: файл не найден (должен хранить ключ '{key}')");
                continue;
            }

            var ownerSource = File.ReadAllText(ownerPath);
            if (!ownerSource.Contains(key, StringComparison.Ordinal))
            {
                violations.Add($"{Path.GetFileName(ownerPath)}: не содержит ключ '{key}'");
            }
        }

        foreach (var filePath in ArchitectureTestSupport.FindCSharpFiles(ArchitectureTestSupport.GetPathFromRoot("src")))
        {
            var source = File.ReadAllText(filePath);
            foreach (var (key, ownerPath) in allowedOwners)
            {
                if (source.Contains(key, StringComparison.Ordinal)
                    && !ArchitectureTestSupport.PathComparer.Equals(filePath, ownerPath))
                {
                    violations.Add($"{Path.GetRelativePath(root, filePath)}: содержит ключ '{key}' вне {Path.GetFileName(ownerPath)}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Ключи SharedPreferences battery_setup_seen/theme_mode должны жить только в своих сторах: " +
            ArchitectureTestSupport.FormatList(violations));

        AssertThemePaletteUnchanged();
    }

    private static void AssertThemePaletteUnchanged()
    {
        foreach (var (themePath, expectedParent) in new[]
        {
            ("src/BabyMonitor.App/Resources/values/themes.xml", "android:Theme.Material.Light"),
            ("src/BabyMonitor.App/Resources/values-night/themes.xml", "android:Theme.Material"),
        })
        {
            var document = LoadXml(themePath);
            var style = document.Descendants().SingleOrDefault(element =>
                element.Name.LocalName == "style"
                && string.Equals((string?)element.Attribute("name"), "Theme.BabyMonitor", StringComparison.Ordinal));
            Assert.NotNull(style);
            var parent = (string?)style!.Attribute("parent") ?? string.Empty;
            Assert.True(
                string.Equals(parent, expectedParent, StringComparison.Ordinal)
                    || string.Equals(parent, "@" + expectedParent, StringComparison.Ordinal),
                $"{themePath}: parent Theme.BabyMonitor изменён на \"{parent}\" — темы values/values-night не должны меняться.");
        }

        var lightColors = LoadColors("src/BabyMonitor.App/Resources/values/colors.xml");
        Assert.Equal("#FAF7F2", lightColors["surface"]);
        Assert.Equal("#1F2328", lightColors["on_surface"]);
        Assert.Equal("#2F7D68", lightColors["primary"]);

        var nightColors = LoadColors("src/BabyMonitor.App/Resources/values-night/colors.xml");
        Assert.Equal("#0F1418", nightColors["surface"]);
        Assert.Equal("#7CC9B3", nightColors["primary"]);
    }

    private static Dictionary<string, string> LoadColors(string relativePath) =>
        LoadXml(relativePath)
            .Descendants()
            .Where(element => element.Name.LocalName == "color")
            .Select(element => (Name: (string?)element.Attribute("name"), Value: element.Value.Trim()))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .ToDictionary(item => item.Name!, item => item.Value, StringComparer.OrdinalIgnoreCase);

    private static string ReadRequiredFile(string relativePath)
    {
        var path = ArchitectureTestSupport.GetPathFromRoot(relativePath);
        Assert.True(File.Exists(path), $"Не найден файл: {relativePath}.");
        return File.ReadAllText(path);
    }

    private static XDocument LoadXml(string relativePath)
    {
        var path = ArchitectureTestSupport.GetPathFromRoot(relativePath);
        Assert.True(File.Exists(path), $"Не найден файл: {relativePath}.");
        return XDocument.Load(path);
    }

    private static XDocument LoadLayout(string fileName) =>
        LoadXml("src/BabyMonitor.App/Resources/layout/" + fileName);

    private static Dictionary<string, string> LoadStrings()
    {
        var entries = LoadXml("src/BabyMonitor.App/Resources/values/strings.xml")
            .Descendants()
            .Where(element => element.Name.LocalName == "string")
            .Select(element => (Name: (string?)element.Attribute("name"), Value: element.Value))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .ToList();
        return entries.ToDictionary(item => item.Name!, item => item.Value, StringComparer.Ordinal);
    }

    private static XElement RequireById(XDocument document, string id, string fileName)
    {
        var matches = document.Descendants()
            .Where(element => string.Equals(
                (string?)element.Attribute(AndroidNamespace + "id"),
                id,
                StringComparison.Ordinal))
            .ToList();
        Assert.True(
            matches.Count == 1,
            $"{fileName}: ожидался ровно один элемент с android:id=\"{id}\", найдено {matches.Count}.");
        return matches[0];
    }

    private static bool HasAncestorWithBackground(XElement element, string background)
    {
        for (var parent = element.Parent; parent is not null; parent = parent.Parent)
        {
            if (string.Equals((string?)parent.Attribute(AndroidNamespace + "background"), background, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAtLeast48dp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var match = Regex.Match(value.Trim(), @"^(\d+(?:\.\d+)?)dp$", RegexOptions.CultureInvariant);
        return match.Success
            && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var dp)
            && dp >= 48;
    }

    private static string ExtractActivityAttribute(string source, string fileLabel)
    {
        var match = Regex.Match(source, @"\[Activity\((?<args>.*?)\)\]", RegexOptions.CultureInvariant | RegexOptions.Singleline);
        Assert.True(match.Success, $"{fileLabel}: не найден атрибут [Activity(...)].");
        return match.Groups["args"].Value;
    }

    private static bool HasProgrammaticCheckedChangeGuard(string source)
    {
        var masked = CSharpSourceScanner.Scan(source).MaskedSource;

        var flagTrueMatch = Regex.Match(
            masked,
            @"\b(?<flag>_\w*(?:updating|suppress|programmatic|syncing|applying)\w*)\s*=\s*true\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!flagTrueMatch.Success)
        {
            return false;
        }

        var flagName = flagTrueMatch.Groups["flag"].Value;
        var flagFalseMatch = Regex.Match(
            masked,
            @"\b" + Regex.Escape(flagName) + @"\s*=\s*false\b",
            RegexOptions.CultureInvariant);
        if (!flagFalseMatch.Success || flagFalseMatch.Index <= flagTrueMatch.Index)
        {
            return false;
        }

        var subscriptionMatch = Regex.Match(
            masked,
            @"\bCheckedChange\s*\+=",
            RegexOptions.CultureInvariant);
        if (!subscriptionMatch.Success || flagFalseMatch.Index >= subscriptionMatch.Index)
        {
            return false;
        }

        var between = masked.Substring(
            flagTrueMatch.Index + flagTrueMatch.Length,
            flagFalseMatch.Index - (flagTrueMatch.Index + flagTrueMatch.Length));
        if (!Regex.IsMatch(between, @"\.\s*Check\s*\(|\bCheckedId\s*=", RegexOptions.CultureInvariant))
        {
            return false;
        }

        var afterSubscription = masked.Substring(subscriptionMatch.Index);
        var handlerMatch = Regex.Match(
            afterSubscription,
            @"\bCheckedChange\s*\+=\s*(?<handler>[A-Za-z_]\w*)\s*;",
            RegexOptions.CultureInvariant);
        if (!handlerMatch.Success)
        {
            return false;
        }

        var handlerBody = ExtractMethodBody(source, handlerMatch.Groups["handler"].Value);
        if (handlerBody is null)
        {
            return false;
        }

        var handlerMasked = CSharpSourceScanner.Scan(handlerBody).MaskedSource;
        return Regex.IsMatch(
            handlerMasked,
            $@"\bif\s*\(\s*{Regex.Escape(flagName)}\s*\)",
            RegexOptions.CultureInvariant);
    }

    private static bool HasInvalidCheckedIdGuard(string source)
    {
        var masked = CSharpSourceScanner.Scan(source).MaskedSource;
        return Regex.IsMatch(masked, @"\b(?:checkedId|CheckedId)\s*(?:==|is)\s*-1\b", RegexOptions.CultureInvariant)
            || Regex.IsMatch(masked, @"-1\s*(?:==|is)\s*\b(?:checkedId|CheckedId)\b", RegexOptions.CultureInvariant)
            || Regex.IsMatch(masked, @"\b(?:checkedId|CheckedId)\s*(?:==|is)\s*(?:View\s*\.\s*)?NoId\b", RegexOptions.CultureInvariant);
    }

    private static string? ExtractFirstMatch(string source, string pattern)
    {
        var match = Regex.Match(CSharpSourceScanner.Scan(source).MaskedSource, pattern, RegexOptions.CultureInvariant);
        return match.Success ? match.Value : null;
    }

    private static string? ExtractBackPressedMember(string source)
    {
        var masked = CSharpSourceScanner.Scan(source).MaskedSource;
        var match = Regex.Match(
            masked,
            @"(?:public\s+override\s+void|protected\s+override\s+void|public\s+void)\s+OnBackPressed\s*\(\s*\)",
            RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            return null;
        }

        var cursor = match.Index + match.Length;
        while (cursor < masked.Length && char.IsWhiteSpace(masked[cursor]))
        {
            cursor++;
        }

        if (cursor < masked.Length && masked[cursor] == '{')
        {
            var end = CSharpSourceScanner.FindMatching(masked, cursor, '{', '}');
            return end > cursor ? source.Substring(cursor, end - cursor + 1) : null;
        }

        if (cursor + 1 < masked.Length && masked[cursor] == '=' && masked[cursor + 1] == '>')
        {
            var end = masked.IndexOf(';', cursor);
            return end > cursor ? source.Substring(cursor, end - cursor + 1) : null;
        }

        return null;
    }

    private static string? ExtractMethodBody(string source, string methodName)
    {
        var masked = CSharpSourceScanner.Scan(source).MaskedSource;
        var pattern = new Regex(
            @"(?:private|public|protected|internal)\s+(?:static\s+|sealed\s+|override\s+|async\s+|virtual\s+)*(?:[\w<>?\[\],.]+\s+)+"
                + Regex.Escape(methodName)
                + @"\s*\([^)]*\)",
            RegexOptions.CultureInvariant);
        var match = pattern.Match(masked);
        if (!match.Success)
        {
            return null;
        }

        var cursor = match.Index + match.Length;
        while (cursor < masked.Length && char.IsWhiteSpace(masked[cursor]))
        {
            cursor++;
        }

        if (cursor < masked.Length && masked[cursor] == '{')
        {
            var end = CSharpSourceScanner.FindMatching(masked, cursor, '{', '}');
            return end > cursor ? source.Substring(cursor, end - cursor + 1) : null;
        }

        if (cursor + 1 < masked.Length && masked[cursor] == '=' && masked[cursor + 1] == '>')
        {
            var end = masked.IndexOf(';', cursor);
            return end > cursor ? source.Substring(cursor, end - cursor + 1) : null;
        }

        return null;
    }
}
