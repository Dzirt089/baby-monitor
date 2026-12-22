using System.Text;
using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Guard-тесты зоны B (обновления): App/Platform.Android не ссылаются из тестовых проектов,
/// поэтому здесь проверяются инварианты исходников для persisted-статуса установки,
/// ветки UnknownSourcesRequired, ViewModel и BroadcastReceiver-а результата установки.
/// </summary>
public sealed class UpdatesAuditGuardTests
{
    private const string TerminalGuardPattern =
        @"UpdateInstallStatus\s*\.\s*(?:Succeeded|Cancelled|Failed)\b";

    private static readonly Regex StoreCleanupMethodPattern = new(
        @"\b(?:public|internal)\s+(?:(?:static|virtual|override|new|sealed)\s+)*" +
        @"(?<returnType>[A-Za-z_][A-Za-z0-9_<>?\[\]\.]*)\s+" +
        @"(?<name>Clear\w*|TryRemove\w*|TryTakeIfMatches\w*)\s*\((?<parameters>[^)]*)\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void UpdateInstallStatusSource_не_очищает_persisted_статус_до_доставки_live_исхода()
    {
        const string relativePath = "src/BabyMonitor.App/Composition/UpdateInstallStatusSource.cs";
        var source = ReadSource(relativePath);
        var method = ExtractMethodBody(source, "private void OnPlatformStatusChanged", relativePath);

        var invokeMatch = Regex.Match(method, @"handler\s*\.\s*Invoke\s*\(");
        Assert.True(
            invokeMatch.Success,
            $"{relativePath}: OnPlatformStatusChanged должен доставлять live-исход через handler.Invoke.");

        var clearMatch = Regex.Match(
            method,
            @"_store\s*\.\s*(?:Clear\w*|TryRemove\w*|TryTakeIfMatches\w*|Commit\w*|Consume\w*|TakeLast\w*)\s*\(");
        if (clearMatch.Success)
        {
            Assert.True(
                invokeMatch.Index < clearMatch.Index,
                $"{relativePath}: OnPlatformStatusChanged вызывает _store.Clear() до handler.Invoke — " +
                "persisted-статус теряется до доставки live-исхода; очищайте только после успешной доставки.");
        }
    }

    [Fact]
    public void AndroidUpdateInstallStatusStore_использует_общий_static_lock_между_экземплярами()
    {
        const string relativePath = "src/BabyMonitor.Platform.Android/Updates/AndroidUpdateInstallStatusStore.cs";
        var source = ReadSource(relativePath);
        var lockGates = Regex.Matches(
                source,
                @"\block\s*\(\s*(?<gate>[A-Za-z_]\w*)\s*\)",
                RegexOptions.CultureInvariant)
            .Cast<Match>()
            .Select(match => match.Groups["gate"].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var violations = new List<string>();
        if (lockGates.Count == 0)
        {
            violations.Add("не найден lock(...) для синхронизации общего SharedPreferences");
        }

        if (lockGates.Count > 1)
        {
            violations.Add(
                $"найдено несколько затворов ({string.Join(", ", lockGates)}) — " +
                "доступ к одному SharedPreferences должен сериализоваться одним общим static lock");
        }

        foreach (var gate in lockGates)
        {
            var declaration = Regex.Match(
                source,
                $@"^[ \t]*(?:private|internal|public|protected)[ \t]+(?:static[ \t]+)?(?:readonly[ \t]+)?(?:object|SemaphoreSlim|Lock|System\.Threading\.Lock)[ \t]+{Regex.Escape(gate)}\b[^;]*;",
                RegexOptions.Multiline | RegexOptions.CultureInvariant);
            if (!declaration.Success)
            {
                violations.Add($"lock ({gate}): не найдено поле-затвор object/SemaphoreSlim/Lock");
                continue;
            }

            if (!Regex.IsMatch(declaration.Value, @"\bstatic\b", RegexOptions.CultureInvariant))
            {
                violations.Add(
                    $"lock ({gate}): затвор не static — разные экземпляры AndroidUpdateInstallStatusStore " +
                    "с одним SharedPreferences не сериализуют чтение-изменение-запись");
            }
        }

        var instanceSync = Regex.Match(
            source,
            @"^[ \t]*private[ \t]+readonly[ \t]+object[ \t]+_sync[ \t]*=",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);
        if (instanceSync.Success)
        {
            violations.Add("_sync объявлен instance readonly object вместо общего static lock");
        }

        Assert.True(
            violations.Count == 0,
            $"{relativePath}: AndroidUpdateInstallStatusStore хранит один SharedPreferences для всех экземпляров " +
            "и должен сериализовать доступ общим static lock (как AndroidTrustedDeviceStore): " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void UpdateInstallStatusSource_не_доставляет_и_не_очищает_статус_после_Dispose()
    {
        const string relativePath = "src/BabyMonitor.App/Composition/UpdateInstallStatusSource.cs";
        var source = ReadSource(relativePath);
        var method = StripComments(
            ExtractMethodBody(source, "private void OnPlatformStatusChanged", relativePath));

        var invokeMatch = Regex.Match(method, @"handler\s*\.\s*Invoke\s*\(", RegexOptions.CultureInvariant);
        Assert.True(
            invokeMatch.Success,
            $"{relativePath}: OnPlatformStatusChanged должен доставлять live-исход через handler.Invoke.");

        var disposedMatch = Regex.Match(
            method,
            @"\b_disposed\b|\bIsDisposed\b",
            RegexOptions.CultureInvariant);
        Assert.True(
            disposedMatch.Success && disposedMatch.Index < invokeMatch.Index,
            $"{relativePath}: OnPlatformStatusChanged не проверяет _disposed до handler.Invoke — " +
            "после Dispose источника (гонка с Publish) live-исход доставляется подписчику и persisted-статус очищается.");

        var guardWindow = method[disposedMatch.Index..invokeMatch.Index];
        Assert.True(
            Regex.IsMatch(guardWindow, @"\breturn\b", RegexOptions.CultureInvariant),
            $"{relativePath}: проверка _disposed в OnPlatformStatusChanged должна завершаться ранним return до handler.Invoke.");
    }

    [Fact]
    public void UpdateInstallStatusSource_очищает_persisted_статус_только_после_принятой_доставки()
    {
        const string relativePath = "src/BabyMonitor.App/Composition/UpdateInstallStatusSource.cs";
        var source = ReadSource(relativePath);
        var method = StripComments(
            ExtractMethodBody(source, "private void OnPlatformStatusChanged", relativePath));

        var invokeMatch = Regex.Match(method, @"handler\s*\.\s*Invoke\s*\(", RegexOptions.CultureInvariant);
        Assert.True(
            invokeMatch.Success,
            $"{relativePath}: OnPlatformStatusChanged должен доставлять live-исход через handler.Invoke.");

        var nullCheck = Regex.Match(
            method,
            @"\bhandler\s+is\s+null\b|\bhandler\s*==\s*null\b",
            RegexOptions.CultureInvariant);
        Assert.True(
            nullCheck.Success && nullCheck.Index < invokeMatch.Index,
            $"{relativePath}: без подписчиков (handler is null) нужен ранний return до handler.Invoke и _store.Clear.");
        Assert.True(
            Regex.IsMatch(method[nullCheck.Index..invokeMatch.Index], @"\breturn\b", RegexOptions.CultureInvariant),
            $"{relativePath}: проверка handler is null должна завершаться ранним return.");

        var clearMatch = Regex.Match(
            method,
            @"_store\s*\.\s*(?:Clear\w*|TryRemove\w*|TryTakeIfMatches\w*|Commit\w*|Consume\w*|TakeLast\w*)\s*\(",
            RegexOptions.CultureInvariant);
        Assert.True(
            clearMatch.Success,
            $"{relativePath}: после принятой live-доставки persisted-статус должен очищаться через _store.Clear()/TryRemoveIfMatches().");
        Assert.True(
            invokeMatch.Index < clearMatch.Index,
            $"{relativePath}: _store.Clear() не должен вызываться до handler.Invoke.");

        var between = method[invokeMatch.Index..clearMatch.Index];
        var hasGuard = Regex.IsMatch(
            between,
            @"\bif\s*\(|\breturn\b|\bswitch\s*\(|\?",
            RegexOptions.CultureInvariant);
        var hasAcceptanceSignal = Regex.IsMatch(
            between,
            @"\b\w*(?:accept|acknowledg|deliver|handled|consum|applied|received|processed|subscrib)\w*\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        Assert.True(
            hasGuard && hasAcceptanceSignal,
            $"{relativePath}: _store.Clear() вызывается после handler.Invoke без проверки, что доставка принята " +
            "(есть активный подписчик, он не disposed и применил исход). Очистка должна зависеть от признака " +
            "принятия (например, args.Accepted/Handled, выставляемого подписчиком после применения) или раннего return.");
    }

    [Fact]
    public void AndroidUpdateInstallStatusStore_Clear_очищает_только_терминальный_статус()
    {
        const string relativePath = "src/BabyMonitor.Platform.Android/Updates/AndroidUpdateInstallStatusStore.cs";
        var source = ReadSource(relativePath);
        AssertTerminalGuardHelperIsNarrow(source, relativePath);

        var cleanup = ExtractStoreCleanupMethod(source, relativePath);
        var clearMethod = StripCommentsAndStringLiterals(cleanup.Body);
        var removeMatch = Regex.Match(clearMethod, @"Remove\s*\(\s*LastStatusKey\s*\)");
        Assert.True(
            removeMatch.Success,
            $"{relativePath}: {cleanup.Name} должен удалять persisted LastStatusKey только после проверки терминального статуса.");

        var validationMatch = Regex.Match(clearMethod, @"\bEnum\s*\.\s*IsDefined\b");
        Assert.True(
            validationMatch.Success && validationMatch.Index < removeMatch.Index,
            $"{relativePath}: {cleanup.Name} удаляет persisted-статус до проверки Enum.IsDefined — повреждённый статус нельзя стирать.");

        var terminalGuardMatch = Regex.Match(clearMethod, @"\bIsTerminal\s*\(\s*[A-Za-z_]\w*\s*\)");
        Assert.True(
            terminalGuardMatch.Success && terminalGuardMatch.Index < removeMatch.Index,
            $"{relativePath}: {cleanup.Name} удаляет persisted-статус без guard-проверки IsTerminal(...) перед Remove — " +
            "очистка допустима только после подтверждения терминального статуса Succeeded/Cancelled/Failed.");
    }

    [Fact]
    public void AndroidUpdateInstallStatusStore_очистка_удаляет_только_совпавший_снимок_и_валидирует_timestamp()
    {
        const string relativePath = "src/BabyMonitor.Platform.Android/Updates/AndroidUpdateInstallStatusStore.cs";
        var source = ReadSource(relativePath);
        AssertTerminalGuardHelperIsNarrow(source, relativePath);

        var takeMethod = StripCommentsAndStringLiterals(
            ExtractMethodBody(source, "public UpdateInstallStatusSnapshot? TakeLastStatus()", relativePath));
        var takeRemoveMatch = Regex.Match(takeMethod, @"\bRemove\s*\(\s*LastStatusKey\s*\)");
        Assert.True(
            takeRemoveMatch.Success,
            $"{relativePath}: TakeLastStatus должен удалять persisted LastStatusKey после валидации timestamp.");
        var takeTimestampIndex = AssertTimestampValidationBeforeRemoval(takeMethod, "TakeLastStatus", relativePath);
        Assert.True(
            takeTimestampIndex < takeRemoveMatch.Index,
            $"{relativePath}: TakeLastStatus удаляет persisted-статус до валидации timestamp через FromUnixTimeMilliseconds.");

        var cleanup = ExtractStoreCleanupMethod(source, relativePath);
        var cleanupBody = StripCommentsAndStringLiterals(cleanup.Body);

        var expectedStatusParameter = Regex.Match(
            cleanup.Parameters,
            @"\bUpdateInstallStatus\s+(?<name>[A-Za-z_]\w*)",
            RegexOptions.CultureInvariant);
        Assert.True(
            expectedStatusParameter.Success,
            $"{relativePath}: {cleanup.Name} должен принимать ожидаемый статус (UpdateInstallStatus), " +
            "чтобы не стереть изменившийся/чужой persisted-статус.");

        var recordedAtParameter = ExtractRecordedAtParameterName(cleanup.Parameters);
        Assert.False(
            string.IsNullOrEmpty(recordedAtParameter),
            $"{relativePath}: {cleanup.Name} должен принимать ожидаемый recordedAt (DateTimeOffset или unix-ms long), " +
            "чтобы удалять только снимок, совпавший и по статусу, и по времени записи.");

        var lockMatch = Regex.Match(
            cleanupBody,
            @"\block\s*\(\s*PreferencesLock\s*\)",
            RegexOptions.CultureInvariant);
        Assert.True(
            lockMatch.Success,
            $"{relativePath}: {cleanup.Name} должен выполнять очистку под lock (PreferencesLock).");
        var lockOpenBrace = cleanupBody.IndexOf('{', lockMatch.Index);
        Assert.True(lockOpenBrace >= 0, $"{relativePath}: {cleanup.Name}: не найден блок lock (PreferencesLock).");
        var lockBlock = ExtractBlockAt(cleanupBody, lockOpenBrace);

        var removeMatch = Regex.Match(
            lockBlock,
            @"\bRemove\s*\(\s*LastStatusKey\s*\)",
            RegexOptions.CultureInvariant);
        Assert.True(
            removeMatch.Success,
            $"{relativePath}: {cleanup.Name} должен удалять LastStatusKey только внутри блока lock (PreferencesLock).");

        var validationMatch = Regex.Match(lockBlock, @"\bEnum\s*\.\s*IsDefined\b", RegexOptions.CultureInvariant);
        Assert.True(
            validationMatch.Success && validationMatch.Index < removeMatch.Index,
            $"{relativePath}: {cleanup.Name} удаляет persisted-статус до проверки Enum.IsDefined.");

        var terminalGuardMatch = Regex.Match(
            lockBlock,
            @"\bIsTerminal\s*\(\s*[A-Za-z_]\w*\s*\)",
            RegexOptions.CultureInvariant);
        Assert.True(
            terminalGuardMatch.Success && terminalGuardMatch.Index < removeMatch.Index,
            $"{relativePath}: {cleanup.Name} удаляет persisted-статус без guard-проверки IsTerminal(...) перед Remove.");

        var timestampValidationIndex = AssertTimestampValidationBeforeRemoval(lockBlock, cleanup.Name, relativePath);
        Assert.True(
            timestampValidationIndex < removeMatch.Index,
            $"{relativePath}: {cleanup.Name} удаляет persisted-статус до валидации timestamp — " +
            "повреждённый recordedAt нельзя стирать.");

        var guardPrefix = lockBlock[..removeMatch.Index];
        var statusParameterName = expectedStatusParameter.Groups["name"].Value;
        Assert.True(
            ContainsEqualityGuard(guardPrefix, statusParameterName),
            $"{relativePath}: {cleanup.Name} не сверяет persisted-статус с ожидаемым {statusParameterName} перед удалением — " +
            "гонка с сохранением нового статуса может стереть не тот итог установки.");

        Assert.True(
            ContainsEqualityGuard(guardPrefix, recordedAtParameter),
            $"{relativePath}: {cleanup.Name} не сверяет persisted recordedAt с ожидаемым {recordedAtParameter} перед удалением — " +
            "очистка обязана удалять только совпавший снимок.");
    }

    [Fact]
    public void AndroidUpdateInstallStatusStore_Save_TakeLastStatus_Clear_каждый_держат_PreferencesLock()
    {
        const string relativePath = "src/BabyMonitor.Platform.Android/Updates/AndroidUpdateInstallStatusStore.cs";
        var source = ReadSource(relativePath);

        var saveBody = StripCommentsAndStringLiterals(
            ExtractMethodByPattern(
                source,
                @"\b(?:public|internal)\s+void\s+Save\s*\([^)]*\)",
                "Save",
                relativePath));
        var takeBody = StripCommentsAndStringLiterals(
            ExtractMethodByPattern(
                source,
                @"\b(?:public|internal)\s+UpdateInstallStatusSnapshot\?\s+TakeLastStatus\s*\([^)]*\)",
                "TakeLastStatus",
                relativePath));
        var cleanup = ExtractStoreCleanupMethod(source, relativePath);
        var clearBody = StripCommentsAndStringLiterals(cleanup.Body);

        var violations = new List<string>();
        AssertMethodLocksPreferences(saveBody, "Save", violations);
        AssertMethodLocksPreferences(takeBody, "TakeLastStatus", violations);
        AssertMethodLocksPreferences(clearBody, cleanup.Name, violations);

        Assert.True(
            violations.Count == 0,
            $"{relativePath}: Save/TakeLastStatus/Clear обязаны каждый содержать lock (PreferencesLock) в теле метода, " +
            "а не только объявление static lock в файле: " +
            ArchitectureTestSupport.FormatList(violations));
    }

    [Fact]
    public void AndroidUpdateInstallStatusStore_TakeLastStatus_не_очищает_нетерминальный_или_невалидный_статус()
    {
        const string relativePath = "src/BabyMonitor.Platform.Android/Updates/AndroidUpdateInstallStatusStore.cs";
        var source = ReadSource(relativePath);
        AssertTerminalGuardHelperIsNarrow(source, relativePath);

        var takeMethod = ExtractMethodBody(
            source,
            "public UpdateInstallStatusSnapshot? TakeLastStatus()",
            relativePath);
        var removeMatch = Regex.Match(takeMethod, @"Remove\s*\(\s*LastStatusKey\s*\)");
        Assert.True(
            removeMatch.Success,
            $"{relativePath}: TakeLastStatus должен удалять persisted LastStatusKey только после валидации и проверки терминального статуса.");

        var validationMatch = Regex.Match(takeMethod, @"\bEnum\s*\.\s*IsDefined\b");
        Assert.True(
            validationMatch.Success && validationMatch.Index < removeMatch.Index,
            $"{relativePath}: TakeLastStatus удаляет persisted-статус до проверки Enum.IsDefined — " +
            "повреждённый/невалидный статус нельзя безвозвратно стирать до валидации.");

        var terminalGuardMatch = Regex.Match(takeMethod, @"\bIsTerminal\s*\(\s*status\s*\)");
        Assert.True(
            terminalGuardMatch.Success && terminalGuardMatch.Index < removeMatch.Index,
            $"{relativePath}: TakeLastStatus очищает persisted-статус без guard-проверки IsTerminal(status) перед Remove; " +
            "PendingUserAction/Unknown нельзя стирать до подтверждения терминального исхода.");
    }

    [Fact]
    public void AndroidApkUpdateInstaller_сохраняет_APK_при_UnknownSourcesRequired()
    {
        const string relativePath = "src/BabyMonitor.Platform.Android/Updates/AndroidApkUpdateInstaller.cs";
        var source = ReadSource(relativePath);
        var method = ExtractMethodBody(source, "public async Task<Result> InstallAsync(", relativePath);

        var unknownSourcesIndex = method.IndexOf("AppUpdateErrorCodes.UnknownSourcesRequired", StringComparison.Ordinal);
        Assert.True(
            unknownSourcesIndex >= 0,
            $"{relativePath}: InstallAsync должен возвращать AppUpdateErrorCodes.UnknownSourcesRequired.");

        var ifIndex = method.LastIndexOf("if (", unknownSourcesIndex, StringComparison.Ordinal);
        Assert.True(ifIndex >= 0, $"{relativePath}: не найден if ветки UnknownSourcesRequired.");
        var openBrace = method.IndexOf('{', ifIndex);
        Assert.True(
            openBrace >= 0 && openBrace < unknownSourcesIndex,
            $"{relativePath}: не найден блок ветки UnknownSourcesRequired.");
        var branchBlock = ExtractBlockAt(method, openBrace);
        Assert.True(
            branchBlock.Contains("AppUpdateErrorCodes.UnknownSourcesRequired", StringComparison.Ordinal),
            $"{relativePath}: ветка UnknownSourcesRequired не содержит возврат кода ошибки.");

        var keepForRetryMatch = Regex.Match(branchBlock, @"\bkeepForRetry\s*=\s*true\s*;");
        var returnMatch = Regex.Match(
            branchBlock,
            @"\breturn\s+Failure\s*\([^;]*AppUpdateErrorCodes\s*\.\s*UnknownSourcesRequired",
            RegexOptions.Singleline);
        Assert.True(
            returnMatch.Success,
            $"{relativePath}: в ветке UnknownSourcesRequired не найден return Failure(UnknownSourcesRequired).");
        Assert.True(
            keepForRetryMatch.Success && keepForRetryMatch.Index < returnMatch.Index,
            $"{relativePath}: keepForRetry = true должен выставляться до return в ветке UnknownSourcesRequired, " +
            "чтобы APK сохранился для повтора установки.");
        Assert.False(
            Regex.IsMatch(branchBlock, @"TryDeleteFile\s*\("),
            $"{relativePath}: ветка UnknownSourcesRequired не должна удалять APK — пользователь включает разрешение и повторяет установку без повторной загрузки.");

        var finallyMatch = Regex.Match(method, @"\bfinally\b");
        Assert.True(finallyMatch.Success, $"{relativePath}: InstallAsync должен иметь блок finally для очистки APK.");
        var finallyOpenBrace = method.IndexOf('{', finallyMatch.Index);
        Assert.True(finallyOpenBrace >= 0, $"{relativePath}: не найден блок finally.");
        var finallyBlock = ExtractBlockAt(method, finallyOpenBrace);

        var guardMatch = Regex.Match(finallyBlock, @"if\s*\(\s*!\s*keepForRetry\s*\)");
        Assert.True(
            guardMatch.Success,
            $"{relativePath}: finally должен удалять APK только под guard-условием if (!keepForRetry).");
        var guardOpenBrace = finallyBlock.IndexOf('{', guardMatch.Index);
        Assert.True(guardOpenBrace >= 0, $"{relativePath}: не найден блок if (!keepForRetry) в finally.");
        var guardedBlock = ExtractBlockAt(finallyBlock, guardOpenBrace);
        var deleteMatches = Regex.Matches(finallyBlock, @"TryDeleteFile\s*\(");
        Assert.True(
            deleteMatches.Count > 0,
            $"{relativePath}: finally должен удалять APK через TryDeleteFile под !keepForRetry.");
        foreach (Match deleteMatch in deleteMatches)
        {
            Assert.True(
                deleteMatch.Index >= guardOpenBrace
                && deleteMatch.Index < guardOpenBrace + guardedBlock.Length,
                $"{relativePath}: TryDeleteFile в finally должен находиться под !keepForRetry, а не удалять APK безусловно.");
        }
    }

    [Fact]
    public void UpdateViewModel_сбрасывает_installOutcomeApplied_в_SetDownloading_под_одним_lock()
    {
        const string relativePath = "src/BabyMonitor.App/Presentation/UpdateViewModel.cs";
        var source = ReadSource(relativePath);
        var downloadMethod = ExtractMethodBody(source, "public async Task DownloadAndInstallAsync(", relativePath);
        var setDownloading = ExtractMethodBody(source, "private void SetDownloading(", relativePath);

        var separateReset = Regex.IsMatch(downloadMethod, @"_installOutcomeApplied\s*=\s*false");
        var lockIndex = setDownloading.IndexOf("lock (_sync)", StringComparison.Ordinal);
        var resetInsideLock = false;
        var downloadingInsideLock = false;
        if (lockIndex >= 0)
        {
            var openBrace = setDownloading.IndexOf('{', lockIndex);
            if (openBrace >= 0)
            {
                var lockBlock = ExtractBlockAt(setDownloading, openBrace);
                resetInsideLock = Regex.IsMatch(lockBlock, @"_installOutcomeApplied\s*=\s*false");
                downloadingInsideLock = lockBlock.Contains("UpdateScreenStatus.Downloading", StringComparison.Ordinal);
            }
        }

        var atomicInDownload =
            Regex.IsMatch(
                downloadMethod,
                @"lock\s*\(\s*_sync\s*\)\s*\{[^{}]*?_installOutcomeApplied\s*=\s*false[^{}]*?UpdateScreenStatus\.Downloading",
                RegexOptions.Singleline);

        Assert.True(
            (resetInsideLock && downloadingInsideLock && !separateReset) || atomicInDownload,
            $"{relativePath}: сброс _installOutcomeApplied и SetDownloading (статус Downloading) должны выполняться " +
            "под одним lock (_sync), без отдельного lock перед SetDownloading — иначе live-исход установки гоняется с новым циклом.");
    }

    [Fact]
    public void UpdateViewModel_CheckAsync_переводит_неожиданное_исключение_в_Failed()
    {
        AssertViewModelCatchesUnexpectedExceptionAsFailed("public async Task CheckAsync(", "CheckAsync");
    }

    [Fact]
    public void UpdateViewModel_DownloadAndInstallAsync_переводит_неожиданное_исключение_в_Failed()
    {
        AssertViewModelCatchesUnexpectedExceptionAsFailed("public async Task DownloadAndInstallAsync(", "DownloadAndInstallAsync");
    }

    [Fact]
    public void UpdateViewModel_SetChecking_и_SetDownloading_входят_в_try_finally()
    {
        const string relativePath = "src/BabyMonitor.App/Presentation/UpdateViewModel.cs";
        var source = ReadSource(relativePath);
        var checkMethod = ExtractMethodBody(source, "public async Task CheckAsync(", relativePath);
        var downloadMethod = ExtractMethodBody(source, "public async Task DownloadAndInstallAsync(", relativePath);

        AssertSetupInsideTryFinally(checkMethod, "SetChecking", relativePath, "CheckAsync");
        AssertSetupInsideTryFinally(downloadMethod, "SetDownloading", relativePath, "DownloadAndInstallAsync");
    }

    [Fact]
    public void UpdateInstallResultReceiver_OnReceive_перехватывает_неожиданные_исключения_и_публикует_Failed()
    {
        const string relativePath = "src/BabyMonitor.Platform.Android/Updates/UpdateInstallResultReceiver.cs";
        var source = ReadSource(relativePath);
        var receiveMethod = ExtractMethodBody(source, "public override void OnReceive(", relativePath);

        Assert.True(
            Regex.IsMatch(receiveMethod, @"\btry\b"),
            $"{relativePath}: OnReceive должен оборачивать обработку intent в try/catch.");

        var catchMatch = Regex.Match(receiveMethod, @"catch\s*\(\s*Exception\b");
        Assert.True(
            catchMatch.Success,
            $"{relativePath}: OnReceive не перехватывает неожиданное Exception — сбой BroadcastReceiver теряет статус установки.");

        var openBrace = receiveMethod.IndexOf('{', catchMatch.Index);
        Assert.True(openBrace >= 0, $"{relativePath}: catch (Exception) без тела.");
        var catchBlock = ExtractBlockAt(receiveMethod, openBrace);

        Assert.True(
            catchBlock.Contains("UpdateInstallStatus.Failed", StringComparison.Ordinal),
            $"{relativePath}: catch (Exception) должен публиковать/сохранять UpdateInstallStatus.Failed.");
        Assert.True(
            Regex.IsMatch(catchBlock, @"\b(?:Publish|Save)\w*\s*\("),
            $"{relativePath}: catch (Exception) должен сохранить Failed в store и/или опубликовать его через notifier.");
    }

    [Fact]
    public void UpdateInstallResultReceiver_не_перезаписывает_сохранённый_статус_на_Failed()
    {
        const string relativePath = "src/BabyMonitor.Platform.Android/Updates/UpdateInstallResultReceiver.cs";
        var source = ReadSource(relativePath);
        var publishMethod = ExtractMethodBodyByPattern(
            source,
            @"(?:private|internal|public)\s+static\s+(?:void|bool)\s+Publish\s*\([^)]*\)",
            "Publish",
            relativePath);

        var saveIndex = publishMethod.IndexOf(".Save(", StringComparison.Ordinal);
        var notifierMatch = Regex.Match(publishMethod, @"UpdateInstallStatusNotifier\s*\.\s*Publish\s*\(");
        Assert.True(
            saveIndex >= 0,
            $"{relativePath}: Publish должен сохранять статус в AndroidUpdateInstallStatusStore.");
        Assert.True(
            notifierMatch.Success,
            $"{relativePath}: Publish должен уведомлять UpdateInstallStatusNotifier.");
        Assert.True(
            saveIndex < notifierMatch.Index,
            $"{relativePath}: Publish должен сначала успешно сохранить статус, затем уведомлять подписчиков.");

        var notifierIsolated = TryFindEnclosingTryCatch(
            publishMethod,
            notifierMatch.Index,
            out var tryBlock,
            out var catchBlock)
            && !tryBlock.Contains(".Save(", StringComparison.Ordinal)
            && !Regex.IsMatch(catchBlock, @"\bthrow\b");

        Assert.True(
            notifierIsolated,
            $"{relativePath}: UpdateInstallStatusNotifier.Publish (подписчик/очистка) должен быть изолирован " +
            "собственным try/catch после Save; иначе исключение после успешного Save(Succeeded) попадает в " +
            "OnReceive catch и перезаписывает статус на Failed.");
    }

    [Fact]
    public void UpdateInstallResultReceiver_использует_GoAsync_вместо_синхронного_Commit_на_main_thread()
    {
        const string relativePath = "src/BabyMonitor.Platform.Android/Updates/UpdateInstallResultReceiver.cs";
        var source = ReadSource(relativePath);
        var receiveMethod = ExtractMethodBody(source, "public override void OnReceive(", relativePath);

        var goAsyncMatch = Regex.Match(receiveMethod, @"\bGoAsync\s*\(\s*\)");
        Assert.True(
            goAsyncMatch.Success,
            $"{relativePath}: OnReceive должен вызвать GoAsync(), чтобы синхронный Save/Commit не блокировал main thread.");

        var backgroundMatch = Regex.Match(
            receiveMethod,
            @"\bTask\s*\.\s*Run\s*\(|\bTask\s*\.\s*Factory\s*\.\s*StartNew\s*\(|\bThreadPool\s*\.\s*QueueUserWorkItem\s*\(");
        Assert.True(
            backgroundMatch.Success,
            $"{relativePath}: сохранение статуса и Publish должны выполняться в фоне (Task.Run/ThreadPool), а не синхронно в OnReceive.");

        var publishMatch = Regex.Match(receiveMethod, @"\bPublish\s*\(\s*context\b");
        Assert.True(publishMatch.Success, $"{relativePath}: OnReceive должен публиковать статус установки.");
        Assert.True(
            backgroundMatch.Index < publishMatch.Index,
            $"{relativePath}: Publish должен вызываться внутри фоновой операции после GoAsync/Task.Run.");

        Assert.True(
            Regex.IsMatch(receiveMethod, @"\bFinish\s*\(\s*\)"),
            $"{relativePath}: PendingResult от GoAsync должен завершаться вызовом Finish().");
    }

    private static void AssertViewModelCatchesUnexpectedExceptionAsFailed(string signature, string methodName)
    {
        const string relativePath = "src/BabyMonitor.App/Presentation/UpdateViewModel.cs";
        var source = ReadSource(relativePath);
        var method = ExtractMethodBody(source, signature, relativePath);

        var catchMatch = Regex.Match(method, @"catch\s*\(\s*(?:System\.)?Exception\b");
        Assert.True(
            catchMatch.Success,
            $"{relativePath}: {methodName} не перехватывает неожиданное Exception — статус остаётся Checking/Downloading, а исключение всплывает из Task.");

        var openBrace = method.IndexOf('{', catchMatch.Index);
        Assert.True(openBrace >= 0, $"{relativePath}: {methodName}: catch (Exception) без тела.");
        var header = method[catchMatch.Index..openBrace];
        var catchHeaderMatch = Regex.Match(
            header,
            @"^catch\s*\(\s*(?:System\.)?Exception\s+(?<exception>[A-Za-z_][A-Za-z0-9_]*)\s*\)\s*when\s*\(");
        Assert.True(
            catchHeaderMatch.Success,
            $"{relativePath}: {methodName}: catch (Exception) должен иметь именованную переменную и when-фильтр, исключающий OutOfMemoryException.");
        Assert.True(
            ExcludesOutOfMemoryException(header),
            $"{relativePath}: {methodName}: catch (Exception) не должен ловить OutOfMemoryException — добавьте when-фильтр.");

        var catchBlock = ExtractBlockAt(method, openBrace);
        Assert.True(
            catchBlock.Contains("SetFailed(", StringComparison.Ordinal),
            $"{relativePath}: {methodName}: catch (Exception) не переводит ошибку в Failed через SetFailed — статус остаётся Checking/Downloading.");

        var exceptionName = catchHeaderMatch.Groups["exception"].Value;
        Assert.True(
            Regex.IsMatch(
                catchBlock,
                $@"\b{Regex.Escape(exceptionName)}\s*\.\s*GetType\s*\(\s*\)\s*\.\s*Name\b"),
            $"{relativePath}: {methodName}: catch (Exception) должен логировать только безопасный тип исключения (GetType().Name).");
        Assert.True(
            Regex.IsMatch(
                catchBlock,
                @"\b(?:[A-Za-z_][A-Za-z0-9_]*\s*\.\s*)*(?:Log|Logger|Warn|Trace|Debug|Console|Write)[A-Za-z0-9_]*\s*\("),
            $"{relativePath}: {methodName}: catch (Exception) должен логировать тип исключения безопасным вызовом логгера.");
    }

    private static void AssertSetupInsideTryFinally(
        string methodBody,
        string setupCall,
        string relativePath,
        string methodName)
    {
        var callMatch = Regex.Match(methodBody, $@"\b{Regex.Escape(setupCall)}\s*\(\s*\)");
        Assert.True(callMatch.Success, $"{relativePath}: {methodName}: не найден вызов {setupCall}().");
        var found = TryFindEnclosingTryWithFinally(methodBody, callMatch.Index, out var finallyBlock);
        Assert.True(
            found,
            $"{relativePath}: {methodName}: {setupCall}() должен находиться внутри try/finally, " +
            "иначе исключение подписчика оставит _busy=1.");
        Assert.True(
            finallyBlock.Contains("EndOperation()", StringComparison.Ordinal),
            $"{relativePath}: {methodName}: finally должен вызывать EndOperation() для сброса _busy.");
    }

    private static bool TryFindEnclosingTryWithFinally(
        string methodBody,
        int targetIndex,
        out string finallyBlock)
    {
        finallyBlock = string.Empty;
        foreach (Match tryMatch in Regex.Matches(methodBody, @"\btry\b"))
        {
            var openBrace = methodBody.IndexOf('{', tryMatch.Index + tryMatch.Length);
            if (openBrace < 0 || openBrace > targetIndex)
            {
                continue;
            }

            var tryBlock = ExtractBlockAt(methodBody, openBrace);
            if (targetIndex < openBrace || targetIndex >= openBrace + tryBlock.Length)
            {
                continue;
            }

            var position = openBrace + tryBlock.Length;
            while (position < methodBody.Length)
            {
                var rest = methodBody[position..];
                var clause = Regex.Match(rest, @"^\s*(?<keyword>catch|finally)\b");
                if (!clause.Success)
                {
                    break;
                }

                var clauseStart = position + clause.Index;
                var keyword = clause.Groups["keyword"].Value;
                if (string.Equals(keyword, "finally", StringComparison.Ordinal))
                {
                    var finallyOpenBrace = methodBody.IndexOf('{', clauseStart + clause.Length);
                    if (finallyOpenBrace < 0)
                    {
                        break;
                    }

                    finallyBlock = ExtractBlockAt(methodBody, finallyOpenBrace);
                    return true;
                }

                var catchOpenBrace = methodBody.IndexOf('{', clauseStart + clause.Length);
                if (catchOpenBrace < 0)
                {
                    break;
                }

                var catchBlock = ExtractBlockAt(methodBody, catchOpenBrace);
                position = catchOpenBrace + catchBlock.Length;
            }
        }

        return false;
    }

    private static bool TryFindEnclosingTryCatch(
        string methodBody,
        int targetIndex,
        out string tryBlock,
        out string catchBlock)
    {
        tryBlock = string.Empty;
        catchBlock = string.Empty;
        foreach (Match tryMatch in Regex.Matches(methodBody, @"\btry\b"))
        {
            var openBrace = methodBody.IndexOf('{', tryMatch.Index + tryMatch.Length);
            if (openBrace < 0 || openBrace > targetIndex)
            {
                continue;
            }

            var block = ExtractBlockAt(methodBody, openBrace);
            if (targetIndex < openBrace || targetIndex >= openBrace + block.Length)
            {
                continue;
            }

            var position = openBrace + block.Length;
            var rest = methodBody[position..];
            var catchStart = Regex.Match(rest, @"^\s*catch\b");
            if (!catchStart.Success)
            {
                continue;
            }

            var catchOpenBrace = methodBody.IndexOf('{', position + catchStart.Index + catchStart.Length);
            if (catchOpenBrace < 0)
            {
                continue;
            }

            tryBlock = block;
            catchBlock = ExtractBlockAt(methodBody, catchOpenBrace);
            return true;
        }

        return false;
    }

    private static void AssertTerminalGuardHelperIsNarrow(string source, string relativePath)
    {
        var arrowMatch = Regex.Match(
            source,
            @"private\s+static\s+bool\s+IsTerminal\s*\([^)]*\)\s*=>");
        string isTerminalBody;
        if (arrowMatch.Success)
        {
            var semicolon = source.IndexOf(';', arrowMatch.Index + arrowMatch.Length);
            Assert.True(semicolon >= 0, $"{relativePath}: не найдено завершение выражения IsTerminal.");
            isTerminalBody = source[(arrowMatch.Index + arrowMatch.Length)..semicolon];
        }
        else
        {
            var blockMatch = Regex.Match(
                source,
                @"private\s+static\s+bool\s+IsTerminal\s*\([^)]*\)\s*\{");
            Assert.True(
                blockMatch.Success,
                $"{relativePath}: не найден helper IsTerminal для терминальных статусов.");
            var openBrace = blockMatch.Index + blockMatch.Length - 1;
            Assert.True(
                openBrace >= 0 && openBrace < source.Length && source[openBrace] == '{',
                $"{relativePath}: не найдено тело IsTerminal.");
            isTerminalBody = ExtractBlockAt(source, openBrace);
        }

        Assert.True(
            Regex.IsMatch(isTerminalBody, TerminalGuardPattern),
            $"{relativePath}: IsTerminal должен проверять только UpdateInstallStatus.Succeeded/Cancelled/Failed.");
        Assert.True(
            Regex.IsMatch(isTerminalBody, @"UpdateInstallStatus\s*\.\s*Succeeded\b"),
            $"{relativePath}: IsTerminal не содержит UpdateInstallStatus.Succeeded.");
        Assert.True(
            Regex.IsMatch(isTerminalBody, @"UpdateInstallStatus\s*\.\s*Cancelled\b"),
            $"{relativePath}: IsTerminal не содержит UpdateInstallStatus.Cancelled.");
        Assert.True(
            Regex.IsMatch(isTerminalBody, @"UpdateInstallStatus\s*\.\s*Failed\b"),
            $"{relativePath}: IsTerminal не содержит UpdateInstallStatus.Failed.");
        Assert.False(
            Regex.IsMatch(isTerminalBody, @"UpdateInstallStatus\s*\.\s*(?:PendingUserAction|Unknown)\b"),
            $"{relativePath}: терминальный guard не должен считать PendingUserAction/Unknown терминальными.");
    }

    private static bool ExcludesOutOfMemoryException(string header)
    {
        var conditionMatch = Regex.Match(
            header,
            @"\bwhen\s*\((?<condition>.*)\)\s*$",
            RegexOptions.Singleline);
        if (!conditionMatch.Success)
        {
            return false;
        }

        var condition = conditionMatch.Groups["condition"].Value;
        return Regex.IsMatch(condition, @"\bis\s+not\s+(?:System\.)?OutOfMemoryException\b")
            || Regex.IsMatch(condition, @"!=\s*typeof\s*\(\s*(?:System\.)?OutOfMemoryException\s*\)")
            || Regex.IsMatch(
                condition,
                @"!\s*\(\s*[A-Za-z_][A-Za-z0-9_]*\s+is\s+(?:System\.)?OutOfMemoryException\s*\)");
    }

    private static string ExtractMethodBodyByPattern(
        string source,
        string pattern,
        string methodLabel,
        string fileLabel)
    {
        var match = Regex.Match(source, pattern, RegexOptions.CultureInvariant);
        Assert.True(match.Success, $"{fileLabel}: не найден метод «{methodLabel}».");
        var openBrace = source.IndexOf('{', match.Index + match.Length);
        Assert.True(openBrace >= 0, $"{fileLabel}: не найдено тело метода «{methodLabel}».");
        return ExtractBlockAt(source, openBrace);
    }

    private static string ExtractMethodByPattern(
        string source,
        string pattern,
        string methodLabel,
        string fileLabel) =>
        ExtractMethodBodyByPattern(source, pattern, methodLabel, fileLabel);

    private static (string Name, string Parameters, string Body) ExtractStoreCleanupMethod(
        string source,
        string relativePath)
    {
        var match = StoreCleanupMethodPattern.Match(source);
        Assert.True(
            match.Success,
            $"{relativePath}: не найден метод очистки persisted-статуса (Clear/TryRemoveIfMatches/TryTakeIfMatches).");
        var openBrace = source.IndexOf('{', match.Index + match.Length);
        Assert.True(
            openBrace >= 0,
            $"{relativePath}: не найдено тело метода очистки {match.Groups["name"].Value}.");
        return (
            match.Groups["name"].Value,
            match.Groups["parameters"].Value,
            ExtractBlockAt(source, openBrace));
    }

    private static string ExtractRecordedAtParameterName(string parameters)
    {
        var dateTimeMatch = Regex.Match(
            parameters,
            @"\bDateTimeOffset\s+(?<name>[A-Za-z_]\w*)",
            RegexOptions.CultureInvariant);
        if (dateTimeMatch.Success)
        {
            return dateTimeMatch.Groups["name"].Value;
        }

        var unixMatch = Regex.Match(
            parameters,
            @"\blong\s+(?<name>[A-Za-z_]\w*(?:At|Timestamp|Unix)\w*)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return unixMatch.Success ? unixMatch.Groups["name"].Value : string.Empty;
    }

    private static int AssertTimestampValidationBeforeRemoval(
        string code,
        string methodName,
        string relativePath)
    {
        var fromUnixMatch = Regex.Match(
            code,
            @"\bDateTimeOffset\s*\.\s*FromUnixTimeMilliseconds\s*\(",
            RegexOptions.CultureInvariant);
        Assert.True(
            fromUnixMatch.Success,
            $"{relativePath}: {methodName} должен валидировать timestamp тем же try DateTimeOffset.FromUnixTimeMilliseconds, что и TakeLastStatus.");

        Match? enclosingTry = null;
        foreach (Match tryMatch in Regex.Matches(code, @"\btry\b", RegexOptions.CultureInvariant))
        {
            var openBrace = code.IndexOf('{', tryMatch.Index + tryMatch.Length);
            if (openBrace < 0)
            {
                continue;
            }

            var tryBlock = ExtractBlockAt(code, openBrace);
            if (fromUnixMatch.Index > openBrace && fromUnixMatch.Index < openBrace + tryBlock.Length)
            {
                enclosingTry = tryMatch;
                break;
            }
        }

        Assert.True(
            enclosingTry is not null,
            $"{relativePath}: {methodName}: вызов DateTimeOffset.FromUnixTimeMilliseconds не обёрнут в try/catch.");

        var tryBrace = code.IndexOf('{', enclosingTry!.Index + enclosingTry.Length);
        var bodyBlock = ExtractBlockAt(code, tryBrace);
        var catchHeader = Regex.Match(
            code[(tryBrace + bodyBlock.Length)..],
            @"^\s*catch\s*\(\s*(?<type>[^)]*)\)",
            RegexOptions.CultureInvariant);
        Assert.True(
            catchHeader.Success,
            $"{relativePath}: {methodName}: после try с FromUnixTimeMilliseconds не найден catch.");
        Assert.True(
            catchHeader.Groups["type"].Value.Contains("ArgumentOutOfRangeException", StringComparison.Ordinal),
            $"{relativePath}: {methodName}: catch после FromUnixTimeMilliseconds должен ловить ArgumentOutOfRangeException, как TakeLastStatus.");

        return fromUnixMatch.Index;
    }

    private static bool ContainsEqualityGuard(string code, string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
        {
            return false;
        }

        var escaped = Regex.Escape(identifier);
        return Regex.IsMatch(
                code,
                $@"(?:==|!=)\s*(?:\([^)]*\)\s*)?[^;{{}}]*\b{escaped}\b|\b{escaped}\b[^;{{}}]*(?:==|!=)",
                RegexOptions.Singleline | RegexOptions.CultureInvariant)
            || Regex.IsMatch(
                code,
                $@"\bEquals\s*\([^;{{}}]*\b{escaped}\b",
                RegexOptions.Singleline | RegexOptions.CultureInvariant)
            || Regex.IsMatch(
                code,
                $@"\b{escaped}\b\s*\.\s*Equals\s*\(",
                RegexOptions.CultureInvariant);
    }

    private static void AssertMethodLocksPreferences(
        string methodBody,
        string methodName,
        List<string> violations)
    {
        var lockMatch = Regex.Match(
            methodBody,
            @"\block\s*\(\s*PreferencesLock\s*\)",
            RegexOptions.CultureInvariant);
        if (!lockMatch.Success)
        {
            violations.Add($"{methodName}: нет lock (PreferencesLock) внутри тела метода");
            return;
        }

        var openBrace = methodBody.IndexOf('{', lockMatch.Index);
        if (openBrace < 0)
        {
            violations.Add($"{methodName}: lock (PreferencesLock) без блока");
        }
    }

    private static string StripCommentsAndStringLiterals(string source)
    {
        var buffer = source.ToCharArray();
        var index = 0;
        while (index < buffer.Length)
        {
            var character = buffer[index];
            if (character == '/' && index + 1 < buffer.Length && buffer[index + 1] == '/')
            {
                while (index < buffer.Length && buffer[index] != '\n' && buffer[index] != '\r')
                {
                    buffer[index] = ' ';
                    index++;
                }

                continue;
            }

            if (character == '/' && index + 1 < buffer.Length && buffer[index + 1] == '*')
            {
                buffer[index] = ' ';
                buffer[index + 1] = ' ';
                index += 2;
                while (index < buffer.Length)
                {
                    if (buffer[index] == '*' && index + 1 < buffer.Length && buffer[index + 1] == '/')
                    {
                        buffer[index] = ' ';
                        buffer[index + 1] = ' ';
                        index += 2;
                        break;
                    }

                    if (buffer[index] != '\r' && buffer[index] != '\n')
                    {
                        buffer[index] = ' ';
                    }

                    index++;
                }

                continue;
            }

            if (character == '"' || character == '\'')
            {
                var quote = character;
                var verbatim = quote == '"' && index > 0 && buffer[index - 1] == '@';
                buffer[index] = ' ';
                index++;
                while (index < buffer.Length)
                {
                    var current = buffer[index];
                    if (!verbatim && current == '\\')
                    {
                        buffer[index] = ' ';
                        if (index + 1 < buffer.Length
                            && buffer[index + 1] != '\r'
                            && buffer[index + 1] != '\n')
                        {
                            buffer[index + 1] = ' ';
                        }

                        index += 2;
                        continue;
                    }

                    if (current == quote)
                    {
                        if (verbatim && index + 1 < buffer.Length && buffer[index + 1] == quote)
                        {
                            buffer[index] = ' ';
                            buffer[index + 1] = ' ';
                            index += 2;
                            continue;
                        }

                        buffer[index] = ' ';
                        index++;
                        break;
                    }

                    if (current == '\r' || current == '\n')
                    {
                        break;
                    }

                    buffer[index] = ' ';
                    index++;
                }

                continue;
            }

            index++;
        }

        return new string(buffer);
    }

    private static string ReadSource(string relativePath) =>
        File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(relativePath), Encoding.UTF8);

    private static string StripComments(string source) =>
        string.Join(
            '\n',
            source.Split('\n').Select(line =>
            {
                var trimmed = line.TrimStart();
                return trimmed.StartsWith("//", StringComparison.Ordinal)
                    || trimmed.StartsWith("*", StringComparison.Ordinal)
                    || trimmed.StartsWith("/*", StringComparison.Ordinal)
                    ? string.Empty
                    : line;
            }));

    private static string ExtractMethodBody(string source, string signature, string fileLabel)
    {
        var signatureIndex = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(signatureIndex >= 0, $"{fileLabel}: не найден метод «{signature}».");
        var openBrace = source.IndexOf('{', signatureIndex + signature.Length);
        Assert.True(openBrace >= 0, $"{fileLabel}: не найдено тело метода «{signature}».");
        return ExtractBlockAt(source, openBrace);
    }

    private static string ExtractBlockAt(string source, int openBrace)
    {
        Assert.True(
            openBrace >= 0 && openBrace < source.Length && source[openBrace] == '{',
            "Ожидалась открывающая фигурная скобка блока.");
        var depth = 0;
        for (var index = openBrace; index < source.Length; index++)
        {
            var character = source[index];
            if (character == '"')
            {
                index = SkipQuotedLiteral(source, index, '"');
                continue;
            }

            if (character == '\'')
            {
                index = SkipQuotedLiteral(source, index, '\'');
                continue;
            }

            if (character == '/' && index + 1 < source.Length)
            {
                if (source[index + 1] == '/')
                {
                    var newline = source.IndexOf('\n', index + 2);
                    index = newline < 0 ? source.Length - 1 : newline;
                    continue;
                }

                if (source[index + 1] == '*')
                {
                    var end = source.IndexOf("*/", index + 2, StringComparison.Ordinal);
                    index = end < 0 ? source.Length - 1 : end + 1;
                    continue;
                }
            }

            if (character == '{')
            {
                depth++;
            }
            else if (character == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return source.Substring(openBrace, index - openBrace + 1);
                }
            }
        }

        throw new InvalidOperationException("Не найден закрывающий символ блока.");
    }

    private static int SkipQuotedLiteral(string source, int quoteIndex, char quote)
    {
        for (var index = quoteIndex + 1; index < source.Length; index++)
        {
            if (source[index] == '\\')
            {
                index++;
                continue;
            }

            if (source[index] == quote)
            {
                return index;
            }
        }

        return source.Length - 1;
    }
}
