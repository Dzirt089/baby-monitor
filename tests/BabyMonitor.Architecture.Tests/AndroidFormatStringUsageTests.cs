using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard от падения <c>android.content.res.Resources.getString(int, Object...)</c> и
/// <c>getText(...)</c> с форматированием: Android-перегрузки форматируют строку Java-форматом
/// (<c>%s</c>, <c>%d</c>, <c>%%</c>), а строковые ресурсы приложения записаны в .NET-формате
/// <c>{0}</c> и содержат одиночный «%» (например, «Загрузка обновления: {0}%»). Поэтому в коде
/// приложения и Platform.Android запрещены вызовы <c>GetString</c>/<c>GetText</c> с аргументами:
/// форматирование выполняется только через
/// <c>string.Format(CultureInfo..., GetString(id), args)</c>.
/// </summary>
public sealed class AndroidFormatStringUsageTests
{
    [Fact]
    public void GetString_с_аргументами_не_используется_для_строк_ресурсов()
    {
        var root = ArchitectureTestSupport.FindRepositoryRoot();
        var violations = new List<string>();

        foreach (var area in new[] { "src/BabyMonitor.App", "src/BabyMonitor.Platform.Android" })
        {
            var directory = ArchitectureTestSupport.GetPathFromRoot(area);
            foreach (var filePath in ArchitectureTestSupport.FindCSharpFiles(directory))
            {
                var source = File.ReadAllText(filePath);
                var relativePath = Path.GetRelativePath(root, filePath).Replace('\\', '/');
                violations.AddRange(AndroidFormatStringScanner.FindViolations(source, relativePath));
            }
        }

        Assert.True(
            violations.Count == 0,
            "GetString/GetText(resourceId, args) форматирует Java-форматом и падает на .NET-строках " +
            "с {0}/% — используйте string.Format(..., GetString(id), args): " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Сканер_находит_GetString_и_GetText_с_аргументами_при_косвенном_id_квалификаторе_и_многострочности()
    {
        const string source = """
            var direct = GetString(Resource.String.direct, arg);
            var indirect = GetString(resourceId, arg);
            var qualified = _context.GetString(Resource.String.qualified, arg);
            var resources = Resources.GetText(resourceId, arg);
            var multiline = GetString(
                Resource.String.multiline,
                arg);
            var multilineText = GetText(
                id,
                arg);
            """;

        var violations = AndroidFormatStringScanner.FindViolations(source, "positive.cs");

        Assert.Equal(6, violations.Count);
        Assert.All(violations, item => Assert.StartsWith("positive.cs:", item, StringComparison.Ordinal));
    }

    [Fact]
    public void Сканер_находит_GetString_в_выражении_интерполированной_строки()
    {
        const string source = """var message = $"{_context.GetString(Resource.String.foo, arg)}";""";

        var violations = AndroidFormatStringScanner.FindViolations(source, "interpolated.cs");

        var violation = Assert.Single(violations);
        Assert.StartsWith("interpolated.cs:1:", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void Сканер_ловит_GetString_и_GetText_у_любого_получателя_кроме_явного_allowlist()
    {
        const string source = """
            var ctxCall = ctx.GetString(Resource.String.ctx, arg);
            var resCall = res.GetString(Resource.String.res, arg);
            var helperCall = helper.GetText(Resource.String.helper, arg);
            var chainedCall = service.Client.GetString(Resource.String.chained, arg);
            var interpolatedCtxCall = $"{ctx.GetString(Resource.String.interpolated, arg)}";
            var allowedPreference = _preferences.GetString(DevicesKey, null);
            var allowedEncoding = Encoding.UTF8.GetString(bytes, 0, bytes.Length);
            """;

        var violations = AndroidFormatStringScanner.FindViolations(source, "receivers.cs");

        Assert.Equal(5, violations.Count);
        Assert.All(violations, item => Assert.StartsWith("receivers.cs:", item, StringComparison.Ordinal));
    }

    [Fact]
    public void Сканер_игнорирует_комментарии_строковые_литералы_и_одноаргументные_вызовы()
    {
        const string source = """
            // GetString(Resource.String.comment, arg);
            /* GetText(id, arg); */
            var message = "GetString(Resource.String.inString, arg)";
            var formatted = string.Format(CultureInfo.InvariantCulture, GetString(Resource.String.ok), arg);
            var preference = _preferences.GetString(DevicesKey, null);
            var decoded = Encoding.UTF8.GetString(bytes);
            var single = GetText(Resource.String.single);
            """;

        var violations = AndroidFormatStringScanner.FindViolations(source, "negative.cs");

        Assert.Empty(violations);
    }
}

internal static class AndroidFormatStringScanner
{
    private static readonly Regex ResourceCall = new(
        @"\b(?:GetString|GetText)\s*\(",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<string> FindViolations(string source, string fileLabel)
    {
        var scan = CSharpSourceScanner.Scan(source);
        var masked = scan.MaskedSource;
        var violations = new List<string>();

        foreach (Match match in ResourceCall.Matches(masked))
        {
            if (IsAllowlistedNonAndroidReceiver(masked, match.Index))
            {
                continue;
            }

            var openParen = masked.IndexOf('(', match.Index);
            if (openParen < 0)
            {
                continue;
            }

            var closeParen = CSharpSourceScanner.FindMatching(masked, openParen, '(', ')');
            if (closeParen < 0 || !HasTopLevelComma(masked, openParen + 1, closeParen))
            {
                continue;
            }

            var line = CSharpSourceScanner.GetLineNumber(masked, match.Index);
            violations.Add($"{fileLabel}:{line}: {match.Value.TrimEnd()}");
        }

        return violations;
    }

    private static bool HasTopLevelComma(string maskedSource, int start, int end)
    {
        var parenDepth = 0;
        var bracketDepth = 0;
        var braceDepth = 0;

        for (var index = start; index < end; index++)
        {
            var current = maskedSource[index];
            switch (current)
            {
                case '(':
                    parenDepth++;
                    break;
                case ')':
                    if (parenDepth > 0)
                    {
                        parenDepth--;
                    }

                    break;
                case '[':
                    bracketDepth++;
                    break;
                case ']':
                    if (bracketDepth > 0)
                    {
                        bracketDepth--;
                    }

                    break;
                case '{':
                    braceDepth++;
                    break;
                case '}':
                    if (braceDepth > 0)
                    {
                        braceDepth--;
                    }

                    break;
                case ',' when parenDepth == 0 && bracketDepth == 0 && braceDepth == 0:
                    return true;
            }
        }

        return false;
    }

    private static bool IsAllowlistedNonAndroidReceiver(string maskedSource, int methodIndex)
    {
        var index = methodIndex - 1;
        while (index >= 0 && char.IsWhiteSpace(maskedSource[index]))
        {
            index--;
        }

        if (index < 0 || maskedSource[index] != '.')
        {
            return false;
        }

        index--;
        while (index >= 0 && char.IsWhiteSpace(maskedSource[index]))
        {
            index--;
        }

        if (index >= 0 && maskedSource[index] == '?')
        {
            index--;
            while (index >= 0 && char.IsWhiteSpace(maskedSource[index]))
            {
                index--;
            }
        }

        if (index < 0 || maskedSource[index] == ')')
        {
            return false;
        }

        var end = index + 1;
        while (index >= 0 && IsReceiverChar(maskedSource[index]))
        {
            index--;
        }

        var receiver = maskedSource.Substring(index + 1, end - (index + 1));
        return IsAllowlistedNonAndroidReceiverName(receiver);
    }

    private static bool IsAllowlistedNonAndroidReceiverName(string receiver)
    {
        if (string.Equals(receiver, "_preferences", StringComparison.Ordinal))
        {
            return true;
        }

        return receiver.StartsWith("Encoding.", StringComparison.Ordinal)
            || receiver.StartsWith("System.Text.Encoding.", StringComparison.Ordinal);
    }

    private static bool IsReceiverChar(char value) =>
        char.IsLetterOrDigit(value) || value is '_' or '.' or ':' or '@';
}
