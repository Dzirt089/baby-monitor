using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Phase 2.2 «Код-гигиена без изменения поведения»: ошибки инициализации и команд Monitoring
/// логируются безопасно; MainActivity не оборачивает уже асинхронную проверку обновлений
/// в Task.Run; InitializeAsync в Pairing/Diagnostics — async Task с владельцем, а не async void;
/// мёртвые строки уведомлений отсутствуют; настройка QuietThresholdDb возвращена для гистерезиса.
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
    public void Pairing_и_Diagnostics_логируют_ошибки_во_всех_catch()
    {
        var violations = new List<string>();

        foreach (var fileName in new[] { "PairingActivity.cs", "DiagnosticsActivity.cs" })
        {
            var source = ReadAppSource(fileName);
            violations.AddRange(CatchLogGuard.FindUnloggedCatches(source, fileName));
        }

        Assert.True(
            violations.Count == 0,
            "Все catch в PairingActivity/DiagnosticsActivity должны безопасно логировать ошибку через Log.*: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void CatchLogGuard_игнорирует_catch_в_комментариях_и_строковых_литералах()
    {
        const string source = """
            // catch (Exception) { }
            /* catch (Exception) { } */
            var text = "catch (Exception) { }";
            var verbatim = @"catch (Exception) { }";
            var interpolated = $"{value} catch (Exception)";
            """;

        var violations = CatchLogGuard.FindUnloggedCatches(source, "fiction.cs");

        Assert.Empty(violations);
    }

    [Fact]
    public void CatchLogGuard_не_считает_Log_в_комментарии_или_строке_логированием_catch()
    {
        const string source = """
            try
            {
                Work();
            }
            catch (Exception exception)
            {
                // Log.Warn("tag", "error");
                var message = "Log.Warn(tag, error)";
            }
            """;

        var violations = CatchLogGuard.FindUnloggedCatches(source, "fake-log.cs");

        var violation = Assert.Single(violations);
        Assert.StartsWith("fake-log.cs:5:", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void CatchLogGuard_требует_фильтр_OOM_и_реальный_лог_типа_в_catch_Exception()
    {
        const string safeSource = """
            try
            {
                Work();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Log.Warn("tag", "failed: " + exception.GetType().Name);
            }
            """;
        const string androidLogSource = """
            try
            {
                Work();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                Android.Util.Log.Warn("tag", $"failed: {exception.GetType().Name}");
            }
            """;
        const string unsafeSource = """
            try
            {
                Work();
            }
            catch (Exception exception)
            {
                // Log.Warn("tag", "failed: " + exception.GetType().Name);
                var message = "Log.Warn(tag, failed)";
            }
            """;

        Assert.Empty(CatchLogGuard.FindUnsafeExceptionCatches(safeSource, "safe.cs"));
        Assert.Empty(CatchLogGuard.FindUnsafeExceptionCatches(androidLogSource, "android-safe.cs"));
        var violations = CatchLogGuard.FindUnsafeExceptionCatches(unsafeSource, "unsafe.cs");
        Assert.Equal(2, violations.Count);
    }

    [Fact]
    public void UpdateViewModel_логирует_тип_и_не_ловит_OOM_в_catch_Exception()
    {
        var source = ReadSource("src/BabyMonitor.App/Presentation/UpdateViewModel.cs");
        var violations = CatchLogGuard.FindUnsafeExceptionCatches(source, "UpdateViewModel.cs");

        Assert.True(
            violations.Count == 0,
            "UpdateViewModel: catch (Exception) должен логировать тип исключения и не перехватывать " +
            "OutOfMemoryException (when (exception is not OutOfMemoryException)): " +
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
    public void QuietThresholdDb_присутствует_в_настройках_и_доке_детектора()
    {
        var options = ReadSource("src/BabyMonitor.Application/Media/AudioLevelOptions.cs");
        var detector = ReadSource("src/BabyMonitor.Application/Media/AudioLevelDetector.cs");

        Assert.Contains("QuietThresholdDb", options, StringComparison.Ordinal);
        Assert.Contains("QuietThresholdDb", detector, StringComparison.Ordinal);
    }
    /// <summary>
    /// Guard F13 (Task 14): файл в src/BabyMonitor.Application/Media/ не должен разрастаться —
    /// не больше 1200 строк. Пустые строки и комментарии считаются: лимит консервативный.
    /// </summary>
    [Fact]
    public void Файлы_Media_Application_не_превышают_1200_строк()
    {
        const int maxLines = 1200;
        var mediaDirectory = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.Application/Media");
        var violations = new List<string>();

        foreach (var filePath in ArchitectureTestSupport.FindCSharpFiles(mediaDirectory))
        {
            var lineCount = File.ReadAllLines(filePath, Encoding.UTF8).Length;
            if (lineCount > maxLines)
            {
                violations.Add(
                    $"{Path.GetRelativePath(ArchitectureTestSupport.FindRepositoryRoot(), filePath)}: {lineCount} строк > {maxLines}");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Файл в Application/Media не должен превышать 1200 строк — выносите класс или partial-часть: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    /// <summary>
    /// Guard F13 (Task 14): MonitoringMediaCoordinator разбит на partial-файлы; каждый
    /// MonitoringMediaCoordinator*.cs — часть partial-класса, головной файл объявляет
    /// «sealed partial class», а поля состояния объявлены только в головном файле (без дублей).
    /// </summary>
    [Fact]
    public void Partial_части_координатора_без_дублей_полей_состояния()
    {
        var mediaDirectory = ArchitectureTestSupport.GetPathFromRoot("src/BabyMonitor.Application/Media");
        var coordinatorFiles = ArchitectureTestSupport.FindCSharpFiles(mediaDirectory)
            .Where(path => Path.GetFileName(path).StartsWith("MonitoringMediaCoordinator", StringComparison.Ordinal)
                && Path.GetFileName(path).EndsWith(".cs", StringComparison.Ordinal))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();
        var violations = new List<string>();

        Assert.True(
            coordinatorFiles.Count > 1,
            "Координатор должен быть разбит на partial-файлы (Task 14/F13).");

        var mainFile = Path.Combine(mediaDirectory, "MonitoringMediaCoordinator.cs");
        var fieldOwners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var filePath in coordinatorFiles)
        {
            var fileName = Path.GetFileName(filePath);
            var source = ReadSource(RelativePath(filePath));
            var isMain = ArchitectureTestSupport.PathComparer.Equals(filePath, mainFile);

            if (isMain)
            {
                Assert.Contains("sealed partial class MonitoringMediaCoordinator", source, StringComparison.Ordinal);
            }
            else
            {
                if (!Regex.IsMatch(source, @"\bpartial\s+class\s+MonitoringMediaCoordinator\b"))
                {
                    violations.Add($"{fileName}: не объявляет partial class MonitoringMediaCoordinator");
                }
            }

            foreach (Match match in Regex.Matches(
                         source,
                         @"^\s*(?:private|protected|internal)\s+(?!static\b|const\b|readonly\b)(?:[\w<>?\[\],.]+\s+)+(_\w+)\s*(?:=|;)",
                         RegexOptions.Multiline))
            {
                var fieldName = match.Groups[1].Value;
                if (fieldOwners.TryGetValue(fieldName, out var owner) && !string.Equals(owner, fileName, StringComparison.Ordinal))
                {
                    violations.Add($"{fileName}: поле состояния '{fieldName}' дублирует объявление из {owner}");
                }
                else
                {
                    fieldOwners[fieldName] = fileName;
                }

                if (!isMain)
                {
                    violations.Add($"{fileName}: изменяемое поле состояния '{fieldName}' должно быть только в головном файле MonitoringMediaCoordinator.cs");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Partial-части MonitoringMediaCoordinator без дублей полей состояния: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    private static string RelativePath(string absolutePath) =>
        Path.GetRelativePath(ArchitectureTestSupport.FindRepositoryRoot(), absolutePath);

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

internal static class CatchLogGuard
{
    private static readonly Regex LogCall = new(
        @"\bLog\s*\.\s*(?:Warn|Error|Info|Debug|Verbose|Assert)\s*\(",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex BroadExceptionCatch = new(
        @"^\s*\(\s*(?:global::)?(?:System\.)?Exception\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex OutOfMemoryFilter = new(
        @"\bwhen\s*\([^{;]*\bis\s+not\s+(?:global::)?(?:System\.)?OutOfMemoryException\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LogCallWithExceptionType = new(
        @"\bLog\s*\.\s*(?:Warn|Error|Info|Debug|Verbose|Assert)\s*\([^;]*\bGetType\s*\(\s*\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<string> FindUnloggedCatches(string source, string fileLabel)
    {
        var masked = CSharpSourceScanner.Scan(source).MaskedSource;
        var violations = new List<string>();

        foreach (var clause in FindCatchClauses(masked))
        {
            if (!LogCall.IsMatch(clause.Block))
            {
                var line = CSharpSourceScanner.GetLineNumber(source, clause.KeywordIndex);
                violations.Add($"{fileLabel}:{line}: catch без безопасного Log.*");
            }
        }

        return violations;
    }

    public static IReadOnlyList<string> FindUnsafeExceptionCatches(string source, string fileLabel)
    {
        var masked = CSharpSourceScanner.Scan(source).MaskedSource;
        var violations = new List<string>();

        foreach (var clause in FindCatchClauses(masked))
        {
            if (!BroadExceptionCatch.IsMatch(clause.Header))
            {
                continue;
            }

            var line = CSharpSourceScanner.GetLineNumber(source, clause.KeywordIndex);
            if (!OutOfMemoryFilter.IsMatch(clause.Header))
            {
                violations.Add($"{fileLabel}:{line}: catch Exception без фильтра OutOfMemoryException");
            }

            if (!LogCallWithExceptionType.IsMatch(clause.Block))
            {
                violations.Add($"{fileLabel}:{line}: catch Exception без Log.* с типом исключения");
            }
        }

        return violations;
    }

    private static List<CatchClause> FindCatchClauses(string masked)
    {
        var clauses = new List<CatchClause>();
        var index = 0;

        while (index < masked.Length)
        {
            if (!IsKeywordAt(masked, index, "catch"))
            {
                index++;
                continue;
            }

            var keywordIndex = index;
            var cursor = index + "catch".Length;
            while (cursor < masked.Length && char.IsWhiteSpace(masked[cursor]))
            {
                cursor++;
            }

            if (cursor < masked.Length && masked[cursor] == '(')
            {
                var closeParen = CSharpSourceScanner.FindMatching(masked, cursor, '(', ')');
                if (closeParen < 0)
                {
                    index++;
                    continue;
                }

                cursor = closeParen + 1;
            }

            while (cursor < masked.Length && char.IsWhiteSpace(masked[cursor]))
            {
                cursor++;
            }

            if (IsKeywordAt(masked, cursor, "when"))
            {
                cursor += "when".Length;
                var parenDepth = 0;
                while (cursor < masked.Length)
                {
                    var current = masked[cursor];
                    if (current == '(')
                    {
                        parenDepth++;
                    }
                    else if (current == ')')
                    {
                        if (parenDepth > 0)
                        {
                            parenDepth--;
                        }
                    }
                    else if (current == '{' && parenDepth == 0)
                    {
                        break;
                    }
                    else if (current == ';' && parenDepth == 0)
                    {
                        cursor = masked.Length;
                        break;
                    }

                    cursor++;
                }
            }

            var headerEnd = cursor;
            if (cursor >= masked.Length || masked[cursor] != '{')
            {
                index++;
                continue;
            }

            var closeBrace = CSharpSourceScanner.FindMatching(masked, cursor, '{', '}');
            if (closeBrace < 0)
            {
                index++;
                continue;
            }

            var headerStart = keywordIndex + "catch".Length;
            clauses.Add(new CatchClause(
                keywordIndex,
                masked.Substring(headerStart, headerEnd - headerStart),
                masked.Substring(cursor, closeBrace - cursor + 1)));
            index = closeBrace + 1;
        }

        return clauses;
    }

    private static bool IsKeywordAt(string source, int index, string keyword)
    {
        if (index < 0 || index + keyword.Length > source.Length)
        {
            return false;
        }

        if (!source.AsSpan(index, keyword.Length).SequenceEqual(keyword.AsSpan()))
        {
            return false;
        }

        if (index > 0 && IsIdentifierChar(source[index - 1]))
        {
            return false;
        }

        var after = index + keyword.Length;
        return after >= source.Length || !IsIdentifierChar(source[after]);
    }

    private static bool IsIdentifierChar(char value) => char.IsLetterOrDigit(value) || value == '_';

    private sealed record CatchClause(int KeywordIndex, string Header, string Block);
}
