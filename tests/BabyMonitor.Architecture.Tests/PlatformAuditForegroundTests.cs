using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты аудита P01/P02/P06: сохранение звука тревоги Parent до «Понял», переход из
/// alarm-уведомления на MonitoringActivity активной сессии и гонка Dispose/bind в host-адаптере.
/// </summary>
public sealed class PlatformAuditForegroundTests
{
    private const string ServicePath = "src/BabyMonitor.Platform.Android/ForegroundServices/MonitoringForegroundService.cs";
    private const string HostPath = "src/BabyMonitor.Platform.Android/ForegroundServices/AndroidForegroundSessionHost.cs";

    [Fact]
    public void При_keep_терминальный_Failed_Parent_не_глушит_тревогу_и_оставляет_сервис_и_звук_до_ack()
    {
        var service = AuditSourceText.Read(ServicePath);
        var publishFailed = AuditSourceText.TryExtractMethod(service, "private void PublishFailedMedia(");
        Assert.True(publishFailed is not null, "MonitoringForegroundService: не найден PublishFailedMedia().");

        Assert.Contains(
            "ParentAlarmStopPolicy.ShouldRetainAlarmOnTerminalFailure",
            publishFailed!,
            StringComparison.Ordinal);
        Assert.True(
            Regex.IsMatch(
                publishFailed!,
                @"if\s*\(\s*keep\s*\)\s*\{[^{}]*StopMediaSession\s*\(\s*\)[^{}]*return;",
                RegexOptions.Singleline | RegexOptions.CultureInvariant),
            "При keep терминальный Failed Parent не должен вызывать StopSession(): сервис и Ringtone " +
            "остаются до «Понял» (StopMediaSession + return).");

        var dismiss = AuditSourceText.TryExtractMethod(service, "private void DismissParentAlarmOnStop()");
        Assert.True(dismiss is not null, "MonitoringForegroundService: не найден DismissParentAlarmOnStop().");
        Assert.Contains("ParentAlarmStopPolicy.DecideDismiss", dismiss!, StringComparison.Ordinal);
        Assert.True(
            Regex.IsMatch(
                dismiss!,
                @"if\s*\(\s*plan\.StopSound\s*\)\s*\{[^{}]*StopParentAlarmSound\s*\(\s*\)",
                RegexOptions.Singleline | RegexOptions.CultureInvariant),
            "DismissParentAlarmOnStop должен глушить звук только по плану (не при keep).");
        Assert.True(
            Regex.IsMatch(
                dismiss!,
                @"if\s*\(\s*plan\.CancelNotification\s*\)\s*\{[^{}]*CancelAlarmNotificationOnly\s*\(\s*\)",
                RegexOptions.Singleline | RegexOptions.CultureInvariant),
            "DismissParentAlarmOnStop должен снимать уведомление только по плану.");

        var acknowledge = AuditSourceText.TryExtractMethod(service, "private void AcknowledgeParentAlarmCore(");
        Assert.True(acknowledge is not null, "MonitoringForegroundService: не найден AcknowledgeParentAlarmCore().");
        Assert.Contains("StopParentAlarmSound()", acknowledge!, StringComparison.Ordinal);
        Assert.Contains("CancelAlarmNotificationOnly()", acknowledge!, StringComparison.Ordinal);
        Assert.Contains("StopSession()", acknowledge!, StringComparison.Ordinal);
    }

    [Fact]
    public void Alarm_contentIntent_открывает_MonitoringActivity_активной_сессии_с_ролью_Parent()
    {
        var service = AuditSourceText.Read(ServicePath);
        var method = AuditSourceText.TryExtractMethod(service, "private Notification PopulateParentAlarmNotification(");
        Assert.True(method is not null, "MonitoringForegroundService: не найден PopulateParentAlarmNotification().");

        var violations = new List<string>();
        if (method!.Contains("GetLaunchIntentForPackage", StringComparison.Ordinal))
        {
            violations.Add("alarm всё ещё использует GetLaunchIntentForPackage (MainActivity/выбор роли)");
        }

        if (!Regex.IsMatch(
                method,
                @"var\s+(?<intent>[A-Za-z_]\w*)\s*=\s*new\s+Intent\s*\(\s*MonitoringIntentKeys\.OpenMonitoringAction\s*\)\s*;",
                RegexOptions.CultureInvariant))
        {
            violations.Add("alarm не строит new Intent(MonitoringIntentKeys.OpenMonitoringAction)");
        }
        else
        {
            var intent = Regex.Match(
                method,
                @"var\s+(?<intent>[A-Za-z_]\w*)\s*=\s*new\s+Intent\s*\(\s*MonitoringIntentKeys\.OpenMonitoringAction\s*\)\s*;",
                RegexOptions.CultureInvariant).Groups["intent"].Value;
            var escaped = Regex.Escape(intent);
            if (!Regex.IsMatch(method, $@"\b{escaped}\s*\.\s*SetPackage\s*\(\s*PackageName\s*\)", RegexOptions.CultureInvariant))
            {
                violations.Add($"alarm: {intent}.SetPackage(PackageName) не найден");
            }

            if (!Regex.IsMatch(
                    method,
                    $@"\b{escaped}\s*\.\s*PutExtra\s*\(\s*MonitoringIntentKeys\.Role\s*,\s*DeviceRole\.Parent\.ToString\s*\(\s*\)\s*\)",
                    RegexOptions.CultureInvariant))
            {
                violations.Add($"alarm: {intent}.PutExtra(MonitoringIntentKeys.Role, DeviceRole.Parent.ToString()) не найден");
            }

            var pendingDeclaration = Regex.Match(
                method,
                $@"var\s+(?<pending>[A-Za-z_]\w*)\s*=\s*PendingIntent\s*\.\s*GetActivity\s*\([^;]*?\b{escaped}\b[^;]*\)\s*;",
                RegexOptions.Singleline | RegexOptions.CultureInvariant);
            var contentUsesSessionIntent = Regex.IsMatch(
                method,
                $@"builder\s*\.\s*SetContentIntent\s*\(\s*PendingIntent\s*\.\s*GetActivity\s*\([^;]*?\b{escaped}\b",
                RegexOptions.Singleline | RegexOptions.CultureInvariant);
            if (pendingDeclaration.Success)
            {
                var pending = Regex.Escape(pendingDeclaration.Groups["pending"].Value);
                contentUsesSessionIntent = contentUsesSessionIntent || Regex.IsMatch(
                    method,
                    $@"builder\s*\.\s*SetContentIntent\s*\(\s*{pending}\s*\)",
                    RegexOptions.CultureInvariant);
            }

            if (!contentUsesSessionIntent)
            {
                violations.Add("alarm: SetContentIntent не использует intent экрана мониторинга");
            }

            if (!pendingDeclaration.Success)
            {
                violations.Add("alarm: SetFullScreenIntent должен использовать pending intent от intent экрана мониторинга");
            }
            else
            {
                var pending = Regex.Escape(pendingDeclaration.Groups["pending"].Value);
                if (!Regex.IsMatch(
                        method,
                        $@"builder\s*\.\s*SetFullScreenIntent\s*\(\s*{pending}\s*,",
                        RegexOptions.CultureInvariant))
                {
                    violations.Add("alarm: SetFullScreenIntent не использует тот же pending intent");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "Alarm contentIntent/full-screen должен вести на MonitoringActivity активной сессии с ролью Parent: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void OnServiceAttached_проверяет_disposed_под_lock_до_подписки_на_события()
    {
        var host = AuditSourceText.Read(HostPath);
        var method = AuditSourceText.TryExtractMethod(host, "private void OnServiceAttached(");
        Assert.True(method is not null, "AndroidForegroundSessionHost: не найден OnServiceAttached().");

        var lockIndex = method!.IndexOf("lock (_sync)", StringComparison.Ordinal);
        var disposedIndex = method.IndexOf("_disposed", lockIndex, StringComparison.Ordinal);
        var subscribeIndex = method.IndexOf("SnapshotChanged +=", StringComparison.Ordinal);
        var assignIndex = method.IndexOf("_service = service", StringComparison.Ordinal);

        Assert.True(lockIndex >= 0, "OnServiceAttached должен брать lock (_sync).");
        Assert.True(disposedIndex > lockIndex, "OnServiceAttached должен проверять _disposed внутри lock.");
        Assert.True(
            assignIndex > disposedIndex && subscribeIndex > disposedIndex,
            "OnServiceAttached должен проверять disposed ДО присвоения _service и подписки на SnapshotChanged.");
    }

    [Fact]
    public void Dispose_и_OnServiceDetached_завершают_ожидающий_bind_ошибкой_а_не_таймаутом()
    {
        var host = AuditSourceText.Read(HostPath);
        var dispose = AuditSourceText.TryExtractMethod(host, "public void Dispose()");
        Assert.True(dispose is not null, "AndroidForegroundSessionHost: не найден Dispose().");
        Assert.Contains("_bindCompletion", dispose!, StringComparison.Ordinal);
        Assert.True(
            Regex.IsMatch(
                dispose!,
                @"TrySetResult\s*\([^;]*Failure\s*\(",
                RegexOptions.Singleline | RegexOptions.CultureInvariant),
            "Dispose должен завершать ожидающий _bindCompletion результатом-ошибкой disposed.");

        var detach = AuditSourceText.TryExtractMethod(host, "private void OnServiceDetached()");
        Assert.True(detach is not null, "AndroidForegroundSessionHost: не найден OnServiceDetached().");
        Assert.Contains("_bindCompletion", detach!, StringComparison.Ordinal);
        Assert.True(
            Regex.IsMatch(
                detach!,
                @"TrySetResult\s*\([^;]*Failure\s*\(",
                RegexOptions.Singleline | RegexOptions.CultureInvariant),
            "OnServiceDetached должен завершать ожидающий _bindCompletion ошибкой недоступности сервиса.");

        Assert.Contains(
            "TaskCompletionSource<Result<MonitoringForegroundService>>",
            host,
            StringComparison.Ordinal);
    }
}
