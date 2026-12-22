using Android.Media;
using Android.Util;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Localization;
using BabyMonitor.Application.Results;
using AppAudioFormat = BabyMonitor.Application.Abstractions.Audio.AudioFormat;

namespace BabyMonitor.Platform.Android.Audio;

/// <summary>
/// Активная сессия захвата Child: фоновая задача блокирующе читает <c>AudioRecord</c> кадрами
/// 20 мс и складывает их в bounded-буфер; <see cref="ReadAsync"/> отдаёт не больше одного кадра.
/// </summary>
/// <remarks>
/// Чтение выполняется на фоновом потоке (не UI thread). При перегрузке потребителя старые кадры
/// отбрасываются, поэтому задержка не растёт безгранично. Ожидаемые завершения: <see cref="ReadAsync"/>
/// возвращает 0 после <see cref="StopAsync"/> (поток данных завершён); ошибка устройства поднимается
/// как <see cref="AndroidAudioAdapterException"/> с кодом из <see cref="AudioErrorCodes"/>; отмена —
/// <see cref="OperationCanceledException"/>; после <see cref="DisposeAsync"/> — 
/// <see cref="ObjectDisposedException"/>. PCM не пишется на диск и не логируется.
/// </remarks>
internal sealed class AndroidAudioCaptureSession : IAudioCaptureSession
{
    private const string LogTag = "BabyMonitor.Audio";
    private const int ZeroReadPauseMilliseconds = 5;
    private const int MaxConsecutiveZeroReads = 100;

    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(5);

    private readonly AudioRecord _record;
    private readonly AppAudioFormat _format;
    private readonly Func<string, string> _resolveString;
    private readonly BoundedAudioFrameBuffer _buffer;
    private readonly CancellationTokenSource _stopCancellation = new();
    private readonly object _stopGate = new();
    private readonly byte[] _readBuffer;
    private Task? _readLoop;
    private Task? _stopTask;
    private Task? _deferredRelease;
    private Error? _fault;
    private int _disposed;

    internal AndroidAudioCaptureSession(
        AudioRecord record,
        AppAudioFormat format,
        int capacityFrames,
        Func<string, string> resolveString)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(resolveString);
        _record = record;
        _format = format;
        _resolveString = resolveString;
        _buffer = new BoundedAudioFrameBuffer(capacityFrames, format.Frame20MsBytes);
        _readBuffer = new byte[format.Frame20MsBytes];
    }

    /// <inheritdoc />
    public AppAudioFormat Format => _format;

    /// <summary>
    /// Запускает запись и фоновую задачу чтения. Микрофон уже открыт адаптером; вызывается один раз.
    /// </summary>
    /// <returns>Типизированная ошибка запуска либо <see langword="null"/> при успехе.</returns>
    internal Error? TryStart()
    {
        try
        {
            _record.StartRecording();
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "AudioRecord.StartRecording failed: " + exception.GetType().Name);
            return new Error(
                AudioErrorCodes.CaptureUnavailable,
                _resolveString(PlatformStringKeys.AudioCaptureRecordStartFailed));
        }

        if (_record.RecordingState != RecordState.Recording)
        {
            return new Error(
                AudioErrorCodes.CaptureUnavailable,
                _resolveString(PlatformStringKeys.AudioCaptureRecordStateFailed));
        }

        _readLoop = Task.Run(ReadLoopAsync);
        return null;
    }

    /// <inheritdoc />
    public async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        if (destination.Length < _format.Frame20MsBytes)
        {
            throw new ArgumentException(
                "Буфер меньше одного кадра 20 мс.",
                nameof(destination));
        }

        var lease = await _buffer.TakeAsync(cancellationToken).ConfigureAwait(false);
        if (lease is null)
        {
            ThrowIfFaulted();
            return 0;
        }

        try
        {
            var frame = lease.Value;
            frame.CopyTo(destination.Span);
            return frame.Length;
        }
        finally
        {
            lease.Value.Release();
        }
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) =>
        // Идемпотентность: повторный Stop/Stop после Dispose ждёт уже запущенную очистку.
        // StopAsync остаётся bounded: отложенная очистка после таймаута здесь не ожидается.
        GetStopTask().WaitAsync(cancellationToken);

    /// <summary>
    /// Останавливает сессию и ограниченно (StopTimeout) дожидается отложенного освобождения
    /// ресурсов, если фоновый read loop не завершился вовремя. Повторный вызов идемпотентен.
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
        await _stopCancellation.CancelAsync().ConfigureAwait(false);

        // Прерываем блокирующий нативный read, чтобы фоновая задача завершилась в пределах StopTimeout.
        try
        {
            if (_record.RecordingState == RecordState.Recording)
            {
                _record.Stop();
            }
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "AudioRecord.Stop failed: " + exception.GetType().Name);
        }

        if (_readLoop is not null)
        {
            try
            {
                await _readLoop.WaitAsync(StopTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                Log.Warn(LogTag, "AudioRecord read loop did not stop in time; deferring release until it exits.");
                _buffer.Complete();
                // Задача очистки сохраняется в поле: DisposeAsync ограниченно дождётся её,
                // а StopAsync остаётся bounded и не ждёт выхода зависшего loop.
                _deferredRelease = ReleaseAfterLoopAsync(_readLoop);
                return;
            }
            catch (Exception exception)
            {
                // Ошибка уже завершившегося loop должна наблюдаться, но не мешать освобождению ресурсов.
                Log.Warn(LogTag, "AudioRecord read loop faulted during stop: " + exception.GetType().Name);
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
            // Continuation не должен ронять очистку: loop мог упасть, в том числе ObjectDisposedException.
            Log.Warn(LogTag, "AudioRecord read loop faulted after stop timeout: " + exception.GetType().Name);
        }

        ReleaseNativeResources();
    }

    private void ReleaseNativeResources()
    {
        _buffer.Complete();

        try
        {
            _record.Release();
        }
        catch (Exception exception)
        {
            Log.Warn(LogTag, "AudioRecord release failed: " + exception.GetType().Name);
        }
        finally
        {
            try
            {
                _record.Dispose();
            }
            catch (Exception exception)
            {
                Log.Warn(LogTag, "AudioRecord dispose failed: " + exception.GetType().Name);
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
    }

    private async Task ReadLoopAsync()
    {
        var cancellationToken = _stopCancellation.Token;
        var frameBytes = _format.Frame20MsBytes;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var offset = 0;
                var readFailed = false;
                var consecutiveZeroReads = 0;
                while (offset < frameBytes)
                {
                    var read = _record.Read(_readBuffer, offset, frameBytes - offset);
                    if (read < 0)
                    {
                        if (!cancellationToken.IsCancellationRequested)
                        {
                            SetFault(read);
                        }

                        readFailed = true;
                        break;
                    }

                    if (read == 0)
                    {
                        // Блокирующее чтение может вернуть 0 при прерывании — кадр добираем,
                        // но не крутимся в busy-spin и ограничиваем серию нулевых чтений.
                        if (cancellationToken.IsCancellationRequested)
                        {
                            readFailed = true;
                            break;
                        }

                        consecutiveZeroReads++;
                        if (consecutiveZeroReads >= MaxConsecutiveZeroReads)
                        {
                            SetFault(
                                AudioErrorCodes.CaptureUnavailable,
                                _resolveString(PlatformStringKeys.AudioCaptureNoData),
                                "result=0 repeated");
                            readFailed = true;
                            break;
                        }

                        try
                        {
                            await Task.Delay(ZeroReadPauseMilliseconds, cancellationToken).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException)
                        {
                            readFailed = true;
                            break;
                        }

                        continue;
                    }

                    // Положительное чтение сбрасывает счётчик подряд нулевых чтений.
                    consecutiveZeroReads = 0;
                    offset += read;
                }

                if (readFailed || cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                var enqueued = await _buffer
                    .EnqueueAsync(_readBuffer.AsMemory(0, frameBytes), cancellationToken)
                    .ConfigureAwait(false);
                if (!enqueued)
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
            if (!cancellationToken.IsCancellationRequested)
            {
                Log.Warn(LogTag, "AudioRecord read loop failed: " + exception.GetType().Name);
                SetFault(-1);
            }
        }
        finally
        {
            _buffer.Complete();
        }
    }

    private void SetFault(int nativeResult) =>
        SetFault(
            AudioErrorCodes.AdapterFailed,
            _resolveString(PlatformStringKeys.AudioCaptureDeviceError),
            "result=" + nativeResult);

    private void SetFault(string errorCode, string userMessage, string reason)
    {
        var error = new Error(errorCode, userMessage);
        if (Interlocked.CompareExchange(ref _fault, error, null) is not null)
        {
            return;
        }

        Log.Warn(LogTag, "AudioRecord read failed: " + reason + " error=" + error.Code);
        _buffer.Complete();
    }

    private void ThrowIfFaulted()
    {
        var fault = Volatile.Read(ref _fault);
        if (fault is not null)
        {
            throw new AndroidAudioAdapterException(fault, fault.Message);
        }
    }
}
