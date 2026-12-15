using System.Text;
using System.Text.RegularExpressions;
using BabyMonitor.Application.Abstractions.Monitoring;
using BabyMonitor.Application.Media;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Architecture guard-тесты Phase 2.3: в library-проектах (Domain, Application, Infrastructure,
/// Platform.Android) запрещён `async void` (UI event handlers живут только в App); таблица
/// состояний UI покрывает каждый член enum MediaSessionState (MediaStateLabels) и
/// MonitoringForegroundState (MapForegroundState в MonitoringActivity).
/// </summary>
public sealed class MobileArchitectureGuardsTests
{
    private static readonly Regex AsyncVoidPattern = new(@"\basync\s+void\b", RegexOptions.Compiled);

    private static readonly string[] LibraryProjects =
    [
        "BabyMonitor.Domain",
        "BabyMonitor.Application",
        "BabyMonitor.Infrastructure",
        "BabyMonitor.Platform.Android",
    ];

    [Theory]
    [InlineData("BabyMonitor.Domain")]
    [InlineData("BabyMonitor.Application")]
    [InlineData("BabyMonitor.Infrastructure")]
    [InlineData("BabyMonitor.Platform.Android")]
    public void В_library_проекте_нет_async_void(string projectName)
    {
        var projectDirectory = ArchitectureTestSupport.GetProjectDirectory(projectName);
        var violations = new List<string>();

        foreach (var filePath in ArchitectureTestSupport.FindCSharpFiles(projectDirectory))
        {
            // Строки с комментариями исключаем: упоминания в документации не являются кодом.
            var source = string.Join(
                '\n',
                File.ReadAllLines(filePath, Encoding.UTF8).Where(line =>
                {
                    var trimmed = line.TrimStart();
                    return !trimmed.StartsWith("//", StringComparison.Ordinal)
                        && !trimmed.StartsWith("*", StringComparison.Ordinal)
                        && !trimmed.StartsWith("/*", StringComparison.Ordinal);
                }));

            foreach (Match match in AsyncVoidPattern.Matches(source))
            {
                var line = CountLines(source, match.Index);
                violations.Add($"{Path.GetFileName(filePath)}: найден async void (строка {line})");
            }
        }

        Assert.True(
            violations.Count == 0,
            $"{projectName} не должен содержать async void (UI event handlers допустимы только в App): " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void MediaStateLabels_покрывает_каждый_член_enum_MediaSessionState()
    {
        var source = ReadSource("src/BabyMonitor.App/Presentation/MediaStateLabels.cs");
        var violations = new List<string>();

        foreach (var state in Enum.GetValues<MediaSessionState>())
        {
            var pattern = $@"\bMediaSessionState\.{Regex.Escape(state.ToString())}\s*=>";
            if (!Regex.IsMatch(source, pattern))
            {
                violations.Add($"нет явной ветки case MediaSessionState.{state}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "MediaStateLabels.ToResourceId должен явно покрывать все состояния MediaSessionState: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void MapForegroundState_покрывает_каждый_член_enum_MonitoringForegroundState()
    {
        var source = ReadSource("src/BabyMonitor.App/MonitoringActivity.cs");
        var violations = new List<string>();

        foreach (var state in Enum.GetValues<MonitoringForegroundState>())
        {
            var pattern = $@"\bMonitoringForegroundState\.{Regex.Escape(state.ToString())}\s*=>";
            if (!Regex.IsMatch(source, pattern))
            {
                violations.Add($"нет явной ветки case MonitoringForegroundState.{state}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "MonitoringActivity.MapForegroundState должен явно покрывать все состояния MonitoringForegroundState: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Guard_сканирует_все_четыре_library_проекта()
    {
        // Защита от опечатки в списке проектов: каждый каталог существует и содержит .cs.
        foreach (var projectName in LibraryProjects)
        {
            var directory = ArchitectureTestSupport.GetProjectDirectory(projectName);
            Assert.True(
                ArchitectureTestSupport.FindCSharpFiles(directory).Count > 0,
                $"Нет .cs-файлов в библиотечном проекте {projectName}: {directory}");
        }
    }

    private static string ReadSource(string relativePath) =>
        File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(relativePath), Encoding.UTF8);

    private static int CountLines(string source, int index)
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
