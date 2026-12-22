using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты гигиены репозитория зоны B: окончания строк markdown по .gitattributes
/// и отсутствие устаревших ссылок на строки в отчёте независимого аудита.
/// </summary>
public sealed class RepositoryHygieneAuditTests
{
    private const string AuditDocumentPath = "docs/operations/audit-2026-12-22-unproven-and-decisions.md";

    [Fact]
    public void Markdown_файлы_репозитория_не_содержат_CRLF_при_eol_lf()
    {
        var root = ArchitectureTestSupport.FindRepositoryRoot();
        var gitAttributes = File.ReadAllText(
            Path.Combine(root, ".gitattributes"),
            Encoding.UTF8);
        Assert.True(
            Regex.IsMatch(
                gitAttributes,
                @"^[ \t]*\*\.md[ \t]+[^\r\n]*\beol=lf\b",
                RegexOptions.Multiline | RegexOptions.CultureInvariant),
            ".gitattributes должен задавать для *.md окончания строк eol=lf.");

        var trackedMarkdown = ListTrackedMarkdownFiles(root);
        Assert.NotEmpty(trackedMarkdown);

        var violations = new List<string>();
        foreach (var relativePath in trackedMarkdown)
        {
            var fullPath = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                violations.Add($"{relativePath}: файл отсутствует в рабочем дереве");
                continue;
            }

            var bytes = File.ReadAllBytes(fullPath);
            if (Array.IndexOf(bytes, (byte)'\r') >= 0)
            {
                violations.Add($"{relativePath}: содержит CR/CRLF (нужен LF)");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Все отслеживаемые markdown-файлы должны иметь окончания строк LF согласно .gitattributes; " +
            "нормализуйте их (включая TASK.md): " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Аудит_не_ссылается_на_устаревшие_строки_UpdateInstallResultReceiver()
    {
        var document = File.ReadAllText(
            ArchitectureTestSupport.GetPathFromRoot(AuditDocumentPath),
            Encoding.UTF8);
        var hasStaleReference = Regex.IsMatch(
            document,
            @"UpdateInstallResultReceiver[\s\S]{0,200}?:102-107",
            RegexOptions.CultureInvariant);
        Assert.False(
            hasStaleReference,
            $"{AuditDocumentPath}: ссылка на UpdateInstallResultReceiver :102-107 устарела — " +
            "строки 102-107 относятся к уведомлению/логу, а не к запуску confirmation Intent; " +
            "обновите ссылку на актуальный метод/диапазон (LaunchUserConfirmation/StartActivity).");
    }

    private static IReadOnlyList<string> ListTrackedMarkdownFiles(string root)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        startInfo.ArgumentList.Add("ls-files");
        startInfo.ArgumentList.Add("-z");
        startInfo.ArgumentList.Add("--");
        startInfo.ArgumentList.Add("*.md");

        using var process = new Process { StartInfo = startInfo };
        Assert.True(
            process.Start(),
            "Не удалось запустить git ls-files для перечисления отслеживаемых markdown-файлов.");
        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(
            process.ExitCode == 0,
            $"git ls-files завершился с кодом {process.ExitCode}: {error.Trim()}");
        return output
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .ToList();
    }
}
