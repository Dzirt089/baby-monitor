using System.Buffers.Binary;
using BabyMonitor.Application.Abstractions.Audio;
using BabyMonitor.Application.Results;

namespace BabyMonitor.Application.Media;

/// <summary>
/// Фоновый детектор плача Parent (D14): копит последние 0.975 с PCM16 48 кГц в кольцевом буфере,
/// раз в <c>analysisInterval</c> (по умолчанию 200 мс) ресемплирует окно в 16 кГц и вызывает
/// <see cref="ICryClassifier"/>, а результат пропускает через <see cref="CryAttentionPolicy"/> с
/// порогами пресета чувствительности. Повторный анализ окна с тем же содержимым после успешного
/// инференса не выполняется (steady-state тишина/одинаковые кадры не нагружают классификатор).
/// При ошибке инференса детектор помечает классификатор недоступным и повторяет попытку через 5 с
/// (координатор в это время использует DSP-fallback).
/// </summary>
/// <remarks>
/// <para>
/// Потокобезопасность: <see cref="PushFrame"/> и состояние защищены блокировкой; анализ
/// сериализуется семафором (фоновый цикл и <see cref="AnalyzeOnceAsync"/> не выполняют инференс
/// одновременно). PCM не логируется и не покидает память процесса. Классификатор не принадлежит
/// детектору и не освобождается в <see cref="DisposeAsync"/> — он живёт столько же, сколько
/// координатор/сессия, и переиспользуется между попытками переподключения.
/// </para>
/// </remarks>
public sealed class CryDetector : IAsyncDisposable
{
    private const int DefaultAnalysisIntervalMilliseconds = 200;
    private const int RetryDelaySeconds = 5;

    private readonly ICryClassifier _classifier;
    private readonly ICryDetectionSettings _settings;
    private readonly Func<AudioSensitivityPreset> _presetProvider;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _analysisInterval;
    private readonly CryAttentionPolicy _policy = new(0.55, 0.35);
    private readonly object _bufferSync = new();
    private readonly object _lifecycleSync = new();
    private readonly SemaphoreSlim _analysisGate = new(1, 1);
    private readonly short[] _window = new short[Pcm48kTo16kResampler.WindowSamples48k];
    private readonly short[] _snapshot = new short[Pcm48kTo16kResampler.WindowSamples48k];
    private readonly short[] _lastAnalyzedWindow = new short[Pcm48kTo16kResampler.WindowSamples48k];

    private int _writeIndex;
    private int _sampleCount;
    private bool _hasAnalyzedWindow;
    private volatile bool _windowReady;
    private volatile bool _isAvailable;
    private volatile bool _hasSuccessfulInference;
    private volatile bool _isCryConfirmed;
    private volatile float _lastProbability;
    private DateTimeOffset? _nextRetryAt;
    private Task? _loopTask;
    private CancellationTokenSource? _loopCts;
    private int _disposed;

    /// <summary>Создаёт детектор плача.</summary>
    /// <param name="classifier">Локальный ONNX-классификатор плача (не освобождается детектором).</param>
    /// <param name="settings">Источник тумблера «Распознавать плач (ИИ)».</param>
    /// <param name="presetProvider">Текущий пресет чувствительности Parent (пороги подтверждения).</param>
    /// <param name="timeProvider">Инжектированное время (fake в тестах).</param>
    /// <param name="analysisInterval">Период фонового анализа; null — 200 мс.</param>
    /// <exception cref="ArgumentNullException">Обязательная зависимость равна null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Интервал анализа не положителен.</exception>
    public CryDetector(
        ICryClassifier classifier,
        ICryDetectionSettings settings,
        Func<AudioSensitivityPreset> presetProvider,
        TimeProvider timeProvider,
        TimeSpan? analysisInterval = null)
    {
        ArgumentNullException.ThrowIfNull(classifier);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(presetProvider);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var interval = analysisInterval ?? TimeSpan.FromMilliseconds(DefaultAnalysisIntervalMilliseconds);
        if (interval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(analysisInterval), interval, "Интервал анализа должен быть больше нуля.");
        }

        _classifier = classifier;
        _settings = settings;
        _presetProvider = presetProvider;
        _timeProvider = timeProvider;
        _analysisInterval = interval;
        _isAvailable = classifier.IsAvailable;
    }

    /// <summary>
    /// true — последний инференс успешен (или на старте классификатор сообщил доступность);
    /// false после ошибки/исключения инференса до следующего успеха.
    /// </summary>
    public bool IsAvailable => _isAvailable;

    /// <summary>
    /// true — окно 0.975 с набрано, был хотя бы один успешный инференс и ИИ включён в настройках.
    /// Пока false, координатор использует DSP fallback.
    /// </summary>
    public bool IsReady => _windowReady && _hasSuccessfulInference && _settings.CryAiEnabled;

    /// <summary>Вероятность плача последнего успешного инференса (0…1); до первого — 0.</summary>
    public float LastProbability => _lastProbability;

    /// <summary>true — плач подтверждён политикой порогов и удерживается по гистерезису.</summary>
    public bool IsCryConfirmed => _isCryConfirmed;

    /// <summary>
    /// Добавляет PCM16 mono 48 кГц (обычно кадр 20 мс = 960 сэмплов) в кольцевой буфер последних
    /// <see cref="Pcm48kTo16kResampler.WindowSamples48k"/> сэмплов. Потокобезопасно.
    /// </summary>
    /// <param name="pcm16_48k">PCM16 mono little-endian 48 кГц.</param>
    public void PushFrame(ReadOnlySpan<byte> pcm16_48k)
    {
        if (pcm16_48k.Length < sizeof(short) || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_bufferSync)
        {
            for (var offset = 0; offset + sizeof(short) <= pcm16_48k.Length; offset += sizeof(short))
            {
                var sample = BinaryPrimitives.ReadInt16LittleEndian(pcm16_48k[offset..]);
                _window[_writeIndex] = sample;
                _writeIndex++;
                if (_writeIndex == Pcm48kTo16kResampler.WindowSamples48k)
                {
                    _writeIndex = 0;
                }

                if (_sampleCount < Pcm48kTo16kResampler.WindowSamples48k)
                {
                    _sampleCount++;
                }
            }

            if (_sampleCount == Pcm48kTo16kResampler.WindowSamples48k)
            {
                _windowReady = true;
            }
        }
    }

    /// <summary>
    /// Запускает фоновый цикл анализа каждые <c>analysisInterval</c>. Идемпотентно: повторный
    /// вызов при уже запущенном цикле ничего не делает.
    /// </summary>
    /// <param name="cancellationToken">Токен жизни сеанса/попытки; отмена завершает цикл.</param>
    /// <returns>Задача запуска (не блокирует).</returns>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        lock (_lifecycleSync)
        {
            if (_loopTask is { IsCompleted: false })
            {
                return Task.CompletedTask;
            }

            _loopCts?.Dispose();
            _loopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = _loopCts.Token;
            // Запускаем цикл синхронно до первого await: таймер первого анализа регистрируется
            // в TimeProvider до возврата StartAsync (важно для детерминированных тестов).
            _loopTask = RunLoopAsync(token);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Останавливает фоновый цикл и дожидается его завершения. Идемпотентно; после Stop цикл можно
    /// снова запустить через <see cref="StartAsync"/>.
    /// </summary>
    /// <returns>Задача остановки.</returns>
    public async Task StopAsync()
    {
        Task? loopTask;
        CancellationTokenSource? loopCts;
        lock (_lifecycleSync)
        {
            loopTask = _loopTask;
            _loopTask = null;
            loopCts = _loopCts;
            _loopCts = null;
        }

        if (loopCts is not null)
        {
            try
            {
                await loopCts.CancelAsync().ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                // Цикл уже завершился и освободил CTS — отменять нечего.
            }
        }

        if (loopTask is not null)
        {
            try
            {
                await loopTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Штатное завершение цикла по Stop/Dispose.
            }
        }

        loopCts?.Dispose();
    }

    /// <summary>
    /// Выполняет один детерминированный цикл анализа (для тестов и фонового цикла): при накопленном
    /// окне и включённом ИИ ресемплирует окно, вызывает классификатор и обновляет политику.
    /// При отключённом ИИ/неполном окне/кулдауне после ошибки инференс не вызывается; после
    /// успешного анализа окно с тем же содержимым повторно не пересчитывается.
    /// </summary>
    /// <param name="cancellationToken">Токен отмены ожидания.</param>
    /// <returns>Задача анализа.</returns>
    public async Task AnalyzeOnceAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        await _analysisGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            if (!_settings.CryAiEnabled)
            {
                ResetConfirmation();
                return;
            }

            if (!_windowReady)
            {
                return;
            }

            var now = _timeProvider.GetUtcNow();
            if (_nextRetryAt is { } retryAt && now < retryAt)
            {
                return;
            }

            short[] snapshot;
            lock (_bufferSync)
            {
                if (_sampleCount < Pcm48kTo16kResampler.WindowSamples48k)
                {
                    return;
                }

                var firstPart = Pcm48kTo16kResampler.WindowSamples48k - _writeIndex;
                Array.Copy(_window, _writeIndex, _snapshot, 0, firstPart);
                if (_writeIndex > 0)
                {
                    Array.Copy(_window, 0, _snapshot, firstPart, _writeIndex);
                }

                if (_nextRetryAt is null
                    && _hasAnalyzedWindow
                    && _snapshot.AsSpan().SequenceEqual(_lastAnalyzedWindow))
                {
                    // Содержимое окна не изменилось после успешного анализа (steady-state: кадры
                    // тишины или повтор одного кадра): не ресемплируем и не запускаем инференс
                    // вхолостую. Повтор после ошибки (_nextRetryAt не null) выполняется всегда.
                    return;
                }

                // Копия анализируемого окна фиксируется до инференса: и успех, и ошибка
                // считаются попыткой анализа (повтор после ошибки регулируется _nextRetryAt).
                Array.Copy(_snapshot, _lastAnalyzedWindow, _lastAnalyzedWindow.Length);
                _hasAnalyzedWindow = true;
                snapshot = _snapshot;
            }

            Result<float> result;
            try
            {
                var samples16k = Pcm48kTo16kResampler.ResampleWindow(snapshot);
                result = _classifier.ClassifyCry(samples16k);
            }
            catch (Exception)
            {
                // Исключение классификатора/ресемплера: инференс недоступен до следующего успеха,
                // координатор остаётся на DSP fallback. Аудиоданные не логируются.
                MarkInferenceFailure();
                return;
            }

            if (!result.IsSuccess)
            {
                MarkInferenceFailure();
                return;
            }

            var probability = float.IsFinite(result.Value) ? Math.Clamp(result.Value, 0f, 1f) : 0f;
            var active = UpdatePolicyAndObserve(probability);
            _lastProbability = probability;
            _isCryConfirmed = active;
            _hasSuccessfulInference = true;
            _isAvailable = true;
            _nextRetryAt = null;
        }
        finally
        {
            _analysisGate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await StopAsync().ConfigureAwait(false);
        _isAvailable = false;
        _isCryConfirmed = false;
        _analysisGate.Dispose();
    }

    private async Task RunLoopAsync(CancellationToken token)
    {
        try
        {
            while (true)
            {
                await Task.Delay(_analysisInterval, _timeProvider, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                await AnalyzeOnceAsync(token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Штатная остановка фонового цикла по StopAsync/DisposeAsync или отмене токена сессии.
        }
    }

    private bool UpdatePolicyAndObserve(float probability)
    {
        try
        {
            var (enter, exit) = AudioSensitivityPresets.GetCryThresholds(_presetProvider());
            _policy.UpdateThresholds(enter, exit);
        }
        catch (ArgumentOutOfRangeException)
        {
            // Неизвестный пресет в настройках не должен ронять детектор: остаёмся на Normal.
            var (enter, exit) = AudioSensitivityPresets.GetCryThresholds(AudioSensitivityPreset.Normal);
            _policy.UpdateThresholds(enter, exit);
        }

        return _policy.Observe(probability);
    }

    private void MarkInferenceFailure()
    {
        _isAvailable = false;
        _isCryConfirmed = false;
        _nextRetryAt = _timeProvider.GetUtcNow() + TimeSpan.FromSeconds(RetryDelaySeconds);
        _policy.Reset();
    }

    private void ResetConfirmation()
    {
        _policy.Reset();
        _isCryConfirmed = false;
        // После выключения ИИ прежняя копия окна недействительна: при повторном включении
        // без новых кадров окно должно быть переоценено, а не пропущено как «неизменённое».
        lock (_bufferSync)
        {
            _hasAnalyzedWindow = false;
        }
    }
}
