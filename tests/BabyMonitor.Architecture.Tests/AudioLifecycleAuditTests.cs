using System.Text;
using System.Text.RegularExpressions;

namespace BabyMonitor.Architecture.Tests;

/// <summary>
/// Source-guard аудита v0.7.3, зона C (#3, #16): отложенное освобождение native/CTS после
/// таймаута StopCoreAsync без ожидания loop внутри _stopTask, наблюдение фонового loop,
/// сохранение задачи отложенной очистки и ограниченное ожидание в DisposeAsync (Low-2),
/// синхронизация audio focus/EndAttention и ducking под общим gate, освобождение
/// AudioFocusRequestClass.
/// </summary>
public sealed class AudioLifecycleAuditTests
{
    private const string CaptureSessionPath = "src/BabyMonitor.Platform.Android/Audio/AndroidAudioCaptureSession.cs";
    private const string PlaybackSessionPath = "src/BabyMonitor.Platform.Android/Audio/AndroidAudioPlaybackSession.cs";
    private const string CaptureReleaseHelper = "ReleaseNativeResources";
    private const string PlaybackReleaseHelper = "ReleaseSessionResources";
    private const string DeferredReleaseHelper = "ReleaseAfterLoopAsync";

    private static readonly Regex CaptureCleanupCall = new(
        @"(?:\bReleaseNativeResources\s*\(|_record\s*\.\s*(?:Release|Dispose)\s*\(|_stopCancellation\s*\.\s*Dispose\s*\()",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex PlaybackCleanupCall = new(
        @"(?:\bReleaseSessionResources\s*\(|\bReleaseTrack\s*\(|\bAbandonAudioFocus(?:Locked)?\s*\(|_focusListener\s*\.\s*Dispose\s*\(|_stopCancellation\s*\.\s*Dispose\s*\(|_focusState\s*\.\s*Reset\s*\()",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex AudioFocusReleaseCall = new(
        @"(?:\b(?:AbandonAudioFocusLocked|AbandonAudioFocus|AbandonFocusRequest|SafeDisposeFocusRequest)\s*\(|\b\w*(?:Abandon|Release|Dispose)\w*\s*\(|_focusRequest\s*\??\.\s*(?:Dispose|Release)\s*\()",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ExitPattern = new(
        @"\b(?:return|throw)\b",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex MethodDeclarationPattern = new(
        @"\b(?:private|protected|internal|public)\s+(?:static\s+)?(?:async\s+)?[\w<>?,\[\].]+\s+(\w+)\s*\([^;{}]*\)\s*(?:where\s+[^{]+)?\{",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public void AndroidAudioCaptureSession_таймаут_StopCoreAsync_не_освобождает_ресурсы_до_завершения_read_loop()
    {
        var code = ReadCode(CaptureSessionPath);
        AssertTimeoutStopCoreContract(
            code,
            "StopCoreAsync",
            "_readLoop",
            CaptureReleaseHelper,
            CaptureCleanupCall,
            "AndroidAudioCaptureSession");
    }

    [Fact]
    public void AndroidAudioCaptureSession_отложенное_освобождение_ждёт_завершения_read_loop_и_наблюдает_ошибки()
    {
        var code = ReadCode(CaptureSessionPath);
        AssertDeferredCleanupContract(
            code,
            "_readLoop",
            CaptureReleaseHelper,
            CaptureCleanupCall,
            "AndroidAudioCaptureSession");
    }

    [Fact]
    public void AndroidAudioCaptureSession_DisposeAsync_и_StopAsync_ожидают_задачу_очистки()
    {
        AssertStopAndDisposeAwaitCleanup(ReadCode(CaptureSessionPath), "AndroidAudioCaptureSession");
    }

    [Fact]
    public void AndroidAudioCaptureSession_отложенная_очистка_сохраняется_в_поле_а_не_отбрасывается()
    {
        var violations = ValidateDeferredReleaseStoredInField(
            ReadCode(CaptureSessionPath),
            "StopCoreAsync",
            "AndroidAudioCaptureSession");
        AssertNoViolations(
            violations,
            "AndroidAudioCaptureSession.StopCoreAsync: после TimeoutException задача ReleaseAfterLoopAsync должна сохраняться в Task-поле класса (например, _deferredRelease), а не отбрасываться через '_ = ...'.");
    }

    [Fact]
    public void AndroidAudioCaptureSession_DisposeAsync_ограниченно_дожидается_отложенной_очистки_с_логом_таймаута()
    {
        var violations = ValidateDisposeBoundedDeferredRelease(
            ReadCode(CaptureSessionPath),
            "StopCoreAsync",
            "AndroidAudioCaptureSession");
        AssertNoViolations(
            violations,
            "AndroidAudioCaptureSession.DisposeAsync: должен после await GetStopTask() ограниченно (WaitAsync с StopTimeout/таймаутом) дождаться сохранённой задачи отложенной очистки и логировать TimeoutException.");
    }

    [Fact]
    public void AndroidAudioCaptureSession_StopAsync_не_ждёт_отложенную_очистку_без_ограничения()
    {
        var violations = ValidateStopAsyncBounded(
            ReadCode(CaptureSessionPath),
            "StopCoreAsync",
            "AndroidAudioCaptureSession");
        AssertNoViolations(
            violations,
            "AndroidAudioCaptureSession.StopAsync: должен оставаться bounded (GetStopTask().WaitAsync(cancellationToken)) и не ожидать задачу отложенной очистки/unbounded loop после таймаута.");
    }

    [Fact]
    public void AndroidAudioPlaybackSession_таймаут_StopCoreAsync_не_освобождает_AudioTrack_focus_listener_и_CTS_до_завершения_write_loop()
    {
        var code = ReadCode(PlaybackSessionPath);
        AssertTimeoutStopCoreContract(
            code,
            "StopCoreAsync",
            "_writerLoop",
            PlaybackReleaseHelper,
            PlaybackCleanupCall,
            "AndroidAudioPlaybackSession");
    }

    [Fact]
    public void AndroidAudioPlaybackSession_отложенное_освобождение_ждёт_завершения_write_loop_и_наблюдает_ошибки()
    {
        var code = ReadCode(PlaybackSessionPath);
        AssertDeferredCleanupContract(
            code,
            "_writerLoop",
            PlaybackReleaseHelper,
            PlaybackCleanupCall,
            "AndroidAudioPlaybackSession");
    }

    [Fact]
    public void AndroidAudioPlaybackSession_DisposeAsync_и_StopAsync_ожидают_задачу_очистки()
    {
        AssertStopAndDisposeAwaitCleanup(ReadCode(PlaybackSessionPath), "AndroidAudioPlaybackSession");
    }

    [Fact]
    public void AndroidAudioPlaybackSession_отложенная_очистка_сохраняется_в_поле_а_не_отбрасывается()
    {
        var violations = ValidateDeferredReleaseStoredInField(
            ReadCode(PlaybackSessionPath),
            "StopCoreAsync",
            "AndroidAudioPlaybackSession");
        AssertNoViolations(
            violations,
            "AndroidAudioPlaybackSession.StopCoreAsync: после TimeoutException задача ReleaseAfterLoopAsync должна сохраняться в Task-поле класса (например, _deferredRelease), а не отбрасываться через '_ = ...'.");
    }

    [Fact]
    public void AndroidAudioPlaybackSession_DisposeAsync_ограниченно_дожидается_отложенной_очистки_с_логом_таймаута()
    {
        var violations = ValidateDisposeBoundedDeferredRelease(
            ReadCode(PlaybackSessionPath),
            "StopCoreAsync",
            "AndroidAudioPlaybackSession");
        AssertNoViolations(
            violations,
            "AndroidAudioPlaybackSession.DisposeAsync: должен после await GetStopTask() ограниченно (WaitAsync с StopTimeout/таймаутом) дождаться сохранённой задачи отложенной очистки и логировать TimeoutException.");
    }

    [Fact]
    public void AndroidAudioPlaybackSession_StopAsync_не_ждёт_отложенную_очистку_без_ограничения()
    {
        var violations = ValidateStopAsyncBounded(
            ReadCode(PlaybackSessionPath),
            "StopCoreAsync",
            "AndroidAudioPlaybackSession");
        AssertNoViolations(
            violations,
            "AndroidAudioPlaybackSession.StopAsync: должен оставаться bounded (GetStopTask().WaitAsync(cancellationToken)) и не ожидать задачу отложенной очистки/unbounded loop после таймаута.");
    }

    [Fact]
    public void SetAttention_false_синхронизирует_duckApplied_при_прямом_изменении_громкости()
    {
        var code = ReadCode(PlaybackSessionPath);
        var setAttention = ExtractMethodBody(code, "SetAttention");
        if (Regex.IsMatch(setAttention, @"\bApplyOutputVolume\s*\("))
        {
            var synchronizesDuck = Regex.IsMatch(
                setAttention,
                @"\b(?:Interlocked\s*\.\s*Exchange|Volatile\s*\.\s*Write)\s*\(\s*ref\s+_duckApplied\s*,");
            Assert.True(
                synchronizesDuck,
                "SetAttention(false) не должен менять громкость напрямую через ApplyOutputVolume без атомарной синхронизации _duckApplied: вызывайте ApplyDuckVolumeIfChanged() либо Interlocked.Exchange/Volatile.Write(ref _duckApplied, ...).");
        }

        var applyDuck = ExtractMethodBody(code, "ApplyDuckVolumeIfChanged");
        Assert.True(
            Regex.IsMatch(
                applyDuck,
                @"\b(?:Interlocked\s*\.\s*Exchange|Volatile\s*\.\s*Write)\s*\(\s*ref\s+_duckApplied\b"),
            "ApplyDuckVolumeIfChanged должен атомарно обновлять _duckApplied (Interlocked.Exchange/Volatile.Write).");
    }

    [Fact]
    public void Audio_focus_операции_сериализованы_общим_gate()
    {
        var code = ReadCode(PlaybackSessionPath);
        var setAttention = ExtractMethodBody(code, "SetAttention");
        var tryAcquire = ExtractMethodBody(code, "TryAcquireAttentionFocus");
        var abandon = ExtractMethodBody(code, "AbandonAudioFocus");
        var request = ExtractMethodBody(code, "RequestAttentionAudioFocus");
        var requestModern = ExtractMethodBody(code, "RequestAttentionAudioFocusModern");
        var requestLegacy = ExtractMethodBody(code, "RequestAttentionAudioFocusLegacy");

        var tryAcquireGates = GetLockGates(tryAcquire);
        var abandonGates = GetLockGates(abandon);
        var requestGates = GetLockGates(request);
        var modernGates = GetLockGates(requestModern);
        var legacyGates = GetLockGates(requestLegacy);

        var requestProtectedGates = new HashSet<string>(requestGates, StringComparer.Ordinal);
        requestProtectedGates.UnionWith(modernGates.Intersect(legacyGates, StringComparer.Ordinal));

        var sharedGates = tryAcquireGates
            .Intersect(abandonGates, StringComparer.Ordinal)
            .Intersect(requestProtectedGates, StringComparer.Ordinal)
            .ToList();

        Assert.True(
            sharedGates.Count > 0,
            "TryAcquireAttentionFocus, RequestAttentionAudioFocus (или оба Modern/Legacy) и AbandonAudioFocus должны быть сериализованы общим lock/gate. " +
            $"TryAcquireAttentionFocus={ArchitectureTestSupport.FormatList(tryAcquireGates)}, " +
            $"RequestAttentionAudioFocus={ArchitectureTestSupport.FormatList(requestGates)}, " +
            $"Modern={ArchitectureTestSupport.FormatList(modernGates)}, " +
            $"Legacy={ArchitectureTestSupport.FormatList(legacyGates)}, " +
            $"AbandonAudioFocus={ArchitectureTestSupport.FormatList(abandonGates)}.");

        var sharedGate = sharedGates[0];
        if (Regex.IsMatch(setAttention, @"\b_focusRequest\b"))
        {
            Assert.True(
                GetLockGates(setAttention).Contains(sharedGate),
                $"SetAttention читает/пишет _focusRequest вне общего gate '{sharedGate}': доступ к _focusRequest должен быть сериализован тем же lock.");
        }
    }

    [Fact]
    public void RequestAudioFocus_обёрнут_в_try_catch_с_освобождением_AudioFocusRequestClass()
    {
        var code = ReadCode(PlaybackSessionPath);
        var modern = ExtractMethodBody(code, "RequestAttentionAudioFocusModern");
        var call = Regex.Match(modern, @"_audioManager\s*\.\s*RequestAudioFocus\s*\(\s*(\w+)\s*\)");
        Assert.True(
            call.Success,
            "Не найден вызов _audioManager.RequestAudioFocus(request) в RequestAttentionAudioFocusModern.");
        var requestVariable = call.Groups[1].Value;

        var handlers = FindTryHandlersForCall(modern, call.Index);
        var catchDisposesRequest = handlers
            .Where(handler => handler.Kind == "catch")
            .Any(handler => ContainsDisposalOf(handler.Body, requestVariable));
        Assert.True(
            catchDisposesRequest,
            $"Вызов _audioManager.RequestAudioFocus({requestVariable}) должен быть обёрнут в try/catch, освобождающий {requestVariable} (AudioFocusRequestClass) при исключении.");

        var notGrantedDisposesRequest = Regex.IsMatch(
            modern,
            $@"(?:!=|is\s+not)\s*AudioFocusRequest\s*\.\s*Granted[\s\S]*?(?:{Regex.Escape(requestVariable)}\s*\.\s*Dispose\s*\(|[A-Za-z_]\w*(?:Dispose|Release)\w*\s*\(\s*{Regex.Escape(requestVariable)}\b)");
        Assert.True(
            notGrantedDisposesRequest,
            $"При отказе AudioFocusRequest.Granted {requestVariable} также должен освобождаться.");
    }

    [Fact]
    public void SetAttention_false_выполняет_EndAttention_внутри_focusGate_атомарно_с_проверкой_и_освобождением_focusRequest()
    {
        var violations = ValidateSetAttentionFocusGate(ReadCode(PlaybackSessionPath));
        AssertNoViolations(
            violations,
            "SetAttention(false) должен выполнять _focusState.EndAttention() внутри lock (_focusGate) вместе с проверкой/освобождением _focusRequest.");
    }

    [Fact]
    public void ApplyDuckVolumeIfChanged_читает_duck_меняет_duckApplied_и_громкость_под_одним_lock_trackGate()
    {
        var violations = ValidateDuckVolumeGate(ReadCode(PlaybackSessionPath));
        AssertNoViolations(
            violations,
            "ApplyDuckVolumeIfChanged должен читать _focusState.DuckActive, выполнять Interlocked.Exchange(ref _duckApplied, ...) и SetVolume/ApplyOutputVolume в одной секции lock (_trackGate).");
    }

    [Fact]
    public void SelfTest_guard_таймаута_требует_catch_bufferComplete_и_неблокирующий_ReleaseAfterLoopAsync()
    {
        const string compliant = """
            private Task? _deferredRelease;

            private async Task StopCoreAsync()
            {
                if (_readLoop is not null)
                {
                    try
                    {
                        await _readLoop.WaitAsync(StopTimeout).ConfigureAwait(false);
                    }
                    catch (TimeoutException)
                    {
                        Log.Warn(LogTag, "deferred");
                        _buffer.Complete();
                        _deferredRelease = ReleaseAfterLoopAsync(_readLoop);
                        return;
                    }
                    catch (Exception exception)
                    {
                        Log.Warn(LogTag, exception.GetType().Name);
                    }
                }

                ReleaseNativeResources();
            }

            private async Task ReleaseAfterLoopAsync(Task readLoop)
            {
                try
                {
                    await readLoop.ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    Log.Warn(LogTag, exception.GetType().Name);
                }

                ReleaseNativeResources();
            }

            private void ReleaseNativeResources()
            {
                _buffer.Complete();
                _record.Release();
                _stopCancellation.Dispose();
            }
            """;

        var compliantViolations = ValidateTimeoutStopCore(
            compliant,
            "StopCoreAsync",
            "_readLoop",
            CaptureReleaseHelper,
            CaptureCleanupCall,
            "SampleCapture");
        Assert.Empty(compliantViolations);

        var blockingLaunch = compliant.Replace(
            "_deferredRelease = ReleaseAfterLoopAsync(_readLoop);",
            "await ReleaseAfterLoopAsync(_readLoop).ConfigureAwait(false);",
            StringComparison.Ordinal);
        var blockingViolations = ValidateTimeoutStopCore(
            blockingLaunch,
            "StopCoreAsync",
            "_readLoop",
            CaptureReleaseHelper,
            CaptureCleanupCall,
            "SampleCapture");
        Assert.Contains(
            blockingViolations,
            violation => violation.Contains("await", StringComparison.Ordinal)
                && violation.Contains(DeferredReleaseHelper, StringComparison.Ordinal));

        const string missingCatch = """
            private async Task StopCoreAsync()
            {
                if (_readLoop is not null)
                {
                    try
                    {
                        await _readLoop.WaitAsync(StopTimeout).ConfigureAwait(false);
                    }
                    catch (Exception exception)
                    {
                        Log.Warn(LogTag, exception.GetType().Name);
                    }
                }

                ReleaseNativeResources();
            }
            """;
        var missingCatchViolations = ValidateTimeoutStopCore(
            missingCatch,
            "StopCoreAsync",
            "_readLoop",
            CaptureReleaseHelper,
            CaptureCleanupCall,
            "SampleCapture");
        Assert.Contains(
            missingCatchViolations,
            violation => violation.Contains("catch(TimeoutException)", StringComparison.Ordinal));

        var missingBufferComplete = compliant.Replace("_buffer.Complete();", string.Empty, StringComparison.Ordinal);
        var missingCompleteViolations = ValidateTimeoutStopCore(
            missingBufferComplete,
            "StopCoreAsync",
            "_readLoop",
            CaptureReleaseHelper,
            CaptureCleanupCall,
            "SampleCapture");
        Assert.Contains(
            missingCompleteViolations,
            violation => violation.Contains("_buffer.Complete()", StringComparison.Ordinal));

        var discardedLaunch = compliant.Replace(
            "_deferredRelease = ReleaseAfterLoopAsync(_readLoop);",
            "_ = ReleaseAfterLoopAsync(_readLoop);",
            StringComparison.Ordinal);
        var discardedViolations = ValidateDeferredReleaseStoredInField(
            discardedLaunch,
            "StopCoreAsync",
            "SampleCapture");
        Assert.Contains(
            discardedViolations,
            violation => violation.Contains("сохраняться в поле", StringComparison.Ordinal));
    }

    [Fact]
    public void SelfTest_guard_отложенной_очистки_требует_Release_helper_после_await_loop()
    {
        const string compliant = """
            private async Task ReleaseAfterLoopAsync(Task readLoop)
            {
                try
                {
                    await readLoop.ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    Log.Warn(LogTag, exception.GetType().Name);
                }

                ReleaseNativeResources();
            }

            private void ReleaseNativeResources()
            {
                _buffer.Complete();
                _record.Release();
                _stopCancellation.Dispose();
            }
            """;

        var compliantViolations = ValidateDeferredCleanup(
            compliant,
            "_readLoop",
            CaptureReleaseHelper,
            CaptureCleanupCall,
            "SampleCapture");
        Assert.Empty(compliantViolations);

        var playbackCompliant = compliant
            .Replace("ReleaseNativeResources", PlaybackReleaseHelper, StringComparison.Ordinal)
            .Replace("_record.Release();", "ReleaseTrack();", StringComparison.Ordinal);
        Assert.Empty(ValidateDeferredCleanup(
            playbackCompliant,
            "_writerLoop",
            PlaybackReleaseHelper,
            PlaybackCleanupCall,
            "SamplePlayback"));

        const string releaseBeforeAwait = """
            private async Task ReleaseAfterLoopAsync(Task readLoop)
            {
                ReleaseNativeResources();
                try
                {
                    await readLoop.ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    Log.Warn(LogTag, exception.GetType().Name);
                }
            }

            private void ReleaseNativeResources()
            {
                _buffer.Complete();
                _record.Release();
                _stopCancellation.Dispose();
            }
            """;

        var orderedViolations = ValidateDeferredCleanup(
            releaseBeforeAwait,
            "_readLoop",
            CaptureReleaseHelper,
            CaptureCleanupCall,
            "SampleCapture");
        Assert.Contains(
            orderedViolations,
            violation => violation.Contains("до await", StringComparison.Ordinal));

        const string missingWait = """
            private async Task ReleaseAfterLoopAsync(Task readLoop)
            {
                try
                {
                    await readLoop.WaitAsync(StopTimeout).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    Log.Warn(LogTag, exception.GetType().Name);
                }

                ReleaseNativeResources();
            }

            private void ReleaseNativeResources()
            {
                _buffer.Complete();
                _record.Release();
                _stopCancellation.Dispose();
            }
            """;

        var waitOnlyViolations = ValidateDeferredCleanup(
            missingWait,
            "_readLoop",
            CaptureReleaseHelper,
            CaptureCleanupCall,
            "SampleCapture");
        Assert.Contains(
            waitOnlyViolations,
            violation => violation.Contains(DeferredReleaseHelper, StringComparison.Ordinal));
    }

    [Fact]
    public void SelfTest_guard_Low2_требует_сохранения_отложенной_очистки_и_ограниченного_DisposeAsync_с_логом()
    {
        const string compliant = """
            private Task? _stopTask;
            private Task? _deferredRelease;

            public Task StopAsync(CancellationToken cancellationToken) =>
                GetStopTask().WaitAsync(cancellationToken);

            public async ValueTask DisposeAsync()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 1)
                {
                    return;
                }

                await GetStopTask().ConfigureAwait(false);

                var deferredRelease = _deferredRelease;
                if (deferredRelease is not null)
                {
                    try
                    {
                        await deferredRelease.WaitAsync(StopTimeout).ConfigureAwait(false);
                    }
                    catch (TimeoutException)
                    {
                        Log.Warn(LogTag, "Deferred audio release did not complete in time.");
                    }
                    catch (Exception exception)
                    {
                        Log.Warn(LogTag, "Deferred audio release failed: " + exception.GetType().Name);
                    }
                }
            }

            private Task GetStopTask()
            {
                lock (_stopGate)
                {
                    return _stopTask ??= StopCoreAsync();
                }
            }

            private async Task StopCoreAsync()
            {
                if (_readLoop is not null)
                {
                    try
                    {
                        await _readLoop.WaitAsync(StopTimeout).ConfigureAwait(false);
                    }
                    catch (TimeoutException)
                    {
                        Log.Warn(LogTag, "deferred");
                        _buffer.Complete();
                        _deferredRelease = ReleaseAfterLoopAsync(_readLoop);
                        return;
                    }
                    catch (Exception exception)
                    {
                        Log.Warn(LogTag, exception.GetType().Name);
                    }
                }

                ReleaseNativeResources();
            }

            private async Task ReleaseAfterLoopAsync(Task readLoop)
            {
                try
                {
                    await readLoop.ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    Log.Warn(LogTag, exception.GetType().Name);
                }

                ReleaseNativeResources();
            }

            private void ReleaseNativeResources()
            {
                _buffer.Complete();
                _record.Release();
                _stopCancellation.Dispose();
            }
            """;

        Assert.Empty(ValidateDeferredReleaseStoredInField(compliant, "StopCoreAsync", "SampleCapture"));
        Assert.Empty(ValidateDisposeBoundedDeferredRelease(compliant, "StopCoreAsync", "SampleCapture"));
        Assert.Empty(ValidateStopAsyncBounded(compliant, "StopCoreAsync", "SampleCapture"));

        var discarded = compliant.Replace(
            "_deferredRelease = ReleaseAfterLoopAsync(_readLoop);",
            "_ = ReleaseAfterLoopAsync(_readLoop);",
            StringComparison.Ordinal);
        var discardedViolations = ValidateDeferredReleaseStoredInField(discarded, "StopCoreAsync", "SampleCapture");
        Assert.Contains(
            discardedViolations,
            violation => violation.Contains("сохраняться в поле", StringComparison.Ordinal));

        var missingDisposeWait = compliant.Replace(
            "var deferredRelease = _deferredRelease;",
            "var deferredRelease = Task.CompletedTask;",
            StringComparison.Ordinal);
        var missingWaitViolations = ValidateDisposeBoundedDeferredRelease(missingDisposeWait, "StopCoreAsync", "SampleCapture");
        Assert.Contains(
            missingWaitViolations,
            violation => violation.Contains("ограниченно", StringComparison.Ordinal));

        var unboundedWait = compliant.Replace(
            "await deferredRelease.WaitAsync(StopTimeout).ConfigureAwait(false);",
            "await deferredRelease.ConfigureAwait(false);",
            StringComparison.Ordinal);
        var unboundedViolations = ValidateDisposeBoundedDeferredRelease(unboundedWait, "StopCoreAsync", "SampleCapture");
        Assert.Contains(
            unboundedViolations,
            violation => violation.Contains("ограниченно", StringComparison.Ordinal)
                || violation.Contains("WaitAsync", StringComparison.Ordinal));

        var waitWithoutTimeout = compliant.Replace(
            "await deferredRelease.WaitAsync(StopTimeout).ConfigureAwait(false);",
            "await deferredRelease.WaitAsync(CancellationToken.None).ConfigureAwait(false);",
            StringComparison.Ordinal);
        var timeoutViolations = ValidateDisposeBoundedDeferredRelease(waitWithoutTimeout, "StopCoreAsync", "SampleCapture");
        Assert.Contains(
            timeoutViolations,
            violation => violation.Contains("таймаут", StringComparison.Ordinal));

        var missingTimeoutLog = compliant.Replace(
            "Log.Warn(LogTag, \"Deferred audio release did not complete in time.\");",
            "// timeout log removed",
            StringComparison.Ordinal);
        var logViolations = ValidateDisposeBoundedDeferredRelease(missingTimeoutLog, "StopCoreAsync", "SampleCapture");
        Assert.Contains(
            logViolations,
            violation => violation.Contains("лог", StringComparison.Ordinal));

        var stopWaitsDeferred = compliant.Replace(
            "GetStopTask().WaitAsync(cancellationToken);",
            "_deferredRelease?.WaitAsync(cancellationToken) ?? GetStopTask().WaitAsync(cancellationToken);",
            StringComparison.Ordinal);
        var stopViolations = ValidateStopAsyncBounded(stopWaitsDeferred, "StopCoreAsync", "SampleCapture");
        Assert.Contains(
            stopViolations,
            violation => violation.Contains("StopAsync", StringComparison.Ordinal)
                && violation.Contains("_deferredRelease", StringComparison.Ordinal));
    }

    [Fact]
    public void SelfTest_guard_SetAttention_требует_EndAttention_внутри_focusGate()
    {
        const string compliant = """
            private void SetAttention(bool active)
            {
                if (!active)
                {
                    AttentionEndResult end;
                    lock (_focusGate)
                    {
                        end = _focusState.EndAttention();
                        if (end.AbandonFocus || _focusRequest is not null)
                        {
                            AbandonAudioFocusLocked();
                        }
                    }

                    ApplyDuckVolumeIfChanged();
                    if (end.ResumeOutput)
                    {
                        ResumeIfPossible();
                    }

                    return;
                }

                _focusState.BeginAttention();
                TryAcquireAttentionFocus(force: true);
            }
            """;
        Assert.Empty(ValidateSetAttentionFocusGate(compliant));

        const string endBeforeLock = """
            private void SetAttention(bool active)
            {
                if (!active)
                {
                    var end = _focusState.EndAttention();
                    lock (_focusGate)
                    {
                        if (end.AbandonFocus || _focusRequest is not null)
                        {
                            AbandonAudioFocusLocked();
                        }
                    }

                    ApplyDuckVolumeIfChanged();
                    if (end.ResumeOutput)
                    {
                        ResumeIfPossible();
                    }

                    return;
                }
            }
            """;
        var unlockedViolations = ValidateSetAttentionFocusGate(endBeforeLock);
        Assert.Contains(
            unlockedViolations,
            violation => violation.Contains("EndAttention", StringComparison.Ordinal));

        const string requestOutsideLock = """
            private void SetAttention(bool active)
            {
                if (!active)
                {
                    AttentionEndResult end;
                    lock (_focusGate)
                    {
                        end = _focusState.EndAttention();
                    }

                    if (end.AbandonFocus || _focusRequest is not null)
                    {
                        AbandonAudioFocusLocked();
                    }

                    return;
                }
            }
            """;
        var requestViolations = ValidateSetAttentionFocusGate(requestOutsideLock);
        Assert.Contains(
            requestViolations,
            violation => violation.Contains("_focusRequest", StringComparison.Ordinal));
    }

    [Fact]
    public void SelfTest_guard_ducking_требует_единый_lock_trackGate_для_флага_и_громкости()
    {
        const string compliant = """
            private void ApplyDuckVolumeIfChanged()
            {
                lock (_trackGate)
                {
                    var desiredDuck = _focusState.DuckActive ? 1 : 0;
                    if (Interlocked.Exchange(ref _duckApplied, desiredDuck) == desiredDuck)
                    {
                        return;
                    }

                    ApplyOutputVolume(desiredDuck == 1 ? DuckVolume : 1f);
                }
            }

            private void ApplyOutputVolume(float volume)
            {
                lock (_trackGate)
                {
                    _track?.SetVolume(volume);
                }
            }
            """;
        Assert.Empty(ValidateDuckVolumeGate(compliant));

        const string flagOutsideVolumeLock = """
            private void ApplyDuckVolumeIfChanged()
            {
                var desiredDuck = _focusState.DuckActive ? 1 : 0;
                if (Interlocked.Exchange(ref _duckApplied, desiredDuck) == desiredDuck)
                {
                    return;
                }

                ApplyOutputVolume(desiredDuck == 1 ? DuckVolume : 1f);
            }

            private void ApplyOutputVolume(float volume)
            {
                lock (_trackGate)
                {
                    _track?.SetVolume(volume);
                }
            }
            """;
        var unlockedViolations = ValidateDuckVolumeGate(flagOutsideVolumeLock);
        Assert.Contains(
            unlockedViolations,
            violation => violation.Contains("lock (_trackGate)", StringComparison.Ordinal));

        const string volumeOutsideLock = """
            private void ApplyDuckVolumeIfChanged()
            {
                lock (_trackGate)
                {
                    var desiredDuck = _focusState.DuckActive ? 1 : 0;
                    if (Interlocked.Exchange(ref _duckApplied, desiredDuck) == desiredDuck)
                    {
                        return;
                    }
                }

                ApplyOutputVolume(1f);
            }

            private void ApplyOutputVolume(float volume)
            {
                lock (_trackGate)
                {
                    _track?.SetVolume(volume);
                }
            }
            """;
        var outsideViolations = ValidateDuckVolumeGate(volumeOutsideLock);
        Assert.Contains(
            outsideViolations,
            violation => violation.Contains("одной секции lock (_trackGate)", StringComparison.Ordinal));
    }

    private static void AssertTimeoutStopCoreContract(
        string code,
        string stopMethodName,
        string loopField,
        string releaseHelper,
        Regex cleanupCall,
        string sessionName)
    {
        var violations = ValidateTimeoutStopCore(
            code,
            stopMethodName,
            loopField,
            releaseHelper,
            cleanupCall,
            sessionName);
        AssertNoViolations(
            violations,
            $"{sessionName}.{stopMethodName}: таймаут StopCoreAsync не должен ждать loop внутри _stopTask; нужны catch(TimeoutException), _buffer.Complete() и неблокирующий наблюдаемый запуск {DeferredReleaseHelper}.");
    }

    private static void AssertDeferredCleanupContract(
        string code,
        string loopField,
        string releaseHelper,
        Regex cleanupCall,
        string sessionName)
    {
        var violations = ValidateDeferredCleanup(code, loopField, releaseHelper, cleanupCall, sessionName);
        AssertNoViolations(
            violations,
            $"{sessionName}: освобождение ресурсов должно откладываться до завершения {loopField}, наблюдать ошибки и вызывать {releaseHelper}() после await loop.");
    }

    private static void AssertNoViolations(IReadOnlyList<string> violations, string summary)
    {
        Assert.True(
            violations.Count == 0,
            summary + " Нарушения: " + string.Join(" | ", violations));
    }

    private static List<string> ValidateTimeoutStopCore(
        string code,
        string stopMethodName,
        string loopField,
        string releaseHelper,
        Regex cleanupCall,
        string sessionName)
    {
        var violations = new List<string>();
        var method = TryExtractMethodBody(code, stopMethodName);
        if (method is null)
        {
            violations.Add($"{sessionName}.{stopMethodName}: метод не найден.");
            return violations;
        }

        var timeoutCatch = FindCatchBlock(method, "TimeoutException");
        if (timeoutCatch is null)
        {
            violations.Add($"{sessionName}.{stopMethodName}: отсутствует catch(TimeoutException) — таймаут фонового loop должен обрабатываться отложенной очисткой.");
        }
        else
        {
            var catchBlock = timeoutCatch.Value;
            var catchBody = catchBlock.Body;
            if (cleanupCall.IsMatch(catchBody))
            {
                violations.Add($"{sessionName}.{stopMethodName}: ветка catch(TimeoutException) не должна освобождать ресурсы до завершения фонового loop.");
            }

            if (!Regex.IsMatch(catchBody, @"\b_buffer\s*\.\s*Complete\s*\(\s*\)"))
            {
                violations.Add($"{sessionName}.{stopMethodName}: ветка catch(TimeoutException) должна вызывать _buffer.Complete(), чтобы разблокировать фоновый loop.");
            }

            if (!Regex.IsMatch(catchBody, $@"\b{Regex.Escape(DeferredReleaseHelper)}\s*\("))
            {
                violations.Add($"{sessionName}.{stopMethodName}: ветка catch(TimeoutException) должна запускать {DeferredReleaseHelper}(...) для отложенной очистки.");
            }
            else
            {
                violations.AddRange(FindBlockingDeferredLaunchViolations(catchBody, method, sessionName, stopMethodName));
            }

            var afterCatch = method[catchBlock.EndExclusive..];
            var cleanupAfterCatch = cleanupCall.Match(afterCatch);
            if (cleanupAfterCatch.Success)
            {
                var catchExits = ExitPattern.IsMatch(catchBody);
                var exitAfterCatch = ExitPattern.Match(afterCatch);
                var exitsBeforeCleanup = exitAfterCatch.Success && exitAfterCatch.Index < cleanupAfterCatch.Index;
                if (!catchExits && !exitsBeforeCleanup)
                {
                    violations.Add($"{sessionName}.{stopMethodName}: после catch(TimeoutException) управление проваливается к освобождению ресурсов, хотя фоновый loop ещё не завершён.");
                }
            }
        }

        violations.AddRange(FindStopOrderViolations(code, method, loopField, releaseHelper, sessionName, stopMethodName));
        return violations;
    }

    private static List<string> FindBlockingDeferredLaunchViolations(
        string catchBody,
        string methodBody,
        string sessionName,
        string stopMethodName)
    {
        var violations = new List<string>();
        var pattern = $@"\b{Regex.Escape(DeferredReleaseHelper)}\s*\(";
        var deferredVariables = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match call in Regex.Matches(catchBody, pattern))
        {
            var statement = ExtractStatement(catchBody, call.Index);
            if (Regex.IsMatch(statement, $@"\bawait\b[\s\S]*\b{Regex.Escape(DeferredReleaseHelper)}\s*\("))
            {
                violations.Add($"{sessionName}.{stopMethodName}: {DeferredReleaseHelper} запускается с await внутри catch(TimeoutException) — StopAsync/DisposeAsync зависнут до выхода loop.");
            }

            if (Regex.IsMatch(statement, @"\.\s*(?:Wait\s*\(|Result\b|GetAwaiter\s*\(\s*\)\s*\.\s*GetResult\s*\()"))
            {
                violations.Add($"{sessionName}.{stopMethodName}: {DeferredReleaseHelper} нельзя блокирующе ожидать (.Wait/.Result/GetResult) внутри catch(TimeoutException).");
            }

            var assignment = Regex.Match(
                statement,
                $@"(?:var|Task|Task\?)\s+(\w+)\s*=\s*{Regex.Escape(DeferredReleaseHelper)}\s*\(");
            if (assignment.Success)
            {
                deferredVariables.Add(assignment.Groups[1].Value);
            }
        }

        foreach (var variable in deferredVariables)
        {
            var escaped = Regex.Escape(variable);
            if (Regex.IsMatch(methodBody, $@"\bawait\s+{escaped}\b")
                || Regex.IsMatch(methodBody, $@"\b{escaped}\s*\.\s*(?:Wait\s*\(|Result\b)"))
            {
                violations.Add($"{sessionName}.{stopMethodName}: задача {DeferredReleaseHelper}, сохранённая в {variable}, ожидается в StopCoreAsync — это блокирует StopAsync/DisposeAsync.");
            }
        }

        return violations;
    }

    private static string ExtractStatement(string body, int index)
    {
        var start = index;
        while (start > 0)
        {
            var previous = body[start - 1];
            if (previous is ';' or '{' or '}')
            {
                break;
            }

            start--;
        }

        var end = index;
        while (end < body.Length && body[end] != ';')
        {
            end++;
        }

        if (end < body.Length)
        {
            end++;
        }

        return body[start..end];
    }

    private static List<string> FindStopOrderViolations(
        string code,
        string methodBody,
        string loopField,
        string releaseHelper,
        string sessionName,
        string stopMethodName)
    {
        var violations = new List<string>();
        var releaseMatch = Regex.Match(methodBody, $@"\b{Regex.Escape(releaseHelper)}\s*\(");
        if (!releaseMatch.Success)
        {
            violations.Add($"{sessionName}.{stopMethodName}: не найден вызов cleanup helper {releaseHelper}().");
            return violations;
        }

        var loopNames = CollectLoopAliases(code, loopField);
        var awaitLoopIndex = FindLoopAwaitIndex(methodBody, loopNames, allowWaitAsync: true);
        if (!awaitLoopIndex.HasValue || awaitLoopIndex.Value > releaseMatch.Index)
        {
            violations.Add($"{sessionName}.{stopMethodName}: {releaseHelper}() должен вызываться только после await завершения {loopField} (сейчас порядок нарушен).");
        }

        return violations;
    }

    private static List<string> ValidateDeferredCleanup(
        string code,
        string loopField,
        string releaseHelper,
        Regex cleanupCall,
        string sessionName)
    {
        var violations = new List<string>();
        var helperBody = TryExtractMethodBody(code, DeferredReleaseHelper);
        if (helperBody is null)
        {
            violations.Add($"{sessionName}: отсутствует helper {DeferredReleaseHelper}.");
            return violations;
        }

        var releaseBody = TryExtractMethodBody(code, releaseHelper);
        if (releaseBody is null)
        {
            violations.Add($"{sessionName}: отсутствует cleanup helper {releaseHelper}.");
        }
        else if (!cleanupCall.IsMatch(releaseBody))
        {
            violations.Add($"{sessionName}.{releaseHelper}: helper не содержит ожидаемых вызовов освобождения ресурсов.");
        }

        var loopNames = CollectLoopAliasesForHelper(code, loopField, DeferredReleaseHelper);
        var awaitIndex = FindLoopAwaitIndex(helperBody, loopNames, allowWaitAsync: false);
        if (!awaitIndex.HasValue)
        {
            violations.Add($"{sessionName}.{DeferredReleaseHelper}: должен ожидать завершения {loopField} через await (без WaitAsync), чтобы не освобождать ресурсы раньше выхода loop.");
        }

        var releaseCalls = Regex.Matches(helperBody, $@"\b{Regex.Escape(releaseHelper)}\s*\(");
        if (releaseCalls.Count == 0)
        {
            violations.Add($"{sessionName}.{DeferredReleaseHelper}: должен вызывать {releaseHelper}() после завершения loop.");
        }
        else if (awaitIndex.HasValue)
        {
            foreach (Match releaseCall in releaseCalls)
            {
                if (releaseCall.Index < awaitIndex.Value)
                {
                    violations.Add($"{sessionName}.{DeferredReleaseHelper}: {releaseHelper}() вызывается до await завершения {loopField} — возможна преждевременная очистка.");
                    break;
                }
            }
        }

        if (!FindObservedLoopAwait(code, loopNames) && !FindObservedLoopContinuation(code, loopNames))
        {
            violations.Add($"{sessionName}: освобождение ресурсов должно откладываться до завершения {loopField} и наблюдать завершение/исключения задачи (недостаточно WaitAsync(StopTimeout), после которого ресурсы освобождаются сразу).");
        }

        return violations;
    }

    private static HashSet<string> CollectLoopAliasesForHelper(string code, string loopField, string helperName)
    {
        var names = CollectLoopAliases(code, loopField);
        var declaration = Regex.Match(
            code,
            $@"\b(?:private|protected|internal|public)\s+(?:static\s+)?(?:async\s+)?[\w<>?,\[\].]+\s+{Regex.Escape(helperName)}\s*\(([^)]*)\)");
        if (!declaration.Success)
        {
            return names;
        }

        foreach (var parameter in declaration.Groups[1].Value.Split(','))
        {
            if (!parameter.Contains("Task", StringComparison.Ordinal))
            {
                continue;
            }

            var identifiers = Regex.Matches(parameter, @"\b[A-Za-z_]\w*\b");
            if (identifiers.Count > 0)
            {
                names.Add(identifiers[identifiers.Count - 1].Value);
            }
        }

        return names;
    }

    private static List<string> ValidateSetAttentionFocusGate(string code)
    {
        var violations = new List<string>();
        var setAttention = TryExtractMethodBody(code, "SetAttention");
        if (setAttention is null)
        {
            violations.Add("Не найден метод SetAttention.");
            return violations;
        }

        var lockBlocks = FindLockBlocks(setAttention, "_focusGate");
        var endMatches = Regex.Matches(setAttention, @"\b_focusState\s*\.\s*EndAttention\s*\(");
        if (endMatches.Count == 0)
        {
            violations.Add("SetAttention: не найден вызов _focusState.EndAttention().");
        }

        foreach (Match endMatch in endMatches)
        {
            var block = FindContainingLockBlock(lockBlocks, endMatch.Index);
            if (block is null)
            {
                violations.Add("SetAttention: EndAttention() вызывается вне lock (_focusGate) — состояние attention и _focusRequest освобождаются неатомарно.");
                continue;
            }

            var blockBody = block.Value.Body;
            if (!Regex.IsMatch(blockBody, @"\b_focusRequest\b"))
            {
                violations.Add("SetAttention: EndAttention() должен выполняться в lock (_focusGate) вместе с проверкой _focusRequest.");
            }

            if (!AudioFocusReleaseCall.IsMatch(blockBody))
            {
                violations.Add("SetAttention: EndAttention() должен выполняться в lock (_focusGate) вместе с освобождением _focusRequest.");
            }
        }

        foreach (Match requestMatch in Regex.Matches(setAttention, @"\b_focusRequest\b"))
        {
            if (!lockBlocks.Any(block => block.Contains(requestMatch.Index)))
            {
                violations.Add("SetAttention: доступ к _focusRequest должен быть внутри lock (_focusGate).");
                break;
            }
        }

        foreach (Match releaseMatch in AudioFocusReleaseCall.Matches(setAttention))
        {
            if (!lockBlocks.Any(block => block.Contains(releaseMatch.Index)))
            {
                violations.Add("SetAttention: освобождение audio focus должно быть внутри lock (_focusGate).");
                break;
            }
        }

        return violations;
    }

    private static List<string> ValidateDuckVolumeGate(string code)
    {
        const string methodName = "ApplyDuckVolumeIfChanged";
        var violations = new List<string>();
        var body = TryExtractMethodBody(code, methodName);
        if (body is null)
        {
            violations.Add($"Не найден метод {methodName}.");
            return violations;
        }

        var lockBlocks = FindLockBlocks(body, "_trackGate");
        var duckActiveIndices = CollectMatchIndices(body, @"\b_focusState\s*\.\s*DuckActive\b");
        var duckExchangeIndices = CollectMatchIndices(body, @"\bInterlocked\s*\.\s*Exchange\s*\(\s*ref\s+_duckApplied\b");
        var volumeIndices = FindVolumeChangeIndices(code, body);

        if (duckActiveIndices.Count == 0)
        {
            violations.Add($"{methodName}: должен читать _focusState.DuckActive внутри lock (_trackGate).");
        }

        if (duckExchangeIndices.Count == 0)
        {
            violations.Add($"{methodName}: должен атомарно обновлять _duckApplied через Interlocked.Exchange(ref _duckApplied, ...) внутри lock (_trackGate).");
        }

        if (volumeIndices.Count == 0)
        {
            violations.Add($"{methodName}: должен менять громкость через SetVolume/ApplyOutputVolume внутри lock (_trackGate).");
        }

        if (lockBlocks.Count == 0)
        {
            violations.Add($"{methodName}: нет секции lock (_trackGate), объединяющей чтение DuckActive, Interlocked.Exchange(_duckApplied) и SetVolume/ApplyOutputVolume.");
            return violations;
        }

        LockBlock? candidate = null;
        foreach (var block in lockBlocks)
        {
            var hasDuck = duckActiveIndices.Any(block.Contains);
            var hasExchange = duckExchangeIndices.Any(block.Contains);
            var hasVolume = volumeIndices.Any(block.Contains);
            if (hasDuck && hasExchange && hasVolume)
            {
                candidate = block;
                break;
            }
        }

        if (candidate is null)
        {
            violations.Add($"{methodName}: чтение _focusState.DuckActive, Interlocked.Exchange(ref _duckApplied, ...) и SetVolume/ApplyOutputVolume должны находиться в одной секции lock (_trackGate) (без инверсии флага и громкости).");
            return violations;
        }

        var selected = candidate.Value;
        var outside = duckActiveIndices.Any(index => !selected.Contains(index))
            || duckExchangeIndices.Any(index => !selected.Contains(index))
            || volumeIndices.Any(index => !selected.Contains(index));
        if (outside)
        {
            violations.Add($"{methodName}: чтение DuckActive/обновление _duckApplied/изменение громкости (SetVolume/ApplyOutputVolume) есть вне общей секции lock (_trackGate).");
        }

        return violations;
    }

    private static List<int> FindVolumeChangeIndices(string code, string methodBody)
    {
        var indices = new SortedSet<int>();
        foreach (Match match in Regex.Matches(methodBody, @"\.\s*SetVolume\s*\("))
        {
            indices.Add(match.Index);
        }

        var methodBodies = CollectMethodBodies(code);
        foreach (Match call in Regex.Matches(methodBody, @"\b([A-Za-z_]\w*)\s*\("))
        {
            var methodName = call.Groups[1].Value;
            if (methodBodies.TryGetValue(methodName, out var calledBody)
                && Regex.IsMatch(calledBody, @"\.\s*SetVolume\s*\("))
            {
                indices.Add(call.Index);
            }
        }

        return indices.ToList();
    }

    private static Dictionary<string, string> CollectMethodBodies(string code)
    {
        var bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in MethodDeclarationPattern.Matches(code))
        {
            var openBrace = match.Index + match.Length - 1;
            var closeBrace = FindMatchingBrace(code, openBrace);
            bodies[match.Groups[1].Value] = code.Substring(openBrace + 1, closeBrace - openBrace - 1);
        }

        return bodies;
    }

    private static List<LockBlock> FindLockBlocks(string body, string gate)
    {
        var blocks = new List<LockBlock>();
        var pattern = $@"\block\s*\(\s*{Regex.Escape(gate)}\s*\)\s*\{{";
        foreach (Match match in Regex.Matches(body, pattern))
        {
            var openBrace = match.Index + match.Length - 1;
            var closeBrace = FindMatchingBrace(body, openBrace);
            blocks.Add(new LockBlock(
                openBrace + 1,
                closeBrace,
                body.Substring(openBrace + 1, closeBrace - openBrace - 1)));
        }

        return blocks;
    }

    private static LockBlock? FindContainingLockBlock(IReadOnlyList<LockBlock> blocks, int index)
    {
        foreach (var block in blocks)
        {
            if (block.Contains(index))
            {
                return block;
            }
        }

        return null;
    }

    private static List<int> CollectMatchIndices(string input, string pattern)
    {
        var indices = new List<int>();
        foreach (Match match in Regex.Matches(input, pattern))
        {
            indices.Add(match.Index);
        }

        return indices;
    }

    private static int? FindLoopAwaitIndex(string body, IEnumerable<string> loopNames, bool allowWaitAsync)
    {
        int? earliest = null;
        foreach (var name in loopNames)
        {
            var pattern = allowWaitAsync
                ? $@"\bawait\s+{Regex.Escape(name)}\b"
                : $@"\bawait\s+{Regex.Escape(name)}\b(?!\s*\.\s*WaitAsync\b)";
            var match = Regex.Match(body, pattern);
            if (match.Success && (!earliest.HasValue || match.Index < earliest.Value))
            {
                earliest = match.Index;
            }
        }

        return earliest;
    }

    private static void AssertStopAndDisposeAwaitCleanup(string code, string sessionName)
    {
        var getStopTask = ExtractMethodBody(code, "GetStopTask");
        Assert.True(
            Regex.IsMatch(getStopTask, @"\b_stopTask\s*\?\?=\s*StopCoreAsync\s*\(\s*\)"),
            $"{sessionName}.GetStopTask должен кэшировать запуск StopCoreAsync в _stopTask.");

        var dispose = ExtractMethodBody(code, "DisposeAsync");
        Assert.True(
            Regex.IsMatch(dispose, @"\bawait\s+GetStopTask\s*\(\s*\)"),
            $"{sessionName}.DisposeAsync должен ожидать задачу очистки GetStopTask().");

        var stopAsync = Regex.Match(code, @"\bStopAsync\s*\([^)]*\)\s*=>\s*([^;]+);");
        Assert.True(stopAsync.Success, $"{sessionName}: не найден StopAsync.");
        Assert.True(
            Regex.IsMatch(stopAsync.Groups[1].Value, @"\bGetStopTask\s*\(\s*\)\s*\.\s*WaitAsync\s*\("),
            $"{sessionName}.StopAsync должен ожидать задачу очистки GetStopTask().WaitAsync(...).");
    }

    private static List<string> ValidateDeferredReleaseStoredInField(
        string code,
        string stopMethodName,
        string sessionName)
    {
        var (_, violations) = AnalyzeDeferredReleaseField(code, stopMethodName, sessionName);
        return violations;
    }

    private static (string? Field, List<string> Violations) AnalyzeDeferredReleaseField(
        string code,
        string stopMethodName,
        string sessionName)
    {
        var violations = new List<string>();
        var prefix = $"{sessionName}.{stopMethodName}";
        var method = TryExtractMethodBody(code, stopMethodName);
        if (method is null)
        {
            violations.Add($"{prefix}: метод не найден.");
            return (null, violations);
        }

        var timeoutCatch = FindCatchBlock(method, "TimeoutException");
        if (timeoutCatch is null)
        {
            violations.Add($"{prefix}: отсутствует catch(TimeoutException), сохраняющий задачу {DeferredReleaseHelper} в поле класса.");
            return (null, violations);
        }

        var catchBody = timeoutCatch.Value.Body;
        var helperCallPattern = $@"\b{Regex.Escape(DeferredReleaseHelper)}\s*\(";
        var calls = Regex.Matches(catchBody, helperCallPattern);
        if (calls.Count == 0)
        {
            violations.Add($"{prefix}: ветка catch(TimeoutException) должна сохранять результат {DeferredReleaseHelper}(...) в Task-поле класса (например, _deferredRelease).");
            return (null, violations);
        }

        string? field = null;
        foreach (Match call in calls)
        {
            var statement = ExtractStatement(catchBody, call.Index);
            var trimmed = statement.Trim();

            if (Regex.IsMatch(trimmed, $@"^_\s*=\s*{Regex.Escape(DeferredReleaseHelper)}\s*\("))
            {
                violations.Add($"{prefix}: результат {DeferredReleaseHelper} отбрасывается через '_ = ...'; задача отложенной очистки должна сохраняться в поле класса (например, _deferredRelease), чтобы DisposeAsync мог дождаться её.");
                continue;
            }

            var localMatch = Regex.Match(
                statement,
                $@"\b(?:var|Task\??|System\.Threading\.Tasks\.Task\??)\s+(?<local>[A-Za-z_]\w*)\s*=\s*{Regex.Escape(DeferredReleaseHelper)}\s*\(");
            if (localMatch.Success)
            {
                var local = localMatch.Groups["local"].Value;
                var fieldAssignment = Regex.Match(
                    catchBody,
                    $@"(?<field>[A-Za-z_]\w*)\s*=\s*{Regex.Escape(local)}\s*;");
                if (fieldAssignment.Success)
                {
                    field ??= fieldAssignment.Groups["field"].Value;
                }
                else
                {
                    violations.Add($"{prefix}: локальная задача {DeferredReleaseHelper} не сохраняется в поле класса — DisposeAsync не сможет дождаться очистки.");
                }

                continue;
            }

            var exchangeMatch = Regex.Match(
                statement,
                $@"\bInterlocked\s*\.\s*(?:Exchange|CompareExchange)\s*\(\s*ref\s+(?<field>[A-Za-z_]\w*)\s*,\s*{Regex.Escape(DeferredReleaseHelper)}\s*\(");
            if (exchangeMatch.Success)
            {
                field ??= exchangeMatch.Groups["field"].Value;
                continue;
            }

            var assignmentMatch = Regex.Match(
                statement,
                $@"(?<field>(?:this\s*\.\s*)?[A-Za-z_]\w*)\s*=\s*{Regex.Escape(DeferredReleaseHelper)}\s*\(");
            if (assignmentMatch.Success)
            {
                var target = Regex.Replace(assignmentMatch.Groups["field"].Value, @"\s+", string.Empty);
                if (target.StartsWith("this.", StringComparison.Ordinal))
                {
                    target = target["this.".Length..];
                }

                if (target == "_")
                {
                    violations.Add($"{prefix}: результат {DeferredReleaseHelper} отбрасывается через '_ = ...'; задача отложенной очистки должна сохраняться в поле класса.");
                }
                else
                {
                    field ??= target;
                }

                continue;
            }

            violations.Add($"{prefix}: результат {DeferredReleaseHelper}(...) должен присваиваться Task-полю класса (не '_ = ...' и не вызываться без сохранения).");
        }

        if (field is not null)
        {
            var declarationPattern = $@"\b(?:private|protected|internal|public)\s+(?:static\s+)?(?:volatile\s+)?(?:System\.Threading\.Tasks\.)?Task\??\s+{Regex.Escape(field)}\s*(?:;|=)";
            if (!Regex.IsMatch(code, declarationPattern))
            {
                violations.Add($"{prefix}: поле {field} должно быть объявлено как Task-поле класса для задачи {DeferredReleaseHelper}.");
            }

            if (Regex.IsMatch(method, $@"\bawait\s+{Regex.Escape(field)}\b")
                || Regex.IsMatch(method, $@"\b{Regex.Escape(field)}\s*\.\s*(?:Wait\s*\(|Result\b|GetAwaiter\s*\(\s*\)\s*\.\s*GetResult\s*\()"))
            {
                violations.Add($"{prefix}: StopCoreAsync не должен ожидать {field} — StopAsync после таймаута должен остаться bounded.");
            }
        }

        return (field, violations);
    }

    private static List<string> ValidateDisposeBoundedDeferredRelease(
        string code,
        string stopMethodName,
        string sessionName)
    {
        var violations = new List<string>();
        var dispose = TryExtractMethodBody(code, "DisposeAsync");
        if (dispose is null)
        {
            violations.Add($"{sessionName}.DisposeAsync: метод не найден.");
            return violations;
        }

        var (field, _) = AnalyzeDeferredReleaseField(code, stopMethodName, sessionName);
        if (field is null)
        {
            violations.Add($"{sessionName}.DisposeAsync: не найдено поле сохранённой задачи отложенной очистки {DeferredReleaseHelper}; ограниченно дождаться очистки невозможно.");
            return violations;
        }

        var stopAwait = Regex.Match(dispose, @"\bawait\s+GetStopTask\s*\(\s*\)");
        if (!stopAwait.Success)
        {
            violations.Add($"{sessionName}.DisposeAsync: должен сначала ожидать завершения GetStopTask().");
        }

        var getStopIndex = stopAwait.Success ? stopAwait.Index : -1;
        if (getStopIndex >= 0)
        {
            var prefix = dispose[..getStopIndex];
            if (Regex.IsMatch(prefix, $@"\b{Regex.Escape(field)}\b"))
            {
                violations.Add($"{sessionName}.DisposeAsync: читает {field} до await GetStopTask() — задача отложенной очистки ещё не сохранена.");
            }
        }

        var candidates = new List<(string Label, string Body)>
        {
            ("DisposeAsync", dispose)
        };

        foreach (Match helperCall in Regex.Matches(dispose, @"\bawait\s+(?<name>[A-Za-z_]\w*)\s*\("))
        {
            var helperName = helperCall.Groups["name"].Value;
            if (helperName is "GetStopTask" or "WaitAsync" or "ConfigureAwait")
            {
                continue;
            }

            var helperBody = TryExtractMethodBody(code, helperName);
            if (helperBody is null)
            {
                continue;
            }

            if (getStopIndex >= 0 && helperCall.Index < getStopIndex)
            {
                violations.Add($"{sessionName}.DisposeAsync: helper {helperName} вызывается до await GetStopTask() — задача отложенной очистки ещё не сохранена.");
            }

            candidates.Add(($"DisposeAsync->{helperName}", helperBody));
        }

        var foundWaitCall = false;

        foreach (var candidate in candidates)
        {
            var body = candidate.Body;
            var aliases = CollectDeferredAliases(body, field);
            foreach (var alias in aliases)
            {
                var waitPattern = $@"\bawait\s+{Regex.Escape(alias)}\s*!?\s*\.\s*WaitAsync\s*\(";
                foreach (Match waitMatch in Regex.Matches(body, waitPattern))
                {
                    foundWaitCall = true;
                    if (candidate.Label == "DisposeAsync" && getStopIndex >= 0 && waitMatch.Index < getStopIndex)
                    {
                        violations.Add($"{sessionName}.DisposeAsync: ожидание {field} начинается до await GetStopTask().");
                    }

                    var openParen = waitMatch.Index + waitMatch.Length - 1;
                    var arguments = ExtractParenthesizedContent(body, openParen);
                    if (!HasTimeoutArgument(arguments))
                    {
                        violations.Add($"{sessionName}.DisposeAsync: ожидание {field} должно быть ограничено таймаутом через WaitAsync(StopTimeout) или WaitAsync(TimeSpan...), а не только CancellationToken.");
                        continue;
                    }

                    var timeoutCatch = FindCatchBlock(body, "TimeoutException");
                    if (timeoutCatch is null)
                    {
                        violations.Add($"{sessionName}.DisposeAsync: ограниченное ожидание {field} должно обрабатывать TimeoutException.");
                    }
                    else
                    {
                        if (!Regex.IsMatch(timeoutCatch.Value.Body, @"\bLog\s*\.\s*\w+\s*\("))
                        {
                            violations.Add($"{sessionName}.DisposeAsync: при таймауте ожидания {field} должен быть лог (например, Log.Warn).");
                        }

                        if (Regex.IsMatch(timeoutCatch.Value.Body, @"\bthrow\b"))
                        {
                            violations.Add($"{sessionName}.DisposeAsync: таймаут ожидания {field} не должен пробрасываться наружу после лога.");
                        }
                    }
                }
            }
        }

        if (!foundWaitCall)
        {
            violations.Add($"{sessionName}.DisposeAsync: должен ограниченно дожидаться сохранённой задачи {field} через await ...WaitAsync(StopTimeout/таймаут) после await GetStopTask() с логом при таймауте.");
        }

        return violations;
    }

    private static HashSet<string> CollectDeferredAliases(string body, string field)
    {
        var aliases = new HashSet<string>(StringComparer.Ordinal) { field };
        var escapedField = Regex.Escape(field);

        foreach (Match match in Regex.Matches(
                     body,
                     $@"\b(?<alias>[A-Za-z_]\w*)\s*=\s*(?:Volatile\s*\.\s*Read\s*\(\s*ref\s+{escapedField}\s*\)|{escapedField})\b"))
        {
            var alias = match.Groups["alias"].Value;
            if (!string.Equals(alias, field, StringComparison.Ordinal))
            {
                aliases.Add(alias);
            }
        }

        foreach (Match match in Regex.Matches(
                     body,
                     $@"\b{escapedField}\s+is\s+\{{\s*\}}\s+(?<alias>[A-Za-z_]\w*)"))
        {
            aliases.Add(match.Groups["alias"].Value);
        }

        return aliases;
    }

    private static string ExtractParenthesizedContent(string text, int openParenIndex)
    {
        var depth = 0;
        for (var index = openParenIndex; index < text.Length; index++)
        {
            var current = text[index];
            if (current is '"' or '\'')
            {
                index = SkipLiteral(text, index);
                continue;
            }

            if (current == '(')
            {
                depth++;
            }
            else if (current == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return text[(openParenIndex + 1)..index];
                }
            }
        }

        return text[(openParenIndex + 1)..];
    }

    private static int FindTopLevelComma(string arguments)
    {
        var depth = 0;
        for (var index = 0; index < arguments.Length; index++)
        {
            var current = arguments[index];
            if (current is '"' or '\'')
            {
                index = SkipLiteral(arguments, index);
                continue;
            }

            if (current == '(')
            {
                depth++;
            }
            else if (current == ')')
            {
                depth--;
            }
            else if (current == ',' && depth == 0)
            {
                return index;
            }
        }

        return -1;
    }

    private static bool HasTimeoutArgument(string arguments)
    {
        if (string.IsNullOrWhiteSpace(arguments))
        {
            return false;
        }

        var commaIndex = FindTopLevelComma(arguments);
        var firstArgument = commaIndex >= 0 ? arguments[..commaIndex] : arguments;
        firstArgument = firstArgument.Trim();
        if (firstArgument.Length == 0
            || Regex.IsMatch(firstArgument, @"\bCancellationToken\b"))
        {
            return false;
        }

        return Regex.IsMatch(
            firstArgument,
            @"(?i)\b\w*timeout\w*\b|\bTimeSpan\b|\.\s*From(?:Seconds|Milliseconds|Minutes)\s*\(");
    }

    private static List<string> ValidateStopAsyncBounded(
        string code,
        string stopMethodName,
        string sessionName)
    {
        var violations = new List<string>();
        string? stopBody = TryExtractMethodBody(code, "StopAsync");
        if (stopBody is null)
        {
            var expression = Regex.Match(code, @"\bStopAsync\s*\([^)]*\)\s*=>\s*([^;]+);");
            if (expression.Success)
            {
                stopBody = expression.Groups[1].Value;
            }
        }

        if (stopBody is null)
        {
            violations.Add($"{sessionName}: не найден StopAsync.");
            return violations;
        }

        if (!Regex.IsMatch(stopBody, @"\bGetStopTask\s*\(\s*\)\s*\.\s*WaitAsync\s*\("))
        {
            violations.Add($"{sessionName}.StopAsync: должен оставаться bounded через GetStopTask().WaitAsync(cancellationToken).");
        }

        var (field, _) = AnalyzeDeferredReleaseField(code, stopMethodName, sessionName);
        if (field is not null && Regex.IsMatch(stopBody, $@"\b{Regex.Escape(field)}\b"))
        {
            violations.Add($"{sessionName}.StopAsync: не должен ожидать задачу отложенной очистки {field} — после таймаута StopAsync остаётся bounded.");
        }

        if (Regex.IsMatch(stopBody, $@"\b{Regex.Escape(DeferredReleaseHelper)}\b"))
        {
            violations.Add($"{sessionName}.StopAsync: не должен запускать или ожидать {DeferredReleaseHelper}.");
        }

        if (Regex.IsMatch(stopBody, @"\b_deferred\w*\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            violations.Add($"{sessionName}.StopAsync: не должен ожидать поле отложенной очистки (например, _deferredRelease).");
        }

        if (field is not null)
        {
            var stopCore = TryExtractMethodBody(code, stopMethodName);
            if (stopCore is not null
                && (Regex.IsMatch(stopCore, $@"\bawait\s+{Regex.Escape(field)}\b")
                    || Regex.IsMatch(stopCore, $@"\b{Regex.Escape(field)}\s*\.\s*(?:Wait\s*\(|Result\b|GetAwaiter\s*\(\s*\)\s*\.\s*GetResult\s*\()")))
            {
                violations.Add($"{sessionName}.{stopMethodName}: не должен ожидать {field} — StopAsync останется bounded только если StopCoreAsync возвращает управление после планирования очистки.");
            }
        }

        return violations;
    }

    private static CatchBlock? FindCatchBlock(string code, string exceptionType)
    {
        var pattern = $@"\bcatch\s*\(\s*{Regex.Escape(exceptionType)}(?:\s+\w+)?\s*\)\s*\{{";
        var match = Regex.Match(code, pattern);
        if (!match.Success)
        {
            return null;
        }

        var openBrace = match.Index + match.Length - 1;
        var closeBrace = FindMatchingBrace(code, openBrace);
        return new CatchBlock(
            closeBrace + 1,
            code.Substring(openBrace + 1, closeBrace - openBrace - 1));
    }

    private static HashSet<string> CollectLoopAliases(string code, string loopField)
    {
        var names = new HashSet<string>(StringComparer.Ordinal) { loopField };
        var escapedField = Regex.Escape(loopField);

        foreach (Match match in Regex.Matches(
                     code,
                     $@"\b(?:var|Task|Task\?)\s+(\w+)\s*=\s*{escapedField}\b"))
        {
            names.Add(match.Groups[1].Value);
        }

        foreach (Match call in Regex.Matches(
                     code,
                     $@"\b(\w+)\s*\(\s*{escapedField}\s*(?:,[^)]*)?\)"))
        {
            var methodName = call.Groups[1].Value;
            var declaration = Regex.Match(
                code,
                $@"\b(?:private|protected|internal|public)\s+(?:static\s+)?(?:async\s+)?[\w<>?,\[\].]+\s+{Regex.Escape(methodName)}\s*\(([^)]*)\)");
            if (!declaration.Success)
            {
                continue;
            }

            foreach (var parameter in declaration.Groups[1].Value.Split(','))
            {
                if (!parameter.Contains("Task", StringComparison.Ordinal))
                {
                    continue;
                }

                var identifiers = Regex.Matches(parameter, @"\b[A-Za-z_]\w*\b");
                if (identifiers.Count > 0)
                {
                    names.Add(identifiers[identifiers.Count - 1].Value);
                }
            }
        }

        return names;
    }

    private static bool FindObservedLoopAwait(string code, HashSet<string> loopNames)
    {
        foreach (var name in loopNames)
        {
            var match = Regex.Match(
                code,
                $@"\bawait\s+{Regex.Escape(name)}\b(?!\s*\.\s*WaitAsync\b)");
            if (match.Success && IsObservedContext(code, match.Index))
            {
                return true;
            }
        }

        return false;
    }

    private static bool FindObservedLoopContinuation(string code, HashSet<string> loopNames)
    {
        foreach (var name in loopNames)
        {
            var match = Regex.Match(
                code,
                $@"\b{Regex.Escape(name)}\s*\.\s*ContinueWith\s*\(");
            if (!match.Success)
            {
                continue;
            }

            var body = FindContainingMethodBody(code, match.Index);
            if (body is not null
                && (body.Contains("Exception", StringComparison.Ordinal)
                    || body.Contains("IsFaulted", StringComparison.Ordinal)
                    || body.Contains("Log.Warn", StringComparison.Ordinal)))
            {
                return true;
            }

            var length = Math.Min(800, code.Length - match.Index);
            var window = code.Substring(match.Index, length);
            if (Regex.IsMatch(window, @"\b(?:Exception|IsFaulted)\b"))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsObservedContext(string code, int index)
    {
        var body = FindContainingMethodBody(code, index);
        if (body is not null)
        {
            return Regex.IsMatch(body, @"\bcatch\b");
        }

        var start = Math.Max(0, index - 500);
        var length = Math.Min(1400, code.Length - start);
        return Regex.IsMatch(code.Substring(start, length), @"\bcatch\b");
    }

    private static string? FindContainingMethodBody(string code, int index)
    {
        foreach (Match match in MethodDeclarationPattern.Matches(code))
        {
            var openBrace = match.Index + match.Length - 1;
            var closeBrace = FindMatchingBrace(code, openBrace);
            if (index > openBrace && index < closeBrace)
            {
                return code.Substring(openBrace + 1, closeBrace - openBrace - 1);
            }
        }

        return null;
    }

    private static IReadOnlyList<TryHandler> FindTryHandlersForCall(string methodBody, int callIndex)
    {
        foreach (Match match in Regex.Matches(methodBody, @"\btry\s*\{"))
        {
            var openBrace = match.Index + match.Length - 1;
            var closeBrace = FindMatchingBrace(methodBody, openBrace);
            if (callIndex <= openBrace || callIndex >= closeBrace)
            {
                continue;
            }

            var handlers = ReadTryHandlers(methodBody, closeBrace);
            if (handlers.Count > 0)
            {
                return handlers;
            }
        }

        return [];
    }

    private static List<TryHandler> ReadTryHandlers(string code, int tryCloseBraceIndex)
    {
        var handlers = new List<TryHandler>();
        var position = tryCloseBraceIndex + 1;
        while (position < code.Length)
        {
            while (position < code.Length && char.IsWhiteSpace(code[position]))
            {
                position++;
            }

            if (StartsWithKeyword(code, position, "catch"))
            {
                var openBrace = code.IndexOf('{', position);
                if (openBrace < 0)
                {
                    break;
                }

                var closeBrace = FindMatchingBrace(code, openBrace);
                handlers.Add(new TryHandler(
                    "catch",
                    code.Substring(openBrace + 1, closeBrace - openBrace - 1)));
                position = closeBrace + 1;
                continue;
            }

            if (StartsWithKeyword(code, position, "finally"))
            {
                var openBrace = code.IndexOf('{', position);
                if (openBrace < 0)
                {
                    break;
                }

                var closeBrace = FindMatchingBrace(code, openBrace);
                handlers.Add(new TryHandler(
                    "finally",
                    code.Substring(openBrace + 1, closeBrace - openBrace - 1)));
                position = closeBrace + 1;
                continue;
            }

            break;
        }

        return handlers;
    }

    private static bool ContainsDisposalOf(string body, string variableName)
    {
        var escaped = Regex.Escape(variableName);
        return Regex.IsMatch(body, $@"\b{escaped}\s*\.\s*Dispose\s*\(")
            || Regex.IsMatch(body, $@"\b[A-Za-z_]\w*(?:Dispose|Release)\w*\s*\(\s*{escaped}\b");
    }

    private static bool StartsWithKeyword(string text, int index, string keyword)
    {
        if (index < 0
            || index + keyword.Length > text.Length
            || string.CompareOrdinal(text, index, keyword, 0, keyword.Length) != 0)
        {
            return false;
        }

        var nextIndex = index + keyword.Length;
        return nextIndex >= text.Length
            || (!char.IsLetterOrDigit(text[nextIndex]) && text[nextIndex] != '_');
    }

    private static HashSet<string> GetLockGates(string methodBody)
    {
        var gates = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(methodBody, @"\block\s*\(([^)]+)\)"))
        {
            gates.Add(Regex.Replace(match.Groups[1].Value, @"\s+", string.Empty));
        }

        return gates;
    }

    private static string ExtractMethodBody(string code, string methodName)
    {
        var body = TryExtractMethodBody(code, methodName);
        Assert.True(body is not null, $"Не найден метод {methodName}.");
        return body!;
    }

    private static string? TryExtractMethodBody(string code, string methodName)
    {
        var pattern = $@"\b{Regex.Escape(methodName)}\s*\([^)]*\)\s*\{{";
        var match = Regex.Match(code, pattern);
        if (!match.Success)
        {
            return null;
        }

        var openBrace = match.Index + match.Length - 1;
        var closeBrace = FindMatchingBrace(code, openBrace);
        return code.Substring(openBrace + 1, closeBrace - openBrace - 1);
    }

    private static int FindMatchingBrace(string text, int openBraceIndex)
    {
        var depth = 0;
        for (var index = openBraceIndex; index < text.Length; index++)
        {
            var current = text[index];
            if (current == '"' || current == '\'')
            {
                index = SkipLiteral(text, index);
                continue;
            }

            if (current == '{')
            {
                depth++;
            }
            else if (current == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return index;
                }
            }
        }

        throw new InvalidOperationException("Не найдена закрывающая фигурная скобка.");
    }

    private static int SkipLiteral(string text, int quoteIndex)
    {
        var quote = text[quoteIndex];
        var index = quoteIndex + 1;
        while (index < text.Length)
        {
            if (text[index] == '\\')
            {
                index += 2;
                continue;
            }

            if (text[index] == quote)
            {
                return index;
            }

            index++;
        }

        return text.Length - 1;
    }

    private static string ReadCode(string relativePath)
    {
        var source = File.ReadAllText(ArchitectureTestSupport.GetPathFromRoot(relativePath), Encoding.UTF8);
        return RemoveComments(source);
    }

    private static string RemoveComments(string source)
    {
        var result = new StringBuilder(source.Length);
        var index = 0;
        while (index < source.Length)
        {
            var current = source[index];
            if (current == '/' && index + 1 < source.Length)
            {
                var next = source[index + 1];
                if (next == '/')
                {
                    index += 2;
                    while (index < source.Length && source[index] != '\n')
                    {
                        index++;
                    }

                    continue;
                }

                if (next == '*')
                {
                    index += 2;
                    while (index + 1 < source.Length
                        && !(source[index] == '*' && source[index + 1] == '/'))
                    {
                        if (source[index] == '\n')
                        {
                            result.Append('\n');
                        }

                        index++;
                    }

                    index = Math.Min(source.Length, index + 2);
                    continue;
                }
            }

            if (current == '@' && index + 1 < source.Length && source[index + 1] == '"')
            {
                result.Append("@\"");
                index += 2;
                while (index < source.Length)
                {
                    var ch = source[index];
                    result.Append(ch);
                    index++;
                    if (ch == '"')
                    {
                        if (index < source.Length && source[index] == '"')
                        {
                            result.Append(source[index]);
                            index++;
                            continue;
                        }

                        break;
                    }
                }

                continue;
            }

            if (current == '"' || current == '\'')
            {
                var quote = current;
                result.Append(current);
                index++;
                while (index < source.Length)
                {
                    var ch = source[index];
                    result.Append(ch);
                    index++;
                    if (ch == '\\' && index < source.Length)
                    {
                        result.Append(source[index]);
                        index++;
                        continue;
                    }

                    if (ch == quote)
                    {
                        break;
                    }
                }

                continue;
            }

            result.Append(current);
            index++;
        }

        return result.ToString();
    }

    private readonly record struct CatchBlock(int EndExclusive, string Body);

    private readonly record struct TryHandler(string Kind, string Body);

    private readonly record struct LockBlock(int ContentStart, int ContentEndExclusive, string Body)
    {
        public bool Contains(int index) => index >= ContentStart && index < ContentEndExclusive;
    }
}
