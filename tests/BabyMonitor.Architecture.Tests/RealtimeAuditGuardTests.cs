using System.Text;
using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты зоны A аудита v0.7.3: порядок публикации Stopping/terminal в координаторе,
/// проверка terminal в live-публикациях и гонка ICE gathering в SipsorceryMediaHandshake.
/// </summary>
public sealed class RealtimeAuditGuardTests
{
    private static readonly Regex IceGatheringSubscriptionPattern = new(
        @"onicegatheringstatechange\s*\+=",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex IceGatheringStateReadPattern = new(
        @"\.iceGatheringState\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly (string RelativePath, string Signature, string MethodName)[] LivePublicationMethods =
    [
        (
            "src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs",
            "private void PublishLiveRefresh()",
            "PublishLiveRefresh"),
        (
            "src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs",
            "private void UpdateAudioLevelPercent(",
            "UpdateAudioLevelPercent"),
        (
            "src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs",
            "private void UpdateCryAiDiagnostics(",
            "UpdateCryAiDiagnostics"),
        (
            "src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs",
            "private void PublishAdvertising(bool initial)",
            "PublishAdvertising"),
        (
            "src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs",
            "private void PublishDiscovering(bool initial)",
            "PublishDiscovering"),
        (
            "src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs",
            "private void PublishReconnecting()",
            "PublishReconnecting"),
        (
            "src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Lifecycle.cs",
            "private void OnParentAlarmChanged(",
            "OnParentAlarmChanged"),
        (
            "src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Lifecycle.cs",
            "private void ActivateMediaAlarm(",
            "ActivateMediaAlarm"),
    ];

    private static readonly (string RelativePath, string Signature, string MethodName)[] RecheckBeforeDeliveryMethods =
    [
        (
            "src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs",
            "private void PublishTransition(",
            "PublishTransition"),
        (
            "src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs",
            "private void PublishAdvertising(bool initial)",
            "PublishAdvertising"),
        (
            "src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Publishing.cs",
            "private void PublishDiscovering(bool initial)",
            "PublishDiscovering"),
    ];

    [Fact]
    public void StopAsync_берёт_terminalPublicationGate_до_CancelQuietly()
    {
        var source = ReadSource("src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs");
        var body = ExtractMethodBody(source, "public async Task<Result<MediaSessionSnapshot>> StopAsync(");
        var gateIndex = body.IndexOf("_terminalPublicationGate.WaitAsync", StringComparison.Ordinal);
        var cancelIndex = body.IndexOf("CancelQuietly(runCts)", StringComparison.Ordinal);

        Assert.True(gateIndex >= 0, "В StopAsync не найден захват _terminalPublicationGate.");
        Assert.True(cancelIndex >= 0, "В StopAsync не найдена отмена run token через CancelQuietly(runCts).");
        Assert.True(
            gateIndex < cancelIndex,
            "StopAsync обязан захватить _terminalPublicationGate до CancelQuietly(runCts): иначе RunAsync "
            + "успевает опубликовать terminal раньше Stopping, и событие Stopping пропускается.");
    }

    [Fact]
    public void Live_публикации_снимка_проверяют_terminal()
    {
        var violations = new List<string>();

        foreach (var (relativePath, signature, methodName) in LivePublicationMethods)
        {
            var source = ReadSource(relativePath);
            var body = ExtractMethodBody(source, signature);
            var waitIndex = body.IndexOf("_terminalPublicationGate.Wait(0)", StringComparison.Ordinal);
            var lockIndex = body.IndexOf("lock (_sync)", StringComparison.Ordinal);
            var terminalIndex = body.IndexOf("IsTerminal", StringComparison.Ordinal);
            var releaseIndex = body.IndexOf("_terminalPublicationGate.Release()", StringComparison.Ordinal);
            var finallyIndex = body.IndexOf("finally", StringComparison.Ordinal);
            var problems = new List<string>();

            if (waitIndex < 0)
            {
                problems.Add("нет захвата _terminalPublicationGate.Wait(0)");
            }

            if (lockIndex < 0)
            {
                problems.Add("нет lock (_sync)");
            }

            if (terminalIndex < 0)
            {
                problems.Add("нет проверки IsTerminal");
            }

            if (waitIndex >= 0 && lockIndex >= 0 && lockIndex < waitIndex)
            {
                problems.Add("lock (_sync) берётся до захвата гейта");
            }

            if (lockIndex >= 0 && terminalIndex >= 0 && terminalIndex < lockIndex)
            {
                problems.Add("IsTerminal проверяется вне lock (_sync)");
            }

            if (releaseIndex < 0)
            {
                problems.Add("нет освобождения _terminalPublicationGate.Release()");
            }
            else if (finallyIndex < 0 || releaseIndex < finallyIndex)
            {
                problems.Add("Release не находится в finally");
            }

            if (problems.Count > 0)
            {
                violations.Add(methodName + ": " + string.Join(", ", problems));
            }
        }

        Assert.True(
            violations.Count == 0,
            "Live-публикации координатора обязаны захватывать _terminalPublicationGate, под lock (_sync) "
            + "проверять IsTerminal и освобождать гейт в finally: иначе live-событие может прийти после "
            + "terminal: " + ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Live_публикации_вызывают_SnapshotChanged_после_освобождения_terminalPublicationGate()
    {
        var violations = new List<string>();

        foreach (var (relativePath, signature, methodName) in LivePublicationMethods)
        {
            var body = ExtractMethodBody(ReadSource(relativePath), signature);
            var releaseIndex = body.IndexOf("_terminalPublicationGate.Release()", StringComparison.Ordinal);
            var invokeIndex = body.IndexOf("handler?.Invoke", StringComparison.Ordinal);
            if (invokeIndex < 0)
            {
                violations.Add(methodName + ": не найден вызов SnapshotChanged");
                continue;
            }

            if (releaseIndex < 0 || invokeIndex < releaseIndex)
            {
                violations.Add(methodName + ": SnapshotChanged вызывается до освобождения гейта");
            }
        }

        Assert.True(
            violations.Count == 0,
            "Live-публикации координатора обязаны освобождать _terminalPublicationGate до вызова "
            + "SnapshotChanged: иначе блокирующийся подписчик live-события удерживает гейт и "
            + "останавливает StopAsync/Fail: " + ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void T1_отмена_последнего_ожидающего_атомарно_решает_остановку_под_sync()
    {
        var startSource = ReadSource("src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.cs");
        var startBody = ExtractMethodBody(startSource, "public async Task<Result<MediaSessionSnapshot>> StartAsync(");
        const string activeRunMarker = "if (_runTask is { IsCompleted: false })";
        var markerIndex = startBody.IndexOf(activeRunMarker, StringComparison.Ordinal);
        Assert.True(markerIndex >= 0, "В StartAsync не найдена ветка активного запуска.");
        var activeRunBranch = ExtractBraceBlock(startBody, markerIndex + activeRunMarker.Length);
        Assert.True(
            activeRunBranch.Contains("_stopRequested", StringComparison.Ordinal),
            "StartAsync под _sync обязан проверять _stopRequested в ветке активного запуска: иначе новый "
            + "ожидающий между ReleaseStartWaiter(последний) и CancelRunAndWaitAsync присоединяется к "
            + "отменяемому запуску и разделяет его отмену.");

        var lifecycleSource = ReadSource("src/BabyMonitor.Application/Media/MonitoringMediaCoordinator.Lifecycle.cs");
        var releaseBody = ExtractMethodBody(lifecycleSource, "private bool ReleaseStartWaiter(");
        var lockIndex = releaseBody.IndexOf("lock (_sync)", StringComparison.Ordinal);
        Assert.True(lockIndex >= 0, "ReleaseStartWaiter обязан уменьшать счётчик ожидающих под _sync.");
        var lockBlock = ExtractBraceBlock(releaseBody, lockIndex);
        Assert.True(
            lockBlock.Contains("_stopRequested = true", StringComparison.Ordinal),
            "ReleaseStartWaiter обязан под _sync выставлять _stopRequested = true при уходе последнего "
            + "ожидающего: решение об остановке и снятие последнего ожидающего должны быть атомарны.");
    }

    [Fact]
    public void PublishTransition_повторно_сверяет_актуальность_снимка_и_остановку_перед_доставкой()
    {
        var violations = new List<string>();

        foreach (var (relativePath, signature, methodName) in RecheckBeforeDeliveryMethods)
        {
            var problems = FindFreshnessRecheckProblems(relativePath, signature, methodName);
            if (problems.Count > 0)
            {
                violations.Add(methodName + ": " + string.Join(", ", problems));
            }
        }

        Assert.True(
            violations.Count == 0,
            "PublishTransition/PublishAdvertising/PublishDiscovering обязаны после первого lock (_sync) "
            + "и перед доставкой SnapshotChanged под повторным lock (_sync) сверять _snapshot через "
            + "ReferenceEquals и проверять остановку/terminal (_stopRequested/IsTerminal): иначе устаревшее "
            + "non-terminal событие может прийти после Stopping: "
            + ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void WaitForIceGatheringAsync_подписывается_до_проверки_состояния_или_перепроверяет_его()
    {
        var source = ReadSource("src/BabyMonitor.Infrastructure/Realtime/SipsorceryMediaHandshake.cs");
        var body = ExtractMethodBody(source, "private static async Task WaitForIceGatheringAsync(");
        var subscription = IceGatheringSubscriptionPattern.Match(body);
        Assert.True(subscription.Success, "В WaitForIceGatheringAsync не найдена подписка на onicegatheringstatechange.");

        var stateReads = IceGatheringStateReadPattern.Matches(body);
        Assert.True(stateReads.Count > 0, "В WaitForIceGatheringAsync не найдено чтение iceGatheringState.");

        var readBeforeSubscription = false;
        var readAfterSubscription = false;
        for (var index = 0; index < stateReads.Count; index++)
        {
            var readIndex = stateReads[index].Index;
            readBeforeSubscription |= readIndex < subscription.Index;
            readAfterSubscription |= readIndex > subscription.Index;
        }

        Assert.True(
            !readBeforeSubscription || readAfterSubscription,
            "WaitForIceGatheringAsync обязан подписаться на onicegatheringstatechange до первой проверки "
            + "iceGatheringState или повторно проверить состояние после подписки: иначе событие complete "
            + "между проверкой и подпиской теряется до таймаута.");
    }

    private static string ReadSource(string relativePath) =>
        File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(relativePath), Encoding.UTF8);

    private static string ExtractBraceBlock(string source, int searchStartIndex)
    {
        var braceStart = source.IndexOf('{', searchStartIndex);
        Assert.True(braceStart >= 0, "Не найдено начало блока.");
        var braceEnd = FindBraceBlockEnd(source, searchStartIndex);
        return source[braceStart..braceEnd];
    }

    private static int FindBraceBlockEnd(string source, int searchStartIndex)
    {
        var braceStart = source.IndexOf('{', searchStartIndex);
        Assert.True(braceStart >= 0, "Не найдено начало блока.");

        var depth = 0;
        for (var index = braceStart; index < source.Length; index++)
        {
            if (source[index] == '{')
            {
                depth++;
            }
            else if (source[index] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return index + 1;
                }
            }
        }

        throw new InvalidOperationException("Не найдено закрытие блока.");
    }

    private static List<string> FindFreshnessRecheckProblems(
        string relativePath,
        string signature,
        string methodName)
    {
        var source = StripCommentsAndStrings(ReadSource(relativePath));
        var body = ExtractMethodBody(source, signature);
        var problems = new List<string>();
        var firstLockIndex = body.IndexOf("lock (_sync)", StringComparison.Ordinal);
        if (firstLockIndex < 0)
        {
            problems.Add("нет lock (_sync)");
            return problems;
        }

        var deliveryIndex = FindSnapshotDeliveryIndex(body, methodName);
        var firstLockEnd = FindBraceBlockEnd(body, firstLockIndex);
        if (deliveryIndex <= firstLockEnd)
        {
            problems.Add("доставка SnapshotChanged выполняется не после lock (_sync)");
            return problems;
        }

        var recheckLockIndex = body.IndexOf("lock (_sync)", firstLockEnd, StringComparison.Ordinal);
        if (recheckLockIndex < 0 || recheckLockIndex >= deliveryIndex)
        {
            problems.Add("нет отдельного lock (_sync) с повторной проверкой актуальности перед доставкой");
            return problems;
        }

        var recheckLockEnd = FindBraceBlockEnd(body, recheckLockIndex);
        if (recheckLockEnd > deliveryIndex)
        {
            problems.Add("lock (_sync) с повторной проверкой пересекает доставку SnapshotChanged");
            return problems;
        }

        var recheckBlock = body[recheckLockIndex..recheckLockEnd];
        if (!recheckBlock.Contains("_snapshot", StringComparison.Ordinal))
        {
            problems.Add("повторная проверка не читает _snapshot");
        }

        if (!recheckBlock.Contains("ReferenceEquals", StringComparison.Ordinal))
        {
            problems.Add("повторная проверка не сверяет снимок через ReferenceEquals");
        }

        if (!recheckBlock.Contains("_stopRequested", StringComparison.Ordinal))
        {
            problems.Add("повторная проверка не учитывает _stopRequested");
        }

        if (!recheckBlock.Contains("IsTerminal", StringComparison.Ordinal))
        {
            problems.Add("повторная проверка не учитывает IsTerminal");
        }

        return problems;
    }

    private static string StripCommentsAndStrings(string code)
    {
        var result = code.ToCharArray();
        var index = 0;
        while (index < code.Length)
        {
            var current = code[index];
            var next = index + 1 < code.Length ? code[index + 1] : '\0';
            if (current == '/' && next == '/')
            {
                result[index] = ' ';
                result[index + 1] = ' ';
                var end = index + 2;
                while (end < code.Length && code[end] is not ('\r' or '\n'))
                {
                    result[end] = ' ';
                    end++;
                }

                index = end;
            }
            else if (current == '/' && next == '*')
            {
                result[index] = ' ';
                result[index + 1] = ' ';
                var end = index + 2;
                while (end < code.Length)
                {
                    if (code[end] == '*' && end + 1 < code.Length && code[end + 1] == '/')
                    {
                        result[end] = ' ';
                        result[end + 1] = ' ';
                        end += 2;
                        break;
                    }

                    if (code[end] is not ('\r' or '\n'))
                    {
                        result[end] = ' ';
                    }

                    end++;
                }

                index = end;
            }
            else if (current == '"' || current == '\'')
            {
                var quote = current;
                var verbatim = quote == '"' && index > 0 && code[index - 1] == '@';
                result[index] = ' ';
                var end = index + 1;
                while (end < code.Length)
                {
                    var character = code[end];
                    if (!verbatim && character == '\\' && end + 1 < code.Length)
                    {
                        result[end] = ' ';
                        if (code[end + 1] is not ('\r' or '\n'))
                        {
                            result[end + 1] = ' ';
                        }

                        end += 2;
                        continue;
                    }

                    if (character == quote)
                    {
                        if (verbatim && end + 1 < code.Length && code[end + 1] == quote)
                        {
                            result[end] = ' ';
                            result[end + 1] = ' ';
                            end += 2;
                            continue;
                        }

                        result[end] = ' ';
                        end++;
                        break;
                    }

                    if (character == '\r' || character == '\n')
                    {
                        break;
                    }

                    result[end] = ' ';
                    end++;
                }

                index = end;
            }
            else
            {
                index++;
            }
        }

        return new string(result);
    }

    private static int FindSnapshotDeliveryIndex(string body, string methodName)
    {
        var patterns = new[]
        {
            "handler?.Invoke",
            "handler.Invoke",
            "SnapshotChanged?.Invoke",
            "SnapshotChanged.Invoke",
        };

        foreach (var pattern in patterns)
        {
            var index = body.IndexOf(pattern, StringComparison.Ordinal);
            if (index >= 0)
            {
                return index;
            }
        }

        var fallback = Regex.Match(body, @"\bhandler\b[^;\r\n]*\bInvoke\s*\(");
        Assert.True(fallback.Success, $"В {methodName} не найдена доставка SnapshotChanged.");
        return fallback.Index;
    }

    private static string ExtractMethodBody(string source, string signature)
    {
        var signatureIndex = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(signatureIndex >= 0, $"Не найдена сигнатура метода: {signature}");
        var braceStart = source.IndexOf('{', signatureIndex);
        Assert.True(braceStart >= 0, $"Не найдено тело метода: {signature}");

        var depth = 0;
        for (var index = braceStart; index < source.Length; index++)
        {
            if (source[index] == '{')
            {
                depth++;
            }
            else if (source[index] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return source[braceStart..(index + 1)];
                }
            }
        }

        throw new InvalidOperationException($"Не найдено закрытие тела метода: {signature}");
    }
}
