using System.Runtime.Versioning;
using Android.Media;
using Android.Util;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Localization;
using BabyMonitor.Application.Media;
using BabyMonitor.Application.Results;
using AppAudioFormat = BabyMonitor.Application.Abstractions.Audio.AudioFormat;

namespace BabyMonitor.Platform.Android.Audio;

/// <summary>
/// Активная сессия воспроизведения Parent: bounded-очередь PCM-кадров и фоновая задача записи в
/// <c>AudioTrack</c>; audio focus удерживается на время сессии.
/// </summary>
/// <remarks>
/// <para>
/// Запись в <c>AudioTrack</c> выполняется на фоновом потоке (не UI thread) и не блокирует
/// <see cref="WriteAsync"/>: очередь ограничена, при перегрузке старые кадры отбрасываются, поэтому
/// задержка не растёт безгранично (AGENTS.md §7).
/// </para>
/// <para>
/// Audio focus не удерживается постоянно: радионяня сосуществует с музыкой/аудиокнигой. Когда
/// детектор громкости Parent видит громкий звук, <see cref="SetAttention"/> запрашивает
/// <c>AUDIOFOCUS_GAIN_TRANSIENT_MAY_DUCK</c> — другие плееры приглушаются, а радионяня остаётся
/// слышимой. Когда звук стихает, focus освобождается и плееры возвращают громкость.
/// </para>
/// <para>
/// Телефонный звонок определяется по <c>AudioManager.Mode</c> (Ringtone/InCall/InCommunication):
/// вывод ставится на паузу и кадры отбрасываются, но сессия не завершается и
/// <see cref="WriteAsync"/> не бросает. После звонка вывод возобновляется автоматически.
/// Terminal fault остаётся только для реальной ошибки записи в устройство; итоговая очистка —
/// <see cref="StopAsync"/>/<see cref="DisposeAsync"/> (идемпотентно). PCM не пишется на диск и не
/// логируется.
/// </para>
/// </remarks>
internal sealed class AndroidAudioPlaybackSession : IAudioPlaybackSession
{
    private const string LogTag = "BabyMonitor.Audio";
    private const float DuckVolume = 0.2f;
    private const long FocusRetryIntervalMilliseconds = 1000;

    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan OutputPollInterval = TimeSpan.FromMilliseconds(5);
    private static readonly TimeSpan MaxOutputBackoffInterval = TimeSpan.FromMilliseconds(40);

    private readonly AudioManager _audioManager;
    private readonly AudioAttributes _audioAttributes;
    private readonly AppAudioFormat _format;
    private readonly Func<string, string> _resolveString;
    private readonly int _capacityFrames;
    private readonly BoundedAudioFrameBuffer _buffer;
    private readonly AudioFocusChangeListener _focusListener;
    private readonly CancellationTokenSource _stopCancellation = new();
    private readonly object _stopGate = new();
    // _focusGate сериализует запрос/освобождение _focusRequest и legacy audio focus.
    // Callback OnAudioFocusChanged приходит и с main thread, поэтому в нём блокировки не берутся,
    // а порядок захвата _focusGate не пересекается с _trackGate/_writeGate (нет циклов).
    private readonly object _focusGate = new();
    // _trackGate сериализует короткие управляющие команды AudioTrack
    // (Pause/Flush/SetVolume/Play), а _writeGate — только запись AudioTrack.Write.
    // Раздельные gate нужны, чтобы Stop/PauseOutput/ApplyOutputVolume/Resume не ждали
    // writer-поток: запись идёт на фоне рабочего потока и не должна блокировать
    // управление выводом (F17). Освобождение track в ReleaseTrack берёт оба gate,
    // чтобы не высвобождать AudioTrack, пока writer выполняет Write.
    private readonly object _trackGate = new();
    private readonly object _writeGate = new();
    private Task? _writerLoop;
    private Task? _stopTask;
    private Task? _deferredRelease;
    private AudioTrack? _track;
    private AudioFocusRequestClass? _focusRequest;
    private Error? _terminalFault;
    private readonly PlaybackFocusState _focusState = new();
    private int _duckApplied;
    private int _outputPaused;
    private long _lastFocusRequestAttemptAt;
    private int _stopped;
    private int _disposed;

    internal AndroidAudioPlaybackSession(
        AudioManager audioManager,
        AudioAttributes audioAttributes,
        AppAudioFormat format,
        int capacityFrames,
        Func<string, string> resolveString)
    {
        ArgumentNullException.ThrowIfNull(audioManager);
        ArgumentNullException.ThrowIfNull(audioAttributes);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(resolveString);
        _audioManager = audioManager;
        _audioAttributes = audioAttributes;
        _format = format;
        _capacityFrames = capacityFrames;
        _resolveString = resolveString;
        _buffer = new BoundedAudioFrameBuffer(capacityFrames, format.Frame20MsBytes);
        _focusListener = new AudioFocusChangeListener(this);
    }

    /// <inheritdoc />
    public AppAudioFormat Format => _format;

    /// <summary>
    /// Создаёт <c>AudioTrack</c>, запрашивает audio focus, запускает воспроизведение и фоновую
    /// задачу записи. Вызывается один раз адаптером.
    /// </summary>
    /// <returns>Типизированная ошибка запуска либо <see langword="null"/> при успехе.</returns>
    internal Error? TryStart()
    {
        AudioTrack track;
        try
        {
            var minBufferSize = AudioTrack.GetMinBufferSize(
                _format.SampleRateHz,
                ChannelOut.Mono,
                Encoding.Pcm16bit);
            if (minBufferSize <= 0)
            {
                return new Error(
                    AudioErrorCodes.PlaybackUnavailable,
                    _resolveString(PlatformStringKeys.AudioPlaybackFormatUnsupported));
            }

            var bufferSizeBytes = Math.Max(minBufferSize, _format.Frame20MsBytes * _capacityFrames);

            // Binding помечает Build()/fluent-методы nullable; фактически Android возвращает
            // непустой объект или бросает исключение — проверяем явно.
            var audioFormatBuilder = new global::Android.Media.AudioFormat.Builder();
            audioFormatBuilder.SetEncoding(Encoding.Pcm16bit);
            audioFormatBuilder.SetSampleRate(_format.SampleRateHz);
            audioFormatBuilder.SetChannelMask(ChannelOut.Mono);
            var audioFormat = audioFormatBuilder.Build();
            if (audioFormat is null)
            {
                return new Error(
                    AudioErrorCodes.PlaybackUnavailable,
                    _resolveString(PlatformStringKeys.AudioPlaybackFormatFailed));
            }

            var trackBuilder = new AudioTrack.Builder();
            trackBuilder.SetAudioAttributes(_audioAttributes);
            trackBuilder.SetAudioFormat(audioFormat);
            trackBuilder.SetTransferMode(AudioTrackMode.Stream);
            trackBuilder.SetBufferSizeInBytes(bufferSizeBytes);
            var builtTrack = trackBuilder.Build();
            if (builtTrack is null)
            {
                return new Error(
                    AudioErrorCodes.PlaybackUnavailable,
                    _resolveString(PlatformStringKeys.AudioPlaybackOpenFailed));
            }

            track = builtTrack;
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "AudioTrack init failed: " + exception.GetType().Name);
            return new Error(
                AudioErrorCodes.PlaybackUnavailable,
                _resolveString(PlatformStringKeys.AudioPlaybackOpenFailed));
        }

        if (track.State != AudioTrackState.Initialized)
        {
            ReleaseTrackInstance(track);
            return new Error(
                AudioErrorCodes.PlaybackUnavailable,
                _resolveString(PlatformStringKeys.AudioPlaybackDeviceUnavailable));
        }

        _track = track;
        try
        {
            track.Play();
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "AudioTrack.Play failed: " + exception.GetType().Name);
            ReleaseTrack();
            return new Error(
                AudioErrorCodes.PlaybackUnavailable,
                _resolveString(PlatformStringKeys.AudioPlaybackStartFailed));
        }

        _writerLoop = Task.Run(WriterLoopAsync);
        return null;
    }

    /// <inheritdoc />
    public async ValueTask WriteAsync(ReadOnlyMemory<byte> pcm, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfUnavailable();

        if (pcm.IsEmpty)
        {
            throw new ArgumentException("PCM-блок пуст.", nameof(pcm));
        }

        var remaining = pcm;
        while (!remaining.IsEmpty)
        {
            var length = Math.Min(remaining.Length, _buffer.FrameBytes);
            var enqueued = await _buffer
                .EnqueueAsync(remaining[..length], cancellationToken)
                .ConfigureAwait(false);
            if (!enqueued)
            {
                ThrowIfUnavailable();
                throw new ObjectDisposedException(
                    GetType().Name,
                    "Сессия воспроизведения остановлена.");
            }

            remaining = remaining[length..];
        }
    }

    /// <inheritdoc />
    public void SetAttention(bool active)
    {
        if (Volatile.Read(ref _stopped) == 1 || Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        if (!active)
        {
            AttentionEndResult end;
            lock (_focusGate)
            {
                end = _focusState.EndAttention();
                if (end.AbandonFocus || _focusRequest is not null)
                {
                    // Возвращаем плеерам нормальную громкость; собственный вывод продолжаем играть,
                    // только если внешний фокус не потерян и не идёт звонок (PlaybackFocusState).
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

    /// <summary>
    /// Запрашивает transient-may-duck focus, если attention желаем и ещё не активен. Повторные
    /// попытки ограничены <see cref="FocusRetryIntervalMilliseconds"/>, чтобы не спамить систему
    /// при занятом звонком/другим приложением focus.
    /// </summary>
    private void TryAcquireAttentionFocus(bool force)
    {
        Error? error;
        lock (_focusGate)
        {
            if (Volatile.Read(ref _stopped) == 1
                || Volatile.Read(ref _disposed) == 1
                || !_focusState.AttentionDesired
                || _focusState.AttentionActive
                || IsInCall())
            {
                return;
            }

            var now = Environment.TickCount64;
            var lastAttempt = Volatile.Read(ref _lastFocusRequestAttemptAt);
            if (!force && lastAttempt != 0 && now - lastAttempt < FocusRetryIntervalMilliseconds)
            {
                return;
            }

            Interlocked.Exchange(ref _lastFocusRequestAttemptAt, now);
            error = RequestAttentionAudioFocus();
            if (error is null)
            {
                _focusState.OnAttentionFocusGranted();
            }
        }

        if (error is not null)
        {
            Log.Warn(LogTag, "Attention audio focus was not granted: " + error.Code);
            return;
        }

        ResumeIfPossible();
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) =>
        // Идемпотентность: повторный Stop/Stop после Dispose ждёт уже запущенную очистку.
        // StopAsync остаётся bounded: отложенная очистка после таймаута здесь не ожидается.
        GetStopTask().WaitAsync(cancellationToken);

    /// <summary>
    /// Останавливает сессию и ограниченно (StopTimeout) дожидается отложенного освобождения
    /// ресурсов, если фоновый write loop не завершился вовремя. Повторный вызов идемпотентен.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await GetStopTask().ConfigureAwait(false);

        // StopCoreAsync сохраняет задачу отложенной очистки до завершения _stopTask,
        // поэтому после await GetStopTask() поле можно читать без дополнительной синхронизации.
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
        if (Interlocked.Exchange(ref _stopped, 1) == 1)
        {
            return;
        }

        await _stopCancellation.CancelAsync().ConfigureAwait(false);

        // Останавливаем вывод до ожидания фоновой задачи: это разблокирует возможную нативную
        // запись в AudioTrack, чтобы Stop не зависел от состояния аудиоустройства. Команда идёт
        // под коротким _trackGate и не ждёт writer-поток (запись — под отдельным _writeGate, F17);
        // повторные Pause/Flush безопасны после Stop-паузы.
        lock (_trackGate)
        {
            try
            {
                _track?.Pause();
                _track?.Flush();
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "AudioTrack pause failed: " + exception.GetType().Name);
            }
        }

        if (_writerLoop is not null)
        {
            try
            {
                await _writerLoop.WaitAsync(StopTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                Log.Warn(LogTag, "AudioTrack write loop did not stop in time; deferring release until it exits.");
                _buffer.Complete();
                // Задача очистки сохраняется в поле: DisposeAsync ограниченно дождётся её,
                // а StopAsync остаётся bounded и не ждёт выхода зависшего loop.
                _deferredRelease = ReleaseAfterLoopAsync(_writerLoop);
                return;
            }
            catch (Exception exception)
            {
                // Ошибка уже завершившегося loop должна наблюдаться, но не мешать освобождению ресурсов.
                Log.Warn(LogTag, "AudioTrack write loop faulted during stop: " + exception.GetType().Name);
            }
        }

        ReleaseSessionResources();
    }

    private async Task ReleaseAfterLoopAsync(Task writerLoop)
    {
        try
        {
            await writerLoop.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            // Continuation не должен ронять очистку: loop мог упасть, в том числе ObjectDisposedException.
            Log.Warn(LogTag, "AudioTrack write loop faulted after stop timeout: " + exception.GetType().Name);
        }

        ReleaseSessionResources();
    }

    private void ReleaseSessionResources()
    {
        _buffer.Complete();
        _focusState.Reset();
        ReleaseTrack();
        AbandonAudioFocus();
        try
        {
            _focusListener.Dispose();
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Audio focus listener dispose failed: " + exception.GetType().Name);
        }

        try
        {
            _stopCancellation.Dispose();
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Stop cancellation dispose failed: " + exception.GetType().Name);
        }
    }

    private async Task WriterLoopAsync()
    {
        var cancellationToken = _stopCancellation.Token;
        try
        {
            while (true)
            {
                var lease = await _buffer.TakeAsync(cancellationToken).ConfigureAwait(false);
                if (lease is null)
                {
                    break;
                }

                try
                {
                    // Звонок может начаться в любой момент: AudioManager.Mode не требует
                    // отдельного permission и не зависит от audio focus.
                    RefreshCallState();
                    if (_focusState.AttentionDesired)
                    {
                        TryAcquireAttentionFocus(force: false);
                    }

                    if (!_focusState.CanOutput)
                    {
                        // Пока focus потерян или идёт звонок, кадры отбрасываются: после regain
                        // не играем устаревшее.
                        PauseOutputOnce();
                        continue;
                    }

                    var track = _track;
                    if (track is null)
                    {
                        break;
                    }

                    ResumeOutputOnce();
                    ApplyDuckVolumeIfChanged();
                    await WriteFrameAsync(track, lease.Value, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    lease.Value.Release();
                }

                if (Volatile.Read(ref _terminalFault) is not null || Volatile.Read(ref _stopped) == 1)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Штатная остановка сессии.
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "AudioTrack write loop failed: " + exception.GetType().Name);
            SetTerminalFault(new Error(
                AudioErrorCodes.AdapterFailed,
                _resolveString(PlatformStringKeys.AudioPlaybackDeviceError)));
        }
        finally
        {
            _buffer.Complete();
        }
    }

    private async Task WriteFrameAsync(
        AudioTrack track,
        BoundedAudioFrameBuffer.FrameLease lease,
        CancellationToken cancellationToken)
    {
        // NonBlocking-write возвращается сразу, поэтому никто не держит gate на время ожидания
        // аудиоустройства. Запись идёт под отдельным _writeGate (не _trackGate): короткие
        // управляющие команды Stop/Pause/Flush/SetVolume/Play и focus-callback не ждут
        // writer-поток. Пока writer пишет, флаг отмены/паузы проверяется и внутри gate, чтобы
        // не выдать Write после Stop/звонка. Освобождение track (ReleaseTrack) координируется
        // через оба gate, поэтому высвобождение не пересекается с выполняющейся записью.
        var offset = 0;
        var backoff = OutputPollInterval;
        while (offset < lease.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (IsOutputSuspendedOrStopped())
            {
                return;
            }

            int written;
            lock (_writeGate)
            {
                if (IsOutputSuspendedOrStopped())
                {
                    return;
                }

                written = track.Write(
                    lease.Buffer,
                    offset,
                    lease.Length - offset,
                    WriteMode.NonBlocking);
            }

            if (written < 0)
            {
                if (IsOutputSuspendedOrStopped())
                {
                    return;
                }

                SetTerminalFault(new Error(
                    AudioErrorCodes.AdapterFailed,
                    _resolveString(PlatformStringKeys.AudioPlaybackDeviceError)));
                return;
            }

            if (written == 0)
            {
                // Буфер AudioTrack заполнен (или вывод приостановлен): ждём с адаптивным
                // backoff без lock, чтобы отмена/Stop/звонок прерывали ожидание и не зависали,
                // а занятое устройство не опрашивалось на фиксированной частоте.
                await Task.Delay(backoff, cancellationToken).ConfigureAwait(false);
                var nextTicks = Math.Min(backoff.Ticks * 2, MaxOutputBackoffInterval.Ticks);
                backoff = TimeSpan.FromTicks(nextTicks);
                continue;
            }

            // Положительная запись сбрасывает backoff к минимальному интервалу.
            backoff = OutputPollInterval;
            offset += written;
        }
    }

    private bool IsOutputSuspendedOrStopped() =>
        !_focusState.CanOutput
        || Volatile.Read(ref _stopped) == 1;

    private Error? RequestAttentionAudioFocus()
    {
        lock (_focusGate)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                return RequestAttentionAudioFocusModern();
            }

            return RequestAttentionAudioFocusLegacy();
        }
    }

    [SupportedOSPlatform("android26.0")]
    private Error? RequestAttentionAudioFocusModern()
    {
        lock (_focusGate)
        {
            if (_focusRequest is not null)
            {
                // Предыдущий transient-request не должен остаться висеть: attention либо уже
                // включён (тогда SetAttention вышел раньше), либо был сброшен звонком.
                AbandonFocusRequest(_focusRequest);
                _focusRequest = null;
            }

            AudioFocusRequestClass? request;
            try
            {
                // May-duck: другие плееры приглушаются, но не обязаны останавливаться. Именно это
                // нужно радионяне: музыка продолжает играть тише, ребёнок слышен поверх неё.
                var requestBuilder = new AudioFocusRequestClass.Builder(AudioFocus.GainTransientMayDuck);
                requestBuilder.SetAudioAttributes(_audioAttributes);
                requestBuilder.SetOnAudioFocusChangeListener(_focusListener);
                requestBuilder.SetWillPauseWhenDucked(false);
                request = requestBuilder.Build();
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "Audio focus request build failed: " + exception.GetType().Name);
                return new Error(
                    AudioErrorCodes.PlaybackUnavailable,
                    _resolveString(PlatformStringKeys.AudioPlaybackFocusRequestFailed));
            }

            if (request is null)
            {
                return new Error(
                    AudioErrorCodes.PlaybackUnavailable,
                    _resolveString(PlatformStringKeys.AudioPlaybackFocusRequestFailed));
            }

            try
            {
                if (_audioManager.RequestAudioFocus(request) != AudioFocusRequest.Granted)
                {
                    SafeDisposeFocusRequest(request);
                    return new Error(
                        AudioErrorCodes.PlaybackUnavailable,
                        _resolveString(PlatformStringKeys.AudioPlaybackFocusBusy));
                }
            }
            catch (Exception exception)
            {
                SafeDisposeFocusRequest(request);
                Log.Warn(LogTag, "Audio focus request failed: " + exception.GetType().Name);
                return new Error(
                    AudioErrorCodes.PlaybackUnavailable,
                    _resolveString(PlatformStringKeys.AudioPlaybackFocusRequestFailed));
            }

            _focusRequest = request;
            return null;
        }
    }

    private Error? RequestAttentionAudioFocusLegacy()
    {
        lock (_focusGate)
        {
            // API 24-25: единственный доступный способ запроса фокуса; minSdk проекта — 24.
            try
            {
#pragma warning disable CA1422 // Obsolete audio focus API для API 24-25.
                var result = _audioManager.RequestAudioFocus(
                    _focusListener,
                    global::Android.Media.Stream.Music,
                    AudioFocus.GainTransientMayDuck);
#pragma warning restore CA1422
                if (result != AudioFocusRequest.Granted)
                {
                    return new Error(
                        AudioErrorCodes.PlaybackUnavailable,
                        _resolveString(PlatformStringKeys.AudioPlaybackFocusBusy));
                }

                return null;
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "Legacy audio focus request failed: " + exception.GetType().Name);
                return new Error(
                    AudioErrorCodes.PlaybackUnavailable,
                    _resolveString(PlatformStringKeys.AudioPlaybackFocusRequestFailed));
            }
        }
    }

    private void AbandonAudioFocus()
    {
        lock (_focusGate)
        {
            AbandonAudioFocusLocked();
        }
    }

    private void AbandonAudioFocusLocked()
    {
        var request = _focusRequest;
        _focusRequest = null;
        if (request is not null)
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                AbandonFocusRequest(request);
            }

            return;
        }

        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            // На API 26+ фокус запрашивается только modern-объектом; legacy-abandon не нужен.
            return;
        }

#pragma warning disable CA1422 // Obsolete audio focus API для API 24-25.
        try
        {
            _audioManager.AbandonAudioFocus(_focusListener);
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Audio focus abandon failed: " + exception.GetType().Name);
        }
#pragma warning restore CA1422
    }

    [SupportedOSPlatform("android26.0")]
    private void AbandonFocusRequest(AudioFocusRequestClass request)
    {
        try
        {
            _audioManager.AbandonAudioFocusRequest(request);
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Audio focus abandon failed: " + exception.GetType().Name);
        }
        finally
        {
            SafeDisposeFocusRequest(request);
        }
    }

    [SupportedOSPlatform("android26.0")]
    private void SafeDisposeFocusRequest(AudioFocusRequestClass request)
    {
        try
        {
            request.Dispose();
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "Audio focus request dispose failed: " + exception.GetType().Name);
        }
    }

    private void OnAudioFocusChanged(AudioFocus focusChange)
    {
        if (Volatile.Read(ref _stopped) == 1)
        {
            return;
        }

        switch (focusChange)
        {
            case AudioFocus.Loss:
            case AudioFocus.LossTransient:
                OnAudioFocusLost();
                break;
            case AudioFocus.LossTransientCanDuck:
                _focusState.OnLossTransientCanDuck();
                break;
            case AudioFocus.Gain:
                OnAudioFocusGained();
                break;
            default:
                break;
        }
    }

    private void OnAudioFocusLost()
    {
        _focusState.OnFocusLost();
        Log.Warn(LogTag, "Audio focus lost: output paused until focus returns.");
        // Callback может прийти на main thread: только атомарные флаги, без lock/_trackGate.
    }

    private void OnAudioFocusGained()
    {
        if (Volatile.Read(ref _stopped) == 1)
        {
            return;
        }

        _focusState.OnFocusGained();
        // Возобновление и восстановление громкости выполнит writer loop (без блокировки main thread).
    }

    private void RefreshCallState()
    {
        if (_focusState.UpdateCallState(IsInCall()))
        {
            // После звонка audio focus мог быть отобран без Gain-callback: снимаем лок;
            // writer loop возобновит вывод и при необходимости повторит запрос attention.
        }
    }

    private bool IsInCall()
    {
        var mode = _audioManager.Mode;
        return mode is global::Android.Media.Mode.Ringtone
            or global::Android.Media.Mode.InCall
            or global::Android.Media.Mode.InCommunication;
    }

    private void PauseOutput()
    {
        lock (_trackGate)
        {
            try
            {
                _track?.Pause();
                _track?.Flush();
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "AudioTrack pause failed: " + exception.GetType().Name);
            }
        }
    }

    private void PauseOutputOnce()
    {
        if (Interlocked.Exchange(ref _outputPaused, 1) == 1)
        {
            return;
        }

        PauseOutput();
    }

    private void ResumeOutputOnce()
    {
        if (Volatile.Read(ref _outputPaused) == 0)
        {
            return;
        }

        if (Volatile.Read(ref _stopped) == 1 || !_focusState.CanOutput)
        {
            return;
        }

        lock (_trackGate)
        {
            var track = _track;
            if (track is null)
            {
                return;
            }

            try
            {
                track.Play();
                Interlocked.Exchange(ref _outputPaused, 0);
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "AudioTrack resume failed: " + exception.GetType().Name);
                SetTerminalFault(new Error(
                    AudioErrorCodes.PlaybackUnavailable,
                    _resolveString(PlatformStringKeys.AudioPlaybackResumeFailed)));
            }
        }
    }

    private void ResumeIfPossible()
    {
        if (Volatile.Read(ref _stopped) == 1 || !_focusState.CanOutput)
        {
            return;
        }

        lock (_trackGate)
        {
            var track = _track;
            if (track is null)
            {
                return;
            }

            try
            {
                track.Play();
                Interlocked.Exchange(ref _outputPaused, 0);
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "AudioTrack resume failed: " + exception.GetType().Name);
                SetTerminalFault(new Error(
                    AudioErrorCodes.PlaybackUnavailable,
                    _resolveString(PlatformStringKeys.AudioPlaybackResumeFailed)));
            }
        }
    }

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
            var track = _track;
            if (track is null)
            {
                return;
            }

            try
            {
                track.SetVolume(volume);
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "AudioTrack volume change failed: " + exception.GetType().Name);
            }
        }
    }

    private void ThrowIfUnavailable()
    {
        var fault = Volatile.Read(ref _terminalFault);
        if (fault is not null)
        {
            throw new AndroidAudioAdapterException(fault, "Воспроизведение недоступно.");
        }

        if (Volatile.Read(ref _stopped) == 1)
        {
            throw new ObjectDisposedException(
                GetType().Name,
                "Сессия воспроизведения остановлена.");
        }
    }

    private void SetTerminalFault(Error error)
    {
        if (Interlocked.CompareExchange(ref _terminalFault, error, null) is not null)
        {
            return;
        }

        Log.Warn(LogTag, "Playback stopped: " + error.Code);
        _buffer.Complete();
    }

    private void ReleaseTrack()
    {
        // Берём сначала _writeGate (ждём завершения возможной записи writer-потока), затем
        // _trackGate: освобождение AudioTrack во время выполняющейся AudioTrack.Write — опасная
        // гонка. Управляющие команды Pause/Flush/Play/SetVolume не ждут writer (работают только
        // под _trackGate), но именно ReleaseTrack обязан дождаться записи, прежде чем освободить
        // track (F17). Order: _writeGate -> _trackGate; никто не удерживает _trackGate при взятии
        // _writeGate, дедлок невозможен.
        lock (_writeGate)
        {
            lock (_trackGate)
            {
                var track = _track;
                _track = null;
                if (track is null)
                {
                    return;
                }

                ReleaseTrackInstance(track);
            }
        }
    }

    private static void ReleaseTrackInstance(AudioTrack track)
    {
        try
        {
            track.Stop();
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "AudioTrack.Stop failed: " + exception.GetType().Name);
        }

        try
        {
            track.Release();
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "AudioTrack release failed: " + exception.GetType().Name);
        }
        finally
        {
            try
            {
                track.Dispose();
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "AudioTrack dispose failed: " + exception.GetType().Name);
            }
        }
    }

    private sealed class AudioFocusChangeListener : Java.Lang.Object, AudioManager.IOnAudioFocusChangeListener
    {
        private readonly AndroidAudioPlaybackSession _owner;

        internal AudioFocusChangeListener(AndroidAudioPlaybackSession owner) => _owner = owner;

        public void OnAudioFocusChange(AudioFocus focusChange) => _owner.OnAudioFocusChanged(focusChange);
    }
}
