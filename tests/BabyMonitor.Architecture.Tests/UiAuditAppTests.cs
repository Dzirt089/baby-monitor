using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Аудит UI-зоны App (2026-12-24): guard-проверки находок U01–U18 и U20 по исходникам
/// Activity, layout-ресурсам и strings.xml. Тесты фиксируют поведение App-слоя без ссылки
/// на Android-проект (как остальные architecture guards).
/// </summary>
public sealed class UiAuditAppTests
{
    private const string AndroidNamespaceUri = "http://schemas.android.com/apk/res/android";
    private static readonly XNamespace AndroidNamespace = AndroidNamespaceUri;

    [Fact]
    public void U01_MonitoringActivity_игнорирует_снимок_чужой_роли_и_блокирует_Stop()
    {
        var source = ReadAppSource("MonitoringActivity.cs");
        var render = ExtractMember(source, "private void Render()");

        Assert.True(
            Regex.IsMatch(
                render,
                @"snapshot\s*\.\s*Role\s*(?:!=|is\s+not)\s*_role",
                RegexOptions.CultureInvariant),
            "MonitoringActivity.Render: snapshot чужой роли должен игнорироваться " +
            "(проверка snapshot.Role != _role / snapshot.Role is not _role).");
        Assert.Contains("snapshot = null;", render, StringComparison.Ordinal);
        Assert.True(
            Regex.IsMatch(
                render,
                @"_stop\s*\.\s*Enabled\s*=[^;]*IsRoleMismatch",
                RegexOptions.CultureInvariant | RegexOptions.Singleline),
            "MonitoringActivity.Render: Stop должен быть отключён при чужой роли (IsRoleMismatch).");
    }

    [Fact]
    public void U01_DiagnosticsActivity_игнорирует_чужой_foreground_и_показывает_notice()
    {
        var source = ReadAppSource("DiagnosticsActivity.cs");
        var render = ExtractMember(source, "private void Render()");

        Assert.True(
            Regex.IsMatch(
                render,
                @"foreground\s*\.\s*Role\s*(?:!=|is\s+not)\s*_role",
                RegexOptions.CultureInvariant),
            "DiagnosticsActivity.Render: foreground чужой роли должен игнорироваться.");
        Assert.Contains("foreground = null;", render, StringComparison.Ordinal);

        var copy = ExtractMember(source, "private void CopyDiagnosticsReport()");
        Assert.True(
            Regex.IsMatch(copy, @"Role\s*==\s*_role|Role\s*!=\s*_role", RegexOptions.CultureInvariant),
            "DiagnosticsActivity.CopyDiagnosticsReport: отчёт не должен включать снимок чужой роли.");

        Assert.NotNull(FindById(LoadLayout("activity_diagnostics.xml"), "@+id/diagnostics_role_mismatch"));
        Assert.True(LoadStrings().ContainsKey("diagnostics_role_mismatch"));
    }

    [Fact]
    public void U02_ParentStateBadge_показывается_только_при_MediaFlowing()
    {
        var source = ReadAppSource("MonitoringActivity.cs");
        var badge = ExtractMember(source, "private void RenderStateBadge(");

        Assert.Contains("MediaSessionState.MediaFlowing", badge, StringComparison.Ordinal);
        Assert.DoesNotContain("!media.IsRunning", badge, StringComparison.Ordinal);
    }

    [Fact]
    public void U03_MainActivity_подписан_на_SnapshotChanged_и_отписывается()
    {
        var source = ReadAppSource("MainActivity.cs");
        Assert.Matches(@"SnapshotChanged\s*\+=\s*OnSessionSnapshotChanged", source);
        Assert.Matches(@"SnapshotChanged\s*-=\s*OnSessionSnapshotChanged", source);

        var handler = ExtractMember(source, "private void OnSessionSnapshotChanged(");
        Assert.Contains("RefreshActiveSession", handler, StringComparison.Ordinal);

        var destroy = ExtractMember(source, "protected override void OnDestroy()");
        Assert.Contains("SnapshotChanged -= OnSessionSnapshotChanged", destroy, StringComparison.Ordinal);
    }

    [Fact]
    public void U04_MainActivity_диалог_обновления_только_в_resumed_и_закрывается_в_OnDestroy()
    {
        var source = ReadAppSource("MainActivity.cs");
        Assert.Matches(@"private\s+AlertDialog\?\s+_updateDialog\b", source);

        var onResume = ExtractMember(source, "protected override void OnResume()");
        Assert.Contains("_isResumed = true", onResume, StringComparison.Ordinal);
        var onPause = ExtractMember(source, "protected override void OnPause()");
        Assert.Contains("_isResumed = false", onPause, StringComparison.Ordinal);

        var show = ExtractMember(source, "private void ShowUpdateAvailableDialog(");
        Assert.Contains("IsFinishing", show, StringComparison.Ordinal);
        Assert.Contains("IsDestroyed", show, StringComparison.Ordinal);
        Assert.Contains("_isResumed", show, StringComparison.Ordinal);
        Assert.Contains("_updateDialog", show, StringComparison.Ordinal);

        var destroy = ExtractMember(source, "protected override void OnDestroy()");
        Assert.Contains("_updateDialog", destroy, StringComparison.Ordinal);
        Assert.Contains("Dismiss()", destroy, StringComparison.Ordinal);
    }

    [Fact]
    public void U05_Подсказка_проверки_звука_только_при_MediaFlowing()
    {
        var source = ReadAppSource("MonitoringActivity.cs");
        var method = ExtractMember(source, "private void ShowSoundCheckIfNeeded(");

        Assert.Contains("MediaSessionState.MediaFlowing", method, StringComparison.Ordinal);
        Assert.DoesNotContain("MonitoringForegroundState.Running", method, StringComparison.Ordinal);
    }

    [Fact]
    public void U06_DiagnosticsActivity_скрывает_ИИ_плача_Child_до_данных()
    {
        var source = ReadAppSource("DiagnosticsActivity.cs");
        var method = ExtractMember(source, "private void RenderChildCryAi(");

        Assert.Contains("MediaFlowing", method, StringComparison.Ordinal);
        Assert.Contains("ViewStates.Gone", method, StringComparison.Ordinal);
        Assert.DoesNotContain("if (media is null)\n", method, StringComparison.Ordinal);
    }

    [Fact]
    public void U07_DiagnosticsActivity_локальная_ошибка_не_сбрасывается_Render()
    {
        var source = ReadAppSource("DiagnosticsActivity.cs");
        Assert.Matches(@"private\s+string\?\s+_localErrorCode\b", source);

        var render = ExtractMember(source, "private void Render()");
        Assert.Contains("_localErrorCode", render, StringComparison.Ordinal);

        var show = ExtractMember(source, "private void ShowDiagnosticsError(");
        Assert.Contains("_localErrorCode = code", show, StringComparison.Ordinal);

        var refresh = ExtractMember(source, "private async Task RefreshScreenAsync()");
        Assert.Contains("ClearLocalError()", refresh, StringComparison.Ordinal);
        Assert.Contains("private void ClearLocalError()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void U08_UpdateActivity_переживает_поворот_без_отмены_и_повторной_автопроверки()
    {
        var source = ReadAppSource("UpdateActivity.cs");
        var attribute = Regex.Match(
            source,
            @"\[Activity\((?<args>.*?)\)\]",
            RegexOptions.CultureInvariant | RegexOptions.Singleline);
        Assert.True(attribute.Success, "UpdateActivity: не найден атрибут [Activity(...)].");
        var args = attribute.Groups["args"].Value;
        Assert.Matches(@"\bConfigurationChanges\s*=", args);
        foreach (var flag in new[] { "Orientation", "ScreenSize", "KeyboardHidden" })
        {
            Assert.Contains(flag, args, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("UiMode", args, StringComparison.Ordinal);
    }

    [Fact]
    public void U09_UpdateActivity_кнопка_установки_только_при_UpdateAvailable()
    {
        var source = ReadAppSource("UpdateActivity.cs");
        var render = ExtractMember(source, "private void Render()");

        Assert.True(
            Regex.IsMatch(
                render,
                @"_install\s*\.\s*Enabled\s*=[^;]*UpdateScreenStatus\s*\.\s*UpdateAvailable",
                RegexOptions.CultureInvariant | RegexOptions.Singleline),
            "UpdateActivity.Render: установка должна быть доступна только при UpdateAvailable.");
    }

    [Fact]
    public void U10_Ссылка_релиза_кликабельна_и_открывается_с_fallback()
    {
        var layout = LoadLayout("activity_about.xml");
        var link = FindById(layout, "@+id/about_release_link");
        Assert.NotNull(link);
        Assert.Equal("true", (string?)link!.Attribute(AndroidNamespace + "clickable"));
        Assert.Equal("true", (string?)link.Attribute(AndroidNamespace + "focusable"));
        Assert.Equal("48dp", (string?)link.Attribute(AndroidNamespace + "minHeight"));

        var source = ReadAppSource("AboutActivity.cs");
        Assert.Contains("releaseLink.Click +=", source, StringComparison.Ordinal);
        Assert.Contains("Intent.ActionView", source, StringComparison.Ordinal);
        Assert.Contains("CopyReleaseLinkToClipboard", source, StringComparison.Ordinal);
        Assert.Contains("ActivityNotFoundException", source, StringComparison.Ordinal);
    }

    [Fact]
    public void U11_AboutActivity_не_проверяет_ResolveActivity_для_ACTION_SEND()
    {
        var source = ReadAppSource("AboutActivity.cs");
        Assert.DoesNotContain("ResolveActivity", source, StringComparison.Ordinal);
        Assert.Contains("Intent.CreateChooser", source, StringComparison.Ordinal);
        Assert.Contains("ActivityNotFoundException", source, StringComparison.Ordinal);
        Assert.Contains("SecurityException", source, StringComparison.Ordinal);
        Assert.Contains("CopyReleaseLinkToClipboard", source, StringComparison.Ordinal);
    }

    [Fact]
    public void U12_UpdateActivity_запрещает_установку_при_активном_мониторинге()
    {
        var source = ReadAppSource("UpdateActivity.cs");
        Assert.Contains("ForegroundSessionHostFactory.Create(this)", source, StringComparison.Ordinal);
        Assert.Contains("GetSnapshotAsync", source, StringComparison.Ordinal);
        Assert.Contains("IsTerminal", source, StringComparison.Ordinal);
        Assert.Contains("_monitoringActive", source, StringComparison.Ordinal);

        var render = ExtractMember(source, "private void Render()");
        Assert.True(
            Regex.IsMatch(
                render,
                @"_install\s*\.\s*Enabled\s*=[^;]*!\s*IsMonitoringBlocked\s*\(\s*\)",
                RegexOptions.CultureInvariant | RegexOptions.Singleline),
            "UpdateActivity.Render: установка должна быть запрещена при активном/неизвестном мониторинге.");

        Assert.NotNull(FindById(LoadLayout("activity_update.xml"), "@+id/update_monitoring_notice"));
        Assert.True(LoadStrings().ContainsKey("update_monitoring_active"));
        Assert.True(File.Exists(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Composition/ForegroundSessionHostFactory.cs")));
    }

    [Fact]
    public void U13_UpdateActivity_показывает_размер_заметки_и_предупреждает_о_мобильной_сети()
    {
        var layout = LoadLayout("activity_update.xml");
        Assert.NotNull(FindById(layout, "@+id/update_size"));
        Assert.NotNull(FindById(layout, "@+id/update_notes"));

        var strings = LoadStrings();
        foreach (var key in new[]
                 {
                     "update_size_format",
                     "update_notes_format",
                     "update_mobile_confirm_title",
                     "update_mobile_confirm_message",
                 })
        {
            Assert.True(strings.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value),
                $"strings.xml: нет строки {key}.");
        }

        var source = ReadAppSource("UpdateActivity.cs");
        foreach (var token in new[]
                 {
                     "SizeBytes",
                     "Notes",
                     "ConnectivityManager",
                     "TransportType.Wifi",
                     "TransportType.Ethernet",
                     "AlertDialog",
                     "update_mobile_confirm_title",
                     "update_size_format",
                     "update_notes_format",
                 })
        {
            Assert.Contains(token, source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void U14_PendingUserAction_сохраняется_и_отображается_после_перезапуска()
    {
        var source = ReadAppSource("Composition/UpdateInstallStatusSource.cs");
        Assert.True(
            Regex.IsMatch(
                source,
                @"UpdateInstallStatus\s*\.\s*PendingUserAction\s*=>\s*UpdateInstallOutcome\s*\.\s*PendingUserAction",
                RegexOptions.CultureInvariant),
            "UpdateInstallStatusSource: PendingUserAction должен мапиться в исход, а не в null.");
        Assert.Contains("GetSharedPreferences", source, StringComparison.Ordinal);
        Assert.Contains("TakePendingOutcome", source, StringComparison.Ordinal);

        var contract = ReadAppSource("Presentation/IUpdateInstallStatusSource.cs");
        Assert.Contains("PendingUserAction", contract, StringComparison.Ordinal);

        var viewModel = ReadAppSource("Presentation/UpdateViewModel.cs");
        Assert.Contains("UpdateInstallOutcome.PendingUserAction", viewModel, StringComparison.Ordinal);
        Assert.Contains("UpdateScreenStatus.InstallPending", viewModel, StringComparison.Ordinal);

        var activity = ReadAppSource("UpdateActivity.cs");
        Assert.Contains("UpdateScreenStatus.InstallPending", activity, StringComparison.Ordinal);
        Assert.True(LoadStrings().ContainsKey("update_status_install_pending"));
    }

    [Fact]
    public void U15_Обучение_отмечается_после_показа_сохраняет_шаг_и_имеет_Пропустить()
    {
        var store = ReadAppSource("Composition/TutorialSettingsStore.cs");
        var consume = ExtractMember(store, "public static bool TryConsumeFirstRun(");
        Assert.DoesNotContain("PutBoolean", consume, StringComparison.Ordinal);
        Assert.Contains("MarkSeen", store, StringComparison.Ordinal);

        var main = ReadAppSource("MainActivity.cs");
        Assert.Contains("TutorialSettingsStore.TryConsumeFirstRun(this)", main, StringComparison.Ordinal);

        var tutorial = ReadAppSource("TutorialActivity.cs");
        Assert.Contains("OnSaveInstanceState", tutorial, StringComparison.Ordinal);
        Assert.Contains("GetInt", tutorial, StringComparison.Ordinal);
        Assert.Contains("MarkSeen", tutorial, StringComparison.Ordinal);
        Assert.Contains("tutorial_skip", tutorial, StringComparison.Ordinal);

        var layout = LoadLayout("activity_tutorial.xml");
        Assert.NotNull(FindById(layout, "@+id/tutorial_skip"));
        Assert.True(LoadStrings().ContainsKey("tutorial_skip"));
        Assert.Contains("Сначала", LoadStrings()["tutorial_step2_body"], StringComparison.Ordinal);
    }

    [Fact]
    public void U16_PairingActivity_подсказка_соответствует_видимым_элементам_и_ошибки_камеры_без_жаргона()
    {
        var source = ReadAppSource("PairingActivity.cs");
        Assert.Contains("pairing_hint_trusted", source, StringComparison.Ordinal);

        var strings = LoadStrings();
        Assert.True(strings.TryGetValue("pairing_hint_trusted", out var trustedHint)
            && !string.IsNullOrWhiteSpace(trustedHint),
            "strings.xml: нет строки pairing_hint_trusted.");

        var technicalMarkers = new[]
        {
            "YUV_420_888",
            "ImageReader",
            "surface",
            "capture session",
            "preview request",
            "preview",
        };
        var violations = new List<string>();
        foreach (var pair in strings.Where(pair => pair.Key.StartsWith("qr_", StringComparison.Ordinal)))
        {
            foreach (var marker in technicalMarkers)
            {
                if (pair.Value.Contains(marker, StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add($"{pair.Key}=\"{pair.Value}\" (маркер {marker})");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Ошибки камеры не должны содержать технический жаргон: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void U17_MonitoringActivity_проверяет_peer_и_LAN_до_старта_и_ведёт_в_Pairing_или_WiFi()
    {
        var source = ReadAppSource("MonitoringActivity.cs");
        Assert.Contains("StartWithPreflightAsync", source, StringComparison.Ordinal);
        Assert.Contains("MonitoringPreflight", source, StringComparison.Ordinal);
        Assert.Contains("ShowStartBlocked", source, StringComparison.Ordinal);
        Assert.Contains("typeof(PairingActivity)", source, StringComparison.Ordinal);
        Assert.Contains("ActionWifiSettings", source, StringComparison.Ordinal);
        Assert.Contains("monitoring_start_requires_pairing", source, StringComparison.Ordinal);
        Assert.Contains("monitoring_start_no_wifi", source, StringComparison.Ordinal);

        var preflightPath = ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Composition/MonitoringPreflight.cs");
        Assert.True(File.Exists(preflightPath), "Не найден Composition/MonitoringPreflight.cs.");
        var preflight = File.ReadAllText(preflightPath);
        foreach (var token in new[]
                 {
                     "TrustedPeerSelector",
                     "GetAllAsync",
                     "TransportType.Wifi",
                     "TransportType.Ethernet",
                     "GetNetworkCapabilities",
                 })
        {
            Assert.Contains(token, preflight, StringComparison.Ordinal);
        }

        var strings = LoadStrings();
        foreach (var key in new[]
                 {
                     "monitoring_start_requires_pairing",
                     "monitoring_start_no_wifi",
                     "monitoring_start_open_pairing",
                     "monitoring_start_open_wifi_settings",
                     "monitoring_start_cancel",
                 })
        {
            Assert.True(strings.ContainsKey(key), $"strings.xml: нет строки {key}.");
        }
    }

    [Fact]
    public void U18_Найденное_обновление_передаётся_в_UpdateActivity_без_повторной_проверки_и_ошибка_не_теряется()
    {
        var main = ReadAppSource("MainActivity.cs");
        Assert.Contains("PutExtra", main, StringComparison.Ordinal);
        Assert.Contains("UpdateActivity.ExtraPreloadedUpdate", main, StringComparison.Ordinal);
        Assert.Contains("AutoCheck", main, StringComparison.Ordinal);

        var update = ReadAppSource("UpdateActivity.cs");
        Assert.Contains("ExtraPreloadedUpdate", update, StringComparison.Ordinal);
        Assert.Contains("ApplyPreloadedUpdate", update, StringComparison.Ordinal);
        Assert.DoesNotContain("_initialCheck = ExecuteAsync(token => autoCheckModel.CheckAsync(token));",
            update, StringComparison.Ordinal);

        var viewModel = ReadAppSource("Presentation/UpdateViewModel.cs");
        Assert.Contains("ApplyPreloadedUpdate", viewModel, StringComparison.Ordinal);

        // Ошибка фоновой автопроверки должна наблюдаться (лог/тип), а не молча теряться.
        var runCheck = ExtractMember(main, "private async Task RunAutoUpdateCheckAsync(");
        Assert.Contains("!result.IsSuccess", runCheck, StringComparison.Ordinal);
        Assert.Contains("Log.Warn", runCheck, StringComparison.Ordinal);
    }

    [Fact]
    public void U20_Ripple_маска_не_прозрачная_и_contentDescription_включает_видимый_текст()
    {
        var strings = LoadStrings();

        foreach (var fileName in new[]
                 {
                     "bg_button_text.xml",
                 })
        {
            var document = XDocument.Load(ArchitectureTestSupport.GetPathFromRoot(
                "src/BabyMonitor.App/Resources/drawable/" + fileName));
            var mask = document.Descendants()
                .SingleOrDefault(element =>
                    element.Name.LocalName == "item"
                    && string.Equals((string?)element.Attribute(AndroidNamespace + "id"), "@android:id/mask", StringComparison.Ordinal));
            Assert.NotNull(mask);
            var solid = mask!.Descendants().SingleOrDefault(element => element.Name.LocalName == "solid");
            Assert.NotNull(solid);
            var color = (string?)solid!.Attribute(AndroidNamespace + "color");
            Assert.NotEqual("@android:color/transparent", color);
        }

        var violations = new List<string>();
        foreach (var layoutName in new[]
                 {
                     "activity_main.xml",
                     "activity_monitoring.xml",
                     "activity_diagnostics.xml",
                     "activity_update.xml",
                     "activity_tutorial.xml",
                     "activity_pairing.xml",
                     "activity_about.xml",
                     "activity_settings.xml",
                     "activity_battery_setup.xml",
                 })
        {
            var layoutPath = ArchitectureTestSupport.GetPathFromRoot(
                "src/BabyMonitor.App/Resources/layout/" + layoutName);
            if (!File.Exists(layoutPath))
            {
                violations.Add($"{layoutName}: layout не найден");
                continue;
            }

            var document = XDocument.Load(layoutPath);
            foreach (var button in document.Descendants().Where(element => element.Name.LocalName == "Button"))
            {
                var textRef = (string?)button.Attribute(AndroidNamespace + "text");
                var cdRef = (string?)button.Attribute(AndroidNamespace + "contentDescription");
                if (string.IsNullOrWhiteSpace(textRef) || string.IsNullOrWhiteSpace(cdRef))
                {
                    continue;
                }

                if (!textRef.StartsWith("@string/", StringComparison.Ordinal)
                    || !cdRef.StartsWith("@string/", StringComparison.Ordinal))
                {
                    continue;
                }

                var textName = textRef["@string/".Length..];
                var cdName = cdRef["@string/".Length..];
                if (!strings.TryGetValue(textName, out var text) || !strings.TryGetValue(cdName, out var cd))
                {
                    continue;
                }

                if (text.Length < 2 || !text.Any(char.IsLetter))
                {
                    continue;
                }

                if (!cd.Contains(text, StringComparison.OrdinalIgnoreCase))
                {
                    var id = (string?)button.Attribute(AndroidNamespace + "id") ?? "<без id>";
                    violations.Add($"{layoutName}:{id} cd=\"{cd}\" не содержит текст \"{text}\"");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "contentDescription кнопки должен включать видимый текст (labelInName): " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void U20_Кнопки_настройки_отключаются_при_выданном_доступе()
    {
        var source = ReadAppSource("MonitoringActivity.cs");
        var dnd = ExtractMember(source, "private void RenderDndStatus()");
        var fullScreen = ExtractMember(source, "private void RenderFullScreenStatus()");

        Assert.True(
            Regex.IsMatch(dnd, @"_dndSettings\??\.\s*Enabled\s*=\s*!\s*granted", RegexOptions.CultureInvariant),
            "RenderDndStatus: кнопка настроек должна отключаться, когда доступ уже выдан.");
        Assert.True(
            Regex.IsMatch(fullScreen, @"_fullScreenSettings\??\.\s*Enabled\s*=\s*!\s*granted", RegexOptions.CultureInvariant),
            "RenderFullScreenStatus: кнопка настроек должна отключаться, когда доступ уже выдан.");
    }

    [Fact]
    public void U20_EdgeToEdgeInsets_без_мёртвой_ветки_API_ниже_30()
    {
        var source = ReadFile("src/BabyMonitor.App/EdgeToEdgeInsets.cs");
        Assert.DoesNotContain("SystemWindowInsetLeft", source, StringComparison.Ordinal);
        Assert.DoesNotContain("SystemWindowInsetBottom", source, StringComparison.Ordinal);
        Assert.Contains("WindowInsets.Type.Ime()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void U20_DiagnosticsActivity_padding_в_dp_а_не_в_пикселях()
    {
        var source = ReadAppSource("DiagnosticsActivity.cs");
        Assert.DoesNotContain("SetPadding(0, 10, 0, 10)", source, StringComparison.Ordinal);
        Assert.Contains("SetPadding", source, StringComparison.Ordinal);
    }

    [Fact]
    public void U20_Строки_обучения_обновлены_и_текст_проверки_звука_соответствует_реальности()
    {
        var strings = LoadStrings();
        Assert.False(string.IsNullOrWhiteSpace(strings["tutorial_step2_body"]));
        Assert.DoesNotContain("Приложение не является медицинским изделием", strings["monitoring_sound_check_message"], StringComparison.Ordinal);
    }

    private static string ReadAppSource(string relativePath) =>
        ReadFile("src/BabyMonitor.App/" + relativePath);

    private static string ReadFile(string relativePath) =>
        File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(relativePath));

    private static XDocument LoadLayout(string fileName) =>
        XDocument.Load(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Resources/layout/" + fileName));

    private static XElement? FindById(XDocument document, string id) =>
        document.Descendants().SingleOrDefault(element =>
            string.Equals((string?)element.Attribute(AndroidNamespace + "id"), id, StringComparison.Ordinal));

    private static Dictionary<string, string> LoadStrings()
    {
        var path = ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Resources/values/strings.xml");
        var entries = XDocument.Load(path)
            .Descendants()
            .Where(element => element.Name.LocalName == "string")
            .Select(element => (Name: (string?)element.Attribute("name"), Value: element.Value))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .ToList();
        return entries.ToDictionary(item => item.Name!, item => item.Value, StringComparer.Ordinal);
    }

    private static string ExtractMember(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Не найден член {signature}.");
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
}
