using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Phase 2.2 «Код-гигиена без изменения поведения»: ошибки инициализации и команд Monitoring
/// логируются безопасно; MainActivity не оборачивает уже асинхронную проверку обновлений
/// в Task.Run; InitializeAsync в Pairing/Diagnostics — async Task с владельцем, а не async void;
/// мёртвые строки уведомлений и удалённая настройка QuietThresholdDb отсутствуют.
/// </summary>
public sealed class MobileCodeQualityTests
{
    private const string MonitorCatchPattern =
        @"catch \(Exception exception\) when \(exception is not (?:System\.)?OperationCanceledException\)";

    private const int LogWindowSize = 400;

    private static readonly string[] DeadNotificationStrings =
    [
        "notification_channel_name",
        "notification_channel_description",
        "notification_title_child",
        "notification_title_parent",
        "notification_text_running",
        "notification_text_stopped",
        "notification_action_stop",
    ];

    [Fact]
    public void MonitoringActivity_логирует_ошибки_инициализации_и_команд()
    {
        var source = ReadAppSource("MonitoringActivity.cs");
        var matches = Regex.Matches(source, MonitorCatchPattern);
        Assert.NotEmpty(matches);

        var violations = new List<string>();
        foreach (Match match in matches)
        {
            var windowLength = Math.Min(LogWindowSize, source.Length - match.Index);
            var window = source.Substring(match.Index, windowLength);
            if (!window.Contains("Log.Warn", StringComparison.Ordinal))
            {
                var line = GetLineNumber(source, match.Index);
                violations.Add($"MonitoringActivity.cs:{line}: catch без Log.Warn поблизости");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Ошибки инициализации и команд в MonitoringActivity должны логироваться через Log.Warn: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void MainActivity_не_оборачивает_асинхронную_проверку_в_Task_Run()
    {
        var source = ReadAppSource("MainActivity.cs");

        Assert.False(
            source.Contains("Task.Run(() => updates.CheckAutomaticAsync", StringComparison.Ordinal),
            "MainActivity.cs: CheckAutomaticAsync уже асинхронный и не должен оборачиваться в Task.Run.");
        Assert.DoesNotContain("Task.Run", source, StringComparison.Ordinal);
        Assert.Contains(
            "await updates.CheckAutomaticAsync(cancellationToken)",
            source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void Pairing_и_Diagnostics_InitializeAsync_не_async_void()
    {
        var violations = new List<string>();

        foreach (var fileName in new[] { "PairingActivity.cs", "DiagnosticsActivity.cs" })
        {
            var source = ReadAppSource(fileName);

            if (source.Contains("private async void InitializeAsync()", StringComparison.Ordinal))
            {
                violations.Add($"{fileName}: найден private async void InitializeAsync()");
            }

            if (!source.Contains("private async Task InitializeAsync()", StringComparison.Ordinal))
            {
                violations.Add($"{fileName}: нет private async Task InitializeAsync()");
            }

            if (!source.Contains("_initialization = InitializeAsync();", StringComparison.Ordinal))
            {
                violations.Add($"{fileName}: нет захвата задачи _initialization = InitializeAsync();");
            }

            if (!Regex.IsMatch(
                    source,
                    @"\bTask\?\s+_initialization\b|\bTask\s+_initialization\b"))
            {
                violations.Add($"{fileName}: нет поля-задачи _initialization");
            }
        }

        Assert.True(
            violations.Count == 0,
            "InitializeAsync в PairingActivity/DiagnosticsActivity должен быть async Task с владельцем: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Мёртвые_ресурсы_уведомлений_удалены()
    {
        var stringsPath = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.App/Resources/values/strings.xml");
        var document = XDocument.Load(stringsPath);

        var presentNames = document.Descendants()
            .Where(element => element.Name.LocalName == "string")
            .Select(element => (string?)element.Attribute("name"))
            .Where(name => name is not null)
            .ToHashSet(StringComparer.Ordinal);

        var violations = DeadNotificationStrings
            .Where(name => presentNames.Contains(name))
            .Select(name => $"strings.xml содержит мёртвую строку <string name=\"{name}\">")
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Неиспользуемые уведомления должны быть удалены из strings.xml: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void QuietThresholdDb_удалён_из_настроек_и_доков()
    {
        var violations = new List<string>();

        foreach (var path in new[]
        {
            "src/BabyMonitor.Application/Media/AudioLevelOptions.cs",
            "src/BabyMonitor.Application/Media/AudioLevelDetector.cs",
        })
        {
            var source = ReadSource(path);
            if (source.Contains("QuietThresholdDb", StringComparison.Ordinal))
            {
                violations.Add($"{path}: осталось упоминание QuietThresholdDb");
            }
        }

        Assert.True(
            violations.Count == 0,
            "QuietThresholdDb должен быть удалён из настроек и XML-доков: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    private static string ReadAppSource(string fileName) =>
        ReadSource("src/BabyMonitor.App/" + fileName);

    private static string ReadSource(string relativePath) =>
        File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(relativePath), Encoding.UTF8);

    private static int GetLineNumber(string source, int index)
    {
        var line = 1;
        for (var i = 0; i < index && i < source.Length; i++)
        {
            if (source[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }
}
