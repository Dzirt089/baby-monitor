using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Повторная верификация UI-зоны App: fail-closed проверка мониторинга при обновлении,
/// «н/д» для ИИ плача Child без подтверждённого CryState, совет обновить оба устройства при
/// несовместимой версии pairing, непрозрачная ripple-маска, заголовок блокировки старта по роли
/// и сопутствующие исправления.
/// </summary>
public sealed class UiAuditVerificationTests
{
    private const string AndroidNamespaceUri = "http://schemas.android.com/apk/res/android";
    private static readonly XNamespace AndroidNamespace = AndroidNamespaceUri;

    [Fact]
    public void B1_UpdateActivity_ошибка_проверки_мониторинга_блокирует_установку_fail_closed()
    {
        var source = ReadAppSource("UpdateActivity.cs");

        Assert.Contains("_monitoringStateUnknown", source, StringComparison.Ordinal);
        Assert.Contains("IsMonitoringBlocked()", source, StringComparison.Ordinal);

        var refresh = ExtractMember(source, "private async Task RefreshMonitoringStateAsync()");
        Assert.Contains("ApplyMonitoringCheckFailed()", refresh, StringComparison.Ordinal);
        Assert.Contains("ForegroundSessionErrorCodes.NotRunning", refresh, StringComparison.Ordinal);
        Assert.Contains("GetSnapshotAsync", refresh, StringComparison.Ordinal);

        var render = ExtractMember(source, "private void Render()");
        Assert.Matches(
            @"_install\s*\.\s*Enabled\s*=[^;]*IsMonitoringBlocked\s*\(\s*\)",
            render);
        Assert.Contains("update_monitoring_unavailable", render, StringComparison.Ordinal);

        var confirm = ExtractMember(source, "private void ShowMobileDownloadConfirmation(");
        Assert.DoesNotContain("DownloadAndInstallAsync", confirm, StringComparison.Ordinal);
        Assert.Contains("StartDownloadIfAllowedAsync", confirm, StringComparison.Ordinal);

        var startDownload = ExtractMember(source, "private async Task StartDownloadIfAllowedAsync()");
        Assert.Contains("RefreshMonitoringStateAsync()", startDownload, StringComparison.Ordinal);
        Assert.Contains("IsMonitoringBlocked()", startDownload, StringComparison.Ordinal);
        Assert.Contains("DownloadAndInstallAsync", startDownload, StringComparison.Ordinal);

        var install = ExtractMember(source, "private async Task InstallWithChecksAsync()");
        Assert.Contains("RefreshMonitoringStateAsync()", install, StringComparison.Ordinal);
        Assert.Contains("StartDownloadIfAllowedAsync()", install, StringComparison.Ordinal);
        Assert.DoesNotContain("DownloadAndInstallAsync", install, StringComparison.Ordinal);

        Assert.True(LoadStrings().ContainsKey("update_monitoring_unavailable"));
    }

    [Fact]
    public void B3_DiagnosticsActivity_без_подтверждённого_CryState_показывает_н_д()
    {
        var source = ReadAppSource("DiagnosticsActivity.cs");
        Assert.Contains("ChildCryStateAvailability.IsKnown(media)", source, StringComparison.Ordinal);
        Assert.Contains("diagnostics_child_cry_ai_unknown", source, StringComparison.Ordinal);

        var method = ExtractMember(source, "private void RenderChildCryAi(");
        Assert.Contains("diagnostics_child_cry_ai_unknown", method, StringComparison.Ordinal);
        Assert.Contains("diagnostics_child_cry_ai_format", method, StringComparison.Ordinal);
        Assert.Contains("ChildCryActive", method, StringComparison.Ordinal);
        Assert.Contains("ChildCryConfirmed", method, StringComparison.Ordinal);

        var strings = LoadStrings();
        Assert.True(strings.TryGetValue("diagnostics_child_cry_ai_unknown", out var unknown)
            && unknown.Contains("н/д", StringComparison.Ordinal),
            "strings.xml: diagnostics_child_cry_ai_unknown должно содержать «н/д».");

        Assert.True(File.Exists(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Composition/ChildCryStateAvailability.cs")));
    }

    [Fact]
    public void B4_PairingActivity_UnsupportedVersion_даёт_совет_обновить_оба_телефона()
    {
        var strings = LoadStrings();
        Assert.True(
            strings.TryGetValue("pairing_error_unsupported_version", out var value)
            && value.Contains("Обновите приложение на обоих телефонах", StringComparison.Ordinal),
            "strings.xml: нужна строка pairing_error_unsupported_version с советом обновить оба телефона.");

        var source = ReadAppSource("PairingActivity.cs");
        var renderError = ExtractMember(source, "private void RenderError()");
        Assert.Contains("PairingErrorCodes.UnsupportedVersion", renderError, StringComparison.Ordinal);
        Assert.Contains("pairing_error_unsupported_version", renderError, StringComparison.Ordinal);
    }

    [Fact]
    public void B5_Ripple_маска_непрозрачна_FF()
    {
        var document = XDocument.Load(ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Resources/drawable/bg_button_text.xml"));
        var mask = document.Descendants()
            .SingleOrDefault(element =>
                element.Name.LocalName == "item"
                && string.Equals((string?)element.Attribute(AndroidNamespace + "id"), "@android:id/mask", StringComparison.Ordinal));
        Assert.NotNull(mask);
        var solid = mask!.Descendants().SingleOrDefault(element => element.Name.LocalName == "solid");
        Assert.NotNull(solid);
        var color = (string?)solid!.Attribute(AndroidNamespace + "color");
        Assert.NotNull(color);
        if (string.Equals(color, "@android:color/white", StringComparison.Ordinal))
        {
            return;
        }

        Assert.Matches(@"^#FF[0-9A-Fa-f]{6}$", color!);
    }

    [Fact]
    public void B6_MonitoringActivity_заголовок_блокировки_старта_по_роли()
    {
        var source = ReadAppSource("MonitoringActivity.cs");
        var showBlocked = ExtractMember(source, "private void ShowStartBlocked(");

        Assert.Contains("monitoring_title_child", showBlocked, StringComparison.Ordinal);
        Assert.Contains("monitoring_title_parent", showBlocked, StringComparison.Ordinal);
        Assert.Matches(
            @"_role\s+is\s+DeviceRole\s*\.\s*Child\s*\?\s*Resource\s*\.\s*String\s*\.\s*monitoring_title_child\s*:\s*Resource\s*\.\s*String\s*\.\s*monitoring_title_parent",
            showBlocked);
    }

    [Fact]
    public void U15_Системный_Back_в_TutorialActivity_отмечает_обучение()
    {
        var source = ReadAppSource("TutorialActivity.cs");
        Assert.Contains("OnBackPressed", source, StringComparison.Ordinal);
        var back = ExtractMember(source, "public override void OnBackPressed()");
        Assert.Contains("Complete()", back, StringComparison.Ordinal);
    }

    [Fact]
    public void U18_Throttle_не_сжигается_до_отмены_и_найденное_обновление_не_теряется()
    {
        var source = ReadAppSource("MainActivity.cs");
        var runCheck = ExtractMember(source, "private async Task RunAutoUpdateCheckAsync(");
        var checkIndex = runCheck.IndexOf("CheckAutomaticAsync", StringComparison.Ordinal);
        var markIndex = runCheck.IndexOf("MarkAutomaticCheckAttempt", StringComparison.Ordinal);
        var cancelIndex = runCheck.IndexOf("IsCancellationRequested", StringComparison.Ordinal);
        Assert.True(checkIndex >= 0 && markIndex > checkIndex,
            "RunAutoUpdateCheckAsync: throttle должен фиксироваться только после завершения CheckAutomaticAsync.");
        Assert.True(cancelIndex >= 0 && markIndex > cancelIndex,
            "RunAutoUpdateCheckAsync: отмена не должна сжигать throttle.");

        Assert.Contains("_pendingUpdate", source, StringComparison.Ordinal);
        var show = ExtractMember(source, "private void ShowUpdateAvailableDialog(");
        Assert.Contains("_pendingUpdate = update", show, StringComparison.Ordinal);
        var resume = ExtractMember(source, "protected override void OnResume()");
        Assert.Contains("_pendingUpdate", resume, StringComparison.Ordinal);
    }

    [Fact]
    public void U14_Pending_очищается_после_live_доставки_и_при_терминальном_статусе()
    {
        var source = ReadAppSource("Composition/UpdateInstallStatusSource.cs");
        Assert.Contains("ClearPendingOutcome", source, StringComparison.Ordinal);
        var changed = ExtractMember(source, "private void OnPlatformStatusChanged(");
        Assert.Contains("ClearPendingOutcome", changed, StringComparison.Ordinal);
    }

    private static string ReadAppSource(string relativePath) =>
        File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/" + relativePath));

    private static Dictionary<string, string> LoadStrings()
    {
        var path = ArchitectureTestSupport.GetPathFromRoot(
            "src/BabyMonitor.App/Resources/values/strings.xml");
        return XDocument.Load(path)
            .Descendants()
            .Where(element => element.Name.LocalName == "string")
            .Select(element => (Name: (string?)element.Attribute("name"), Value: element.Value))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name))
            .ToDictionary(item => item.Name!, item => item.Value, StringComparer.Ordinal);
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
