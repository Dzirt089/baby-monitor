using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Phase 1.3 «Редизайн экранов и навигации»: внутренние экраны не дублируют «Назад» нижними
/// кнопками и используют ActionBar up; все кнопки и поля ввода опираются на общие стили/токены;
/// код подтверждения моноширинный; Monitoring не показывает сырые имена enum; карточки ролей
/// на Home кликабельны.
/// </summary>
public sealed class ScreenRedesignTests
{
    private const string AndroidNamespaceUri = "http://schemas.android.com/apk/res/android";
    private static readonly XNamespace AndroidNamespace = AndroidNamespaceUri;

    private static readonly string[] AllowedButtonStyles =
    [
        "@style/Widget.BabyMonitor.Button.Primary",
        "@style/Widget.BabyMonitor.Button.Secondary",
        "@style/Widget.BabyMonitor.Button.Text",
    ];

    private static readonly Dictionary<string, (string Id, string Text)> ForbiddenBackControls = new(StringComparer.Ordinal)
    {
        ["activity_monitoring.xml"] = ("@+id/monitoring_back", "@string/monitoring_back"),
        ["activity_diagnostics.xml"] = ("@+id/diagnostics_back", "@string/diagnostics_back"),
        ["activity_update.xml"] = ("@+id/update_back", "@string/update_back"),
    };

    private static readonly string[] InnerScreenLayouts =
    [
        "activity_pairing.xml",
        "activity_monitoring.xml",
        "activity_diagnostics.xml",
        "activity_update.xml",
    ];

    private static readonly string[] InnerScreensWithUp =
    [
        "PairingActivity.cs",
        "MonitoringActivity.cs",
        "DiagnosticsActivity.cs",
        "UpdateActivity.cs",
    ];

    [Fact]
    public void Внутренние_экраны_не_содержат_нижних_кнопок_Назад()
    {
        var violations = new List<string>();

        foreach (var (fileName, (id, text)) in ForbiddenBackControls)
        {
            var document = LoadLayout(fileName);

            foreach (var element in document.Descendants())
            {
                var elementId = (string?)element.Attribute(AndroidNamespace + "id");
                if (string.Equals(elementId, id, StringComparison.Ordinal))
                {
                    violations.Add($"{fileName}: найден элемент с android:id=\"{id}\"");
                }

                if (element.Name.LocalName == "Button")
                {
                    var buttonText = (string?)element.Attribute(AndroidNamespace + "text");
                    if (string.Equals(buttonText, text, StringComparison.Ordinal))
                    {
                        violations.Add($"{fileName}: Button с android:text=\"{text}\" (id={elementId ?? "<без id>"})");
                    }
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "На внутренних экранах не должно быть нижних кнопок «Назад»: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Все_кнопки_экранов_используют_общие_стили()
    {
        var violations = new List<string>();

        foreach (var path in EnumerateActivityLayouts())
        {
            var fileName = Path.GetFileName(path);
            var document = XDocument.Load(path);

            foreach (var button in document.Descendants().Where(element => element.Name.LocalName == "Button"))
            {
                var id = (string?)button.Attribute(AndroidNamespace + "id") ?? "<без id>";
                var style = (string?)button.Attribute("style");
                if (style is null || !AllowedButtonStyles.Contains(style, StringComparer.Ordinal))
                {
                    violations.Add($"{fileName}:{id} style=\"{style ?? "<не задано>"}\"");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Все Button на activity_*.xml должны иметь общий android:style: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Поля_ввода_и_внутренние_экраны_используют_общие_стили()
    {
        var violations = new List<string>();

        foreach (var path in EnumerateActivityLayouts())
        {
            var fileName = Path.GetFileName(path);
            var document = XDocument.Load(path);

            foreach (var editText in document.Descendants().Where(element => element.Name.LocalName == "EditText"))
            {
                var id = (string?)editText.Attribute(AndroidNamespace + "id") ?? "<без id>";
                var background = (string?)editText.Attribute(AndroidNamespace + "background");
                var padding = (string?)editText.Attribute(AndroidNamespace + "padding");

                if (!string.Equals(background, "@drawable/bg_input", StringComparison.Ordinal))
                {
                    violations.Add($"{fileName}:{id} android:background=\"{background ?? "<не задано>"}\"");
                }

                if (string.IsNullOrWhiteSpace(padding))
                {
                    violations.Add($"{fileName}:{id} android:padding=\"{(padding ?? "<не задано>")}\"");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "EditText на activity_*.xml должен иметь android:background=\"@drawable/bg_input\" и android:padding: " +
            ArchitectureTestSupport.FormatList(violations));

        var missingCard = new List<string>();
        foreach (var fileName in InnerScreenLayouts)
        {
            var document = LoadLayout(fileName);
            var hasCard = document.Descendants().Any(element =>
                string.Equals(
                    (string?)element.Attribute(AndroidNamespace + "background"),
                    "@drawable/bg_card",
                    StringComparison.Ordinal));

            if (!hasCard)
            {
                missingCard.Add(fileName);
            }
        }

        Assert.True(
            missingCard.Count == 0,
            "Внутренние экраны должны содержать хотя бы один элемент с android:background=\"@drawable/bg_card\": " +
            ArchitectureTestSupport.FormatList(missingCard));

        var mainHasInfoCard = LoadLayout("activity_main.xml").Descendants().Any(element =>
            string.Equals(
                (string?)element.Attribute(AndroidNamespace + "background"),
                "@drawable/bg_info_card",
                StringComparison.Ordinal));
        Assert.True(mainHasInfoCard, "activity_main.xml должен содержать @drawable/bg_info_card.");
    }

    [Fact]
    public void Код_подтверждения_отображается_моноширинным_шрифтом()
    {
        var code = LoadLayout("activity_pairing.xml")
            .Descendants()
            .SingleOrDefault(element =>
                element.Name.LocalName == "TextView"
                && string.Equals((string?)element.Attribute(AndroidNamespace + "id"), "@+id/pairing_verification_code", StringComparison.Ordinal));

        Assert.NotNull(code);
        var fontFamily = (string?)code!.Attribute(AndroidNamespace + "fontFamily");
        Assert.False(
            string.IsNullOrWhiteSpace(fontFamily) || !fontFamily.Contains("monospace", StringComparison.Ordinal),
            $"pairing_verification_code: android:fontFamily=\"{fontFamily ?? "<не задано>"}\" — ожидался monospace.");
    }

    [Fact]
    public void MonitoringActivity_не_показывает_сырые_enum_имена()
    {
        var source = File.ReadAllText(
            ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/MonitoringActivity.cs"));

        Assert.DoesNotContain("state?.ToString()", source, StringComparison.Ordinal);
        Assert.DoesNotContain(".State.ToString()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ActionBar_up_включён_на_внутренних_экранах()
    {
        foreach (var fileName in InnerScreensWithUp)
        {
            var source = ReadActivitySource(fileName);

            Assert.True(
                source.Contains("SetDisplayHomeAsUpEnabled(true)", StringComparison.Ordinal),
                $"{fileName}: нет вызова SetDisplayHomeAsUpEnabled(true).");
            Assert.True(
                source.Contains("OnOptionsItemSelected", StringComparison.Ordinal),
                $"{fileName}: нет обработчика OnOptionsItemSelected.");
            Assert.True(
                source.Contains("Android.Resource.Id.Home", StringComparison.Ordinal),
                $"{fileName}: нет обработки Android.Resource.Id.Home.");
        }

        var mainSource = ReadActivitySource("MainActivity.cs");
        Assert.False(
            mainSource.Contains("SetDisplayHomeAsUpEnabled", StringComparison.Ordinal),
            "MainActivity.cs: корневой экран не должен включать SetDisplayHomeAsUpEnabled.");
    }

    [Fact]
    public void Отмена_сопряжения_остаётся_видимой_текстовой_кнопкой()
    {
        var button = LoadLayout("activity_pairing.xml")
            .Descendants()
            .SingleOrDefault(element =>
                element.Name.LocalName == "Button"
                && string.Equals((string?)element.Attribute(AndroidNamespace + "id"), "@+id/pairing_back", StringComparison.Ordinal));

        Assert.NotNull(button);
        var style = (string?)button!.Attribute("style");
        Assert.True(
            string.Equals(style, "@style/Widget.BabyMonitor.Button.Text", StringComparison.Ordinal),
            $"pairing_back: android:style=\"{style ?? "<не задано>"}\" — ожидался @style/Widget.BabyMonitor.Button.Text.");
    }

    [Fact]
    public void Главные_карточки_ролей_кликабельны()
    {
        foreach (var (cardId, hintId, expectedBackground) in new[]
        {
            ("@+id/role_child", "@+id/role_child_hint", "@drawable/bg_role_child"),
            ("@+id/role_parent", "@+id/role_parent_hint", "@drawable/bg_role_parent"),
        })
        {
            var document = LoadLayout("activity_main.xml");
            var card = document.Descendants().SingleOrDefault(element =>
                string.Equals((string?)element.Attribute(AndroidNamespace + "id"), cardId, StringComparison.Ordinal));

            Assert.True(card is not null, $"activity_main.xml: не найден элемент с android:id=\"{cardId}\".");

            var clickable = (string?)card!.Attribute(AndroidNamespace + "clickable");
            Assert.True(
                string.Equals(clickable, "true", StringComparison.Ordinal),
                $"{cardId}: android:clickable=\"{clickable ?? "<не задано>"}\" — ожидалось true.");

            var background = (string?)card.Attribute(AndroidNamespace + "background");
            Assert.True(
                string.Equals(background, expectedBackground, StringComparison.Ordinal),
                $"{cardId}: android:background=\"{background ?? "<не задано>"}\" — ожидался {expectedBackground}.");

            var hint = document.Descendants().SingleOrDefault(element =>
                string.Equals((string?)element.Attribute(AndroidNamespace + "id"), hintId, StringComparison.Ordinal));
            Assert.True(hint is not null, $"activity_main.xml: не найден TextView с android:id=\"{hintId}\".");

            Assert.True(
                card.Descendants().Contains(hint!),
                $"{cardId}: TextView {hintId} должен находиться внутри карточки.");
        }
    }

    [Fact]
    public void Карточки_ролей_не_содержат_contentDescription_и_читают_hint()
    {
        var document = LoadLayout("activity_main.xml");

        foreach (var (cardId, titleId, titleText, hintId, hintText) in new[]
        {
            ("@+id/role_child", "@+id/role_child_title", "@string/role_child_button", "@+id/role_child_hint", "@string/role_child_hint"),
            ("@+id/role_parent", "@+id/role_parent_title", "@string/role_parent_button", "@+id/role_parent_hint", "@string/role_parent_hint"),
        })
        {
            var card = FindById(document, cardId);
            Assert.True(card is not null, $"activity_main.xml: не найден элемент с android:id=\"{cardId}\".");

            Assert.Null(card!.Attribute(AndroidNamespace + "contentDescription"));

            var clickable = (string?)card.Attribute(AndroidNamespace + "clickable");
            Assert.True(
                string.Equals(clickable, "true", StringComparison.Ordinal),
                $"{cardId}: android:clickable=\"{clickable ?? "<не задано>"}\" — ожидалось true.");

            var focusable = (string?)card.Attribute(AndroidNamespace + "focusable");
            Assert.True(
                string.Equals(focusable, "true", StringComparison.Ordinal),
                $"{cardId}: android:focusable=\"{focusable ?? "<не задано>"}\" — ожидалось true.");

            var title = FindById(document, titleId);
            Assert.True(title is not null, $"activity_main.xml: не найден TextView с android:id=\"{titleId}\".");
            Assert.True(card.Descendants().Contains(title!), $"{cardId}: TextView {titleId} должен находиться внутри карточки.");
            Assert.Equal(titleText, (string?)title!.Attribute(AndroidNamespace + "text"));

            var hint = FindById(document, hintId);
            Assert.True(hint is not null, $"activity_main.xml: не найден TextView с android:id=\"{hintId}\".");
            Assert.True(card.Descendants().Contains(hint!), $"{cardId}: TextView {hintId} должен находиться внутри карточки.");
            Assert.Equal(hintText, (string?)hint!.Attribute(AndroidNamespace + "text"));
        }
    }

    [Fact]
    public void EdgeToEdgeInsets_применяет_insets_к_DecorView_и_сохраняет_его_базовые_отступы()
    {
        var source = File.ReadAllText(
            ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/EdgeToEdgeInsets.cs"));

        Assert.Contains("var decor = window.DecorView;", source, StringComparison.Ordinal);
        Assert.Contains("decor.PaddingLeft", source, StringComparison.Ordinal);
        Assert.Contains("decor.PaddingTop", source, StringComparison.Ordinal);
        Assert.Contains("decor.PaddingRight", source, StringComparison.Ordinal);
        Assert.Contains("decor.PaddingBottom", source, StringComparison.Ordinal);
        Assert.Contains("decor.SetOnApplyWindowInsetsListener(", source, StringComparison.Ordinal);
        Assert.Contains("decor.RequestApplyInsets();", source, StringComparison.Ordinal);
        Assert.DoesNotContain("FindViewById(Android.Resource.Id.Content)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void EdgeToEdgeInsets_потребляет_insets_чтобы_ActionBar_не_получал_второй_отступ()
    {
        var source = File.ReadAllText(
            ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/EdgeToEdgeInsets.cs"));

        Assert.Contains("return WindowInsets.Consumed;", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Секция_чувствительности_и_ночной_режим_имеют_элементы_и_строки()
    {
        var monitoring = LoadLayout("activity_monitoring.xml");

        var dimScreen = FindById(monitoring, "@+id/monitoring_dim_screen");
        Assert.NotNull(dimScreen);
        Assert.Equal("CheckBox", dimScreen!.Name.LocalName);
        Assert.Equal("@string/monitoring_dim_screen", (string?)dimScreen.Attribute(AndroidNamespace + "text"));
        Assert.Equal("48dp", (string?)dimScreen.Attribute(AndroidNamespace + "minHeight"));

        var section = FindById(monitoring, "@+id/monitoring_sensitivity_section");
        Assert.NotNull(section);
        Assert.Equal("gone", (string?)section!.Attribute(AndroidNamespace + "visibility"));

        var title = FindById(monitoring, "@+id/monitoring_sensitivity_title");
        Assert.NotNull(title);
        Assert.Equal("TextView", title!.Name.LocalName);
        Assert.Equal("@string/monitoring_sensitivity_title", (string?)title.Attribute(AndroidNamespace + "text"));

        var note = FindById(monitoring, "@+id/monitoring_sensitivity_note");
        Assert.NotNull(note);
        Assert.Equal("TextView", note!.Name.LocalName);
        Assert.Equal("@string/monitoring_sensitivity_note", (string?)note.Attribute(AndroidNamespace + "text"));

        var seekBar = FindById(monitoring, "@+id/monitoring_sensitivity");
        Assert.NotNull(seekBar);
        Assert.Equal("SeekBar", seekBar!.Name.LocalName);
        var contentDescription = (string?)seekBar.Attribute(AndroidNamespace + "contentDescription");
        Assert.False(
            string.IsNullOrWhiteSpace(contentDescription),
            "monitoring_sensitivity: SeekBar должен иметь android:contentDescription для TalkBack.");
        Assert.Equal("4", (string?)seekBar.Attribute(AndroidNamespace + "max"));
        Assert.Equal("48dp", (string?)seekBar.Attribute(AndroidNamespace + "minHeight"));
        Assert.Null(seekBar.Attribute(AndroidNamespace + "minWidth"));

        var value = FindById(monitoring, "@+id/monitoring_sensitivity_value");
        Assert.NotNull(value);
        Assert.Equal("TextView", value!.Name.LocalName);
        Assert.Equal("polite", (string?)value.Attribute(AndroidNamespace + "accessibilityLiveRegion"));
        Assert.Equal(
            "@string/monitoring_sensitivity_value_format",
            (string?)value.Attribute(AndroidNamespace + "text"));

        foreach (var (id, expectedText) in new[]
        {
            ("@+id/monitoring_auto_calibrate", "@string/monitoring_auto_calibrate"),
            ("@+id/monitoring_cry_ai", "@string/monitoring_cry_ai"),
        })
        {
            var checkBox = FindById(monitoring, id);
            Assert.NotNull(checkBox);
            Assert.Equal("CheckBox", checkBox!.Name.LocalName);
            Assert.Equal(expectedText, (string?)checkBox.Attribute(AndroidNamespace + "text"));
            Assert.Equal("48dp", (string?)checkBox.Attribute(AndroidNamespace + "minHeight"));
        }

        var strings = LoadStrings();
        foreach (var name in new[]
        {
            "monitoring_dim_screen",
            "monitoring_sensitivity_title",
            "monitoring_sensitivity_value_format",
            "monitoring_sensitivity_very_low",
            "monitoring_sensitivity_low",
            "monitoring_sensitivity_normal",
            "monitoring_sensitivity_high",
            "monitoring_sensitivity_very_high",
            "monitoring_auto_calibrate",
            "monitoring_cry_ai",
            "monitoring_sensitivity_note",
            "monitoring_sound_check_title",
            "monitoring_sound_check_message",
            "monitoring_sound_check_ok",
            "cd_monitoring_sensitivity",
        })
        {
            Assert.True(
                strings.TryGetValue(name, out var stringValue) && !string.IsNullOrWhiteSpace(stringValue),
                $"strings.xml: нет строки {name}.");
        }

        var source = File.ReadAllText(
            ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/MonitoringActivity.cs"));
        foreach (var token in new[]
        {
            "DimScreenKey",
            "ApplyScreenDim",
            "ScreenBrightness",
            "sound_check_shown",
            "ShowSoundCheckIfNeeded",
            "monitoring_dim_screen",
            "monitoring_sensitivity_section",
            "monitoring_sensitivity",
            "monitoring_auto_calibrate",
            "monitoring_cry_ai",
        })
        {
            Assert.True(
                source.Contains(token, StringComparison.Ordinal),
                $"MonitoringActivity.cs: нет обращения к {token}.");
        }

        var storePath = ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Composition/AudioDetectionSettingsStore.cs");
        Assert.True(File.Exists(storePath), "Не найден AudioDetectionSettingsStore.");
        var storeSource = File.ReadAllText(storePath, System.Text.Encoding.UTF8);
        foreach (var token in new[]
        {
            "IAudioDetectionSettings",
            "ICryDetectionSettings",
            "babymonitor_ui",
            "audio_sensitivity",
            "audio_auto_calibrate",
            "cry_ai_enabled",
            "volatile AudioLevelOptions",
            "AudioSensitivityPresets.CreateOptions",
            "SetSensitivity",
            "SetAutoCalibrate",
            "SetCryAiEnabled",
        })
        {
            Assert.True(
                storeSource.Contains(token, StringComparison.Ordinal),
                $"AudioDetectionSettingsStore.cs: нет {token}.");
        }

        var factorySource = File.ReadAllText(
            ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Composition/MediaSessionFactory.cs"));
        Assert.Contains("IAudioDetectionSettings", factorySource, StringComparison.Ordinal);
        Assert.Contains("detectionSettings:", factorySource, StringComparison.Ordinal);
        var applicationSource = File.ReadAllText(
            ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/BabyMonitorApplication.cs"));
        Assert.Contains("AudioDetectionSettingsStore", applicationSource, StringComparison.Ordinal);

        // M-6: секция чувствительности и диалог проверки звука — Parent-only; Render не работает
        // после destroy; диалог показывается безопасно и флаг пишется только после Show().
        var renderAudioSettings = ExtractMember(source, "private void RenderAudioSettings()");
        Assert.Contains("DeviceRole.Parent", renderAudioSettings, StringComparison.Ordinal);

        var render = ExtractMember(source, "private void Render()");
        Assert.Contains("IsFinishing", render, StringComparison.Ordinal);
        Assert.Contains("IsDestroyed", render, StringComparison.Ordinal);

        var showSoundCheck = ExtractMember(source, "private void ShowSoundCheckIfNeeded(");
        Assert.Contains("IsFinishing", showSoundCheck, StringComparison.Ordinal);
        Assert.Contains("IsDestroyed", showSoundCheck, StringComparison.Ordinal);
        Assert.Contains("DeviceRole.Parent", showSoundCheck, StringComparison.Ordinal);
        var showIndex = showSoundCheck.IndexOf("dialog.Show()", StringComparison.Ordinal);
        var flagIndex = showSoundCheck.IndexOf("PutBoolean(SoundCheckShownKey", StringComparison.Ordinal);
        Assert.True(showIndex >= 0, "ShowSoundCheckIfNeeded: не найден вызов dialog.Show().");
        Assert.True(
            flagIndex > showIndex,
            "ShowSoundCheckIfNeeded: sound_check_shown должен записываться только после dialog.Show() (M-5).");

        // M-6: восстановление яркости вызывается и в OnPause, и в OnDestroy.
        Assert.Contains(
            "RestoreScreenBrightness()",
            ExtractMember(source, "protected override void OnPause()"),
            StringComparison.Ordinal);
        Assert.Contains(
            "RestoreScreenBrightness()",
            ExtractMember(source, "protected override void OnDestroy()"),
            StringComparison.Ordinal);
    }

    private static XElement? FindById(XDocument document, string id) =>
        document.Descendants().SingleOrDefault(element =>
            string.Equals((string?)element.Attribute(AndroidNamespace + "id"), id, StringComparison.Ordinal));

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

    private static Dictionary<string, string> LoadStrings() =>
        XDocument.Load(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/values/strings.xml"))
            .Descendants()
            .Where(element => element.Name.LocalName == "string")
            .Select(element => (Name: (string?)element.Attribute("name"), Value: element.Value))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .ToDictionary(item => item.Name!, item => item.Value, StringComparer.Ordinal);

    [Fact]
    public void Прогрессбары_доступны_для_TalkBack()
    {
        var violations = new List<string>();

        foreach (var path in EnumerateActivityLayouts())
        {
            var fileName = Path.GetFileName(path);
            var document = XDocument.Load(path);

            foreach (var progressBar in document.Descendants().Where(element => element.Name.LocalName == "ProgressBar"))
            {
                var id = (string?)progressBar.Attribute(AndroidNamespace + "id") ?? "<без id>";
                var importantForAccessibility =
                    (string?)progressBar.Attribute(AndroidNamespace + "importantForAccessibility")
                    ?? (string?)progressBar.Attribute("importantForAccessibility");
                var contentDescription =
                    (string?)progressBar.Attribute(AndroidNamespace + "contentDescription")
                    ?? (string?)progressBar.Attribute("contentDescription");

                var isHiddenFromAccessibility = string.Equals(importantForAccessibility, "no", StringComparison.Ordinal);
                var hasContentDescription = !string.IsNullOrWhiteSpace(contentDescription);

                if (!isHiddenFromAccessibility && !hasContentDescription)
                {
                    violations.Add($"{fileName}:{id} — нет android:importantForAccessibility=\"no\" и нет android:contentDescription");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Каждый ProgressBar на activity_*.xml должен быть скрыт от TalkBack (android:importantForAccessibility=\"no\") " +
            "или иметь непустой android:contentDescription: " + ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Кнопки_имеют_видимое_disabled_состояние()
    {
        var violations = new List<string>();

        var stylesPath = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/values/styles.xml");
        Assert.True(File.Exists(stylesPath), $"Файл стилей не найден: {stylesPath}.");

        var styles = XDocument.Load(stylesPath);
        foreach (var (styleName, expectedTextColor) in new[]
        {
            ("Widget.BabyMonitor.Button", "@color/button_text_on_primary"),
            ("Widget.BabyMonitor.Button.Secondary", "@color/button_text_primary"),
            ("Widget.BabyMonitor.Button.Text", "@color/button_text_primary"),
        })
        {
            var style = styles.Descendants()
                .SingleOrDefault(element =>
                    element.Name.LocalName == "style"
                    && string.Equals((string?)element.Attribute("name"), styleName, StringComparison.Ordinal));
            if (style is null)
            {
                violations.Add($"styles.xml: не найден стиль {styleName}");
                continue;
            }

            var textColorItem = style.Elements()
                .SingleOrDefault(element =>
                    element.Name.LocalName == "item"
                    && string.Equals((string?)element.Attribute("name"), "android:textColor", StringComparison.Ordinal));
            var textColor = textColorItem?.Value.Trim();
            if (!string.Equals(textColor, expectedTextColor, StringComparison.Ordinal))
            {
                violations.Add($"styles.xml:{styleName} android:textColor=\"{textColor ?? "<не задано>"}\" — ожидался {expectedTextColor}");
            }
        }

        foreach (var fileName in new[]
        {
            "button_text_on_primary.xml",
            "button_text_primary.xml",
        })
        {
            var path = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/color/" + fileName);
            if (!File.Exists(path))
            {
                violations.Add($"Resources/color/{fileName}: файл не найден");
                continue;
            }

            var document = XDocument.Load(path);
            if (document.Root is null || document.Root.Name.LocalName != "selector")
            {
                violations.Add($"Resources/color/{fileName}: корень должен быть selector, фактически {document.Root?.Name.LocalName ?? "<пусто>"}");
                continue;
            }

            var items = document.Root.Elements().Where(element => element.Name.LocalName == "item").ToList();
            var hasDisabled = items.Any(item =>
                string.Equals((string?)item.Attribute(AndroidNamespace + "state_enabled"), "false", StringComparison.Ordinal));
            var hasEnabled = items.Any(item =>
                !string.Equals((string?)item.Attribute(AndroidNamespace + "state_enabled"), "false", StringComparison.Ordinal));
            if (!hasDisabled)
            {
                violations.Add($"Resources/color/{fileName}: нет item с android:state_enabled=\"false\"");
            }

            if (!hasEnabled)
            {
                violations.Add($"Resources/color/{fileName}: нет item для enabled-состояния (без android:state_enabled=\"false\")");
            }
        }

        foreach (var fileName in new[]
        {
            "bg_button_primary.xml",
            "bg_button_secondary.xml",
            "bg_button_text.xml",
        })
        {
            var path = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/drawable/" + fileName);
            if (!File.Exists(path))
            {
                violations.Add($"Resources/drawable/{fileName}: файл не найден");
                continue;
            }

            var document = XDocument.Load(path);
            if (document.Root is null || document.Root.Name.LocalName != "selector")
            {
                violations.Add($"Resources/drawable/{fileName}: корень должен быть selector для состояний кнопки");
                continue;
            }

            var hasDisabled = document.Descendants()
                .Any(element =>
                    string.Equals((string?)element.Attribute(AndroidNamespace + "state_enabled"), "false", StringComparison.Ordinal));
            if (!hasDisabled)
            {
                violations.Add($"Resources/drawable/{fileName}: нет элемента с android:state_enabled=\"false\"");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Кнопки должны иметь видимое disabled-состояние (отдельные цвета текста и drawable по state_enabled): " +
            ArchitectureTestSupport.FormatList(violations));
    }

    private static IEnumerable<string> EnumerateActivityLayouts()
    {
        var layoutDirectory = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/layout");
        var files = Directory.EnumerateFiles(layoutDirectory, "activity_*.xml")
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(files);
        return files;
    }

    private static XDocument LoadLayout(string fileName) =>
        XDocument.Load(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/layout/" + fileName));

    private static string ReadActivitySource(string fileName) =>
        File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/" + fileName));
}
