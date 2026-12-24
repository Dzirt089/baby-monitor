using System.Text;
using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты аудита P03/P04: NsdPeerDiscovery завершает поток peer-ов при ошибке resolve-loop,
/// локально гасит ошибки RegisterServiceInfoCallback, освобождает вытесненные из очереди
/// NsdServiceInfo и валидирует endpoint до TransportEndpoint.
/// </summary>
public sealed class PlatformAuditDiscoveryTests
{
    private const string DiscoveryPath = "src/BabyMonitor.Platform.Android/Discovery/NsdPeerDiscovery.cs";

    private static string ReadDiscovery() =>
        AuditSourceText.Read(DiscoveryPath);

    [Fact]
    public void ResolveLoop_при_исключении_будит_ожидающего_завершением_потока_peer_ов()
    {
        var source = ReadDiscovery();
        var method = AuditSourceText.TryExtractMethod(source, "private async Task ResolveLoopAsync(");
        Assert.True(method is not null, "NsdPeerDiscovery: не найден ResolveLoopAsync().");

        var failedIndex = method!.IndexOf("PeerDiscoveryState.Failed", StringComparison.Ordinal);
        Assert.True(failedIndex >= 0, "ResolveLoopAsync: не найден переход в Failed.");

        var catchIndex = method.LastIndexOf("catch (Exception", failedIndex, StringComparison.Ordinal);
        Assert.True(catchIndex >= 0, "ResolveLoopAsync: не найден catch (Exception) с переходом в Failed.");
        var catchBody = method[catchIndex..];

        Assert.Contains(
            "_peers.Writer.TryComplete()",
            catchBody,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveWithCallback_локально_ловит_ошибку_RegisterServiceInfoCallback_и_возвращает_null()
    {
        var source = ReadDiscovery();
        var method = AuditSourceText.TryExtractMethod(source, "private async Task<DiscoveredPeer?> ResolveWithCallbackAsync(");
        Assert.True(method is not null, "NsdPeerDiscovery: не найден ResolveWithCallbackAsync().");

        var registerIndex = method!.IndexOf("_nsd.RegisterServiceInfoCallback", StringComparison.Ordinal);
        Assert.True(registerIndex >= 0, "ResolveWithCallbackAsync: не найден вызов RegisterServiceInfoCallback.");

        // Вызов должен находиться в try/catch, который логирует тип и возвращает null, а не
        // проваливает весь resolve-loop в Failed.
        var guarded = Regex.IsMatch(
            method,
            @"try\s*\{\s*_nsd\.RegisterServiceInfoCallback\s*\([^;]*\)\s*;\s*\}\s*catch\s*\(Exception[^)]*\)\s*\{[^{}]*Log\.Warn[^{}]*return null;",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);
        Assert.True(
            guarded,
            "ResolveWithCallbackAsync должен локально ловить ошибку RegisterServiceInfoCallback и возвращать null.");
    }

    [Fact]
    public void Очередь_ожидающих_resolve_обрабатывает_вытесненный_элемент_через_Dispose_и_ForgetService()
    {
        var source = ReadDiscovery();
        var createIndex = source.IndexOf("_pendingResolves = Channel.CreateBounded<NsdServiceInfo>(", StringComparison.Ordinal);
        Assert.True(createIndex >= 0, "NsdPeerDiscovery: не найден CreateBounded для _pendingResolves.");

        var statementEnd = source.IndexOf(";", createIndex, StringComparison.Ordinal);
        while (statementEnd >= 0)
        {
            // Ищем закрывающую скобку всего выражения, учитывая вложенные скобки.
            var openParen = source.IndexOf('(', createIndex);
            var closeParen = AuditSourceText.FindMatchingDelimiterIndex(source, openParen, '(', ')');
            if (closeParen >= 0 && source.IndexOf(";", closeParen) is var end && end >= 0)
            {
                statementEnd = closeParen + 1;
                break;
            }

            statementEnd = -1;
        }

        Assert.True(statementEnd > createIndex, "Не удалось выделить выражение создания _pendingResolves.");
        var creation = source[createIndex..statementEnd];

        Assert.True(
            creation.Contains("dropped", StringComparison.Ordinal) || creation.Contains("ItemDropped", StringComparison.Ordinal),
            "_pendingResolves должен задавать itemDropped-обработчик для DropOldest.");
        Assert.Contains("Dispose()", creation, StringComparison.Ordinal);
        Assert.Contains("ForgetService(", creation, StringComparison.Ordinal);
    }
}
