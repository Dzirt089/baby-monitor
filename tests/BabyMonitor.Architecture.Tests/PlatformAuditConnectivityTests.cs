using System.Text;
using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты аудита P05: проверка LAN идёт по всем сетям через AllNetworks и LanNetworkEvaluator,
/// а монитор различает ошибку регистрации callback и отсутствие LAN, повторяя регистрацию с backoff.
/// </summary>
public sealed class PlatformAuditConnectivityTests
{
    private const string PreconditionPath = "src/BabyMonitor.Platform.Android/Discovery/ConnectivityPrecondition.cs";
    private const string MonitorPath = "src/BabyMonitor.Platform.Android/Connectivity/AndroidConnectivityMonitor.cs";

    [Fact]
    public void Проверка_LAN_смотрит_все_сети_а_не_только_ActiveNetwork()
    {
        var source = AuditSourceText.Read(PreconditionPath);
        var violations = new List<string>();

        if (!source.Contains("AllNetworks", StringComparison.Ordinal))
        {
            violations.Add("ConnectivityPrecondition должен перебирать ConnectivityManager.AllNetworks");
        }

        if (!source.Contains("LanNetworkEvaluator.Evaluate", StringComparison.Ordinal))
        {
            violations.Add("ConnectivityPrecondition должен использовать LanNetworkEvaluator.Evaluate");
        }

        if (Regex.IsMatch(source, @"\.\s*ActiveNetwork\b", RegexOptions.CultureInvariant))
        {
            violations.Add("ConnectivityPrecondition всё ещё опирается только на ActiveNetwork");
        }

        Assert.True(
            violations.Count == 0,
            "Проверка локальной сети должна видеть Wi-Fi/Ethernet даже при активной мобильной сети: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Монитор_сети_повторяет_регистрацию_callback_по_backoff_в_GetSnapshotAsync()
    {
        var source = AuditSourceText.Read(MonitorPath);
        var snapshot = AuditSourceText.TryExtractMethod(source, "public Task<Result<NetworkSnapshot>> GetSnapshotAsync(");
        Assert.True(snapshot is not null, "AndroidConnectivityMonitor: не найден GetSnapshotAsync.");

        var violations = new List<string>();
        if (!source.Contains("CallbackRegistrationRetry", StringComparison.Ordinal))
        {
            violations.Add("AndroidConnectivityMonitor должен использовать CallbackRegistrationRetry");
        }

        if (!Regex.IsMatch(snapshot!, @"\bCanAttempt\s*\(\s*\)|\bTryRegisterCallbacks\s*\(", RegexOptions.CultureInvariant))
        {
            violations.Add("GetSnapshotAsync должен пытаться перерегистрировать callback после backoff");
        }

        if (!Regex.IsMatch(snapshot!, @"\bTryRegisterCallbacks\s*\(", RegexOptions.CultureInvariant))
        {
            violations.Add("GetSnapshotAsync не вызывает TryRegisterCallbacks при истёкшем backoff");
        }

        Assert.True(
            violations.Count == 0,
            "Ошибка регистрации callback не должна навсегда превращаться в «сети нет»: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void Неудачная_регистрация_снимает_частичную_подписку_без_уничтожения_callback()
    {
        var source = AuditSourceText.Read(MonitorPath);
        var register = AuditSourceText.TryExtractMethod(source, "private bool TryRegisterCallbacks(");
        Assert.True(register is not null, "AndroidConnectivityMonitor: не найден TryRegisterCallbacks().");

        var catchIndex = register!.IndexOf("catch (Exception", StringComparison.Ordinal);
        Assert.True(catchIndex >= 0, "TryRegisterCallbacks: не найден catch (Exception).");
        var catchBody = register[catchIndex..];

        Assert.True(
            catchBody.Contains("UnregisterRegisteredCallbacks", StringComparison.Ordinal),
            "Откат частичной регистрации должен снимать только зарегистрированные callback-и без Dispose/ReleaseCallbacks, " +
            "иначе повторная регистрация невозможна.");
        Assert.False(
            catchBody.Contains("ReleaseCallbacks", StringComparison.Ordinal),
            "catch регистрации не должен вызывать ReleaseCallbacks (уничтожает callback-и для повтора).");
    }
}
