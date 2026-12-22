namespace BabyMonitor.Architecture.Tests;

internal sealed record CSharpStringLiteral(int Start, int End, string Content, int Line);

internal sealed record CSharpCallTarget(string Name, int StartIndex);

internal sealed record CSharpSourceScanResult(string MaskedSource, IReadOnlyList<CSharpStringLiteral> Literals);

internal static class CSharpSourceScanner
{
    public static CSharpSourceScanResult Scan(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var masked = new char[source.Length];
        var literals = new List<CSharpStringLiteral>();
        ScanRange(source, masked, literals, 0, source.Length);
        return new CSharpSourceScanResult(new string(masked), literals);
    }

    private static void ScanRange(
        string source,
        char[] masked,
        List<CSharpStringLiteral> literals,
        int start,
        int end)
    {
        var index = start;
        while (index < end)
        {
            var current = source[index];
            if (current == '/' && index + 1 < end && source[index + 1] == '/')
            {
                MaskLineComment(source, masked, ref index, end);
                continue;
            }

            if (current == '/' && index + 1 < end && source[index + 1] == '*')
            {
                MaskBlockComment(source, masked, ref index, end);
                continue;
            }

            if (current == '\'')
            {
                MaskCharLiteral(source, masked, ref index, end);
                continue;
            }

            if (TryReadStringLiteral(source, index, out var literal, out var info))
            {
                literals.Add(literal);
                if (info.IsInterpolated)
                {
                    MaskInterpolatedLiteral(source, masked, literals, literal, info);
                }
                else
                {
                    MaskRange(source, masked, literal.Start, literal.End);
                }

                index = literal.End;
                continue;
            }

            masked[index] = current;
            index++;
        }
    }

    private static void MaskRange(string source, char[] masked, int start, int end)
    {
        var limit = Math.Min(end, source.Length);
        for (var i = Math.Max(0, start); i < limit; i++)
        {
            masked[i] = PreserveNewline(source[i]);
        }
    }

    private static void MaskInterpolatedLiteral(
        string source,
        char[] masked,
        List<CSharpStringLiteral> literals,
        CSharpStringLiteral literal,
        StringLiteralInfo info)
    {
        MaskRange(source, masked, literal.Start, literal.End);
        var contentEnd = Math.Min(info.ContentEnd, source.Length);
        var index = Math.Max(0, info.ContentStart);
        var delimiterLength = info.IsRaw ? Math.Max(1, info.DollarCount) : 1;

        while (index < contentEnd)
        {
            var current = source[index];
            if (!info.IsRaw && current == '\\' && !info.IsVerbatim)
            {
                index += 2;
                continue;
            }

            if (current == '{')
            {
                if (info.IsRaw)
                {
                    var run = CountRepeatedChar(source, index, contentEnd, '{');
                    if (run < delimiterLength)
                    {
                        index += run;
                        continue;
                    }

                    var openEnd = index + delimiterLength;
                    var rawCloseStart = FindInterpolatedExpressionEnd(source, openEnd, delimiterLength);
                    if (rawCloseStart < 0 || rawCloseStart >= contentEnd)
                    {
                        break;
                    }

                    MarkDelimiter(masked, index, openEnd, '{');
                    ScanRange(source, masked, literals, openEnd, rawCloseStart);
                    MarkDelimiter(masked, rawCloseStart, rawCloseStart + delimiterLength, '}');
                    index = rawCloseStart + delimiterLength;
                    continue;
                }

                if (index + 1 < contentEnd && source[index + 1] == '{')
                {
                    index += 2;
                    continue;
                }

                var closeStart = FindInterpolatedExpressionEnd(source, index + 1, 1);
                if (closeStart < 0 || closeStart >= contentEnd)
                {
                    break;
                }

                masked[index] = '{';
                ScanRange(source, masked, literals, index + 1, closeStart);
                masked[closeStart] = '}';
                index = closeStart + 1;
                continue;
            }

            if (!info.IsRaw && current == '}' && index + 1 < contentEnd && source[index + 1] == '}')
            {
                index += 2;
                continue;
            }

            index++;
        }
    }

    private static void MarkDelimiter(char[] masked, int start, int end, char value)
    {
        var limit = Math.Min(end, masked.Length);
        for (var i = Math.Max(0, start); i < limit; i++)
        {
            masked[i] = value;
        }
    }

    private static int CountRepeatedChar(string source, int start, int end, char value)
    {
        var index = start;
        var limit = Math.Min(end, source.Length);
        while (index < limit && source[index] == value)
        {
            index++;
        }

        return index - start;
    }

    public static IReadOnlyList<string> FindCyrillicUserFacingLiterals(string source, string fileLabel)
    {
        var scan = Scan(source);
        var violations = new List<string>();

        foreach (var literal in scan.Literals)
        {
            if (!ContainsCyrillic(literal.Content) || IsAllowedTechnicalLiteral(scan.MaskedSource, literal.Start))
            {
                continue;
            }

            var display = literal.Content
                .Replace("\r", " ", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal);
            violations.Add($"{fileLabel}:{literal.Line}: \"{display}\"");
        }

        return violations;
    }

    public static int FindMatching(string maskedSource, int openIndex, char open, char close)
    {
        if (openIndex < 0 || openIndex >= maskedSource.Length || maskedSource[openIndex] != open)
        {
            return -1;
        }

        var depth = 0;
        for (var i = openIndex; i < maskedSource.Length; i++)
        {
            if (maskedSource[i] == open)
            {
                depth++;
            }
            else if (maskedSource[i] == close)
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    public static int FindMatchingBackward(string maskedSource, int closeIndex, char close, char open)
    {
        if (closeIndex < 0 || closeIndex >= maskedSource.Length || maskedSource[closeIndex] != close)
        {
            return -1;
        }

        var depth = 0;
        for (var i = closeIndex; i >= 0; i--)
        {
            if (maskedSource[i] == close)
            {
                depth++;
            }
            else if (maskedSource[i] == open)
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    public static int GetLineNumber(string source, int position)
    {
        var line = 1;
        var limit = Math.Min(position, source.Length);
        for (var i = 0; i < limit; i++)
        {
            if (source[i] == '\n')
            {
                line++;
            }
        }

        return line;
    }

    private static bool IsAllowedTechnicalLiteral(string maskedSource, int position)
    {
        var target = FindEnclosingCallTarget(maskedSource, position);
        if (target is null)
        {
            return false;
        }

        return IsLogCall(target.Name) || IsExceptionConstruction(maskedSource, target);
    }

    private static CSharpCallTarget? FindEnclosingCallTarget(string maskedSource, int position)
    {
        var parenDepth = 0;
        var bracketDepth = 0;

        for (var i = position - 1; i >= 0; i--)
        {
            var current = maskedSource[i];
            if (current == ';' && parenDepth == 0 && bracketDepth == 0)
            {
                return null;
            }

            if ((current == '{' || current == '}') && parenDepth == 0 && bracketDepth == 0)
            {
                return null;
            }

            if (current == ')')
            {
                parenDepth++;
                continue;
            }

            if (current == '(')
            {
                if (parenDepth == 0 && bracketDepth == 0)
                {
                    return ReadCallTarget(maskedSource, i - 1);
                }

                if (parenDepth > 0)
                {
                    parenDepth--;
                }

                continue;
            }

            if (current == ']')
            {
                bracketDepth++;
                continue;
            }

            if (current == '[' && bracketDepth > 0)
            {
                bracketDepth--;
            }
        }

        return null;
    }

    private static CSharpCallTarget? ReadCallTarget(string maskedSource, int endIndex)
    {
        var index = endIndex;
        while (index >= 0 && char.IsWhiteSpace(maskedSource[index]))
        {
            index--;
        }

        if (index < 0)
        {
            return null;
        }

        var end = index + 1;
        while (index >= 0 && IsCallTargetChar(maskedSource[index]))
        {
            index--;
        }

        var start = index + 1;
        if (start >= end)
        {
            return null;
        }

        return new CSharpCallTarget(maskedSource.Substring(start, end - start), start);
    }

    private static bool IsLogCall(string target)
    {
        var segments = target.Split('.');
        if (segments.Length < 2 || !string.Equals(segments[^2], "Log", StringComparison.Ordinal))
        {
            return false;
        }

        return segments[^1] is "Warn" or "Info" or "Error" or "Debug" or "Verbose" or "Assert";
    }

    private static bool IsExceptionConstruction(string maskedSource, CSharpCallTarget target)
    {
        var segments = target.Name.Split(['.', ':'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || !segments[^1].EndsWith("Exception", StringComparison.Ordinal))
        {
            return false;
        }

        var index = target.StartIndex - 1;
        while (index >= 0 && char.IsWhiteSpace(maskedSource[index]))
        {
            index--;
        }

        var end = index + 1;
        while (index >= 0 && (char.IsLetterOrDigit(maskedSource[index]) || maskedSource[index] == '_'))
        {
            index--;
        }

        var word = maskedSource.Substring(index + 1, end - (index + 1));
        return string.Equals(word, "new", StringComparison.Ordinal);
    }

    private static bool IsCallTargetChar(char value) =>
        char.IsLetterOrDigit(value) || value is '_' or '.' or ':' or '@';

    private static bool ContainsCyrillic(string value)
    {
        foreach (var current in value)
        {
            if ((current >= 'А' && current <= 'я') || current == 'Ё' || current == 'ё')
            {
                return true;
            }
        }

        return false;
    }

    private static void MaskLineComment(string source, char[] masked, ref int index, int end)
    {
        var limit = Math.Min(end, source.Length);
        while (index < limit && source[index] != '\n')
        {
            masked[index] = source[index] == '\r' ? '\r' : ' ';
            index++;
        }

        if (index < limit)
        {
            masked[index] = '\n';
            index++;
        }
    }

    private static void MaskBlockComment(string source, char[] masked, ref int index, int end)
    {
        var limit = Math.Min(end, source.Length);
        masked[index] = ' ';
        index++;
        while (index < limit)
        {
            if (source[index] == '*' && index + 1 < limit && source[index + 1] == '/')
            {
                masked[index] = ' ';
                masked[index + 1] = ' ';
                index += 2;
                return;
            }

            masked[index] = PreserveNewline(source[index]);
            index++;
        }
    }

    private static void MaskCharLiteral(string source, char[] masked, ref int index, int end)
    {
        var limit = Math.Min(end, source.Length);
        masked[index] = ' ';
        index++;
        while (index < limit)
        {
            var current = source[index];
            if (current == '\\')
            {
                masked[index] = ' ';
                index++;
                if (index < limit)
                {
                    masked[index] = PreserveNewline(source[index]);
                    index++;
                }

                continue;
            }

            masked[index] = PreserveNewline(current);
            index++;
            if (current == '\'')
            {
                return;
            }
        }
    }

    private sealed record StringLiteralInfo(
        bool IsVerbatim,
        bool IsInterpolated,
        bool IsRaw,
        int DollarCount,
        int ContentStart,
        int ContentEnd);

    private static bool TryReadStringLiteral(
        string source,
        int start,
        out CSharpStringLiteral literal,
        out StringLiteralInfo info)
    {
        literal = null!;
        info = null!;
        if (!TryDetectStringPrefix(
                source,
                start,
                out var quoteIndex,
                out var isVerbatim,
                out var isInterpolated,
                out var dollarCount))
        {
            return false;
        }

        var quoteCount = 0;
        while (quoteIndex + quoteCount < source.Length && source[quoteIndex + quoteCount] == '"')
        {
            quoteCount++;
        }

        if (!isVerbatim && quoteCount >= 3)
        {
            var rawContentStart = quoteIndex + quoteCount;
            var rawClosingQuote = FindRawClosingQuote(source, rawContentStart, quoteCount);
            var rawEnd = rawClosingQuote >= 0 ? rawClosingQuote + quoteCount : source.Length;
            var rawContentEnd = rawClosingQuote >= 0 ? rawClosingQuote : source.Length;
            literal = new CSharpStringLiteral(
                start,
                rawEnd,
                source.Substring(rawContentStart, rawContentEnd - rawContentStart),
                GetLineNumber(source, start));
            info = new StringLiteralInfo(
                IsVerbatim: false,
                IsInterpolated: isInterpolated,
                IsRaw: true,
                DollarCount: dollarCount,
                ContentStart: rawContentStart,
                ContentEnd: rawContentEnd);
            return true;
        }

        var contentStart = quoteIndex + 1;
        var closingQuote = isVerbatim
            ? FindVerbatimClosingQuote(source, contentStart, isInterpolated)
            : FindRegularClosingQuote(source, contentStart, isInterpolated);
        var end = closingQuote >= 0 ? closingQuote + 1 : source.Length;
        var contentEnd = closingQuote >= 0 ? closingQuote : source.Length;
        literal = new CSharpStringLiteral(
            start,
            end,
            source.Substring(contentStart, contentEnd - contentStart),
            GetLineNumber(source, start));
        info = new StringLiteralInfo(
            IsVerbatim: isVerbatim,
            IsInterpolated: isInterpolated,
            IsRaw: false,
            DollarCount: dollarCount,
            ContentStart: contentStart,
            ContentEnd: contentEnd);
        return true;
    }

    private static bool TryDetectStringPrefix(
        string source,
        int start,
        out int quoteIndex,
        out bool isVerbatim,
        out bool isInterpolated,
        out int dollarCount)
    {
        quoteIndex = start;
        isVerbatim = false;
        isInterpolated = false;
        dollarCount = 0;
        var index = start;
        var prefixLength = 0;

        while (index < source.Length && prefixLength < 3 && (source[index] == '$' || source[index] == '@'))
        {
            if (source[index] == '$')
            {
                isInterpolated = true;
                dollarCount++;
            }
            else
            {
                isVerbatim = true;
            }

            index++;
            prefixLength++;
        }

        if (index >= source.Length || source[index] != '"')
        {
            return false;
        }

        quoteIndex = index;
        return true;
    }

    private static int FindRawClosingQuote(string source, int contentStart, int quoteCount)
    {
        var index = contentStart;
        while (index < source.Length)
        {
            if (source[index] != '"')
            {
                index++;
                continue;
            }

            var run = 0;
            while (index + run < source.Length && source[index + run] == '"')
            {
                run++;
            }

            if (run >= quoteCount)
            {
                return index;
            }

            index += run;
        }

        return -1;
    }

    private static int FindRegularClosingQuote(string source, int contentStart, bool isInterpolated)
    {
        var index = contentStart;
        while (index < source.Length)
        {
            var current = source[index];
            if (current == '\\')
            {
                index += 2;
                continue;
            }

            if (current == '"')
            {
                return index;
            }

            if (isInterpolated && current == '{')
            {
                if (index + 1 < source.Length && source[index + 1] == '{')
                {
                    index += 2;
                    continue;
                }

                var next = SkipInterpolatedExpression(source, index + 1);
                if (next < 0)
                {
                    return -1;
                }

                index = next;
                continue;
            }

            if (isInterpolated && current == '}' && index + 1 < source.Length && source[index + 1] == '}')
            {
                index += 2;
                continue;
            }

            index++;
        }

        return -1;
    }

    private static int FindVerbatimClosingQuote(string source, int contentStart, bool isInterpolated)
    {
        var index = contentStart;
        while (index < source.Length)
        {
            var current = source[index];
            if (current == '"')
            {
                if (index + 1 < source.Length && source[index + 1] == '"')
                {
                    index += 2;
                    continue;
                }

                return index;
            }

            if (isInterpolated && current == '{')
            {
                if (index + 1 < source.Length && source[index + 1] == '{')
                {
                    index += 2;
                    continue;
                }

                var next = SkipInterpolatedExpression(source, index + 1);
                if (next < 0)
                {
                    return -1;
                }

                index = next;
                continue;
            }

            if (isInterpolated && current == '}' && index + 1 < source.Length && source[index + 1] == '}')
            {
                index += 2;
                continue;
            }

            index++;
        }

        return -1;
    }

    private static int SkipInterpolatedExpression(string source, int start)
    {
        var closeStart = FindInterpolatedExpressionEnd(source, start, 1);
        return closeStart < 0 ? -1 : closeStart + 1;
    }

    private static int FindInterpolatedExpressionEnd(
        string source,
        int start,
        int closeDelimiterLength)
    {
        var depth = 0;
        var index = start;
        while (index < source.Length)
        {
            var current = source[index];
            if ((current == '"' || current == '@' || current == '$')
                && TryReadStringLiteral(source, index, out var nested, out _))
            {
                index = nested.End;
                continue;
            }

            if (current == '\'')
            {
                index = SkipCharLiteral(source, index);
                continue;
            }

            if (current == '/' && index + 1 < source.Length)
            {
                if (source[index + 1] == '/')
                {
                    index += 2;
                    while (index < source.Length && source[index] != '\n')
                    {
                        index++;
                    }

                    continue;
                }

                if (source[index + 1] == '*')
                {
                    index += 2;
                    while (index + 1 < source.Length
                        && !(source[index] == '*' && source[index + 1] == '/'))
                    {
                        index++;
                    }

                    index = Math.Min(source.Length, index + 2);
                    continue;
                }
            }

            if (current == '{')
            {
                depth++;
                index++;
                continue;
            }

            if (current == '}')
            {
                if (depth > 0)
                {
                    depth--;
                    index++;
                    continue;
                }

                if (closeDelimiterLength <= 1)
                {
                    return index;
                }

                var run = CountRepeatedChar(source, index, source.Length, '}');
                if (run >= closeDelimiterLength)
                {
                    return index;
                }

                index += run;
                continue;
            }

            index++;
        }

        return -1;
    }

    private static int SkipCharLiteral(string source, int start)
    {
        var index = start + 1;
        while (index < source.Length)
        {
            if (source[index] == '\\')
            {
                index += 2;
                continue;
            }

            if (source[index] == '\'')
            {
                return index + 1;
            }

            index++;
        }

        return source.Length;
    }

    private static char PreserveNewline(char value) => value is '\n' or '\r' ? value : ' ';
}

public sealed class StringsAndGuardsAuditTests
{
    [Fact]
    public void Сканер_кириллицы_пропускает_логи_и_исключения_но_ловит_пользовательские_строки()
    {
        const string source = """
            // "комментарий"
            /* "блочный комментарий" */
            Log.Warn(tag, "Лог");
            throw new InvalidOperationException("Техническая ошибка");
            return Failure("Пользовательская ошибка");
            """;

        var violations = CSharpSourceScanner.FindCyrillicUserFacingLiterals(source, "sample.cs");

        var violation = Assert.Single(violations);
        Assert.Contains("sample.cs:5", violation, StringComparison.Ordinal);
        Assert.Contains("Пользовательская ошибка", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void Сканер_ловит_многострочные_verbatim_и_интерполированные_литералы()
    {
        const string source = """
            var first = @"Многострочная
            строка";
            var second = $"Интерполяция {value}";
            """;

        var violations = CSharpSourceScanner.FindCyrillicUserFacingLiterals(source, "sample.cs");

        Assert.Equal(2, violations.Count);
        Assert.Contains(violations, item => item.Contains("sample.cs:1", StringComparison.Ordinal));
        Assert.Contains(violations, item => item.Contains("sample.cs:3", StringComparison.Ordinal));
    }

    [Fact]
    public void Сканер_не_маскирует_выражения_внутри_интерполированных_строк()
    {
        const string source = """var message = $"{ctx.GetString(Resource.String.foo, arg)}";""";

        var scan = CSharpSourceScanner.Scan(source);

        Assert.Contains(
            "ctx.GetString(Resource.String.foo, arg)",
            scan.MaskedSource,
            StringComparison.Ordinal);
    }
}
