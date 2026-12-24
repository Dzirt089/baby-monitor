using System.Threading.Channels;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Abstractions.Realtime;
using BabyMonitor.Application.Results;

namespace BabyMonitor.Application.Media;

public sealed partial class MonitoringMediaCoordinator
{
    /// <summary>
    /// Интервал повторной отправки control-состояния (Settings до SettingsAck, CryState-состояния
    /// Child) для самовосстановления после раннего события до подписки или потери кадра.
    /// </summary>
    private static readonly TimeSpan ControlResendInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Граница очереди control-подтверждений (SettingsAck/CryStateAck): ack идемпотентны,
    /// при флуде peer-а старые отбрасываются, очередь не растёт без ограничения.
    /// </summary>
    private const int ControlAckQueueCapacity = 64;

    private bool CombineAttention(bool dspAttention, CryDetector? cryDetector)
    {
        if (!(_crySettings?.CryAiEnabled ?? true))
        {
            return dspAttention;
        }

        var parentReady = cryDetector is { IsReady: true, IsAvailable: true };
        bool childActive;
        bool childConfirmed;
        lock (_sync)
        {
            // M11: устаревший Child-сигнал (CryState перестал приходить) не подтверждает и не
            // подавляет attention — действует только свежий снимок.
            var fresh = _lastChildCryStateAt is { } lastCryStateAt
                && _timeProvider.GetUtcNow() - lastCryStateAt <= ChildCryStateFreshTimeout;
            childActive = fresh && _childCryActive;
            childConfirmed = fresh && _childCryConfirmed;
        }

        if (!parentReady && !childActive)
        {
            return dspAttention;
        }

        var confirmed = (parentReady && cryDetector!.IsCryConfirmed)
            || (childActive && childConfirmed);
        return dspAttention && confirmed;
    }

    private async Task PumpChildSettingsAcksAsync(
        IRealtimeTransportSession transport,
        ChannelReader<AudioDetectionSettingsSnapshot> reader,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var settings in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await transport.SendSettingsAckAsync(settings, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    // Ошибка отправки SettingsAck не обрывает сессию Child: Parent повторит
                    // Settings до получения подтверждения. Наблюдатель очистки получает тип
                    // исключения для безопасного лога без PII; pump продолжает работу.
                    NotifyCleanupFailure(exception);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Штатное завершение pump-а при остановке попытки.
        }
    }

    /// <summary>
    /// Периодически повторяет отправку Settings Parent → Child по <see cref="TimeProvider"/>
    /// независимо от потока аудиокадров, пока снимок не подтверждён SettingsAck; при изменении
    /// снимка настройки уходят немедленно. Останавливается по cancellation token попытки.
    /// </summary>
    private async Task RunParentSettingsLoopAsync(
        Func<ValueTask<bool>> ensureSettingsSentAsync,
        CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(ControlResendInterval, _timeProvider, cancellationToken).ConfigureAwait(false);

                // v0.7.11: неудача отправки Settings не завершает попытку: EnsureSettingsSentAsync
                // уже ограничивает одну попытку ControlSendTimeout и наблюдает ошибку, а
                // следующий тик повторит отправку. Реальную потерю связи обнаруживают
                // transport.StateChanged, heartbeat-таймаут и media watchdog.
                try
                {
                    _ = await ensureSettingsSentAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // Непредвиденная ошибка попытки не должна ронять задачу цикла и подменять
                    // исход сессии: наблюдаем её и повторим на следующем тике.
                    NotifyCleanupFailure(exception);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Штатное завершение периодического повтора Settings при остановке попытки.
        }
    }

    private static async Task PumpParentControlAsync(
        IRealtimeTransportSession transport,
        ChannelReader<CrySignal> reader,
        TaskCompletionSource<Error> failure,
        CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var signal in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await transport.SendCryStateAckAsync(signal, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (RealtimeTransportClosedException)
                {
                    failure.TrySetResult(transport.LastError ?? CreateMediaFlowLostError());
                    return;
                }
                catch (Exception)
                {
                    failure.TrySetResult(CreateMediaFlowLostError());
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Штатное завершение pump-а при остановке попытки.
        }
    }

    private async Task<Error?> TrySendSilenceFrameAsync(
        IRealtimeTransportSession transport,
        byte[] pcmBuffer,
        byte[] encodedBuffer,
        CancellationToken token)
    {
        Array.Clear(pcmBuffer);
        int encodedBytes;
        try
        {
            encodedBytes = _codec.Encode(pcmBuffer, encodedBuffer);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return MapAudioFailure(exception);
        }

        if (encodedBytes <= 0 || encodedBytes > encodedBuffer.Length)
        {
            return new Error(
                AudioErrorCodes.AdapterFailed,
                "Кодек вернул Opus-кадр тишины некорректного размера.");
        }

        try
        {
            await transport.SendAudioAsync(encodedBuffer.AsMemory(0, encodedBytes), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (RealtimeTransportClosedException)
        {
            return transport.LastError ?? CreateMediaFlowLostError();
        }
        catch (Exception exception)
        {
            return MapAdapterFailure(exception);
        }

        RecordSentFrame();
        _healthMonitor.MarkMediaFrame();
        return null;
    }

    /// <summary>Источник настроек ИИ по умолчанию: классификатор включён, если тумблер не передан.</summary>
    private sealed class AlwaysEnabledCryDetectionSettings : ICryDetectionSettings
    {
        public static AlwaysEnabledCryDetectionSettings Instance { get; } = new();

        public bool CryAiEnabled => true;
    }
}
