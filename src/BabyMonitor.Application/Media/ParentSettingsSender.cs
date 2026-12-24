using BabyMonitor.Application.Abstractions.Realtime;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Отправка снимка настроек Parent → Child с ограничением одной попытки по времени и
/// не-фатальными ретраями (v0.7.11): таймаут/ошибка адаптера не рвёт сессию, а повторяется
/// периодическим циклом; число одновременно зависших отправок ограничено.
/// </summary>
internal sealed class ParentSettingsSender : IDisposable
{
    /// <summary>Верхняя граница одной отправки Settings: зависший адаптер не должен держать gate.</summary>
    private static readonly TimeSpan ControlSendTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Максимум одновременно незавершённых отправок (зависший адаптер): при исчерпании новые
    /// попытки идут не чаще <see cref="SettingsSendCooldown"/>, чтобы очередь не росла без предела.
    /// </summary>
    private const int MaxPendingSettingsSends = 4;

    /// <summary>Пауза редкой пробы отправки Settings, пока не завершились предыдущие попытки.</summary>
    private static readonly TimeSpan SettingsSendCooldown = TimeSpan.FromSeconds(30);

    private readonly IRealtimeTransportSession _transport;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationToken _lifetimeToken;
    private readonly Func<AudioDetectionSettingsSnapshot> _getCurrentSnapshot;
    private readonly Func<AudioDetectionSettingsSnapshot, bool> _isConfirmed;
    private readonly Action<Exception> _reportFailure;
    private readonly TimeSpan _resendInterval;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private AudioDetectionSettingsSnapshot? _lastSentSettings;
    private DateTimeOffset _lastSentAt = DateTimeOffset.MinValue;
    private int _pendingSends;
    private int _failureReported;
    private DateTimeOffset _lastSendStartedAt = DateTimeOffset.MinValue;

    /// <summary>Создаёт отправитель настроек для одной Parent-попытки.</summary>
    public ParentSettingsSender(
        IRealtimeTransportSession transport,
        TimeProvider timeProvider,
        CancellationToken lifetimeToken,
        Func<AudioDetectionSettingsSnapshot> getCurrentSnapshot,
        Func<AudioDetectionSettingsSnapshot, bool> isConfirmed,
        Action<Exception> reportFailure,
        TimeSpan resendInterval)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(getCurrentSnapshot);
        ArgumentNullException.ThrowIfNull(isConfirmed);
        ArgumentNullException.ThrowIfNull(reportFailure);

        _transport = transport;
        _timeProvider = timeProvider;
        _lifetimeToken = lifetimeToken;
        _getCurrentSnapshot = getCurrentSnapshot;
        _isConfirmed = isConfirmed;
        _reportFailure = reportFailure;
        _resendInterval = resendInterval;
    }

    /// <summary>
    /// Отправляет текущий снимок, если он изменился или ещё не подтверждён и прошёл интервал
    /// повтора. false — сейчас не отправлено (таймаут/ошибка/ожидание cooldown), повторить позже.
    /// </summary>
    /// <exception cref="OperationCanceledException">Попытка отменена (<see cref="_lifetimeToken"/>).</exception>
    public async ValueTask<bool> EnsureSentAsync()
    {
        await _gate.WaitAsync(_lifetimeToken).ConfigureAwait(false);
        try
        {
            var snapshot = _getCurrentSnapshot();
            var now = _timeProvider.GetUtcNow();
            if (_lastSentSettings == snapshot
                && (_isConfirmed(snapshot) || now - _lastSentAt < _resendInterval))
            {
                return true;
            }

            if (Volatile.Read(ref _pendingSends) >= MaxPendingSettingsSends
                && now - _lastSendStartedAt < SettingsSendCooldown)
            {
                // Адаптер игнорирует отмену: не плодим зависшие отправки; редкая проба после
                // cooldown позволит восстановиться без перезапуска сессии.
                return false;
            }

            var sendCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeToken);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeToken);
            Task sendTask;
            try
            {
                sendTask = _transport.SendSettingsAsync(snapshot, sendCts.Token);
            }
            catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
            {
                sendCts.Dispose();
                throw;
            }
            catch (Exception exception)
            {
                // Сбой отправки Settings не фатален — периодический цикл повторит попытку.
                // Реальный разрыв приходит штатно через transport.StateChanged/failure,
                // heartbeat или watchdog. Наблюдатель получает только тип/объект без PII.
                sendCts.Dispose();
                ReportFailure(exception);
                return false;
            }

            _lastSendStartedAt = now;
            Interlocked.Increment(ref _pendingSends);
            // Наблюдение завершения попытки: освобождаем CTS, учитываем выход из «зависших» и
            // безопасно сообщаем о позднем отказе без PII.
            _ = sendTask.ContinueWith(
                completed =>
                {
                    Interlocked.Decrement(ref _pendingSends);
                    sendCts.Dispose();
                    if (completed.IsFaulted)
                    {
                        var failure = completed.Exception?.GetBaseException();
                        if (failure is not null and not OperationCanceledException)
                        {
                            ReportFailure(failure);
                        }
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            var timeoutTask = Task.Delay(ControlSendTimeout, _timeProvider, timeoutCts.Token);
            var completedSend = await Task.WhenAny(sendTask, timeoutTask).ConfigureAwait(false);
            if (!ReferenceEquals(completedSend, sendTask))
            {
                if (_lifetimeToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException(_lifetimeToken);
                }

                // Зависшая запись отменяется через linked CTS, чтобы не держать gate; исход
                // попытки не подменяется таймаутом отправки.
                CancelQuietly(sendCts);
                ReportFailure(new TimeoutException(
                    "Отправка Settings не завершилась за отведённое время."));
                return false;
            }

            timeoutCts.Cancel();
            try
            {
                await sendTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_lifetimeToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                // Включая RealtimeTransportClosedException: реальный разрыв придёт через
                // transport.StateChanged → failure; здесь просто повтор позже.
                ReportFailure(exception);
                return false;
            }

            _lastSentSettings = snapshot;
            _lastSentAt = now;
            Volatile.Write(ref _failureReported, 0);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    private void ReportFailure(Exception exception)
    {
        // Частые штатные ретраи не спамят наблюдателя: сообщаем о первом сбое серии,
        // успешная отправка сбрасывает флаг.
        if (Interlocked.Exchange(ref _failureReported, 1) == 0)
        {
            _reportFailure(exception);
        }
    }

    private static void CancelQuietly(CancellationTokenSource cts)
    {
        try
        {
            cts.Cancel();
        }
        catch (AggregateException)
        {
            // Ошибка callback отмены отправки не должна ронять цикл повтора Settings.
        }
        catch (ObjectDisposedException)
        {
            // CTS уже освобождён конкурентным завершением попытки.
        }
    }
}
